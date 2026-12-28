#!/usr/bin/env bash
# Tests of publish-latest.sh (against a fake hub on this computer's loopback address) and upload-release.sh (against a
# fake `aws` that keeps objects in a folder). Nothing leaves this computer; the key below is made up for the test.
#
#   client/web/tools/hnmo/test-release-scripts.sh
set -u
here="$(cd "$(dirname "$0")" && pwd)"
tools="$(cd "$here/.." && pwd)"
tmp="$(mktemp -d)"; trap 'kill $(jobs -p) 2>/dev/null; rm -rf "$tmp"' EXIT
pass=0; failed=0
ok() { pass=$((pass + 1)); echo "ok - $1"; }
bad() { failed=$((failed + 1)); echo "NOT OK - $1"; }
check() { if [ "$2" = "$3" ]; then ok "$1"; else bad "$1 (got '$2', wanted '$3')"; fi; }
contains() { if grep -q -- "$3" <<< "$2"; then ok "$1"; else bad "$1 (no '$3' in: $2)"; fi; }
lacks() { if grep -q -- "$3" <<< "$2"; then bad "$1 (found '$3' in: $2)"; else ok "$1"; fi; }

KEY="test-only-publish-key-0123456789abcdef0123456789"
SECRET_WORD="LEAKED-BODY-TEXT-0001"

# ---------------------------------------------------------------- a fake hub
cat > "$tmp/fake-hub.py" <<'PY'
import base64, hashlib, hmac, json, sys, time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
scenario = json.load(open(sys.argv[1]))      # list of {status, body, headers}; the last one repeats
log_path, key, port_path = sys.argv[2], sys.argv[3], sys.argv[4]
used, used_jti, count = set(), set(), [0]
def decode_fake_jwt(token):
    parts = token.split('.')
    if len(parts) != 3:
        return None
    pad = '=' * (-len(parts[1]) % 4)
    return json.loads(base64.urlsafe_b64decode(parts[1] + pad).decode('utf-8'))
class H(BaseHTTPRequestHandler):
    def log_message(self, *a): pass
    def do_POST(self):
        raw = self.rfile.read(int(self.headers.get('Content-Length', 0)))
        req = json.loads(raw)
        auth_hdr = self.headers.get('Authorization', '')
        auth_mode = 'hmac'
        aud = ''
        jti = ''
        if auth_hdr.startswith('Bearer '):
            auth_mode = 'oidc'
            claims = decode_fake_jwt(auth_hdr[len('Bearer '):].strip())
            no_legacy = ('timestamp' not in req) and ('signature' not in req)
            jti = str((claims or {}).get('jti') or '')
            aud = str((claims or {}).get('aud') or '')
            replay = bool(jti and jti in used_jti)
            if jti:
                used_jti.add(jti)
            good = bool(claims and no_legacy and jti and aud)
        else:
            has_bound = ('macosManifestSha256' in req) or ('commitSha' in req)
            if has_bound:
                msg = f"publish-release\n{req['tag']}\n{req['timestamp']}\n{req.get('macosManifestSha256', '')}\n{req.get('commitSha', '')}"
            else:
                msg = f"publish-release\n{req['tag']}\n{req['timestamp']}"
            want = hmac.new(key.encode(), msg.encode(), hashlib.sha256).hexdigest()
            good = hmac.compare_digest(want, req['signature']) and abs(time.time() - int(req['timestamp'])) < 300
            replay = req['signature'] in used
            used.add(req['signature'])
        with open(log_path, 'a') as fh:
            fh.write(json.dumps({'path': self.path, 'authMode': auth_mode, 'aud': aud, 'jti': jti, 'hasTimestamp': 'timestamp' in req, 'hasSignature': 'signature' in req, 'tag': req['tag'], 'timestamp': req.get('timestamp'), 'macosManifestSha256': req.get('macosManifestSha256'), 'commitSha': req.get('commitSha'), 'good': good, 'replay': replay}) + "\n")
        step = scenario[min(count[0], len(scenario) - 1)]
        count[0] += 1
        status, body = step['status'], step.get('body', {})
        if not good or replay:
            status, body = 403, {'error': 'refused'}
        data = json.dumps(body).encode()
        self.send_response(status)
        for k, v in step.get('headers', {}).items(): self.send_header(k, v)
        self.send_header('Content-Type', 'application/json'); self.send_header('Content-Length', str(len(data)))
        self.end_headers(); self.wfile.write(data)
srv = ThreadingHTTPServer(('127.0.0.1', 0), H)
open(port_path, 'w').write(str(srv.server_address[1]))
srv.serve_forever()
PY

cat > "$tmp/fake-oidc.py" <<'PY'
import base64, json, sys, urllib.parse
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
port_path = sys.argv[1]
counter = [0]
def b64u(obj):
    raw = json.dumps(obj, separators=(',', ':')).encode('utf-8')
    return base64.urlsafe_b64encode(raw).decode('ascii').rstrip('=')
class O(BaseHTTPRequestHandler):
    def log_message(self, *a): pass
    def do_GET(self):
        parsed = urllib.parse.urlsplit(self.path)
        qs = urllib.parse.parse_qs(parsed.query)
        aud = (qs.get('audience') or [''])[0]
        counter[0] += 1
        jwt = f"{b64u({'alg':'RS256','typ':'JWT'})}.{b64u({'aud':aud,'jti':f'jti-{counter[0]}'})}.fakesig"
        data = json.dumps({'value': jwt}).encode('utf-8')
        self.send_response(200)
        self.send_header('Content-Type', 'application/json')
        self.send_header('Content-Length', str(len(data)))
        self.end_headers()
        self.wfile.write(data)
srv = ThreadingHTTPServer(('127.0.0.1', 0), O)
open(port_path, 'w').write(str(srv.server_address[1]))
srv.serve_forever()
PY

# run_publish <name> <scenario json> [extra env...]: sets OUT, RC, REQUESTS
run_publish() {
  local name="$1" scenario="$2"; shift 2
  local dir="$tmp/pub-$name"; mkdir -p "$dir"
  printf '%s' "$scenario" > "$dir/scenario.json"
  python3 "$dir/../fake-hub.py" "$dir/scenario.json" "$dir/requests.log" "$KEY" "$dir/port" & local pid=$!
  for _ in $(seq 1 50); do [ -s "$dir/port" ] && break; sleep 0.1; done
  OUT="$(env GITHUB_ACTIONS="" HUB_URL="http://127.0.0.1:$(cat "$dir/port")" RELEASE_PUBLISH_KEY="$KEY" PUBLISH_BASE_WAIT=0 PUBLISH_MAX_WAIT=1 "$@" "$tools/hnmo/publish-latest.sh" 1.0.2 2>&1)"; RC=$?
  kill "$pid" 2>/dev/null; wait "$pid" 2>/dev/null
  REQUESTS="$(wc -l < "$dir/requests.log" 2>/dev/null || echo 0)"; LOG="$dir/requests.log"
}

echo "== publish-latest.sh"
run_publish success '[{"status":200,"body":{"ok":true,"tag":"1.0.2","changed":true}}]'
check "success: exit 0" "$RC" 0; check "success: one request" "$REQUESTS" 1
contains "success: says changed" "$OUT" "changed"; lacks "success: the raw body is not printed" "$OUT" '{"ok"'
lacks "success: the key is not printed" "$OUT" "$KEY"
check "success: the request was signed correctly" "$(python3 -c 'import json,sys; print(all(json.loads(l)["good"] for l in open(sys.argv[1])))' "$LOG")" True

run_publish warn '[{"status":200,"body":{"ok":true,"tag":"1.0.2","changed":true,"warnings":["cdn-purge-failed"]}}]'
check "purge warning: exit 0" "$RC" 0; contains "purge warning: shown" "$OUT" "cdn-purge-failed"

run_publish same '[{"status":200,"body":{"ok":true,"tag":"1.0.2","changed":false}}]'
check "already the latest: exit 0" "$RC" 0; contains "already the latest: says unchanged" "$OUT" "unchanged"

run_publish notup '[{"status":409,"body":{"error":"not-uploaded","reason":"files-missing","missingFiles":2}}]'
check "not-uploaded: exit 12" "$RC" 12; check "not-uploaded: not retried" "$REQUESTS" 1; contains "not-uploaded: reason shown" "$OUT" "reason=files-missing"

run_publish super '[{"status":409,"body":{"error":"superseded"}}]'
check "superseded: exit 10" "$RC" 10; check "superseded: not retried" "$REQUESTS" 1

run_publish held '[{"status":409,"body":{"error":"held"}}]'
check "manual hold: exit 11" "$RC" 11; check "manual hold: not retried" "$REQUESTS" 1; contains "manual hold: says so" "$OUT" "held"

run_publish refused '[{"status":403,"body":{"error":"refused"}}]'
check "refused: exit 13" "$RC" 13; check "refused: not retried" "$REQUESTS" 1

run_publish wrongkey '[{"status":200,"body":{"ok":true}}]' RELEASE_PUBLISH_KEY="another-key-another-key-another-key-123"
check "a wrong key is refused by the hub: exit 13" "$RC" 13

run_publish retry '[{"status":502,"body":{"error":"storage"}},{"status":503,"body":{"error":"busy"},"headers":{"Retry-After":"1"}},{"status":429,"body":{"error":"refused"},"headers":{"Retry-After":"0"}},{"status":200,"body":{"ok":true,"tag":"1.0.2","changed":true}}]'
check "5xx, busy and 429 then success: exit 0" "$RC" 0; check "5xx then success: four requests" "$REQUESTS" 4
check "every attempt is signed again (distinct seconds, none replayed, all valid)" "$(python3 -c '
import json,sys
rows=[json.loads(l) for l in open(sys.argv[1])]
print(len({r["timestamp"] for r in rows})==len(rows) and not any(r["replay"] for r in rows) and all(r["good"] for r in rows))' "$LOG")" True
contains "retry: statuses are shown" "$OUT" "HTTP 502 error=storage"

run_publish always5 '[{"status":500,"body":{}}]' PUBLISH_ATTEMPTS=3
check "5xx every time: exit 14" "$RC" 14; check "5xx every time: three attempts" "$REQUESTS" 3

run_publish leak '[{"status":409,"body":{"error":"superseded","detail":"'"$SECRET_WORD"'"}}]'
lacks "free text from the hub is never printed" "$OUT" "$SECRET_WORD"
run_publish leak2 '[{"status":418,"body":{"error":"'"$SECRET_WORD"' with spaces"}}]'
lacks "an error that is not a short code is never printed" "$OUT" "$SECRET_WORD"; check "an unknown 4xx is not retried" "$REQUESTS" 1

OUT="$(RELEASE_PUBLISH_KEY="$KEY" HUB_URL="http://127.0.0.1:9" PUBLISH_BASE_WAIT=0 PUBLISH_ATTEMPTS=2 "$tools/hnmo/publish-latest.sh" 1.0.2 2>&1)"; RC=$?
check "no hub listening (transport error): exit 14" "$RC" 14; contains "transport error: shown as HTTP 000" "$OUT" "HTTP 000"
OUT="$(env -u RELEASE_PUBLISH_KEY HUB_URL=https://hub.example "$tools/hnmo/publish-latest.sh" 1.0.2 2>&1)"; RC=$?
check "not configured: exit 0 with a notice" "$RC" 0; contains "not configured: notice" "$OUT" "::notice::"
OUT="$(RELEASE_PUBLISH_KEY="$KEY" HUB_URL=http://hub.example "$tools/hnmo/publish-latest.sh" 1.0.2 2>&1)"; RC=$?
check "a plain http address is refused: exit 2" "$RC" 2

# ---------------------------------------------------------------- upload-release.sh with a fake aws
cat > "$tmp/aws" <<'SH'
#!/usr/bin/env bash
# A fake `aws`: s3://<bucket>/<key> lives in $FAKE_R2/<bucket>/<key>; every write is logged to $FAKE_R2/_puts.log.
args=(); meta=""
while [ $# -gt 0 ]; do
  case "$1" in
    --endpoint-url|--content-type) shift 2 ;;
    --metadata) meta="$2"; shift 2 ;;
    --only-show-errors) shift ;;
    --bucket) bucket="$2"; shift 2 ;;
    --key) key="$2"; shift 2 ;;
    *) args+=("$1"); shift ;;
  esac
done
path() { local u="${1#s3://}"; echo "$FAKE_R2/$u"; }
case "${args[0]} ${args[1]}" in
  "s3 cp")
    src="${args[2]}"; dst="${args[3]}"
    if [[ "$src" == s3://* ]]; then cp "$(path "$src")" "$dst"; exit $?; fi
    if [ -n "${FAKE_FAIL_KEY:-}" ] && [[ "$dst" == *"$FAKE_FAIL_KEY"* ]]; then echo "upload failed" >&2; exit 1; fi
    mkdir -p "$(dirname "$(path "$dst")")"; cp "$src" "$(path "$dst")"
    [ -n "$meta" ] && echo "${meta#sha256=}" > "$(path "$dst").sha256" || rm -f "$(path "$dst").sha256"
    echo "${dst#s3://*/}" >> "$FAKE_R2/_puts.log" ;;
  "s3 ls")
    dir="$(path "${args[2]}")"
    for f in "$dir"*; do [ -f "$f" ] && echo "2026-01-01 00:00:00 $(stat -c %s "$f") $(basename "$f")"; done; exit 0 ;;
  "s3api head-object")
    if [ -n "${FAKE_HEAD_ERROR:-}" ]; then echo "Could not connect to the endpoint URL" >&2; exit 255; fi
    f="$FAKE_R2/$bucket/$key"
    if [ ! -f "$f" ]; then echo "An error occurred (404) when calling the HeadObject operation: Not Found" >&2; exit 254; fi
    m="{}"; [ -f "$f.sha256" ] && m="{\"sha256\":\"$(cat "$f.sha256")\"}"
    echo "{\"ContentLength\":$(stat -c %s "$f"),\"ETag\":\"\\\"$(md5sum "$f" | cut -d' ' -f1)\\\"\",\"Metadata\":$m}" ;;
  *) echo "fake aws: unsupported ${args[*]}" >&2; exit 64 ;;
esac
SH
chmod +x "$tmp/aws"

# a small built folder with a real manifest, and the three downloads next to it
build() { # <dir> <version>
  rm -rf "$1"; mkdir -p "$1/HNMO/server" "$1/dl"
  printf 'one' > "$1/HNMO/server/a.dll"; printf 'two two' > "$1/HNMO/server/b.dll"; printf 'one' > "$1/HNMO/copy-of-a.dll"
  python3 "$tools/write-update-manifest.py" "$1/HNMO" "$2" "stamp" > /dev/null
  printf 'zip of %s' "$2" > "$1/dl/HNMO.zip"; printf 'macos %s' "$2" > "$1/dl/HNMO-macos.zip"; printf 'deb %s' "$2" > "$1/dl/HNMO-linux.deb"
}
upload() { # <dir> <version> [env...]: sets OUT RC; storage in $FAKE_R2
  local dir="$1" version="$2"; shift 2
  OUT="$(env FAKE_R2="$FAKE_R2" AWS_BIN="$tmp/aws" R2_ENDPOINT=https://r2.invalid R2_BUCKET=bkt AWS_ACCESS_KEY_ID=id AWS_SECRET_ACCESS_KEY=secret-value-xyz "$@" \
    "${UPLOADER:-$tools/hnmo/upload-release.sh}" "$version" "$dir/HNMO" "$dir/dl" 77 2>&1)"; RC=$?
}
puts() { cat "$FAKE_R2/_puts.log" 2>/dev/null; }

echo "== upload-release.sh"
export FAKE_R2="$tmp/r2-a"; mkdir -p "$FAKE_R2/bkt"; build "$tmp/b1" 1.0.2
upload "$tmp/b1" 1.0.2
check "first upload: exit 0" "$RC" 0
check "first upload: the manifest is written last of the release's objects" "$(puts | grep '^releases/1.0.2/' | tail -1)" "releases/1.0.2/manifest.json"
check "first upload: archives and every file come before the manifest" "$(puts | awk '/^releases\/1.0.2\/manifest.json/ {m=NR} /^releases\/1.0.2\/HNMO|^files\// {if (!m) n++} END {print n}')" 6
check "first upload: duplicate content is stored once" "$(ls "$FAKE_R2/bkt/files" | wc -l)" 3
contains "first upload: complete" "$OUT" "is complete on the update storage"
lacks "the secret value is never printed" "$OUT" "secret-value-xyz"

: > "$FAKE_R2/_puts.log"; upload "$tmp/b1" 1.0.2
check "rerun of a finished release: exit 0" "$RC" 0
check "rerun of a finished release: nothing is written again (except the try-out manifest)" "$(puts | grep -vc '^builds/')" 0

# a run that stops before the manifest: the manifest is absent, so the release does not look complete; a rerun finishes it
export FAKE_R2="$tmp/r2-b"; mkdir -p "$FAKE_R2/bkt"
upload "$tmp/b1" 1.0.2 FAKE_FAIL_KEY=releases/1.0.2/manifest.json
check "interrupted before the manifest: exit 1" "$RC" 1
check "interrupted: no manifest is stored for the version" "$([ -e "$FAKE_R2/bkt/releases/1.0.2/manifest.json" ] && echo yes || echo no)" no
check "interrupted: the archives and files are stored" "$(ls "$FAKE_R2/bkt/releases/1.0.2" | grep -vc sha256)" 3
: > "$FAKE_R2/_puts.log"; upload "$tmp/b1" 1.0.2
check "rerun after the interruption: exit 0" "$RC" 0
check "rerun after the interruption: only the manifest (and the try-out copy) is written" "$(puts | grep -v '^builds/')" "releases/1.0.2/manifest.json"

