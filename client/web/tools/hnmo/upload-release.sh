#!/usr/bin/env bash
# Writes one HNMO release to the update storage (Cloudflare R2), in an order that makes "manifest.json is there" mean
# "the release is complete": first the archives and every files/<sha256> object, manifest.json last. Run by the
# release job of the package workflow, from the downloaded artifacts that the smoke tests started (never from a rebuild).
#
#   upload-release.sh <version> <unzipped HNMO folder> <folder holding HNMO.zip HNMO-macos.zip HNMO-linux.deb> [run number]
#
# Modes for decoupled release pipelines:
#   HNMO_SKIP_MACOS=1 : publish portable, Windows, Linux, and desktop client without HNMO-macos.zip or per-os/macos.
#   HNMO_MACOS_ONLY=1 : publish only HNMO-macos.zip, macOS files/<sha256>, and manifest-macos.json(.sig) to the same
#                       version without touching portable manifest.json or Windows/Linux archives.
#   HNMO_MACOS_CLIENT_ONLY=1 : publish only the macOS game client (HNMO-client-macos-x64.zip, HNMO-client-macos-arm64.zip,
#                       and/or legacy HNMO-client-macos.zip, each with its manifest and signature) to the same version.
#                       Optional HNMO_MACOS_CLIENT_ARCH=x64|arm64 selects one arch zip. A run of its own, so a client
#                       problem never stops the macOS server release.
#
# The desktop game client (HNMO-client.zip, Windows) is stored with the archives when the downloads folder has it, under
# the same write-once rule; HNMO_REQUIRE_CLIENT=1 (the release job) makes a missing one fail before anything is written.
#
# A version's objects are written once. When one is already there it must be the same bytes (size, and the SHA-256 kept
# as object metadata, or the MD5 ETag of an older single-part upload); different bytes under the same version stop the
# job with "version_conflict" before anything is written (raise VERSION for a new release). Rerunning after a stop in the
# middle finishes the job: objects already there and identical are skipped. Needs R2_BUCKET, AWS_ACCESS_KEY_ID,
# AWS_SECRET_ACCESS_KEY and R2_ACCOUNT_ID (or R2_ENDPOINT); names only are printed when one is missing, never values.
# AWS_BIN names the aws program (the test uses a fake one).
#
# Signed releases: when the folder holds manifest.json.sig, the whole folder is verified first (package-signing.py verify:
# both signatures against the keys the launcher embeds, every hash, the complete file set) and the signature is stored
# as releases/<version>/manifest.json.sig (and builds/<run>/) just before manifest.json, under the same write-once rule.
# HNMO_REQUIRE_SIGNED_RELEASE=1 makes an unsigned or badly signed folder fail (exit 5) before anything is written.
#
# Per-OS packages (I7): <downloads>/per-os/<target>/HNMO (target win-x64, macos, linux-x64, linux-arm64) is the unzipped,
# tested folder of that system's package, of this version. Each is checked like the main folder (version, every hash, its
# packageTarget; its signature when it has one, required when HNMO_REQUIRE_SIGNED_RELEASE=1 or when the main folder is
# signed), its files go to files/<sha256> with the others, and its manifest (and signature) is stored as
# releases/<version>/manifest-<target>.json(.sig), all of them before manifest.json, under the same write-once rule.
# HNMO_REQUIRE_PER_OS=1 (or true, yes) makes a missing one fail before anything is written. Without it (1.0.6: the release job passes
# the repository variable HNMO_REQUIRE_PER_OS, unset until 1.0.7) a release without them goes on with a warning.
#
# Exit codes: 0 done, 2 usage or secrets, 3 version_conflict, 4 the build and its manifest disagree, 5 signature missing
# or invalid, 1 any other failure.
set -euo pipefail

