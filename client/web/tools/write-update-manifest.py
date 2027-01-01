#!/usr/bin/env python3
"""Writes an HNMO folder's version.json and manifest.json (owner, 2026-11-21: updates by file).

manifest.json lists every file of the folder (not the host's save folder) with its size and SHA-256. The updater
compares it with the one of the folder it runs in and downloads only the files whose hash changed; the files are
stored by hash (files/<sha256>), so a file that didn't change between versions is stored and downloaded once.

Usage: write-update-manifest.py <HNMO folder> <version> <build stamp> [--build-metadata <metadata.json>] [--version-only]
                                [--channel official|development]

--build-metadata adds the package's build metadata (made and validated by build-metadata.py) as "buildMetadata" to
version.json and manifest.json; "version", "build" and "files" stay as they were. Without it (the old three-argument
call) both files are written as before. --version-only writes version.json alone (so it can be signed before the
manifest is made); writing it again with the same input gives the same bytes. Both files are written atomically
(a temporary file, then a rename), with a fixed key order and the files sorted by path; version.json is listed once,
with the hash of the bytes written. --channel adds "channel" (set by package-signing.py when it signs the manifest).
manifest.json and manifest.json.sig at the top are never listed (the signed manifest does not hash itself).
"""
from __future__ import annotations

import argparse
import hashlib
import importlib.util
import json
import os
import sys

SKIP_TOP = {'save'}
SKIP_DATA_SUBDIRS = {'pgdata', 'backups', 'updates', 'logs', 'config'}
# The update manifest and its detached signature (package-signing.py) are never listed in the manifest itself.
SKIP_FILES = {'manifest.json', 'manifest.json.sig', 'app/manifest.json', 'app/manifest.json.sig'}
SKIP_VERSIONS = {'version.json', 'app/version.json'}
TMP_MARK = '.tmp-'
# The release channel of a signed manifest: official (signed with the authorized key) or development.
CHANNELS = {'official', 'development'}


def _is_tidy_layout(folder: str) -> bool:
    app_dir = os.path.join(folder, 'app')
    return os.path.isdir(app_dir) and (
        os.path.isfile(os.path.join(folder, 'HNMO Server.exe'))
        or os.path.isfile(os.path.join(app_dir, 'version.json'))
        or os.path.isdir(os.path.join(app_dir, 'server'))
    )


def _metadata_module():
    spec = importlib.util.spec_from_file_location('build_metadata', os.path.join(os.path.dirname(os.path.abspath(__file__)), 'build-metadata.py'))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def sha256_of(path: str) -> str:
    digest = hashlib.sha256()
    with open(path, 'rb') as f:
        for chunk in iter(lambda: f.read(1 << 20), b''):
            digest.update(chunk)
    return digest.hexdigest()


def list_files(folder: str) -> list[dict]:
    """Every file of the folder but the save folder, manifest.json, version.json and this script's temporary files."""
    files = []
    for root, dirs, names in os.walk(folder):
        rel_root = os.path.relpath(root, folder)
        if rel_root == '.':
            dirs[:] = [d for d in dirs if d not in SKIP_TOP and d != 'app.prev' and not d.startswith('app.failed-')]
        elif rel_root == 'data':
            dirs[:] = [d for d in dirs if d.lower() == 'packs']
            continue
        dirs.sort()
        for name in sorted(names):
            rel = os.path.normpath(os.path.join(rel_root, name)).replace(os.sep, '/')
            if rel in SKIP_FILES or rel in SKIP_VERSIONS or (rel_root == '.' and name.startswith('.') and TMP_MARK in name):
                continue
            path = os.path.join(root, name)
            mode = os.stat(path).st_mode
            files.append({'path': rel, 'size': os.path.getsize(path), 'sha256': sha256_of(path), 'exec': bool(mode & 0o111)})
    return files


def version_bytes(version: str, stamp: str, metadata: dict | None) -> bytes:
    data: dict = {'version': version, 'build': stamp}
    if metadata is not None:
        data['buildMetadata'] = metadata
    return json.dumps(data).encode('utf-8')


def manifest_bytes(version: str, stamp: str, files: list[dict], metadata: dict | None, channel: str | None = None) -> bytes:
    data: dict = {'version': version, 'build': stamp, 'files': files}
    if metadata is not None:
        data['buildMetadata'] = metadata
    if channel is not None:
        if channel not in CHANNELS:
            raise ValueError(f'channel must be one of {sorted(CHANNELS)}')
        data['channel'] = channel
    return json.dumps(data, separators=(',', ':')).encode('utf-8')


def write_atomic(path: str, data: bytes) -> None:
    folder = os.path.dirname(os.path.abspath(path))
    tmp = os.path.join(folder, f'.{os.path.basename(path)}{TMP_MARK}{os.getpid()}')
    with open(tmp, 'wb') as f:
        f.write(data)
        f.flush()
        os.fsync(f.fileno())
    os.replace(tmp, path)


def write_version(folder: str, version: str, stamp: str, metadata: dict | None, rel_version: str = 'version.json') -> bytes:
    """Writes version.json (unless it already holds exactly these bytes) and gives back what is on disk."""
    path = os.path.join(folder, rel_version)
    data = version_bytes(version, stamp, metadata)
    current = None
    if os.path.isfile(path):
        with open(path, 'rb') as f:
            current = f.read()
    if current != data:
        write_atomic(path, data)
    with open(path, 'rb') as f:
        return f.read()


def write_outputs(folder: str, version: str, stamp: str, metadata: dict | None, version_only: bool = False,
                  channel: str | None = None) -> list[dict]:
    if metadata is not None:
        _metadata_module().validate(metadata)
    tidy = _is_tidy_layout(folder)
    rel_version = 'app/version.json' if tidy else 'version.json'
    rel_manifest = 'app/manifest.json' if tidy else 'manifest.json'
    files = [] if version_only else list_files(folder)
    written = write_version(folder, version, stamp, metadata, rel_version=rel_version)
    if version_only:
        return []
    # version.json is part of the folder too: listed once, with the hash of the bytes written.
    files.append({'path': rel_version, 'size': len(written), 'sha256': hashlib.sha256(written).hexdigest(), 'exec': False})
    files.sort(key=lambda f: f['path'])
    write_atomic(os.path.join(folder, rel_manifest), manifest_bytes(version, stamp, files, metadata, channel))
    return files


def main(argv: list[str]) -> int:
    parser = argparse.ArgumentParser(description='Writes version.json and manifest.json of an HNMO folder.')
    parser.add_argument('folder')
    parser.add_argument('version')
    parser.add_argument('stamp')
    parser.add_argument('--build-metadata', dest='metadata')
    parser.add_argument('--version-only', action='store_true')
    parser.add_argument('--channel', choices=sorted(CHANNELS))
    args = parser.parse_args(argv)
    metadata = None
    if args.metadata:
        with open(args.metadata, encoding='utf-8') as f:
            metadata = json.load(f)
    try:
        files = write_outputs(args.folder, args.version, args.stamp, metadata, args.version_only, args.channel)
    except ValueError as e:
        print(f'ERROR: invalid build metadata: {e}', file=sys.stderr)
        return 2
    if args.version_only:
        print(f'version.json: version {args.version}')
    else:
        print(f'manifest.json: version {args.version}, {len(files)} files, {sum(f["size"] for f in files) // (1 << 20)} MB')
    return 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
