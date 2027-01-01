#!/usr/bin/env bash
# Stops HNMO started in the background by start-hnmo.sh: the web launcher, the game server realms, and PostgreSQL.
set -uo pipefail
cd "$(dirname "$0")"

regex_escape() {
  local LC_ALL=C
  local s="$1" out="" i c
  for ((i = 0; i < ${#s}; i++)); do
    c="${s:i:1}"
    case "$c" in
      '\'|'.'|'['|']'|'^'|'$'|'*'|'+'|'?'|'('|')'|'{'|'}'|'|') out+="\\$c" ;;
      *) out+="$c" ;;
    esac
  done
  printf '%s' "$out"
}

normalize_path_for_match() {
  local p="${1:-}"
  if [ "$(uname -s 2>/dev/null || true)" = Darwin ] && [ -x /usr/bin/perl ]; then
    /usr/bin/perl -MEncode -MUnicode::Normalize -e '
      binmode(STDOUT, ":utf8");
      my $s = Encode::decode("UTF-8", $ARGV[0], Encode::FB_DEFAULT);
      print NFD($s);
    ' "$p" 2>/dev/null || printf '%s' "$p"
    return 0
  fi
  printf '%s' "$p"
}

read_pid_cwd_darwin() {
  local pid="$1"
  [ "$(uname -s 2>/dev/null || true)" = Darwin ] || return 0
  command -v lsof >/dev/null 2>&1 || return 0
  env -u LC_ALL LC_CTYPE=UTF-8 lsof -a -p "$pid" -d cwd -Fn 2>/dev/null | sed -n 's/^n//p' | head -n 1 || true
}

ROOT_LOGICAL="$(pwd)"
ROOT_LOGICAL="${ROOT_LOGICAL//\\//}"
ROOT_LOGICAL="${ROOT_LOGICAL%/}"
ROOT_PHYSICAL="$(pwd -P)"
ROOT_PHYSICAL="${ROOT_PHYSICAL//\\//}"
ROOT_PHYSICAL="${ROOT_PHYSICAL%/}"
ROOT_READLINK="$(readlink -f "$ROOT_PHYSICAL" 2>/dev/null || true)"
ROOT_READLINK="${ROOT_READLINK//\\//}"
ROOT_READLINK="${ROOT_READLINK%/}"
ROOT_WIN=""
if command -v cygpath >/dev/null 2>&1; then
  ROOT_WIN="$(cygpath -m "$ROOT_PHYSICAL" 2>/dev/null || true)"
  ROOT_WIN="${ROOT_WIN//\\//}"
  ROOT_WIN="${ROOT_WIN%/}"
fi
APP_DIR="."
if [ -d "$ROOT_PHYSICAL/app/web" ]; then APP_DIR="app"; fi
DATA_DIR="save"
if [ ! -d "$ROOT_PHYSICAL/save" ] && [ -d "$ROOT_PHYSICAL/app/web" ]; then DATA_DIR="data"; fi
DB_PHYSICAL=""
if [ -d "$ROOT_PHYSICAL/$DATA_DIR/database" ]; then
  DB_PHYSICAL="$ROOT_PHYSICAL/$DATA_DIR/database"
elif [ -d "$ROOT_PHYSICAL/$DATA_DIR/pgdata" ]; then
  DB_PHYSICAL="$ROOT_PHYSICAL/$DATA_DIR/pgdata"
fi

ROOT_LOGICAL_RE="$(regex_escape "$(normalize_path_for_match "$ROOT_LOGICAL")")"
ROOT_PHYSICAL_RE="$(regex_escape "$(normalize_path_for_match "$ROOT_PHYSICAL")")"
ROOT_READLINK_RE="$(regex_escape "$(normalize_path_for_match "$ROOT_READLINK")")"
ROOT_WIN_RE="$(regex_escape "$ROOT_WIN")"
DB_PHYSICAL_RE="$(regex_escape "$(normalize_path_for_match "$DB_PHYSICAL")")"

force=0
wait_seconds="${HNMO_STOP_WAIT_SECONDS:-600}"
while [ $# -gt 0 ]; do
  case "$1" in
    --force|-f) force=1; shift ;;
    --wait-seconds)
      [ $# -ge 2 ] || { echo "Missing value for --wait-seconds" >&2; exit 2; }
      wait_seconds="$2"; shift 2 ;;
    --wait-seconds=*)
      wait_seconds="${1#--wait-seconds=}"; shift ;;
    -h|--help)
      echo "Usage: stop-hnmo.sh [--wait-seconds N] [--force]"
      exit 0 ;;
    *)
      echo "Unknown option: $1" >&2
      exit 2 ;;
  esac