version="${1:-}"; folder="${2:-}"; downloads="${3:-}"; run="${4:-}"
if ! [[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || [ ! -d "$folder" ] || [ ! -d "$downloads" ]; then
  echo "Usage: upload-release.sh <version like 1.0.1> <HNMO folder> <downloads folder> [run number]" >&2; exit 2
fi
AWS_BIN="${AWS_BIN:-aws}"
absent=()
for name in R2_BUCKET AWS_ACCESS_KEY_ID AWS_SECRET_ACCESS_KEY; do [ -n "${!name:-}" ] || absent+=("$name"); done
[ -n "${R2_ENDPOINT:-}" ] || [ -n "${R2_ACCOUNT_ID:-}" ] || absent+=("R2_ACCOUNT_ID")
if [ "${#absent[@]}" -gt 0 ]; then
  echo "::error::The R2 secrets are not set (${absent[*]}): the release cannot be uploaded. Add them to the repository's Actions secrets."; exit 2
fi
endpoint="${R2_ENDPOINT:-https://$R2_ACCOUNT_ID.r2.cloudflarestorage.com}"
bucket="$R2_BUCKET"
skip_macos=0
case "$(printf '%s' "${HNMO_SKIP_MACOS:-0}" | tr '[:upper:]' '[:lower:]')" in
  1|true|yes) skip_macos=1 ;;
esac
macos_only=0
case "$(printf '%s' "${HNMO_MACOS_ONLY:-0}" | tr '[:upper:]' '[:lower:]')" in
  1|true|yes) macos_only=1 ;;
esac
macos_client_only=0
case "$(printf '%s' "${HNMO_MACOS_CLIENT_ONLY:-0}" | tr '[:upper:]' '[:lower:]')" in
  1|true|yes) macos_client_only=1 ;;
esac
if [ "$skip_macos" = 1 ] && [ "$macos_only" = 1 ]; then
  echo "::error::HNMO_SKIP_MACOS=1 and HNMO_MACOS_ONLY=1 cannot be used together." >&2
  exit 2
fi
if [ "$macos_client_only" = 1 ]; then
  if [ "$skip_macos" = 1 ] || [ "$macos_only" = 1 ]; then
    echo "::error::HNMO_MACOS_CLIENT_ONLY=1 is used alone, without HNMO_SKIP_MACOS or HNMO_MACOS_ONLY." >&2
    exit 2
  fi
  macos_only=1  # nothing of the portable, Windows or Linux release is touched either
fi
case "$(printf '%s' "${HNMO_REQUIRE_PER_OS:-0}" | tr '[:upper:]' '[:lower:]')" in
  1|true|yes) HNMO_REQUIRE_PER_OS=1 ;;
  *) HNMO_REQUIRE_PER_OS=0 ;;
esac

client_present=0
per_os=()  # the per-OS packages of this release (I7), by target
macos_client_stems=()
if [ "$macos_client_only" = 1 ]; then
  req_arch="$(printf '%s' "${HNMO_MACOS_CLIENT_ARCH:-}" | tr '[:upper:]' '[:lower:]')"
  case "$req_arch" in
    '')
      for stem in HNMO-client-macos-x64 HNMO-client-macos-arm64 HNMO-client-macos; do
        if [ -e "$downloads/$stem.zip" ] || [ -e "$downloads/$stem.manifest.json" ] || [ -e "$downloads/$stem.manifest.json.sig" ]; then
          macos_client_stems+=("$stem")
        fi
      done
      if [ "${#macos_client_stems[@]}" -eq 0 ]; then
        echo "::error::No macOS game client archive found (expected HNMO-client-macos-x64.zip, HNMO-client-macos-arm64.zip, or HNMO-client-macos.zip). Nothing was written."; exit 2
      fi
      ;;
    x64|arm64)
      macos_client_stems=("HNMO-client-macos-$req_arch")
      ;;
    *)
      echo "::error::HNMO_MACOS_CLIENT_ARCH must be x64 or arm64 (got '${HNMO_MACOS_CLIENT_ARCH}'). Nothing was written."; exit 2
      ;;
  esac
  archives=()
  for stem in "${macos_client_stems[@]}"; do
    for name in "$stem.manifest.json.sig" "$stem.manifest.json" "$stem.zip"; do
      if [ ! -s "$downloads/$name" ]; then
        echo "::error::$name is missing or empty. Nothing was written."; exit 2
      fi
      archives+=("$name")
    done
  done
