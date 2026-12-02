#!/usr/bin/env python3
"""Fail hard if proprietary Season 9 pack inputs or derived s9 cache/theme outputs appear in a staging dir or archive."""

from __future__ import annotations

import io
import os
import sys
import zipfile
from pathlib import Path

FORBIDDEN_EXTS = {".ozd", ".ozg", ".dds", ".gfx"}
FORBIDDEN_SEGMENTS = ("s9_cache/", "data/interface/rmlui/themes/s9/")


def is_forbidden_relpath(rel_path: str) -> bool:
    norm = rel_path.replace("\\", "/").lower()
    for seg in FORBIDDEN_SEGMENTS:
        if seg in norm:
            return True
    _, ext = os.path.splitext(norm)
    return ext in FORBIDDEN_EXTS


def scan_zip_bytes(data: bytes, prefix: str, leaks: list[str]) -> None:
    with zipfile.ZipFile(io.BytesIO(data)) as zf:
        for info in zf.infolist():
            if info.is_dir():
                continue
            entry_path = f"{prefix}!/{info.filename}"
            if is_forbidden_relpath(info.filename):
                leaks.append(entry_path)
            elif info.filename.lower().endswith(".zip"):
                scan_zip_bytes(zf.read(info.filename), entry_path, leaks)


def scan_target(target: Path) -> list[str]:
    leaks: list[str] = []
    if target.is_dir():
        for root, _, files in os.walk(target):
            for name in files:
                full = Path(root) / name
                rel = full.relative_to(target).as_posix()
                if is_forbidden_relpath(rel):
                    leaks.append(str(full))
                elif name.lower().endswith(".zip"):
                    scan_zip_bytes(full.read_bytes(), str(full), leaks)
    elif target.is_file() and target.name.lower().endswith(".zip"):
        scan_zip_bytes(target.read_bytes(), str(target), leaks)
    else:
        raise FileNotFoundError(f"Target not found or unsupported: {target}")
    return leaks


def main(argv: list[str]) -> int:
    if len(argv) < 2:
        print("Usage: check-s9-leak.py <dir-or-zip> [...]", file=sys.stderr)
        return 2
    all_leaks: list[str] = []
    for raw in argv[1:]:
        all_leaks.extend(scan_target(Path(raw)))
    if all_leaks:
        print("ERROR: Season 9 proprietary/derived assets leaked into package:", file=sys.stderr)
        for item in all_leaks:
            print(f"  {item}", file=sys.stderr)
        return 1
    print(f"S9 leak guard OK ({len(argv) - 1} target(s) checked)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
