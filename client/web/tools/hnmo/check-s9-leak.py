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
EDITOR_JUNK_EXTS = {".psd", ".attbak", ".bak", ".tmp", ".xcf", ".pdn", ".orig"}
EDITOR_JUNK_NAMES = {"thumbs.db", "desktop.ini", "descript.ion", ".ds_store"}
# Matched on path-component boundaries, so they hit both "Data/Interface/RmlUi/themes/s9/x" (a folder or zip) and
# "interface/rmlui/themes/s9/x" (an .hpk entry, stored relative to Data).
FORBIDDEN_SEGMENTS = ("s9_cache/", "interface/rmlui/themes/s9/")
# The s9 RmlUi theme itself is repo-authored text (client/src/bin/Data/Interface/RmlUi/themes/s9/theme.ini and
# tokens.ini, packed into interface.hpk by the Interface/RmlUi allowlist entry). Those source kinds - the only kinds
# any theme folder holds in Git - are allowed there; anything else (PNG/JSON layouts the S9 importer derives from the
# proprietary pack, raw pack files) is still a leak.
THEME_SOURCE_EXTS = {".ini", ".rcss", ".rml", ".md"}
THEME_SEGMENT = "interface/rmlui/themes/s9/"

HPK1_MAGIC = b"HPK1"
HPK2_MAGIC = b"HPK2"
HPK_VERSION_1 = 1
HPK_VERSION_2 = 2
HPK_HEADER_SIZE = 48
HPK_MAX_ENTRIES = 10_000_000
HPK2_BLOB_STRUCT = struct.Struct("<32sqqqBBH")
HPK2_BLOB_SIZE = HPK2_BLOB_STRUCT.size  # 60 bytes
HPK2_COMP_NONE = 0
HPK2_COMP_ZSTD = 1
HPK2_BLOB_FLAG_EXTERNAL = 1
SPOOL_LIMIT = 64 * 1024 * 1024


class ArchiveError(Exception):
    """A target or archive that cannot be read; the guard treats it as a failure."""


# The Season 9 overlay lives inside the single host Data folder (Data/packs/s9/ for HPK packs, Data/s9/ for
# migrated custom loose files). The guard keeps every other place, above all the Season 6.3 Data folder and its
# base Data/packs/*.hpk packs, free of Season 9 files.
SEASON9_OVERLAY_SEGMENTS = ("data/packs/s9/", "data/s9/")


def is_s9_overlay_relpath(rel_path: str) -> bool:
    norm = "/" + rel_path.replace("\\", "/").lower().lstrip("/")
    return any("/" + seg in norm for seg in SEASON9_OVERLAY_SEGMENTS)


def is_forbidden_segment_relpath(rel_path: str) -> bool:
    norm = "/" + rel_path.replace("\\", "/").lower().lstrip("/")
    _, ext = os.path.splitext(norm)
    for seg in FORBIDDEN_SEGMENTS:
        if "/" + seg in norm:
            if seg == THEME_SEGMENT and "/s9_cache/" not in norm and ext in THEME_SOURCE_EXTS:
                continue
            return True
    return False


def is_forbidden_relpath(rel_path: str) -> bool:
    norm = "/" + rel_path.replace("\\", "/").lower().lstrip("/")
    if is_forbidden_segment_relpath(norm):
        return True
    if is_s9_overlay_relpath(norm):
        return False
    _, ext = os.path.splitext(norm)
    return ext in FORBIDDEN_EXTS


def _entry_is_forbidden(names: list[str], allow_s9_assets: bool) -> bool:
    if allow_s9_assets:
        return any(is_forbidden_segment_relpath(name) for name in names)
    return any(is_forbidden_relpath(name) for name in names)


def is_editor_junk_relpath(rel_path: str) -> bool:
    norm = rel_path.replace("\\", "/").lower().lstrip("/")
    base = norm.rsplit("/", 1)[-1]
    if base in EDITOR_JUNK_NAMES:
        return True
    _, ext = os.path.splitext(base)
    return ext in EDITOR_JUNK_EXTS


