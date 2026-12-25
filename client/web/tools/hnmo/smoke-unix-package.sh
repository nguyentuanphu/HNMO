#!/usr/bin/env bash
# Verify startup through the two desktop entry points using fresh saves.
#   smoke-unix-package.sh <artifact directory>   the arch-matched .deb (Linux) or HNMO-macos.zip (macOS)
#   smoke-unix-package.sh --deb <file.deb>       an explicit Linux .deb package
#   smoke-unix-package.sh <file.deb>             an explicit Linux .deb package
#   smoke-unix-package.sh --folder <HNMO folder> an unpacked per-OS package (I7), started with its own start-hnmo.sh
set -euo pipefail
export HNMO_DEVELOPER_HUB=off
folder_mode=
deb_file=
artifacts=
installed_root="${HNMO_INSTALLED_ROOT:-}"
did_install_deb=0
deb_zip_sha256=
while [ $# -gt 0 ]; do
  case "$1" in
    --folder)
      if [ -n "$deb_file" ]; then
        echo "Cannot combine --folder and --deb" >&2
        exit 2
      fi
      folder_mode=1
      shift
      artifacts="${1:?Pass the HNMO folder after --folder}"
      shift
      ;;
    --deb)
      if [ -n "$folder_mode" ]; then
        echo "Cannot combine --folder and --deb" >&2
        exit 2
      fi
      deb_file="${2:?Pass the .deb file after --deb}"
      shift 2
      ;;
    -*)
      echo "Unknown option: $1" >&2
      exit 2
      ;;
    *)
      if [ -n "$artifacts" ] || [ -n "$deb_file" ]; then
        echo "Unexpected extra argument: $1" >&2
        exit 2
      fi
      artifacts="$1"
      shift
      ;;
  esac
done
if [ -z "$artifacts" ] && [ -z "$deb_file" ]; then
  echo "Pass the artifact directory, --deb <.deb file>, or --folder <HNMO folder>" >&2
  exit 2
fi
scratch="$(mktemp -d "${RUNNER_TEMP:-/tmp}/HNMO (test).XXXXXX")"

stage=platform
os="$(uname -s)"
machine="$(uname -m)"
printf '[smoke] platform os=%s machine=%s bash=%s\n' "$os" "$machine" "$BASH_VERSION"
expected_deb_arch=
expected_deb_name=
expected_elf_machine=
case "$os-$machine" in
  Darwin-arm64) rid=osx-arm64 ;;
  Darwin-x86_64) rid=osx-x64 ;;
  Linux-aarch64|Linux-arm64)
    rid=linux-arm64
    expected_deb_arch=arm64
    expected_deb_name=HNMO-linux-arm64.deb
    expected_elf_machine=183
    ;;
  Linux-x86_64|Linux-amd64)
    rid=linux-x64
    expected_deb_arch=amd64
    expected_deb_name=HNMO-linux-x64.deb
    expected_elf_machine=62
    ;;
  *)
    printf '[smoke] FAIL select-runtime rc=1 (unsupported platform %s-%s)\n' "$os" "$machine" >&2
    exit 1
    ;;
esac

if [ -z "$folder_mode" ] && [ -z "$deb_file" ] && [ -n "$artifacts" ]; then
  case "$artifacts" in
    *.deb) deb_file="$artifacts" ;;
    *)
      if [ -f "$artifacts" ]; then
        deb_file="$artifacts"
      fi
      ;;
  esac
fi

if [ "$os" = Darwin ] && [ -n "$deb_file" ]; then
  echo "Option --deb / .deb package is Linux-only" >&2
  exit 2
fi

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
  local result=$? log stop_result=0 unset_result=0 remove_result=0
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
  if [ "${did_install_deb:-0}" = 1 ]; then
    run_as_root env DEBIAN_FRONTEND=noninteractive apt-get remove -y -q hnmo >/dev/null 2>&1 || {
      remove_result=$?
      printf '[smoke] cleanup apt-get remove rc=%s\n' "$remove_result" >&2
    }
  fi
  if [ "$os" = Darwin ] && [ -n "${HNMO_DEVELOPER_HUB+set}" ]; then
    launchctl unsetenv HNMO_DEVELOPER_HUB || unset_result=$?
    printf '[smoke] cleanup launchctl unsetenv rc=%s\n' "$unset_result"
  fi
  if [ "$result" = 0 ]; then result=$stop_result; fi
  exit "$result"
}

