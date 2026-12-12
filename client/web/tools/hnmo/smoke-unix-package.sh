#!/usr/bin/env bash
# Verify startup through the two desktop entry points using fresh saves.
#   smoke-unix-package.sh <artifact directory>   the .deb (Linux) or HNMO-macos.zip (macOS)
#   smoke-unix-package.sh --folder <HNMO folder> an unpacked per-OS package (I7), started with its own start-hnmo.sh
set -euo pipefail
folder_mode=
if [ "${1:-}" = --folder ]; then
  folder_mode=1
  shift
fi
artifacts="${1:?Pass the artifact directory (or --folder and the HNMO folder)}"
scratch="$(mktemp -d "${RUNNER_TEMP:-/tmp}/HNMO (test).XXXXXX")"

stage=platform
os="$(uname -s)"
machine="$(uname -m)"
printf '[smoke] platform os=%s machine=%s bash=%s\n' "$os" "$machine" "$BASH_VERSION"
if [ "$os" = Darwin ]; then
  folder="$HOME/Library/Application Support/HNMO"
else
  export XDG_DATA_HOME="$scratch/user"
  folder="$XDG_DATA_HOME/HNMO"
fi

check() {
  local name=$1 rc
  shift
  stage=$name
  printf '[smoke] START %s\n' "$name"
  if "$@"; then
    printf '[smoke] PASS %s rc=0\n' "$name"
  else
    rc=$?
    printf '[smoke] FAIL %s rc=%s\n' "$name" "$rc" >&2
    exit "$rc"
  fi
}

snapshot() {
  local file pid
  for file in "$folder/save/hnmo.pid" "$folder/save/server.pid" "$folder/save/database/postmaster.pid"; do
    if [ ! -r "$file" ]; then
      printf '[smoke] pidfile absent or unreadable: %s\n' "$file"
      continue
    fi
    pid=
    read -r pid < "$file" || true
    case "$pid" in
      ''|*[!0-9]*|0) printf '[smoke] invalid pidfile: %s\n' "$file" ;;
      *)
        printf '[smoke] pidfile=%s pid=%s\n' "$file" "$pid"
        ps -p "$pid" -o pid=,ppid=,stat=,comm= ||
          printf '[smoke] ps could not inspect pid=%s\n' "$pid"
        ;;
    esac
  done
}

