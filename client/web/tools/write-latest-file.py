#!/usr/bin/env python3
"""Writes the host update flow's latest file: latest.json and latest.json.sig (owner, 12 Dec 2026).

Every HNMO launcher reads https://download.hnmo.au/latest.json once a week (no hub function call) to learn that a newer
version exists; the host is then told (admin panel, control page, tray) and the update installs by itself at the host's
quiet time through the normal updater (which still asks the hub's update-check with the licence). The file says only
which version is the newest and gives short EN/VI notes:

  {"schemaVersion":1,"artifactType":"hnmo-latest","channel":"official","version":"1.0.6","releaseDate":"2026-12-14",
   "notes":{"en":"...","vi":"..."}}

latest.json.sig is the same detached signature format as manifest.json.sig, made with the release key (the key whose
public half is the launcher's embedded integrity-pub.pem), but over "HNMO-LATEST-V1" + newline + the exact bytes of
latest.json (package-signing.py LATEST_SIGN_DOMAIN). The stored file stays plain JSON. The prefix keeps the signature
from ever standing for an integrity list or an update manifest (both signed without a prefix): a file-less JSON signed
without it would pass an older server's integrity check as an empty list.

Usage:
  write-latest-file.py --version 1.0.6 --notes docs/release/latest-notes.json --out <folder>
                       [--release-date 2026-12-14] [--remote-signer] [--official] [--trusted-public-key <pem>]

--notes is a JSON object {"version": "1.0.6", "en": "...", "vi": "..."} (at most 2000 characters each; both required;
"version", when present, must be --version, so last release's notes are never published again). The signature is made
locally with HNMO_SIGNING_KEY / HNMO_SIGNING_KEY_FILE (as package-signing.py sign), or with --remote-signer through the
hub's /api/release-sign (kind "latest": the hub checks the prefix, version == tag, channel == official and that there
are no "files"; HUB_URL and RELEASE_PUBLISH_KEY). Either way the signature is verified with the trusted key before anything is written, and the
written pair is read back and checked. Exit codes: 0 written, 2 usage or input, 3 policy (key), 4 verify, 5 hub.
"""
from __future__ import annotations

import argparse
import datetime as _dt
import importlib.util
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ARTIFACT_TYPE = 'hnmo-latest'
FILE_NAME = 'latest.json'
MAX_NOTES = 2000
MAX_BYTES = 64 * 1024


def _signing():
    spec = importlib.util.spec_from_file_location('package_signing', os.path.join(HERE, 'package-signing.py'))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def build(version: str, release_date: str, notes: dict) -> bytes:
    """The exact bytes of latest.json (fixed key order, compact, one trailing newline)."""
    if not re.fullmatch(r'\d{1,4}\.\d{1,4}\.\d{1,4}', version or ''):
        raise ValueError(f'invalid version {version!r}')
    try:
        _dt.date.fromisoformat(release_date)
    except (TypeError, ValueError):
        raise ValueError(f'invalid release date {release_date!r} (yyyy-MM-dd)') from None
    if not re.fullmatch(r'\d{4}-\d{2}-\d{2}', release_date):
        raise ValueError(f'invalid release date {release_date!r} (yyyy-MM-dd)')
    if not isinstance(notes, dict):
        raise ValueError('the notes must be a JSON object {"en": ..., "vi": ...}')
    clean = {}
    for lang in ('en', 'vi'):
        text = notes.get(lang)
        if not isinstance(text, str) or not text.strip():
            raise ValueError(f'the notes need a non-empty "{lang}" text')
        text = text.strip()
        if 'TODO' in text:
            raise ValueError(f'the "{lang}" notes still say TODO: write the notes of this release first')
        if len(text) > MAX_NOTES:
            raise ValueError(f'the "{lang}" notes are over {MAX_NOTES} characters')
        clean[lang] = text
    doc = {'schemaVersion': 1, 'artifactType': ARTIFACT_TYPE, 'channel': 'official', 'version': version,
           'releaseDate': release_date, 'notes': clean}
    data = (json.dumps(doc, ensure_ascii=False, separators=(',', ':')) + '\n').encode('utf-8')
    if len(data) > MAX_BYTES:
        raise ValueError('latest.json would be over 64 KiB')
    return data


