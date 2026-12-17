#!/usr/bin/env bash
# Stops HNMO started in the background by start-hnmo.sh: the web launcher, the game server realms, and PostgreSQL.
set -uo pipefail
cd "$(dirname "$0")"

read_port() {
  local p=""
  if [ -f save/hnmo-settings.json ]; then
    p="$(sed -n 's/.*"WebPort"[[:space:]]*:[[:space:]]*\([0-9]*\).*/\1/p' save/hnmo-settings.json 2>/dev/null | head -1)"
  fi
  if [ -z "$p" ] && [ -f web/appsettings.json ]; then
    p="$(sed -n 's/.*"Urls"[^0-9]*:\([0-9]*\).*/\1/p' web/appsettings.json 2>/dev/null | head -1)"
  fi
  printf '%s\n' "${p:-8080}"
}

extract_json_field() {
  local body_file="$1" field="$2"
  sed -n "s/.*\"$field\"[[:space:]]*:[[:space:]]*\"\([^\"]*\)\".*/\1/p" "$body_file" 2>/dev/null | head -1
}

summarize_shutdown_response() {
  local body_file="$1" detail=""
  [ -s "$body_file" ] || return 0
  detail="$(extract_json_field "$body_file" summaryEn)"
  [ -n "$detail" ] || detail="$(extract_json_field "$body_file" error)"
  [ -n "$detail" ] || detail="$(extract_json_field "$body_file" message)"
  if [ -z "$detail" ]; then
    detail="$(tr '\r\n' '  ' < "$body_file" | head -c 400)"
  fi
  printf '%s' "$detail"
}

response_indicates_failure() {
  local body_file="$1"
  [ -s "$body_file" ] || return 1
  grep -qiE '"ok"[[:space:]]*:[[:space:]]*false' "$body_file" 2>/dev/null
}

pid_from_file() {
  local f="$1"
  [ -f "$f" ] || return 1
  awk '{print $1}' "$f" 2>/dev/null | head -n 1 | tr -d '[:space:]'
}

pid_belongs_to_hnmo() {
  local pid="$1" cmd="" here=""
  [ -n "$pid" ] || return 1
  case "$pid" in ''|*[!0-9]*) return 1 ;; esac
  if command -v ps >/dev/null 2>&1; then
    cmd="$(ps -p "$pid" -o command= 2>/dev/null || ps -p "$pid" -o args= 2>/dev/null || true)"
  fi
  if [ -z "$cmd" ] && [ -r "/proc/$pid/cmdline" ]; then
    cmd="$(tr '\0' ' ' < "/proc/$pid/cmdline" 2>/dev/null || true)"
  fi
  [ -z "$cmd" ] && return 0
  here="$(pwd)"
  case "$cmd" in
    *HNMO*|*hnmo*|*start-hnmo*|*postgres*|*OpenMU*|"$here"*) return 0 ;;
    *) return 1 ;;
  esac
}

pid_alive() {
  local f="$1" pid
  pid="$(pid_from_file "$f" || true)"
  [ -n "$pid" ] && kill -0 "$pid" 2>/dev/null && pid_belongs_to_hnmo "$pid"
}

any_tracked_alive() {
  local f
  for f in save/hnmo.pid save/server.pid save/server-*.pid; do
    [ -f "$f" ] || continue
    if pid_alive "$f"; then return 0; fi
  done
  for f in save/database/postmaster.pid save/db/postmaster.pid; do
    [ -f "$f" ] && return 0
  done
  return 1
}

