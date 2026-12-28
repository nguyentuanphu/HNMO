#!/usr/bin/env python3
"""Verify that each per-OS first-download archive contains only its own OS/arch files and print sizes."""
from __future__ import annotations

import argparse
import io
import os
import posixpath
import re
import subprocess
import sys
import tarfile
import zipfile
from pathlib import Path

FORBIDDEN_BY_TARGET: dict[str, tuple[str, ...]] = {
    "win-x64": (
        "runtime/linux-",
        "runtime/osx-",
        "postgres/linux-",
        "postgres/osx-",
        "server/linux-",
        "server/osx-",
        "start hnmo.app/",
        ".so",
        ".dylib",
        ".sh",
        ".command",
    ),
    "macos": (
        "runtime/win-",
        "runtime/linux-",
        "postgres/win-",
        "postgres/linux-",
        "postgres/bin/",
        "postgres/lib/",
        "launcher/hnmo.tray",
        "launcher/start hnmo.exe",
        "launcher/start hnmo.dll",
        ".exe",
        ".so",
        ".bat",
        ".vbs",
        ".ps1",
    ),
    "linux-x64": (
        "runtime/win-",
        "runtime/osx-",
        "runtime/linux-arm64",
        "postgres/win-",
        "postgres/osx-",
        "postgres/linux-arm64",
        "postgres/bin/",
        "postgres/lib/",
        "launcher/hnmo.tray",
        "launcher/start hnmo.exe",
        "launcher/start hnmo.dll",
        "start hnmo.app/",
        ".exe",
        ".dylib",
        ".bat",
        ".vbs",
        ".ps1",
        ".command",
    ),
    "linux-arm64": (
        "runtime/win-",
        "runtime/osx-",
        "runtime/linux-x64",
        "postgres/win-",
        "postgres/osx-",
        "postgres/linux-x64",
        "postgres/bin/",
        "postgres/lib/",
        "launcher/hnmo.tray",
        "launcher/start hnmo.exe",
        "launcher/start hnmo.dll",
        "start hnmo.app/",
        ".exe",
        ".dylib",
        ".bat",
        ".vbs",
        ".ps1",
        ".command",
    ),
    "client": (),
}


FORBIDDEN_ALWAYS: tuple[str, ...] = (
    "control.html",
    "controlpage.js",
    "controlpage.min.js",
    "control-recovery.html",
    "controlrecoverypage.js",
    "controlrecoverypage.min.js",
)

REQUIRED_ALWAYS: tuple[str, ...] = (
    "server/wwwroot/_content/HNMO.Web.Map/js/HNMO.Web.Map.js",
)


FORBIDDEN_PG_TRIM_PATTERNS: tuple[tuple[str, re.Pattern[str]], ...] = (
    ("postgres share/locale", re.compile(r"^postgres/(?:[^/]+/)?share/locale/")),
    ("postgres lib/pkgconfig", re.compile(r"^postgres/(?:[^/]+/)?lib/pkgconfig/")),
    ("postgres include", re.compile(r"^postgres/(?:[^/]+/)?include/")),
    ("postgres lib/*.lib", re.compile(r"^postgres/(?:[^/]+/)?lib/.+\.lib$")),
)


def _check_pg_trim(raw_name: str, norm: str, source: str, bad: list[str]) -> bool:
    for label, pattern in FORBIDDEN_PG_TRIM_PATTERNS:
        if pattern.search(norm):
            bad.append(f"{source}: {raw_name} (forbidden {label})")
            return True
    return False


FORBIDDEN_LEGACY_DATA_S9 = "data_s9/"

FORBIDDEN_RUNTIME_DIRS: tuple[str, ...] = ("save", "logs", "updates")
FORBIDDEN_SECRET_EXTS: tuple[str, ...] = (".token", ".key", ".pem", ".p12", ".pfx", ".jwk")
FORBIDDEN_SECRET_NAMES: tuple[str, ...] = (
    "host-setup.token",
    "host-link.json",
    "developer-hub.json",
    "hnmo-settings.json",
)


