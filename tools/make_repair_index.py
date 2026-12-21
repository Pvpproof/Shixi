"""Build a deterministic repair index from an authenticated Shixi x64 installer.

Provide the trusted SHA-256 of the complete installer. This tool never downloads,
runs or extracts a program. Offsets are absolute within the *whole EXE*.
"""

import argparse
import hashlib
import json
import mmap
import os
from pathlib import Path
import re
import stat
import struct
import tempfile
import zipfile
import zlib


FILES = (
    "model.int8.onnx", "tokens.txt", "VoiceNotices.txt",
    "sherpa-onnx.dll", "sherpa-onnx-c-api.dll", "onnxruntime.dll",
    "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll",
    "WebView2Loader.dll", "LICENSE.txt",
)
MAX_PACKAGE = 256 * 1024 * 1024
MAX_UNPACKED = 512 * 1024 * 1024
BASELINE = (216425472, "235648bc23bcdefcaec39dce0696afa76aff05d48128a1521799bdba26d00f45")
LOCAL = struct.Struct("<4s5H3I2H")
END = struct.Struct("<4s4H2IH")


def require(condition, message):
    if not condition:
        raise ValueError(message)


def package_range(pe, version):
    """Locate the single length-prefixed CLI resource emitted by build.ps1."""
    def read(fmt, pos):
        require(0 <= pos <= len(pe) - struct.calcsize("<" + fmt), "Truncated PE header")
        return struct.unpack_from("<" + fmt, pe, pos)

    require(pe[:2] == b"MZ", "Missing MZ header")
    header, = read("I", 60)
    magic, machine, count, opt_len = read("4sHH12xH", header)
    require(magic == b"PE\0\0" and machine == 0x8664 and 1 <= count <= 96, "Expected x64 PE")
    opt = header + 24
    require(opt_len >= 232 and read("H", opt)[0] == 0x20B and read("I", opt + 108)[0] >= 15,
            "Missing PE32+ data directories")
    sections = []
    for i in range(count):
        rva, length, start = read("12x3I", opt + opt_len + i * 40)
        require(start + length <= len(pe), "Truncated PE section")
        sections.append((rva, start, length))

    def offset(rva, length):
        matches = [start + rva - base for base, start, span in sections
                   if length > 0 and base <= rva and rva + length <= base + span]
        require(len(matches) == 1, "Invalid PE resource range")
        return matches[0]

    # Check the Windows file version actually used by the update client.
    resource_rva, resource_size = read("II", opt + 112 + 2 * 8)
    resource = offset(resource_rva, resource_size)
    fixed = pe.find(b"\xbd\x04\xef\xfe\x00\x00\x01\x00", resource, resource + resource_size)
    require(fixed >= 0 and fixed + 52 <= resource + resource_size, "Missing VS_FIXEDFILEINFO")
    high, low = read("II", fixed + 8)
    require((high >> 16, high & 65535, low >> 16, low & 65535) == (*map(int, version.split(".")), 0),
            "Installer version mismatch")

    cli_rva, cli_size = read("II", opt + 112 + 14 * 8)
    cli = offset(cli_rva, cli_size)
    require(cli_size >= 72 and read("I", cli)[0] == 72, "Invalid CLI header")
    rva, span = read("II", cli + 24)
    prefix = offset(rva, span)
    size, = read("I", prefix)
    require(size >= END.size and size + 4 == span, "Unexpected managed resource layout")
    return prefix + 4, prefix + 4 + size


def verify_block(data, item, start):
    """Stream both hashes, enforcing decoded size even on the final chunk."""
    packed = hashlib.sha256()
    original = hashlib.sha256()
    decoder = zlib.decompressobj(-zlib.MAX_WBITS)
    crc = size = 0
    end = start + item.compress_size
    for pos in range(start, end, 65536):
        block = data[pos:min(pos + 65536, end)]
        packed.update(block)
        while block:
            chunk = decoder.decompress(block, min(1024 * 1024, item.file_size - size + 1))
            require(not decoder.unused_data, "Trailing deflate bytes: " + item.filename)
            block = decoder.unconsumed_tail
            size += len(chunk)
            require(size <= item.file_size, "Deflate size exceeds declaration: " + item.filename)
            original.update(chunk)
            crc = zlib.crc32(chunk, crc)
    require(decoder.eof and size == item.file_size and crc == item.CRC,
            "Invalid deflate stream, size or CRC: " + item.filename)
    return dict(name=item.filename, offset=start, compressed=item.compress_size,
                size=size, sha256=original.hexdigest(), packedSha256=packed.hexdigest())