find_pg_ctl() {
  if [ -x postgres/bin/pg_ctl ]; then
    printf '%s\n' "postgres/bin/pg_ctl"
    return 0
  fi
  local candidate
  for candidate in postgres/*/bin/pg_ctl; do
    if [ -x "$candidate" ]; then
      printf '%s\n' "$candidate"
      return 0
    fi
  done
  if command -v pg_ctl >/dev/null 2>&1; then
    command -v pg_ctl
    return 0
  fi
  return 1
}

wait_attempts="${HNMO_STOP_WAIT_ATTEMPTS:-20}"
term_attempts="${HNMO_STOP_TERM_ATTEMPTS:-10}"
poll_interval="${HNMO_STOP_POLL_INTERVAL:-0.5}"
http_timeout="${HNMO_STOP_HTTP_TIMEOUT:-25}"
pg_timeout="${HNMO_STOP_PG_TIMEOUT:-8}"

tmp_body="$(mktemp "${TMPDIR:-/tmp}/hnmo-stop.XXXXXX" 2>/dev/null || printf '/tmp/hnmo-stop.%s' "$$")"
cleanup_tmp() { rm -f "$tmp_body"; }
trap cleanup_tmp EXIT

port="$(read_port)"
# The control API needs the host secret HNMO writes to the save folder at each start.
token=""
if [ -r save/host-setup.token ]; then token="$(tr -d '[:space:]' < save/host-setup.token 2>/dev/null || true)"; fi

stopped=0
stop_failed=0
http_error=0
curl_rc=0
http_code=""
http_detail=""

if command -v curl >/dev/null 2>&1; then
  http_code="$(curl -sS --noproxy "*" --max-time "$http_timeout" -X POST -H "X-HNMO-Host-Token: $token" -o "$tmp_body" -w '%{http_code}' "http://127.0.0.1:$port/api/control/shutdown" 2>/dev/null)" || curl_rc=$?
  http_detail="$(summarize_shutdown_response "$tmp_body")"

  if [ "$curl_rc" -eq 0 ] && { [ "$http_code" = "409" ] || { [ "$http_code" = "200" ] && response_indicates_failure "$tmp_body"; }; }; then
    echo "HNMO shutdown failed (HTTP $http_code)${http_detail:+: $http_detail}" >&2
    echo "Tắt HNMO thất bại (HTTP $http_code); giữ lại tệp PID để không mất trạng thái." >&2
    exit 1
  fi

  if [ "$curl_rc" -eq 0 ] && [ "$http_code" = "200" ]; then
    stopped=1
    for _ in $(seq 1 "$wait_attempts"); do
      if ! any_tracked_alive; then break; fi
      sleep "$poll_interval"
    done
  elif [ "$curl_rc" -eq 28 ]; then
    echo "HNMO is still stopping (shutdown timed out after ${http_timeout}s); waiting before fallback... / HNMO vẫn đang tắt..."
    stopped=1
    for _ in $(seq 1 "$wait_attempts"); do
      if ! any_tracked_alive; then break; fi
      sleep "$poll_interval"
    done
    if ! any_tracked_alive && [ -f save/last-shutdown.json ] && response_indicates_failure save/last-shutdown.json; then
      last_detail="$(summarize_shutdown_response save/last-shutdown.json)"
      echo "HNMO shutdown reported an error${last_detail:+: $last_detail}" >&2
      exit 1
    fi
  elif [ "$http_code" = "401" ] || [ "$http_code" = "403" ]; then
    http_error=1
    echo "HNMO shutdown endpoint rejected request (HTTP $http_code)${http_detail:+: $http_detail}; checking local HNMO processes." >&2
  elif [ "$curl_rc" -eq 0 ] && [ -n "$http_code" ] && [ "$http_code" != "000" ] && [ "$http_code" != "200" ]; then
    http_error=1
    echo "HNMO shutdown endpoint returned HTTP $http_code${http_detail:+: $http_detail}; checking local HNMO processes." >&2
  fi
fi

# Collect existing pidfiles (launcher + all realm instances, including server.pid and server-{season}.pid).
pidfiles=()
for pidfile in save/hnmo.pid save/server.pid save/server-*.pid; do
  [ -f "$pidfile" ] && pidfiles+=("$pidfile")
done

stale_pidfiles=()
for pidfile in ${pidfiles[@]+"${pidfiles[@]}"}; do
  pid="$(pid_from_file "$pidfile" || true)"
  if [ -z "$pid" ]; then
    stale_pidfiles+=("$pidfile")
    continue
  fi

  if kill -0 "$pid" 2>/dev/null; then
    if ! pid_belongs_to_hnmo "$pid"; then
      echo "Warning: PID $pid from $pidfile now belongs to another process; skipping kill and clearing stale PID file." >&2
      stale_pidfiles+=("$pidfile")
      continue
    fi

    stopped=1
    kill -TERM "$pid" 2>/dev/null || true
    for _ in $(seq 1 "$term_attempts"); do
      kill -0 "$pid" 2>/dev/null || break
      sleep "$poll_interval"
    done
    if kill -0 "$pid" 2>/dev/null; then
      kill -KILL "$pid" 2>/dev/null || true
      for _ in $(seq 1 5); do
        kill -0 "$pid" 2>/dev/null || break
        sleep "$poll_interval"
      done
    fi

    if kill -0 "$pid" 2>/dev/null; then
      stop_failed=1
      echo "Process $pid ($pidfile) did not exit after SIGTERM/SIGKILL; preserving $pidfile." >&2
    else
      stale_pidfiles+=("$pidfile")
    fi
  else
    stale_pidfiles+=("$pidfile")
  fi
done

for db_dir in save/database save/db; do
  [ -f "$db_dir/postmaster.pid" ] || continue
  pg_ctl_bin="$(find_pg_ctl || true)"
  if [ -n "$pg_ctl_bin" ]; then
    stopped=1
    pg_rc=0
    pg_out="$("$pg_ctl_bin" stop -D "$db_dir" -m fast -w -t "$pg_timeout" 2>&1)" || pg_rc=$?
    if [ "$pg_rc" -ne 0 ] || [ -f "$db_dir/postmaster.pid" ]; then
      stop_failed=1
      echo "pg_ctl stop -D $db_dir failed (rc=$pg_rc)${pg_out:+: $pg_out}" >&2
    fi
  else
    pg_pid="$(pid_from_file "$db_dir/postmaster.pid" || true)"
    if [ -n "$pg_pid" ] && kill -0 "$pg_pid" 2>/dev/null; then
      stop_failed=1
      echo "PostgreSQL in $db_dir is still running (PID $pg_pid) and pg_ctl was not found." >&2
    fi
  fi
done

if [ "$stop_failed" != 0 ]; then
  echo "HNMO failed to stop completely; preserving PID file(s). / Tắt HNMO chưa hoàn tất; vẫn giữ lại tệp PID." >&2
  exit 1
fi

for pidfile in ${stale_pidfiles[@]+"${stale_pidfiles[@]}"}; do
  rm -f "$pidfile"
done

if [ "$stopped" = 1 ]; then
  echo "HNMO has stopped. / HNMO đã tắt."
elif [ "$http_error" = 1 ]; then
  echo "HNMO control endpoint returned HTTP $http_code and no local HNMO PID files were found." >&2
  exit 1
else
  echo "HNMO doesn't seem to run. / HNMO có vẻ không chạy."
fi