cleanup() {
  local result=$? log stop_result=0 unset_result=0
  if [ "$result" != 0 ]; then
    printf '[smoke] pre-cleanup stage=%s rc=%s\n' "$stage" "$result" >&2
    snapshot
    for log in "$folder"/save/logs/*.log; do
      if [ -f "$log" ]; then
        printf '[smoke] tail %s\n' "$log"
        tail -n 50 "$log" || printf '[smoke] could not read %s\n' "$log" >&2
      fi
    done
  fi
  if [ -f "$folder/stop-hnmo.sh" ]; then
    "$folder/stop-hnmo.sh" || stop_result=$?
    printf '[smoke] cleanup stop rc=%s\n' "$stop_result"
  fi
  if [ "$os" = Darwin ] && [ -n "${HNMO_DEVELOPER_HUB+set}" ]; then
    launchctl unsetenv HNMO_DEVELOPER_HUB || unset_result=$?
    printf '[smoke] cleanup launchctl unsetenv rc=%s\n' "$unset_result"
  fi
  if [ "$result" = 0 ]; then result=$stop_result; fi
  exit "$result"
}

# An unpacked per-OS package (I7) is started in place: its folder is the HNMO folder.
if [ -n "$folder_mode" ]; then
  folder="$artifacts"
  check folder-has-start-script test -x "$folder/start-hnmo.sh"
fi

# Do not attach cleanup to an already existing user installation.
if [ "$os" = Darwin ] && [ -z "$folder_mode" ]; then check fresh-user-folder test ! -e "$folder"; fi
trap cleanup EXIT

if [ -n "$folder_mode" ]; then
  check launch-folder "$folder/start-hnmo.sh"
elif [ "$os" = Darwin ]; then
  check extract-macos-package ditto -x -k "$artifacts/HNMO-macos.zip" "$scratch"
  check verify-universal-launcher lipo "$scratch/Start HNMO.app/Contents/MacOS/start" -verify_arch arm64 x86_64
  check verify-app-signature codesign --verify --strict "$scratch/Start HNMO.app"
  # An app opened by Finder/open doesn't get this shell's environment: pass the test run's HNMO_DEVELOPER_HUB (CI sets
  # "off", so the test machine doesn't report to the real hub as a host) through launchd.
  if [ -n "${HNMO_DEVELOPER_HUB+set}" ]; then check configure-developer-hub launchctl setenv HNMO_DEVELOPER_HUB "$HNMO_DEVELOPER_HUB"; fi
  check open-finder-app open "$scratch/Start HNMO.app"
else
  check extract-linux-package dpkg-deb -x "$artifacts/HNMO-linux.deb" "$scratch/package"
  check validate-desktop-file desktop-file-validate "$scratch/package/usr/share/applications/hnmo.desktop"
  PATH="$scratch/package/usr/bin:$PATH" check launch-desktop-file gio launch "$scratch/package/usr/share/applications/hnmo.desktop"
fi

# Keep the existing readiness contract, including an unfollowed Admin redirect.
probe_http() {
  local name=$1 limit=$2 url=$3 code rc=0
  code="$(curl --max-time "$limit" -fsS "$url" -o /dev/null -w '%{http_code}')" || rc=$?
  printf '[smoke] HTTP %s url=%s status=%s curl_rc=%s\n' "$name" "$url" "${code:-000}" "$rc"
  return "$rc"
}

stage=readiness
printf '[smoke] START readiness timeout_s=720\n'
deadline=$((SECONDS + 720))
until probe_http web-ready 3 http://127.0.0.1:8080/index.html &&
      probe_http admin-ready 3 http://127.0.0.1:8095/ &&
      [ -f "$folder/save/database/PG_VERSION" ]; do
  if [ "$SECONDS" -ge "$deadline" ]; then
    printf '[smoke] FAIL readiness rc=1 (deadline expired)\n' >&2
    exit 1
  fi
  sleep 2
done
printf '[smoke] PASS readiness rc=0 (PG_VERSION exists)\n'

read_pg_version() {
  local rc
  pg_version="$(cat "$folder/save/database/PG_VERSION")" || { rc=$?; return "$rc"; }
  printf '[smoke] PG_VERSION=%q\n' "$pg_version"
}

check read-pg-version read_pg_version
check assert-pg-major test "$pg_version" = 16
stage=select-runtime
case "$os-$machine" in
  Darwin-arm64) rid=osx-arm64 ;;
  Darwin-x86_64) rid=osx-x64 ;;
  Linux-aarch64) rid=linux-arm64 ;;
  Linux-x86_64) rid=linux-x64 ;;
  *) printf '[smoke] FAIL select-runtime rc=1 (unsupported runner)\n' >&2; exit 1 ;;
esac
pg_bin="$folder/postgres/$rid/bin"
printf '[smoke] PASS select-runtime rc=0 rid=%s pg_bin=%s\n' "$rid" "$pg_bin"

# The postmaster itself proves which PostgreSQL runs. launcher.log cannot: it rolls to a .gz at Sydney midnight
# (RollingLogWriter), so a run that crosses it no longer has the start-up line in the active file.
postgres_process_is_bundled() {
  local pidfile="$folder/save/database/postmaster.pid" pid command
  read -r pid < "$pidfile" || return 1
  case "$pid" in ''|*[!0-9]*|0) return 1 ;; esac
  command="$(ps -p "$pid" -o command=)" || return 1
  printf '[smoke] postmaster pid=%s command=%s\n' "$pid" "$command"
  case "$command" in "$pg_bin/postgres"*) return 0 ;; *) return 1 ;; esac
}

check bundled-postgres-process postgres_process_is_bundled
check bundled-pg-ctl-status "$pg_bin/pg_ctl" status -D "$folder/save/database"
check bundled-pg-dump-version "$pg_bin/pg_dump" --version

# A redirect can hide a missing asset. Require a direct HTTP 200 for each file.
asset_http() {
  local path=$1 status rc
  status="$(curl --max-time 5 -fsS "http://127.0.0.1:8080$path" -o /dev/null -w '%{http_code}')" || {
    rc=$?
    printf '[smoke] asset=%s status=%s curl_rc=%s\n' "$path" "${status:-000}" "$rc"
    return "$rc"
  }
  printf '[smoke] asset=%s status=%s curl_rc=0\n' "$path" "$status"
  test "$status" = 200
}

for path in \
  /data/World74/EncTerrain74.att \
  /data/World75/EncTerrain75.att \
  /data/World75/EncTerrain75.map \
  /data/World75/EncTerrain75.obj \
  /data/World75/TerrainHeight.OZB \
  /data/Interface/RmlUi/reconnect_dialog.rml \
  /data/Interface/RmlUi/themes/legacy/reconnect_dialog.rcss \
  /data/Interface/RmlUi/themes/legacy/base.rcss \
  /data/Interface/RmlUi/themes/legacy/tokens.ini \
  /data/Interface/RmlUi/server_select.rml \
  /data/Interface/RmlUi/themes/legacy/server_select.rcss \
  /data/Interface/RmlUi/char_sel_main.rml \
  /data/Interface/RmlUi/themes/legacy/char_sel_main.rcss; do
  check "web-asset $path" asset_http "$path"
done

echo "HNMO game, admin panel and bundled database started on $rid."
