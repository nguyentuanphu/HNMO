#!/usr/bin/env bash
# Starts HNMO: the save game database, the game server with its admin panel, and the web game.
# No browser is opened automatically (console-only progress and sign-up / control addresses).
# Silent background mode by default (owner's choice: no Terminal window stays open); stop with
# ./stop-hnmo.sh or "Stop HNMO" in the admin panel.
# Visible console mode: pass --foreground (or --window / --console) or set "ConsoleWindow": true
# in save/hnmo-settings.json (or HNMO_FOREGROUND=1 / HNMO_WINDOW=1).
set -euo pipefail
cd "$(dirname "$0")"
APP_DIR="."
if [ -d app/web ]; then APP_DIR="app"; fi
DATA_DIR="save"
if [ ! -d save ] && [ -d app/web ]; then DATA_DIR="data"; fi
if [ ! -d Data/Monsters ] && [ ! -d Data/packs ] && [ ! -d app/Data/Monsters ] && [ ! -d app/Data/packs ] && [ ! -d data/packs ]; then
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
gui_mode="${HNMO_GUI:-}"
if [ -n "$cli" ]; then foreground=1; fi
for arg in "$@"; do
  case "$arg" in
    --foreground|--window|--console) foreground=1 ;;
    --gui) gui_mode=1 ;;
  esac
done
unset HNMO_GUI
if [ -z "$foreground" ] && [ -f "$DATA_DIR/hnmo-settings.json" ] && grep -qiE '"ConsoleWindow"[[:space:]]*:[[:space:]]*true' "$DATA_DIR/hnmo-settings.json" 2>/dev/null; then
  foreground=1
fi

# The admin panel's port: of the season which runs (HNMO writes "s9 8096" there), otherwise from the settings.
read_admin_port() {
  local port
  port="$(sed -n 's/^[a-z0-9]* \([0-9][0-9]*\)$/\1/p' "$DATA_DIR/primary-season" 2>/dev/null | head -1 || true)"
  if [ -z "$port" ]; then
    port="$(sed -n 's/.*"AdminPort"[[:space:]]*:[[:space:]]*\([0-9]*\).*/\1/p' "$DATA_DIR/hnmo-settings.json" 2>/dev/null | head -1 || true)"
  fi
  echo "${port:-8095}"
}

print_host_signup_urls() {
  local admin_port token frag admin_url
  admin_port="$(read_admin_port)"
  admin_url="http://127.0.0.1:$admin_port/create-host-account"
  token=""
  if [ -r "$DATA_DIR/host-setup.token" ]; then
    token="$(tr -d '[:space:]' < "$DATA_DIR/host-setup.token" 2>/dev/null || true)"
  fi
  frag=""
  if [ -n "$token" ]; then
    frag="#host=$token"
  fi
  echo "Sign up as host (Google-first, or offline host link on the page): ${admin_url}${frag}"
  echo "Offline host sign-up: ${admin_url}?offline=1${frag}"
}

escape_applescript_string() {
  local s="${1:-}"
  s="${s//$'\r'/ }"
  s="${s//$'\n'/ }"
  s="${s//$'\t'/ }"
  s="$(printf '%s' "$s" | tr -d '\000-\010\013\014\016-\037')"
  s="${s//\\/\\\\}"
  s="${s//\"/\\\"}"
  printf '%s' "$s"
}

detect_is_vi() {
  case "${LC_ALL:-${LC_MESSAGES:-${LANG:-}}}" in
    vi*) return 0 ;;
  esac
  if [ -z "${LC_ALL:-}${LC_MESSAGES:-}${LANG:-}" ] && [ "$(uname -s)" = "Darwin" ]; then
    local defaults_bin="${HNMO_DEFAULTS_BIN:-defaults}" first_lang=""
    if command -v "$defaults_bin" >/dev/null 2>&1 || [ -x "$defaults_bin" ]; then
      first_lang="$("$defaults_bin" read -g AppleLanguages 2>/dev/null | grep -E '[A-Za-z]' | head -n 1 | sed -n 's/^[[:space:]]*"\{0,1\}\([A-Za-z_-]*\).*/\1/p' || true)"
      case "$first_lang" in
        vi|vi-*|vi_*) return 0 ;;
      esac
    fi
  fi
  return 1
}