# the same version with different bytes is a version_conflict, and nothing is written
export FAKE_R2="$tmp/r2-c"; mkdir -p "$FAKE_R2/bkt"; upload "$tmp/b1" 1.0.2
: > "$FAKE_R2/_puts.log"
build "$tmp/b2" 1.0.2; printf 'zip of 1.0.2 but longer' > "$tmp/b2/dl/HNMO.zip"
upload "$tmp/b2" 1.0.2
check "another size under the same version: exit 3" "$RC" 3; contains "version_conflict is named" "$OUT" "version_conflict"; check "version_conflict: nothing written" "$(puts | wc -l)" 0
build "$tmp/b3" 1.0.2; printf 'deb 9.9.9' > "$tmp/b3/dl/HNMO-linux.deb"      # same length as 'deb 1.0.2', other bytes
upload "$tmp/b3" 1.0.2
check "same size, other bytes (SHA-256 on record): exit 3" "$RC" 3; check "no write on that conflict either" "$(puts | wc -l)" 0
build "$tmp/b4" 1.0.2; printf 'three' > "$tmp/b4/HNMO/server/a.dll"; python3 "$tools/write-update-manifest.py" "$tmp/b4/HNMO" 1.0.2 other > /dev/null
upload "$tmp/b4" 1.0.2
check "another manifest under the same version: exit 3" "$RC" 3; check "no write on the manifest conflict" "$(puts | wc -l)" 0

# an older upload with no SHA-256 on record is compared by its MD5 ETag
export FAKE_R2="$tmp/r2-d"; mkdir -p "$FAKE_R2/bkt"; upload "$tmp/b1" 1.0.2; rm -f "$FAKE_R2"/bkt/releases/1.0.2/*.sha256
: > "$FAKE_R2/_puts.log"; upload "$tmp/b1" 1.0.2
check "no SHA-256 on record, same bytes (MD5): exit 0" "$RC" 0
upload "$tmp/b3" 1.0.2
check "no SHA-256 on record, other bytes (MD5): exit 3" "$RC" 3

# a files/<hash> object cut off earlier (wrong size) is written again
export FAKE_R2="$tmp/r2-e"; mkdir -p "$FAKE_R2/bkt"; upload "$tmp/b1" 1.0.2
h="$(python3 -c 'import json,sys; print([f["sha256"] for f in json.load(open(sys.argv[1]))["files"] if f["path"]=="server/b.dll"][0])' "$tmp/b1/HNMO/manifest.json")"
printf 'cut' > "$FAKE_R2/bkt/files/$h"; : > "$FAKE_R2/_puts.log"; upload "$tmp/b1" 1.0.2
check "a cut-off file is repaired: exit 0" "$RC" 0; check "only that file is written again" "$(puts | grep -v '^builds/')" "files/$h"

# a storage that does not answer is not "missing"
export FAKE_R2="$tmp/r2-f"; mkdir -p "$FAKE_R2/bkt"
upload "$tmp/b1" 1.0.2 FAKE_HEAD_ERROR=1
check "storage error on the existence check: exit 1" "$RC" 1; check "storage error: nothing is written" "$(puts | wc -l)" 0

# the build disagrees with its manifest
build "$tmp/b5" 1.0.2; printf 'tampered' > "$tmp/b5/HNMO/server/a.dll"
upload "$tmp/b5" 1.0.2
check "a file that does not match the manifest: exit 4" "$RC" 4; check "mismatch: nothing is written" "$(puts | wc -l)" 0
upload "$tmp/b1" 1.0.3
check "VERSION differs from the manifest: exit 4" "$RC" 4

# ---------------------------------------------------------------- signed releases (disposable keys made here, never kept)
if command -v openssl > /dev/null; then
  # A copy of the tools whose embedded public key is a disposable one, so the real key is never needed.
  mkdir -p "$tmp/tools/hnmo"
  cp "$tools/package-signing.py" "$tools/write-update-manifest.py" "$tools/build-metadata.py" "$tmp/tools/"
  cp "$tools/hnmo/upload-release.sh" "$tmp/tools/hnmo/"
  openssl genpkey -algorithm ed25519 -out "$tmp/k1.pem" 2>/dev/null; openssl pkey -in "$tmp/k1.pem" -pubout -out "$tmp/tools/hnmo/integrity-pub.pem"
  openssl genpkey -algorithm ed25519 -out "$tmp/k2.pem" 2>/dev/null
  signed_build() { # <dir> <version> <key>
    rm -rf "$1"; mkdir -p "$1/HNMO/server" "$1/HNMO/web/wwwroot/js" "$1/dl"; printf 'bundle' > "$1/HNMO/web/wwwroot/js/main.min.js"
    printf 'startup' > "$1/HNMO/server/HNMO.Startup.dll"; printf 'web' > "$1/HNMO/web/HNMO.dll"; printf 'one' > "$1/HNMO/server/a.dll"
    python3 - "$tmp/tools/write-update-manifest.py" "$1/HNMO" "$2" <<'PY'
import importlib.util, sys
spec = importlib.util.spec_from_file_location('w', sys.argv[1]); w = importlib.util.module_from_spec(spec); spec.loader.exec_module(w)
sha = '0123456789abcdef0123456789abcdef01234567'
meta = {'schemaVersion': 1, 'buildId': '20261205T010203Z-' + sha[:12] + '-1a2b3c4d', 'commitSha': sha, 'shortSha': sha[:12],
        'builtAtUtc': '2026-12-05T01:02:03Z', 'dirty': False, 'revisionState': 'clean', 'source': 'local', 'packageTarget': 'portable',
        'platform': 'any', 'architecture': 'any', 'ciRunId': None, 'ciRunAttempt': None}
w.write_outputs(sys.argv[2], sys.argv[3], 'stamp', meta)
PY
    HNMO_SIGNING_KEY_FILE="$3" python3 "$tmp/tools/package-signing.py" sign --folder "$1/HNMO" --target portable > /dev/null 2>&1 || echo "signing failed for $1"
    printf 'zip of %s' "$2" > "$1/dl/HNMO.zip"; printf 'macos %s' "$2" > "$1/dl/HNMO-macos.zip"; printf 'deb %s' "$2" > "$1/dl/HNMO-linux.deb"
  }
  echo "== upload-release.sh, signed releases"
  export UPLOADER="$tmp/tools/hnmo/upload-release.sh"
  export FAKE_R2="$tmp/r2-s"; mkdir -p "$FAKE_R2/bkt"; signed_build "$tmp/s1" 1.0.5 "$tmp/k1.pem"
  upload "$tmp/s1" 1.0.5 HNMO_REQUIRE_SIGNED_RELEASE=1
  check "signed upload: exit 0" "$RC" 0
  check "signed upload: the signature is stored, same bytes" "$(cmp -s "$FAKE_R2/bkt/releases/1.0.5/manifest.json.sig" "$tmp/s1/HNMO/manifest.json.sig" && echo same)" same
  check "signed upload: the try-out signature is stored" "$([ -f "$FAKE_R2/bkt/builds/77/manifest.json.sig" ] && echo yes)" yes
  check "signed upload: signature right before the manifest" "$(puts | grep '^releases/1.0.5/' | tail -2 | tr '\n' ' ')" "releases/1.0.5/manifest.json.sig releases/1.0.5/manifest.json "
  contains "signed upload: complete" "$OUT" "is complete on the update storage"
  : > "$FAKE_R2/_puts.log"; upload "$tmp/s1" 1.0.5 HNMO_REQUIRE_SIGNED_RELEASE=1
  check "signed rerun: exit 0" "$RC" 0; check "signed rerun: nothing written again" "$(puts | grep -vc '^builds/')" 0

  # the stored signature differs: version_conflict, nothing written
  printf 'x' >> "$FAKE_R2/bkt/releases/1.0.5/manifest.json.sig"; : > "$FAKE_R2/_puts.log"; upload "$tmp/s1" 1.0.5
  check "another stored signature: exit 3" "$RC" 3; contains "signature conflict is named" "$OUT" "manifest.json.sig (differs)"; check "signature conflict: nothing written" "$(puts | wc -l)" 0

  export FAKE_R2="$tmp/r2-t"; mkdir -p "$FAKE_R2/bkt"
  # unsigned with the requirement on
  upload "$tmp/b1" 1.0.2 HNMO_REQUIRE_SIGNED_RELEASE=1
  check "unsigned with HNMO_REQUIRE_SIGNED_RELEASE=1: exit 5" "$RC" 5; check "unsigned required: nothing written" "$(puts | wc -l)" 0
  # a damaged signature
  signed_build "$tmp/s2" 1.0.5 "$tmp/k1.pem"
  python3 -c 'import json,sys; p=sys.argv[1]; d=json.load(open(p)); d["signature"]=("A" if d["signature"][0]!="A" else "B")+d["signature"][1:]; open(p,"w").write(json.dumps(d))' "$tmp/s2/HNMO/manifest.json.sig"
  upload "$tmp/s2" 1.0.5
  check "damaged signature: exit 5" "$RC" 5; check "damaged signature: nothing written" "$(puts | wc -l)" 0
  # a key the launcher does not trust
  signed_build "$tmp/s3" 1.0.5 "$tmp/k2.pem"
  upload "$tmp/s3" 1.0.5
  check "untrusted key: exit 5" "$RC" 5; check "untrusted key: nothing written" "$(puts | wc -l)" 0
  # a file changed after signing
  signed_build "$tmp/s4" 1.0.5 "$tmp/k1.pem"; printf 'two' > "$tmp/s4/HNMO/server/a.dll"
  upload "$tmp/s4" 1.0.5
  check "file changed after signing: refused (exit 4 or 5)" "$( { [ "$RC" = 4 ] || [ "$RC" = 5 ]; } && echo refused)" refused; check "changed file: nothing written" "$(puts | wc -l)" 0
  lacks "signed runs never print the secret" "$OUT" "secret-value-xyz"
  unset UPLOADER
else
  echo "(openssl not found: signed release cases skipped)"
fi

# the desktop client: stored with the archives when present; required with HNMO_REQUIRE_CLIENT=1 (T20-T23)
echo "== upload-release.sh, desktop client"
export FAKE_R2="$tmp/r2-client"; mkdir -p "$FAKE_R2/bkt"
if command -v openssl >/dev/null 2>&1; then
  openssl genpkey -algorithm Ed25519 -out "$tmp/ck1.pem" 2>/dev/null
  openssl pkey -in "$tmp/ck1.pem" -pubout -out "$tmp/ck1.pub.pem" 2>/dev/null
  # T20: missing manifest/sig when HNMO_REQUIRE_CLIENT=1 fails before any write
  build "$tmp/c20" 1.0.7; printf 'client %s' 1.0.7 > "$tmp/c20/dl/HNMO-client.zip"
  upload "$tmp/c20" 1.0.7 HNMO_REQUIRE_CLIENT=1
  check "T20: missing client manifest/sig fails (exit 5)" "$RC" 5
  check "T20: nothing written" "$(ls "$FAKE_R2/bkt/releases/1.0.7" 2>/dev/null | wc -l | tr -d ' ')" 0
  # T21: valid zip + signed manifest + .sig uploads all 3 idempotently
  build "$tmp/c21" 1.0.7; printf 'client %s' 1.0.7 > "$tmp/c21/dl/HNMO-client.zip"
  HNMO_SIGNING_KEY_FILE="$tmp/ck1.pem" python3 "$tools/package-signing.py" sign-client --zip "$tmp/c21/dl/HNMO-client.zip" --version 1.0.7 --commit abc1234 --trusted-public-key "$tmp/ck1.pub.pem" >/dev/null
  upload "$tmp/c21" 1.0.7 HNMO_REQUIRE_CLIENT=1 HNMO_CLIENT_PUBLIC_KEY="$tmp/ck1.pub.pem"
  check "T21: signed client upload succeeds" "$RC" 0
  check "T21: HNMO-client.zip stored" "$(cat "$FAKE_R2/bkt/releases/1.0.7/HNMO-client.zip" 2>/dev/null)" "client 1.0.7"
  check "T21: HNMO-client.manifest.json stored" "$([ -s "$FAKE_R2/bkt/releases/1.0.7/HNMO-client.manifest.json" ] && echo yes || echo no)" yes
  check "T21: HNMO-client.manifest.json.sig stored" "$([ -s "$FAKE_R2/bkt/releases/1.0.7/HNMO-client.manifest.json.sig" ] && echo yes || echo no)" yes
  check "T21: stored before manifest.json" "$(puts | awk '/^releases\/1.0.7\/manifest.json$/ {m=NR} /^releases\/1.0.7\/HNMO-client.zip$/ {c=NR} END {print (c && c < m) ? "yes" : "no"}')" yes
  # T22: invalid/tampered client signature fails (exit 5) before any write
  build "$tmp/c22" 1.0.8; printf 'client %s' 1.0.8 > "$tmp/c22/dl/HNMO-client.zip"
  HNMO_SIGNING_KEY_FILE="$tmp/ck1.pem" python3 "$tools/package-signing.py" sign-client --zip "$tmp/c22/dl/HNMO-client.zip" --version 1.0.8 --commit abc1234 --trusted-public-key "$tmp/ck1.pub.pem" >/dev/null
  printf 'tamper' >> "$tmp/c22/dl/HNMO-client.zip"
  upload "$tmp/c22" 1.0.8 HNMO_REQUIRE_CLIENT=1 HNMO_CLIENT_PUBLIC_KEY="$tmp/ck1.pub.pem"
  check "T22: tampered client fails (exit 5)" "$RC" 5
  check "T22: nothing written" "$(ls "$FAKE_R2/bkt/releases/1.0.8" 2>/dev/null | wc -l | tr -d ' ')" 0
  # T23: same version with different HNMO-client.zip bytes fails with version_conflict (exit 3)
  build "$tmp/c23" 1.0.7; printf 'client %s-diff' 1.0.7 > "$tmp/c23/dl/HNMO-client.zip"
  HNMO_SIGNING_KEY_FILE="$tmp/ck1.pem" python3 "$tools/package-signing.py" sign-client --zip "$tmp/c23/dl/HNMO-client.zip" --version 1.0.7 --commit abc1234 --trusted-public-key "$tmp/ck1.pub.pem" >/dev/null
  upload "$tmp/c23" 1.0.7 HNMO_REQUIRE_CLIENT=1 HNMO_CLIENT_PUBLIC_KEY="$tmp/ck1.pub.pem"
  check "T23: same version different client bytes -> version_conflict (exit 3)" "$RC" 3
fi
build "$tmp/c2" 1.0.8
upload "$tmp/c2" 1.0.8 HNMO_REQUIRE_CLIENT=1
check "client required and missing: exit 2" "$RC" 2
check "client required and missing: nothing written" "$(ls "$FAKE_R2/bkt/releases/1.0.8" 2>/dev/null | wc -l | tr -d ' ')" 0

# missing secrets fail, naming the variables only
OUT="$(env -u R2_BUCKET FAKE_R2="$FAKE_R2" AWS_BIN="$tmp/aws" R2_ENDPOINT=https://r2.invalid AWS_ACCESS_KEY_ID=id AWS_SECRET_ACCESS_KEY=secret-value-xyz "$tools/hnmo/upload-release.sh" 1.0.2 "$tmp/b1/HNMO" "$tmp/b1/dl" 2>&1)"; RC=$?
check "missing R2 secrets: exit 2" "$RC" 2; contains "missing R2 secrets: names the variable" "$OUT" "R2_BUCKET"; lacks "missing R2 secrets: no values" "$OUT" "secret-value-xyz"

# I7: the per-OS packages (<downloads>/per-os/<target>/HNMO): checked like the main folder, their files stored with the
# others, their manifests stored as manifest-<target>.json before manifest.json; HNMO_REQUIRE_PER_OS=1 needs all four.
per_os_build() { # <downloads dir> <version> <target> [signing key, with the tools copy of the signed section]
  local f="$1/per-os/$3/HNMO"; rm -rf "$f"; mkdir -p "$f/server" "$f/web/wwwroot/js"
  printf 'bundle' > "$f/web/wwwroot/js/main.min.js"
  case "$3" in
    win-x64) printf 'exe' > "$f/server/HNMO.Startup.exe"; printf 'web' > "$f/web/HNMO.exe"; printf 'only %s' "$3" > "$f/server/os-$3.bin"; printf 'native' > "$f/server/HNMO.Security.Native.dll" ;;
    macos) printf 'one' > "$f/server/a.dll"; printf 'only %s' "$3" > "$f/server/os-$3.dll"; printf 'startup' > "$f/server/HNMO.Startup.dll"; printf 'web' > "$f/web/HNMO.dll" ;;
    *) printf 'elf' > "$f/server/HNMO.Startup"; printf 'web' > "$f/web/HNMO"; printf 'only %s' "$3" > "$f/server/os-$3.bin" ;;
  esac
  python3 - "${PER_OS_TOOLS:-$tools}/write-update-manifest.py" "$f" "$2" "$3" <<'PY'
import importlib.util, sys
spec = importlib.util.spec_from_file_location('w', sys.argv[1]); w = importlib.util.module_from_spec(spec); spec.loader.exec_module(w)
sha = '0123456789abcdef0123456789abcdef01234567'
target = sys.argv[4]
system, arch = {'win-x64': ('windows', 'x64'), 'macos': ('macos', 'multi'), 'linux-x64': ('linux', 'x64'), 'linux-arm64': ('linux', 'arm64')}[target]
meta = {'schemaVersion': 1, 'buildId': '20261205T010203Z-' + sha[:12] + '-1a2b3c4d', 'commitSha': sha, 'shortSha': sha[:12],
        'builtAtUtc': '2026-12-05T01:02:03Z', 'dirty': False, 'revisionState': 'clean', 'source': 'local', 'packageTarget': target,
        'platform': system, 'architecture': arch, 'ciRunId': None, 'ciRunAttempt': None}
w.write_outputs(sys.argv[2], sys.argv[3], 'stamp', meta)
PY
  case "$3" in
    win-x64) printf 'win %s' "$2" > "$1/HNMO-windows-x64.zip" ;;
    linux-x64) printf 'deb-x64 %s' "$2" > "$1/HNMO-linux-x64.deb"; printf 'tgz-x64 %s' "$2" > "$1/HNMO-linux-x64.tar.gz" ;;
    linux-arm64) printf 'deb-arm64 %s' "$2" > "$1/HNMO-linux-arm64.deb"; printf 'tgz-arm64 %s' "$2" > "$1/HNMO-linux-arm64.tar.gz" ;;
  esac
  if [ -n "${4:-}" ]; then
    HNMO_SIGNING_KEY_FILE="$4" python3 "$PER_OS_TOOLS/package-signing.py" sign --folder "$f" --target "$3" > /dev/null 2>&1 || echo "signing failed for $3"
  fi
}
echo "== upload-release.sh, per-OS packages"
export FAKE_R2="$tmp/r2-os"; mkdir -p "$FAKE_R2/bkt"; build "$tmp/p1" 1.0.2
for t in win-x64 macos linux-x64; do per_os_build "$tmp/p1/dl" 1.0.2 "$t"; done
upload "$tmp/p1" 1.0.2 HNMO_REQUIRE_PER_OS=1
check "per-OS: linux-arm64 missing with HNMO_REQUIRE_PER_OS=1: exit 2" "$RC" 2; check "per-OS missing: nothing written" "$(puts | wc -l)" 0
contains "per-OS missing: names the target" "$OUT" "linux-arm64"
per_os_build "$tmp/p1/dl" 1.0.2 linux-arm64
rm -f "$tmp/p1/dl/HNMO-linux-arm64.tar.gz"
upload "$tmp/p1" 1.0.2 HNMO_REQUIRE_PER_OS=1
check "per-OS: missing archive HNMO-linux-arm64.tar.gz with HNMO_REQUIRE_PER_OS=1: exit 2" "$RC" 2; check "per-OS missing archive: nothing written" "$(puts | wc -l)" 0
per_os_build "$tmp/p1/dl" 1.0.2 linux-arm64
: > "$FAKE_R2/_puts.log"; upload "$tmp/p1" 1.0.2 HNMO_REQUIRE_PER_OS=1
check "per-OS: all four: exit 0" "$RC" 0
check "per-OS: manifest.json is still the last object of the release" "$(puts | grep '^releases/1.0.2/' | tail -1)" "releases/1.0.2/manifest.json"
for t in win-x64 macos linux-x64 linux-arm64; do
  os_file="server/os-$t.bin"; [ "$t" = macos ] && os_file="server/os-$t.dll"
  check "per-OS: manifest-$t.json is the $t folder's manifest, same bytes" "$(cmp -s "$FAKE_R2/bkt/releases/1.0.2/manifest-$t.json" "$tmp/p1/dl/per-os/$t/HNMO/manifest.json" && echo same)" same
  h="$(sha256sum "$tmp/p1/dl/per-os/$t/HNMO/$os_file" | cut -d' ' -f1)"
  check "per-OS: the $t-only file is in files/ (an update to it can be downloaded)" "$([ -f "$FAKE_R2/bkt/files/$h" ] && echo yes)" yes
done
check "per-OS: every per-OS manifest is written before manifest.json" "$(puts | awk '/^releases\/1.0.2\/manifest.json$/ {m=NR} /^releases\/1.0.2\/manifest-/ {if (!m) n++} END {print n}')" 4
check "per-OS: every file is written before any per-OS manifest" "$(puts | awk '/^releases\/1.0.2\/manifest-/ {if (!m) m=NR} /^files\// {if (m) late++} END {print late+0}')" 0
check "per-OS: a file the packages share is stored once" "$(ls "$FAKE_R2/bkt/files" | wc -l | tr -d ' ')" "$(python3 -c '
import json,sys,glob
s=set()
for m in sys.argv[1:]: s|={f["sha256"] for f in json.load(open(m))["files"]}
print(len(s))' "$tmp/p1/HNMO/manifest.json" "$tmp"/p1/dl/per-os/*/HNMO/manifest.json)"
contains "per-OS: complete, naming the packages" "$OUT" "per-OS packages: win-x64 macos linux-x64 linux-arm64"
: > "$FAKE_R2/_puts.log"; upload "$tmp/p1" 1.0.2 HNMO_REQUIRE_PER_OS=1
check "per-OS rerun: exit 0" "$RC" 0; check "per-OS rerun: nothing written again" "$(puts | grep -vc '^builds/')" 0
# another per-OS manifest already stored under the version: version_conflict, nothing written
printf ' ' >> "$FAKE_R2/bkt/releases/1.0.2/manifest-macos.json"; : > "$FAKE_R2/_puts.log"; upload "$tmp/p1" 1.0.2
check "per-OS: another stored manifest-macos.json: exit 3" "$RC" 3; contains "per-OS conflict named" "$OUT" "manifest-macos.json (differs)"; check "per-OS conflict: nothing written" "$(puts | wc -l)" 0
# a per-OS folder that is not the package its place says, or whose file changed: exit 4, nothing written
export FAKE_R2="$tmp/r2-os2"; mkdir -p "$FAKE_R2/bkt"
build "$tmp/p2" 1.0.2; per_os_build "$tmp/p2/dl" 1.0.2 linux-x64; rm -rf "$tmp/p2/dl/per-os/linux-arm64"; mv "$tmp/p2/dl/per-os/linux-x64" "$tmp/p2/dl/per-os/linux-arm64"
upload "$tmp/p2" 1.0.2
check "per-OS: the linux-x64 package in the linux-arm64 place: exit 4" "$RC" 4; check "wrong target: nothing written" "$(puts | wc -l)" 0
build "$tmp/p3" 1.0.2; per_os_build "$tmp/p3/dl" 1.0.2 win-x64; printf 'tampered' > "$tmp/p3/dl/per-os/win-x64/HNMO/server/os-win-x64.bin"
upload "$tmp/p3" 1.0.2
check "per-OS: a changed file in a per-OS package: exit 4" "$RC" 4; check "changed per-OS file: nothing written" "$(puts | wc -l)" 0
build "$tmp/p4" 1.0.2; per_os_build "$tmp/p4/dl" 1.0.3 win-x64
upload "$tmp/p4" 1.0.2
check "per-OS: a per-OS package of another version: exit 4" "$RC" 4
# signed: a signed release needs signed per-OS packages, verified for their own target
if command -v openssl > /dev/null; then
  export PER_OS_TOOLS="$tmp/tools" UPLOADER="$tmp/tools/hnmo/upload-release.sh"
  cp "$tools/hnmo/upload-release.sh" "$tmp/tools/hnmo/"
  export FAKE_R2="$tmp/r2-os-s"; mkdir -p "$FAKE_R2/bkt"
  signed_build "$tmp/ps" 1.0.6 "$tmp/k1.pem"; per_os_build "$tmp/ps/dl" 1.0.6 win-x64
  upload "$tmp/ps" 1.0.6
  check "signed release, unsigned per-OS package: exit 5" "$RC" 5; check "unsigned per-OS: nothing written" "$(puts | wc -l)" 0
  per_os_build "$tmp/ps/dl" 1.0.6 win-x64 "$tmp/k1.pem"
  python3 -c 'import json,sys; p=sys.argv[1]; d=json.load(open(p)); d["signature"]=("A" if d["signature"][0]!="A" else "B")+d["signature"][1:]; open(p,"w").write(json.dumps(d))' "$tmp/ps/dl/per-os/win-x64/HNMO/manifest.json.sig"
  upload "$tmp/ps" 1.0.6
  check "per-OS package with a damaged signature: exit 5" "$RC" 5; check "damaged per-OS signature: nothing written" "$(puts | wc -l)" 0
  for t in win-x64 macos linux-x64 linux-arm64; do per_os_build "$tmp/ps/dl" 1.0.6 "$t" "$tmp/k1.pem"; done
  upload "$tmp/ps" 1.0.6 HNMO_REQUIRE_SIGNED_RELEASE=1 HNMO_REQUIRE_PER_OS=1
  check "signed per-OS packages: exit 0" "$RC" 0
  for t in win-x64 macos linux-x64 linux-arm64; do
    check "signed per-OS: manifest-$t.json.sig stored, same bytes" "$(cmp -s "$FAKE_R2/bkt/releases/1.0.6/manifest-$t.json.sig" "$tmp/ps/dl/per-os/$t/HNMO/manifest.json.sig" && echo same)" same
    check "signed per-OS: the $t signature goes up right before its manifest" "$(puts | grep -A1 "^releases/1.0.6/manifest-$t.json.sig$" | tail -1)" "releases/1.0.6/manifest-$t.json"
  done
  check "signed per-OS: manifest.json last" "$(puts | grep '^releases/1.0.6/' | tail -1)" "releases/1.0.6/manifest.json"
  # Negative: a single-file win-x64 package with a loose managed DLL must fail verification and write nothing.
  printf 'loose' > "$tmp/ps/dl/per-os/win-x64/HNMO/server/HNMO.GameLogic.dll"
  : > "$FAKE_R2/_puts.log"; upload "$tmp/ps" 1.0.6 HNMO_REQUIRE_SIGNED_RELEASE=1 HNMO_REQUIRE_PER_OS=1
  check "signed per-OS: loose managed DLL on win-x64 refused (exit 5)" "$RC" 5
  check "signed per-OS: loose managed DLL writes nothing" "$(puts | wc -l)" 0
  rm -f "$tmp/ps/dl/per-os/win-x64/HNMO/server/HNMO.GameLogic.dll"
  unset PER_OS_TOOLS UPLOADER
