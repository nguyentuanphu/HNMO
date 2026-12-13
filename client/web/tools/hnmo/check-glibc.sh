#!/usr/bin/env bash
set -euo pipefail

# Scans all ELF binaries/shared libraries in <dir> for GLIBC_* symbol versions
# exceeding --max (default 2.34) in the Version needs (verneed) section.
# Fails closed (exit 2) on tool/read/parse/arch errors and (exit 1) on GLIBC violations or 0 ELFs.

MAX_VER="2.34"
ARCH="any"
SELF_TEST=0
TARGET_DIR=""

while [ $# -gt 0 ]; do
  case "$1" in
    --max)
      MAX_VER="${2:?missing version for --max}"
      shift 2
      ;;
    --arch)
      ARCH="${2:?missing arch for --arch}"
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
      if [ -n "$TARGET_DIR" ]; then
        echo "Unexpected extra argument: $1" >&2
        exit 2
      fi
      TARGET_DIR="$1"
      shift
      ;;
  esac
done

if [[ ! "$MAX_VER" =~ ^[0-9]+(\.[0-9]+)+$ ]]; then
  echo "ERROR: Invalid --max version '$MAX_VER'" >&2
  exit 2
fi

case "$ARCH" in
  any|x86-64|aarch64) ;;
  *)
    echo "ERROR: Invalid --arch '$ARCH' (expected any, x86-64, or aarch64)" >&2
    exit 2
    ;;
esac

require_cmd() {
  local cmd="$1"
  if ! command -v "$cmd" >/dev/null 2>&1; then
    echo "ERROR: Required command not found: $cmd" >&2
    exit 2
  fi
}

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

extract_verneed_glibc() {
  awk '
    /^Version needs section/ { in_need = 1; next }
    /^Version .* section/ { in_need = 0; next }
    in_need {
      while (match($0, /GLIBC_[0-9]+(\.[0-9]+)+/)) {
        ver = substr($0, RSTART + 6, RLENGTH - 6)
        print ver
        $0 = substr($0, RSTART + RLENGTH)
      }
    }
  ' | sort -u
}

check_elf_arch() {
  local file="$1" header="$2" expected="$3"
  local machine
  machine="$(printf '%s\n' "$header" | awk -F: '/^[[:space:]]*Machine:/ { sub(/^[[:space:]]+/, "", $2); print $2; exit }')"
  if [ -z "$machine" ]; then
    echo "ERROR: $file missing ELF Machine header" >&2
    return 2
  fi
  case "$expected" in
    any)
      case "$machine" in
        *X86-64*|*AArch64*) return 0 ;;
        *)
          echo "ERROR: $file unsupported ELF architecture '$machine'" >&2
          return 2
          ;;
      esac
      ;;
    x86-64)
      case "$machine" in
        *X86-64*) return 0 ;;
        *)
          echo "ERROR: $file architecture mismatch: got '$machine', expected x86-64" >&2
          return 2
          ;;
      esac
      ;;
    aarch64)
      case "$machine" in
        *AArch64*) return 0 ;;
        *)
          echo "ERROR: $file architecture mismatch: got '$machine', expected aarch64" >&2
          return 2
          ;;
      esac
      ;;
  esac
}

run_self_test() {
  echo "Running check-glibc.sh self-test..."
  local out_ok
  out_ok="$(printf '2.17\n2.34\n' | check_versions_stream "self-test-ok" "$MAX_VER")"
  if [ "$out_ok" != "2.34" ]; then
    echo "SELF-TEST FAILED: expected highest 2.34, got '$out_ok'" >&2
    exit 1
  fi
  if printf '2.17\n2.38\n' | check_versions_stream "self-test-bad" "$MAX_VER" >/dev/null 2>&1; then
    echo "SELF-TEST FAILED: negative control GLIBC_2.38 unexpectedly passed!" >&2
    exit 1
  fi

  # Verify verdef vs verneed separation: verdef GLIBC_2.99 must be ignored while verneed GLIBC_2.34 is kept.
  local parsed_verneed
  parsed_verneed="$(printf '%s\n' \
    "Version definition section '.gnu.version_d' contains 1 entry:" \
    "  0x0000: Rev: 1  Flags: none  Index: 2  Cnt: 1  Name: GLIBC_2.99" \
    "Version needs section '.gnu.version_r' contains 1 entry:" \
    "  0x0010:   Name: GLIBC_2.34  Flags: none  Version: 5" \
    | extract_verneed_glibc)"
  if [ "$parsed_verneed" != "2.34" ]; then
    echo "SELF-TEST FAILED: verneed parser returned '$parsed_verneed' instead of '2.34'" >&2
    exit 1
  fi

  require_cmd readelf
  require_cmd find
  require_cmd od

  local tmp_root cc_cmd="" host_arch="any"
  tmp_root="$(mktemp -d)"
  trap 'rm -rf -- "$tmp_root"' RETURN

  case "$(uname -m)" in
    x86_64|amd64) host_arch="x86-64" ;;
    aarch64|arm64) host_arch="aarch64" ;;
  esac

  if command -v cc >/dev/null 2>&1; then cc_cmd="cc";
  elif command -v gcc >/dev/null 2>&1; then cc_cmd="gcc"; fi

  if [ -n "$cc_cmd" ]; then
    mkdir -p "$tmp_root/good" "$tmp_root/badver"
    printf 'int main(void) { return 0; }\n' > "$tmp_root/hello.c"
    "$cc_cmd" -O2 "$tmp_root/hello.c" -o "$tmp_root/good/hello"

    # Good ELF fixture: must pass with matching arch.
    bash "$0" --max 2.34 --arch "$host_arch" "$tmp_root/good" >/dev/null

    # Architecture mismatch fixture: must fail when expecting the opposite arch.
    local wrong_arch="aarch64"
    [ "$host_arch" = "aarch64" ] && wrong_arch="x86-64"
    if bash "$0" --max 2.34 --arch "$wrong_arch" "$tmp_root/good" >/dev/null 2>&1; then
      echo "SELF-TEST FAILED: architecture mismatch ($wrong_arch on $host_arch) unexpectedly passed!" >&2
      exit 1
    fi

    # GLIBC_2.35 fixture: patch GLIBC_2.xx -> GLIBC_2.35 in a copy of the real ELF (or compile-time verneed).
    cp "$tmp_root/good/hello" "$tmp_root/badver/hello"
    python3 - "$tmp_root/badver/hello" <<'PY'