normalize_path_for_match() {
  local p="${1:-}"
  if [ "$(uname -s)" = "Darwin" ] && [ -x /usr/bin/perl ]; then
    /usr/bin/perl -MEncode -MUnicode::Normalize -e '
      binmode(STDOUT, ":utf8");
      my $s = Encode::decode("UTF-8", $ARGV[0], Encode::FB_DEFAULT);
      print NFD($s);
    ' "$p" 2>/dev/null || printf '%s' "$p"
    return 0
  fi
  printf '%s' "$p"
}

show_gui_ready_dialog() {
  local admin_port token frag target_url primary_btn later_btn title msg fallback_notice is_vi
  admin_port="$(read_admin_port)"
  is_vi=""
  if detect_is_vi; then is_vi=1; fi
  title="HNMO"
  if [ -n "$is_vi" ]; then
    later_btn="Để sau"
  else
    later_btn="Later"
  fi
  if [ -f save/host-account-ready.json ]; then
    target_url="http://127.0.0.1:$admin_port/server-control"
    if [ -n "$is_vi" ]; then
      primary_btn="Mở trang quản trị"
      msg="HNMO đang chạy. Mở trang quản trị để quản lý server?"
      if [ "$(uname -s)" = "Darwin" ]; then
        fallback_notice="HNMO đang chạy. Mở ~/Library/Application Support/HNMO/save/logs/console.log hoặc chạy ./start-hnmo.sh trong Terminal để xem địa chỉ trang quản trị."
      else
        fallback_notice="HNMO đang chạy. Hãy chạy 'hnmo' trong terminal để xem địa chỉ trang quản trị."
      fi
    else
      primary_btn="Open admin panel"
      msg="HNMO is running. Open the admin panel to manage your server?"
      if [ "$(uname -s)" = "Darwin" ]; then
        fallback_notice="HNMO is running. Open ~/Library/Application Support/HNMO/save/logs/console.log or run ./start-hnmo.sh in Terminal to see the admin panel address."
      else
        fallback_notice="HNMO is running. Run 'hnmo' in a terminal to see the admin panel address."
      fi
    fi
  else
    token=""
    if [ -r save/host-setup.token ]; then
      token="$(tr -d '[:space:]' < save/host-setup.token 2>/dev/null || true)"
    fi
    frag=""
    if [ -n "$token" ]; then
      frag="#host=$token"
    fi
    target_url="http://127.0.0.1:$admin_port/create-host-account${frag}"
    if [ -n "$is_vi" ]; then
      primary_btn="Đăng ký làm chủ server"
      msg="HNMO đang chạy. Đăng ký làm chủ server để hoàn tất thiết lập (Google hoặc tài khoản ngoại tuyến)."
      if [ "$(uname -s)" = "Darwin" ]; then
        fallback_notice="HNMO đang chạy. Mở ~/Library/Application Support/HNMO/save/logs/console.log hoặc chạy ./start-hnmo.sh trong Terminal để xem liên kết đăng ký chủ server."
      else
        fallback_notice="HNMO đang chạy. Hãy chạy 'hnmo' trong terminal để xem liên kết đăng ký chủ server."
      fi
    else
      primary_btn="Sign up as host"
      msg="HNMO is running. Sign up as host to finish setup (Google or offline account)."
      if [ "$(uname -s)" = "Darwin" ]; then
        fallback_notice="HNMO is running. Open ~/Library/Application Support/HNMO/save/logs/console.log or run ./start-hnmo.sh in Terminal to print your host sign-up link."
      else
        fallback_notice="HNMO is running. Run 'hnmo' in a terminal to print your host sign-up link."
      fi
    fi
  fi

  local osascript_bin="${HNMO_OSASCRIPT:-}"
  if [ -n "$osascript_bin" ] || { [ "$(uname -s)" = "Darwin" ] && command -v osascript >/dev/null 2>&1; }; then
    osascript_bin="${osascript_bin:-osascript}"
    local choice esc_msg esc_title esc_later esc_primary
    esc_msg="$(escape_applescript_string "$msg")"
    esc_title="$(escape_applescript_string "$title")"
    esc_later="$(escape_applescript_string "$later_btn")"
    esc_primary="$(escape_applescript_string "$primary_btn")"
    choice="$("$osascript_bin" -e "button returned of (display dialog \"$esc_msg\" with title \"$esc_title\" buttons {\"$esc_later\", \"$esc_primary\"} default button \"$esc_primary\" cancel button \"$esc_later\" giving up after 60)" 2>/dev/null || true)"
    if [ "$choice" = "$primary_btn" ]; then
      "${HNMO_OPEN_BIN:-open}" "$target_url" >/dev/null 2>&1 || true
    fi
    return 0
  fi

  local zenity_bin="${HNMO_ZENITY:-zenity}"
  local kdialog_bin="${HNMO_KDIALOG:-kdialog}"
  local notify_bin="${HNMO_NOTIFY_SEND:-notify-send}"
  local xdg_open_bin="${HNMO_XDG_OPEN:-xdg-open}"
  if command -v "$zenity_bin" >/dev/null 2>&1; then
    if "$zenity_bin" --question --title="$title" --text="$msg" --ok-label="$primary_btn" --cancel-label="$later_btn" >/dev/null 2>&1; then
      "$xdg_open_bin" "$target_url" >/dev/null 2>&1 || true
    fi
  elif command -v "$kdialog_bin" >/dev/null 2>&1; then
    if "$kdialog_bin" --title "$title" --yesno "$msg" --yes-label "$primary_btn" --no-label "$later_btn" >/dev/null 2>&1; then
      "$xdg_open_bin" "$target_url" >/dev/null 2>&1 || true
    fi
  elif command -v "$notify_bin" >/dev/null 2>&1; then
    "$notify_bin" "$title" "$fallback_notice" >/dev/null 2>&1 || true
  fi
}