fi

echo "== upload-release.sh, decoupled macOS modes (HNMO_SKIP_MACOS / HNMO_MACOS_ONLY)"
export FAKE_R2="$tmp/r2-decouple"; mkdir -p "$FAKE_R2/bkt"
# Incompatible flags fail closed.
build "$tmp/d0" 1.0.8
upload "$tmp/d0" 1.0.8 HNMO_SKIP_MACOS=1 HNMO_MACOS_ONLY=1
check "decoupled: SKIP_MACOS + MACOS_ONLY together fail (exit 2)" "$RC" 2
check "decoupled: incompatible flags write nothing" "$(puts | wc -l)" 0

# HNMO_SKIP_MACOS=1 publishes Win/Linux + portable without HNMO-macos.zip or per-os/macos even when HNMO_REQUIRE_PER_OS=1.
if command -v openssl > /dev/null; then
  export PER_OS_TOOLS="$tmp/tools" UPLOADER="$tmp/tools/hnmo/upload-release.sh"
  cp "$tools/hnmo/upload-release.sh" "$tmp/tools/hnmo/"
  signed_build "$tmp/d1" 1.0.8 "$tmp/k1.pem"
  rm -f "$tmp/d1/dl/HNMO-macos.zip"
  for t in win-x64 linux-x64 linux-arm64; do per_os_build "$tmp/d1/dl" 1.0.8 "$t" "$tmp/k1.pem"; done
  : > "$FAKE_R2/_puts.log"
  upload "$tmp/d1" 1.0.8 HNMO_SKIP_MACOS=1 HNMO_REQUIRE_SIGNED_RELEASE=1 HNMO_REQUIRE_PER_OS=1
  check "decoupled Win/Linux upload with HNMO_SKIP_MACOS=1: exit 0" "$RC" 0
  check "decoupled Win/Linux: manifest.json exists" "$([ -s "$FAKE_R2/bkt/releases/1.0.8/manifest.json" ] && echo yes || echo no)" yes
  check "decoupled Win/Linux: no HNMO-macos.zip yet" "$([ ! -e "$FAKE_R2/bkt/releases/1.0.8/HNMO-macos.zip" ] && echo yes || echo no)" yes
  check "decoupled Win/Linux: no manifest-macos.json yet" "$([ ! -e "$FAKE_R2/bkt/releases/1.0.8/manifest-macos.json" ] && echo yes || echo no)" yes

  # Still fails closed if a required non-macOS per-OS target is missing.
  rm -rf "$tmp/d1/dl/per-os/linux-arm64"
  : > "$FAKE_R2/_puts.log"
  upload "$tmp/d1" 1.0.8 HNMO_SKIP_MACOS=1 HNMO_REQUIRE_SIGNED_RELEASE=1 HNMO_REQUIRE_PER_OS=1
  check "decoupled Win/Linux with missing linux-arm64: exit 2" "$RC" 2
  check "decoupled Win/Linux missing target writes nothing" "$(puts | wc -l)" 0

  # HNMO_MACOS_ONLY=1 uploads HNMO-macos.zip, macOS files/, and manifest-macos.json(.sig) onto the same 1.0.8 release.
  upload_macos_only() { # <dir> <version> [env...]
    local dir="$1" version="$2"; shift 2
    : > "$FAKE_R2/_puts.log"
    OUT="$(env FAKE_R2="$FAKE_R2" AWS_BIN="$tmp/aws" R2_ACCOUNT_ID=fake R2_BUCKET=bkt AWS_ACCESS_KEY_ID=id AWS_SECRET_ACCESS_KEY=secret-value-xyz \
      HNMO_MACOS_ONLY=1 HNMO_REQUIRE_SIGNED_RELEASE=1 "$@" \
      "$UPLOADER" "$version" "$dir/dl/per-os/macos/HNMO" "$dir/dl" 88 2>&1)"; RC=$?
  }
  rm -rf "$tmp/dmac"; mkdir -p "$tmp/dmac/dl"
  per_os_build "$tmp/dmac/dl" 1.0.8 macos "$tmp/k1.pem"
  printf 'macos app %s' 1.0.8 > "$tmp/dmac/dl/HNMO-macos.zip"
  upload_macos_only "$tmp/dmac" 1.0.8
  check "decoupled macOS-only upload onto existing 1.0.8: exit 0" "$RC" 0
  check "decoupled macOS-only: HNMO-macos.zip uploaded" "$(cat "$FAKE_R2/bkt/releases/1.0.8/HNMO-macos.zip" 2>/dev/null)" "macos app 1.0.8"
  check "decoupled macOS-only: manifest-macos.json.sig uploaded" "$(cmp -s "$FAKE_R2/bkt/releases/1.0.8/manifest-macos.json.sig" "$tmp/dmac/dl/per-os/macos/HNMO/manifest.json.sig" && echo same)" same
  check "decoupled macOS-only: manifest-macos.json uploaded last" "$(puts | grep '^releases/1.0.8/' | tail -1)" "releases/1.0.8/manifest-macos.json"
  check "decoupled macOS-only: does not touch portable manifest or builds" "$(puts | grep -Ec '^releases/1\.0\.8/manifest\.json(\.sig)?$|^builds/')" 0
  contains "decoupled macOS-only: completion message" "$OUT" "macOS release is complete"

  # Idempotent rerun of HNMO_MACOS_ONLY=1 writes nothing.
  upload_macos_only "$tmp/dmac" 1.0.8
  check "decoupled macOS-only rerun: exit 0" "$RC" 0
  check "decoupled macOS-only rerun: writes nothing" "$(puts | wc -l)" 0

  # Conflicting HNMO-macos.zip triggers version_conflict (exit 3) without writes.
  printf 'different macos app' > "$tmp/dmac/dl/HNMO-macos.zip"
  upload_macos_only "$tmp/dmac" 1.0.8
  check "decoupled macOS-only conflict: exit 3" "$RC" 3
  check "decoupled macOS-only conflict: writes nothing" "$(puts | wc -l)" 0

  # Unsigned macOS package fails closed under HNMO_REQUIRE_SIGNED_RELEASE=1 (exit 5).
  rm -rf "$tmp/dmac_u"; mkdir -p "$tmp/dmac_u/dl"
  per_os_build "$tmp/dmac_u/dl" 1.0.9 macos
  printf 'macos app %s' 1.0.9 > "$tmp/dmac_u/dl/HNMO-macos.zip"
  upload_macos_only "$tmp/dmac_u" 1.0.9
  check "decoupled macOS-only unsigned with REQUIRE_SIGNED_RELEASE=1: exit 5" "$RC" 5
  check "decoupled macOS-only unsigned writes nothing" "$(ls "$FAKE_R2/bkt/releases/1.0.9" 2>/dev/null | wc -l | tr -d ' ')" 0

  # HNMO_MACOS_CLIENT_ONLY=1 adds the macOS game client (legacy or per-arch x64/arm64 zips) and touches nothing else.
  upload_macos_client() { # <dir> <version> [env...]
    local dir="$1" version="$2"; shift 2
    : > "$FAKE_R2/_puts.log"
    OUT="$(env FAKE_R2="$FAKE_R2" AWS_BIN="$tmp/aws" R2_ACCOUNT_ID=fake R2_BUCKET=bkt AWS_ACCESS_KEY_ID=id AWS_SECRET_ACCESS_KEY=secret-value-xyz \
      HNMO_CLIENT_PUBLIC_KEY="$tmp/ck1.pub.pem" HNMO_MACOS_CLIENT_ONLY=1 "$@" "$UPLOADER" "$version" "$dir" "$dir" 2>&1)"; RC=$?
  }
  mac_client_zip() { # <dir> <stem> <version> <text> [platform] [arch]
    local dir="$1" stem="$2" version="$3" text="$4" plat="${5:-macos}" arch="${6:-arm64}"
    mkdir -p "$dir"; printf '%s' "$text" > "$dir/$stem.zip"
    HNMO_SIGNING_KEY_FILE="$tmp/ck1.pem" python3 "$tools/package-signing.py" sign-client --platform "$plat" --arch "$arch" --zip "$dir/$stem.zip" --version "$version" --commit abc1234 --trusted-public-key "$tmp/ck1.pub.pem" > /dev/null
  }
  mac_client() { rm -rf "$1"; mac_client_zip "$1" HNMO-client-macos "$2" "$3" "${4:-macos}" arm64; }
  stored="$FAKE_R2/bkt/releases/1.0.8"
  mac_client "$tmp/mc" 1.0.8 "mac client 1.0.8"
  upload_macos_client "$tmp/mc" 1.0.8
  check "macOS client: exit 0" "$RC" 0
  check "macOS client: zip stored last, with its manifest and signature" "$(puts | tr '\n' ' ')" "releases/1.0.8/HNMO-client-macos.manifest.json.sig releases/1.0.8/HNMO-client-macos.manifest.json releases/1.0.8/HNMO-client-macos.zip "
  check "macOS client: the server file is untouched" "$(cat "$stored/HNMO-macos.zip")" "macos app 1.0.8"
  upload_macos_client "$tmp/mc" 1.0.8
  check "macOS client rerun: exit 0, writes nothing" "$RC:$(puts | wc -l | tr -d ' ')" "0:0"
  mac_client "$tmp/mc2" 1.0.8 "other mac client"
  upload_macos_client "$tmp/mc2" 1.0.8
  check "macOS client with other bytes: exit 3, writes nothing" "$RC:$(puts | wc -l | tr -d ' ')" "3:0"
  printf 'tamper' >> "$tmp/mc/HNMO-client-macos.zip"
  upload_macos_client "$tmp/mc" 1.0.8
  check "macOS client changed after signing: exit 5, writes nothing" "$RC:$(puts | wc -l | tr -d ' ')" "5:0"
  mac_client "$tmp/mc3" 1.0.8 "win client" windows
  upload_macos_client "$tmp/mc3" 1.0.8
  check "macOS client signed for another system: exit 5, writes nothing" "$RC:$(puts | wc -l | tr -d ' ')" "5:0"
  rm -f "$tmp/mc2/HNMO-client-macos.manifest.json.sig"
  upload_macos_client "$tmp/mc2" 1.0.8
  check "macOS client without its signature: exit 2, writes nothing" "$RC:$(puts | wc -l | tr -d ' ')" "2:0"
  upload_macos_client "$tmp/mc3" 1.0.8 HNMO_MACOS_ONLY=1
  check "macOS client mode is used alone: exit 2" "$RC" 2

  # Separate x64 and arm64 macOS client archives with strict arch checks.
  rm -rf "$tmp/mc_arch"
  mac_client_zip "$tmp/mc_arch" HNMO-client-macos-x64 1.0.8 "mac x64 1.0.8" macos x64
  mac_client_zip "$tmp/mc_arch" HNMO-client-macos-arm64 1.0.8 "mac arm64 1.0.8" macos arm64
  upload_macos_client "$tmp/mc_arch" 1.0.8
  check "macOS client dual-arch upload: exit 0" "$RC" 0
  check "macOS client dual-arch order" "$(puts | tr '\n' ' ')" "releases/1.0.8/HNMO-client-macos-x64.manifest.json.sig releases/1.0.8/HNMO-client-macos-x64.manifest.json releases/1.0.8/HNMO-client-macos-x64.zip releases/1.0.8/HNMO-client-macos-arm64.manifest.json.sig releases/1.0.8/HNMO-client-macos-arm64.manifest.json releases/1.0.8/HNMO-client-macos-arm64.zip "
  rm -rf "$tmp/mc_x64_bad"
  mac_client_zip "$tmp/mc_x64_bad" HNMO-client-macos-x64 1.0.9 "wrong arch" macos arm64
  upload_macos_client "$tmp/mc_x64_bad" 1.0.9 HNMO_MACOS_CLIENT_ARCH=x64
  check "macOS client x64 zip signed as arm64: exit 5, writes nothing" "$RC:$(puts | wc -l | tr -d ' ')" "5:0"
  upload_macos_client "$tmp/mc_arch" 1.0.8 HNMO_MACOS_CLIENT_ARCH=ppc
  check "macOS client invalid HNMO_MACOS_CLIENT_ARCH: exit 2" "$RC" 2
  unset PER_OS_TOOLS UPLOADER