elif [ "$macos_only" = 1 ]; then
  archives=(HNMO-macos.zip)
  expected_per_os=(macos)
  if [ -f "$downloads/per-os/macos/HNMO/manifest.json" ]; then
    per_os=(macos)
  else
    echo "::error::HNMO_MACOS_ONLY=1 and the macos package ($downloads/per-os/macos/HNMO) is missing. Nothing was written."
    exit 2
  fi
else
  if [ "$skip_macos" = 1 ]; then
    archives=(HNMO.zip HNMO-linux.deb)
    expected_per_os=(win-x64 linux-x64 linux-arm64)
  else
    archives=(HNMO.zip HNMO-macos.zip HNMO-linux.deb)
    expected_per_os=(win-x64 macos linux-x64 linux-arm64)
  fi
  if [ -s "$downloads/HNMO-client.zip" ] || [ -s "$downloads/HNMO-client.manifest.json" ] || [ -s "$downloads/HNMO-client.manifest.json.sig" ]; then
    client_present=1
  fi
  if [ "${HNMO_REQUIRE_CLIENT:-}" = 1 ] || [ "$client_present" = 1 ]; then
    if [ ! -s "$downloads/HNMO-client.zip" ]; then
      echo "::error::HNMO-client.zip is missing or empty. Nothing was written."; exit 2
    fi
    if [ ! -s "$downloads/HNMO-client.manifest.json" ] || [ ! -s "$downloads/HNMO-client.manifest.json.sig" ]; then
      echo "::error::HNMO-client.manifest.json or HNMO-client.manifest.json.sig is missing or empty. Nothing was written."; exit 5
    fi
    archives+=(HNMO-client.zip HNMO-client.manifest.json HNMO-client.manifest.json.sig)
  fi
  per_os_archives=(HNMO-windows-x64.zip HNMO-linux-x64.deb HNMO-linux-x64.tar.gz HNMO-linux-arm64.deb HNMO-linux-arm64.tar.gz)
  for pa in "${per_os_archives[@]}"; do
    if [ -s "$downloads/$pa" ]; then
      archives+=("$pa")
    elif [ "${HNMO_REQUIRE_PER_OS:-}" = 1 ]; then
      echo "::error::HNMO_REQUIRE_PER_OS=1 and per-OS archive $pa is missing or empty. Nothing was written."; exit 2
    fi
  done
  for os_target in "${expected_per_os[@]}"; do
    if [ -f "$downloads/per-os/$os_target/HNMO/manifest.json" ]; then
      per_os+=("$os_target")
    elif [ "${HNMO_REQUIRE_PER_OS:-}" = 1 ]; then
      echo "::error::HNMO_REQUIRE_PER_OS=1 and the $os_target package ($downloads/per-os/$os_target/HNMO) is missing. Nothing was written."; exit 2
    fi
  done
  if [ "${#per_os[@]}" -lt "${#expected_per_os[@]}" ]; then
    per_os_summary="none"
    if [ "${#per_os[@]}" -gt 0 ]; then per_os_summary="${per_os[*]}"; fi
    echo "::warning::Per-OS packages in this release: $per_os_summary (of ${expected_per_os[*]}); a host whose system has none keeps updating its folder as it is."
  fi
fi
work="$(mktemp -d)"; trap 'rm -rf "$work"' EXIT

r2() { "$AWS_BIN" "$@" --endpoint-url "$endpoint"; }
jget() { python3 -c 'import json,sys; d=json.load(sys.stdin); v=d.get(sys.argv[1]) if sys.argv[1] != "Metadata.sha256" else (d.get("Metadata") or {}).get("sha256"); print("" if v is None else v)' "$1"; }
fail() { echo "::error::$*"; exit 1; }

