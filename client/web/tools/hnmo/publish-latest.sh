#!/usr/bin/env bash
# Tells the HNMO hub that a release is on the update storage, so its download link and the servers' update check
# follow it (POST <hub>/api/publish-release). Used by the release job of the package workflow, after the upload.
#
# Uses GitHub Actions OIDC when ACTIONS_ID_TOKEN_REQUEST_URL (+ ACTIONS_ID_TOKEN_REQUEST_TOKEN) is present,
# sending Authorization: Bearer <jwt> (audience = Hub origin, e.g. https://hnmo.au) and JSON {tag[, macosManifestSha256,
# commitSha]} without timestamp or signature; fetches a fresh token per attempt because Hub enforces single-use jti.
# Falls back to RELEASE_PUBLISH_KEY HMAC when OIDC is unavailable: {tag, timestamp, signature[, macosManifestSha256,
# commitSha]} with signature = HMAC-SHA256 hex of "publish-release\n<tag>\n<unix seconds>[\n<macosManifestSha256>\n<commitSha>]".
# HTTP 200 requires the hub to echo the same macosManifestSha256 and commitSha (whenever sent). Keys and tokens are read
# from the environment only (never arguments or logs); only a filtered status line is ever printed.
#
# Exit codes (the workflow turns the ones it can live with into notices):
#   0  published, or the hub already offers this version
#   10 superseded: the hub already offers a newer (or this) version through another path; nothing was changed
#   11 held: the owner went back or unpublished in the console and has not resumed publishing; nothing was changed
#   12 not-uploaded: the hub does not find the release's files on the storage (partial or wrong upload)
#   13 refused: the key, the signature, the clock or a lockout (not retried), or a request the hub does not accept
#   14 the hub or the storage kept failing (transport, 429, 5xx, storage, busy) through every attempt
#   15 the hub answered something unexpected
#   16 the hub keeps this version for the testers until the owner presses "Release to everyone" (i366): nothing public moved
#   2  usage; not configured ends 0 with a notice
# --test sends it as a test release (body "test":true, signed over "publish-test-release\n...") to /api/publish-test-release,
# an address of its own: a hub from before the testers answers 404 (exit 13) instead of offering it to everyone. Exit 0 then
# means that the version is public already.
# Retries (transport errors, 429, 5xx incl. 502 storage and 503 busy): up to 6 attempts, waiting the hub's Retry-After
# (at most PUBLISH_MAX_WAIT seconds, default 120) or PUBLISH_BASE_WAIT (default 5) doubling, plus 0..PUBLISH_BASE_WAIT s of jitter.
set -u
macos_manifest_sha256=""
commit_sha=""
tag=""
test_release=0
endpoint="publish-release"
while [ $# -gt 0 ]; do
  case "$1" in
    --test)
      test_release=1; endpoint="publish-test-release"
      shift ;;
    --macos-manifest-sha256)
      [ $# -ge 2 ] || { echo "Usage: publish-latest.sh [--test] [--macos-manifest-sha256 <hex64>] [--commit-sha <sha>] <version like 1.0.1>" >&2; exit 2; }
      macos_manifest_sha256="$(printf '%s' "$2" | tr '[:upper:]' '[:lower:]')"
      shift 2 ;;
    --macos-manifest-sha256=*)
      macos_manifest_sha256="$(printf '%s' "${1#*=}" | tr '[:upper:]' '[:lower:]')"
      shift ;;
    --commit-sha)
      [ $# -ge 2 ] || { echo "Usage: publish-latest.sh [--test] [--macos-manifest-sha256 <hex64>] [--commit-sha <sha>] <version like 1.0.1>" >&2; exit 2; }
      commit_sha="$(printf '%s' "$2" | tr '[:upper:]' '[:lower:]')"
      shift 2 ;;
    --commit-sha=*)
      commit_sha="$(printf '%s' "${1#*=}" | tr '[:upper:]' '[:lower:]')"
      shift ;;
    -*)
      echo "Usage: publish-latest.sh [--test] [--macos-manifest-sha256 <hex64>] [--commit-sha <sha>] <version like 1.0.1>" >&2; exit 2 ;;
    *)
      [ -z "$tag" ] || { echo "Usage: publish-latest.sh [--test] [--macos-manifest-sha256 <hex64>] [--commit-sha <sha>] <version like 1.0.1>" >&2; exit 2; }
      tag="$1"
      shift ;;
  esac