fi

# ---------------------------------------------------------------- start scripts: a start stopped by an update (exit 75)
# start-hnmo.sh starts HNMO in the background; a launcher that stops at once because of an update it can't go back from
# (exit code 75) is told on this terminal, and the macOS entry points show an alert for it (S-B).
fake_folder() { # <dir> <HNMO program body>
  mkdir -p "$1/Data/Monsters" "$1/web" "$1/save/updates/1.0.7"
  echo '{}' > "$1/save/updates/1.0.7/verify.json" # an update not settled yet
  cp "$here/start-hnmo.sh" "$1/start-hnmo.sh"; chmod +x "$1/start-hnmo.sh"
  printf '#!/usr/bin/env bash\n%s\n' "$2" > "$1/web/HNMO"; chmod +x "$1/web/HNMO"
}
fake_folder "$tmp/s75" 'echo "HNMO couldn'"'"'t go back from the update to 1.0.7 by itself (2 tries)" >&2; exit 75'
OUT="$(cd "$tmp/s75" && HNMO_START_WATCH_SECONDS=5 ./start-hnmo.sh 2>&1)"; RC=$?
check "start stopped by an update: exit 75" "$RC" 75
contains "start stopped by an update: says so" "$OUT" "could not go back from an update"
contains "start stopped by an update: the launcher's own reason" "$OUT" "1.0.7 by itself"
contains "start stopped by an update: where to look" "$OUT" "save/logs/update.log"
check "start stopped by an update: no pid file left" "$(test -e "$tmp/s75/save/hnmo.pid" && echo left || echo gone)" gone

fake_folder "$tmp/snum" 'exit 75'
OUT="$(cd "$tmp/snum" && HNMO_START_WATCH_SECONDS='5; x' ./start-hnmo.sh 2>&1)"; RC=$?
check "a watch time that isn't a number: the default, still exit 75" "$RC" 75
lacks "a watch time that isn't a number: no shell error" "$OUT" "syntax error"

fake_folder "$tmp/ssettled" 'exit 75'
rm "$tmp/ssettled/save/updates/1.0.7/verify.json" # only the runner copy and old folders: nothing to watch
OUT="$(cd "$tmp/ssettled" && HNMO_START_WATCH_SECONDS=5 ./start-hnmo.sh 2>&1)"; RC=$?
check "no update waiting (no verify.json): not watched" "$RC" 0
lacks "no update waiting: no update message" "$OUT" "could not go back"

fake_folder "$tmp/srun" 'sleep 30'
started_at=$SECONDS
OUT="$(cd "$tmp/srun" && HNMO_START_WATCH_SECONDS=1 HNMO_TOKEN_WAIT_SECONDS=1 ./start-hnmo.sh 2>&1)"; RC=$?
check "a start that runs: exit 0" "$RC" 0
check "a start that runs: watched about a second only" "$(( SECONDS - started_at < 6 ))" 1
lacks "a start that runs: no update message" "$OUT" "could not go back"
kill "$(cat "$tmp/srun/save/hnmo.pid" 2>/dev/null)" 2>/dev/null || true

printf '#!/usr/bin/env bash\nprintf "%%s\\n" "$*" >> "%s"\n' "$tmp/osascript.log" > "$tmp/fake-osascript"; chmod +x "$tmp/fake-osascript"

# A start that can't read the host's settings file (exit code 77) is told on this terminal or in a window.
fake_folder "$tmp/s77" 'echo "HNMO: .NET is getting ready"; sleep 2; echo "HNMO can'"'"'t read the host settings file hnmo-settings.json" >&2; exit 77'
rm "$tmp/s77/save/updates/1.0.7/verify.json"; echo '{' > "$tmp/s77/save/hnmo-settings.json"
OUT="$(cd "$tmp/s77" && ./start-hnmo.sh 2>&1)"; RC=$?
check "settings file unreadable: exit 77" "$RC" 77
contains "settings file unreadable: the launcher's own reason" "$OUT" "can't read the host settings file hnmo-settings.json"
lacks "settings file unreadable: not told as started" "$OUT" "starting in the background"
check "settings file unreadable: no pid file left" "$(test -e "$tmp/s77/save/hnmo.pid" && echo left || echo gone)" gone
check "settings file unreadable: the file is kept" "$(cat "$tmp/s77/save/hnmo-settings.json")" "{"
: > "$tmp/osascript.log"
OUT="$(cd "$tmp/s77" && HNMO_GUI=1 HNMO_OSASCRIPT="$tmp/fake-osascript" ./start-hnmo.sh 2>&1)"; RC=$?
check "settings file unreadable, started by a double click: exit 77" "$RC" 77
contains "settings file unreadable, started by a double click: a window names the file" "$(cat "$tmp/osascript.log")" "save/hnmo-settings.json"
fake_folder "$tmp/s77ok" 'echo "HNMO: settings read"; sleep 30'
rm "$tmp/s77ok/save/updates/1.0.7/verify.json"; echo '{}' > "$tmp/s77ok/save/hnmo-settings.json"
started_at=$SECONDS
OUT="$(cd "$tmp/s77ok" && HNMO_TOKEN_WAIT_SECONDS=1 ./start-hnmo.sh 2>&1)"; RC=$?
check "a settings file that can be read: exit 0" "$RC" 0
check "a settings file that can be read: no waiting" "$(( SECONDS - started_at < 6 ))" 1
kill "$(cat "$tmp/s77ok/save/hnmo.pid" 2>/dev/null)" 2>/dev/null || true
cp "$here/Start HNMO.command" "$tmp/s75/Start HNMO.command"; chmod +x "$tmp/s75/Start HNMO.command"
: > "$tmp/osascript.log"
OUT="$(HNMO_OSASCRIPT="$tmp/fake-osascript" HNMO_START_WATCH_SECONDS=5 "$tmp/s75/Start HNMO.command" 2>&1)"; RC=$?
check "Start HNMO.command, start stopped by an update: exit 75" "$RC" 75
contains "Start HNMO.command: an alert names update.log" "$(cat "$tmp/osascript.log")" "save/logs/update.log"
contains "Start HNMO.command: the alert closes by itself" "$(cat "$tmp/osascript.log")" "giving up after 60"
printf '#!/usr/bin/env bash
exit 1
' > "$tmp/broken-osascript"; chmod +x "$tmp/broken-osascript"
OUT="$(HNMO_OSASCRIPT="$tmp/broken-osascript" HNMO_START_WATCH_SECONDS=5 "$tmp/s75/Start HNMO.command" 2>&1)"; RC=$?
check "Start HNMO.command, the alert fails: still exit 75" "$RC" 75

app="$tmp/app/Start HNMO.app/Contents"; mkdir -p "$app/MacOS" "$app/Resources" "$tmp/apphome/Library/Application Support/HNMO"
cp "$here/Start HNMO.app/Contents/MacOS/start" "$app/MacOS/start"; chmod +x "$app/MacOS/start"
printf '#!/usr/bin/env bash\nexit 0\n' > "$app/Resources/install-user-folder.sh"; chmod +x "$app/Resources/install-user-folder.sh"
app_start() { # <exit code of the installed start-hnmo.sh>: sets RC and ALERT
  printf '#!/usr/bin/env bash\nexit %s\n' "$1" > "$tmp/apphome/Library/Application Support/HNMO/start-hnmo.sh"
  chmod +x "$tmp/apphome/Library/Application Support/HNMO/start-hnmo.sh"
  : > "$tmp/osascript.log"
  HOME="$tmp/apphome" HNMO_OSASCRIPT="$tmp/fake-osascript" "$app/MacOS/start" > /dev/null 2>&1; RC=$?
  ALERT="$(cat "$tmp/osascript.log")"
}
app_start 75
check "Start HNMO.app, start stopped by an update: exit 75" "$RC" 75
contains "Start HNMO.app: the update alert names update.log" "$ALERT" "update.log"
lacks "Start HNMO.app: not the install alert" "$ALERT" "official download"
contains "Start HNMO.app: the update alert closes by itself" "$ALERT" "giving up after 60"
app_start 77
check "Start HNMO.app, settings file unreadable: exit 77" "$RC" 77
lacks "Start HNMO.app, settings file unreadable: no second alert" "$ALERT" "official download"
app_start 1
check "Start HNMO.app, another failure: exit 1" "$RC" 1
contains "Start HNMO.app, another failure: the install alert" "$ALERT" "official download"
contains "Start HNMO.app, another failure: names console.log" "$ALERT" "save/logs/console.log"
contains "Start HNMO.app: the install alert closes by itself" "$ALERT" "giving up after 60"
cp "$tmp/broken-osascript" "$tmp/fake-osascript.ok"; mv "$tmp/fake-osascript" "$tmp/fake-osascript.saved"; cp "$tmp/broken-osascript" "$tmp/fake-osascript"
app_start 75
check "Start HNMO.app, the alert fails: still exit 75" "$RC" 75
app_start 1
check "Start HNMO.app, the alert fails: still exit 1" "$RC" 1
mv "$tmp/fake-osascript.saved" "$tmp/fake-osascript"; rm -f "$tmp/fake-osascript.ok"
app_start 0
check "Start HNMO.app, a start: exit 0 and no alert" "$RC:$ALERT" "0:"

# ---------------------------------------------------------------- i349 macOS/Linux GUI dialog (fake osascript/zenity/notify-send)
echo "== i349 macOS/Linux GUI dialogs"
gui_dir="$tmp/gui-test"; fake_folder "$gui_dir" 'echo "HNMO: settings read"; sleep 300'
cp "$here/start-hnmo.sh" "$gui_dir/start-hnmo.sh"; chmod +x "$gui_dir/start-hnmo.sh"
printf 'gui-secret-tok\n' > "$gui_dir/save/host-setup.token"
printf '{"AdminPort": 18095}\n' > "$gui_dir/save/hnmo-settings.json"
# Start dummy HNMO once so save/hnmo.pid is live
(cd "$gui_dir" && HNMO_GUI=0 HNMO_TOKEN_WAIT_SECONDS=1 ./start-hnmo.sh > /dev/null 2>&1)

printf '#!/usr/bin/env bash\nprintf "%%s\\n" "$*" >> "%s/open.log"\n' "$tmp" > "$tmp/fake-open"; chmod +x "$tmp/fake-open"
printf '#!/usr/bin/env bash\nprintf "%%s\\n" "$*" >> "%s/gui-osascript.log"\nprintf "%%s\\n" "${FAKE_OSASCRIPT_CHOICE:-Later}"\n' "$tmp" > "$tmp/gui-osascript"; chmod +x "$tmp/gui-osascript"

# 1) macOS no-terminal, no account, click "Later" -> nothing opened, no #host= in osascript args
: > "$tmp/open.log"; : > "$tmp/gui-osascript.log"
(cd "$gui_dir" && HNMO_GUI=1 HNMO_OSASCRIPT="$tmp/gui-osascript" HNMO_OPEN_BIN="$tmp/fake-open" FAKE_OSASCRIPT_CHOICE="Later" ./start-hnmo.sh > /dev/null 2>&1)
check "macOS GUI Later opens nothing" "$(cat "$tmp/open.log")" ""
contains "macOS GUI offers Sign up as host" "$(cat "$tmp/gui-osascript.log")" "Sign up as host"
lacks "macOS GUI osascript never receives #host=" "$(cat "$tmp/gui-osascript.log")" "#host="

# 2) macOS no-terminal, no account, click "Sign up as host" -> opens /create-host-account#host=gui-secret-tok
: > "$tmp/open.log"; : > "$tmp/gui-osascript.log"
(cd "$gui_dir" && HNMO_GUI=1 HNMO_OSASCRIPT="$tmp/gui-osascript" HNMO_OPEN_BIN="$tmp/fake-open" FAKE_OSASCRIPT_CHOICE="Sign up as host" ./start-hnmo.sh > /dev/null 2>&1)
contains "macOS GUI Sign up opens create-host-account with token" "$(cat "$tmp/open.log")" "http://127.0.0.1:18095/create-host-account#host=gui-secret-tok"

