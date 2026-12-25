#!/usr/bin/env python3
"""C1 CI guard: verify HNMO-client.zip contains no leftover original project names or launcher strings."""
from __future__ import annotations

import argparse
import sys
import zipfile
from pathlib import Path

FORBIDDEN_ENTRY_PARTS = (
    "main.exe",
    "muerror.log",
    "mumainicon",
    "rocket_16x",
)

FORBIDDEN_UI_STRINGS = (
    "MU Game Client Launcher",
    "main.exe Path:",
    "Launch Client",
    "127.127.127.127",
    "Configure Connection",
    "Server-Address:",
)


def scan_bytes_for_strings(data: bytes, source: str) -> list[str]:
    violations: list[str] = []
    for needle in FORBIDDEN_UI_STRINGS:
        if needle.encode("utf-8") in data or needle.encode("utf-16-le") in data:
            violations.append(f"{source}: forbidden UI string '{needle}'")
    return violations


def check_zip(zip_path: Path) -> list[str]:
    violations: list[str] = []
    with zipfile.ZipFile(zip_path, "r") as zf:
        for info in zf.infolist():
            if info.is_dir():
                continue
            lower = info.filename.replace("\\", "/").lower()
            base = Path(lower).name
            if (
                lower.startswith("fonts/")
                or "/fonts/" in lower
                or lower.endswith((".ttf", ".otf"))
                or base in ("hnmoicon.png", "hnmo.ico")
            ):
                violations.append(f"{zip_path.name}: forbidden loose font/icon entry '{info.filename}'")
                continue
            for bad in FORBIDDEN_ENTRY_PARTS:
                if base == bad or bad in lower:
                    violations.append(f"{zip_path.name}: forbidden entry '{info.filename}'")
                    break
            if base in ("readme.txt", "hnmo launcher.exe", "hnmo.exe"):
                violations.extend(scan_bytes_for_strings(zf.read(info.filename), info.filename))
    return violations


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("zip_file", type=Path, help="Path to HNMO-client.zip")
    args = parser.parse_args(argv)

    violations = check_zip(args.zip_file)
    if violations:
        for v in violations:
            print(f"::error::{v}", file=sys.stderr)
        return 1

    print(f"OK: {args.zip_file.name} passed C1 HNMO-only name guard.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
