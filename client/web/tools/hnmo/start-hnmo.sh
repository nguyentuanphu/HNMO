#!/usr/bin/env bash
# Starts HNMO: the save game database, the game server with its admin panel, and the web game.
# No browser is opened automatically (console-only progress and sign-up / control addresses).
# Silent background mode by default (owner's choice: no Terminal window stays open); stop with
# ./stop-hnmo.sh or "Stop HNMO" in the admin panel.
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
# Before you install an HNMO older than 1.0.9 (HNMO must be running): puts the Season 6.3 data back where it looks for it.
#   ./start-hnmo.sh --move-world-data-back
# Gets the game data back after a restore or an update that stopped halfway (HNMO must be running):
#   ./start-hnmo.sh --rescue
cli=""
case "${1:-}" in
  --create-admin|--reset-admin-password|--move-world-data-back|--rescue) cli=1 ;;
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

print_host_signup_urls() {
  local admin_port token frag admin_url
  admin_port="$(sed -n 's/.*"AdminPort"[[:space:]]*:[[:space:]]*\([0-9]*\).*/\1/p' save/hnmo-settings.json 2>/dev/null | head -1)"
  admin_port="${admin_port:-8095}"
  admin_url="http://127.0.0.1:$admin_port/create-host-account"
  token=""
  if [ -r save/host-setup.token ]; then
    token="$(tr -d '[:space:]' < save/host-setup.token 2>/dev/null || true)"
  fi
  frag=""
  if [ -n "$token" ]; then
    frag="#host=$token"
  fi
  echo "Sign up as host (Google-first, or offline host link on the page): ${admin_url}${frag}"
  echo "Offline host sign-up: ${admin_url}?offline=1${frag}"
}

if [ -z "$foreground" ]; then
  mkdir -p save/logs
  if [ -f save/hnmo.pid ]; then
    existing_pid="$(tr -d '[:space:]' < save/hnmo.pid 2>/dev/null || true)"
    if [ -n "$existing_pid" ] && kill -0 "$existing_pid" 2>/dev/null; then
      echo "HNMO is already running (PID $existing_pid). Run ./stop-hnmo.sh to stop it."
      echo "HNMO đang chạy sẵn (PID $existing_pid). Dùng ./stop-hnmo.sh nếu muốn tắt."
      if [ -f save/host-account-ready.json ]; then
        admin_port="$(sed -n 's/.*"AdminPort"[[:space:]]*:[[:space:]]*\([0-9]*\).*/\1/p' save/hnmo-settings.json 2>/dev/null | head -1)"
        admin_port="${admin_port:-8095}"
        echo "Admin panel: http://127.0.0.1:$admin_port/server-control"
      else
        print_host_signup_urls
      fi
      exit 0
    fi
  fi
  prev_token=""
  if [ -r save/host-setup.token ]; then
    prev_token="$(tr -d '[:space:]' < save/host-setup.token 2>/dev/null || true)"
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
  if [ ! -f save/host-account-ready.json ]; then
    wait_secs="${HNMO_TOKEN_WAIT_SECONDS:-15}"
    case "$wait_secs" in ''|*[!0-9]*) wait_secs=15 ;; esac
    wait_ticks=$(( wait_secs * 2 ))
    token_ready=""
    while [ "$wait_ticks" -gt 0 ] && kill -0 "$child" 2>/dev/null; do
      if [ -r save/host-setup.token ]; then
        cur_token="$(tr -d '[:space:]' < save/host-setup.token 2>/dev/null || true)"
        if [ -n "$cur_token" ] && { [ -z "$prev_token" ] || [ "$cur_token" != "$prev_token" ] || [ save/host-setup.token -nt save/hnmo.pid ]; }; then
          token_ready=1
          break
        fi
      fi
      sleep 0.5
      wait_ticks=$((wait_ticks - 1))
    done
    if [ -n "$token_ready" ]; then
      print_host_signup_urls
    else
      echo "Sign-up link is not ready yet; run ./start-hnmo.sh again in a few seconds to print it."
      echo "Liên kết đăng ký chưa sẵn sàng; hãy chạy lại ./start-hnmo.sh sau vài giây để hiển thị."
    fi
  fi
  echo "HNMO is starting in the background (no browser opens automatically). Check save/logs/console.log for progress and the sign-up / admin address."
  echo "Log: the admin panel's \"Server log\" (or save/logs). Stop: \"Stop HNMO\" there, or ./stop-hnmo.sh."
  echo "HNMO đang khởi động chạy nền (không tự mở trình duyệt). Xem tiến trình và địa chỉ đăng ký trong save/logs/console.log. Tắt: \"Tắt HNMO\" trong admin panel, hoặc ./stop-hnmo.sh."
  exit 0
fi

if [ -z "$cli" ]; then
echo "HNMO is starting. Please wait: the first start creates the save game database and can take"
echo "several minutes (later starts take about a minute). Each step is shown here; keep this window open."
echo "A bar with a percentage shows how far the start is. When it says \"HNMO is ready\", the last lines"
echo "name the address to open (no browser opens automatically; copy that address into your browser)."
if [ ! -f save/host-account-ready.json ]; then
  echo "Run ./start-hnmo.sh in another terminal once started to print the sign-up URL with the host token."
fi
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
