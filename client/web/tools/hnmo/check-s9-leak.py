#!/usr/bin/env python3
"""Fail hard if proprietary Season 9 pack inputs or derived s9 cache/theme outputs appear in a package.

Targets may be folders, .zip files or HPK1 data packs (.hpk). Everything is looked into without extracting:
  - folders are walked (symlinked folders and .app bundles included);
  - .zip entries are checked by name, and zips inside zips (HNMO.zip, HNMO-macos.zip, items.zip) are opened in turn;
  - .hpk packs (client/web/bridge/DataPack.cs) have their index read: every entry's lower-case and original path.
An archive that cannot be read (corrupt zip, bad HPK1 magic/version, truncated index, entries past the end) is an
error, never a pass: the guard fails closed.

Exit status: 0 clean, 1 leak found, 2 usage error or an unreadable target/archive.
"""

from __future__ import annotations

import os
import shutil
import struct
import sys
import tempfile
import zipfile
from pathlib import Path
from typing import BinaryIO

FORBIDDEN_EXTS = {".ozd", ".ozg", ".dds", ".gfx"}
# Matched on path-component boundaries, so they hit both "Data/Interface/RmlUi/themes/s9/x" (a folder or zip) and
# "interface/rmlui/themes/s9/x" (an .hpk entry, stored relative to Data).
FORBIDDEN_SEGMENTS = ("s9_cache/", "interface/rmlui/themes/s9/")
# The s9 RmlUi theme itself is repo-authored text (client/src/bin/Data/Interface/RmlUi/themes/s9/theme.ini and
# tokens.ini, packed into interface.hpk by the Interface/RmlUi allowlist entry). Those source kinds - the only kinds
# any theme folder holds in Git - are allowed there; anything else (PNG/JSON layouts the S9 importer derives from the
# proprietary pack, raw pack files) is still a leak.
THEME_SOURCE_EXTS = {".ini", ".rcss", ".rml", ".md"}
THEME_SEGMENT = "interface/rmlui/themes/s9/"

HPK_MAGIC = b"HPK1"
HPK_VERSION = 1
HPK_HEADER_SIZE = 48
HPK_MAX_ENTRIES = 10_000_000
SPOOL_LIMIT = 64 * 1024 * 1024


class ArchiveError(Exception):
    """A target or archive that cannot be read; the guard treats it as a failure."""


# The Season 9 data folder (client/src/bin/Data_S9 in the repository, Data_S9 in a package) is where Season 9 files
# belong: the owner decided on 4 Dec 2026 that it ships with the repository and the packages. The guard keeps every
# other place, above all the Season 6.3 Data folder and its .hpk packs, free of them.
SEASON9_DATA_SEGMENT = "data_s9/"


def is_forbidden_relpath(rel_path: str) -> bool:
    norm = "/" + rel_path.replace("\\", "/").lower().lstrip("/")
    if "/" + SEASON9_DATA_SEGMENT in norm:
        return False
    _, ext = os.path.splitext(norm)
    if ext in FORBIDDEN_EXTS:
        return True
    for seg in FORBIDDEN_SEGMENTS:
        if "/" + seg in norm:
            if seg == THEME_SEGMENT and "/s9_cache/" not in norm and ext in THEME_SOURCE_EXTS:
                continue
            return True
    return False


def _read_exact(stream: BinaryIO, size: int, where: str) -> bytes:
    data = stream.read(size)
    if len(data) != size:
        raise ArchiveError(f"{where}: truncated HPK1 pack")
    return data


def scan_hpk_stream(stream: BinaryIO, total_size: int, label: str, leaks: list[str]) -> None:
    """Read an HPK1 index (DataPack.cs) and check every entry name; payloads are never read."""
    header = _read_exact(stream, HPK_HEADER_SIZE, label)
    if header[:4] != HPK_MAGIC:
        raise ArchiveError(f"{label}: not an HPK1 pack (bad magic)")
    version, count = struct.unpack_from("<II", header, 4)
    if version != HPK_VERSION:
        raise ArchiveError(f"{label}: unsupported HPK1 version {version}")
    # Smallest index entry is 2+0+2+0+8+8+1 = 21 bytes.
    if count > HPK_MAX_ENTRIES or HPK_HEADER_SIZE + 21 * count > total_size:
        raise ArchiveError(f"{label}: implausible HPK1 entry count {count}")
    pos = HPK_HEADER_SIZE
    entries = []
    for i in range(count):
        names = []
        for _ in range(2):
            (length,) = struct.unpack("<H", _read_exact(stream, 2, label))
            raw = _read_exact(stream, length, label)
            try:
                names.append(raw.decode("utf-8"))
            except UnicodeDecodeError as exc:
                raise ArchiveError(f"{label}: entry {i} has an invalid UTF-8 name") from exc
            pos += 2 + length
        offset, length = struct.unpack("<qq", _read_exact(stream, 16, label))
        _read_exact(stream, 1, label)
        pos += 17
        entries.append((names, offset, length))
    for i, (names, offset, length) in enumerate(entries):
        if offset < pos or length < 0 or offset + length > total_size:
            raise ArchiveError(f"{label}: entry {i} ({names[1]!r}) points outside the pack")
        if any(is_forbidden_relpath(name) for name in names):
            leaks.append(f"{label}!/{names[1]}")