done

case "$wait_seconds" in
  ''|*[!0-9]*)
    echo "Invalid --wait-seconds value: $wait_seconds" >&2
    exit 2 ;;
esac

read_port() {
  local p=""
  if [ -f "$DATA_DIR/hnmo-settings.json" ]; then
    p="$(sed -n 's/.*"WebPort"[[:space:]]*:[[:space:]]*\([0-9]*\).*/\1/p' "$DATA_DIR/hnmo-settings.json" 2>/dev/null | head -1)"
  fi
  if [ -z "$p" ] && [ -n "${ASPNETCORE_URLS:-}" ]; then
    p="$(printf '%s' "$ASPNETCORE_URLS" | sed -n 's/.*:\([0-9][0-9]*\).*/\1/p' | head -1)"
  fi
  if [ -z "$p" ] && [ -f "$APP_DIR/web/appsettings.json" ]; then
    p="$(sed -n 's/.*"Urls"[^0-9]*:\([0-9]*\).*/\1/p' "$APP_DIR/web/appsettings.json" 2>/dev/null | head -1)"
  fi
  printf '%s\n' "${p:-8080}"
}

read_admin_port() {
  local p=""
  p="$(sed -n 's/^[a-z0-9]* \([0-9][0-9]*\)$/\1/p' "$DATA_DIR/primary-season" 2>/dev/null | head -1 || true)"
  if [ -z "$p" ] && [ -f "$DATA_DIR/hnmo-settings.json" ]; then
    p="$(sed -n 's/.*"AdminPort"[[:space:]]*:[[:space:]]*\([0-9]*\).*/\1/p' "$DATA_DIR/hnmo-settings.json" 2>/dev/null | head -1 || true)"
  fi
  if [ -z "$p" ]; then
    p=8095
    case "${HNMO_PORT_OFFSET:-}" in
      ''|*[!0-9-]*) ;;
      *) p=$((p + HNMO_PORT_OFFSET)) ;;
    esac
  fi
  printf '%s\n' "$p"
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
  local f="$1" line=""
  [ -f "$f" ] || return 1
  IFS= read -r line < "$f" || [ -n "$line" ] || return 1
  line="${line#"${line%%[![:space:]]*}"}"
  line="${line%%[[:space:]]*}"
  printf '%s' "$line"
}

cmd_matches_install_root() {
  [ -n "$2" ] || return 1
  local haystack="$1"
  local re="(^|[[:space:]\"']|=|-D)${2}(/|[[:space:]\"':,;]|$)"
  if [ -n "$ROOT_WIN" ]; then
    shopt -s nocasematch 2>/dev/null || true
    if [[ "$haystack" =~ $re ]]; then
      shopt -u nocasematch 2>/dev/null || true
      return 0
    fi
    shopt -u nocasematch 2>/dev/null || true
    return 1
  fi
  haystack="$(normalize_path_for_match "$haystack")"
  [[ "$haystack" =~ $re ]]
}

