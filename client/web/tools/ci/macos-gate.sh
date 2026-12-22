#!/usr/bin/env bash
# Decides whether macOS jobs are needed for a workflow run (writes needs_macos=true|false to GITHUB_OUTPUT).
# Fail-safe: any error computing the diff or an empty changed-files list on pull_request sets needs_macos=true.
set -euo pipefail

MACOS_PATH_RE='^(client/src/|client/tests/|client/CMake|client/cmake/|client/ClientLibrary/|client/ConstantsReplacer/|client/tools/ResxGen/|\.gitmodules$|client/web/tools/|VERSION$|LICENSE|client/web/bridge/|client/web/tray/|client/web/launcher-tests/|server/src/ClientLauncher/|server/src/ClientLauncher\.Core/|server/src/ClientLauncher\.MacOs/|server/src/Security/|server/src/Integrity/|server/src/Native/|server/src/Network/|server/src/PlugIns(\.Generators)?/|server/(src|tests)/Directory\.[A-Za-z]+\.(props|targets)$|server/tests/HNMO\.ClientLauncher|server/src/HNMO\.sln$|\.github/workflows/(hnmo-package|desktop-client)\.yml$)'

write_output() {
  local value="$1"
  if [ -n "${GITHUB_OUTPUT:-}" ]; then
    printf 'needs_macos=%s\n' "$value" >> "$GITHUB_OUTPUT"
  else
    printf 'needs_macos=%s\n' "$value"
  fi
}

decide_from_changed_files() {
  local changed_files="${1//$'\r'/}"
  if [ -z "$changed_files" ]; then
    echo "needs_macos=true (empty diff; failing safe to run macOS jobs)."
    write_output true
    return 0
  fi
  if grep -Eq "$MACOS_PATH_RE" <<<"$changed_files"; then
    echo "needs_macos=true (matching PR paths):"
    grep -E -m 50 "$MACOS_PATH_RE" <<<"$changed_files" || true
    write_output true
  else
    echo "needs_macos=false (no macOS-relevant paths touched; skipping macOS jobs for this PR)."
    write_output false
  fi
}

main() {
  local event_name="${EVENT_NAME:-${GITHUB_EVENT_NAME:-}}"
  if [ "$event_name" != "pull_request" ]; then
    echo "Event '${event_name:-unknown}' always runs macOS jobs."
    write_output true
    return 0
  fi

  local changed_files=""
  if [ -n "${HNMO_CHANGED_FILES_FILE:-}" ]; then
    if ! changed_files="$(cat -- "$HNMO_CHANGED_FILES_FILE")"; then
      echo "needs_macos=true (failed reading changed-files input; failing safe)." >&2
      write_output true
      return 0
    fi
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
    echo "needs_macos=true (could not determine PR base SHA; failing safe)." >&2
    write_output true
    return 0
  fi

  if ! git cat-file -e "${base_sha}^{commit}" 2>/dev/null; then
    if ! git fetch --no-tags --filter=blob:none --depth=1 origin "$base_sha"; then
      echo "needs_macos=true (git fetch base failed; failing safe)." >&2
      write_output true
      return 0
    fi
  fi
  if ! git cat-file -e "${head_sha}^{commit}" 2>/dev/null; then
    if ! git fetch --no-tags --filter=blob:none --depth=1 origin "$head_sha"; then
      echo "needs_macos=true (git fetch head failed; failing safe)." >&2
      write_output true
      return 0
    fi
  fi

  if ! changed_files="$(git -c core.quotePath=false diff --name-only --no-renames "$base_sha" "$head_sha")"; then
    echo "needs_macos=true (git diff failed; failing safe)." >&2
    write_output true
    return 0
  fi

  decide_from_changed_files "$changed_files"
}

main "$@"
