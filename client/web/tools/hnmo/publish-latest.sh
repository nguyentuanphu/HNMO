#!/usr/bin/env bash
# Tells the HNMO hub that a release is on the update storage, so its download link and the servers' update check
# follow it (POST <hub>/api/publish-release). Used by the release job of the package workflow, after the upload.
#
#   RELEASE_PUBLISH_KEY=<secret> HUB_URL=<hub address> publish-latest.sh <version>
#
# The request is {tag, timestamp, signature}; signature = HMAC-SHA256 (hex) of "publish-release\n<tag>\n<unix seconds>"
# with RELEASE_PUBLISH_KEY. The key is read from the environment only (never an argument) and every attempt is signed
# again with a new second, because the hub accepts a signature once. Only a filtered status line is ever printed (the
# HTTP status, the hub's short error and reason codes, never the response body, the key or the address).
#
# Exit codes (the workflow turns the ones it can live with into notices):
#   0  published, or the hub already offers this version
#   10 superseded: the hub already offers a newer (or this) version through another path; nothing was changed
#   11 held: the owner went back or unpublished in the console and has not resumed publishing; nothing was changed
#   12 not-uploaded: the hub does not find the release's files on the storage (partial or wrong upload)
#   13 refused: the key, the signature, the clock or a lockout (not retried), or a request the hub does not accept
#   14 the hub or the storage kept failing (transport, 429, 5xx, storage, busy) through every attempt
#   15 the hub answered something unexpected
#   2  usage; not configured ends 0 with a notice
# Retries (transport errors, 429, 5xx incl. 502 storage and 503 busy): up to 6 attempts, waiting the hub's Retry-After
# (at most PUBLISH_MAX_WAIT seconds, default 120) or PUBLISH_BASE_WAIT (default 5) doubling, plus 0..PUBLISH_BASE_WAIT s of jitter.
set -u
tag="${1:-}"
if ! [[ "$tag" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then echo "Usage: publish-latest.sh <version like 1.0.1>" >&2; exit 2; fi
if [ -z "${RELEASE_PUBLISH_KEY:-}" ] || [ -z "${HUB_URL:-}" ]; then
  echo "::notice::RELEASE_PUBLISH_KEY or HUB_URL is not set: the latest release is not set automatically. Set $tag as the latest release in the hub console."
  exit 0
fi
hub="${HUB_URL%/}"
# https only; plain http is accepted for this computer's own loopback address (the test's fake hub).
case "$hub" in https://*|http://127.0.0.1:*|http://localhost:*) ;; *) echo "::error::HUB_URL must start with https://"; exit 2 ;; esac
attempts="${PUBLISH_ATTEMPTS:-6}"; base="${PUBLISH_BASE_WAIT:-5}"; cap="${PUBLISH_MAX_WAIT:-120}"
work="$(mktemp -d)"; trap 'rm -rf "$work"' EXIT

# The signature is made by python3 from the environment, so the key is not on any command line.
sign() { python3 -c 'import hashlib,hmac,os,sys; print(hmac.new(os.environ["RELEASE_PUBLISH_KEY"].strip().encode(), ("publish-release\n%s\n%s" % (sys.argv[1], sys.argv[2])).encode(), hashlib.sha256).hexdigest())' "$1" "$2"; }

# Prints "error|reason|changed|warnings|ok|tag" from the response body, each only when it is a short code (never free text).
summarise() {
  python3 - "$1" <<'PY'
import json, re, sys
code = re.compile(r'^[A-Za-z0-9_.-]{1,40}$')
try:
    d = json.load(open(sys.argv[1], encoding='utf-8'))
    d = d if isinstance(d, dict) else {}
except Exception:
    d = {}
def c(v):
    return v if isinstance(v, str) and code.match(v) else ''
warn = ','.join(w for w in (d.get('warnings') or []) if isinstance(w, str) and code.match(w)) if isinstance(d.get('warnings'), list) else ''
changed = {True: 'changed', False: 'unchanged'}.get(d.get('changed'), '')
ok = {True: 'true', False: 'false'}.get(d.get('ok'), '')
print(f"{c(d.get('error'))}|{c(d.get('reason'))}|{changed}|{warn}|{ok}|{c(d.get('tag'))}")
PY
}

wait_before_retry() { # attempt, Retry-After header value
  local attempt="$1" after="$2" delay jitter=0
  if [[ "$after" =~ ^[0-9]+$ ]]; then delay="$after"; else delay=$(( base * (1 << (attempt - 1)) )); fi
  [ "$delay" -gt "$cap" ] && delay="$cap"
  [ "$base" -gt 0 ] && jitter=$(( RANDOM % (base + 1) ))
  echo "Waiting $((delay + jitter)) s before the next attempt."
  sleep $((delay + jitter))
}

last_stamp=""
for attempt in $(seq 1 "$attempts"); do
  stamp="$(date -u +%s)"
  # a signature is accepted once: never reuse a second
  if [ "$stamp" = "$last_stamp" ]; then sleep 1; stamp="$(date -u +%s)"; fi
  last_stamp="$stamp"
  signature="$(sign "$tag" "$stamp")" || { echo "::error::Could not sign the request."; exit 13; }
  code="$(curl -sS --max-time 30 -o "$work/body" -D "$work/headers" -w '%{http_code}' -X POST "$hub/api/publish-release" \
    -H 'Content-Type: application/json' \
    --data "{\"tag\":\"$tag\",\"timestamp\":$stamp,\"signature\":\"$signature\"}" 2>/dev/null)"
  curl_status=$?
  if [ "$curl_status" -ne 0 ]; then code="000"; : > "$work/body"; : > "$work/headers"; fi
  summarise_raw="$(summarise "$work/body")"
  IFS='|' read -r err reason changed warnings ok_flag resp_tag <<< "${summarise_raw//$'\r'/}"
  retry_after="$(awk 'tolower($1) == "retry-after:" {gsub("\r", "", $2); print $2; exit}' "$work/headers" 2>/dev/null)"
  echo "publish-latest: HNMO $tag attempt $attempt/$attempts: HTTP $code${err:+ error=$err}${reason:+ reason=$reason}${changed:+ $changed}${warnings:+ warnings=$warnings}"
  case "$code" in
    200)
      if [ "$ok_flag" != "true" ] || { [ -n "$resp_tag" ] && [ "$resp_tag" != "$tag" ]; }; then
        echo "::error::The hub returned HTTP 200 without accepting HNMO $tag (ok=${ok_flag:-unset}, tag=${resp_tag:-unset})."
        exit 15
      fi
      [ -z "$warnings" ] || echo "::warning::The hub offers HNMO $tag, but reported: $warnings."
      echo "The hub offers HNMO $tag as the latest release."
      exit 0 ;;
    409)
      case "$err" in
        superseded) echo "::warning::The hub already offers a newer (or this) version than $tag; nothing was changed."; exit 10 ;;
        held) echo "::warning::The hub's automatic publishing is held (the owner went back or unpublished in the console). Resume it there, then set $tag if it is wanted."; exit 11 ;;
        not-uploaded) echo "::error::The hub does not find all of HNMO $tag's files on the update storage (${reason:-no reason given}): the upload is partial or wrong."; exit 12 ;;
        *) echo "::error::The hub answered 409 for $tag."; exit 15 ;;
      esac ;;
    403|401) echo "::error::The hub refused the request: the key (RELEASE_PUBLISH_KEY), the signature or the clock is wrong. Not retried."; exit 13 ;;
    4??)
      if [ "$code" != 429 ]; then echo "::error::The hub does not accept the request (HTTP $code). Not retried."; exit 13; fi ;;
    000|5??) ;;
    *) echo "::error::The hub answered something unexpected (HTTP $code)."; exit 15 ;;
  esac
  [ "$attempt" -lt "$attempts" ] && wait_before_retry "$attempt" "$retry_after"
done
echo "::error::The hub did not take HNMO $tag after $attempts attempts (last HTTP $code${err:+, $err}). Set $tag as the latest release in the hub console."
exit 14
