"""Tests for the forced release command. Uses only temporary test keys and data."""
import base64
import hashlib
import io
import json
import sys
import tempfile
import unittest
from pathlib import Path

from cryptography.exceptions import InvalidSignature
from cryptography.hazmat.backends import default_backend
from cryptography.hazmat.primitives import hashes
from cryptography.hazmat.primitives.asymmetric import padding, rsa

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'tools'))
import receive

def b64(s):
    return base64.b64encode(s).decode('ascii')


class ReleaseTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.private = rsa.generate_private_key(public_exponent=65537, key_size=3072, backend=default_backend())

    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.public = self.root / "public"
        self.staging = self.root / "staging"
        self.public.mkdir()
        self.staging.mkdir()
        self.latest = self.public / 'latest.json'
        modulus = b64(self.private.public_key().public_numbers().n.to_bytes(384, 'big'))
        (self.root / 'public.xml').write_text('<RSAKeyValue><Modulus>' + modulus +
            '</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>', encoding='ascii')
        self.data = b'MZ' + b'test' * 200000
        self.digest = hashlib.sha256(self.data).hexdigest()
        self.first = self.bundle('0.2.1')

    def bundle(self, version, data=None, tamper=False):
        if data is None:
            data = self.data
        info = dict(schema="shixi.windows-x64.1", version=version, size=len(data),
                    notes='测试', sha256=hashlib.sha256(data).hexdigest())
        payload = json.dumps(info, ensure_ascii=False).encode()
        sig = self.private.sign(payload, padding.PKCS1v15(), hashes.SHA256())
        wrapped = json.dumps(dict(payload=b64(payload + (b' ' if tamper else b'')), signature=b64(sig))).encode()
        return base64.b64encode(wrapped) + b'\n'

    def call(self, cmd, body=b''):
        return receive.receive(cmd, io.BytesIO(body), self.root)

    def test_two_phases(self):
        self.assertEqual(self.call('status'), 'SHIXI ready none')
        with self.assertRaises(ValueError):
            self.call('publish', self.first)
        self.assertEqual(self.call('stage', self.first + self.data), 'SHIXI staged 0.2.1 ' + self.digest)
        self.assertFalse(self.latest.exists())
        self.assertEqual(self.call('publish', self.first), 'SHIXI published 0.2.1 ' + self.digest)
        self.assertEqual(self.latest.read_bytes(), base64.b64decode(self.first))
        self.assertEqual(self.call('status'), 'SHIXI ready 0.2.1')
        self.call('stage', self.first + self.data)
        self.call('publish', self.first)
        with self.assertRaises(ValueError):
            self.call('stage', self.bundle('0.2.0') + self.data)
        with self.assertRaises(ValueError):
            self.call('stage', self.bundle('0.2.1', b'MZ2') + b'MZ2')
        second = self.bundle('0.2.2')
        self.call('stage', second + self.data)
        self.assertEqual(self.call('status'), 'SHIXI ready 0.2.1')
        self.call('publish', second)
        self.assertEqual(self.call('status'), 'SHIXI ready 0.2.2')
        self.assertEqual(list(self.staging.iterdir()), [])

    def test_no_partial_publication(self):
        for data in [self.data[:-1], self.data+b'x', self.data[:-1]+b'!', b'']:
            with self.assertRaises(ValueError):
                self.call('stage', self.first + data)
        with self.assertRaises(InvalidSignature):
            self.call('stage', self.bundle('0.3.0', tamper=True) + self.data)
        for version in ['../x', '0.3.0.exe', '02.0.0', '0.3.65536']:
            with self.assertRaises(ValueError):
                self.call('stage', self.bundle(version) + self.data)
        for cmd in ['', 'shell', 'status && echo foo', 'stage ../x']:
            with self.assertRaises(ValueError):
                self.call(cmd, self.first + self.data)
        for line in [b'?', b'a' * 60000, b'\n', self.first[:-1]]:
            with self.assertRaises(ValueError):
                self.call('stage', line)
        self.assertEqual(list(self.public.iterdir()), [])
        self.assertEqual(list(self.staging.iterdir()), [])

    def test_staged_bytes_verified_again(self):
        self.call('stage', self.first + self.data)
        (self.public / 'ShixiSetup-0.2.1.exe').write_bytes(self.data[:-1]+b'!')
        with self.assertRaises(ValueError):
            self.call('publish', self.first)
        self.assertFalse(self.latest.exists())


if __name__ == '__main__':
    unittest.main()
