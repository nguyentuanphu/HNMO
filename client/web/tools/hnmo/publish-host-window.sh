#!/usr/bin/env bash
# Builds the host window for Linux into <folder>/launcher and adds the licences of its parts to <folder>/licenses.
# Usage: publish-host-window.sh <HNMO folder> <linux-x64|linux-arm64> [more dotnet properties]
set -euo pipefail
out="${1:?Pass the HNMO folder}"
rid="${2:?Pass linux-x64 or linux-arm64}"
shift 2
case "$rid" in linux-x64|linux-arm64) ;; *) echo "ERROR: no host window for '$rid'" >&2; exit 2 ;; esac
project="$(cd "$(dirname "$0")/../../hostwindow" && pwd)/HNMO.HostWindow.csproj"

# One program with its own .NET, so that it opens without HNMO running and in any package. No build data goes to anybody.
export AVALONIA_TELEMETRY_OPTOUT=1
dotnet publish "$project" -c Release -r "$rid" --self-contained -o "$out/launcher" \
  -p:PublishSingleFile=true -p:DebugType=none -p:DebugSymbols=false "$@"
chmod 0755 "$out/launcher/HNMO.HostWindow"
chmod 0644 "$out/launcher/"*.so

packages="$(dotnet nuget locals global-packages --list | sed 's/^[^:]*: *//')"
text() { # <package> <file>: from the version which the build took
  local version
  version="$(python3 -c 'import json,sys; print(next(k.split("/")[1] for k in json.load(open(sys.argv[1]))["libraries"] if k.lower().startswith(sys.argv[2]+"/")))' "$(dirname "$project")/obj/project.assets.json" "$1")"
  tr -d '\r' < "$packages/$1/$version/$2"
}
line='================================================================================'
notice() { printf '%s\n%s\n%s\n\n' "$line" "$1" "$line"; }
mkdir -p "$out/licenses"
{
  notice 'Avalonia (MIT License), the host window for Linux'
  printf 'Copyright 2013-2026 © The AvaloniaUI Project\n\n'
  text skiasharp LICENSE.txt | sed -n '/Permission is hereby granted/,$p'
  printf '\n\n'
  notice 'MicroCom.Runtime and Tmds.DBus.Protocol (MIT License), parts of the host window for Linux'
  printf 'MicroCom.Runtime: Copyright 2021 © Nikita Tsukanov\nTmds.DBus.Protocol: Copyright Tom Deseyn\n\n'
  text skiasharp LICENSE.txt | sed -n '/Permission is hereby granted/,$p'
  printf '\n\n'
  for part in skiasharp harfbuzzsharp; do
    notice "$part (MIT License), draws the host window for Linux"
    text "$part" LICENSE.txt
    printf '\n\n'
  done
  notice 'Skia, HarfBuzz and the other parts of the two libraries above'
  text skiasharp.nativeassets.linux THIRD-PARTY-NOTICES.txt
  if [ "$(text skiasharp.nativeassets.linux THIRD-PARTY-NOTICES.txt)" != "$(text harfbuzzsharp.nativeassets.linux THIRD-PARTY-NOTICES.txt)" ]; then
    printf '\n\n'
    text harfbuzzsharp.nativeassets.linux THIRD-PARTY-NOTICES.txt
  fi
} >> "$out/licenses/THIRD-PARTY-NOTICES.txt"
