"""Audit Windows x64 dependencies without loading any of the target binaries.

Run after building, from the repository root:
    python tests/windows_imports.py [--bootstrap dist/ShixiUpdate-0.2.6.exe]

Checks regular/delay imports and managed references. Arbitrary LoadLibrary calls
are outside the scope of a static import check.
"""

import argparse
from pathlib import Path
import struct
import sys


# Allow only known inbox Windows 10/11 components. Do not infer availability
# from the developer machine's System32, PATH, or installed VC redistributables.
WINDOWS = set("""
    kernel32.dll user32.dll advapi32.dll ole32.dll oleaut32.dll comctl32.dll
    shell32.dll gdi32.dll crypt32.dll wintrust.dll winhttp.dll version.dll
    shlwapi.dll bcrypt.dll winmm.dll dwmapi.dll winsqlite3.dll dbghelp.dll
    setupapi.dll dxgi.dll api-ms-win-core-path-l1-1-0.dll msvcrt.dll ucrtbase.dll
    api-ms-win-crt-environment-l1-1-0.dll api-ms-win-crt-heap-l1-1-0.dll
    api-ms-win-crt-math-l1-1-0.dll api-ms-win-crt-private-l1-1-0.dll
    api-ms-win-crt-runtime-l1-1-0.dll api-ms-win-crt-stdio-l1-1-0.dll
    api-ms-win-crt-string-l1-1-0.dll
""".split())
FRAMEWORK = set("""
    mscorlib Microsoft.CSharp System System.Core System.Drawing
    System.Web.Extensions System.Windows.Forms
""".lower().split())

NATIVE = {"WebView2Loader.dll", "sherpa-onnx-c-api.dll", "onnxruntime.dll"}
MANAGED = {"Shixi.exe", "Shixi.Speech.exe", "Microsoft.Web.WebView2.Core.dll",
           "Microsoft.Web.WebView2.WinForms.dll", "sherpa-onnx.dll"}
OPTIONAL = {"Shixi.Remove.exe", "DesktopSmoke.exe"}  # Absent in -AppOnly builds.
BUNDLED = {name.lower() for name in NATIVE}
ASSEMBLIES = {Path(name).stem.lower() for name in MANAGED if name.endswith(".dll")}


def require(ok, reason):
    if not ok:
        raise ValueError(reason)


class PE:
    def __init__(self, data):
        self.data = data
        require(data[:2] == b"MZ", "missing MZ header")
        pe = self.u32(60)
        require(data[pe:pe+4] == b"PE\0\0", "missing PE signature")
        machine, sections = struct.unpack_from("<HH", data, pe + 4)
        opt = pe + 24
        end = opt + self.u16(pe + 20)
        self.dll = bool(self.u16(pe + 22) & 0x2000)
        self.x64 = (machine, self.u16(opt)) == (0x8664, 0x20b)
        require(self.x64 or (machine, self.u16(opt)) == (0x14c, 0x10b),
                "expected AMD64 or IL-only AnyCPU")
        self.base = (struct.unpack_from("<Q", data, opt + 24)[0]
                     if self.x64 else self.u32(opt + 28))
        self.dirs = opt + (112 if self.x64 else 96)
        self.count = self.u32(self.dirs - 4)
        require(self.dirs + self.count * 8 <= end and 0 < sections <= 96,
                "invalid PE directory count or section count")
        self.sections = [struct.unpack_from("<III", data, end + i * 40 + 12)
                         for i in range(sections)]  # RVA, size on disk, file offset
        self.clr, size = self.directory(14)
        require(not self.clr or size >= 72, "truncated CLR header")

    def u16(self, p):
        return struct.unpack_from("<H", self.data, p)[0]

    def u32(self, p):
        return struct.unpack_from("<I", self.data, p)[0]

    def locate(self, rva, size=1):
        for start, length, raw in self.sections:
            if start <= rva and rva + size <= start + length:
                pos = raw + rva - start
                require(pos + size <= len(self.data), "truncated PE section")
                return pos
        raise ValueError("unmapped RVA 0x%x" % rva)

    def directory(self, index):
        if index >= self.count:
            return 0, 0
        rva, size = struct.unpack_from("<II", self.data, self.dirs + index * 8)
        if not rva and not size:
            return 0, 0
        require(rva and size, "incomplete PE data directory")
        return self.locate(rva, size), size

    def string(self, p):
        end = self.data.find(b"\0", p, p + 512)
        require(end > p, "invalid dependency name")
        return self.data[p:end].decode("ascii").lower()

    def imports(self, delay=False):
        start, size = self.directory(13 if delay else 1)
        if not size:
            return
        desc = struct.Struct("<8I" if delay else "<5I")
        for off in range(start, start + size - desc.size + 1, desc.size):
            entry = desc.unpack_from(self.data, off)
            if not any(entry):
                return
            if delay:  # Old delay descriptors store virtual addresses instead of RVAs.
                require(entry[0] in (0, 1), "invalid delay-load flags")
                rva = entry[1] if entry[0] else entry[1] - self.base
            else:
                rva = entry[3]
            yield self.string(self.locate(rva))
        raise ValueError("unterminated import directory")

    def managed_refs(self):
        """ECMA-335 II.22: ModuleRef covers P/Invoke, AssemblyRef covers .NET."""
        data = self.data
        meta = self.locate(self.u32(self.clr + 8), self.u32(self.clr + 12))
        require(data[meta:meta+4] == b"BSJB", "invalid CLR metadata")
        p = meta + 16 + self.u32(meta + 12)
        count = self.u16(p + 2)
        p += 4
        streams = {}
        for _ in range(count):
            name = self.string(p + 8)
            streams[name] = meta + self.u32(p)
            p += 8 + ((len(name) + 4) & ~3)
        t = streams.get("#~") or streams.get("#-")
        require(t and "#strings" in streams, "missing CLR tables or names")
        heaps = data[t + 6]
        mask = struct.unpack_from("<Q", data, t + 8)[0]
        rows = [0] * 64
        p = t + 24
        for i in range(64):
            if mask & (1 << i):
                rows[i] = self.u32(p)
                p += 4

        # A heap or table index is 2 or 4 bytes, depending on row counts and
        # the tag bits of a coded index. Skip tables preceding the two we read.
        def index(tag_bits, *ids):
            return 4 if max(rows[i] for i in ids) >= 1 << (16 - tag_bits) else 2

        s, g, b = (4 if heaps & bit else 2 for bit in (1, 2, 4))
        ix = [index(0, i) for i in range(64)]
        td = index(2, 2, 1, 27)
        method = index(1, 6, 10)
        attr = index(5, 6, 4, 1, 2, 8, 9, 10, 0, 14, 23, 20, 17,
                     26, 27, 32, 35, 38, 39, 40, 42, 44, 43)
        widths = [
            2+s+3*g, index(2, 0, 26, 35, 1)+2*s, 4+2*s+td+ix[4]+ix[6], ix[4],
            2+s+b, ix[6], 8+s+b+ix[8], ix[8], 4+s, ix[2]+td,
            index(3, 2, 1, 26, 6, 27)+s+b, 2+index(2, 4, 8, 23)+b,
            attr+index(3, 6, 10)+b, index(1, 4, 8)+b, 2+index(2, 2, 6, 32)+b,
            6+ix[2], 4+ix[4], b, ix[2]+ix[20], ix[20], 2+s+td, ix[2]+ix[23],
            ix[23], 2+s+b, 2+ix[6]+index(1, 20, 23), ix[2]+2*method, s, b,
            2+index(1, 4, 6)+s+ix[26], 4+ix[4], 8, 4, 16+b+2*s, 4, 12, 12+2*b+2*s,
        ]

        def names(table, offset):
            first = p + sum(n * width for n, width in zip(rows[:table], widths))
            width = widths[table]
            last = first + rows[table] * width
            require(last <= len(data), "truncated CLR references")
            read = self.u16 if s == 2 else self.u32
            return {self.string(streams["#strings"] + read(pos + offset))
                    for pos in range(first, last, width)}

        return names(26, 0), names(35, 12 + b)


