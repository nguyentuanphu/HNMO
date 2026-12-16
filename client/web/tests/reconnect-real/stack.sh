#!/usr/bin/env bash
# Isolated real-ticket stack for the reconnect audit: its own PostgreSQL cluster, the Season 6.3, Season 9 and Arena game
# server programs (one process each, shared login ticket store in PostgreSQL) and the web bridge, all on loopback.
#
#   stack.sh boot     start everything (PostgreSQL, three servers, bridge) and seed the API key
#   stack.sh health   check every part; exit 0 only when all answer
#   stack.sh seed     (re)create the test API key and the ticket audit trigger
#   stack.sh stop     stop everything this script started
#   stack.sh status   PIDs
#   stack.sh restart-game <s6|s9|arena>   stop and start one game server program (prints old and new PID)
#
# Run it as root (it starts the programs as $HNMO_RC_USER, because PostgreSQL refuses to run as root) or as that user.
# Needs: dotnet on PATH (DOTNET_ROOT), a built server (server/src/Startup/bin/Release) and bridge.
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO="$(cd "$HERE/../../../.." && pwd)"
[ -f "$HERE/.env" ] && { set -a; . "$HERE/.env"; set +a; }
export HNMO_DEVELOPER_HUB=off
ROOT="${HNMO_RC_ROOT:-/home/hnmo/rc}"
RUSER="${HNMO_RC_USER:-hnmo}"
DBPORT="${HNMO_RC_DB_PORT:-55633}"
DBNAME="${HNMO_RC_DB_NAME:-hnmo}"
ADMIN="${HNMO_RC_ADMIN_PORT:-8095}"
CONNECT="${HNMO_RC_CONNECT_PORT:-44406}"
WEB="${BASE_URL:-http://127.0.0.1:8081}"; WEBPORT="${WEB##*:}"
KEYFILE="${HNMO_RC_API_KEY_FILE:-$ROOT/save/api-key.txt}"
PG=/usr/lib/postgresql/16/bin
SERVER_BIN="${HNMO_RC_SERVER_BIN:-$ROOT-publish}"   # dotnet publish server/src/Startup -c Release -o $ROOT-publish
BRIDGE_DIR="$REPO/client/web/bridge"
DBPW_FILE="$ROOT/save/db-password.txt"

