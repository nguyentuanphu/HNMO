#!/usr/bin/env bash
# Puts the host update flow's latest file (latest.json + latest.json.sig, made by tools/write-latest-file.py) at the root
# of the update storage (Cloudflare R2, served as https://download.hnmo.au/latest.json), after the release itself is
# there. Every HNMO launcher reads it once a week to learn that a newer version exists (owner, 12 Dec 2026).
#
#   publish-latest-file.sh <version> <folder holding latest.json and latest.json.sig>
#
# Checks before anything is written: the pair verifies with the keys the launcher embeds and names <version>;
# releases/<version>/manifest.json is on the storage (the release is complete); the latest file on the storage, when
# there is one, is not for a newer version (the file never moves back: exit 10, nothing written). The signature is
# written first, then latest.json, both with a short cache time (max-age=300) so launchers see a new version soon.
# Needs the same R2 secrets as upload-release.sh (R2_BUCKET, AWS_ACCESS_KEY_ID, AWS_SECRET_ACCESS_KEY, R2_ACCOUNT_ID or
# R2_ENDPOINT); names only are printed when one is missing. AWS_BIN names the aws program (the test uses a fake one).
# HNMO_LATEST_PUBLIC_KEY names another public key to verify with (tests only; never in the release job).
#
# Exit codes: 0 written (or already the same bytes), 2 usage or secrets, 4 the pair does not verify, 6 the release is
# not on the storage, 10 the storage already names a newer version, 1 any other failure.
set -euo pipefail

version="${1:-}"; folder="${2:-}"
if ! [[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || [ ! -s "$folder/latest.json" ] || [ ! -s "$folder/latest.json.sig" ]; then
  echo "Usage: publish-latest-file.sh <version like 1.0.6> <folder with latest.json and latest.json.sig>" >&2; exit 2
fi
AWS_BIN="${AWS_BIN:-aws}"
absent=()
for name in R2_BUCKET AWS_ACCESS_KEY_ID AWS_SECRET_ACCESS_KEY; do [ -n "${!name:-}" ] || absent+=("$name"); done
[ -n "${R2_ENDPOINT:-}" ] || [ -n "${R2_ACCOUNT_ID:-}" ] || absent+=("R2_ACCOUNT_ID")
if [ "${#absent[@]}" -gt 0 ]; then
  echo "::error::The R2 secrets are not set (${absent[*]}): the latest file cannot be written."; exit 2
fi
endpoint="${R2_ENDPOINT:-https://$R2_ACCOUNT_ID.r2.cloudflarestorage.com}"
bucket="$R2_BUCKET"
tools="$(cd "$(dirname "$0")/.." && pwd)"
work="$(mktemp -d)"; trap 'rm -rf "$work"' EXIT
r2() { "$AWS_BIN" "$@" --endpoint-url "$endpoint"; }
fail() { echo "::error::$*"; exit 1; }

# 1. The pair verifies (the launcher's keys) and names this version.
python3 - "$tools" "$folder" "$version" "${HNMO_LATEST_PUBLIC_KEY:-}" <<'PY' || exit 4
import importlib.util, os, sys
tools, folder, version, extra = sys.argv[1:5]
def load(name, file):
    spec = importlib.util.spec_from_file_location(name, os.path.join(tools, file))
    m = importlib.util.module_from_spec(spec); spec.loader.exec_module(m); return m
signing = load('package_signing', 'package-signing.py')
latest = load('write_latest_file', 'write-latest-file.py')
keys, revoked = signing.default_trust()
if extra:
    keys = [open(extra, 'rb').read()]
data = open(os.path.join(folder, 'latest.json'), 'rb').read()
sig = open(os.path.join(folder, 'latest.json.sig'), 'rb').read()
try:
    result = latest.check(data, sig, keys, signing, version, revoked)
except (signing.VerifyError, ValueError) as e:
    print(f'::error::The latest file does not verify: {e}. Nothing was written.'); sys.exit(1)
print(f"latest file ok: {result['version']} ({result['releaseDate']}), key {result['keyId']}")
PY

# 2. The release is complete on the storage.
if ! r2 s3api head-object --bucket "$bucket" --key "releases/$version/manifest.json" > /dev/null 2> "$work/head.err"; then
  if grep -qiE 'not found|404|NoSuchKey' "$work/head.err"; then
    echo "::error::releases/$version/manifest.json is not on the storage: the latest file is not written before the release."; exit 6
  fi
  fail "The storage did not answer for releases/$version/manifest.json."
fi

# 3. Never move back: compare with the latest file already there.
if r2 s3 cp "s3://$bucket/latest.json" "$work/remote.json" --only-show-errors 2> "$work/get.err"; then
  if cmp -s "$work/remote.json" "$folder/latest.json"; then
    echo "latest.json is already HNMO $version (same bytes)."
  else
    remote_version="$(python3 -c 'import json,sys; d=json.load(open(sys.argv[1],encoding="utf-8")); print(d.get("version","") if isinstance(d,dict) else "")' "$work/remote.json" 2>/dev/null || true)"
    if [[ "$remote_version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] && python3 -c 'import sys; a=tuple(map(int,sys.argv[1].split("."))); b=tuple(map(int,sys.argv[2].split("."))); sys.exit(0 if a>b else 1)' "$remote_version" "$version"; then
      echo "::notice::The storage's latest.json already names HNMO $remote_version, newer than $version: nothing was written."; exit 10
    fi
  fi
elif ! grep -qiE 'not found|404|NoSuchKey|does not exist' "$work/get.err"; then
  fail "The storage did not answer for latest.json."
fi

# 4. The signature first, then the file (a launcher reading between the two sees a signature that doesn't match the old
#    file for a moment: it tries again 12 hours later, quietly).
r2 s3 cp "$folder/latest.json.sig" "s3://$bucket/latest.json.sig" --content-type application/json --cache-control "public, max-age=300" --only-show-errors || fail "Upload of latest.json.sig failed."
r2 s3 cp "$folder/latest.json" "s3://$bucket/latest.json" --content-type application/json --cache-control "public, max-age=300" --only-show-errors || fail "Upload of latest.json failed."
echo "Wrote latest.json and latest.json.sig: HNMO $version."
