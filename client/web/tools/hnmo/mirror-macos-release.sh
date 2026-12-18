#!/usr/bin/env bash
# Mirrors HNMO-macos.zip onto the hnmo-latest GitHub release ONLY when the hub accepted macOS for the
# exact tag, manifest digest, and build SHA, and ONLY when the mirror release's tag ref matches that exact SHA
# (skipping upload when the ref is behind, ahead, or diverged, or when the release version is newer).
#
#   HUB_ACCEPTED=true ACCEPTED_MANIFEST_SHA256=<hex64> GH_TOKEN=... GITHUB_REPOSITORY=owner/repo \
#     mirror-macos-release.sh <accepted tag> <accepted sha> <asset path> [release tag] [accepted manifest sha256]
set -euo pipefail

hub_accepted="${HUB_ACCEPTED:-false}"
accepted_tag="${1:-}"
accepted_sha="${2:-}"
asset_path="${3:-}"
release_tag="${4:-hnmo-latest}"
accepted_manifest_sha256="${5:-${ACCEPTED_MANIFEST_SHA256:-}}"
gh_bin="${GH_BIN:-gh}"
repo="${GITHUB_REPOSITORY:-}"

if [ "$hub_accepted" != "true" ]; then
  echo "::notice::Hub did not accept macOS for this build (hub_accepted=$hub_accepted); skipping $release_tag mirror upload."
  exit 0
fi