def archive_index(data, origin):
    # data ends exactly at the managed resource boundary. ZipFile accounts
    # for the PE prefix, so ZipInfo.header_offset is already EXE-relative.
    end = len(data) - END.size
    require(0 <= origin < end, "Missing ZIP resource")
    sig, disk, cd_disk, count, total, cd_size, cd_rel, comment = END.unpack_from(data, end)
    require(sig == b"PK\x05\x06" and disk == cd_disk == comment == 0 and
            len(FILES) <= count == total <= 64 and cd_size <= 256 * 1024 and
            origin + cd_rel + cd_size == end, "Invalid or oversized ZIP directory")
    directory = origin + cd_rel
    records = {}
    seen = set()
    cursor = origin
    with zipfile.ZipFile(data) as archive:
        entries = sorted(archive.infolist(), key=lambda i: i.header_offset)
        require(len(entries) == count and sum(i.file_size for i in entries) <= MAX_UNPACKED,
                "Unexpected file count or total size")
        for entry in entries:
            name = entry.filename
            require(entry.orig_filename == name and re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_.-]{0,126}", name)
                    and not name.endswith(".") and not re.fullmatch(
                        r"CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9]", name.split(".")[0], re.I)
                    and not stat.S_ISLNK(entry.external_attr >> 16), "Unsafe ZIP member name")
            require(name.lower() not in seen, "Duplicate ZIP member: " + name)
            seen.add(name.lower())
            require(entry.compress_type == 8 and entry.flag_bits in (0, 0x800) and
                    0 < entry.compress_size <= MAX_PACKAGE and 0 < entry.file_size <= MAX_PACKAGE,
                    "Unsupported ZIP member or size: " + name)
            require(cursor == entry.header_offset and cursor + LOCAL.size <= directory,
                    "ZIP members overlap or contain gaps")
            header = LOCAL.unpack_from(data, cursor)
            magic, _, flags, method, _, _, crc, packed, raw, n, extra = header
            cursor += LOCAL.size
            require(magic == b"PK\x03\x04" and flags == entry.flag_bits and method == 8 and
                    (crc, packed, raw) == (entry.CRC, entry.compress_size, entry.file_size) and
                    data[cursor:cursor + n] == name.encode("ascii"), "ZIP local header mismatch: " + name)
            start = cursor + n + extra
            cursor = start + packed
            require(cursor <= directory, "ZIP data out of range")
            records[name] = verify_block(data, entry, start)
    require(cursor == directory and all(name in records for name in FILES), "Incomplete baseline ZIP")
    return [records[name] for name in FILES]


def make_index(installer, version, expected):
    require(re.fullmatch(r"(?:0|[1-9]\d{0,4})(?:\.(?:0|[1-9]\d{0,4})){2}", version, re.ASCII),
            "Expected a three-part version")
    require(re.fullmatch(r"[0-9A-Fa-f]{64}", expected), "Expected the trusted full installer SHA-256")
    with Path(installer).open("rb") as source:
        size = os.fstat(source.fileno()).st_size
        require(0 < size <= MAX_PACKAGE, "Invalid installer size")
        if version == "0.2.3":
            require((size, expected.lower()) == BASELINE, "Expected the original 0.2.3 release")
        with mmap.mmap(source.fileno(), 0, access=mmap.ACCESS_READ) as pe:
            digest = hashlib.sha256(pe).hexdigest()
            require(digest == expected.lower(), "Installer SHA-256 mismatch")
            origin, end = package_range(pe, version)
            with mmap.mmap(source.fileno(), end, access=mmap.ACCESS_READ) as data:
                files = archive_index(data, origin)
            require(os.fstat(source.fileno()).st_size == size and hashlib.sha256(pe).hexdigest() == digest,
                    "Installer changed during verification")
    return dict(version=version, size=size, sha256=digest, files=files)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--installer", required=True, type=Path)
    parser.add_argument("--version", required=True)
    parser.add_argument("--sha256", required=True, help="Pinned digest of the complete installer")
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--check", action="store_true", help="Check an existing index without writing")
    args = parser.parse_args()
    try:
        out = args.output
        require(out.suffix.lower() == ".json" and out.name.lower() != "latest.json" and
                out.resolve() != args.installer.resolve(), "Choose a separate index .json file")
        index = make_index(args.installer, args.version, args.sha256)
        encoded = (json.dumps(index, indent=2) + "\n").encode("utf-8")
        if args.check:
            require(out.stat().st_size == len(encoded) and out.read_bytes() == encoded, "Index mismatch")
        else:
            path = None
            try:
                with tempfile.NamedTemporaryFile(dir=out.parent, delete=False) as temp:
                    path = Path(temp.name)
                    temp.write(encoded)
                    temp.flush()
                    os.fsync(temp.fileno())
                os.replace(path, out)
            finally:
                if path is not None:
                    path.unlink(missing_ok=True)
        print(f"OK {index['version']} | {index['size']} bytes | {len(index['files'])} verified ranges")
    except (ValueError, OSError, NotImplementedError, struct.error, zipfile.BadZipFile, zlib.error) as exc:
        parser.error(str(exc))


if __name__ == "__main__":
    main()