# Preflight: only loopback, only this stack's ports and folder.
case "$WEB" in http://127.0.0.1:*) ;; *) echo "preflight: BASE_URL must be http://127.0.0.1:<port> (got host outside loopback)" >&2; exit 2;; esac
case "${HNMO_RC_API_BASE:-http://127.0.0.1:$ADMIN}" in http://127.0.0.1:*) ;; *) echo "preflight: Portal:ApiBaseUrl must be loopback" >&2; exit 2;; esac
[ "${HNMO_DEVELOPER_HUB}" = off ] || { echo "preflight: HNMO_DEVELOPER_HUB must be off" >&2; exit 2; }
case "$ROOT" in /home/*|/tmp/*) ;; *) echo "preflight: HNMO_RC_ROOT must be outside the repository, under /home or /tmp" >&2; exit 2;; esac
case "$ROOT" in "$REPO"*) echo "preflight: HNMO_RC_ROOT is inside the repository" >&2; exit 2;; esac
[ "$DBPORT" != 55432 ] || { echo "preflight: the folder's PostgreSQL port 55432 is not the test stack's" >&2; exit 2; }

as_user() { if [ "$(id -u)" = 0 ]; then runuser -u "$RUSER" -- env "PATH=$PATH" "DOTNET_ROOT=${DOTNET_ROOT:-}" "$@"; else env "$@"; fi; }
season_admin() { case "$1" in s6) echo $ADMIN;; s9) echo $((ADMIN+1));; arena) echo $((ADMIN+2));; esac; }
season_connect() { case "$1" in s6) echo $CONNECT;; s9) echo $((CONNECT+100));; arena) echo $((CONNECT+200));; esac; }
psqlc() { PGPASSWORD="$(cat "$DBPW_FILE")" "$PG/psql" -h 127.0.0.1 -p "$DBPORT" -U postgres -d "${2:-$DBNAME}" -v ON_ERROR_STOP=1 -qtAc "$1"; }
alive() { [ -f "$1" ] && kill -0 "$(cat "$1")" 2>/dev/null; }

prepare_root() {
  mkdir -p "$ROOT"/{save/logs,pids,pg-sock}; chown -R "$RUSER" "$ROOT" 2>/dev/null || true
  if [ ! -f "$DBPW_FILE" ]; then head -c 18 /dev/urandom | base64 | tr '+/' 'ab' > "$DBPW_FILE"; chmod 600 "$DBPW_FILE"; chown "$RUSER" "$DBPW_FILE" 2>/dev/null || true; fi
  rm -rf "$ROOT/server"; mkdir -p "$ROOT/server"; cp -a "$SERVER_BIN/." "$ROOT/server/"; chown -R "$RUSER" "$ROOT/server" 2>/dev/null || true
  cat > "$ROOT/save/hnmo-settings.json" <<JSON
{ "WebPort": $WEBPORT, "AdminPort": $ADMIN, "ConnectServerPort": $CONNECT, "DatabasePort": $DBPORT,
  "PublicAddress": "127.0.0.1", "WebUrls": "http://127.0.0.1:$WEBPORT", "LauncherEnabled": false,
  "ServerPath": "$ROOT/server", "SavePath": "$ROOT/save", "DatabaseHost": "127.0.0.1", "DatabaseName": "$DBNAME",
  "DatabaseUser": "postgres", "DatabasePassword": "$(cat "$DBPW_FILE")", "SeasonNineEnabled": true, "ArenaEnabled": true,
  "WebRoot": "$REPO/client/web/public", "DataPath": "$REPO/client/src/bin/Data", "VendorPath": "$REPO/client/web/node_modules",
  "RelayAllowedHosts": ["127.0.0.1"], "RelayAllowLoopback": true }
JSON
  chmod 600 "$ROOT/save/hnmo-settings.json"; chown "$RUSER" "$ROOT/save/hnmo-settings.json" 2>/dev/null || true
}

start_pg() {
  if [ ! -d "$ROOT/pg/base" ]; then
    as_user "$PG/initdb" -D "$ROOT/pg" -U postgres --pwfile="$DBPW_FILE" -A scram-sha-256 -E UTF8 --locale=C >/dev/null
  fi
  as_user "$PG/pg_ctl" status -D "$ROOT/pg" >/dev/null 2>&1 || as_user "$PG/pg_ctl" start -D "$ROOT/pg" -l "$ROOT/save/logs/postgres.log" -o "-p $DBPORT -c listen_addresses=127.0.0.1 -c unix_socket_directories=$ROOT/pg-sock -c max_connections=300 -c max_prepared_transactions=64" -w -t 60 >/dev/null
}

start_game() { # season
  local s="$1" a c
  a=$(season_admin "$s"); c=$(season_connect "$s")
  alive "$ROOT/pids/$s.pid" && { echo "$s already running ($(cat "$ROOT/pids/$s.pid"))"; return; }
  local seasonenv=()
  [ "$s" = s6 ] || seasonenv=("HNMO_SEASON=$s")
  ( cd "$ROOT/server" && as_user "ASPNETCORE_URLS=http://127.0.0.1:$a" "DB_ADMIN_PW=$(cat "$DBPW_FILE")" "HNMO_DEVELOPER_HUB=off" \
      "HNMO_SETTINGS_FILE=$ROOT/save/hnmo-settings.json" "${seasonenv[@]}" \
      bash -c 'echo $$ > "$0"; exec dotnet HNMO.Startup.dll -autostart -resolveIP:loopback -deamon >> "$1" 2>&1' "$ROOT/pids/$s.pid" "$ROOT/save/logs/server-$s.log" ) >/dev/null 2>&1 &
  sleep 1
  echo "$s starting, pid $(cat "$ROOT/pids/$s.pid" 2>/dev/null || echo ?), connect $c, admin $a"
}

wait_port() { local n=0; until (echo > "/dev/tcp/127.0.0.1/$1") 2>/dev/null; do n=$((n+1)); [ $n -gt "${2:-240}" ] && { echo "timeout waiting for port $1" >&2; return 1; }; sleep 2; done; }

seed() {
  local key
  if [ ! -s "$KEYFILE" ]; then
    mkdir -p "$(dirname "$KEYFILE")"
    key="omu_$(head -c 32 /dev/urandom | base64 | tr '+/' '-_' | tr -d '=')"
    ( umask 077; printf '%s' "$key" > "$KEYFILE" ); chown "$RUSER" "$KEYFILE" 2>/dev/null || true
  fi
  key="$(cat "$KEYFILE")"
  local hash; hash=$(printf '%s' "$key" | openssl dgst -sha256 -binary | base64)
  psqlc "INSERT INTO admin.\"ApiKey\" (\"Id\",\"Name\",\"KeyHash\",\"KeyPrefix\",\"Roles\",\"AllowedToolGroups\",\"IsDisabled\",\"CreatedAt\") VALUES (gen_random_uuid(),'reconnect-audit','$hash','${key:0:12}','Administrator','',false,now()) ON CONFLICT (\"KeyHash\") DO NOTHING;"
  # Evidence of ticket issue and redeem on the server side: the shared store's rows are written and deleted by the real
  # game and website code; this trigger only logs the hash prefix and whether the row was still valid (no ticket, no name).
  psqlc "CREATE TABLE IF NOT EXISTS public.hnmo_rc_ticket_log (id bigserial PRIMARY KEY, at timestamptz DEFAULT now(), op text, hash8 text, login_name text, valid boolean);
    CREATE OR REPLACE FUNCTION public.hnmo_rc_ticket_trg() RETURNS trigger LANGUAGE plpgsql AS \$f\$ BEGIN
      IF TG_OP='INSERT' THEN INSERT INTO public.hnmo_rc_ticket_log(op,hash8,login_name,valid) VALUES ('issue',left(NEW.hash,8),NEW.login_name,true); RETURN NEW;
      ELSE INSERT INTO public.hnmo_rc_ticket_log(op,hash8,login_name,valid) VALUES ('take',left(OLD.hash,8),OLD.login_name,OLD.expires_at>now()); RETURN OLD; END IF; END \$f\$;
    DROP TRIGGER IF EXISTS hnmo_rc_ticket ON public.hnmo_login_ticket;" || true
  # the ticket table is created by the first issue; install the trigger once it exists
  psqlc "CREATE UNLOGGED TABLE IF NOT EXISTS public.hnmo_login_ticket (hash text PRIMARY KEY, login_name text NOT NULL, expires_at timestamptz NOT NULL);
    DROP TRIGGER IF EXISTS hnmo_rc_ticket ON public.hnmo_login_ticket;
    CREATE TRIGGER hnmo_rc_ticket AFTER INSERT OR DELETE ON public.hnmo_login_ticket FOR EACH ROW EXECUTE FUNCTION public.hnmo_rc_ticket_trg();"
  echo "seeded: API key file $KEYFILE (key not printed), ticket audit trigger installed"
}

start_bridge() {
  alive "$ROOT/pids/bridge.pid" && return
  ( cd "$BRIDGE_DIR" && as_user "HNMO_DEVELOPER_HUB=off" "HNMO_SETTINGS_FILE=$ROOT/save/hnmo-settings.json" "ASPNETCORE_URLS=http://127.0.0.1:$WEBPORT" \
      bash -c 'echo $$ > "$0"; exec dotnet bin/Release/net10.0/HNMO.dll --contentRoot "$2" "--Portal:ApiBaseUrl=$3" "--Portal:ApiKeyFile=$4" "--Launcher:SavePath=$5" >> "$1" 2>&1' \
      "$ROOT/pids/bridge.pid" "$ROOT/save/logs/bridge.log" "$BRIDGE_DIR" "${HNMO_RC_API_BASE:-http://127.0.0.1:$ADMIN}" "$KEYFILE" "$ROOT/save" ) >/dev/null 2>&1 &
  sleep 1; echo "bridge starting, pid $(cat "$ROOT/pids/bridge.pid" 2>/dev/null || echo ?)"
}

health() {
  local bad=0
  for s in s6 s9 arena; do
    if alive "$ROOT/pids/$s.pid" && (echo > "/dev/tcp/127.0.0.1/$(season_connect $s)") 2>/dev/null; then echo "OK  $s pid $(cat "$ROOT/pids/$s.pid") connect $(season_connect $s)"; else echo "BAD $s"; bad=1; fi
  done
  curl -fsS --noproxy '*' -o /dev/null "$WEB/" && echo "OK  web $WEB" || { echo "BAD web"; bad=1; }
  # The key must be enforced and accepted: no key -> 401 without body; the test key -> 401 {"error":"login"} for a wrong password.
  local nokey withkey
  nokey=$(curl -s --noproxy '*' -w ' %{http_code}' -X POST -H 'content-type: application/json' -d '{"loginName":"nobody","password":"x"}' "http://127.0.0.1:$ADMIN/api/website/login-ticket" || true)
  withkey=$(curl -s --noproxy '*' -w ' %{http_code}' -X POST -H 'content-type: application/json' -H "X-Api-Key: $(cat "$KEYFILE" 2>/dev/null)" -d '{"loginName":"nobody","password":"x"}' "http://127.0.0.1:$ADMIN/api/website/login-ticket" || true)
  case "$nokey" in ' 401'|' 403') echo "OK  issuer refuses a call without the API key";; *) echo "BAD issuer without key answered: $nokey"; bad=1;; esac
  case "$withkey" in *'"error":"login"'*' 401') echo "OK  issuer accepts the test API key";; *) echo "BAD issuer with the test key answered: $withkey"; bad=1;; esac
  $PG/pg_isready -h 127.0.0.1 -p "$DBPORT" -q && echo "OK  postgres $DBPORT" || { echo "BAD postgres"; bad=1; }
  return $bad
}

stop_one() { local f="$ROOT/pids/$1.pid"; if alive "$f"; then local p; p=$(cat "$f"); kill "$p" 2>/dev/null; for _ in $(seq 1 30); do kill -0 "$p" 2>/dev/null || break; sleep 1; done; kill -9 "$p" 2>/dev/null || true; fi; rm -f "$f"; }

case "${1:-}" in
  boot)
    prepare_root; start_pg
    start_game s6; wait_port "$(season_connect s6)" 300
    # the first start created the schema; give the admin panel a moment, then seed
    for _ in $(seq 1 150); do curl -s --noproxy '*' -o /dev/null "http://127.0.0.1:$ADMIN/" ; psqlc "SELECT 1 FROM admin.\"ApiKey\" LIMIT 1" >/dev/null 2>&1 && break; sleep 2; done
    seed
    start_game s9; start_game arena
    wait_port "$(season_connect s9)" 300; wait_port "$(season_connect arena)" 300
    start_bridge
    for _ in $(seq 1 60); do curl -fsS --noproxy '*' -o /dev/null "$WEB/" 2>/dev/null && break; sleep 2; done
    health ;;
  seed) seed ;;
  start-bridge) start_bridge ;;
  health) health ;;
  status) for p in s6 s9 arena bridge; do alive "$ROOT/pids/$p.pid" && echo "$p $(cat "$ROOT/pids/$p.pid")" || echo "$p -"; done ;;
  restart-game) s="${2:?season}"; old=$(cat "$ROOT/pids/$s.pid" 2>/dev/null || echo none); stop_one "$s"; start_game "$s"; wait_port "$(season_connect "$s")" 300; echo "$s old pid $old new pid $(cat "$ROOT/pids/$s.pid")" ;;
  stop-game) stop_one "${2:?season}" ;;
  start-game) start_game "${2:?season}"; wait_port "$(season_connect "$2")" 300 ;;
  stop) stop_one bridge; for s in arena s9 s6; do stop_one $s; done; as_user "$PG/pg_ctl" stop -D "$ROOT/pg" -m fast -w -t 30 >/dev/null 2>&1 || true; echo stopped ;;
  *) sed -n 2,12p "$0"; exit 1 ;;
esac
