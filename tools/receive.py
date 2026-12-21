#!/usr/bin/python3
"""Forced SSH command for a dedicated, unprivileged Shixi release account.

Directory layout under a root-owned directory:
  receive.py, public.xml, .ssh/authorized_keys   root-owned, read only
  staging/ (0700), public/ (0755)                 owned by the release account
Only public/ is exposed to the web server. No shell commands are evaluated.
The publisher can submit signed releases. It cannot replace an existing version.
Requires Python 3.6+, cryptography and Linux. Run with python3 -I.
"""
import base64
import binascii
import hashlib
import json
import os
import re
import signal
import stat
import sys
import tempfile
from pathlib import Path
from xml.etree import ElementTree

from cryptography.exceptions import InvalidSignature
from cryptography.hazmat.backends import default_backend
from cryptography.hazmat.primitives import hashes
from cryptography.hazmat.primitives.asymmetric import padding, rsa

ROOT = Path(__file__).resolve().parent
MAX_MANIFEST = 32768
MAX_BYTES = 256 * 1024 * 1024
VERSION = re.compile(r'(?:0|[1-9][0-9]{0,4})(?:\.(?:0|[1-9][0-9]{0,4})){2}')
ENVELOPE = re.compile(
    rb'\s*\{\s*"payload"\s*:\s*"([A-Za-z0-9+/]+={0,2})"\s*,\s*'
    rb'"signature"\s*:\s*"([A-Za-z0-9+/]+={0,2})"\s*\}\s*')


def require(condition):
    if not condition:
        raise ValueError("Rejected release")


def key_from_file(filename):
    root = ElementTree.parse(str(filename)).getroot()
    require(root.tag == "RSAKeyValue" and set(x.tag for x in root) == {"Exponent", "Modulus"})
    def integer(tag):
        return int.from_bytes(base64.b64decode(root.findtext(tag), validate=True), 'big')
    key = rsa.RSAPublicNumbers(integer('Exponent'), integer('Modulus')).public_key(default_backend())
    require(key.key_size == 3072)
    return key


def read_manifest(data, key):
    require(0 < len(data) <= MAX_MANIFEST)
    match = ENVELOPE.fullmatch(data)
    require(match)
    payload, signature = (base64.b64decode(part, validate=True) for part in match.groups())
    key.verify(signature, payload, padding.PKCS1v15(), hashes.SHA256())
    info = json.loads(payload.decode("utf-8"))
    require(isinstance(info, dict) and set(info) == {"schema", "version", "sha256", "size", "notes"})
    require(info['schema'] == 'shixi.windows-x64.1')
    require(type(info['size']) is int and 2 <= info['size'] <= MAX_BYTES)
    require(isinstance(info['notes'], str) and len(info['notes'].encode('utf-16le')) <= 4000)
    require(not re.search(r'[\x00-\x08\x0b\x0c\x0e-\x1f]', info['notes']))
    require(isinstance(info['sha256'], str) and re.fullmatch(r'[a-f0-9]{64}', info['sha256']))
    require(isinstance(info['version'], str) and VERSION.fullmatch(info['version']))
    require(max(version_tuple(info)) <= 65535)
    return info


def version_tuple(info):
    return tuple(map(int, info['version'].split('.')))


def copy_checked(source, info, dest=None):
    digest = hashlib.sha256()
    remaining = info["size"]
    while remaining:
        part = source.read(min(remaining, 256 * 1024))
        require(part)
        if remaining == info["size"]:
            require(part.startswith(b'MZ'))
        digest.update(part)
        if dest is not None:
            dest.write(part)
        remaining -= len(part)
    require(source.read(1) == b'' and digest.hexdigest() == info['sha256'])


def save(staging, dest, writer):
    fd, temp = tempfile.mkstemp(dir=str(staging), prefix='.transfer-')
    try:
        with os.fdopen(fd, 'wb') as handle:
            writer(handle)
            handle.flush()
            os.fsync(handle.fileno())
        os.chmod(temp, 0o644)
        os.replace(temp, str(dest))
        if os.name == 'posix':
            directory = os.open(str(dest.parent), os.O_DIRECTORY)
            try:
                os.fsync(directory)
            finally:
                os.close(directory)
    finally:
        if os.path.exists(temp):
            os.unlink(temp)


def receive(command, source, home):
    require(command in ('status', 'stage', 'publish'))
    public, staging = home / 'public', home / 'staging'
    require(not public.is_symlink() and not staging.is_symlink())
    require(public.is_dir() and staging.is_dir() and public.stat().st_dev == staging.stat().st_dev)
    key = key_from_file(home / 'public.xml')
    target = public / 'latest.json'
    require(not target.is_symlink())
    previous = None
    if target.exists():
        with target.open('rb') as handle:
            previous = read_manifest(handle.read(MAX_MANIFEST + 1), key)
    if command == 'status':
        return 'SHIXI ready ' + (previous['version'] if previous else 'none')
    line = source.readline(4 * ((MAX_MANIFEST + 2) // 3) + 2)
    require(line.endswith(b'\n'))
    data = base64.b64decode(line[:-1], validate=True)
    info = read_manifest(data, key)
    if previous:
        require(version_tuple(info) > version_tuple(previous) or info == previous)
    dest = public / ('ShixiSetup-' + info['version'] + '.exe')
    require(not dest.is_symlink())
    if dest.exists():
        require(stat.S_ISREG(dest.stat().st_mode) and dest.stat().st_size == info['size'])
        with dest.open('rb') as handle:
            copy_checked(handle, info)
    if command == 'stage':
        if dest.exists():
            copy_checked(source, info)
        else:
            save(staging, dest, lambda out: copy_checked(source, info, out))
        verb = 'staged'
    else:
        require(dest.is_file() and not source.read(1))
        save(staging, target, lambda out: out.write(data))
        verb = 'published'
    return 'SHIXI {} {} {}'.format(verb, info['version'], info['sha256'])


def interrupted(*_):
    raise ValueError("Timed out")


def main():
    import fcntl
    os.umask(0o077)
    for sig in (signal.SIGHUP, signal.SIGTERM, signal.SIGALRM):
        signal.signal(sig, interrupted)
    signal.alarm(1800)
    with (ROOT / 'staging' / 'lock').open('a') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        print(receive(os.environ.get('SSH_ORIGINAL_COMMAND', ''), sys.stdin.buffer, ROOT))


if __name__ == '__main__':
    try:
        main()
    except (OSError, ValueError, TypeError, InvalidSignature, binascii.Error, ElementTree.ParseError):
        sys.exit("Shixi release refused. Check command, version, signature and package integrity.")