def check(data, *, managed=False, dll=False, bootstrap=False, smoke=False):
    pe = PE(data)
    require(bool(pe.clr) == managed,
            "unexpected CLR header" if pe.clr else "missing expected CLR header")
    require(pe.dll == dll, "EXE/DLL type mismatch")
    if not pe.x64:
        require(managed and dll and pe.u32(pe.clr + 16) & 3 == 1,
                "x86-only PE cannot run in this x64 process")

    normal, delayed = set(pe.imports()), set(pe.imports(delay=True))
    allowed = WINDOWS if bootstrap else WINDOWS | BUNDLED
    if managed:
        allowed = allowed | {"mscoree.dll"}
        modules, references = pe.managed_refs()
        modules = {name if name.endswith(".dll") else name + ".dll" for name in modules}
        framework = FRAMEWORK | ({"system.speech"} if smoke else set())
        for name in sorted(references - framework - ASSEMBLIES):
            raise ValueError("unbundled .NET assembly " + name)
    else:
        require(normal, "missing native import table")
        modules = set()

    for kind, imports in (("import", normal), ("delay import", delayed), ("P/Invoke", modules)):
        for name in sorted(imports - allowed):
            raise ValueError("unexpected %s: %s" % (kind, name))
    return normal | delayed | modules


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--bootstrap", type=Path, help="also require a standalone native x64 EXE")
    args = parser.parse_args()
    folder = Path("build/app")
    targets = [(folder / name, False) for name in sorted(NATIVE | MANAGED | OPTIONAL)
               if name not in OPTIONAL or (folder / name).exists()]
    if args.bootstrap:
        targets.append((args.bootstrap, True))
    failures = 0
    for path, bootstrap in targets:
        try:
            imports = check(path.read_bytes(), bootstrap=bootstrap,
                            managed=not bootstrap and path.name not in NATIVE,
                            dll=not bootstrap and path.suffix == ".dll",
                            smoke=not bootstrap and path.name == "DesktopSmoke.exe")
            print("PASS %s: %s" % (path.name, ", ".join(sorted(imports)) or "managed only"))
        except (OSError, ValueError, IndexError, struct.error) as exc:
            failures += 1
            print("FAIL %s: %s" % (path, exc), file=sys.stderr)
    return int(failures != 0)


if __name__ == "__main__":
    sys.exit(main())