read_pid_cmdline() {
  local pid="$1" cmd=""
  if [ -r "/proc/$pid/cmdline" ]; then
    cmd="$(tr '\0' ' ' < "/proc/$pid/cmdline" 2>/dev/null || true)"
  elif command -v ps >/dev/null 2>&1; then
    if [ "$(uname -s 2>/dev/null || true)" = Darwin ]; then
      cmd="$(env -u LC_ALL LC_CTYPE=UTF-8 ps -p "$pid" -o args= 2>/dev/null || ps -p "$pid" -o args= 2>/dev/null || true)"
    else
      cmd="$(ps -p "$pid" -o args= 2>/dev/null || true)"
    fi
  fi
  cmd="${cmd#"${cmd%%[![:space:]]*}"}"
  cmd="${cmd%"${cmd##*[![:space:]]}"}"
  printf '%s' "$cmd"
}

pid_is_zombie() {
  local pid="$1" stat_line="" state_after_comm=""
  case "$pid" in ''|*[!0-9]*) return 1 ;; esac
  if [ -d "/proc/$pid" ]; then
    if [ -r "/proc/$pid/status" ] && grep -qE '^State:[[:space:]]*Z' "/proc/$pid/status" 2>/dev/null; then
      return 0
    fi
    if [ -r "/proc/$pid/stat" ]; then
      IFS= read -r stat_line < "/proc/$pid/stat" 2>/dev/null || true
      if [ -n "$stat_line" ]; then
        state_after_comm="${stat_line##*) }"
        case "$state_after_comm" in
          Z*) return 0 ;;
        esac
      fi
    fi
    return 1
  fi
  if [ "$(uname -s 2>/dev/null || true)" = Darwin ] && command -v ps >/dev/null 2>&1; then
    local ps_state=""
    ps_state="$(ps -p "$pid" -o state= 2>/dev/null || true)"
    case "${ps_state#"${ps_state%%[![:space:]]*}"}" in
      Z*) return 0 ;;
    esac
  fi
  return 1
}

pid_live_check() {
  local pid="$1"
  [ -n "$pid" ] || return 1
  case "$pid" in ''|*[!0-9]*) return 1 ;; esac
  kill -0 "$pid" 2>/dev/null || return 1
  if pid_is_zombie "$pid"; then
    return 1
  fi
  return 0
}