is_admin_ready() {
  local port="$1"
  local curl_bin="${HNMO_CURL:-curl}"
  local wget_bin="${HNMO_WGET:-wget}"
  local nc_bin="${HNMO_NC:-nc}"
  if command -v "$curl_bin" >/dev/null 2>&1; then
    "$curl_bin" -sf "http://127.0.0.1:$port/" >/dev/null 2>&1
    return $?
  elif command -v "$wget_bin" >/dev/null 2>&1; then
    "$wget_bin" -qO- "http://127.0.0.1:$port/" >/dev/null 2>&1
    return $?
  elif command -v "$nc_bin" >/dev/null 2>&1; then
    "$nc_bin" -z 127.0.0.1 "$port" >/dev/null 2>&1
    return $?
  elif command -v python3 >/dev/null 2>&1; then
    python3 -c "import socket,sys; s=socket.socket(); s.settimeout(1); sys.exit(0 if s.connect_ex(('127.0.0.1', int(sys.argv[1])))==0 else 1)" "$port" 2>/dev/null
    return $?
  else
    (exec 3<>"/dev/tcp/127.0.0.1/$port") >/dev/null 2>&1
    return $?
  fi
}

show_gui_error_dialog() {
  local title msg osascript_bin zenity_bin kdialog_bin notify_bin
  title="HNMO"
  msg="${1:-}"
  if [ -z "$msg" ]; then
    if [ "$(uname -s)" = "Darwin" ]; then
      msg="HNMO did not become ready in time or stopped during start. Check ~/Library/Application Support/HNMO/save/logs/console.log (in Finder press Cmd+Shift+G and paste it) for details. / HNMO chưa sẵn sàng kịp hoặc đã dừng khi khởi động. Xem ~/Library/Application Support/HNMO/save/logs/console.log (trong Finder nhấn Cmd+Shift+G rồi dán đường dẫn này) để biết chi tiết."
    else
      msg="HNMO did not become ready in time or stopped during start. Check save/logs/console.log for details. / HNMO chưa sẵn sàng kịp hoặc đã dừng khi khởi động. Xem save/logs/console.log để biết chi tiết."
    fi
  fi
  osascript_bin="${HNMO_OSASCRIPT:-}"
  if [ -n "$osascript_bin" ] || { [ "$(uname -s)" = "Darwin" ] && command -v osascript >/dev/null 2>&1; }; then
    osascript_bin="${osascript_bin:-osascript}"
    local esc_title esc_msg
    esc_title="$(escape_applescript_string "$title")"
    esc_msg="$(escape_applescript_string "$msg")"
    "$osascript_bin" -e "display alert \"$esc_title\" message \"$esc_msg\" giving up after 60" >/dev/null 2>&1 || true
    return 0
  fi

  zenity_bin="${HNMO_ZENITY:-zenity}"
  kdialog_bin="${HNMO_KDIALOG:-kdialog}"
  notify_bin="${HNMO_NOTIFY_SEND:-notify-send}"
  if command -v "$zenity_bin" >/dev/null 2>&1; then
    "$zenity_bin" --error --title="$title" --text="$msg" >/dev/null 2>&1 || true
  elif command -v "$kdialog_bin" >/dev/null 2>&1; then
    "$kdialog_bin" --title "$title" --error "$msg" >/dev/null 2>&1 || true
  elif command -v "$notify_bin" >/dev/null 2>&1; then
    "$notify_bin" "$title" "$msg" >/dev/null 2>&1 || true
  fi
}

