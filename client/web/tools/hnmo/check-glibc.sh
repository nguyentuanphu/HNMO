#!/usr/bin/env bash
set -euo pipefail

# Scans all ELF binaries/shared libraries in <dir> for GLIBC_* symbol versions
# exceeding --max (default 2.34). Fails if any ELF requires a newer GLIBC.

MAX_VER="2.34"
SELF_TEST=0
TARGET_DIR=""

while [ $# -gt 0 ]; do
  case "$1" in
    --max)
      MAX_VER="${2:?missing version for --max}"
      shift 2
      ;;
    --self-test)
      SELF_TEST=1
      shift
      ;;
    -*)
      echo "Unknown option: $1" >&2
      exit 2
      ;;
    *)
      TARGET_DIR="$1"
      shift
      ;;
  esac
done

version_gt() {
  local a="$1" b="$2"
  local IFS=.
  local -a pa=($a) pb=($b)
  local len=${#pa[@]}
  if [ ${#pb[@]} -gt "$len" ]; then len=${#pb[@]}; fi
  local i va vb
  for ((i = 0; i < len; i++)); do
    va="${pa[i]:-0}"
    vb="${pb[i]:-0}"
    if (( 10#$va > 10#$vb )); then return 0; fi
    if (( 10#$va < 10#$vb )); then return 1; fi
  done
  return 1
}

check_versions_stream() {
  local label="$1" max="$2"
  local highest="" v bad=0
  while IFS= read -r v; do
    [ -z "$v" ] && continue
    if [ -z "$highest" ] || version_gt "$v" "$highest"; then
      highest="$v"
    fi
    if version_gt "$v" "$max"; then
      echo "ERROR: $label requires GLIBC_$v (exceeds max GLIBC_$max)" >&2
      bad=1
    fi
  done
  printf '%s\n' "$highest"
  return "$bad"
}

if [ "$SELF_TEST" -eq 1 ]; then
  echo "Running check-glibc.sh self-test..."
  out_ok="$(printf '2.17\n2.34\n' | check_versions_stream "self-test-ok" "$MAX_VER")"
  if [ "$out_ok" != "2.34" ]; then
    echo "SELF-TEST FAILED: expected highest 2.34, got '$out_ok'" >&2
    exit 1
  fi
  if printf '2.17\n2.38\n' | check_versions_stream "self-test-bad" "$MAX_VER" >/dev/null 2>&1; then
    echo "SELF-TEST FAILED: negative control GLIBC_2.38 unexpectedly passed!" >&2
    exit 1
  fi
  echo "Self-test passed (positive control <= $MAX_VER ok, negative control 2.38 rejected)."
  [ -z "$TARGET_DIR" ] && exit 0
fi

if [ -z "$TARGET_DIR" ] || [ ! -d "$TARGET_DIR" ]; then
  echo "Usage: $0 [--max 2.34] [--self-test] <directory>" >&2
  exit 2
fi

overall_highest=""
elf_count=0
failed=0

while IFS= read -r -d '' f; do
  magic="$(head -c 4 "$f" 2>/dev/null | od -An -tx1 | tr -d ' \n')"
  [ "$magic" = "7f454c46" ] || continue
  elf_count=$((elf_count + 1))

  vers="$(readelf -V "$f" 2>/dev/null | grep -oE 'GLIBC_[0-9]+(\.[0-9]+)+' | sed 's/^GLIBC_//' | sort -u || true)"
  if [ -n "$vers" ]; then
    if ! file_highest="$(printf '%s\n' "$vers" | check_versions_stream "$f" "$MAX_VER")"; then
      failed=1
    fi
    if [ -n "$file_highest" ] && { [ -z "$overall_highest" ] || version_gt "$file_highest" "$overall_highest"; }; then
      overall_highest="$file_highest"
    fi
  fi
done < <(find "$TARGET_DIR" -type f -print0)

if [ "$elf_count" -eq 0 ]; then
  echo "ERROR: No ELF binaries found in $TARGET_DIR" >&2
  exit 1
fi

echo "Scanned $elf_count ELF file(s) in $TARGET_DIR; highest GLIBC symbol version: ${overall_highest:-none} (max allowed: $MAX_VER)"
exit "$failed"