# 3) macOS no-terminal, VI locale, click "Đăng ký làm chủ server" -> opens /create-host-account#host=gui-secret-tok
: > "$tmp/open.log"; : > "$tmp/gui-osascript.log"
(cd "$gui_dir" && LANG=vi_VN.UTF-8 HNMO_GUI=1 HNMO_OSASCRIPT="$tmp/gui-osascript" HNMO_OPEN_BIN="$tmp/fake-open" FAKE_OSASCRIPT_CHOICE="Đăng ký làm chủ server" ./start-hnmo.sh > /dev/null 2>&1)
contains "macOS GUI VI offers Dang ky lam chu server" "$(cat "$tmp/gui-osascript.log")" "Đăng ký làm chủ server"
contains "macOS GUI VI has timeout to avoid orphan osascript" "$(cat "$tmp/gui-osascript.log")" "giving up after 60"
contains "macOS GUI VI opens create-host-account with token" "$(cat "$tmp/open.log")" "http://127.0.0.1:18095/create-host-account#host=gui-secret-tok"
lacks "macOS GUI VI is single-language (no mixed EN/VI separator)" "$(cat "$tmp/gui-osascript.log")" " / "

# 4) Terminal mode (HNMO_GUI=0): no osascript/open called, #host= printed to stdout
: > "$tmp/open.log"; : > "$tmp/gui-osascript.log"
TERM_OUT="$(cd "$gui_dir" && HNMO_GUI=0 HNMO_OSASCRIPT="$tmp/gui-osascript" HNMO_OPEN_BIN="$tmp/fake-open" ./start-hnmo.sh 2>&1)"
check "Terminal mode does not call osascript" "$(cat "$tmp/gui-osascript.log")" ""
check "Terminal mode does not call open" "$(cat "$tmp/open.log")" ""
contains "Terminal mode prints #host= URL" "$TERM_OUT" "http://127.0.0.1:18095/create-host-account#host=gui-secret-tok"
printf 's9 18096\n' > "$gui_dir/save/primary-season"
TERM_OUT="$(cd "$gui_dir" && HNMO_GUI=0 HNMO_OSASCRIPT="$tmp/gui-osascript" HNMO_OPEN_BIN="$tmp/fake-open" ./start-hnmo.sh 2>&1)"
contains "The link is on the panel of the season which runs" "$TERM_OUT" "http://127.0.0.1:18096/create-host-account#host=gui-secret-tok"
rm -f "$gui_dir/save/primary-season"
TERM_OUT="$(cd "$gui_dir" && HNMO_GUI=0 HNMO_OSASCRIPT="$tmp/gui-osascript" HNMO_OPEN_BIN="$tmp/fake-open" bash --posix ./start-hnmo.sh 2>&1)"
contains "Without that file, also as sh: the panel from the settings" "$TERM_OUT" "http://127.0.0.1:18095/create-host-account#host=gui-secret-tok"

# 5) Linux fallback notification (no zenity/kdialog, notify-send only): never leaks #host= or token
printf '#!/usr/bin/env bash\nprintf "%%s\\n" "$*" >> "%s/notify.log"\n' "$tmp" > "$tmp/fake-notify"; chmod +x "$tmp/fake-notify"
: > "$tmp/notify.log"; : > "$tmp/open.log"
(cd "$gui_dir" && PATH="/bin:/usr/bin" HNMO_GUI=1 HNMO_OSASCRIPT="" HNMO_ZENITY="/nonexistent-zenity" HNMO_KDIALOG="/nonexistent-kdialog" HNMO_NOTIFY_SEND="$tmp/fake-notify" HNMO_XDG_OPEN="$tmp/fake-open" ./start-hnmo.sh > /dev/null 2>&1)
contains "Linux fallback notify-send runs" "$(cat "$tmp/notify.log")" "HNMO"
lacks "Linux fallback notify-send never includes #host=" "$(cat "$tmp/notify.log")" "#host="
lacks "Linux fallback notify-send never includes token" "$(cat "$tmp/notify.log")" "gui-secret-tok"

# 6) Linux zenity dialog: opens URL only when zenity returns 0
printf '#!/usr/bin/env bash\nprintf "%%s\\n" "$*" >> "%s/zenity.log"\nexit "${FAKE_ZENITY_RC:-0}"\n' "$tmp" > "$tmp/fake-zenity"; chmod +x "$tmp/fake-zenity"
: > "$tmp/zenity.log"; : > "$tmp/open.log"
(cd "$gui_dir" && HNMO_GUI=1 HNMO_OSASCRIPT="" HNMO_ZENITY="$tmp/fake-zenity" HNMO_XDG_OPEN="$tmp/fake-open" FAKE_ZENITY_RC=0 ./start-hnmo.sh > /dev/null 2>&1)
contains "Linux zenity OK opens create-host-account with token" "$(cat "$tmp/open.log")" "http://127.0.0.1:18095/create-host-account#host=gui-secret-tok"
lacks "Linux zenity never receives #host=" "$(cat "$tmp/zenity.log")" "#host="

# 7) Account exists: offers "Open admin panel" and opens /server-control on click
printf '{}\n' > "$gui_dir/save/host-account-ready.json"
: > "$tmp/open.log"; : > "$tmp/gui-osascript.log"
(cd "$gui_dir" && HNMO_GUI=1 HNMO_OSASCRIPT="$tmp/gui-osascript" HNMO_OPEN_BIN="$tmp/fake-open" FAKE_OSASCRIPT_CHOICE="Open admin panel" ./start-hnmo.sh > /dev/null 2>&1)
contains "Account exists offers Open admin panel" "$(cat "$tmp/gui-osascript.log")" "Open admin panel"
contains "Account exists opens /server-control" "$(cat "$tmp/open.log")" "http://127.0.0.1:18095/server-control"

# 7b) The host window takes the place of the dialogs when there is a screen; any failure brings them back
printf '#!/usr/bin/env bash\nprintf "%%s\\n" "$*" >> "%s/window.log"\nexit "${FAKE_WINDOW_RC:-0}"\n' "$tmp" > "$tmp/fake-window"; chmod +x "$tmp/fake-window"
gui_window() { : > "$tmp/window.log"; : > "$tmp/zenity.log"; (cd "$gui_dir" && env -u WAYLAND_DISPLAY HNMO_GUI=1 HNMO_HOST_WINDOW="$tmp/fake-window" HNMO_OSASCRIPT="" HNMO_ZENITY="$tmp/fake-zenity" HNMO_XDG_OPEN="$tmp/fake-open" "$@" ./start-hnmo.sh > /dev/null 2>&1); }
gui_window DISPLAY=:77
contains "Host window: opened for this folder" "$(cat "$tmp/window.log")" "$(cd "$gui_dir" && pwd -P)"
check "Host window: no dialog beside it" "$(cat "$tmp/zenity.log")" ""
gui_window DISPLAY=:77 FAKE_WINDOW_RC=139
contains "Host window can't open: the dialog takes its place" "$(cat "$tmp/zenity.log")" "HNMO is running"
gui_window DISPLAY=
check "No screen: no host window" "$(cat "$tmp/window.log")" ""
gui_window DISPLAY=:77 HNMO_GUI=0
check "In a terminal: no host window" "$(cat "$tmp/window.log")" ""

kill "$(cat "$gui_dir/save/hnmo.pid" 2>/dev/null)" 2>/dev/null || true