# Sets HEAD_JSON; 0 = there, 1 = not there, 2 = the storage could not be asked (never treated as "not there").
head_object() {
  local err="$work/head.err"
  if HEAD_JSON="$(r2 s3api head-object --bucket "$bucket" --key "$1" 2>"$err")"; then return 0; fi
  if grep -qiE 'not found|404|NoSuchKey' "$err"; then return 1; fi
  return 2
}

# 1. Each build must be what its manifest says: same version, every listed file present with the listed hash (and a per-OS
#    package names its own target). files.tsv: hash, size, the file to upload (one line per distinct hash).
if [ "$macos_only" != 1 ]; then
  [ -f "$folder/manifest.json" ] || fail "$folder/manifest.json is missing."
fi
check_build() { # <folder> <target or empty>
python3 - "$version" "$1" "$work/files.tsv" "$2" <<'PY'
import hashlib, json, os, sys
version, folder, out, target = sys.argv[1:5]
m = json.load(open(os.path.join(folder, 'manifest.json'), encoding='utf-8'))
if m.get('version') != version:
    print(f"::error::The manifest of {folder} is for {m.get('version')!r}, VERSION is {version!r}."); sys.exit(1)
if target and (m.get('buildMetadata') or {}).get('packageTarget') != target:
    print(f"::error::{folder} is not the {target} package (its manifest names {(m.get('buildMetadata') or {}).get('packageTarget')!r})."); sys.exit(1)
if not m.get('files'):
    print("::error::The manifest lists no files."); sys.exit(1)
seen = {}
for f in m['files']:
    path, sha = f['path'], f['sha256']
    if path.startswith('/') or '\\' in path or any(p in ('', '.', '..') for p in path.split('/')):
        print(f"::error::Unsafe path in the manifest: {path}"); sys.exit(1)
    full = os.path.join(folder, path)
    if not os.path.isfile(full):
        print(f"::error::The manifest lists {path}, which is not in the folder."); sys.exit(1)
    h = hashlib.sha256()
    with open(full, 'rb') as fh:
        for chunk in iter(lambda: fh.read(1 << 20), b''):
            h.update(chunk)
    if h.hexdigest() != sha:
        print(f"::error::{path} does not match its hash in the manifest."); sys.exit(1)
    seen.setdefault(sha, (full, os.path.getsize(full)))
known = set()
if os.path.exists(out):
    known = {line.split('\t', 1)[0] for line in open(out, encoding='utf-8') if line.strip()}
with open(out, 'a', newline='\n', encoding='utf-8') as fh:  # LF on every system: the shell reads these lines
    for sha, (full, size) in seen.items():
        if sha not in known:
            fh.write(f"{sha}\t{size}\t{full}\n")
print(f"manifest ok ({target or 'main'}): {len(m['files'])} files, {len(seen)} distinct")
PY
}
if [ "$macos_only" != 1 ]; then
  check_build "$folder" "" || exit 4
fi
for os_target in ${per_os[@]+"${per_os[@]}"}; do check_build "$downloads/per-os/$os_target/HNMO" "$os_target" || exit 4; done
for name in ${archives[@]+"${archives[@]}"}; do [ -s "$downloads/$name" ] || fail "$downloads/$name is missing or empty."; done

# 1b. The signature: verified when present, required when HNMO_REQUIRE_SIGNED_RELEASE=1.
signed=0
if [ "$macos_client_only" = 1 ]; then
  for stem in ${macos_client_stems[@]+"${macos_client_stems[@]}"}; do
    expected_arch=""
    case "$stem" in
      HNMO-client-macos-x64) expected_arch="x64" ;;
      HNMO-client-macos-arm64) expected_arch="arm64" ;;
    esac
    verify_args=(verify-client --zip "$downloads/$stem.zip" --manifest "$downloads/$stem.manifest.json" --sig "$downloads/$stem.manifest.json.sig" --version "$version")
    if [ -n "${HNMO_CLIENT_PUBLIC_KEY:-}" ]; then
      verify_args+=(--public-key "$HNMO_CLIENT_PUBLIC_KEY")
    fi
    python3 "$(dirname "$0")/../package-signing.py" "${verify_args[@]}" || { echo "::error::The macOS game client signature for $stem.zip does not verify. Nothing was written."; exit 5; }
    python3 - "$downloads/$stem.manifest.json" "$stem.zip" "$expected_arch" <<'PY' || exit 5
