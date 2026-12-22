#!/usr/bin/env bash
# Starts HNMO: the save game database, the game server with its admin panel, and the
# game, which opens in your browser.
# Silent background mode by default (owner's choice: no Terminal window stays open); stop with
# ./stop-hnmo.sh or "Stop HNMO" in the admin panel / control page.
# Visible console mode: pass --foreground (or --window / --console) or set "ConsoleWindow": true
# in save/hnmo-settings.json (or HNMO_FOREGROUND=1 / HNMO_WINDOW=1).
set -euo pipefail
cd "$(dirname "$0")"
if [ ! -d Data/Monsters ] && [ ! -d Data/packs ]; then
  echo "The game data is missing. Copy the Data folder of the game into $(pwd)/Data."
  exit 1
fi

# Host account commands for a computer without a browser (HNMO must be running; see README.txt):
#   ./start-hnmo.sh --create-admin --email you@example.com [--name admin]
#   ./start-hnmo.sh --reset-admin-password [--name admin]
cli=""
case "${1:-}" in
  --create-admin|--reset-admin-password) cli=1 ;;
esac

foreground="${HNMO_FOREGROUND:-${HNMO_WINDOW:-}}"
if [ -n "$cli" ]; then foreground=1; fi
for arg in "$@"; do
  case "$arg" in
    --foreground|--window|--console) foreground=1 ;;
  esac
done
if [ -z "$foreground" ] && [ -f save/hnmo-settings.json ] && grep -qiE '"ConsoleWindow"[[:space:]]*:[[:space:]]*true' save/hnmo-settings.json 2>/dev/null; then
  foreground=1
fi

if [ -z "$foreground" ]; then
  mkdir -p save/logs
  if [ -f save/hnmo.pid ]; then
    existing_pid="$(tr -d '[:space:]' < save/hnmo.pid 2>/dev/null || true)"
    if [ -n "$existing_pid" ] && kill -0 "$existing_pid" 2>/dev/null; then
      echo "HNMO is already running (PID $existing_pid). Opening browser or run ./stop-hnmo.sh to stop it."
      echo "HNMO đang chạy sẵn (PID $existing_pid). Dùng ./stop-hnmo.sh nếu muốn tắt."
      admin_port="$(sed -n 's/.*"AdminPort"[[:space:]]*:[[:space:]]*\([0-9]*\).*/\1/p' save/hnmo-settings.json 2>/dev/null | head -1)"
      admin_port="${admin_port:-8095}"
      if [ -f save/host-account-ready.json ]; then
        admin_url="http://127.0.0.1:$admin_port/server-control"
      else
        # First run: pass the host secret after the # (never sent to a server or a log); AdminPanel strips it in <head>.
        admin_url="http://127.0.0.1:$admin_port/create-host-account"
        if [ -r save/host-setup.token ]; then admin_url="$admin_url#host=$(tr -d '[:space:]' < save/host-setup.token 2>/dev/null || true)"; fi
      fi
      if command -v open >/dev/null 2>&1; then open "$admin_url" >/dev/null 2>&1 || true
      elif command -v xdg-open >/dev/null 2>&1; then xdg-open "$admin_url" >/dev/null 2>&1 || true; fi
      exit 0
    fi
  fi
  HNMO_FOREGROUND=1 nohup "$0" --foreground > save/logs/console.log 2>&1 &
  child=$!
  echo "$child" > save/hnmo.pid
  # A start that finds an update it can't go back from by itself stops at once with exit code 75 (its message is in
  # save/logs): while an update isn't settled (its verify.json is there), watch the start for a few seconds and say so here.
  pending_update() { for marker in save/updates/*/verify.json; do [ -e "$marker" ] && return 0; done; return 1; }
  if pending_update; then
    watch="${HNMO_START_WATCH_SECONDS:-10}"
    case "$watch" in ''|*[!0-9]*) watch=10 ;; esac
    ticks=$(( watch * 5 ))
    while [ "$ticks" -gt 0 ] && kill -0 "$child" 2>/dev/null && pending_update; do sleep 0.2; ticks=$((ticks - 1)); done
    if ! kill -0 "$child" 2>/dev/null; then
      status=0
      wait "$child" || status=$?
      if [ "$status" -eq 75 ]; then
        rm -f save/hnmo.pid
        echo "HNMO did not start: it could not go back from an update by itself." >&2
        echo "HNMO chưa khởi động: không tự quay lại được từ một bản cập nhật." >&2
        grep -v '^[[:space:]]*$' save/logs/console.log 2>/dev/null | tail -n 3 >&2 || true
        echo "What to do: save/logs/update.log. / Cách xử lý: xem save/logs/update.log." >&2
        exit 75
      fi
    fi
  fi
  echo "HNMO is starting in the background; the game opens in your browser."
  echo "Log: the admin panel's \"Server log\" (or save/logs). Stop: \"Stop HNMO\" there, or ./stop-hnmo.sh."
  echo "HNMO đang khởi động chạy nền; game sẽ mở trong trình duyệt. Tắt: \"Tắt HNMO\" trong admin panel, hoặc ./stop-hnmo.sh."
  exit 0
fi

if [ -z "$cli" ]; then
echo "HNMO is starting. Please wait: the first start creates the save game database and can take"
echo "several minutes (later starts take about a minute). Each step is shown here; keep this window open."
echo "A bar with a percentage shows how far the start is. When it says \"HNMO is ready\", the last lines"
echo "name the address to open (the game opens in your browser by itself; if not, type that address there)."
echo
fi
cd web
# The folder for every system: the .NET runtime of this computer's system (runtime/<system>).
platform="$(uname -s)"
machine="$(uname -m)"
# A translated shell on Apple Silicon reports x86_64. Select the hardware runtime
# so both the launcher and its PostgreSQL child start as native processes.
if [ "$platform" = Darwin ] && [ "$(sysctl -n hw.optional.arm64 2>/dev/null || true)" = 1 ]; then
  machine=arm64
fi
case "$platform-$machine" in
  Linux-x86_64) rid=linux-x64 ;;
  Linux-aarch64|Linux-arm64) rid=linux-arm64 ;;
  Darwin-arm64) rid=osx-arm64 ;;
  Darwin-x86_64) rid=osx-x64 ;;
  *) rid="" ;;
esac
web_dir="$(pwd -P)"
root_dir="$(cd .. && pwd -P)"
if [ -z "${DOTNET_BUNDLE_EXTRACT_BASE_DIR:-}" ]; then
  mkdir -p "$root_dir/save/bundle-extract"
  export DOTNET_BUNDLE_EXTRACT_BASE_DIR="$root_dir/save/bundle-extract"
fi
if [ -f HNMO.dll ]; then
  if [ -n "$rid" ] && [ -x "$root_dir/runtime/$rid/dotnet" ]; then
    export DOTNET_ROOT="$root_dir/runtime/$rid"
    exec "$root_dir/runtime/$rid/dotnet" "$web_dir/HNMO.dll" ${cli:+"$@"}
  fi
  if command -v dotnet >/dev/null; then exec dotnet "$web_dir/HNMO.dll" ${cli:+"$@"}; fi
  echo "No .NET runtime for $(uname -s) $(uname -m) in this folder (runtime/). Install .NET 10 (https://dot.net) and start again."
  exit 1
fi
exec "$web_dir/HNMO" ${cli:+"$@"}