run_as_root() {
  if [ "$(id -u)" -eq 0 ]; then
    "$@"
  elif command -v sudo >/dev/null 2>&1 && sudo -n true >/dev/null 2>&1; then
    sudo -n "$@"
  else
    return 1
  fi
}

find_python() {
  if command -v python3 >/dev/null 2>&1; then
    printf '%s\n' python3
  elif command -v python >/dev/null 2>&1; then
    printf '%s\n' python
  else
    printf '[smoke] python3 or python is required for Linux architecture verification\n' >&2
    return 2
  fi
}

resolve_linux_deb() {
  if [ -n "$deb_file" ]; then
    test -f "$deb_file" || return 1
  elif [ -f "$artifacts/$expected_deb_name" ]; then
    deb_file="$artifacts/$expected_deb_name"
  elif [ "$expected_deb_arch" = amd64 ] && [ -f "$artifacts/HNMO-linux.deb" ]; then
    # Never fall back to HNMO-linux.deb on arm64: packaging makes it an alias of the x64 package.
    deb_file="$artifacts/HNMO-linux.deb"
  else
    printf '[smoke] expected %s in %s (never falling back on %s)\n' "$expected_deb_name" "$artifacts" "$expected_deb_arch" >&2
    return 1
  fi
  case "$deb_file" in
    /*|./*|../*|[A-Za-z]:[\\/]*) ;;
    *) deb_file="./$deb_file" ;;
  esac
}

verify_deb_architecture() {
  local deb=$1 expected=$2 actual
  actual="$(dpkg-deb -f "$deb" Architecture)" || return $?
  actual="$(printf '%s' "$actual" | tr -d '[:space:]')"
  printf '[smoke] deb=%s Architecture=%s expected=%s\n' "$deb" "${actual:-<empty>}" "$expected"
  test -n "$actual" && test "$actual" = "$expected"
}

verify_linux_payload_arch() {
  local mode=$1 target_path=$2 source_label=${3:-$2} py
  py="$(find_python)" || return $?
  "$py" - "$mode" "$target_path" "$rid" "$expected_elf_machine" "$source_label" <<'PY'
from __future__ import annotations

import hashlib
import io
import json
import os
import struct
import sys
import tarfile
import zipfile
from pathlib import Path
from typing import Optional, Union

mode, target_path, expected_rid, expected_machine_str, source_label = sys.argv[1:6]
expected_machine = int(expected_machine_str)
expected_arch = "arm64" if expected_rid == "linux-arm64" else "x64"
other_rid = "linux-x64" if expected_rid == "linux-arm64" else "linux-arm64"


def check_elf_bytes(label: str, header: bytes) -> None:
    if not header.startswith(b"\x7fELF"):
        raise SystemExit(f"Expected ELF binary in {label}, got non-ELF header")
    if len(header) < 20 or header[5] not in (1, 2):
        raise SystemExit(f"Invalid ELF header in {label}")
    endian = "<" if header[5] == 1 else ">"
    (e_machine,) = struct.unpack(endian + "H", header[18:20])
    if e_machine != expected_machine:
        raise SystemExit(
            f"Architecture mismatch in {label}: ELF e_machine={e_machine}, expected {expected_machine} ({expected_rid})"
        )


def check_metadata(label: str, raw: bytes) -> Optional[str]:
    data = json.loads(raw.decode("utf-8"))
    meta = data.get("buildMetadata") or {}
    pkg_target = meta.get("packageTarget")
    arch = meta.get("architecture")
    if pkg_target and pkg_target != "portable":
        if pkg_target != expected_rid:
            raise SystemExit(f"Architecture mismatch in {label}: packageTarget={pkg_target!r}, expected {expected_rid!r}")
        if arch and arch != expected_arch:
            raise SystemExit(f"Architecture mismatch in {label}: architecture={arch!r}, expected {expected_arch!r}")
    return pkg_target


def verify_zip_stream(zip_source: Union[io.IOBase, str], label_prefix: str) -> None:
    with zipfile.ZipFile(zip_source, "r") as zf:
        names = set(zf.namelist())
        pkg_target = None
        for candidate in ("HNMO/version.json", "version.json"):
            if candidate in names:
                pkg_target = check_metadata(candidate, zf.read(candidate))
                break
        if pkg_target != "portable":
            forbidden = (
                f"HNMO/postgres/{other_rid}/",
                f"HNMO/runtime/{other_rid}/",
                f"postgres/{other_rid}/",
                f"runtime/{other_rid}/",
            )
            for name in names:
                if any(name.startswith(prefix) for prefix in forbidden):
                    raise SystemExit(f"Cross-architecture entry in {label_prefix}: {name} (expected {expected_rid})")
            required_elfs = (
                "HNMO/web/HNMO",
                "HNMO/server/HNMO.Startup",
                f"HNMO/postgres/{expected_rid}/bin/postgres",
            )
        else:
            required_elfs = (f"HNMO/postgres/{expected_rid}/bin/postgres",)
        for name in required_elfs:
            if name not in names:
                raise SystemExit(f"Missing required ELF binary in {label_prefix}: {name}")
            with zf.open(name) as fh:
                check_elf_bytes(name, fh.read(20))
        if pkg_target == "portable":
            dotnet_rel = f"HNMO/runtime/{expected_rid}/dotnet"
            if dotnet_rel in names:
                with zf.open(dotnet_rel) as fh:
                    check_elf_bytes(dotnet_rel, fh.read(20))


if mode == "tar":
    zip_bytes = None
    with tarfile.open(target_path, "r:") as tf:
        for member in tf.getmembers():
            norm = member.name.lstrip("./")
            if norm == "usr/lib/hnmo/HNMO.zip" and member.isfile():
                extracted = tf.extractfile(member)
                if extracted is not None:
                    zip_bytes = extracted.read()
                break
    if zip_bytes is None:
        raise SystemExit(f"Missing usr/lib/hnmo/HNMO.zip inside {source_label}")
    verify_zip_stream(io.BytesIO(zip_bytes), f"{source_label}!usr/lib/hnmo/HNMO.zip")
    print(hashlib.sha256(zip_bytes).hexdigest())
elif mode == "zip":
    if not os.path.isfile(target_path):
        raise SystemExit(f"Missing packaged HNMO.zip: {target_path}")
    verify_zip_stream(target_path, target_path)
elif mode == "folder":
    root = Path(target_path)
    pkg_target = None
    vfile = root / "version.json"
    if vfile.is_file():
        pkg_target = check_metadata(str(vfile), vfile.read_bytes())
    if pkg_target != "portable":
        for sub in ("postgres", "runtime"):
            bad_dir = root / sub / other_rid
            if bad_dir.exists():
                raise SystemExit(f"Cross-architecture directory {bad_dir} found in {expected_rid} package")
        required_rels = (
            Path("web/HNMO"),
            Path("server/HNMO.Startup"),
            Path("postgres") / expected_rid / "bin" / "postgres",
        )
    else:
        required_rels = (Path("postgres") / expected_rid / "bin" / "postgres",)
    for rel in required_rels:
        candidate = root / rel
        if not candidate.is_file():
            raise SystemExit(f"Missing required ELF binary: {candidate}")
        with candidate.open("rb") as fh:
            check_elf_bytes(str(candidate), fh.read(20))
    if pkg_target == "portable":
        dotnet_bin = root / "runtime" / expected_rid / "dotnet"
        if dotnet_bin.is_file():
            with dotnet_bin.open("rb") as fh:
                check_elf_bytes(str(dotnet_bin), fh.read(20))
else:
    raise SystemExit(f"Unsupported payload check mode: {mode}")
PY
}

verify_linux_deb_payload() {
  local deb=$1 fsys_tar rc=0
  fsys_tar="$scratch/deb-fsys.tar"
  dpkg-deb --fsys-tarfile "$deb" > "$fsys_tar" || return $?
  deb_zip_sha256="$(verify_linux_payload_arch tar "$fsys_tar" "$deb")" || rc=$?
  rm -f "$fsys_tar"
  [ "$rc" -eq 0 ] || return "$rc"
  printf '[smoke] deb=%s hnmopkg_zip_sha256=%s\n' "$deb" "$deb_zip_sha256"
}

installed_deb_matches() {
  local expected_arch=$1 expected_zip_sha256=$2
  local status_line expected_status installed_zip actual_zip_sha256 py
  status_line="$(dpkg-query -W -f='${Status}\t${Architecture}\n' hnmo 2>/dev/null)" || return 1
  expected_status="$(printf 'install ok installed\t%s' "$expected_arch")"
  if [ "$status_line" != "$expected_status" ]; then
    return 1
  fi
  test -x "$installed_root/usr/bin/hnmo" || return 1
  test -f "$installed_root/usr/share/applications/hnmo.desktop" || return 1
  installed_zip="$installed_root/usr/lib/hnmo/HNMO.zip"
  test -f "$installed_zip" || return 1
  py="$(find_python)" || return $?
  actual_zip_sha256="$("$py" -c 'import hashlib,sys; print(hashlib.sha256(open(sys.argv[1],"rb").read()).hexdigest())' "$installed_zip")" || return 1
  test "$actual_zip_sha256" = "$expected_zip_sha256"
}

ensure_linux_deb_installed() {
  local deb=$1 expected_arch=$2 expected_zip_sha256=$3
  if installed_deb_matches "$expected_arch" "$expected_zip_sha256"; then
    printf '[smoke] hnmo already installed via apt/dpkg matching %s (%s)\n' "$deb" "$expected_arch"
    return 0
  fi
  if ! run_as_root env DEBIAN_FRONTEND=noninteractive apt-get install -y -q --reinstall --allow-downgrades "$deb"; then
    printf '[smoke] failed to install %s via apt-get (run as root, configure passwordless sudo, or pre-install via apt-get install -y %s)\n' "$deb" "$deb" >&2
    return 1
  fi
  did_install_deb=1
  installed_deb_matches "$expected_arch" "$expected_zip_sha256"
}

launch_installed_linux_desktop() {
  local desktop="$installed_root/usr/share/applications/hnmo.desktop"
  local installed_bin="$installed_root/usr/bin/hnmo"
  local bin_dir="$installed_root/usr/bin"
  local resolved_bin
  test -x "$installed_bin"
  if command -v cygpath >/dev/null 2>&1; then
    bin_dir="$(cygpath -u "$bin_dir")"
  fi
  if [ -n "$installed_root" ]; then
    PATH="$bin_dir:$PATH"
  else
    PATH="/usr/bin:$PATH"
  fi
  resolved_bin="$(command -v hnmo || true)"
  printf '[smoke] launching installed desktop=%s hnmo=%s\n' "$desktop" "${resolved_bin:-<missing>}"
  test -n "$resolved_bin"
  test "$resolved_bin" -ef "$installed_bin"
  gio launch "$desktop"
}

# An unpacked per-OS package (I7) is started in place: its folder is the HNMO folder.
if [ -n "$folder_mode" ]; then
  folder="$artifacts"
  check folder-has-start-script test -x "$folder/start-hnmo.sh"
  if [ "$os" != Darwin ]; then
    check verify-linux-folder-arch verify_linux_payload_arch folder "$folder"
  fi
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
  check resolve-linux-package resolve_linux_deb
  check verify-linux-package-arch verify_deb_architecture "$deb_file" "$expected_deb_arch"
  check verify-linux-package-contents verify_linux_deb_payload "$deb_file"
  check ensure-linux-package-installed ensure_linux_deb_installed "$deb_file" "$expected_deb_arch" "$deb_zip_sha256"
  check verify-installed-linux-package verify_linux_payload_arch zip "$installed_root/usr/lib/hnmo/HNMO.zip"
  check validate-desktop-file desktop-file-validate "$installed_root/usr/share/applications/hnmo.desktop"
  check launch-desktop-file launch_installed_linux_desktop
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
