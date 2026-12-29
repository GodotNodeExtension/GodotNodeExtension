#!/usr/bin/env python3
"""Unpack the SWF libraries from a kisekae AIR package.

The AIR file is a ZIP archive. Only its ``k_kisekae2_swf`` directory is needed by the
importer; extracting that directory into a working area keeps the original download
read-only and gives every extracted library a hash we can record in build reports.

Usage:
    python Tools/PaperDoll/kisekae_air.py <kisekae.air> <output-directory>
"""

from __future__ import annotations

import hashlib
import zipfile
from pathlib import Path


SWF_PREFIX = "k_kisekae2_swf/"


def extract_swfs(air_path: Path, output_dir: Path) -> list[tuple[str, str]]:
    """Extract the embedded SWF directory and return ``(name, sha256)`` sorted by name."""
    output_dir.mkdir(parents=True, exist_ok=True)
    extracted: list[tuple[str, str]] = []
    with zipfile.ZipFile(air_path) as archive:
        for entry in archive.infolist():
            if entry.is_dir() or not entry.filename.startswith(SWF_PREFIX):
                continue
            relative = entry.filename[len(SWF_PREFIX):]
            if "/" in relative or not relative.lower().endswith(".swf"):
                continue
            payload = archive.read(entry)
            target = output_dir / relative
            target.write_bytes(payload)
            extracted.append((relative, hashlib.sha256(payload).hexdigest()))
    extracted.sort(key=lambda item: item[0])
    return extracted


def main() -> int:
    import argparse

    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("air", type=Path, help="the downloaded kisekae .air package")
    parser.add_argument("output", type=Path, help="working directory for extracted SWFs")
    args = parser.parse_args()

    libraries = extract_swfs(args.air.resolve(), args.output.resolve())
    for name, digest in libraries:
        print(f"{digest}  {name}")
    print(f"extracted {len(libraries)} SWF libraries to {args.output}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