def scan_hpk_file(path: Path, leaks: list[str]) -> None:
    try:
        size = path.stat().st_size
        with path.open("rb") as stream:
            scan_hpk_stream(stream, size, str(path), leaks)
    except OSError as exc:
        raise ArchiveError(f"{path}: cannot read ({exc})") from exc


def scan_zip_file(source: str | BinaryIO, label: str, leaks: list[str]) -> None:
    try:
        with zipfile.ZipFile(source) as zf:
            for info in zf.infolist():
                if info.is_dir():
                    continue
                name = info.filename
                entry_label = f"{label}!/{name}"
                if is_forbidden_relpath(name):
                    leaks.append(entry_label)
                    continue
                lower = name.lower()
                if lower.endswith(".zip"):
                    with zf.open(info) as inner, tempfile.SpooledTemporaryFile(max_size=SPOOL_LIMIT) as spool:
                        shutil.copyfileobj(inner, spool)
                        spool.seek(0)
                        scan_zip_file(spool, entry_label, leaks)
                elif lower.endswith(".hpk"):
                    with zf.open(info) as inner:
                        scan_hpk_stream(inner, info.file_size, entry_label, leaks)
    except ArchiveError:
        raise
    except (zipfile.BadZipFile, zipfile.LargeZipFile, NotImplementedError, RuntimeError, EOFError, OSError,
            ValueError) as exc:
        raise ArchiveError(f"{label}: unreadable zip ({exc})") from exc


def scan_target(target: Path) -> tuple[list[str], list[str]]:
    """Returns (leaks, errors)."""
    leaks: list[str] = []
    errors: list[str] = []

    def check_file(full: Path, rel: str) -> None:
        if is_forbidden_relpath(rel):
            leaks.append(str(full))
            return
        lower = full.name.lower()
        try:
            if lower.endswith(".zip"):
                scan_zip_file(str(full), str(full), leaks)
            elif lower.endswith(".hpk"):
                scan_hpk_file(full, leaks)
        except ArchiveError as exc:
            errors.append(str(exc))

    if target.is_dir():
        seen: set[str] = set()

        def on_error(exc: OSError) -> None:
            errors.append(f"{exc.filename}: cannot read folder ({exc.strerror})")

        for root, dirs, files in os.walk(target, followlinks=True, onerror=on_error):
            real = os.path.realpath(root)
            if real in seen:
                dirs[:] = []
                continue
            seen.add(real)
            for name in files:
                full = Path(root) / name
                # The target folder's own name counts, so a Data_S9 folder given directly is the Season 9 folder.
                rel = f"{target.resolve().name}/{full.relative_to(target).as_posix()}"
                if not full.exists():
                    errors.append(f"{full}: broken link")
                    continue
                check_file(full, rel)
    elif target.is_file():
        lower = target.name.lower()
        if lower.endswith(".zip") or lower.endswith(".hpk"):
            check_file(target, target.name)
        else:
            errors.append(f"{target}: unsupported target (give a folder, .zip or .hpk)")
    else:
        errors.append(f"{target}: not found")
    return leaks, errors


def main(argv: list[str]) -> int:
    if len(argv) < 2:
        print("Usage: check-s9-leak.py <dir|zip|hpk> [...]", file=sys.stderr)
        return 2
    all_leaks: list[str] = []
    all_errors: list[str] = []
    for raw in argv[1:]:
        leaks, errors = scan_target(Path(raw))
        all_leaks.extend(leaks)
        all_errors.extend(errors)
    if all_leaks:
        print("ERROR: Season 9 proprietary/derived assets leaked into package:", file=sys.stderr)
        for item in all_leaks:
            print(f"  {item}", file=sys.stderr)
    if all_errors:
        print("ERROR: S9 leak guard could not read every target (failing closed):", file=sys.stderr)
        for item in all_errors:
            print(f"  {item}", file=sys.stderr)
    if all_leaks:
        return 1
    if all_errors:
        return 2
    print(f"S9 leak guard OK ({len(argv) - 1} target(s) checked)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