def _read_exact(stream: BinaryIO, size: int, where: str) -> bytes:
    data = stream.read(size)
    if len(data) != size:
        raise ArchiveError(f"{where}: truncated HPK pack")
    return data


def _read_hpk_names(stream: BinaryIO, label: str, entry_index: int) -> tuple[list[str], int]:
    names = []
    consumed = 0
    for _ in range(2):
        (length,) = struct.unpack("<H", _read_exact(stream, 2, label))
        raw = _read_exact(stream, length, label)
        try:
            names.append(raw.decode("utf-8"))
        except UnicodeDecodeError as exc:
            raise ArchiveError(f"{label}: entry {entry_index} has an invalid UTF-8 name") from exc
        consumed += 2 + length
    return names, consumed


def scan_hpk_stream(
    stream: BinaryIO,
    total_size: int,
    label: str,
    leaks: list[str],
    reject_editor_files: bool = False,
    allow_s9_assets: bool = False,
    s9_entries: set[str] | None = None,
) -> None:
    """Read an HPK1/HPK2 index (DataPack.cs) and check every entry name; payloads are never read."""
    header = _read_exact(stream, HPK_HEADER_SIZE, label)
    magic = header[:4]
    version, count, third = struct.unpack_from("<III", header, 4)

    if magic == HPK1_MAGIC:
        if version != HPK_VERSION_1:
            raise ArchiveError(f"{label}: unsupported HPK1 version {version}")
        # Smallest HPK1 index entry is 2+0+2+0+8+8+1 = 21 bytes.
        if count > HPK_MAX_ENTRIES or HPK_HEADER_SIZE + 21 * count > total_size:
            raise ArchiveError(f"{label}: implausible HPK1 entry count {count}")
        pos = HPK_HEADER_SIZE
        entries = []
        for i in range(count):
            names, consumed = _read_hpk_names(stream, label, i)
            pos += consumed
            offset, length = struct.unpack("<qq", _read_exact(stream, 16, label))
            _read_exact(stream, 1, label)
            pos += 17
            entries.append((names, offset, length))
        for i, (names, offset, length) in enumerate(entries):
            if offset < pos or length < 0 or offset + length > total_size:
                raise ArchiveError(f"{label}: entry {i} ({names[1]!r}) points outside the pack")
            if _entry_is_forbidden(names, allow_s9_assets) or (
                reject_editor_files and any(is_editor_junk_relpath(name) for name in names)
            ):
                leaks.append(f"{label}!/{names[1]}")
            if allow_s9_assets and s9_entries is not None:
                for name in names:
                    s9_entries.add(name.replace("\\", "/").lower().lstrip("/"))
        return

    if magic == HPK2_MAGIC:
        if version != HPK_VERSION_2:
            raise ArchiveError(f"{label}: unsupported HPK2 version {version}")
        blob_count = third
        if blob_count > HPK_MAX_ENTRIES or count > HPK_MAX_ENTRIES:
            raise ArchiveError(f"{label}: implausible HPK2 counts ({count} entries, {blob_count} blobs)")
        if HPK_HEADER_SIZE + HPK2_BLOB_SIZE * blob_count + 9 * count > total_size:
            raise ArchiveError(f"{label}: truncated or implausible HPK2 index")
        pos = HPK_HEADER_SIZE
        blobs = []
        for b in range(blob_count):
            _sha, offset, comp_len, raw_len, comp_method, blob_flags, reserved = HPK2_BLOB_STRUCT.unpack(
                _read_exact(stream, HPK2_BLOB_SIZE, label)
            )
            pos += HPK2_BLOB_SIZE
            if comp_method not in (HPK2_COMP_NONE, HPK2_COMP_ZSTD):
                raise ArchiveError(f"{label}: blob {b} has unsupported compression method {comp_method}")
            if (blob_flags & ~HPK2_BLOB_FLAG_EXTERNAL) != 0 or reserved != 0:
                raise ArchiveError(f"{label}: blob {b} has invalid flags ({blob_flags}) or reserved ({reserved})")
            if comp_len < 0 or raw_len < 0:
                raise ArchiveError(f"{label}: blob {b} has negative length")
            is_external = (blob_flags & HPK2_BLOB_FLAG_EXTERNAL) != 0
            if is_external:
                if offset != -1:
                    raise ArchiveError(f"{label}: external blob {b} must have offset -1 (got {offset})")
            elif comp_method == HPK2_COMP_NONE and comp_len != raw_len:
                raise ArchiveError(f"{label}: uncompressed blob {b} length mismatch ({comp_len} != {raw_len})")
            blobs.append((offset, comp_len, is_external))

        entries_meta = []
        for i in range(count):
            names, consumed = _read_hpk_names(stream, label, i)
            pos += consumed
            blob_index, _content_type = struct.unpack("<IB", _read_exact(stream, 5, label))
            pos += 5
            if blob_index >= blob_count:
                raise ArchiveError(f"{label}: entry {i} ({names[1]!r}) references missing blob {blob_index}")
            entries_meta.append(names)

        payload_start = pos
        for b, (offset, comp_len, is_external) in enumerate(blobs):
            if not is_external and (offset < payload_start or offset + comp_len > total_size):
                raise ArchiveError(f"{label}: blob {b} points outside the pack")

        for names in entries_meta:
            if _entry_is_forbidden(names, allow_s9_assets) or (
                reject_editor_files and any(is_editor_junk_relpath(name) for name in names)
            ):
                leaks.append(f"{label}!/{names[1]}")
            if allow_s9_assets and s9_entries is not None:
                for name in names:
                    s9_entries.add(name.replace("\\", "/").lower().lstrip("/"))
        return

    raise ArchiveError(f"{label}: not an HPK1/HPK2 pack (bad magic)")


