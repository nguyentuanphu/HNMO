#!/usr/bin/env bash
# Tells the HNMO hub that a release is on the update storage, so its download link and the servers' update check
# follow it (POST <hub>/api/publish-release). Used by the last step of the package workflow.
#
#   RELEASE_PUBLISH_KEY=<secret> HUB_URL=<hub address> publish-latest.sh <version>
#
# The request is {tag, timestamp, signature}; signature = HMAC-SHA256 (hex) of "publish-release\n<tag>\n<unix seconds>"
# with RELEASE_PUBLISH_KEY. The key is read from the environment only (never an argument, never printed), and every
# attempt is signed again, because the hub accepts a signature once. Without the key or the hub address it says so and
# ends well (not configured); a refusal by the hub fails.
set -u
tag="${1:-}"
if ! [[ "$tag" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then echo "Usage: publish-latest.sh <version like 1.0.1>" >&2; exit 2; fi
if [ -z "${RELEASE_PUBLISH_KEY:-}" ] || [ -z "${HUB_URL:-}" ]; then
  echo "::notice::RELEASE_PUBLISH_KEY or HUB_URL is not set: the latest release is not set automatically. Set $tag as the latest release in the hub console."
  exit 0
fi
hub="${HUB_URL%/}"
case "$hub" in https://*) ;; *) echo "::error::HUB_URL must start with https://"; exit 1 ;; esac
body="$(mktemp)"; trap 'rm -f "$body"' EXIT

# The signature is made by python3 from the environment, so the key is not on any command line.
sign() { python3 -c 'import hashlib,hmac,os,sys; print(hmac.new(os.environ["RELEASE_PUBLISH_KEY"].strip().encode(), ("publish-release\n%s\n%s" % (sys.argv[1], sys.argv[2])).encode(), hashlib.sha256).hexdigest())' "$1" "$2"; }

for attempt in 1 2 3 4 5; do
  stamp="$(date -u +%s)"
  signature="$(sign "$tag" "$stamp")" || { echo "::error::Could not sign the request."; exit 1; }
  code="$(curl -sS --fail-with-body --max-time 30 -o "$body" -w '%{http_code}' -X POST "$hub/api/publish-release" \
    -H 'Content-Type: application/json' \
    --data "{\"tag\":\"$tag\",\"timestamp\":$stamp,\"signature\":\"$signature\"}" 2>/dev/null)"
  status=$?
  case "$code" in
    200) echo "The hub now offers HNMO $tag as the latest release: $(cat "$body")"; exit 0 ;;
    4??) if [ "$code" != 429 ]; then echo "::error::The hub refused to set $tag as the latest release (HTTP $code): $(head -c 300 "$body")"; exit 1; fi ;;
  esac
  echo "Attempt $attempt of 5 failed (HTTP ${code:-none}, curl $status)."
  [ "$attempt" -lt 5 ] && sleep $((attempt * 10))
done
echo "::error::The hub did not answer. Set $tag as the latest release in the hub console."
exit 1