import json, sys
doc = json.load(open(sys.argv[1], encoding='utf-8'))
expected_file, expected_arch = sys.argv[2], sys.argv[3]
if (doc['file'], doc['platform']) != (expected_file, 'macos'):
    print(f"::error::The manifest is for {doc['file']} ({doc['platform']}), not for {expected_file} (macos). Nothing was written."); sys.exit(1)
if expected_arch and doc.get('arch') != expected_arch:
    print(f"::error::The manifest for {expected_file} is for arch {doc.get('arch')!r}, expected {expected_arch!r}. Nothing was written."); sys.exit(1)
if not expected_arch and doc.get('arch') not in ('x64', 'arm64'):
    print(f"::error::The manifest for {expected_file} has unsupported arch {doc.get('arch')!r}. Nothing was written."); sys.exit(1)
PY
  done
elif [ "$macos_only" = 1 ]; then
  os_folder="$downloads/per-os/macos/HNMO"
  if [ -f "$os_folder/manifest.json.sig" ]; then
    python3 "$(dirname "$0")/../package-signing.py" verify --folder "$os_folder" --target macos || { echo "::error::The signature of the macos package does not verify. Nothing was written."; exit 5; }
    signed=1
  elif [ "${HNMO_REQUIRE_SIGNED_RELEASE:-}" = 1 ]; then
    echo "::error::The macos package has no manifest.json.sig while HNMO_REQUIRE_SIGNED_RELEASE=1: an unsigned build is not released. Nothing was written."; exit 5
  else
    echo "::warning::This macOS release is UNSIGNED (no manifest.json.sig). Signed launchers refuse it."
  fi
else
  if [ -f "$folder/manifest.json.sig" ]; then
    target="$(python3 -c 'import json,sys; m=json.load(open(sys.argv[1],encoding="utf-8")); print((m.get("buildMetadata") or {}).get("packageTarget") or "")' "$folder/manifest.json")"
    if [ -z "$target" ]; then echo "::error::The signed manifest names no packageTarget: the signature cannot be checked."; exit 5; fi
    python3 "$(dirname "$0")/../package-signing.py" verify --folder "$folder" --target "$target" || { echo "::error::The release signature does not verify. Nothing was written."; exit 5; }
    signed=1
  elif [ "${HNMO_REQUIRE_SIGNED_RELEASE:-}" = 1 ]; then
    echo "::error::HNMO_REQUIRE_SIGNED_RELEASE=1 and the folder has no manifest.json.sig: an unsigned build is not released. Nothing was written."; exit 5
  else
    echo "::warning::This release is UNSIGNED (no manifest.json.sig). Signed launchers refuse it."
  fi

  for os_target in ${per_os[@]+"${per_os[@]}"}; do
    os_folder="$downloads/per-os/$os_target/HNMO"
    if [ -f "$os_folder/manifest.json.sig" ]; then
      python3 "$(dirname "$0")/../package-signing.py" verify --folder "$os_folder" --target "$os_target" || { echo "::error::The signature of the $os_target package does not verify. Nothing was written."; exit 5; }
    elif [ "$signed" = 1 ] || [ "${HNMO_REQUIRE_SIGNED_RELEASE:-}" = 1 ]; then
      echo "::error::The $os_target package has no manifest.json.sig while the release is signed: signed launchers would refuse it. Nothing was written."; exit 5
    fi
  done

  if [ "${HNMO_REQUIRE_CLIENT:-}" = 1 ] || [ "$client_present" = 1 ]; then
    verify_args=(verify-client --zip "$downloads/HNMO-client.zip" --manifest "$downloads/HNMO-client.manifest.json" --sig "$downloads/HNMO-client.manifest.json.sig" --version "$version")
    if [ -n "${HNMO_CLIENT_PUBLIC_KEY:-}" ]; then
      verify_args+=(--public-key "$HNMO_CLIENT_PUBLIC_KEY")
    fi
    python3 "$(dirname "$0")/../package-signing.py" "${verify_args[@]}" || { echo "::error::The desktop client signature does not verify. Nothing was written."; exit 5; }
  fi
