#!/usr/bin/env bash
# Decides which job groups in server-tests.yml are needed for a pull_request.
# Fail-safe: any error, non-PR event, or empty diff sets all outputs to true.
set -euo pipefail

write_outputs() {
  local need_test="$1"
  local need_pg="$2"
  local need_launcher="$3"
  if [ -n "${GITHUB_OUTPUT:-}" ]; then
    printf 'needs_test=%s\n' "$need_test" >> "$GITHUB_OUTPUT"
    printf 'needs_postgres=%s\n' "$need_pg" >> "$GITHUB_OUTPUT"
    printf 'needs_launcher=%s\n' "$need_launcher" >> "$GITHUB_OUTPUT"
  else
    printf 'needs_test=%s needs_postgres=%s needs_launcher=%s\n' "$need_test" "$need_pg" "$need_launcher"
  fi
}

decide_from_changed_files() {
  local changed_files="${1//$'\r'/}"
  if [ -z "$changed_files" ]; then
    echo "Empty diff; failing safe to run all server-tests jobs."
    write_outputs true true true
    return 0
  fi

  local need_test=false
  local need_pg=false
  local need_launcher=false

  local launcher_re='^(client/web/(bridge|launcher-tests|tray|hostwindow)/|server/src/(ClientLauncher|ClientLauncher\.Core|Startup|Web|Persistence|GameLogic|DataModel|PlugIns|Interfaces|AttributeSystem|Integrity|Security|Shared)|server/(src|tests)/Directory\.|server/src/HNMO\.sln$|\.github/workflows/server-tests\.yml$|client/web/tools/ci/server-tests-gate\.sh$)'
  local pg_skip_only_re='^(client/web/(launcher-tests|hostwindow|hostwindow-tests|tray|bridge)/|server/src/(ClientLauncher|ClientLauncher\.Core|ClientLauncher\.MacOs)/|server/tests/HNMO\.(ClientLauncher|Network|Pathfinding|AttributeSystem|ChatServer|ConnectServer|Dapr|PlugIns|RepoHygiene))'

  while IFS= read -r path; do
    [ -z "$path" ] && continue

    # test runs unless every changed file is strictly inside client/web/launcher-tests/
    if [[ ! "$path" =~ ^client/web/launcher-tests/ ]]; then
      need_test=true
    fi

    # postgres runs unless every changed file is outside server/ or in non-PG leaf projects
    if [[ ! "$path" =~ $pg_skip_only_re ]]; then
      need_pg=true
    fi

    # launcher + launcher-postgres run when launcher, bridge, tray, hostwindow, or shared server libs change
    if [[ "$path" =~ $launcher_re ]]; then
      need_launcher=true
    fi
  done <<< "$changed_files"

  echo "Path filter decision: needs_test=$need_test needs_postgres=$need_pg needs_launcher=$need_launcher"
  write_outputs "$need_test" "$need_pg" "$need_launcher"
}

main() {
  local event_name="${EVENT_NAME:-${GITHUB_EVENT_NAME:-}}"
  if [ "$event_name" != "pull_request" ]; then
    echo "Event '${event_name:-unknown}' always runs all server-tests jobs."
    write_outputs true true true
    return 0
  fi

  local changed_files=""
  if [ -n "${HNMO_CHANGED_FILES_FILE:-}" ]; then
    changed_files="$(cat -- "$HNMO_CHANGED_FILES_FILE")" || { write_outputs true true true; return 0; }
    decide_from_changed_files "$changed_files"
    return 0
  fi

  local head_sha="${HEAD_SHA:-${GITHUB_SHA:-HEAD}}"
  local base_sha=""
  if git rev-parse --verify -q "${head_sha}^2" >/dev/null 2>&1; then
    base_sha="$(git rev-parse "${head_sha}^1" 2>/dev/null || true)"
  else
    base_sha="${PR_BASE_SHA:-}"
  fi

  if [ -z "$base_sha" ]; then
    write_outputs true true true
    return 0
  fi

  git cat-file -e "${base_sha}^{commit}" 2>/dev/null || git fetch --no-tags --filter=blob:none --depth=1 origin "$base_sha" || { write_outputs true true true; return 0; }
  git cat-file -e "${head_sha}^{commit}" 2>/dev/null || git fetch --no-tags --filter=blob:none --depth=1 origin "$head_sha" || { write_outputs true true true; return 0; }

  changed_files="$(git -c core.quotePath=false diff --name-only --no-renames "$base_sha" "$head_sha")" || { write_outputs true true true; return 0; }
  decide_from_changed_files "$changed_files"
}

main "$@"
