#!/usr/bin/env bash
# Builds the host window into <folder>/launcher (Linux) or <folder>/launcher/<rid> (macOS, separate per-arch folders —
# never lipo a single-file .NET output) and adds the licences of its parts to <folder>/licenses.
# Usage: publish-host-window.sh <HNMO folder> <linux-x64|linux-arm64|osx-x64|osx-arm64> [more dotnet properties]
set -euo pipefail
shopt -s nullglob
out="${1:?Pass the HNMO folder}"
rid="${2:?Pass linux-x64, linux-arm64, osx-x64 or osx-arm64}"
shift 2
case "$rid" in
  linux-x64|linux-arm64)
    target="$out/launcher"
    os_label="Linux"
    native_suffix="linux"
    ;;
  osx-x64|osx-arm64)
    target="$out/launcher/$rid"
    os_label="macOS"
    native_suffix="macos"
    ;;
  *)
    echo "ERROR: no host window for '$rid'" >&2
    exit 2
    ;;
esac
project="$(cd "$(dirname "$0")/../../hostwindow" && pwd)/HNMO.HostWindow.csproj"

# One program with its own .NET, so that it opens without HNMO running and in any package. No build data goes to anybody.
export AVALONIA_TELEMETRY_OPTOUT=1
dotnet publish "$project" -c Release -r "$rid" --self-contained -o "$target" \
  -p:PublishSingleFile=true -p:DebugType=none -p:DebugSymbols=false "$@"
chmod 0755 "$target/HNMO.HostWindow"
case "$rid" in
  linux-*)
    so_files=("$target/"*.so)
    if [ "${#so_files[@]}" -gt 0 ]; then
      chmod 0644 "${so_files[@]}"
    fi
    ;;
  osx-*)
    dylib_files=("$target/"*.dylib)
    if [ "${#dylib_files[@]}" -gt 0 ]; then
      chmod 0644 "${dylib_files[@]}"
    fi
    if command -v codesign >/dev/null 2>&1; then
      for dylib in "${dylib_files[@]}"; do
        codesign --force --sign - "$dylib"
        codesign --verify --strict "$dylib"
      done
      codesign --force --sign - "$target/HNMO.HostWindow"
      codesign --verify --strict "$target/HNMO.HostWindow"
    elif [ "$(uname -s)" = "Darwin" ]; then
      echo "ERROR: codesign not found on macOS; refusing to ship unsigned HNMO.HostWindow" >&2
      exit 1
    else
      echo "NOTE: skipping codesign for $rid on non-macOS host; sign before shipping." >&2
    fi
    ;;
esac

packages="$(dotnet nuget locals global-packages --list | sed 's/^[^:]*: *//')"
text() { # <package> <file>: from the version which the build took
  local version
  version="$(python3 -c 'import json,sys; libs=json.load(open(sys.argv[1]))["libraries"]; print(next((k.split("/")[1] for k in libs if k.lower().startswith(sys.argv[2]+"/")), ""))' "$(dirname "$project")/obj/project.assets.json" "$1")"
  if [ -z "$version" ] || [ ! -f "$packages/$1/$version/$2" ]; then
    return 1
  fi
  tr -d '\r' < "$packages/$1/$version/$2"
}
line='================================================================================'
notice() { printf '%s\n%s\n%s\n\n' "$line" "$1" "$line"; }
mkdir -p "$out/licenses"
{
  notice "Avalonia (MIT License), the host window for $os_label"
  printf 'Copyright 2013-2026 © The AvaloniaUI Project\n\n'
  text skiasharp LICENSE.txt | sed -n '/Permission is hereby granted/,$p'
  printf '\n\n'
  if [ "$native_suffix" = "linux" ]; then
    notice "MicroCom.Runtime and Tmds.DBus.Protocol (MIT License), parts of the host window for $os_label"
    printf 'MicroCom.Runtime: Copyright 2021 © Nikita Tsukanov\nTmds.DBus.Protocol: Copyright Tom Deseyn\n\n'
  else
    notice "MicroCom.Runtime (MIT License), part of the host window for $os_label"
    printf 'MicroCom.Runtime: Copyright 2021 © Nikita Tsukanov\n\n'
  fi
  text skiasharp LICENSE.txt | sed -n '/Permission is hereby granted/,$p'
  printf '\n\n'
  for part in skiasharp harfbuzzsharp; do
    notice "$part (MIT License), draws the host window for $os_label"
    text "$part" LICENSE.txt
    printf '\n\n'
  done
  notice 'Skia, HarfBuzz and the other parts of the two libraries above'
  skia_notices="$(text "skiasharp.nativeassets.$native_suffix" THIRD-PARTY-NOTICES.txt || true)"
  hb_notices="$(text "harfbuzzsharp.nativeassets.$native_suffix" THIRD-PARTY-NOTICES.txt || true)"
  if [ -n "$skia_notices" ]; then
    printf '%s\n' "$skia_notices"
  fi
  if [ -n "$hb_notices" ] && [ "$hb_notices" != "$skia_notices" ]; then
    printf '\n\n%s\n' "$hb_notices"
  fi
} >> "$out/licenses/THIRD-PARTY-NOTICES.txt"