import re, sys
p = sys.argv[1]
data = open(p, 'rb').read()
m = re.search(rb'GLIBC_2\.\d+(?:\.\d+)?\x00', data)
if not m:
    raise SystemExit('No GLIBC_2.x version string found in fixture ELF')
repl = b'GLIBC_2.35' + b'\x00' * (len(m.group(0)) - len(b'GLIBC_2.35'))
patched = data[:m.start()] + repl + data[m.end():]
open(p, 'wb').write(patched)
PY
    if bash "$0" --max 2.34 "$tmp_root/badver" >/dev/null 2>&1; then
      echo "SELF-TEST FAILED: GLIBC_2.35 ELF fixture unexpectedly passed!" >&2
      exit 1
    fi
  fi

  # Corrupt ELF fixture: truncated/malformed ELF must fail closed.
  mkdir -p "$tmp_root/corrupt"
  printf '\177ELFbroken' > "$tmp_root/corrupt/bad"
  if bash "$0" --max 2.34 "$tmp_root/corrupt" >/dev/null 2>&1; then
    echo "SELF-TEST FAILED: corrupt ELF fixture unexpectedly passed!" >&2
    exit 1
  fi

  # Unreadable file fixture (when non-root): must fail closed.
  if [ "$(id -u)" -ne 0 ]; then
    mkdir -p "$tmp_root/unreadable"
    printf 'hello' > "$tmp_root/unreadable/secret"
    chmod 000 "$tmp_root/unreadable/secret"
    if bash "$0" --max 2.34 "$tmp_root/unreadable" >/dev/null 2>&1; then
      chmod 600 "$tmp_root/unreadable/secret" || true
      echo "SELF-TEST FAILED: unreadable file fixture unexpectedly passed!" >&2
      exit 1
    fi
    chmod 600 "$tmp_root/unreadable/secret" || true
  fi

  echo "Self-test passed (verneed/verdef, real ELF good/2.35/arch/corrupt/unreadable fixtures)."
}

if [ "$SELF_TEST" -eq 1 ]; then
  run_self_test
  [ -z "$TARGET_DIR" ] && exit 0
fi

if [ -z "$TARGET_DIR" ] || [ ! -d "$TARGET_DIR" ]; then
  echo "Usage: $0 [--max 2.34] [--arch any|x86-64|aarch64] [--self-test] <directory>" >&2
  exit 2
fi

require_cmd readelf
require_cmd find
require_cmd od
require_cmd head
require_cmd awk
require_cmd sort

tmp_list="$(mktemp)"
trap 'rm -f -- "$tmp_list"' EXIT

if ! find "$TARGET_DIR" -type f -print0 >"$tmp_list"; then
  echo "ERROR: Directory traversal failed in $TARGET_DIR" >&2
  exit 2
fi

overall_highest=""
elf_count=0
failed=0

while IFS= read -r -d '' f; do
  if [ ! -r "$f" ]; then
    echo "ERROR: Unreadable file: $f" >&2
    exit 2
  fi

  if ! magic="$(head -c 4 "$f" | od -An -tx1 | tr -d ' \n')"; then
    echo "ERROR: Failed to read header of $f" >&2
    exit 2
  fi
  [ "$magic" = "7f454c46" ] || continue

  if ! elf_header="$(LC_ALL=C readelf -h "$f")"; then
    echo "ERROR: Corrupt or unreadable ELF header: $f" >&2
    exit 2
  fi
  if ! check_elf_arch "$f" "$elf_header" "$ARCH"; then
    exit 2
  fi

  if ! ver_output="$(LC_ALL=C readelf -V "$f")"; then
    echo "ERROR: Corrupt or unreadable ELF version section: $f" >&2
    exit 2
  fi

  elf_count=$((elf_count + 1))

  vers="$(printf '%s\n' "$ver_output" | extract_verneed_glibc)"
  if [ -n "$vers" ]; then
    if ! file_highest="$(printf '%s\n' "$vers" | check_versions_stream "$f" "$MAX_VER")"; then
      failed=1
    fi
    if [ -n "$file_highest" ] && { [ -z "$overall_highest" ] || version_gt "$file_highest" "$overall_highest"; }; then
      overall_highest="$file_highest"
    fi
  fi
done < "$tmp_list"

if [ "$elf_count" -eq 0 ]; then
  echo "ERROR: No ELF binaries found in $TARGET_DIR" >&2
  exit 1
fi

echo "Scanned $elf_count ELF file(s) in $TARGET_DIR (arch=$ARCH); highest GLIBC verneed: ${overall_highest:-none} (max allowed: $MAX_VER)"
exit "$failed"
