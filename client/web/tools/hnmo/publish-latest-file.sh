#!/usr/bin/env bash
# Puts the host update flow's latest file (latest.json + latest.json.sig, made by tools/write-latest-file.py) at the root
# of the update storage (Cloudflare R2, served as https://download.hnmo.au/latest.json), after the release itself is
# there. Every HNMO launcher reads it once a week to learn that a newer version exists (owner, 12 Dec 2026).
#
#   publish-latest-file.sh <version> <folder holding latest.json and latest.json.sig>
#   publish-latest-file.sh --store <version> <folder ...>
#   publish-latest-file.sh --withdraw <older version> <folder holding that version's latest.json and latest.json.sig>
#
# Checks before anything is written: the pair verifies with the keys the launcher embeds and names <version>;
# releases/<version>/manifest.json is on the storage (the release is complete); the latest file on the storage, when
# there is one, is not for a newer version (the file never moves back by itself: exit 10, nothing written).
#
# --store (i366) keeps the signed pair next to its release, as releases/<version>/latest.json(.sig), while the version is
# tested; the public file stays as it is. release-to-everyone.py publishes it after the owner's button, without a signing
# key. A complete pair stored by an earlier run is kept.
#
# --withdraw is the one way back, for a release that must not reach more hosts: the pair is a normal signed latest file
# for the older version (write-latest-file.py --version <older>, signed by the hub as kind "latest"), the storage must
# name a NEWER version now (else exit 11, nothing written), and the move is printed as a warning. Launchers that read it
# drop a plan for the withdrawn version that is not counting down yet (HostUpdatePlanner.Detected); a countdown or an
# install already running is not stopped by the file (the hub's update-check decides; withdraw the release there too).
#
# latest.json is written first, then latest.json.sig, both with a short cache time (max-age=300). A launcher reading
# between the two (or from a cache holding one old and one new) finds a signature that doesn't match: it reads again
# 15 minutes later, a few times, before its usual 12 hours.
# Needs the same R2 secrets as upload-release.sh (R2_BUCKET, AWS_ACCESS_KEY_ID, AWS_SECRET_ACCESS_KEY, R2_ACCOUNT_ID or
# R2_ENDPOINT); names only are printed when one is missing. AWS_BIN names the aws program (the test uses a fake one).
# HNMO_LATEST_PUBLIC_KEY names another public key to verify with (tests only; never in the release job).
#
# Exit codes: 0 written (or already the same bytes), 2 usage or secrets, 4 the pair does not verify, 6 the release is
# not on the storage, 10 the storage already names a newer version, 11 --withdraw with nothing newer to withdraw,
# 1 any other failure.
set -euo pipefail

withdraw=0
store=0
case "${1:-}" in
  --withdraw) withdraw=1; shift ;;
  --store) store=1; shift ;;
esac
version="${1:-}"; folder="${2:-}"
if ! [[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || [ ! -s "$folder/latest.json" ] || [ ! -s "$folder/latest.json.sig" ]; then
  echo "Usage: publish-latest-file.sh [--withdraw|--store] <version like 1.0.6> <folder with latest.json and latest.json.sig>" >&2; exit 2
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

if [ "$store" = 1 ]; then
  prefix="releases/$version"
  if ! r2 s3api head-object --bucket "$bucket" --key "$prefix/latest.json.sig" > /dev/null 2> "$work/head.err"; then
    grep -qiE 'not found|404|NoSuchKey' "$work/head.err" || fail "The storage did not answer for $prefix/latest.json.sig."
    # The signature last: it stands for a complete pair.
    r2 s3 cp "$folder/latest.json" "s3://$bucket/$prefix/latest.json" --content-type application/json --only-show-errors || fail "Upload of $prefix/latest.json failed."
    r2 s3 cp "$folder/latest.json.sig" "s3://$bucket/$prefix/latest.json.sig" --content-type application/json --only-show-errors || fail "Upload of $prefix/latest.json.sig failed."
    echo "Stored the signed latest file of HNMO $version next to its release."
  else
    echo "The signed latest file of HNMO $version is already stored; it was kept."
  fi
  exit 0
fi

# 3. Never move back without --withdraw: compare with the latest file already there.
newer() { python3 -c 'import sys; a=tuple(map(int,sys.argv[1].split("."))); b=tuple(map(int,sys.argv[2].split("."))); sys.exit(0 if a>b else 1)' "$1" "$2"; }
remote_version=""
if r2 s3 cp "s3://$bucket/latest.json" "$work/remote.json" --only-show-errors 2> "$work/get.err"; then
  if cmp -s "$work/remote.json" "$folder/latest.json"; then
    echo "latest.json is already HNMO $version (same bytes)."
  fi
  remote_version="$(python3 -c 'import json,sys; d=json.load(open(sys.argv[1],encoding="utf-8")); print(d.get("version","") if isinstance(d,dict) else "")' "$work/remote.json" 2>/dev/null || true)"
elif ! grep -qiE 'not found|404|NoSuchKey|does not exist' "$work/get.err"; then
  fail "The storage did not answer for latest.json."
fi
remote_newer=0
if [[ "$remote_version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] && newer "$remote_version" "$version"; then remote_newer=1; fi
if [ "$withdraw" = 1 ]; then
  if [ "$remote_newer" != 1 ]; then
    echo "::error::--withdraw: the storage's latest.json names ${remote_version:-nothing}, not a version newer than $version: nothing to withdraw, nothing was written."; exit 11
  fi
  echo "::warning::Withdrawing HNMO $remote_version: latest.json goes back to HNMO $version. Hosts that have not started the update to $remote_version drop it at their next read."
elif [ "$remote_newer" = 1 ]; then
  echo "::notice::The storage's latest.json already names HNMO $remote_version, newer than $version: nothing was written (use --withdraw to go back on purpose)."; exit 10
fi

# 4. The file first, then its signature (see the top: a reader in between reads again in 15 minutes).
r2 s3 cp "$folder/latest.json" "s3://$bucket/latest.json" --content-type application/json --cache-control "public, max-age=300" --only-show-errors || fail "Upload of latest.json failed."
r2 s3 cp "$folder/latest.json.sig" "s3://$bucket/latest.json.sig" --content-type application/json --cache-control "public, max-age=300" --only-show-errors || fail "Upload of latest.json.sig failed."
if [ "$withdraw" = 1 ]; then
  echo "Withdrew HNMO $remote_version: latest.json and latest.json.sig now name HNMO $version."
else
  echo "Wrote latest.json and latest.json.sig: HNMO $version."
fi
