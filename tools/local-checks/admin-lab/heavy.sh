#!/usr/bin/env bash
# Usage: heavy.sh <command...>  Runs a build or test in one of 2 machine-wide slots (4 cores, 15 GB).
export PATH=$HOME/.dotnet:$PATH HNMO_DEVELOPER_HUB=off DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 MSBUILDDISABLENODEREUSE=1
while :; do
  for s in 1 2; do
    exec 9>"/tmp/hnmo-heavy-$s.lock"
    if flock -n 9; then "$@" 9>&-; rc=$?; exit $rc; fi
  done
  sleep 2
done