fi

# 2. Compare what is already stored for this version with this build, before anything is written.
state_file="$work/state.tsv"
: > "$state_file"
set_state() { printf '%s\t%s\n' "$1" "$2" >> "$state_file"; }
get_state() { awk -F '\t' -v k="$1" '$1==k{v=$2} END{printf "%s", v}' "$state_file"; }
conflicts=()
for name in ${archives[@]+"${archives[@]}"}; do
  file="$downloads/$name"; key="releases/$version/$name"
  size="$(stat -c %s "$file")"; sha="$(sha256sum "$file" | cut -d' ' -f1)"
  rc=0; head_object "$key" || rc=$?
  case "$rc" in
    1) set_state "$name" write ;;
    2) fail "The storage did not answer for $key (not treated as missing)." ;;
    0)
      remote_size="$(printf '%s' "$HEAD_JSON" | jget ContentLength)"
      remote_sha="$(printf '%s' "$HEAD_JSON" | jget Metadata.sha256)"
      remote_etag="$(printf '%s' "$HEAD_JSON" | jget ETag | tr -d '"')"
      if [ "$remote_size" != "$size" ]; then conflicts+=("$name (size $remote_size, this build $size)")
      elif [ -n "$remote_sha" ]; then
        if [ "$remote_sha" = "$sha" ]; then set_state "$name" same; else conflicts+=("$name (SHA-256 differs)"); fi
      elif [[ "$remote_etag" =~ ^[0-9a-f]{32}$ ]]; then
        if [ "$remote_etag" = "$(md5sum "$file" | cut -d' ' -f1)" ]; then set_state "$name" same; else conflicts+=("$name (MD5 differs)"); fi
      else
        echo "::notice::$key has no SHA-256 on record and a multipart ETag: compared by size only."; set_state "$name" same
      fi ;;
  esac
done
if [ "$macos_only" != 1 ]; then
  rc=0; head_object "releases/$version/manifest.json" || rc=$?
  case "$rc" in
    1) set_state manifest.json write ;;
    2) fail "The storage did not answer for releases/$version/manifest.json (not treated as missing)." ;;
    0)
      r2 s3 cp "s3://$bucket/releases/$version/manifest.json" "$work/remote-manifest.json" --only-show-errors || fail "Could not read the stored manifest."
      if cmp -s "$work/remote-manifest.json" "$folder/manifest.json"; then set_state manifest.json same; else conflicts+=("manifest.json (differs)"); fi ;;
  esac
  if [ "$signed" = 1 ]; then
    rc=0; head_object "releases/$version/manifest.json.sig" || rc=$?
    case "$rc" in
      1) set_state manifest.json.sig write ;;
      2) fail "The storage did not answer for releases/$version/manifest.json.sig (not treated as missing)." ;;
      0)
        r2 s3 cp "s3://$bucket/releases/$version/manifest.json.sig" "$work/remote-manifest.json.sig" --only-show-errors || fail "Could not read the stored signature."
        if cmp -s "$work/remote-manifest.json.sig" "$folder/manifest.json.sig"; then set_state manifest.json.sig same; else conflicts+=("manifest.json.sig (differs)"); fi ;;
    esac
  fi
fi
# The per-OS manifests (and signatures), stored under releases/<version>/manifest-<target>.json(.sig).
per_os_objects=()  # "<stored name>\t<local file>"
for os_target in ${per_os[@]+"${per_os[@]}"}; do
  per_os_objects+=("manifest-$os_target.json"$'\t'"$downloads/per-os/$os_target/HNMO/manifest.json")
  if [ -f "$downloads/per-os/$os_target/HNMO/manifest.json.sig" ]; then
    per_os_objects+=("manifest-$os_target.json.sig"$'\t'"$downloads/per-os/$os_target/HNMO/manifest.json.sig")
  fi
