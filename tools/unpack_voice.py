"""Read only the two pinned runtime DLLs without invoking external bzip2 on CI."""
from pathlib import Path
import shutil
import sys
import tarfile


def unpack(archive, release):
    # BundleSpeech.ps1 checks the full archive before this step and both DLLs afterwards.
    output = Path("build/app")
    with tarfile.open(archive, "r:bz2") as bundle:
        for name in ("onnxruntime.dll", "sherpa-onnx-c-api.dll"):
            member = bundle.getmember(f"{release}/lib/{name}")
            if not member.isfile():
                raise ValueError(f"Expected a regular file for {name}")
            with bundle.extractfile(member) as source, (output / name).open("wb") as target:
                shutil.copyfileobj(source, target)


if __name__ == "__main__":
    unpack(*sys.argv[1:])
