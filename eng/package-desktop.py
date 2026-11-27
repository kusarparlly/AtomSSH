"""Package a published, self-contained AtomSSH desktop for its native launcher."""
import argparse
import io
import json
import plistlib
import struct
import tarfile
import zipfile
from pathlib import Path


def mac_icon():
    icons = Path(__file__).resolve().parents[1] / "docs/design/atomssh/icon"
    blocks = []
    for size, tag in [(16, b"icp4"), (32, b"icp5"), (128, b"ic07"), (256, b"ic08")]:
        data = (icons / f"logo-{size}.png").read_bytes()
        blocks.append(tag + struct.pack(">I", len(data) + 8) + data)
    body = b"".join(blocks)
    return b"icns" + struct.pack(">I", len(body) + 8) + body


def add_bytes(archive, path, data):
    entry = tarfile.TarInfo(path)
    entry.size = len(data)
    entry.mode = 0o644
    archive.addfile(entry, io.BytesIO(data))


def package(runtime, published, output):
    executable = "AtomSSH.Desktop.exe" if runtime == "win-x64" else "AtomSSH.Desktop"
    if not (published / executable).is_file():
        raise ValueError(f"Missing launcher for {runtime}")
    deps = json.loads((published / "AtomSSH.Desktop.deps.json").read_text(encoding="utf-8-sig"))
    if not deps["runtimeTarget"]["name"].endswith("/" + runtime):
        raise ValueError(f"Published architecture differs from {runtime}")
    version = next(name.split("/", 1)[1] for name in deps["libraries"] if name.startswith("AtomSSH.Desktop/"))
    files = sorted(path for path in published.rglob("*") if path.is_file())
    output.mkdir(parents=True, exist_ok=True)
    if runtime == "win-x64":
        target = output / f"AtomSSH-{runtime}.zip"
        with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED) as archive:
            for path in files:
                archive.write(path, "AtomSSH/" + path.relative_to(published).as_posix())
    else:
        target = output / f"AtomSSH-{runtime}.tar.gz"
        prefix = "AtomSSH.app/Contents/MacOS/" if runtime == "osx-arm64" else "AtomSSH/"
        with tarfile.open(target, "w:gz") as archive:
            if runtime == "osx-arm64":
                plist = {"CFBundleName": "AtomSSH", "CFBundleDisplayName": "AtomSSH",
                         "CFBundleIdentifier": "com.atomssh.desktop", "CFBundlePackageType": "APPL",
                         "CFBundleExecutable": executable, "CFBundleIconFile": "AtomSSH.icns",
                         "CFBundleShortVersionString": version, "CFBundleVersion": version}
                add_bytes(archive, "AtomSSH.app/Contents/Info.plist", plistlib.dumps(plist))
                add_bytes(archive, "AtomSSH.app/Contents/Resources/AtomSSH.icns", mac_icon())
            for path in files:
                entry = archive.gettarinfo(str(path), prefix + path.relative_to(published).as_posix())
                entry.mode = 0o755 if path.name == executable or path.suffix in (".so", ".dylib") else 0o644
                with path.open("rb") as source:
                    archive.addfile(entry, source)
    print(target)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("runtime", choices=["win-x64", "linux-x64", "osx-arm64"])
    parser.add_argument("published", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    package(args.runtime, args.published, args.output)