def _check_runtime_and_secrets(raw_name: str, norm: str, base: str, source: str, bad: list[str]) -> bool:
    parts = norm.split("/")
    for d in FORBIDDEN_RUNTIME_DIRS:
        if d in parts[:-1]:
            bad.append(f"{source}: {raw_name} (forbidden runtime {d}/ directory)")
            return True
    if base.endswith(".update"):
        bad.append(f"{source}: {raw_name} (forbidden .update package file)")
        return True
    if base in FORBIDDEN_SECRET_NAMES or base.endswith(FORBIDDEN_SECRET_EXTS) or base.startswith(("token.", "key.", "private-key", "signing-key")):
        bad.append(f"{source}: {raw_name} (forbidden token or key file)")
        return True
    return False

def _check_name(
    target: str,
    raw_name: str,
    source: str,
    bad: list[str],
    size: int = 0,
    found_required: set[str] | None = None,
) -> None:
    raw_norm = raw_name.replace("\\", "/")
    if not raw_norm or raw_norm.endswith("/"):
        return
    # Canonicalize slashes and ./ or ../ segments while preserving original case for exact-case checks.
    rel_orig = posixpath.normpath(raw_norm).lstrip("/")
    while rel_orig.startswith("./"):
        rel_orig = rel_orig[2:]
    if not rel_orig or rel_orig == ".":
        return
    norm = rel_orig.lower()
    base = os.path.basename(norm)
    if base in FORBIDDEN_ALWAYS:
        bad.append(f"{source}: {raw_name} (removed legacy /control UI file {base!r} must not ship)")
        return
    # Strip leading HNMO/ or Start HNMO.app/Contents/Resources/HNMO/ (or usr/lib/hnmo/) for consistent matching.
    for prefix in ("start hnmo.app/contents/resources/", "usr/lib/hnmo/"):
        if norm.startswith(prefix):
            rel_orig = rel_orig[len(prefix):]
            norm = rel_orig.lower()
    for prefix in ("hnmo-client/", "hnmo/"):
        if norm.startswith(prefix):
            rel_orig = rel_orig[len(prefix):]
            norm = rel_orig.lower()
    rel_orig = posixpath.normpath(rel_orig).lstrip("/")
    while rel_orig.startswith("./"):
        rel_orig = rel_orig[2:]
    if not rel_orig or rel_orig == ".":
        return
    norm = rel_orig.lower()

    if found_required is not None and rel_orig in REQUIRED_ALWAYS and size > 0:
        found_required.add(rel_orig)

    if _check_runtime_and_secrets(raw_name, norm, base, source, bad):
        return

    if norm.startswith(FORBIDDEN_LEGACY_DATA_S9):
        bad.append(f"{source}: {raw_name} (forbidden legacy {FORBIDDEN_LEGACY_DATA_S9} directory; use Data/packs/s9/)")
        return

    for rule in FORBIDDEN_BY_TARGET[target]:
        if rule.startswith("."):
            if norm.endswith(rule) or f"{rule}." in os.path.basename(norm):
                bad.append(f"{source}: {raw_name} (forbidden {rule} for {target})")
                return
        elif rule in norm:
            bad.append(f"{source}: {raw_name} (forbidden {rule!r} for {target})")
            return

    if target in ("win-x64", "linux-x64", "linux-arm64") and norm.startswith("server/"):
        if norm.endswith(".dll"):
            if not (target.startswith("win-") and rel_orig == "server/HNMO.Security.Native.dll"):
                bad.append(f"{source}: {raw_name} (forbidden loose DLL in single-file {target} archive)")
                return
        elif os.path.basename(norm) in ("hnmo.startup.deps.json", "hnmo.startup.runtimeconfig.json"):
            bad.append(f"{source}: {raw_name} (forbidden loose startup config in single-file {target} archive)")
            return

    _check_pg_trim(raw_name, norm, source, bad)


