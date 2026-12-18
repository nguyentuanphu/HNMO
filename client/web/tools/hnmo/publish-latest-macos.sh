#!/usr/bin/env bash
# Notifies the HNMO hub for a macOS release and records explicit acceptance metadata to GITHUB_OUTPUT.
#
#   RELEASE_PUBLISH_KEY=<secret> HUB_URL=<hub address> publish-latest-macos.sh <version> <build sha>
#
# Outputs written to $GITHUB_OUTPUT on exit (defaulting to rejected on 10/11/13/errors/unconfigured):
#   hub_accepted=true|false
#   accepted_tag=<version or empty>
#   accepted_sha=<build sha or empty>
#
# Exit codes:
#   0  accepted (hub_accepted=true), superseded/held notice (hub_accepted=false), or unconfigured (hub_accepted=false)
#   2  usage error (hub_accepted=false)
#   *  propagated failure from publish-latest.sh such as 12, 13, 14, 15 (hub_accepted=false)
set -u

hub_accepted="false"
accepted_tag=""
accepted_sha=""

write_outputs() {
  [ -n "${GITHUB_OUTPUT:-}" ] || return 0
  {
    echo "hub_accepted=$hub_accepted"
    echo "accepted_tag=$accepted_tag"
    echo "accepted_sha=$accepted_sha"
  } >> "$GITHUB_OUTPUT"
}
trap write_outputs EXIT

version="${1:-}"
build_sha="${2:-${GITHUB_SHA:-}}"
if ! [[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || ! [[ "$build_sha" =~ ^[0-9a-fA-F]{7,64}$ ]]; then
  echo "Usage: publish-latest-macos.sh <version like 1.0.8> <commit sha>" >&2
  exit 2
fi

[ -z "${RELEASE_PUBLISH_KEY:-}" ] || echo "::add-mask::$RELEASE_PUBLISH_KEY"
[ -z "${HUB_URL:-}" ] || echo "::add-mask::$HUB_URL"

here="$(cd "$(dirname "$0")" && pwd)"
if [ -z "${RELEASE_PUBLISH_KEY:-}" ] || [ -z "${HUB_URL:-}" ]; then
  "$here/publish-latest.sh" "$version"
  exit $?
fi

rc=0
"$here/publish-latest.sh" "$version" || rc=$?
case "$rc" in
  0)
    hub_accepted="true"
    accepted_tag="$version"
    accepted_sha="$build_sha"
    exit 0
    ;;
  10|11)
    echo "The hub did not move to this version (see the warning above); the macOS files are uploaded and the release mirror will stay unchanged."
    exit 0
    ;;
  *)
    exit "$rc"
    ;;
esac
