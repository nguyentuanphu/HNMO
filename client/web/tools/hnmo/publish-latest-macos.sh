#!/usr/bin/env bash
# Notifies the HNMO hub for a macOS release, bound to the exact macOS manifest SHA-256 and commit SHA,
# and records explicit acceptance metadata to GITHUB_OUTPUT.
#
#   RELEASE_PUBLISH_KEY=<secret> HUB_URL=<hub address> publish-latest-macos.sh <version> <build sha> <manifest-macos.json path>
#
# Outputs written to $GITHUB_OUTPUT on exit (defaulting to rejected on 10/11/12/13/errors/unconfigured):
#   hub_accepted=true|false
#   accepted_tag=<version or empty>
#   accepted_sha=<build sha or empty>
#   accepted_manifest_sha256=<manifest sha256 or empty>
#
# Exit codes:
#   0  accepted with matching echoed macosManifestSha256 and commitSha (hub_accepted=true),
#      superseded/held notice (hub_accepted=false), or unconfigured (hub_accepted=false)
#   0  also when the hub keeps the version for the testers (hub_accepted=false): sent with --test, so macOS files never make
#      a version public; once it is, the same request adds macOS to it. release-to-everyone.py mirrors them later
#   2  usage or unreadable/missing manifest file (hub_accepted=false)
#   *  propagated failure from publish-latest.sh such as 12 (manifest-mismatch/not-uploaded), 13, 14, 15 (hub_accepted=false)
set -u

hub_accepted="false"
accepted_tag=""
accepted_sha=""
accepted_manifest_sha256=""

write_outputs() {
  [ -n "${GITHUB_OUTPUT:-}" ] || return 0
  {
    echo "hub_accepted=$hub_accepted"
    echo "accepted_tag=$accepted_tag"
    echo "accepted_sha=$accepted_sha"
    echo "accepted_manifest_sha256=$accepted_manifest_sha256"
  } >> "$GITHUB_OUTPUT"
}
trap write_outputs EXIT

version="${1:-}"
build_sha="${2:-${GITHUB_SHA:-}}"
manifest_path="${3:-}"
if ! [[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || ! [[ "$build_sha" =~ ^[0-9a-fA-F]{7,64}$ ]] || [ -z "$manifest_path" ]; then
  echo "Usage: publish-latest-macos.sh <version like 1.0.8> <commit sha> <manifest-macos.json path>" >&2
  exit 2
fi

if [ ! -f "$manifest_path" ] || [ ! -r "$manifest_path" ] || [ ! -s "$manifest_path" ]; then
  echo "::error::macOS manifest file is missing, unreadable, or empty: $manifest_path" >&2
  exit 2
fi

build_sha="$(printf '%s' "$build_sha" | tr '[:upper:]' '[:lower:]')"
local_digest="$(python3 -c 'import hashlib,sys; print(hashlib.sha256(open(sys.argv[1],"rb").read()).hexdigest().lower())' "$manifest_path" 2>/dev/null | tr -d '\r\n')"
if ! [[ "$local_digest" =~ ^[0-9a-f]{64}$ ]]; then
  echo "::error::Could not compute SHA-256 digest for $manifest_path" >&2
  exit 2
fi

if [ "${GITHUB_ACTIONS:-}" = "true" ]; then
  [ -z "${RELEASE_PUBLISH_KEY:-}" ] || echo "::add-mask::$RELEASE_PUBLISH_KEY"
  [ -z "${ACTIONS_ID_TOKEN_REQUEST_TOKEN:-}" ] || echo "::add-mask::$ACTIONS_ID_TOKEN_REQUEST_TOKEN"
  [ -z "${HUB_URL:-}" ] || echo "::add-mask::$HUB_URL"
fi

here="$(cd "$(dirname "$0")" && pwd)"
has_oidc=0
if [ -n "${ACTIONS_ID_TOKEN_REQUEST_URL:-}" ] && [ -n "${ACTIONS_ID_TOKEN_REQUEST_TOKEN:-}" ]; then has_oidc=1; fi
if [ -z "${HUB_URL:-}" ] || { [ "$has_oidc" != 1 ] && [ -z "${RELEASE_PUBLISH_KEY:-}" ]; }; then
  "$here/publish-latest.sh" "$version"
  exit $?
fi

rc=0
"$here/publish-latest.sh" --test --macos-manifest-sha256 "$local_digest" --commit-sha "$build_sha" "$version" || rc=$?
case "$rc" in
  0)
    hub_accepted="true"
    accepted_tag="$version"
    accepted_sha="$build_sha"
    accepted_manifest_sha256="$local_digest"
    exit 0
    ;;
  10|11)
    echo "The hub did not move to this version (see the warning above); the macOS files are uploaded and the release mirror will stay unchanged."
    exit 0
    ;;
  16)
    echo "The macOS files are uploaded and wait with this version for \"Release to everyone\"; the release mirror stays unchanged."
    exit 0
    ;;
  *)
    exit "$rc"
    ;;
esac