done
if ! [[ "$tag" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then echo "Usage: publish-latest.sh [--test] [--macos-manifest-sha256 <hex64>] [--commit-sha <sha>] <version like 1.0.1>" >&2; exit 2; fi
if [ -n "$macos_manifest_sha256" ] && ! [[ "$macos_manifest_sha256" =~ ^[0-9a-f]{64}$ ]]; then
  echo "Invalid --macos-manifest-sha256 (expected 64 hex chars)." >&2; exit 2
fi
if [ -n "$commit_sha" ] && ! [[ "$commit_sha" =~ ^[0-9a-f]{7,64}$ ]]; then
  echo "Invalid --commit-sha (expected 7-64 hex chars)." >&2; exit 2
fi
mask_secret() {
  if [ "${GITHUB_ACTIONS:-}" = "true" ] && [ -n "${1:-}" ]; then
    echo "::add-mask::$1"
  fi
}

has_oidc=0
if [ -n "${ACTIONS_ID_TOKEN_REQUEST_URL:-}" ] && [ -n "${ACTIONS_ID_TOKEN_REQUEST_TOKEN:-}" ]; then
  has_oidc=1
  mask_secret "$ACTIONS_ID_TOKEN_REQUEST_TOKEN"
fi
has_hmac=0
if [ -n "${RELEASE_PUBLISH_KEY:-}" ]; then
  has_hmac=1
  mask_secret "$RELEASE_PUBLISH_KEY"
fi
if [ -z "${HUB_URL:-}" ] || { [ "$has_oidc" != 1 ] && [ "$has_hmac" != 1 ]; }; then
  echo "::notice::HUB_URL or OIDC/RELEASE_PUBLISH_KEY is not set: the latest release is not set automatically. Set $tag as the latest release in the hub console."
  exit 0
fi
hub="${HUB_URL%/}"
# https only; plain http is accepted for this computer's own loopback address (the test's fake hub).
case "$hub" in https://*|http://127.0.0.1:*|http://localhost:*) ;; *) echo "::error::HUB_URL must start with https://"; exit 2 ;; esac
oidc_origin="$(python3 -c 'import sys,urllib.parse; u=urllib.parse.urlsplit(sys.argv[1]); print(f"{u.scheme}://{u.netloc}")' "$hub")"
oidc_audience="${OIDC_AUDIENCE:-$oidc_origin}"
attempts="${PUBLISH_ATTEMPTS:-6}"; base="${PUBLISH_BASE_WAIT:-5}"; cap="${PUBLISH_MAX_WAIT:-120}"
work="$(mktemp -d)"; trap 'rm -rf "$work"' EXIT

fetch_oidc_token() {
  python3 - "$oidc_audience" "$work/oidc.json" <<'PY'
import json, os, sys, urllib.parse, urllib.request
audience, out_path = sys.argv[1], sys.argv[2]
base_url = os.environ["ACTIONS_ID_TOKEN_REQUEST_URL"]
req_token = os.environ["ACTIONS_ID_TOKEN_REQUEST_TOKEN"]
sep = "&" if "?" in base_url else "?"
url = f"{base_url}{sep}audience={urllib.parse.quote(audience, safe='')}"
req = urllib.request.Request(url, headers={"Authorization": f"bearer {req_token}", "Accept": "application/json"})
with urllib.request.urlopen(req, timeout=15) as resp:
    data = json.load(resp)
val = data.get("value") if isinstance(data, dict) else None
if not isinstance(val, str) or not val.strip():
    raise RuntimeError("missing OIDC token value")
open(out_path, "w", encoding="utf-8").write(val.strip())
PY
}

# The signature is made by python3 from the environment, so the key is not on any command line.
sign() {
  python3 - "$tag" "$1" "$macos_manifest_sha256" "$commit_sha" "$endpoint" <<'PY'
import hashlib, hmac, os, sys
tag, stamp, digest, commit, kind = sys.argv[1:6]
if digest or commit:
    msg = f"{kind}\n{tag}\n{stamp}\n{digest}\n{commit}"
else:
    msg = f"{kind}\n{tag}\n{stamp}"
print(hmac.new(os.environ["RELEASE_PUBLISH_KEY"].strip().encode(), msg.encode(), hashlib.sha256).hexdigest())
PY
}

# Prints "error|reason|changed|warnings|ok|tag|macosManifestSha256|commitSha|test" from the response body, each only when valid.
summarise() {
  python3 - "$1" <<'PY'
import json, re, sys
code = re.compile(r'^[A-Za-z0-9_.-]{1,40}$')
hex64 = re.compile(r'^[0-9a-fA-F]{64}$')
sha_hex = re.compile(r'^[0-9a-fA-F]{7,64}$')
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
raw_sha = d.get('macosManifestSha256')
macos_sha = raw_sha.lower() if isinstance(raw_sha, str) and hex64.match(raw_sha) else ''
raw_commit = d.get('commitSha')
resp_commit = raw_commit.lower() if isinstance(raw_commit, str) and sha_hex.match(raw_commit) else ''
print(f"{c(d.get('error'))}|{c(d.get('reason'))}|{changed}|{warn}|{ok}|{c(d.get('tag'))}|{macos_sha}|{resp_commit}|{'true' if d.get('test') is True else ''}")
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

send_attempt() {
  local mode="$1" jwt="$2" stamp payload
  auth_mode="$mode"
  if [ "$mode" = "oidc" ]; then
    payload="{\"tag\":\"$tag\""
    [ -z "$macos_manifest_sha256" ] || payload="$payload,\"macosManifestSha256\":\"$macos_manifest_sha256\""
    [ -z "$commit_sha" ] || payload="$payload,\"commitSha\":\"$commit_sha\""
    [ "$test_release" != 1 ] || payload="$payload,\"test\":true"
    payload="$payload}"
    code="$(curl -sS --max-time 30 -o "$work/body" -D "$work/headers" -w '%{http_code}' -X POST "$hub/api/$endpoint" \
      -H 'Content-Type: application/json' \
      -H "Authorization: Bearer $jwt" \
      --data "$payload" 2>/dev/null)"
    curl_status=$?
  else
    stamp="$(date -u +%s)"
    # a signature is accepted once: never reuse a second
    if [ "$stamp" = "$last_stamp" ]; then sleep 1; stamp="$(date -u +%s)"; fi
    last_stamp="$stamp"
    signature="$(sign "$stamp")" || { echo "::error::Could not sign the request."; exit 13; }
    payload="{\"tag\":\"$tag\",\"timestamp\":$stamp,\"signature\":\"$signature\""
    [ -z "$macos_manifest_sha256" ] || payload="$payload,\"macosManifestSha256\":\"$macos_manifest_sha256\""
    [ -z "$commit_sha" ] || payload="$payload,\"commitSha\":\"$commit_sha\""
    [ "$test_release" != 1 ] || payload="$payload,\"test\":true"
    payload="$payload}"
    code="$(curl -sS --max-time 30 -o "$work/body" -D "$work/headers" -w '%{http_code}' -X POST "$hub/api/$endpoint" \
      -H 'Content-Type: application/json' \
      --data "$payload" 2>/dev/null)"
    curl_status=$?
  fi
  if [ "$curl_status" -ne 0 ]; then code="000"; : > "$work/body"; : > "$work/headers"; fi
  summarise_raw="$(summarise "$work/body")"
  IFS='|' read -r err reason changed warnings ok_flag resp_tag resp_macos_sha resp_commit_sha resp_test <<< "${summarise_raw//$'\r'/}"
  retry_after="$(awk 'tolower($1) == "retry-after:" {gsub("\r", "", $2); print $2; exit}' "$work/headers" 2>/dev/null)"
  echo "publish-latest: HNMO $tag ($auth_mode) attempt $attempt/$attempts: HTTP $code${err:+ error=$err}${reason:+ reason=$reason}${changed:+ $changed}${warnings:+ warnings=$warnings}"
}

last_stamp=""
for attempt in $(seq 1 "$attempts"); do
  auth_mode=""
  oidc_jwt=""
  if [ "$has_oidc" = 1 ]; then
    if fetch_oidc_token 2>/dev/null && [ -s "$work/oidc.json" ]; then
      oidc_jwt="$(cat "$work/oidc.json")"
      rm -f "$work/oidc.json"
      mask_secret "$oidc_jwt"
      auth_mode="oidc"
    elif [ "$has_hmac" = 1 ]; then
      echo "::warning::Could not obtain GitHub OIDC token; falling back to RELEASE_PUBLISH_KEY HMAC."
      auth_mode="hmac"
    else
      echo "::error::Could not obtain GitHub OIDC token and RELEASE_PUBLISH_KEY fallback is not set."; exit 13
    fi
  else
    auth_mode="hmac"
  fi

  send_attempt "$auth_mode" "$oidc_jwt"
  oidc_jwt=""
  if { [ "$code" = "401" ] || [ "$code" = "403" ]; } && [ "$auth_mode" = "oidc" ] && [ "$has_hmac" = 1 ]; then
    echo "::warning::The hub refused GitHub OIDC (HTTP $code${err:+, $err}); falling back to RELEASE_PUBLISH_KEY HMAC."
    has_oidc=0
    send_attempt "hmac" ""
  fi
  if [ "$code" = 404 ] && [ "$test_release" = 1 ]; then
    echo "::error::This hub does not know test releases (HTTP 404): deploy the hub first. HNMO $tag was not offered to anyone."; exit 13
  fi
  case "$code" in
    200)
      if [ "$ok_flag" != "true" ] || { [ -n "$resp_tag" ] && [ "$resp_tag" != "$tag" ]; }; then
        echo "::error::The hub returned HTTP 200 without accepting HNMO $tag (ok=${ok_flag:-unset}, tag=${resp_tag:-unset})."
        exit 15
      fi
      if [ -n "$macos_manifest_sha256" ] && [ "$resp_macos_sha" != "$macos_manifest_sha256" ]; then
        echo "::error::The hub returned HTTP 200 without confirming macosManifestSha256=$macos_manifest_sha256 (got ${resp_macos_sha:-missing})."
        exit 15
      fi
      if [ -n "$commit_sha" ] && [ "$resp_commit_sha" != "$commit_sha" ]; then
        echo "::error::The hub returned HTTP 200 without confirming commitSha=$commit_sha (got ${resp_commit_sha:-missing})."
        exit 15
      fi
      if [ "$resp_test" = true ]; then
        if [ "$test_release" != 1 ]; then echo "::error::The hub took HNMO $tag only as a test release."; exit 15; fi
        echo "The hub offers HNMO $tag to the testers. Everyone else gets it when the owner presses \"Release to everyone\"."
        exit 16
      fi
      [ -z "$warnings" ] || echo "::warning::The hub offers HNMO $tag, but reported: $warnings."
      echo "The hub offers HNMO $tag as the latest release."
      exit 0 ;;
    409)
      case "$err" in
        superseded) echo "::warning::The hub already offers a newer (or this) version than $tag; nothing was changed."; exit 10 ;;
        waiting) echo "::notice::HNMO $tag is being tested: only the owner's \"Release to everyone\" in the console offers it to everyone. Nothing was changed."; exit 16 ;;
        withdrawn) echo "::warning::The owner withdrew the test release $tag in the console. Raise VERSION for a new one. Nothing was changed."; exit 11 ;;
        held) echo "::warning::The hub's automatic publishing is held (the owner went back or unpublished in the console). Resume it there, then set $tag if it is wanted."; exit 11 ;;
        not-uploaded) echo "::error::The hub does not find all of HNMO $tag's files on the update storage (${reason:-no reason given}): the upload is partial or wrong."; exit 12 ;;
        *) echo "::error::The hub answered 409 for $tag."; exit 15 ;;
      esac ;;
    403|401) echo "::error::The hub refused the request (OIDC token, RELEASE_PUBLISH_KEY, signature or clock). Not retried."; exit 13 ;;
    4??)
      if [ "$code" != 429 ]; then echo "::error::The hub does not accept the request (HTTP $code). Not retried."; exit 13; fi ;;
    000|5??) ;;
    *) echo "::error::The hub answered something unexpected (HTTP $code)."; exit 15 ;;
  esac
  [ "$attempt" -lt "$attempts" ] && wait_before_retry "$attempt" "$retry_after"
done
echo "::error::The hub did not take HNMO $tag after $attempts attempts (last HTTP $code${err:+, $err}). Set $tag as the latest release in the hub console."
exit 14