done
for entry in ${per_os_objects[@]+"${per_os_objects[@]}"}; do
  name="${entry%%$'\t'*}"; file="${entry#*$'\t'}"
  rc=0; head_object "releases/$version/$name" || rc=$?
  case "$rc" in
    1) set_state "$name" write ;;
    2) fail "The storage did not answer for releases/$version/$name (not treated as missing)." ;;
    0)
      r2 s3 cp "s3://$bucket/releases/$version/$name" "$work/remote-$name" --only-show-errors || fail "Could not read the stored $name."
      if cmp -s "$work/remote-$name" "$file"; then set_state "$name" same; else conflicts+=("$name (differs)"); fi ;;
  esac
done
if [ "${#conflicts[@]}" -gt 0 ]; then
  echo "::error::version_conflict: HNMO $version is already stored with different bytes: ${conflicts[*]}. Nothing was written. Raise VERSION for a new release."
  exit 3
fi

# 3. Archives, then the files, then (last) the manifest.
for name in ${archives[@]+"${archives[@]}"}; do
  if [ "$(get_state "$name")" = write ]; then
    sha="$(sha256sum "$downloads/$name" | cut -d' ' -f1)"
    r2 s3 cp "$downloads/$name" "s3://$bucket/releases/$version/$name" --metadata "sha256=$sha" --only-show-errors || fail "Upload of $name failed."
    echo "Uploaded releases/$version/$name"
  else
    echo "releases/$version/$name is already there with the same bytes."
  fi
done

if [ "$macos_client_only" != 1 ]; then
r2 s3 ls "s3://$bucket/files/" > "$work/have.txt" || fail "Could not list files/ on the storage."
awk 'NF >= 4 {print $4 "\t" $3}' "$work/have.txt" | sort -u > "$work/have.tsv"
python3 - "$work/files.tsv" "$work/have.tsv" "$work/upload.tsv" <<'PY'
import sys
want, have, out = sys.argv[1:4]
got = dict(line.rstrip('\n').split('\t') for line in open(have) if line.strip())
with open(out, 'w', newline='\n') as fh:
    for line in open(want):
        sha, size, path = line.rstrip('\n').split('\t', 2)
        if got.get(sha) != size:  # absent, or another size (a cut-off earlier upload): written again
            fh.write(f"{sha}\t{size}\t{path}\n")
PY
echo "$(wc -l < "$work/upload.tsv") files to upload"
export -f r2; export AWS_BIN endpoint bucket
upload_one() { # a line of upload.tsv: hash, size, the file
  local hash size path; IFS=$'\t' read -r hash size path <<< "$1"
  r2 s3 cp "$path" "s3://$bucket/files/$hash" --only-show-errors || { echo "::error::Upload of files/$hash ($path) failed."; return 1; }
}
export -f upload_one
if [ -s "$work/upload.tsv" ]; then
  tr '\n' '\0' < "$work/upload.tsv" | xargs -0 -r -P "${R2_UPLOAD_PARALLEL:-8}" -n 1 bash -c 'upload_one "$0"' || fail "Some files could not be uploaded; the manifest was not written."
fi
# Every file the manifest names must now be on the storage with its size, before the manifest is written.
r2 s3 ls "s3://$bucket/files/" | awk 'NF >= 4 {print $4 "\t" $3}' | sort -u > "$work/have2.tsv" || fail "Could not list files/ on the storage."
python3 - "$work/files.tsv" "$work/have2.tsv" <<'PY' || fail "Some files are missing on the storage after the upload; the manifest was not written."
import sys
got = dict(line.rstrip('\n').split('\t') for line in open(sys.argv[2]) if line.strip())
bad = [l.split('\t')[2].strip() for l in open(sys.argv[1]) if got.get(l.split('\t')[0]) != l.split('\t')[1]]
if bad:
    print(f"missing or wrong size: {len(bad)} (first: {bad[0]})"); sys.exit(1)
PY
fi

