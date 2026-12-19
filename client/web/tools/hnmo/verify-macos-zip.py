#!/usr/bin/env python3
"""Verify HNMO-macos.zip inner HNMO/manifest.json and signature against folder files or expected SHA-256."""
from __future__ import annotations

import argparse
import hashlib
import io
import os
import re
import sys
import zipfile

HEX64_RE = re.compile(r'^[0-9a-fA-F]{64}$')
INNER_ZIP_PATH = 'Start HNMO.app/Contents/Resources/HNMO.zip'


def verify_macos_zip(zip_path: str, folder: str | None, expected_sha256: str | None) -> tuple[str, int]:
    """Return (manifest_sha256, manifest_len) if verification succeeds, else raise ValueError."""
    if not folder and not expected_sha256:
        raise ValueError('Either --folder or --manifest-sha256 must be provided.')
    if expected_sha256 and not HEX64_RE.match(expected_sha256):
        raise ValueError(f'Invalid --manifest-sha256 digest: {expected_sha256!r}')

    try:
        with zipfile.ZipFile(zip_path, 'r') as outer:
            inner_bytes = outer.read(INNER_ZIP_PATH)
    except (FileNotFoundError, KeyError, zipfile.BadZipFile) as exc:
        raise RuntimeError(f'Could not read {INNER_ZIP_PATH} from {zip_path}: {exc}') from exc

    try:
        with zipfile.ZipFile(io.BytesIO(inner_bytes), 'r') as inner:
            actual_entries = {
                rel: inner.read(f'HNMO/{rel}')
                for rel in ('manifest.json', 'manifest.json.sig')
            }
    except (KeyError, zipfile.BadZipFile) as exc:
        raise RuntimeError(f'Could not read HNMO/manifest.json(.sig) inside {zip_path}: {exc}') from exc

    for rel, content in actual_entries.items():
        if not content:
            raise RuntimeError(f'{zip_path} inner HNMO/{rel} is empty.')

    if folder:
        for rel in ('manifest.json', 'manifest.json.sig'):
            expected_path = os.path.join(folder, rel)
            try:
                expected_bytes = open(expected_path, 'rb').read()
            except OSError as exc:
                raise RuntimeError(f'Could not read expected {expected_path}: {exc}') from exc
            if actual_entries[rel] != expected_bytes:
                raise RuntimeError(f'{zip_path} inner HNMO/{rel} does not match {expected_path}')

    digest = hashlib.sha256(actual_entries['manifest.json']).hexdigest().lower()
    if expected_sha256 and digest != expected_sha256.lower():
        raise RuntimeError(
            f'{zip_path} inner HNMO/manifest.json SHA-256 {digest} does not match accepted {expected_sha256.lower()}'
        )
    return digest, len(actual_entries['manifest.json'])


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description='Verify inner HNMO.zip manifest and signature inside HNMO-macos.zip.')
    parser.add_argument('--zip', required=True, help='Path to HNMO-macos.zip')
    parser.add_argument('--folder', default=None, help='Path to unpacked signed macOS HNMO folder')
    parser.add_argument('--manifest-sha256', default=None, help='Expected SHA-256 hex digest of HNMO/manifest.json')
    args = parser.parse_args(argv)

    try:
        digest, length = verify_macos_zip(args.zip, args.folder, args.manifest_sha256)
    except ValueError as exc:
        print(f'::error::{exc}', file=sys.stderr)
        return 2
    except RuntimeError as exc:
        print(f'::error::{exc}', file=sys.stderr)
        return 4

    print(f'Verified {os.path.basename(args.zip)} manifest.json (sha256={digest}, bytes={length}) and manifest.json.sig.')
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
