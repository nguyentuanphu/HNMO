#!/usr/bin/env bash
# Extract a fresh HNMO installation without replacing an existing save.
set -euo pipefail

archive="${1:?Pass the bundled HNMO.zip}"
target="${2:?Pass the user installation path}"
if [ -x "$target/start-hnmo.sh" ]; then exit 0; fi

parent="$(dirname "$target")"
mkdir -p "$parent"
lock="$parent/.hnmo-install-lock"
stale_seconds="${HNMO_INSTALL_LOCK_STALE_SECONDS:-30}"
case "$stale_seconds" in ''|*[!0-9]*) stale_seconds=30 ;; esac

lock_mtime() {
  local p="$1" m=""
  if [ "$(uname -s)" = Darwin ]; then
    m="$(stat -f %m "$p" 2>/dev/null || true)"
  else
    m="$(stat -c %Y "$p" 2>/dev/null || true)"
  fi
  printf '%s' "$m"
}

lock_is_active() {
  local lock_pid="" cmd="" now="" mtime=""
  if [ -r "$lock/pid" ]; then
    read -r lock_pid < "$lock/pid" || true
    case "$lock_pid" in
      ''|*[!0-9]*|0) return 1 ;;
    esac
    if ! kill -0 "$lock_pid" 2>/dev/null; then
      return 1
    fi
    if command -v ps >/dev/null 2>&1; then
      cmd="$(ps -p "$lock_pid" -o args= 2>/dev/null || true)"
      if [ -n "$cmd" ]; then
        case "$cmd" in
          *install-user-folder*|*unzip*) return 0 ;;
          *) return 1 ;;
        esac
      fi
    fi
    return 0
  fi
  # No pid file yet (crash between mkdir and pid write, or older lock): treat as stale after grace period.
  mtime="$(lock_mtime "$lock")"
  case "$mtime" in ''|*[!0-9]*) return 1 ;; esac
  now="$(date +%s)"
  [ $((now - mtime)) -lt "$stale_seconds" ]
}

acquire_lock() {
  local attempt=1 stale_trash=""
  while [ "$attempt" -le 2 ]; do
    if mkdir "$lock" 2>/dev/null; then
      printf '%s\n' "$$" > "$lock/pid"
      return 0
    fi
    if lock_is_active; then
      echo "HNMO is already being installed. / HNMO đang được cài đặt." >&2
      return 1
    fi
    stale_trash="$parent/.hnmo-install-lock.stale.$$"
    if mv -- "$lock" "$stale_trash" 2>/dev/null; then
      echo "Removed stale installation lock at $lock. / Đã xóa khóa cài đặt cũ tại $lock." >&2
      rm -rf "$stale_trash"
    fi
    attempt=$((attempt + 1))
  done
  echo "HNMO is already being installed. / HNMO đang được cài đặt." >&2
  return 1
}

acquire_lock || exit 1
trap 'rm -rf "$lock"' EXIT
if [ -x "$target/start-hnmo.sh" ]; then exit 0; fi
if [ -e "$target" ] || [ -L "$target" ]; then
  echo "The HNMO folder already exists ($target). / Thư mục HNMO đã tồn tại ($target)." >&2
  exit 1
fi

unzip -q "$archive" -d "$lock"
test -x "$lock/HNMO/start-hnmo.sh"
mv -- "$lock/HNMO" "$target"
