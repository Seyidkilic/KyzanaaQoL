"""Build the Thunderstore package: release/KyzanaaQoL-<version>.zip

Usage (from the project folder):
    dotnet build -c Release
    python package.py

Zip layout (paths always use forward slashes):
    manifest.json
    README.md
    CHANGELOG.md
    icon.png
    plugins/KyzanaaQoL.dll
"""
import json
import struct
import sys
import zlib
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent
DLL = ROOT / "bin" / "Release" / "KyzanaaQoL.dll"
ICON = ROOT / "icon.png"


def make_icon(path: Path) -> None:
    """Writes a plain 256x256 PNG icon (Thunderstore requires exactly 256x256)."""
    size = 256
    rows = []
    for y in range(size):
        row = bytearray([0])  # filter type 0
        for x in range(size):
            dx, dy = x - 127.5, y - 127.5
            r2 = dx * dx + dy * dy
            if r2 < 110 ** 2:
                # teal disc with a lighter "K"-ish diagonal band
                band = abs((x - 70) - abs(y - 128) * 0.9) < 14 or (70 <= x <= 92 and 60 <= y <= 196)
                row += bytes((240, 240, 240, 255)) if band else bytes((40, 150, 140, 255))
            elif r2 < 120 ** 2:
                row += bytes((20, 60, 60, 255))
            else:
                row += bytes((0, 0, 0, 0))
        rows.append(bytes(row))

    def chunk(tag: bytes, data: bytes) -> bytes:
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    png = b"\x89PNG\r\n\x1a\n"
    png += chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(b"".join(rows), 9))
    png += chunk(b"IEND", b"")
    path.write_bytes(png)


def main() -> int:
    manifest = json.loads((ROOT / "manifest.json").read_text(encoding="utf-8"))
    name, version = manifest["name"], manifest["version_number"]

    if not DLL.exists():
        print(f"Missing {DLL.relative_to(ROOT).as_posix()} - run 'dotnet build -c Release' first.", file=sys.stderr)
        return 1
    if not ICON.exists():
        make_icon(ICON)

    out_dir = ROOT / "release"
    out_dir.mkdir(exist_ok=True)
    out = out_dir / f"{name}-{version}.zip"

    entries = {
        "manifest.json": ROOT / "manifest.json",
        "README.md": ROOT / "README.md",
        "CHANGELOG.md": ROOT / "CHANGELOG.md",
        "icon.png": ICON,
        "plugins/KyzanaaQoL.dll": DLL,
    }
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as zf:
        for arcname, src in entries.items():
            zf.write(src, arcname.replace("\\", "/"))

    with zipfile.ZipFile(out) as zf:
        names = zf.namelist()
    assert all("\\" not in n for n in names), names
    print(f"Wrote {out.relative_to(ROOT).as_posix()}:")
    for n in names:
        print(f"  {n}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