path_matches_install_root() {
  local candidate="$1" root="$2"
  [ -n "$candidate" ] && [ -n "$root" ] || return 1
  candidate="$(normalize_path_for_match "$candidate")"
  root="$(normalize_path_for_match "$root")"
  case "$candidate" in
    "$root"|"$root"/*) return 0 ;;
  esac
  return 1
}

path_belongs_to_hnmo() {
  local p="${1//\\//}"
  p="${p% (deleted)}"
  path_matches_install_root "$p" "$ROOT_PHYSICAL" && return 0
  path_matches_install_root "$p" "$ROOT_LOGICAL" && return 0
  path_matches_install_root "$p" "$ROOT_READLINK" && return 0
  path_matches_install_root "$p" "$ROOT_WIN" && return 0
  path_matches_install_root "$p" "$DB_PHYSICAL" && return 0
  return 1
}

cmd_belongs_to_hnmo() {
  local cmd_norm="${1//\\//}"
  cmd_matches_install_root "$cmd_norm" "$ROOT_PHYSICAL_RE" && return 0
  cmd_matches_install_root "$cmd_norm" "$ROOT_LOGICAL_RE" && return 0
  cmd_matches_install_root "$cmd_norm" "$ROOT_READLINK_RE" && return 0
  cmd_matches_install_root "$cmd_norm" "$ROOT_WIN_RE" && return 0
  cmd_matches_install_root "$cmd_norm" "$DB_PHYSICAL_RE" && return 0
  return 1
}

pid_ownership_state() {
  local pid="$1" cmd="" exe_path=""
  [ -n "$pid" ] || { printf 'foreign\n'; return 0; }
  case "$pid" in ''|*[!0-9]*) printf 'foreign\n'; return 0 ;; esac
  if pid_is_zombie "$pid"; then
    printf 'dead\n'
    return 0
  fi
  cmd="$(read_pid_cmdline "$pid")"
  case "$cmd" in
    *'<defunct>'*|*'<defunct>'*)
      printf 'dead\n'
      return 0 ;;
  esac
  if [ -n "$cmd" ] && cmd_belongs_to_hnmo "$cmd"; then
    printf 'owned\n'
    return 0
  fi
  if [ -e "/proc/$pid/exe" ]; then
    exe_path="$(readlink -f "/proc/$pid/exe" 2>/dev/null || true)"
    if [ -n "$exe_path" ] && path_belongs_to_hnmo "$exe_path"; then
      printf 'owned\n'
      return 0
    fi
  elif [ "$(uname -s 2>/dev/null || true)" = Darwin ]; then
    exe_path="$(read_pid_cwd_darwin "$pid")"
    if [ -n "$exe_path" ] && path_belongs_to_hnmo "$exe_path"; then
      case "$cmd" in
        *start-hnmo.sh*|*HNMO*|*dotnet*|*postgres*|*postmaster*)
          printf 'owned\n'
          return 0 ;;
      esac
    fi
  fi
  if [ -z "$cmd" ]; then
    # Re-check whether the process exited (or turned zombie) while inspecting it before reporting unverified.
    if ! pid_live_check "$pid"; then
      printf 'dead\n'
      return 0
    fi
    # Never treat unreadable/empty cmdline as verified foreign (or owned): callers must preserve live PID files.
    printf 'unverified\n'
    return 0
  fi
  printf 'foreign\n'
}

# A process that is just exiting has no readable command line any more, but is not gone or a zombie yet, so it looks
# unverified for a moment. Ask again for the same PID for a short limited time. This only waits: a PID that stays
# unverified is still reported as unverified, never as dead.
settled_ownership_state() {
  local pid="$1" state="" tries=0
  state="$(pid_ownership_state "$pid")"
  while [ "$state" = "unverified" ] && [ "$tries" -lt 10 ]; do
    sleep "$poll_interval"
    tries=$((tries + 1))
    if pid_live_check "$pid"; then
      state="$(pid_ownership_state "$pid")"
    else
      state="dead"
    fi
  done
  printf '%s\n' "$state"
}

pid_belongs_to_hnmo() {
  [ "$(pid_ownership_state "$1")" = "owned" ]
}

postmaster_alive() {
  local db_dir="$1" pg_pid="" cmd="" cmd_norm="" exe_path=""
  [ -f "$db_dir/postmaster.pid" ] || return 1
  pg_pid="$(pid_from_file "$db_dir/postmaster.pid" || true)"
  pid_live_check "$pg_pid" || return 1
  cmd="$(read_pid_cmdline "$pg_pid")"
  if [ -n "$cmd" ]; then
    cmd_norm="${cmd//\\//}"
    case "$cmd_norm" in
      *postgres*|*postmaster*) ;;
      *) return 1 ;;
    esac
    cmd_belongs_to_hnmo "$cmd_norm" && return 0
  fi
  if [ -e "/proc/$pg_pid/exe" ]; then
    exe_path="$(readlink -f "/proc/$pg_pid/exe" 2>/dev/null || true)"
    if [ -n "$exe_path" ] && path_belongs_to_hnmo "$exe_path"; then
      return 0
    fi
  elif [ "$(uname -s 2>/dev/null || true)" = Darwin ]; then
    exe_path="$(read_pid_cwd_darwin "$pg_pid")"
    if [ -n "$exe_path" ] && path_belongs_to_hnmo "$exe_path"; then
      case "$cmd" in
        *postgres*|*postmaster*|'') return 0 ;;
      esac
    fi
  fi
  return 1
}

pid_alive() {
  local f="$1" pid
  pid="$(pid_from_file "$f" || true)"
  pid_live_check "$pid" && pid_belongs_to_hnmo "$pid"
}

any_tracked_alive() {
  local f d
  for f in save/hnmo.pid save/server.pid save/server-*.pid; do
    [ -f "$f" ] || continue
    if pid_alive "$f"; then return 0; fi
  done
  for d in save/database save/db; do
    if postmaster_alive "$d"; then return 0; fi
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

poll_interval="${HNMO_STOP_POLL_INTERVAL:-0.5}"
term_attempts="${HNMO_STOP_TERM_ATTEMPTS:-10}"
http_timeout="${HNMO_STOP_HTTP_TIMEOUT:-25}"
pg_timeout="${HNMO_STOP_PG_TIMEOUT:-300}"

if [ -n "${HNMO_STOP_WAIT_ATTEMPTS:-}" ]; then
  wait_attempts="$HNMO_STOP_WAIT_ATTEMPTS"
else
  wait_attempts="$(awk -v s="$wait_seconds" -v i="$poll_interval" 'BEGIN { step = (i + 0 > 0) ? i + 0 : 0.5; n = int((s / step) + 0.9999); print (n < 1 ? 1 : n) }' 2>/dev/null || printf '%s\n' "$((wait_seconds * 2))")"
fi

tmp_body="$(mktemp "${TMPDIR:-/tmp}/hnmo-stop.XXXXXX" 2>/dev/null || printf '/tmp/hnmo-stop.%s' "$$")"
status_body="$(mktemp "${TMPDIR:-/tmp}/hnmo-status.XXXXXX" 2>/dev/null || printf '/tmp/hnmo-status.%s' "$$")"
cleanup_tmp() { rm -f "$tmp_body" "$status_body"; }
trap cleanup_tmp EXIT

poll_control_status_failure() {
  local st_code="" st_rc=0
  if command -v curl >/dev/null 2>&1; then
    st_code="$(curl -sS --noproxy "*" --max-time 3 -H "X-HNMO-Host-Token: $token" -o "$status_body" -w '%{http_code}' "http://127.0.0.1:$port/api/control/status" 2>/dev/null)" || st_rc=$?
    if [ "$st_rc" -eq 0 ] && [ "$st_code" = "200" ] && [ -s "$status_body" ]; then
      if grep -qiE '"lastShutdown"[^{]*\{[^}]*"completed"[[:space:]]*:[[:space:]]*true[^}]*"ok"[[:space:]]*:[[:space:]]*false' "$status_body" 2>/dev/null \
        || grep -qiE '"lastShutdown"[^{]*\{[^}]*"ok"[[:space:]]*:[[:space:]]*false[^}]*"completed"[[:space:]]*:[[:space:]]*true' "$status_body" 2>/dev/null; then
        summarize_shutdown_response "$status_body"
        return 0
      fi
    fi
  fi
  if [ -f save/last-shutdown.json ] && response_indicates_failure save/last-shutdown.json; then
    summarize_shutdown_response save/last-shutdown.json
    return 0
  fi
  return 1
}

port="$(read_port)"
admin_port="$(read_admin_port)"
# The control API needs the host secret HNMO writes to the save folder at each start.
token=""
if [ -r save/host-setup.token ]; then token="$(tr -d '[:space:]' < save/host-setup.token 2>/dev/null || true)"; fi

stopped=0
stop_failed=0
http_error=0
curl_rc=0
http_code=""
http_detail=""
shutdown_abort_reason=""
need_fallback=0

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
    i=0
    while [ "$i" -lt "$wait_attempts" ]; do
      if shutdown_abort_reason="$(poll_control_status_failure)"; then
        break
      fi
      if ! any_tracked_alive; then break; fi
      sleep "$poll_interval"
      i=$((i + 1))
    done
    if [ -n "$shutdown_abort_reason" ]; then
      echo "HNMO shutdown failed${shutdown_abort_reason:+: $shutdown_abort_reason}" >&2
      echo "Tắt HNMO thất bại; giữ lại tệp PID." >&2
      exit 1
    fi
    if any_tracked_alive; then
      need_fallback=1
      shutdown_abort_reason="HNMO did not finish stopping within ${wait_seconds}s"
    fi
  elif [ "$curl_rc" -eq 28 ]; then
    echo "HNMO is still stopping (shutdown timed out after ${http_timeout}s); waiting up to ${wait_seconds}s for clean exit... / HNMO vẫn đang tắt..."
    stopped=1
    i=0
    while [ "$i" -lt "$wait_attempts" ]; do
      if shutdown_abort_reason="$(poll_control_status_failure)"; then
        break
      fi
      if ! any_tracked_alive; then break; fi
      sleep "$poll_interval"
      i=$((i + 1))
    done
    if [ -n "$shutdown_abort_reason" ]; then
      echo "HNMO shutdown reported an error${shutdown_abort_reason:+: $shutdown_abort_reason}" >&2
      echo "Tắt HNMO báo lỗi; giữ lại tệp PID." >&2
      exit 1
    fi
    if any_tracked_alive; then
      need_fallback=1
      shutdown_abort_reason="shutdown timed out and HNMO is still running after ${wait_seconds}s"
    fi
  elif [ "$curl_rc" -eq 0 ] && [ -n "$http_code" ] && [ "$http_code" != "000" ]; then
    http_error=1
    need_fallback=1
    shutdown_abort_reason="control shutdown returned HTTP $http_code${http_detail:+ ($http_detail)}"
    echo "HNMO shutdown failed (HTTP $http_code)${http_detail:+: $http_detail}." >&2
  else
    need_fallback=1
    shutdown_abort_reason="could not reach control shutdown endpoint on web port $port (admin port $admin_port; curl rc=$curl_rc)"
  fi
else
  need_fallback=1
  shutdown_abort_reason="curl is unavailable"
fi

# Collect existing pidfiles (launcher + all realm instances, including server.pid and server-{season}.pid).
pidfiles=()
for pidfile in save/hnmo.pid save/server.pid save/server-*.pid; do
  [ -f "$pidfile" ] && pidfiles+=("$pidfile")
done

if [ "$need_fallback" = 1 ] && [ "$force" != 1 ]; then
  if any_tracked_alive || [ "$http_error" = 1 ]; then
    echo "Warning: ${shutdown_abort_reason}; NOT force-killing processes automatically so active saves are not interrupted. Preserving PID file(s). / Cảnh báo: HNMO chưa dừng an toàn; không tự buộc tắt để tránh mất dữ liệu. Re-run with --force only if confirmed stalled." >&2
    exit 1
  fi
  # Connection refused / curl missing and no live HNMO process or postmaster.pid remains -> clear truly dead stale pidfiles below.
  stopped=0
fi

stale_pidfiles=()
for pidfile in ${pidfiles[@]+"${pidfiles[@]}"}; do
  pid="$(pid_from_file "$pidfile" || true)"
  if [ -z "$pid" ]; then
    stale_pidfiles+=("$pidfile")
    continue
  fi

  if pid_live_check "$pid"; then
    ownership="$(settled_ownership_state "$pid")"
    if [ "$ownership" = "dead" ]; then
      stale_pidfiles+=("$pidfile")
      continue
    fi

    if [ "$ownership" = "unverified" ]; then
      stop_failed=1
      echo "Warning: live PID $pid ($pidfile) could not be verified under $ROOT_PHYSICAL (process command line unavailable); left running and preserving $pidfile." >&2
      continue
    fi

    if [ "$ownership" = "foreign" ]; then
      echo "Warning: PID $pid from $pidfile does not match HNMO install path ($ROOT_PHYSICAL); skipping kill and clearing stale PID file." >&2
      stale_pidfiles+=("$pidfile")
      continue
    fi

    if [ "$force" != 1 ]; then
      stop_failed=1
      echo "Process $pid ($pidfile) is still running and --force was not passed; preserving $pidfile." >&2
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

if [ "$force" = 1 ]; then
  for db_dir in save/database save/db; do
    [ -f "$db_dir/postmaster.pid" ] || continue
    if ! postmaster_alive "$db_dir"; then
      pg_pid="$(pid_from_file "$db_dir/postmaster.pid" || true)"
      if ! pid_live_check "$pg_pid" || [ "$(settled_ownership_state "$pg_pid")" = "dead" ]; then
        stale_pidfiles+=("$db_dir/postmaster.pid")
        continue
      fi
      # The PID may have become verifiable while waiting; then it is stopped with pg_ctl below.
      if ! postmaster_alive "$db_dir"; then
        stop_failed=1
        echo "PostgreSQL PID $pg_pid in $db_dir/postmaster.pid is alive but not verified as HNMO in $ROOT_PHYSICAL; preserving $db_dir/postmaster.pid." >&2
        continue
      fi
    fi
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
      if pid_live_check "$pg_pid"; then
        stop_failed=1
        echo "PostgreSQL in $db_dir is still running (PID $pg_pid) and pg_ctl was not found." >&2
      fi
    fi
  done
else
  for db_dir in save/database save/db; do
    [ -f "$db_dir/postmaster.pid" ] || continue
    pg_pid="$(pid_from_file "$db_dir/postmaster.pid" || true)"
    if pid_live_check "$pg_pid" && [ "$(settled_ownership_state "$pg_pid")" = "unverified" ]; then
      stop_failed=1
      echo "Warning: live PostgreSQL PID $pg_pid in $db_dir/postmaster.pid could not be verified under $ROOT_PHYSICAL; left running and preserving $db_dir/postmaster.pid." >&2
    fi
  done
fi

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