# 7c) After a restart of the computer the number in save/hnmo.pid is another program's: HNMO starts
stale_dir="$tmp/stale-pid"; fake_folder "$stale_dir" 'echo "HNMO: settings read"; sleep 30'
rm -f "$stale_dir"/save/updates/*/verify.json; printf '{}\n' > "$stale_dir/save/hnmo-settings.json"
(cd / && exec sleep 60) & other=$!
echo "$other" > "$stale_dir/save/hnmo.pid"
OUT="$(cd "$stale_dir" && HNMO_TOKEN_WAIT_SECONDS=1 ./start-hnmo.sh 2>&1)"
contains "another program's number in hnmo.pid: HNMO starts" "$OUT" "starting in the background"
OUT="$(cd "$stale_dir" && HNMO_TOKEN_WAIT_SECONDS=1 ./start-hnmo.sh 2>&1)"
contains "its own number: HNMO isn't started twice" "$OUT" "already running"
kill "$other" "$(cat "$stale_dir/save/hnmo.pid")" 2>/dev/null || true

# 7d) HNMO was stopped a moment ago and its number isn't cleared away yet: a restart starts it all the same
sh -c 'true & echo $! > "$1/save/hnmo.pid"; exec sleep 60' sh "$stale_dir" & keeper=$!
sleep 0.5
OUT="$(cd "$stale_dir" && HNMO_TOKEN_WAIT_SECONDS=1 ./start-hnmo.sh 2>&1)"
contains "HNMO which just ended: a restart starts it" "$OUT" "starting in the background"
kill "$keeper" "$(cat "$stale_dir/save/hnmo.pid")" 2>/dev/null || true

# 8) No curl (wget fallback) + unset HNMO_GUI in server env
nocurl_dir="$tmp/gui-nocurl"; fake_folder "$nocurl_dir" 'echo "HNMO: settings read"; env > ../save/server-env.txt; sleep 60'
printf 'nocurl-tok\n' > "$nocurl_dir/save/host-setup.token"
printf '{"AdminPort": 18096}\n' > "$nocurl_dir/save/hnmo-settings.json"
mkdir -p "$tmp/nocurl-bin"
printf '#!/usr/bin/env bash\ncount_file="%s/wget.count"\nc=0; [ -f "$count_file" ] && c="$(cat "$count_file")"\nc=$((c+1)); echo "$c" > "$count_file"\n[ "$c" -ge 2 ]\n' "$tmp" > "$tmp/nocurl-bin/wget"
chmod +x "$tmp/nocurl-bin/wget"
: > "$tmp/open.log"; : > "$tmp/gui-osascript.log"; rm -f "$tmp/wget.count"
(cd "$nocurl_dir" && HNMO_START_WATCH_SECONDS=1 HNMO_CURL="/nonexistent-curl" HNMO_WGET="$tmp/nocurl-bin/wget" HNMO_GUI=1 HNMO_GUI_WAIT_SECONDS=5 HNMO_TOKEN_WAIT_SECONDS=1 HNMO_OSASCRIPT="$tmp/gui-osascript" HNMO_OPEN_BIN="$tmp/fake-open" FAKE_OSASCRIPT_CHOICE="Later" ./start-hnmo.sh > /dev/null 2>&1)
contains "No-curl wget fallback waits and shows Sign up as host" "$(cat "$tmp/gui-osascript.log")" "Sign up as host"
check "No-curl wget fallback polled at least twice" "$([ "$(cat "$tmp/wget.count" 2>/dev/null || echo 0)" -ge 2 ] && echo 1 || echo 0)" "1"
lacks "Server process env never inherits HNMO_GUI" "$(cat "$nocurl_dir/save/server-env.txt")" "HNMO_GUI="
kill "$(cat "$nocurl_dir/save/hnmo.pid" 2>/dev/null)" 2>/dev/null || true

# 9) Wait timeout or early exit shows error dialog naming save/logs/console.log (never Sign up / Open admin panel)
timeout_dir="$tmp/gui-timeout"; fake_folder "$timeout_dir" 'echo "HNMO: settings read"; exit 1'
printf 'timeout-tok\n' > "$timeout_dir/save/host-setup.token"
printf '{"AdminPort": 18097}\n' > "$timeout_dir/save/hnmo-settings.json"
: > "$tmp/open.log"; : > "$tmp/gui-osascript.log"
(cd "$timeout_dir" && HNMO_GUI=1 HNMO_GUI_WAIT_SECONDS=1 HNMO_TOKEN_WAIT_SECONDS=1 HNMO_OSASCRIPT="$tmp/gui-osascript" HNMO_OPEN_BIN="$tmp/fake-open" ./start-hnmo.sh > /dev/null 2>&1)
contains "Early exit / timeout shows console.log error dialog" "$(cat "$tmp/gui-osascript.log")" "save/logs/console.log"
lacks "Early exit / timeout never offers Sign up as host" "$(cat "$tmp/gui-osascript.log")" "Sign up as host"
lacks "Early exit / timeout never offers Open admin panel" "$(cat "$tmp/gui-osascript.log")" "Open admin panel"
check "Early exit / timeout opens nothing" "$(cat "$tmp/open.log")" ""

# 10) Desktop & macOS app copy no longer claim browser auto-open
lacks "Start HNMO.desktop EN has no browser claim" "$(cat "$here/Start HNMO.desktop")" "open HNMO in your browser"
lacks "Start HNMO.desktop VI has no browser claim" "$(cat "$here/Start HNMO.desktop")" "mở HNMO trong trình duyệt"
lacks "Start HNMO.app has no browser claim" "$(cat "$here/Start HNMO.app/Contents/MacOS/start")" "wait for the browser to open"

# ---------------------------------------------------------------- verify-linux-container.sh (--dry-run matrix validation)
echo "== verify-linux-container.sh"
CON_SCRIPT="$here/verify-linux-container.sh"
for spec in \
  "ubuntu:26.04|deb|amd64|HNMO-linux.deb" \
  "ubuntu:22.04|tarball|amd64|HNMO-linux-x64.tar.gz" \
  "debian:12|tarball|amd64|HNMO-linux-x64.tar.gz" \
  "oraclelinux:9|tarball|amd64|HNMO-linux-x64.tar.gz" \
  "ubuntu:24.04-arm64|tarball|arm64|HNMO-linux-arm64.tar.gz" \
  "debian:12-arm64|deb|arm64|HNMO-linux.deb"; do
  IFS='|' read -r img mode arch arc <<< "$spec"
  OUT="$("$CON_SCRIPT" --dry-run --image "$img" --mode "$mode" --arch "$arch" --archive "$tmp/$arc" 2>&1)"; RC=$?
  check "container dry-run $img ($mode/$arch): exit 0" "$RC" 0
  contains "container dry-run $img ($mode/$arch): sentinel" "$OUT" "\\[smoke\\] container-start-ok $img $mode $arch (dry-run)"
done
OUT="$("$CON_SCRIPT" --dry-run --image alpine:3.20 --mode tarball --arch amd64 --archive "$tmp/x.tar.gz" 2>&1)"; RC=$?
check "container unsupported image: exit 2" "$RC" 2
OUT="$("$CON_SCRIPT" --image ubuntu:22.04 --mode tarball --arch amd64 --archive "$tmp/does-not-exist.tar.gz" 2>&1)"; RC=$?
check "container missing archive: exit 1" "$RC" 1

# ---------------------------------------------------------------- macOS hub gate & hnmo-latest mirror (stubbed hub + stubbed gh)
echo "== publish-latest-macos.sh + mirror-macos-release.sh"
mkdir -p "$tmp/gh-bin"
cat > "$tmp/gh-bin/gh" <<'SH'
#!/usr/bin/env bash
set -u
[ -n "${FAKE_GH_CALLS_LOG:-}" ] && echo "$*" >> "$FAKE_GH_CALLS_LOG"
case "${1:-} ${2:-}" in
  "release view")
    if [ "${FAKE_GH_VIEW_RC:-0}" -ne 0 ]; then
      echo "${FAKE_GH_VIEW_ERR:-release not found}" >&2
      exit "$FAKE_GH_VIEW_RC"
    fi
    python3 -c 'import json, os; print(json.dumps({"tagName": os.environ.get("FAKE_GH_TAG_NAME", "hnmo-latest"), "name": os.environ.get("FAKE_GH_RELEASE_NAME", "HNMO"), "targetCommitish": os.environ.get("FAKE_GH_TARGET_COMMITISH", "")}))'
    exit 0 ;;
  "release upload")
    [ -n "${FAKE_GH_UPLOADS_LOG:-}" ] && echo "$*" >> "$FAKE_GH_UPLOADS_LOG"
    exit 0 ;;
  api\ *)
    endpoint="${2:-}"
    case "$endpoint" in
      repos/*/git/refs/tags/*)
        if [ "${FAKE_GH_REF_RC:-0}" -ne 0 ]; then
          echo "${FAKE_GH_REF_ERR:-HTTP 404: Not Found}" >&2
          exit "$FAKE_GH_REF_RC"
        fi
        printf '%s|%s\n' "${FAKE_GH_REF_TYPE:-commit}" "${FAKE_GH_REF_SHA:-}"
        exit 0 ;;
      repos/*/git/tags/*)
        printf '%s\n' "${FAKE_GH_DEREF_SHA:-}"
        exit 0 ;;
      repos/*/contents/VERSION*)
        if [ -n "${FAKE_GH_COMMIT_VERSION:-}" ]; then
          python3 -c 'import base64, os; print(base64.b64encode((os.environ["FAKE_GH_COMMIT_VERSION"] + "\n").encode()).decode())'
          exit 0
        fi
        echo "HTTP 404: Not Found" >&2
        exit 1 ;;
      repos/*/compare/*)
        if [ "${FAKE_GH_COMPARE_RC:-0}" -ne 0 ]; then
          echo "${FAKE_GH_COMPARE_ERR:-compare failed}" >&2
          exit "$FAKE_GH_COMPARE_RC"
        fi
        printf '%s\n' "${FAKE_GH_COMPARE_STATUS:-identical}"
        exit 0 ;;
      *)
        echo "unexpected gh api endpoint: $endpoint" >&2
        exit 1 ;;
    esac ;;
  *)
    echo "unexpected gh command: $*" >&2
    exit 1 ;;
esac
SH
chmod +x "$tmp/gh-bin/gh"

MAC_SHA_OLD="1111111111111111111111111111111111111111"
MAC_SHA_NEW="2222222222222222222222222222222222222222"
MAC_SHA_DIV="3333333333333333333333333333333333333333"

make_macos_zip() { # <out_zip> <manifest_text> <sig_text>
  python3 - "$1" "$2" "$3" <<'PY'
import io, sys, zipfile
out_zip, manifest_text, sig_text = sys.argv[1:4]
inner_buf = io.BytesIO()
with zipfile.ZipFile(inner_buf, 'w', compression=zipfile.ZIP_DEFLATED) as inner:
    inner.writestr('HNMO/manifest.json', manifest_text.encode('utf-8'))
    if sig_text != '__OMIT__':
        inner.writestr('HNMO/manifest.json.sig', sig_text.encode('utf-8'))
with zipfile.ZipFile(out_zip, 'w', compression=zipfile.ZIP_DEFLATED) as outer:
    outer.writestr('Start HNMO.app/Contents/Resources/HNMO.zip', inner_buf.getvalue())
PY
}

# Usage: run_macos_hub_mirror <name> <hub_scenario> <build_tag> <build_sha> <manifest_text_or_path> <hub_env_pairs...> -- <gh_env_pairs...>
# Placeholders __DIGEST__ and __COMMIT_SHA__ inside <hub_scenario> are replaced with the manifest SHA-256 and lowercased build SHA.
run_macos_hub_mirror() {
  local name="$1" scenario="$2" build_tag="$3" build_sha="$4" manifest_spec="$5"; shift 5
  local hub_envs=() gh_envs=() in_gh=0
  while [ $# -gt 0 ]; do
    if [ "$1" = "--" ]; then in_gh=1; shift; continue; fi
    if [ "$in_gh" -eq 0 ]; then hub_envs+=("$1"); else gh_envs+=("$1"); fi
    shift
  done
  local dir="$tmp/mac-gate-$name"; mkdir -p "$dir"
  local manifest_arg="" manifest_body="$MAN_V1"
  if [[ "$manifest_spec" == @path:* ]]; then
    manifest_arg="${manifest_spec#@path:}"
    LOCAL_DIGEST=""
  else
    manifest_arg="$dir/manifest-macos.json"
    manifest_body="$manifest_spec"
    printf '%s' "$manifest_spec" > "$manifest_arg"
    LOCAL_DIGEST="$(python3 -c 'import hashlib,sys; print(hashlib.sha256(open(sys.argv[1],"rb").read()).hexdigest().lower())' "$manifest_arg" | tr -d '\r\n')"
  fi
  make_macos_zip "$dir/HNMO-macos.zip" "$manifest_body" "fake-sig-for-$name"
  local commit_sha_lower
  commit_sha_lower="$(printf '%s' "$build_sha" | tr '[:upper:]' '[:lower:]')"
  scenario="${scenario//__DIGEST__/$LOCAL_DIGEST}"
  scenario="${scenario//__COMMIT_SHA__/$commit_sha_lower}"
  : > "$dir/gh-calls.log"; : > "$dir/gh-uploads.log"; : > "$dir/github-output.txt"
  printf '%s' "$scenario" > "$dir/scenario.json"
  python3 "$tmp/fake-hub.py" "$dir/scenario.json" "$dir/requests.log" "$KEY" "$dir/port" & local pid=$!
  for _ in $(seq 1 50); do [ -s "$dir/port" ] && break; sleep 0.1; done
  local loop_scheme="http"
  HUB_OUT="$(env GITHUB_ACTIONS="" GITHUB_OUTPUT="$dir/github-output.txt" HUB_URL="${loop_scheme}://127.0.0.1:$(cat "$dir/port")" RELEASE_PUBLISH_KEY="$KEY" PUBLISH_BASE_WAIT=0 PUBLISH_MAX_WAIT=1 "${hub_envs[@]}" "$tools/hnmo/publish-latest-macos.sh" "$build_tag" "$build_sha" "$manifest_arg" 2>&1)"; HUB_RC=$?
  kill "$pid" 2>/dev/null; wait "$pid" 2>/dev/null
  gh_out_raw="$(python3 - "$dir/github-output.txt" <<'PY'
import sys
vals = {}
for line in open(sys.argv[1], encoding='utf-8'):
    line = line.rstrip('\r\n')
    if '=' in line:
        k, v = line.split('=', 1)
        vals[k] = v
print(f"{vals.get('hub_accepted','')}|{vals.get('accepted_tag','')}|{vals.get('accepted_sha','')}|{vals.get('accepted_manifest_sha256','')}")
PY
)"
  IFS='|' read -r GH_OUT_ACCEPTED GH_OUT_TAG GH_OUT_SHA GH_OUT_DIGEST <<< "${gh_out_raw//$'\r'/}"
  HUB_REQ_LINE="$(cat "$dir/requests.log" 2>/dev/null | tr -d '\r' || true)"
  # Mirror step only triggers in workflow when hub_accepted=true; we also invoke mirror-macos-release.sh unconditionally
  # with HUB_ACCEPTED=$GH_OUT_ACCEPTED to prove script-level defense-in-depth blocks uploads too.
  MIRROR_OUT="$(env PATH="$tmp/gh-bin:$PATH" GITHUB_REPOSITORY="owner/hnmo" HUB_ACCEPTED="$GH_OUT_ACCEPTED" ACCEPTED_MANIFEST_SHA256="$GH_OUT_DIGEST" FAKE_GH_CALLS_LOG="$dir/gh-calls.log" FAKE_GH_UPLOADS_LOG="$dir/gh-uploads.log" "${gh_envs[@]}" "$tools/hnmo/mirror-macos-release.sh" "${GH_OUT_TAG:-$build_tag}" "${GH_OUT_SHA:-$build_sha}" "$dir/HNMO-macos.zip" hnmo-latest "$GH_OUT_DIGEST" 2>&1)"; MIRROR_RC=$?
  GH_UPLOADS="$(wc -l < "$dir/gh-uploads.log" 2>/dev/null | tr -d '[:space:]' || echo 0)"
  GH_UPLOAD_LINE="$(cat "$dir/gh-uploads.log" 2>/dev/null || true)"
}

MAN_V1='{"schemaVersion":1,"build":"build-1"}'
MAN_V2='{"schemaVersion":1,"build":"build-2"}'
WRONG_DIGEST='aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa'
MAC_SHA_CASE='aBcDeF1234567890aBcDeF1234567890aBcDeF12'

# 1. Hub exit 10 (superseded): hub_accepted=false, mirror never uploads
run_macos_hub_mirror super '[{"status":409,"body":{"error":"superseded"}}]' 1.0.8 "$MAC_SHA_OLD" "$MAN_V1" -- "FAKE_GH_REF_SHA=$MAC_SHA_OLD"
check "macos hub 10 (superseded): hub step exits 0" "$HUB_RC" 0
check "macos hub 10 (superseded): hub_accepted=false" "$GH_OUT_ACCEPTED:$GH_OUT_TAG:$GH_OUT_SHA:$GH_OUT_DIGEST" "false:::"
check "macos hub 10 (superseded): mirror exits 0 without upload" "$MIRROR_RC:$GH_UPLOADS" "0:0"

# 2. Hub exit 11 (held / rollback): hub_accepted=false, mirror never uploads
run_macos_hub_mirror held '[{"status":409,"body":{"error":"held"}}]' 1.0.8 "$MAC_SHA_OLD" "$MAN_V1" -- "FAKE_GH_REF_SHA=$MAC_SHA_OLD"
check "macos hub 11 (held): hub step exits 0" "$HUB_RC" 0
check "macos hub 11 (held): hub_accepted=false" "$GH_OUT_ACCEPTED:$GH_OUT_TAG:$GH_OUT_SHA:$GH_OUT_DIGEST" "false:::"
check "macos hub 11 (held): mirror exits 0 without upload" "$MIRROR_RC:$GH_UPLOADS" "0:0"

# 3. Hub exit 13 (403 refused): hub step fails (13), hub_accepted=false, mirror never uploads
run_macos_hub_mirror refused '[{"status":403,"body":{"error":"refused"}}]' 1.0.8 "$MAC_SHA_OLD" "$MAN_V1" -- "FAKE_GH_REF_SHA=$MAC_SHA_OLD"
check "macos hub 13 (refused): hub step exits 13" "$HUB_RC" 13
check "macos hub 13 (refused): hub_accepted=false" "$GH_OUT_ACCEPTED:$GH_OUT_TAG:$GH_OUT_SHA:$GH_OUT_DIGEST" "false:::"
check "macos hub 13 (refused): mirror refuses upload even if called" "$MIRROR_RC:$GH_UPLOADS" "0:0"

# 4. Hub unconfigured (missing secret): hub_accepted=false, mirror never uploads
run_macos_hub_mirror unconfigured '[{"status":200,"body":{"ok":true,"tag":"1.0.8","changed":true,"macosManifestSha256":"__DIGEST__","commitSha":"__COMMIT_SHA__"}}]' 1.0.8 "$MAC_SHA_OLD" "$MAN_V1" "RELEASE_PUBLISH_KEY=" -- "FAKE_GH_REF_SHA=$MAC_SHA_OLD"
check "macos hub unconfigured: hub step exits 0" "$HUB_RC" 0
check "macos hub unconfigured: hub_accepted=false" "$GH_OUT_ACCEPTED" "false"
check "macos hub unconfigured: mirror refuses upload" "$MIRROR_RC:$GH_UPLOADS" "0:0"

# 5. Missing/unreadable manifest-macos.json fails closed (exit 2, hub_accepted=false, nothing uploaded)
run_macos_hub_mirror missing_manifest '[{"status":200,"body":{"ok":true,"tag":"1.0.8","changed":true}}]' 1.0.8 "$MAC_SHA_OLD" "@path:$tmp/does-not-exist-manifest.json" -- "FAKE_GH_REF_SHA=$MAC_SHA_OLD"
check "macos missing manifest: hub fails (2) with hub_accepted=false" "$HUB_RC:$GH_OUT_ACCEPTED:$GH_UPLOADS" "2:false:0"

# 6. Hub HTTP 200 missing macosManifestSha256 fails closed (exit 15, hub_accepted=false, nothing uploaded)
run_macos_hub_mirror missing_digest '[{"status":200,"body":{"ok":true,"tag":"1.0.8","changed":true,"commitSha":"__COMMIT_SHA__"}}]' 1.0.8 "$MAC_SHA_OLD" "$MAN_V1" -- "FAKE_GH_REF_SHA=$MAC_SHA_OLD"
check "macos hub 200 missing macosManifestSha256: fails (15) with hub_accepted=false" "$HUB_RC:$GH_OUT_ACCEPTED:$GH_UPLOADS" "15:false:0"

# 7. Hub HTTP 200 with mismatched macosManifestSha256 fails closed (exit 15, hub_accepted=false, nothing uploaded)
run_macos_hub_mirror wrong_digest '[{"status":200,"body":{"ok":true,"tag":"1.0.8","changed":true,"macosManifestSha256":"'"$WRONG_DIGEST"'","commitSha":"__COMMIT_SHA__"}}]' 1.0.8 "$MAC_SHA_OLD" "$MAN_V1" -- "FAKE_GH_REF_SHA=$MAC_SHA_OLD"
check "macos hub 200 wrong macosManifestSha256: fails (15) with hub_accepted=false" "$HUB_RC:$GH_OUT_ACCEPTED:$GH_UPLOADS" "15:false:0"

# 7b. Hub HTTP 200 digest matches, BUT commitSha is missing -> fails closed (exit 15, hub_accepted=false, nothing uploaded)
run_macos_hub_mirror missing_commit '[{"status":200,"body":{"ok":true,"tag":"1.0.8","changed":true,"macosManifestSha256":"__DIGEST__"}}]' 1.0.8 "$MAC_SHA_OLD" "$MAN_V1" -- "FAKE_GH_REF_SHA=$MAC_SHA_OLD"
check "macos hub 200 missing commitSha: fails (15) with hub_accepted=false" "$HUB_RC:$GH_OUT_ACCEPTED:$GH_OUT_TAG:$GH_OUT_SHA:$GH_UPLOADS" "15:false:::0"

# 7c. Hub HTTP 200 digest matches, BUT commitSha is empty -> fails closed (exit 15, hub_accepted=false, nothing uploaded)
run_macos_hub_mirror empty_commit '[{"status":200,"body":{"ok":true,"tag":"1.0.8","changed":true,"macosManifestSha256":"__DIGEST__","commitSha":""}}]' 1.0.8 "$MAC_SHA_OLD" "$MAN_V1" -- "FAKE_GH_REF_SHA=$MAC_SHA_OLD"
check "macos hub 200 empty commitSha: fails (15) with hub_accepted=false" "$HUB_RC:$GH_OUT_ACCEPTED:$GH_OUT_TAG:$GH_OUT_SHA:$GH_UPLOADS" "15:false:::0"

# 7d. Hub HTTP 200 digest matches, BUT commitSha mismatches sent SHA -> fails closed (exit 15, hub_accepted=false, nothing uploaded)
run_macos_hub_mirror wrong_commit '[{"status":200,"body":{"ok":true,"tag":"1.0.8","changed":false,"macosManifestSha256":"__DIGEST__","commitSha":"'"$MAC_SHA_NEW"'"}}]' 1.0.8 "$MAC_SHA_OLD" "$MAN_V1" -- "FAKE_GH_REF_SHA=$MAC_SHA_OLD"
check "macos hub 200 mismatched commitSha: fails (15) with hub_accepted=false" "$HUB_RC:$GH_OUT_ACCEPTED:$GH_OUT_TAG:$GH_OUT_SHA:$GH_UPLOADS" "15:false:::0"

# 8. Hub HTTP 200 with mismatching tag: fails closed, hub_accepted=false, mirror never uploads
run_macos_hub_mirror wrongtag '[{"status":200,"body":{"ok":true,"tag":"1.0.9","changed":true,"macosManifestSha256":"__DIGEST__","commitSha":"__COMMIT_SHA__"}}]' 1.0.8 "$MAC_SHA_OLD" "$MAN_V1" -- "FAKE_GH_REF_SHA=$MAC_SHA_OLD"
check "macos hub wrong tag on 200: fails (15) with hub_accepted=false" "$HUB_RC:$GH_OUT_ACCEPTED:$GH_UPLOADS" "15:false:0"

# 9. Two builds of same version (1.0.8): build #1 accepted, build #2 (different manifest) gets 409 manifest-mismatch -> fails clearly (12), nothing uploaded
run_macos_hub_mirror build1 '[{"status":200,"body":{"ok":true,"tag":"1.0.8","changed":true,"macosManifestSha256":"__DIGEST__","commitSha":"__COMMIT_SHA__"}}]' 1.0.8 "$MAC_SHA_OLD" "$MAN_V1" -- "FAKE_GH_REF_SHA=$MAC_SHA_OLD"
check "macos build 1 accepted: hub_accepted=true and bound digest recorded" "$HUB_RC:$GH_OUT_ACCEPTED:$GH_OUT_TAG:$GH_OUT_SHA" "0:true:1.0.8:$MAC_SHA_OLD"
check "macos build 1 accepted: exact manifest digest echoed" "$GH_OUT_DIGEST" "$LOCAL_DIGEST"
check "macos build 1 accepted: request signed with macosManifestSha256 and commitSha" "$(python3 -c 'import json,sys; r=json.loads(sys.argv[1]); print(r["good"], r["macosManifestSha256"]==sys.argv[2], r["commitSha"]==sys.argv[3])' "$HUB_REQ_LINE" "$LOCAL_DIGEST" "$MAC_SHA_OLD")" "True True True"
check "macos build 1 accepted: gh release upload called once" "$MIRROR_RC:$GH_UPLOADS" "0:1"
contains "macos build 1 accepted: uses --clobber on hnmo-latest" "$GH_UPLOAD_LINE" "^release upload hnmo-latest .*HNMO-macos\.zip --clobber$"
lacks "macos build 1: key is not printed" "$HUB_OUT" "$KEY"
lacks "macos build 1: add-mask not emitted outside GitHub Actions" "$HUB_OUT" "::add-mask::"
lacks "macos build 1: hub url not leaked" "$HUB_OUT" "127.0.0.1"

run_macos_hub_mirror build2_mismatch '[{"status":409,"body":{"error":"not-uploaded","reason":"manifest-mismatch"}}]' 1.0.8 "$MAC_SHA_NEW" "$MAN_V2" -- "FAKE_GH_REF_SHA=$MAC_SHA_NEW"
check "macos build 2 same version conflict (manifest-mismatch): fails clearly (12)" "$HUB_RC:$GH_OUT_ACCEPTED" "12:false"
contains "macos build 2 mismatch: reason shown" "$HUB_OUT" "reason=manifest-mismatch"
check "macos build 2 mismatch: mirror never uploads" "$MIRROR_RC:$GH_UPLOADS" "0:0"

# 10. Same build re-run (changed=false + matching macosManifestSha256 + matching commitSha) and matching tag ref -> accepted & uploaded once
run_macos_hub_mirror rerun_same '[{"status":200,"body":{"ok":true,"tag":"1.0.8","changed":false,"macosManifestSha256":"__DIGEST__","commitSha":"__COMMIT_SHA__"}}]' 1.0.8 "$MAC_SHA_OLD" "$MAN_V1" -- "FAKE_GH_REF_SHA=$MAC_SHA_OLD"
check "macos same build rerun (changed=false + matching digest + matching commitSha): hub_accepted=true and uploads once" "$HUB_RC:$GH_OUT_ACCEPTED:$MIRROR_RC:$GH_UPLOADS" "0:true:0:1"

# 10b. Case-insensitive commitSha and digest normalization: uppercase echoed commitSha matches lowercased request
MAC_SHA_CASE_UPPER="$(printf '%s' "$MAC_SHA_CASE" | tr '[:lower:]' '[:upper:]')"
run_macos_hub_mirror case_sha '[{"status":200,"body":{"ok":true,"tag":"1.0.8","changed":false,"macosManifestSha256":"__DIGEST__","commitSha":"'"$MAC_SHA_CASE_UPPER"'"}}]' 1.0.8 "$MAC_SHA_CASE" "$MAN_V1" -- "FAKE_GH_REF_SHA=$MAC_SHA_CASE"
check "macos case-insensitive commitSha: hub_accepted=true and uploads once" "$HUB_RC:$GH_OUT_ACCEPTED:$MIRROR_RC:$GH_UPLOADS" "0:true:0:1"

# 11. Hub accepted 1.0.8, BUT hnmo-latest release tagName already has newer version 1.0.9 -> NEVER calls gh release upload
run_macos_hub_mirror mirror_newer_tag '[{"status":200,"body":{"ok":true,"tag":"1.0.8","changed":true,"macosManifestSha256":"__DIGEST__","commitSha":"__COMMIT_SHA__"}}]' 1.0.8 "$MAC_SHA_OLD" "$MAN_V1" -- "FAKE_GH_TAG_NAME=1.0.9" "FAKE_GH_REF_SHA=$MAC_SHA_NEW"
check "macos mirror newer tagName (1.0.9 > 1.0.8): upload skipped" "$HUB_RC:$GH_OUT_ACCEPTED:$MIRROR_RC:$GH_UPLOADS" "0:true:0:0"
contains "macos mirror newer tagName: warning mentions 1.0.9" "$MIRROR_OUT" "1\.0\.9"

# 12. Hub accepted 1.0.8, BUT hnmo-latest release title already names newer version 1.0.9 -> NEVER calls gh release upload
run_macos_hub_mirror mirror_newer_name '[{"status":200,"body":{"ok":true,"tag":"1.0.8","changed":true,"macosManifestSha256":"__DIGEST__","commitSha":"__COMMIT_SHA__"}}]' 1.0.8 "$MAC_SHA_OLD" "$MAN_V1" -- "FAKE_GH_RELEASE_NAME=HNMO v1.0.9" "FAKE_GH_REF_SHA=$MAC_SHA_OLD"
check "macos mirror newer release name (v1.0.9 > 1.0.8): upload skipped" "$MIRROR_RC:$GH_UPLOADS" "0:0"

# 13. Hub accepted 1.0.8 at MAC_SHA_OLD, refs/tags/hnmo-latest points to MAC_SHA_NEW (ahead, VERSION 1.0.9) -> NEVER uploads
run_macos_hub_mirror mirror_ahead_ver '[{"status":200,"body":{"ok":true,"tag":"1.0.8","changed":true,"macosManifestSha256":"__DIGEST__","commitSha":"__COMMIT_SHA__"}}]' 1.0.8 "$MAC_SHA_OLD" "$MAN_V1" -- "FAKE_GH_REF_SHA=$MAC_SHA_NEW" "FAKE_GH_COMMIT_VERSION=1.0.9" "FAKE_GH_COMPARE_STATUS=ahead"
check "macos mirror newer commit+VERSION (1.0.9): upload skipped" "$MIRROR_RC:$GH_UPLOADS" "0:0"

# 14. Hub accepted 1.0.8 at MAC_SHA_OLD, refs/tags/hnmo-latest points to MAC_SHA_NEW (ahead, same 1.0.8) -> NEVER uploads
run_macos_hub_mirror mirror_ahead_sha '[{"status":200,"body":{"ok":true,"tag":"1.0.8","changed":true,"macosManifestSha256":"__DIGEST__","commitSha":"__COMMIT_SHA__"}}]' 1.0.8 "$MAC_SHA_OLD" "$MAN_V1" -- "FAKE_GH_REF_SHA=$MAC_SHA_NEW" "FAKE_GH_COMMIT_VERSION=1.0.8" "FAKE_GH_COMPARE_STATUS=ahead"
check "macos mirror ahead commit SHA: upload skipped" "$MIRROR_RC:$GH_UPLOADS" "0:0"

# 15. Hub accepted 1.0.8, refs/tags/hnmo-latest points to diverged commit -> NEVER uploads
run_macos_hub_mirror mirror_diverged '[{"status":200,"body":{"ok":true,"tag":"1.0.8","changed":true,"macosManifestSha256":"__DIGEST__","commitSha":"__COMMIT_SHA__"}}]' 1.0.8 "$MAC_SHA_OLD" "$MAN_V1" -- "FAKE_GH_REF_SHA=$MAC_SHA_DIV" "FAKE_GH_COMPARE_STATUS=diverged"
check "macos mirror diverged commit SHA: upload skipped" "$MIRROR_RC:$GH_UPLOADS" "0:0"

# 16. Hub accepted 1.0.8 at MAC_SHA_NEW, refs/tags/hnmo-latest points to older ancestor MAC_SHA_OLD (behind) -> NEVER uploads (ref must equal accepted SHA)
run_macos_hub_mirror mirror_behind '[{"status":200,"body":{"ok":true,"tag":"1.0.8","changed":true,"macosManifestSha256":"__DIGEST__","commitSha":"__COMMIT_SHA__"}}]' 1.0.8 "$MAC_SHA_NEW" "$MAN_V1" -- "FAKE_GH_REF_SHA=$MAC_SHA_OLD" "FAKE_GH_COMMIT_VERSION=1.0.7" "FAKE_GH_COMPARE_STATUS=behind"
check "macos mirror behind older commit (ref != accepted SHA): upload skipped" "$HUB_RC:$GH_OUT_ACCEPTED:$MIRROR_RC:$GH_UPLOADS" "0:true:0:0"

# 17. Hub accepted 1.0.8, gh release view returns API error -> fails closed without upload
run_macos_hub_mirror mirror_api_err '[{"status":200,"body":{"ok":true,"tag":"1.0.8","changed":true,"macosManifestSha256":"__DIGEST__","commitSha":"__COMMIT_SHA__"}}]' 1.0.8 "$MAC_SHA_OLD" "$MAN_V1" -- "FAKE_GH_VIEW_RC=1" "FAKE_GH_VIEW_ERR=HTTP 502: Bad Gateway"
check "macos mirror inspection error: fails closed (1) without upload" "$MIRROR_RC:$GH_UPLOADS" "1:0"

# 18. Hub accepted 1.0.8, hnmo-latest does not exist yet (404) -> warning exit 0 without upload
run_macos_hub_mirror mirror_missing '[{"status":200,"body":{"ok":true,"tag":"1.0.8","changed":true,"macosManifestSha256":"__DIGEST__","commitSha":"__COMMIT_SHA__"}}]' 1.0.8 "$MAC_SHA_OLD" "$MAN_V1" -- "FAKE_GH_VIEW_RC=1" "FAKE_GH_VIEW_ERR=release not found"
check "macos mirror missing release (404): skips cleanly without upload" "$MIRROR_RC:$GH_UPLOADS" "0:0"

# 19. mirror-macos-release.sh asserts accepted_manifest_sha256: missing/malformed/mismatched-zip must fail closed without upload
zdir="$tmp/mac-zip-assert"; mkdir -p "$zdir/folder"
printf '%s' "$MAN_V1" > "$zdir/folder/manifest.json"
printf 'sig-bytes-v1' > "$zdir/folder/manifest.json.sig"
GOOD_DIGEST="$(python3 -c 'import hashlib,sys; print(hashlib.sha256(open(sys.argv[1],"rb").read()).hexdigest().lower())' "$zdir/folder/manifest.json" | tr -d '\r\n')"
make_macos_zip "$zdir/good.zip" "$MAN_V1" "sig-bytes-v1"
make_macos_zip "$zdir/bad-man.zip" "$MAN_V2" "sig-bytes-v1"
make_macos_zip "$zdir/bad-sig.zip" "$MAN_V1" "tampered-sig"
make_macos_zip "$zdir/no-sig.zip" "$MAN_V1" "__OMIT__"
python3 -c 'import sys,zipfile; zf=zipfile.ZipFile(sys.argv[1],"w"); zf.writestr("unrelated.txt",b"x"); zf.close()' "$zdir/not-macos.zip"

run_mirror_direct() { # <name> <zip_path> <manifest_sha_arg> <manifest_sha_env>
  local name="$1" zp="$2" m_arg="$3" m_env="$4"
  local d="$tmp/mirror-dir-$name"; mkdir -p "$d"
  : > "$d/gh-calls.log"; : > "$d/gh-uploads.log"
  OUT="$(env PATH="$tmp/gh-bin:$PATH" GITHUB_REPOSITORY="owner/hnmo" HUB_ACCEPTED=true ACCEPTED_MANIFEST_SHA256="$m_env" FAKE_GH_CALLS_LOG="$d/gh-calls.log" FAKE_GH_UPLOADS_LOG="$d/gh-uploads.log" FAKE_GH_REF_SHA="$MAC_SHA_OLD" \
    "$tools/hnmo/mirror-macos-release.sh" 1.0.8 "$MAC_SHA_OLD" "$zp" hnmo-latest "$m_arg" 2>&1)"; RC=$?
  UPLOADS="$(wc -l < "$d/gh-uploads.log" 2>/dev/null | tr -d '[:space:]' || echo 0)"
}
run_mirror_direct missing_sha "$zdir/good.zip" "" ""
check "mirror missing accepted_manifest_sha256: fails closed (2) without upload" "$RC:$UPLOADS" "2:0"
run_mirror_direct bad_sha "$zdir/good.zip" "not-a-hex-digest" ""
check "mirror malformed accepted_manifest_sha256: fails closed (2) without upload" "$RC:$UPLOADS" "2:0"
run_mirror_direct swapped_zip "$zdir/bad-man.zip" "$GOOD_DIGEST" "$GOOD_DIGEST"
check "mirror swapped zip manifest digest != accepted_manifest_sha256: fails closed without upload" "$((RC != 0)):$UPLOADS" "1:0"

# 20. verify-macos-zip.py (hnmo-package.yml unpack step byte check + digest assertion)
echo "== verify-macos-zip.py"
OUT="$(python3 "$tools/hnmo/verify-macos-zip.py" --zip "$zdir/good.zip" --folder "$zdir/folder" 2>&1)"; RC=$?
check "verify-macos-zip byte check matches folder manifest and sig: exit 0" "$RC" 0
OUT="$(python3 "$tools/hnmo/verify-macos-zip.py" --zip "$zdir/bad-man.zip" --folder "$zdir/folder" 2>&1)"; RC=$?
check "verify-macos-zip changed manifest bytes: fails non-zero" "$((RC != 0))" 1
OUT="$(python3 "$tools/hnmo/verify-macos-zip.py" --zip "$zdir/bad-sig.zip" --folder "$zdir/folder" 2>&1)"; RC=$?
check "verify-macos-zip changed signature bytes: fails non-zero" "$((RC != 0))" 1
OUT="$(python3 "$tools/hnmo/verify-macos-zip.py" --zip "$zdir/no-sig.zip" --folder "$zdir/folder" 2>&1)"; RC=$?
check "verify-macos-zip missing manifest.json.sig: fails non-zero" "$((RC != 0))" 1
OUT="$(python3 "$tools/hnmo/verify-macos-zip.py" --zip "$zdir/not-macos.zip" --folder "$zdir/folder" 2>&1)"; RC=$?
check "verify-macos-zip missing inner HNMO.zip: fails non-zero" "$((RC != 0))" 1
OUT="$(python3 "$tools/hnmo/verify-macos-zip.py" --zip "$zdir/good.zip" --manifest-sha256 "$GOOD_DIGEST" 2>&1)"; RC=$?
check "verify-macos-zip digest match: exit 0" "$RC" 0
OUT="$(python3 "$tools/hnmo/verify-macos-zip.py" --zip "$zdir/bad-man.zip" --manifest-sha256 "$GOOD_DIGEST" 2>&1)"; RC=$?
check "verify-macos-zip digest mismatch: fails non-zero" "$((RC != 0))" 1

echo "== publish-latest.sh OIDC"
python3 "$tmp/fake-oidc.py" "$tmp/oidc.port" & oidc_pid=$!
for _ in $(seq 1 50); do [ -s "$tmp/oidc.port" ] && break; sleep 0.1; done
OIDC_URL="http://127.0.0.1:$(cat "$tmp/oidc.port")/token"

run_publish oidc_ok '[{"status":200,"body":{"ok":true,"tag":"1.0.2","changed":true}}]' RELEASE_PUBLISH_KEY="" ACTIONS_ID_TOKEN_REQUEST_URL="$OIDC_URL" ACTIONS_ID_TOKEN_REQUEST_TOKEN="req-tok-1" OIDC_AUDIENCE="https://hnmo.au"
check "oidc without key: exit 0" "$RC" 0; check "oidc without key: one request" "$REQUESTS" 1
check "oidc without key: Bearer JWT sent, no timestamp/signature, aud=https://hnmo.au" "$(python3 -c 'import json,sys; r=json.loads(open(sys.argv[1]).readline()); print(r["authMode"], r["good"], not r["hasTimestamp"], not r["hasSignature"], r["aud"])' "$LOG")" "oidc True True True https://hnmo.au"
lacks "oidc without key: request token never printed" "$OUT" "req-tok-1"
lacks "oidc without key: jwt signature never printed" "$OUT" "fakesig"

run_publish oidc_retry '[{"status":503,"body":{"error":"busy"},"headers":{"Retry-After":"0"}},{"status":200,"body":{"ok":true,"tag":"1.0.2","changed":true}}]' RELEASE_PUBLISH_KEY="" ACTIONS_ID_TOKEN_REQUEST_URL="$OIDC_URL" ACTIONS_ID_TOKEN_REQUEST_TOKEN="req-tok-2"
check "oidc retry: exit 0" "$RC" 0; check "oidc retry: two requests" "$REQUESTS" 2
check "oidc retry: fresh single-use jti per attempt (no replay)" "$(python3 -c 'import json,sys; rows=[json.loads(l) for l in open(sys.argv[1])]; print(len({r["jti"] for r in rows})==2 and not any(r["replay"] for r in rows) and all(r["good"] and r["authMode"]=="oidc" for r in rows))' "$LOG")" True

run_publish oidc_fallback '[{"status":200,"body":{"ok":true,"tag":"1.0.2","changed":true}}]' ACTIONS_ID_TOKEN_REQUEST_URL="http://127.0.0.1:9/token" ACTIONS_ID_TOKEN_REQUEST_TOKEN="req-tok-3"
check "oidc issuer unavailable with RELEASE_PUBLISH_KEY fallback: exit 0" "$RC" 0
check "oidc issuer unavailable falls back to hmac" "$(python3 -c 'import json,sys; r=json.loads(open(sys.argv[1]).readline()); print(r["authMode"], r["good"])' "$LOG")" "hmac True"

run_publish oidc_nofallback '[{"status":200,"body":{"ok":true,"tag":"1.0.2","changed":true}}]' RELEASE_PUBLISH_KEY="" ACTIONS_ID_TOKEN_REQUEST_URL="http://127.0.0.1:9/token" ACTIONS_ID_TOKEN_REQUEST_TOKEN="req-tok-4" PUBLISH_ATTEMPTS=1
check "oidc issuer unavailable without fallback key: exit 13" "$RC" 13

run_macos_hub_mirror oidc_macos '[{"status":200,"body":{"ok":true,"tag":"1.0.8","changed":true,"macosManifestSha256":"__DIGEST__","commitSha":"__COMMIT_SHA__"}}]' 1.0.8 "$MAC_SHA_OLD" "$MAN_V1" "RELEASE_PUBLISH_KEY=" "ACTIONS_ID_TOKEN_REQUEST_URL=$OIDC_URL" "ACTIONS_ID_TOKEN_REQUEST_TOKEN=req-tok-mac" "OIDC_AUDIENCE=https://hnmo.au" -- "FAKE_GH_REF_SHA=$MAC_SHA_OLD"
check "macos oidc without key: hub_accepted=true and uploads once" "$HUB_RC:$GH_OUT_ACCEPTED:$MIRROR_RC:$GH_UPLOADS" "0:true:0:1"
check "macos oidc without key: Bearer JWT sent without timestamp/signature" "$(python3 -c 'import json,sys; r=json.loads(sys.argv[1]); print(r["authMode"], r["good"], not r["hasTimestamp"], not r["hasSignature"], r["aud"], r["macosManifestSha256"]==sys.argv[2], r["commitSha"]==sys.argv[3])' "$HUB_REQ_LINE" "$LOCAL_DIGEST" "$MAC_SHA_OLD")" "oidc True True True https://hnmo.au True True"
lacks "macos oidc without key: request token never printed" "$HUB_OUT" "req-tok-mac"
lacks "macos oidc without key: jwt signature never printed" "$HUB_OUT" "fakesig"
lacks "macos oidc without key: add-mask not emitted outside GitHub Actions" "$HUB_OUT" "::add-mask::"
lacks "macos oidc without key: hub url not leaked" "$HUB_OUT" "127.0.0.1"

run_publish oidc_403_fallback '[{"status":403,"body":{"error":"forbidden"}},{"status":200,"body":{"ok":true,"tag":"1.0.2","changed":true}}]' ACTIONS_ID_TOKEN_REQUEST_URL="$OIDC_URL" ACTIONS_ID_TOKEN_REQUEST_TOKEN="req-tok-403" PUBLISH_ATTEMPTS=1
check "oidc 403 with key: falls back to hmac and exits 0" "$RC:$REQUESTS" "0:2"
contains "oidc 403 fallback logs warning" "$OUT" "::warning::The hub refused GitHub OIDC"
check "oidc 403 fallback: first oidc then hmac" "$(python3 -c 'import json,sys; rows=[json.loads(l) for l in open(sys.argv[1])]; print([(r["authMode"], r["good"]) for r in rows])' "$LOG")" "[('oidc', True), ('hmac', True)]"

run_publish oidc_401_fallback '[{"status":401,"body":{"error":"unauthorized"}},{"status":200,"body":{"ok":true,"tag":"1.0.2","changed":true}}]' ACTIONS_ID_TOKEN_REQUEST_URL="$OIDC_URL" ACTIONS_ID_TOKEN_REQUEST_TOKEN="req-tok-401" PUBLISH_ATTEMPTS=1
check "oidc 401 with key: falls back to hmac and exits 0" "$RC:$REQUESTS" "0:2"
check "oidc 401 fallback: first oidc then hmac" "$(python3 -c 'import json,sys; rows=[json.loads(l) for l in open(sys.argv[1])]; print([(r["authMode"], r["good"]) for r in rows])' "$LOG")" "[('oidc', True), ('hmac', True)]"

run_publish oidc_403_nokey '[{"status":403,"body":{"error":"forbidden"}}]' RELEASE_PUBLISH_KEY="" ACTIONS_ID_TOKEN_REQUEST_URL="$OIDC_URL" ACTIONS_ID_TOKEN_REQUEST_TOKEN="req-tok-403-nk"
check "oidc 403 without key (negative control): exits 13 without retry" "$RC:$REQUESTS" "13:1"

run_macos_hub_mirror oidc_macos_403_fallback '[{"status":403,"body":{"error":"forbidden"}},{"status":200,"body":{"ok":true,"tag":"1.0.8","changed":true,"macosManifestSha256":"__DIGEST__","commitSha":"__COMMIT_SHA__"}}]' 1.0.8 "$MAC_SHA_OLD" "$MAN_V1" "ACTIONS_ID_TOKEN_REQUEST_URL=$OIDC_URL" "ACTIONS_ID_TOKEN_REQUEST_TOKEN=req-tok-mac-403" "PUBLISH_ATTEMPTS=1" -- "FAKE_GH_REF_SHA=$MAC_SHA_OLD"
check "macos oidc 403 fallback (workflow_dispatch): hub_accepted=true and uploads once" "$HUB_RC:$GH_OUT_ACCEPTED:$MIRROR_RC:$GH_UPLOADS" "0:true:0:1"
check "macos oidc 403 fallback: first oidc then hmac" "$(python3 -c 'import json,sys; rows=[json.loads(l) for l in sys.argv[1].splitlines() if l.strip()]; print([(r["authMode"], r["good"], r["macosManifestSha256"]==sys.argv[2], r["commitSha"]==sys.argv[3]) for r in rows])' "$HUB_REQ_LINE" "$LOCAL_DIGEST" "$MAC_SHA_OLD")" "[('oidc', True, True, True), ('hmac', True, True, True)]"

run_publish gha_mask_hmac '[{"status":200,"body":{"ok":true,"tag":"1.0.2","changed":true}}]' GITHUB_ACTIONS=true
check "publish-latest GITHUB_ACTIONS=true hmac: exit 0" "$RC" 0
contains "publish-latest GITHUB_ACTIONS=true hmac: masks key" "$OUT" "::add-mask::$KEY"

run_publish gha_mask_oidc '[{"status":200,"body":{"ok":true,"tag":"1.0.2","changed":true}}]' GITHUB_ACTIONS=true RELEASE_PUBLISH_KEY="" ACTIONS_ID_TOKEN_REQUEST_URL="$OIDC_URL" ACTIONS_ID_TOKEN_REQUEST_TOKEN="req-tok-gha" OIDC_AUDIENCE="https://hnmo.au"
check "publish-latest GITHUB_ACTIONS=true oidc: exit 0" "$RC" 0
contains "publish-latest GITHUB_ACTIONS=true oidc: masks request token" "$OUT" "::add-mask::req-tok-gha"
contains "publish-latest GITHUB_ACTIONS=true oidc: masks oidc jwt" "$OUT" "::add-mask::eyJ"

run_macos_hub_mirror gha_mask_macos '[{"status":200,"body":{"ok":true,"tag":"1.0.8","changed":true,"macosManifestSha256":"__DIGEST__","commitSha":"__COMMIT_SHA__"}}]' 1.0.8 "$MAC_SHA_OLD" "$MAN_V1" "GITHUB_ACTIONS=true" "ACTIONS_ID_TOKEN_REQUEST_URL=$OIDC_URL" "ACTIONS_ID_TOKEN_REQUEST_TOKEN=req-tok-mac-gha" "OIDC_AUDIENCE=https://hnmo.au" -- "FAKE_GH_REF_SHA=$MAC_SHA_OLD"
check "publish-latest-macos GITHUB_ACTIONS=true: hub_accepted=true" "$HUB_RC:$GH_OUT_ACCEPTED" "0:true"
contains "publish-latest-macos GITHUB_ACTIONS=true: masks publish key" "$HUB_OUT" "::add-mask::$KEY"
contains "publish-latest-macos GITHUB_ACTIONS=true: masks request token" "$HUB_OUT" "::add-mask::req-tok-mac-gha"
contains "publish-latest-macos GITHUB_ACTIONS=true: masks hub url" "$HUB_OUT" "::add-mask::http://127.0.0.1:"

kill "$oidc_pid" 2>/dev/null; wait "$oidc_pid" 2>/dev/null || true

# ---------------------------------------------------------------- macOS Track 1 fixes (install lock, AppleLanguages, escaping, stop-hnmo, packaging)
echo "== macOS Track 1 host fixes"

# A) AppleLanguages=vi-VN when LANG/LC_ALL/LC_MESSAGES are unset (Finder launch)
printf '#!/usr/bin/env bash\nprintf "(\\n    \\"vi-VN\\",\\n    \\"en-AU\\"\\n)\\n"\n' > "$tmp/fake-defaults-vi"; chmod +x "$tmp/fake-defaults-vi"
al_dir="$tmp/apple-lang-dir"; fake_folder "$al_dir" 'echo "HNMO: settings read"; sleep 300'
printf 'al-tok\n' > "$al_dir/save/host-setup.token"
printf '{"AdminPort": 18098}\n' > "$al_dir/save/hnmo-settings.json"
(cd "$al_dir" && HNMO_GUI=0 HNMO_TOKEN_WAIT_SECONDS=1 ./start-hnmo.sh > /dev/null 2>&1)
if [ "$(uname -s)" = Darwin ]; then
  : > "$tmp/gui-osascript.log"; : > "$tmp/open.log"
  (cd "$al_dir" && env -u LANG -u LC_ALL -u LC_MESSAGES HNMO_GUI=1 HNMO_DEFAULTS_BIN="$tmp/fake-defaults-vi" HNMO_OSASCRIPT="$tmp/gui-osascript" HNMO_OPEN_BIN="$tmp/fake-open" FAKE_OSASCRIPT_CHOICE="Để sau" ./start-hnmo.sh > /dev/null 2>&1)
  contains "macOS Finder AppleLanguages vi-VN selects VI button" "$(cat "$tmp/gui-osascript.log")" "Đăng ký làm chủ server"
  contains "macOS Finder AppleLanguages vi-VN adds dialog timeout" "$(cat "$tmp/gui-osascript.log")" "giving up after 60"
  # macOS fallback notice never tells hosts to run Linux 'hnmo'
  : > "$tmp/notify.log"
  (cd "$al_dir" && env -u LANG -u LC_ALL -u LC_MESSAGES PATH="/bin:/usr/bin" HNMO_GUI=1 HNMO_OSASCRIPT="" HNMO_ZENITY="/nonexistent-zenity" HNMO_KDIALOG="/nonexistent-kdialog" HNMO_NOTIFY_SEND="$tmp/fake-notify" ./start-hnmo.sh > /dev/null 2>&1)
  lacks "macOS fallback notice does not reference hnmo command" "$(cat "$tmp/notify.log")" "run 'hnmo'"
  lacks "macOS fallback notice VI does not reference hnmo command" "$(cat "$tmp/notify.log")" "chạy 'hnmo'"
  # Stale PID sitting inside HNMO folder (same-user sleep) must NOT block restart on macOS
  (cd "$al_dir" && exec sleep 60) & inner_sleep=$!
  echo "$inner_sleep" > "$al_dir/save/hnmo.pid"
  OUT="$(cd "$al_dir" && HNMO_TOKEN_WAIT_SECONDS=1 ./start-hnmo.sh 2>&1)"
  contains "macOS stale sleep PID inside HNMO folder still restarts" "$OUT" "starting in the background"
  kill "$inner_sleep" "$(cat "$al_dir/save/hnmo.pid" 2>/dev/null)" 2>/dev/null || true
fi
kill "$(cat "$al_dir/save/hnmo.pid" 2>/dev/null)" 2>/dev/null || true

# B) escape_applescript_string helper in start-hnmo.sh handles backslash, double quote, and newlines
ESC_OUT="$(bash -c '
  eval "$(sed -n "/^escape_applescript_string()/,/^}/p" "$1")"
  escape_applescript_string "$(printf "%s\n%s" "a\\b \"q\"" "line2")"
' _ "$here/start-hnmo.sh")"
check "escape_applescript_string escapes backslash, quote, and newline" "$ESC_OUT" 'a\\b \"q\" line2'

# C) install-user-folder.sh stale lock recovery vs active concurrent install rejection
inst_base="$tmp/install-lock-test"; mkdir -p "$inst_base/src" "$inst_base/app-home/Library/Application Support"
mkdir -p "$inst_base/src/HNMO"
printf '#!/usr/bin/env bash\nexit 0\n' > "$inst_base/src/HNMO/start-hnmo.sh"; chmod +x "$inst_base/src/HNMO/start-hnmo.sh"
(cd "$inst_base/src" && zip -qr "$inst_base/test.zip" HNMO)
inst_parent="$inst_base/app-home/Library/Application Support"
inst_target="$inst_parent/HNMO"
inst_lock="$inst_parent/.hnmo-install-lock"

# C1) Stale lock with dead PID recovers and installs
mkdir -p "$inst_lock"; echo "999999" > "$inst_lock/pid"
OUT="$("$here/install-user-folder.sh" "$inst_base/test.zip" "$inst_target" 2>&1)"; RC=$?
check "install-user-folder dead PID lock recovers: exit 0" "$RC" 0
check "install-user-folder dead PID lock installed start-hnmo.sh" "$(test -x "$inst_target/start-hnmo.sh" && echo ok || echo missing)" ok
rm -rf "$inst_target"

# C2) Stale lock with reused unrelated PID (sleep) recovers and installs
sleep 60 & sleep_pid=$!
mkdir -p "$inst_lock"; echo "$sleep_pid" > "$inst_lock/pid"
OUT="$("$here/install-user-folder.sh" "$inst_base/test.zip" "$inst_target" 2>&1)"; RC=$?
kill "$sleep_pid" 2>/dev/null || true
check "install-user-folder reused unrelated PID lock recovers: exit 0" "$RC" 0
rm -rf "$inst_target"

# C3) Lock without pid inside grace period is rejected as active
mkdir -p "$inst_lock"
OUT="$(HNMO_INSTALL_LOCK_STALE_SECONDS=60 "$here/install-user-folder.sh" "$inst_base/test.zip" "$inst_target" 2>&1)"; RC=$?
check "install-user-folder fresh pidless lock rejected: exit 1" "$RC" 1
contains "install-user-folder fresh pidless lock message" "$OUT" "already being installed"

# C4) Lock without pid past grace period recovers and installs
OUT="$(HNMO_INSTALL_LOCK_STALE_SECONDS=0 "$here/install-user-folder.sh" "$inst_base/test.zip" "$inst_target" 2>&1)"; RC=$?
check "install-user-folder expired pidless lock recovers: exit 0" "$RC" 0
rm -rf "$inst_target"

# C5) Existing partial target directory without executable start-hnmo.sh names target
mkdir -p "$inst_target"
OUT="$("$here/install-user-folder.sh" "$inst_base/test.zip" "$inst_target" 2>&1)"; RC=$?
check "install-user-folder existing partial target fails: exit 1" "$RC" 1
contains "install-user-folder existing partial target names path" "$OUT" "$inst_target"
rm -rf "$inst_target"

# C6) Active concurrent install (live process whose args match install-user-folder) is rejected
bash -c 'exec -a "install-user-folder.sh" sleep 60' & active_pid=$!
mkdir -p "$inst_lock"; echo "$active_pid" > "$inst_lock/pid"
OUT="$("$here/install-user-folder.sh" "$inst_base/test.zip" "$inst_target" 2>&1)"; RC=$?
kill "$active_pid" 2>/dev/null || true
rm -rf "$inst_lock"
check "install-user-folder active concurrent PID lock rejected: exit 1" "$RC" 1
contains "install-user-folder active concurrent PID message" "$OUT" "already being installed"

# D) stop-hnmo.sh honors WebPort, ASPNETCORE_URLS, save/primary-season diagnostic, and Vietnamese UTF-8 ownership
stop_vn_dir="$tmp/HNMO Thử Nghiệm Tiếng Việt"
mkdir -p "$stop_vn_dir/save" "$stop_vn_dir/web"
cp "$here/stop-hnmo.sh" "$stop_vn_dir/stop-hnmo.sh"; chmod +x "$stop_vn_dir/stop-hnmo.sh"
printf 's9 18099\n' > "$stop_vn_dir/save/primary-season"
(
  cd "$stop_vn_dir"
  # Spawn an owned dummy HNMO process inside the Vietnamese + spaces folder, then run stop-hnmo.sh under LC_ALL=C.
  bash -c 'exec -a "$1/web/HNMO" sleep 60' _ "$stop_vn_dir" &
  vn_pid=$!
  echo "$vn_pid" > "$stop_vn_dir/save/hnmo.pid"
  sleep 0.2
  OUT="$(LC_ALL=C ASPNETCORE_URLS="http://127.0.0.1:18181" ./stop-hnmo.sh 2>&1)"; RC=$?
  echo "RC=$RC|$OUT" > "$tmp/stop-vn.out"
  kill "$vn_pid" 2>/dev/null || true
)
stop_vn_out="$(cat "$tmp/stop-vn.out")"
contains "stop-hnmo under LC_ALL=C recognizes owned Vietnamese-path process (refuses auto-kill)" "$stop_vn_out" "NOT force-killing"
contains "stop-hnmo diagnostic reports ASPNETCORE_URLS web port and primary-season admin port" "$stop_vn_out" "web port 18181 (admin port 18099"
rm -f "$stop_vn_dir/save/hnmo.pid"
# Explicitly verify read_port and read_admin_port helpers
STOP_PORTS="$(cd "$stop_vn_dir" && HNMO_PORT_OFFSET=3000 bash -c '
  eval "$(sed -n "/^read_port()/,/^}/p" ./stop-hnmo.sh)"
  eval "$(sed -n "/^read_admin_port()/,/^}/p" ./stop-hnmo.sh)"
  printf "web=%s admin=%s\n" "$(ASPNETCORE_URLS=http://127.0.0.1:18081 read_port)" "$(read_admin_port)"
')"
check "stop-hnmo read_port honors ASPNETCORE_URLS and read_admin_port honors primary-season" "$STOP_PORTS" "web=18081 admin=18099"
rm -f "$stop_vn_dir/save/primary-season"
STOP_ADMIN_OFF="$(cd "$stop_vn_dir" && HNMO_PORT_OFFSET=3000 bash -c '
  eval "$(sed -n "/^read_admin_port()/,/^}/p" ./stop-hnmo.sh)"
  read_admin_port
')"
check "stop-hnmo read_admin_port honors HNMO_PORT_OFFSET when primary-season absent" "$STOP_ADMIN_OFF" "11095"

# E) Static contracts on Info.plist, build-postgres.sh, and README.txt
contains "Info.plist declares LSMinimumSystemVersion" "$(cat "$here/Start HNMO.app/Contents/Info.plist")" "LSMinimumSystemVersion"
contains "Info.plist declares CFBundleShortVersionString" "$(cat "$here/Start HNMO.app/Contents/Info.plist")" "CFBundleShortVersionString"
contains "build-postgres.sh exports MACOSX_DEPLOYMENT_TARGET" "$(cat "$here/build-postgres.sh")" "MACOSX_DEPLOYMENT_TARGET"
contains "build-postgres.sh checks otool minos" "$(cat "$here/build-postgres.sh")" "otool -l"
contains "README.txt has Sequoia Open Anyway guidance" "$(cat "$here/README.txt")" "Sequoia"
contains "README.txt names HNMO-linux-x64.deb" "$(cat "$here/README.txt")" "HNMO-linux-x64.deb"
contains "README.txt has both English and Vietnamese" "$(cat "$here/README.txt")" "Tiếng Việt"
contains "package-client.ps1 README has English" "$(cat "$here/package-client.ps1")" "Extract this folder anywhere you can write to"
contains "package-client.ps1 README has Vietnamese" "$(cat "$here/package-client.ps1")" "Giải nén thư mục này vào nơi bạn có quyền ghi"
lacks "README.txt macOS section does not say chủ máy chủ" "$(cat "$here/README.txt")" "chủ máy chủ"
lacks "start-hnmo.sh does not say chủ máy chủ" "$(cat "$here/start-hnmo.sh")" "chủ máy chủ"

echo
echo "$pass passed, $failed failed"
[ "$failed" -eq 0 ]