if ! [[ "$accepted_tag" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || ! [[ "$accepted_sha" =~ ^[0-9a-fA-F]{7,64}$ ]] || [ ! -s "$asset_path" ]; then
  echo "Usage: mirror-macos-release.sh <accepted tag like 1.0.8> <accepted sha> <non-empty asset path> [release tag] [accepted manifest sha256]" >&2
  exit 2
fi

if ! [[ "$accepted_manifest_sha256" =~ ^[0-9a-fA-F]{64}$ ]]; then
  echo "::error::Missing or invalid accepted_manifest_sha256 (expected 64 hex chars)." >&2
  exit 2
fi
accepted_manifest_sha256="$(printf '%s' "$accepted_manifest_sha256" | tr '[:upper:]' '[:lower:]')"

here="$(cd "$(dirname "$0")" && pwd)"
python3 "$here/verify-macos-zip.py" --zip "$asset_path" --manifest-sha256 "$accepted_manifest_sha256"

version_gt() {
  python3 - "$1" "$2" <<'PY'
import sys
def parse(v):
    return tuple(int(p) for p in v.split('.'))
sys.exit(0 if parse(sys.argv[1]) > parse(sys.argv[2]) else 1)
PY
}

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

view_rc=0
"$gh_bin" release view "$release_tag" --json tagName,name,targetCommitish > "$work/release.json" 2> "$work/view.err" || view_rc=$?
if [ "$view_rc" -ne 0 ]; then
  if grep -qiE 'release not found|not found|HTTP 404' "$work/view.err"; then
    echo "::warning::Release $release_tag does not exist yet; skipping $(basename "$asset_path") mirror."
    exit 0
  fi
  cat "$work/view.err" >&2
  echo "::error::Could not inspect release $release_tag before uploading $(basename "$asset_path")." >&2
  exit 1
fi

parsed_meta="$(python3 - "$work/release.json" "$accepted_tag" <<'PY'
import json, re, sys
try:
    data = json.load(open(sys.argv[1], encoding='utf-8'))
except Exception as exc:
    sys.stderr.write(f"::error::Invalid JSON from release metadata: {exc}\n")
    sys.exit(1)
if not isinstance(data, dict):
    sys.stderr.write("::error::Unexpected release metadata payload.\n")
    sys.exit(1)
accepted = tuple(int(p) for p in sys.argv[2].split('.'))
ver_re = re.compile(r'(?:^|[^0-9])v?([0-9]+\.[0-9]+\.[0-9]+)(?:$|[^0-9])')
newer_ver = ''
for field in ('tagName', 'name'):
    val = str(data.get(field) or '')
    for m in ver_re.finditer(val):
        cand = m.group(1)
        if tuple(int(p) for p in cand.split('.')) > accepted:
            if not newer_ver or tuple(int(p) for p in cand.split('.')) > tuple(int(p) for p in newer_ver.split('.')):
                newer_ver = cand
target = str(data.get('targetCommitish') or '').strip()
if not re.fullmatch(r'[0-9a-fA-F]{7,64}', target):
    target = ''
print(f"{newer_ver}|{target}")
PY
)"
IFS='|' read -r release_newer_ver target_commitish <<< "${parsed_meta//$'\r'/}"
if [ -n "$release_newer_ver" ]; then
  echo "::warning::Mirror release $release_tag already names newer version $release_newer_ver (accepted $accepted_tag); skipping $(basename "$asset_path") mirror upload."
  exit 0
fi

mirror_sha=""
if [ -n "$repo" ]; then
  tag_rc=0
  "$gh_bin" api "repos/$repo/git/refs/tags/$release_tag" --jq '[.object.type, .object.sha] | join("|")' > "$work/tagref.txt" 2> "$work/tagref.err" || tag_rc=$?
  if [ "$tag_rc" -eq 0 ]; then
    IFS='|' read -r ref_type ref_sha <<< "$(tr -d '\r\n' < "$work/tagref.txt")"
    if [ "$ref_type" = "tag" ] && [[ "$ref_sha" =~ ^[0-9a-fA-F]{7,64}$ ]]; then
      deref_rc=0
      "$gh_bin" api "repos/$repo/git/tags/$ref_sha" --jq '.object.sha' > "$work/deref.txt" 2> "$work/tagref.err" || deref_rc=$?
      if [ "$deref_rc" -ne 0 ]; then
        cat "$work/tagref.err" >&2
        echo "::error::Could not dereference annotated tag $release_tag." >&2
        exit 1
      fi
      mirror_sha="$(tr -d '\r\n' < "$work/deref.txt")"
    elif [[ "$ref_sha" =~ ^[0-9a-fA-F]{7,64}$ ]]; then
      mirror_sha="$ref_sha"
    fi
  elif ! grep -qiE 'not found|HTTP 404' "$work/tagref.err"; then
    cat "$work/tagref.err" >&2
    echo "::error::Could not read tag reference for $release_tag." >&2
    exit 1
  fi
fi

if [ -z "$mirror_sha" ] && [ -n "$target_commitish" ]; then
  mirror_sha="$target_commitish"
fi

if [ -z "$mirror_sha" ] || ! [[ "$mirror_sha" =~ ^[0-9a-fA-F]{7,64}$ ]]; then
  echo "::error::Could not verify current commit SHA for $release_tag; refusing mirror overwrite." >&2
  exit 1
fi

accepted_lower="$(printf '%s' "$accepted_sha" | tr '[:upper:]' '[:lower:]')"
mirror_lower="$(printf '%s' "$mirror_sha" | tr '[:upper:]' '[:lower:]')"

if [ "$mirror_lower" != "$accepted_lower" ]; then
  mirror_version=""
  if [ -n "$repo" ]; then
    ver_b64="$("$gh_bin" api "repos/$repo/contents/VERSION?ref=$mirror_sha" --jq '.content' 2>/dev/null | tr -d '\r\n' || true)"
    if [ -n "$ver_b64" ]; then
      mirror_version="$(python3 - "$ver_b64" <<'PY'
import base64, re, sys
try:
    raw = base64.b64decode(sys.argv[1]).decode('utf-8').strip()
except Exception:
    raw = ''
print(raw if re.fullmatch(r'[0-9]+\.[0-9]+\.[0-9]+', raw) else '')
PY
)"
      mirror_version="${mirror_version//$'\r'/}"
    fi
  fi
  if [ -z "$mirror_version" ] && git rev-parse --is-inside-work-tree >/dev/null 2>&1; then
    cand_ver="$(git show "$mirror_sha:VERSION" 2>/dev/null | tr -d '[:space:]' || true)"
    if [[ "$cand_ver" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
      mirror_version="$cand_ver"
    fi
  fi
  if [ -n "$mirror_version" ] && version_gt "$mirror_version" "$accepted_tag"; then
    echo "::warning::Mirror release $release_tag target $mirror_sha is newer version $mirror_version (accepted $accepted_tag); skipping $(basename "$asset_path") mirror upload."
    exit 0
  fi

  relation="unknown"
  if git rev-parse --is-inside-work-tree >/dev/null 2>&1 \
     && git cat-file -e "$accepted_sha^{commit}" 2>/dev/null \
     && git cat-file -e "$mirror_sha^{commit}" 2>/dev/null; then
    if git merge-base --is-ancestor "$accepted_sha" "$mirror_sha" 2>/dev/null; then
      relation="ahead"
    elif git merge-base --is-ancestor "$mirror_sha" "$accepted_sha" 2>/dev/null; then
      relation="behind"
    else
      relation="diverged"
    fi
  elif [ -n "$repo" ]; then
    cmp_rc=0
    "$gh_bin" api "repos/$repo/compare/$accepted_sha...$mirror_sha" --jq '.status' > "$work/cmp.txt" 2> "$work/cmp.err" || cmp_rc=$?
    if [ "$cmp_rc" -eq 0 ]; then
      relation="$(tr -d '\r\n' < "$work/cmp.txt")"
    else
      cat "$work/cmp.err" >&2
      echo "::error::Could not compare mirror commit $mirror_sha against accepted build $accepted_sha." >&2
      exit 1
    fi
  fi

  case "$relation" in
    identical) ;;
    behind|ahead|diverged)
      echo "::warning::Mirror release $release_tag is at $relation commit $mirror_sha instead of accepted build $accepted_sha; skipping $(basename "$asset_path") mirror upload."
      exit 0
      ;;
    *)
      echo "::error::Could not verify whether mirror release $release_tag ($mirror_sha) matches accepted build $accepted_sha; refusing mirror overwrite." >&2
      exit 1
      ;;
  esac
fi

"$gh_bin" release upload "$release_tag" "$asset_path" --clobber