def _scan_zip_bytes(
    target: str,
    data: bytes,
    source: str,
    bad: list[str],
    found_required: set[str] | None = None,
) -> int:
    count = 0
    with zipfile.ZipFile(io.BytesIO(data)) as zf:
        for info in zf.infolist():
            if info.is_dir():
                continue
            count += 1
            _check_name(target, info.filename, source, bad, size=info.file_size, found_required=found_required)
            if info.filename.lower().endswith(".zip"):
                count += _scan_zip_bytes(
                    target, zf.read(info.filename), f"{source}!{info.filename}", bad, found_required=found_required
                )
    return count


def _scan_tar_stream(
    target: str,
    fileobj: io.BufferedIOBase | None,
    path: Path | None,
    mode: str,
    source: str,
    bad: list[str],
    found_required: set[str] | None = None,
) -> int:
    count = 0
    kwargs = {"fileobj": fileobj, "mode": mode} if fileobj is not None else {"name": path, "mode": mode}
    with tarfile.open(**kwargs) as tf:
        for member in tf.getmembers():
            if not member.isfile():
                continue
            count += 1
            _check_name(target, member.name, source, bad, size=member.size, found_required=found_required)
            if member.name.lower().endswith(".zip"):
                extracted = tf.extractfile(member)
                if extracted is not None:
                    count += _scan_zip_bytes(
                        target, extracted.read(), f"{source}!{member.name}", bad, found_required=found_required
                    )
    return count


def scan_archive(target: str, archive_path: Path) -> tuple[int, int, list[str]]:
    if target not in FORBIDDEN_BY_TARGET:
        raise ValueError(f"Unsupported target: {target}")
    if not archive_path.is_file():
        raise FileNotFoundError(f"Archive not found: {archive_path}")

    size_bytes = archive_path.stat().st_size
    bad: list[str] = []
    found_required: set[str] = set()
    lower = archive_path.name.lower()
    if lower.endswith(".zip"):
        count = _scan_zip_bytes(target, archive_path.read_bytes(), archive_path.name, bad, found_required=found_required)
    elif lower.endswith(".tar.gz") or lower.endswith(".tgz"):
        count = _scan_tar_stream(
            target, None, archive_path, "r:gz", archive_path.name, bad, found_required=found_required
        )
    elif lower.endswith(".tar"):
        count = _scan_tar_stream(
            target, None, archive_path, "r:", archive_path.name, bad, found_required=found_required
        )
    elif lower.endswith(".deb"):
        proc = subprocess.run(["dpkg-deb", "--fsys-tarfile", str(archive_path)], capture_output=True, check=True)
        count = _scan_tar_stream(
            target, io.BytesIO(proc.stdout), None, "r:", archive_path.name, bad, found_required=found_required
        )
    else:
        raise ValueError(f"Unsupported archive format: {archive_path}")
    if target != "client":
        for req in REQUIRED_ALWAYS:
            if req not in found_required:
                bad.append(f"{archive_path.name}: missing or empty required file {req}")
    return size_bytes, count, bad


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Verify per-OS archives contain no other OS binaries/runtimes.")
    parser.add_argument("--target", required=True, choices=sorted(FORBIDDEN_BY_TARGET.keys()))
    parser.add_argument("archives", nargs="+", type=Path)
    args = parser.parse_args(argv)

    all_bad: list[str] = []
    for archive in args.archives:
        size_bytes, count, bad = scan_archive(args.target, archive)
        mib = size_bytes / (1024 * 1024)
        print(f"[per-os-check] target={args.target} archive={archive.name} size={size_bytes} bytes ({mib:.1f} MiB) entries={count}")
        all_bad.extend(bad)

    if all_bad:
        print(f"::error::Archive verification failed with {len(all_bad)} issue(s) for {args.target}:", file=sys.stderr)
        for item in all_bad[:20]:
            print(f"  - {item}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
