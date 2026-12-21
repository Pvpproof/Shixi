"""Offline tests for the Shixi repair index, without installing or extracting anything."""

import hashlib
import io
from pathlib import Path
import struct
import sys
import unittest
import warnings
import zipfile
import zlib

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
import make_repair_index as index


class Image(bytes):
    """A seekable buffer with the same read interface as the mapped EXE."""

    def __init__(self, data):
        stream = io.BytesIO(data)
        self.read, self.seek, self.tell = stream.read, stream.seek, stream.tell


PREFIX = b"MZPK\3\4 unrelated prefix " * 17
CONTENT = {name: (name + "\n").encode("ascii") for name in index.FILES}
CONTENT["model.int8.onnx"] = bytes(2400000)  # More than one bounded decompression output.


def package(extra=(), method=8, names=index.FILES):
    sink = io.BytesIO()
    sink.write(PREFIX)
    # Resource offsets in the central directory are relative to the ZIP.
    body = io.BytesIO()
    with zipfile.ZipFile(body, "w") as archive:
        for name in (*names, *extra):
            info = zipfile.ZipInfo(name)
            info.extra = struct.pack("<HH4s", 0xCAFE, 4, b"test")
            archive.writestr(info, CONTENT.get(name, b"app"), compress_type=method)
    sink.write(body.getvalue())
    return bytearray(sink.getvalue())


def parse(data):
    return index.archive_index(Image(data), len(PREFIX))


class IndexTests(unittest.TestCase):
    def test_absolute_raw_ranges(self):
        data = package(("Shixi.exe",), names=tuple(reversed(index.FILES)))
        rows = parse(data)
        self.assertEqual([row["name"] for row in rows], list(index.FILES))
        for row in rows:
            start = row["offset"]
            packed = data[start:start + row["compressed"]]
            decoded = zlib.decompress(packed, -15)
            self.assertEqual(decoded, CONTENT[row["name"]])
            self.assertEqual(hashlib.sha256(packed).hexdigest(), row["packedSha256"])
            self.assertEqual(hashlib.sha256(decoded).hexdigest(), row["sha256"])
            self.assertEqual(len(decoded), row["size"])

    def test_unsafe_paths_and_aliases(self):
        with warnings.catch_warnings():
            warnings.simplefilter("ignore", UserWarning)  # Deliberate duplicate.
            for extra in ("tokens.txt", "TOKENS.TXT", "../bad", "C:bad", "foo/bar",
                          "foo\\bar", "/absolute", "NUL.txt", "aux", "a.", "a ", "d:stream"):
                with self.subTest(extra=extra), self.assertRaises(ValueError):
                    parse(package((extra,)))

    def test_missing_member_method_and_entry_limit(self):
        for data in (package(names=index.FILES[1:]), package(method=0),
                     package(tuple("file%d" % i for i in range(55)))):
            with self.assertRaises(ValueError):
                parse(data)

    def test_corruption_is_rejected(self):
        data = package()
        first = parse(data)[0]["offset"]
        for position in (0, len(PREFIX), len(PREFIX) + 8, len(PREFIX) + 30, first, -1):
            broken = data.copy()
            broken[position] ^= 1
            if not position:
                with self.assertRaises(ValueError):
                    index.package_range(broken, "0.2.3")
            else:
                with self.subTest(position=position), self.assertRaises((ValueError, zlib.error)):
                    parse(broken)
        with self.assertRaises(ValueError):
            parse(data[:-1])

    def test_lengths_and_crc_even_when_headers_agree(self):
        for field, central_field, value in ((22, 24, 1), (22, 24, index.MAX_PACKAGE + 1),
                                             (14, 16, 0), (18, 20, 0x7FFFFFFF)):
            data = package()
            cd = len(PREFIX) + index.END.unpack_from(data, len(data)-index.END.size)[6]
            struct.pack_into("<I", data, len(PREFIX) + field, value)
            struct.pack_into("<I", data, cd + central_field, value)
            with self.subTest(field=field, value=value), self.assertRaises(ValueError):
                parse(data)

    def test_wrong_expectations(self):
        for version, digest in (("0.2.3", "0" * 64), ("0.2.4", "0" * 64),
                                ("0.2.4", "invalid"), ("0.02.4", "a" * 64)):
            with self.assertRaises(ValueError):
                index.make_index(__file__, version, digest)


if __name__ == "__main__":
    unittest.main()