# With a screen, the host window starts HNMO and shows the start, the sign-up and every problem. When it can't open
# or fails (no screen it can use, a missing system library, a faulty graphics driver), the dialogs below take its place.
host_window="${HNMO_HOST_WINDOW:-launcher/HNMO.HostWindow}"
if [ "$gui_mode" = "1" ] && [ -z "$foreground" ] && [ -x "$host_window" ] && [ -n "${DISPLAY:-}${WAYLAND_DISPLAY:-}" ]; then
  mkdir -p save/logs
  if "$host_window" "$(pwd -P)" > save/logs/window.log 2>&1; then exit 0; fi
fi

# After a restart of the computer the number in save/hnmo.pid can be another program's: HNMO's own runs in this folder.
pid_is_this_hnmo() {
  local place here_dir cmd="" norm_place="" norm_here="" norm_cmd=""
  here_dir="$(pwd -P)"
  if [ -d "/proc/$1" ]; then
    place="$(readlink "/proc/$1/cwd" 2>/dev/null || true)"
    [ -n "$place" ] || return 0 # a system which doesn't tell
    case "$place/" in "$here_dir"/*) return 0 ;; esac
    return 1
  fi
  if [ "$(uname -s)" = "Darwin" ]; then
    norm_here="$(normalize_path_for_match "$here_dir")"
    if command -v lsof >/dev/null 2>&1; then
      place="$(env -u LC_ALL LC_CTYPE=UTF-8 lsof -a -p "$1" -d cwd -Fn 2>/dev/null | sed -n 's/^n//p' | head -n 1 || true)"
    fi
    if command -v ps >/dev/null 2>&1; then
      cmd="$(env -u LC_ALL LC_CTYPE=UTF-8 ps -p "$1" -o args= 2>/dev/null || ps -p "$1" -o args= 2>/dev/null || true)"
    fi
    if [ -n "$place" ]; then
      norm_place="$(normalize_path_for_match "$place")"
      case "$norm_place/" in
        "$norm_here"/*)
          if [ -z "$cmd" ]; then return 0; fi
          case "$cmd" in
            *start-hnmo.sh*|*HNMO.dll*|*/HNMO*|*HNMO\ *) return 0 ;;
            *) return 1 ;;
          esac
          ;;
        *) return 1 ;;
      esac
    fi
    if [ -n "$cmd" ]; then
      norm_cmd="$(normalize_path_for_match "$cmd")"
      case "$norm_cmd" in
        *"$norm_here"*)
          case "$cmd" in
            *start-hnmo.sh*|*HNMO.dll*|*/HNMO*|*HNMO\ *) return 0 ;;
            *) return 1 ;;
          esac
          ;;
        *) return 1 ;;
      esac
    fi
    # Neither lsof nor ps could inspect this PID (rare); keep conservative fallback.
    return 0
  fi
  place="$(readlink "/proc/$1/cwd" 2>/dev/null || true)"
  [ -n "$place" ] || return 0 # a system which doesn't tell
  case "$place/" in "$here_dir"/*) return 0 ;; esac
  return 1
}

# HNMO which was stopped a moment ago keeps its number until the system has cleared it away. It is waited for: a restart
# would otherwise find HNMO "already running" and start nothing.
pid_is_ending() {
  if [ -e /proc/self/exe ]; then
    [ -z "$(readlink "/proc/$1/exe" 2>/dev/null || true)" ]
  else
    case "$(ps -p "$1" -o state= 2>/dev/null || true)" in *Z*) return 0 ;; esac
    return 1
  fi
}
pid_runs() {
  local ticks=50
  while kill -0 "$1" 2>/dev/null; do
    pid_is_ending "$1" || return 0
    ticks=$((ticks - 1))
    [ "$ticks" -gt 0 ] || return 1 # ended, only not cleared away
    sleep 0.1
  done
  return 1
}

if [ -z "$foreground" ]; then
  mkdir -p save/logs
  if [ -f save/hnmo.pid ]; then
    existing_pid="$(tr -d '[:space:]' < save/hnmo.pid 2>/dev/null || true)"
    if [ -n "$existing_pid" ] && pid_runs "$existing_pid" && pid_is_this_hnmo "$existing_pid"; then
      echo "HNMO is already running (PID $existing_pid). Run ./stop-hnmo.sh to stop it."
      echo "HNMO đang chạy sẵn (PID $existing_pid). Dùng ./stop-hnmo.sh nếu muốn tắt."
      if [ -f save/host-account-ready.json ]; then
        admin_port="$(read_admin_port)"
        echo "Admin panel: http://127.0.0.1:$admin_port/server-control"
      else
        print_host_signup_urls
      fi
      if [ "$gui_mode" = "1" ]; then
        show_gui_ready_dialog
      fi
      exit 0
    fi
  fi
  prev_token=""
  if [ -r save/host-setup.token ]; then
    prev_token="$(tr -d '[:space:]' < save/host-setup.token 2>/dev/null || true)"
  fi
  : > save/logs/console.log # what the start before said doesn't count for this one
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
  # A start that can't read the host's settings file stops at once with exit code 77 and names the file: wait until HNMO
  # says that it has read the file (at most 25 s: it waits up to 15 s for a file another program holds), or tell why here.
  if [ -f save/hnmo-settings.json ]; then
    ticks=125
    while [ "$ticks" -gt 0 ] && kill -0 "$child" 2>/dev/null && ! grep -q 'HNMO: settings read' save/logs/console.log 2>/dev/null; do sleep 0.2; ticks=$((ticks - 1)); done
    if ! kill -0 "$child" 2>/dev/null; then
      status=0
      wait "$child" || status=$?
      if [ "$status" -eq 77 ]; then
        rm -f save/hnmo.pid
        grep 'hnmo-settings\.json' save/logs/console.log 2>/dev/null | tail -n 1 >&2 || true
        if [ "$gui_mode" = "1" ]; then
          if [ "$(uname -s)" = "Darwin" ]; then
            show_gui_error_dialog "HNMO did not start: it can't read its settings file ~/Library/Application Support/HNMO/save/hnmo-settings.json. The file was not changed. What to do: ~/Library/Application Support/HNMO/save/logs/launcher.log (in Finder press Cmd+Shift+G and paste it). / HNMO chưa khởi động: không đọc được tệp cài đặt ~/Library/Application Support/HNMO/save/hnmo-settings.json. Tệp không bị thay đổi. Cách xử lý: xem ~/Library/Application Support/HNMO/save/logs/launcher.log (trong Finder nhấn Cmd+Shift+G rồi dán đường dẫn này)."
          else
            show_gui_error_dialog "HNMO did not start: it can't read its settings file save/hnmo-settings.json. The file was not changed. What to do: save/logs/launcher.log. / HNMO chưa khởi động: không đọc được tệp cài đặt save/hnmo-settings.json. Tệp không bị thay đổi. Cách xử lý: xem save/logs/launcher.log."
          fi
        fi
        exit 77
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
  if [ "$gui_mode" = "1" ]; then
    gui_ready=""
    if [ -n "${HNMO_SKIP_READY_WAIT:-}" ]; then
      if kill -0 "$child" 2>/dev/null; then gui_ready=1; fi
    else
      admin_port="$(read_admin_port)"
      gui_wait="${HNMO_GUI_WAIT_SECONDS:-300}"
      case "$gui_wait" in ''|*[!0-9]*) gui_wait=300 ;; esac
      gui_ticks=$(( gui_wait * 2 ))
      while [ "$gui_ticks" -gt 0 ] && kill -0 "$child" 2>/dev/null; do
        admin_port="$(read_admin_port)"
        if is_admin_ready "$admin_port"; then
          gui_ready=1
          break
        fi
        sleep 0.5
        gui_ticks=$((gui_ticks - 1))
      done
    fi
    if [ -n "$gui_ready" ] && kill -0 "$child" 2>/dev/null; then
      show_gui_ready_dialog
    else
      show_gui_error_dialog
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
echo "A bar with a percentage shows how far the start is. When it reaches 100%, the last lines"
echo "name the address to open (no browser opens automatically; copy that address into your browser)."
if [ ! -f save/host-account-ready.json ]; then
  echo "Run ./start-hnmo.sh in another terminal once started to print the sign-up URL with the host token."
fi
echo
fi
cd "$APP_DIR/web"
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
app_dir="$(cd .. && pwd -P)"
if [ "$APP_DIR" = "app" ]; then
  root_dir="$(cd ../.. && pwd -P)"
else
  root_dir="$app_dir"
fi
if [ -z "${DOTNET_BUNDLE_EXTRACT_BASE_DIR:-}" ]; then
  mkdir -p "$root_dir/$DATA_DIR/bundle-extract"
  export DOTNET_BUNDLE_EXTRACT_BASE_DIR="$root_dir/$DATA_DIR/bundle-extract"
fi
if [ -f HNMO.dll ]; then
  if [ -n "$rid" ] && [ -x "$app_dir/runtime/$rid/dotnet" ]; then
    export DOTNET_ROOT="$app_dir/runtime/$rid"
    exec "$app_dir/runtime/$rid/dotnet" "$web_dir/HNMO.dll" ${cli:+"$@"}
  fi
  if command -v dotnet >/dev/null; then exec dotnet "$web_dir/HNMO.dll" ${cli:+"$@"}; fi
  echo "No .NET runtime for $(uname -s) $(uname -m) in this folder (runtime/). Install .NET 10 (https://dot.net) and start again."
  exit 1
fi
exec "$web_dir/HNMO" ${cli:+"$@"}
