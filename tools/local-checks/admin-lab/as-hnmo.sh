#!/bin/bash
# as-hnmo.sh <dll> <filter> <log>: run built tests as the ordinary user, with a real PostgreSQL
exec runuser -u hnmo -- env -i HOME=$LAB_USER_HOME TMPDIR=$LAB_ROOT/hnmo-tmp DOTNET_ROOT=$LAB_USER_HOME/pg/dotnet PATH=$LAB_USER_HOME/pg/dotnet:/usr/bin:/bin HNMO_DEVELOPER_HUB=off EnableLinuxLauncherTests=true HNMO_TEST_POSTGRES_BIN=/usr/lib/postgresql/16/bin DOTNET_NOLOGO=1 LANG=C.UTF-8 \
  bash -c 'cd $LAB_ROOT/join && dotnet vstest "$0" ${1:+--TestCaseFilter:"$1"} --ResultsDirectory:$LAB_ROOT/hnmo-tmp/r' "$1" "$2" > "$3" 2>&1
