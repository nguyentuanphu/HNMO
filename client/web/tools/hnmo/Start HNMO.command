#!/usr/bin/env bash
# macOS Finder double-click launcher: changes to the HNMO folder and runs start-hnmo.sh.
set -uo pipefail
cd "$(dirname "$0")"
status=0
if [ ! -t 1 ] && [ -z "${HNMO_GUI:-}" ]; then
  export HNMO_GUI=1
fi
./start-hnmo.sh "$@" || status=$?
# Exit code 75: an update HNMO can't go back from by itself (start-hnmo.sh printed why); Finder shows no Terminal output.
if [ "$status" -eq 75 ]; then
  "${HNMO_OSASCRIPT:-/usr/bin/osascript}" -e 'display alert "HNMO did not start / HNMO chưa khởi động" message "HNMO could not go back from an update by itself. Open save/logs/update.log in the HNMO folder: it says what to do. / HNMO không tự quay lại được từ một bản cập nhật. Mở save/logs/update.log trong thư mục HNMO để xem cách xử lý." giving up after 60' >/dev/null 2>&1 || true
fi
exit "$status"