def scan_hpk_file(
    path: Path,
    leaks: list[str],
    reject_editor_files: bool = False,
    allow_s9_assets: bool = False,
    s9_entries: set[str] | None = None,
) -> None:
    try:
        size = path.stat().st_size
        with path.open("rb") as stream:
            scan_hpk_stream(
                stream,
                size,
                str(path),
                leaks,
                reject_editor_files=reject_editor_files,
                allow_s9_assets=allow_s9_assets,
                s9_entries=s9_entries,
            )
    except OSError as exc:
        raise ArchiveError(f"{path}: cannot read ({exc})") from exc


def _is_data_scoped(rel_path: str) -> bool:
    norm = "/" + rel_path.replace("\\", "/").lower().lstrip("/")
    return "/data/" in norm or "/data_s9/" in norm or norm.startswith("/data")


def scan_zip_file(
    source: str | BinaryIO,
    label: str,
    leaks: list[str],
    reject_editor_files: bool = False,
    s9_entries: set[str] | None = None,
) -> None:
    try:
        with zipfile.ZipFile(source) as zf:
            for info in zf.infolist():
                if info.is_dir():
                    continue
                name = info.filename
                entry_label = f"{label}!/{name}"
                if is_forbidden_relpath(name) or (
                    reject_editor_files and _is_data_scoped(name) and is_editor_junk_relpath(name)
                ):
                    leaks.append(entry_label)
                    continue
                lower = name.lower()
                if lower.endswith(".zip"):
                    with zf.open(info) as inner, tempfile.SpooledTemporaryFile(max_size=SPOOL_LIMIT) as spool:
                        shutil.copyfileobj(inner, spool)
                        spool.seek(0)
                        scan_zip_file(spool, entry_label, leaks, reject_editor_files=reject_editor_files, s9_entries=s9_entries)
                elif lower.endswith(".hpk"):
                    with zf.open(info) as inner:
                        scan_hpk_stream(
                            inner,
                            info.file_size,
                            entry_label,
                            leaks,
                            reject_editor_files=reject_editor_files,
                            allow_s9_assets=is_s9_overlay_relpath(name),
                            s9_entries=s9_entries,
                        )
    except ArchiveError:
        raise
    except (zipfile.BadZipFile, zipfile.LargeZipFile, NotImplementedError, RuntimeError, EOFError, OSError,
            ValueError) as exc:
        raise ArchiveError(f"{label}: unreadable zip ({exc})") from exc