# The per-OS manifests (each signature before its manifest), after every file and before the main manifest.json.
for os_target in ${per_os[@]+"${per_os[@]}"}; do
  for name in "manifest-$os_target.json.sig" "manifest-$os_target.json"; do
    case "$name" in *.sig) local_file="$downloads/per-os/$os_target/HNMO/manifest.json.sig" ;; *) local_file="$downloads/per-os/$os_target/HNMO/manifest.json" ;; esac
    [ -f "$local_file" ] || continue
    if [ "$(get_state "$name")" = write ]; then
      r2 s3 cp "$local_file" "s3://$bucket/releases/$version/$name" --content-type application/json --only-show-errors || fail "Upload of $name failed."
      echo "Uploaded releases/$version/$name"
    else
      echo "releases/$version/$name is already there with the same bytes."
    fi
  done
done

# The signature goes up before the manifest: a stored manifest of a signed release always has its signature next to it.
if [ "$macos_only" != 1 ]; then
  if [ "$signed" = 1 ]; then
    if [ -n "$run" ]; then
      r2 s3 cp "$folder/manifest.json.sig" "s3://$bucket/builds/$run/manifest.json.sig" --content-type application/json --only-show-errors || fail "Upload of builds/$run/manifest.json.sig failed."
    fi
    if [ "$(get_state manifest.json.sig)" = write ]; then
      r2 s3 cp "$folder/manifest.json.sig" "s3://$bucket/releases/$version/manifest.json.sig" --content-type application/json --only-show-errors || fail "Upload of the signature failed."
      echo "Uploaded releases/$version/manifest.json.sig"
    else
      echo "releases/$version/manifest.json.sig is already there with the same bytes."
    fi
  fi
  if [ -n "$run" ]; then
    r2 s3 cp "$folder/manifest.json" "s3://$bucket/builds/$run/manifest.json" --content-type application/json --only-show-errors || fail "Upload of builds/$run/manifest.json failed."
  fi
  if [ "$(get_state manifest.json)" = write ]; then
    r2 s3 cp "$folder/manifest.json" "s3://$bucket/releases/$version/manifest.json" --content-type application/json --only-show-errors || fail "Upload of the manifest failed."
    echo "Uploaded releases/$version/manifest.json (last)"
  else
    echo "releases/$version/manifest.json is already there with the same bytes."
  fi
fi

# 4. Everything of the release is there, with the sizes of this build.
for name in ${archives[@]+"${archives[@]}"}; do
  rc=0; head_object "releases/$version/$name" || rc=$?
  [ "$rc" = 0 ] && [ "$(printf '%s' "$HEAD_JSON" | jget ContentLength)" = "$(stat -c %s "$downloads/$name")" ] || fail "releases/$version/$name is not on the storage as expected after the upload."
done
if [ "$macos_only" != 1 ]; then
  rc=0; head_object "releases/$version/manifest.json" || rc=$?
  [ "$rc" = 0 ] || fail "releases/$version/manifest.json is not on the storage after the upload."
  if [ "$signed" = 1 ]; then
    rc=0; head_object "releases/$version/manifest.json.sig" || rc=$?
    [ "$rc" = 0 ] || fail "releases/$version/manifest.json.sig is not on the storage after the upload."
  fi
fi
for entry in ${per_os_objects[@]+"${per_os_objects[@]}"}; do
  name="${entry%%$'\t'*}"
  rc=0; head_object "releases/$version/$name" || rc=$?
  [ "$rc" = 0 ] || fail "releases/$version/$name is not on the storage after the upload."
done
if [ "$macos_client_only" = 1 ]; then
  echo "HNMO $version macOS game client is on the update storage."
elif [ "$macos_only" = 1 ]; then
  echo "HNMO $version macOS release is complete on the update storage (per-OS package: macos)."
else
  per_os_suffix=""
  if [ "${#per_os[@]}" -gt 0 ]; then per_os_suffix=" (per-OS packages: ${per_os[*]})"; fi
  echo "HNMO $version is complete on the update storage${per_os_suffix}."
fi