def check(data: bytes, sig_file: bytes, public_keys: list[bytes], signing, expected_version: str | None = None,
          revoked: set[str] | None = None) -> dict:
    """Checks a latest file the way the launcher does (signature with a trusted key, then the content)."""
    kid, signature = signing.parse_signature_file(sig_file)
    trusted = {signing.key_id(k): k for k in public_keys}
    if kid in (revoked or set()):
        raise signing.VerifyError(f'latest.json.sig: key {kid} is revoked')
    if kid not in trusted:
        raise signing.VerifyError(f'latest.json.sig: key {kid} is not a trusted key')
    if not signing.verify_latest_signature(data, signature, trusted[kid]):
        raise signing.VerifyError('latest.json: the signature does not verify')
    doc = json.loads(data.decode('utf-8'))
    if not isinstance(doc, dict) or doc.get('schemaVersion') != 1 or doc.get('artifactType') != ARTIFACT_TYPE \
            or doc.get('channel') != 'official' or 'files' in doc:
        raise signing.VerifyError('latest.json: not a latest file')
    if expected_version is not None and doc.get('version') != expected_version:
        raise signing.VerifyError(f'latest.json is for {doc.get("version")!r}, expected {expected_version!r}')
    return {'version': doc['version'], 'releaseDate': doc['releaseDate'], 'keyId': kid}


def main(argv: list[str]) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split('\n', 1)[0])
    parser.add_argument('--version', required=True)
    parser.add_argument('--notes', required=True, help='a JSON file {"en": "...", "vi": "..."}')
    parser.add_argument('--out', required=True, help='the folder to write latest.json and latest.json.sig to')
    parser.add_argument('--release-date', default=_dt.datetime.now(_dt.timezone.utc).date().isoformat())
    parser.add_argument('--remote-signer', action='store_true')
    parser.add_argument('--official', action='store_true')
    parser.add_argument('--trusted-public-key', help='a test key (never with --official)')
    args = parser.parse_args(argv)
    signing = _signing()
    env = dict(os.environ)
    official = args.official or signing.truthy('HNMO_OFFICIAL_RELEASE', env)
    try:
        with open(args.notes, encoding='utf-8') as f:
            notes = json.load(f)
        if isinstance(notes, dict) and notes.get('version') not in (None, args.version):
            raise ValueError(f'the notes are for {notes.get("version")!r}, not {args.version!r}: write the notes of this release first')
        data = build(args.version, args.release_date, notes)
    except (OSError, ValueError) as e:
        print(f'::error::write-latest-file: {e}', file=sys.stderr)
        return 2
    try:
        if args.remote_signer:
            public = signing.remote_public_key(official, args.trusted_public_key)
            raw_sig = signing.RemoteSigner(env, args.version, public).sign('latest', signing.latest_signed_bytes(data))
        else:
            with signing.SigningKey(env) as key:
                if not key.present:
                    raise signing.PolicyError('no signing key (HNMO_SIGNING_KEY / HNMO_SIGNING_KEY_FILE)')
                public = signing.authorized_public_key(key, official, args.trusted_public_key)
                raw_sig = key.sign(signing.latest_signed_bytes(data))
        sig_file = signing.signature_file_bytes(raw_sig, public)
        check(data, sig_file, [public], signing, args.version)
        os.makedirs(args.out, exist_ok=True)
        signing.write_atomic(os.path.join(args.out, FILE_NAME), data)
        signing.write_atomic(os.path.join(args.out, FILE_NAME + '.sig'), sig_file)
        with open(os.path.join(args.out, FILE_NAME), 'rb') as f:
            written = f.read()
        with open(os.path.join(args.out, FILE_NAME + '.sig'), 'rb') as f:
            written_sig = f.read()
        result = check(written, written_sig, [public], signing, args.version)
    except signing.PolicyError as e:
        print(f'::error::write-latest-file: {e}', file=sys.stderr)
        return 3
    except signing.VerifyError as e:
        print(f'::error::write-latest-file: {e}', file=sys.stderr)
        return 4
    except signing.HubError as e:
        print(f'::error::write-latest-file: {e}', file=sys.stderr)
        return 5
    except (OSError, ValueError) as e:
        print(f'::error::write-latest-file: {e}', file=sys.stderr)
        return 2
    print(f'latest.json written: HNMO {result["version"]} ({result["releaseDate"]}), signed with key {result["keyId"]}')
    return 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