def scan_target(
    target: Path,
    reject_editor_files: bool = False,
    require_s9_gfx: bool = False,
) -> tuple[list[str], list[str]]:
    """Returns (leaks, errors)."""
    leaks: list[str] = []
    errors: list[str] = []
    s9_entries: set[str] = set()
    has_s9_pack = False

    def check_file(full: Path, rel: str) -> None:
        nonlocal has_s9_pack
        if is_s9_overlay_relpath(rel):
            has_s9_pack = True
        if is_forbidden_relpath(rel) or (
            reject_editor_files and _is_data_scoped(rel) and is_editor_junk_relpath(rel)
        ):
            leaks.append(str(full))
            return
        lower = full.name.lower()
        try:
            if lower.endswith(".zip"):
                scan_zip_file(str(full), str(full), leaks, reject_editor_files=reject_editor_files, s9_entries=s9_entries)
            elif lower.endswith(".hpk"):
                scan_hpk_file(
                    full,
                    leaks,
                    reject_editor_files=reject_editor_files,
                    allow_s9_assets=is_s9_overlay_relpath(rel),
                    s9_entries=s9_entries,
                )
        except ArchiveError as exc:
            errors.append(str(exc))

    if target.is_dir():
        seen: set[str] = set()
        resolved_target = target.resolve()
        lower_parts = tuple(p.lower() for p in resolved_target.parts)
        if len(lower_parts) >= 3 and lower_parts[-3:] == ("data", "packs", "s9"):
            prefix = "Data/packs/s9"
        elif len(lower_parts) >= 2 and lower_parts[-2:] == ("data", "packs"):
            prefix = "Data/packs"
        elif len(lower_parts) >= 2 and lower_parts[-2:] == ("data", "s9"):
            prefix = "Data/s9"
        else:
            prefix = resolved_target.name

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
                rel = f"{prefix}/{full.relative_to(target).as_posix()}"
                if not full.exists():
                    errors.append(f"{full}: broken link")
                    continue
                check_file(full, rel)
    elif target.is_file():
        lower = target.name.lower()
        if lower.endswith(".zip") or lower.endswith(".hpk"):
            rel = target.name
            if lower.endswith(".hpk"):
                parent_parts = tuple(p.lower() for p in target.resolve().parent.parts)
                if len(parent_parts) >= 3 and parent_parts[-3:] == ("data", "packs", "s9"):
                    rel = f"Data/packs/s9/{target.name}"
                elif len(parent_parts) >= 2 and parent_parts[-2:] == ("data", "packs"):
                    rel = f"Data/packs/{target.name}"
            check_file(target, rel)
        else:
            errors.append(f"{target}: unsupported target (give a folder, .zip or .hpk)")
    else:
        errors.append(f"{target}: not found")
    if require_s9_gfx and has_s9_pack and "interface/gfx/mainframe.ozg" not in s9_entries:
        errors.append(f"{target}: Season 9 pack in Data/packs/s9 is missing Interface/GFx/MainFrame.ozg")
    return leaks, errors


def main(argv: list[str]) -> int:
    reject_editor_files = False
    require_s9_gfx = False
    raw_targets: list[str] = []
    for arg in argv[1:]:
        if arg == "--reject-editor-files":
            reject_editor_files = True
        elif arg == "--require-s9-gfx":
            require_s9_gfx = True
        else:
            raw_targets.append(arg)
    if not raw_targets:
        print("Usage: check-s9-leak.py [--reject-editor-files] [--require-s9-gfx] <dir|zip|hpk> [...]", file=sys.stderr)
        return 2
    all_leaks: list[str] = []
    all_errors: list[str] = []
    for raw in raw_targets:
        leaks, errors = scan_target(Path(raw), reject_editor_files=reject_editor_files, require_s9_gfx=require_s9_gfx)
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
