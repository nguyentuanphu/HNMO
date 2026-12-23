#!/bin/bash
# package of the joined branch for Linux, without game data
cd $LAB_ROOT/join || exit 1
[ -e client/web/node_modules ] || ln -s $LAB_TOOLS/i224/client/web/node_modules client/web/node_modules
grep -qx "node_modules" "$(git rev-parse --git-common-dir)/info/exclude" || echo node_modules >> "$(git rev-parse --git-common-dir)/info/exclude"
export PATH=$DOTNET_ROOT:$PATH DOTNET_ROOT=$DOTNET_ROOT DOTNET_ROLL_FORWARD=Major HNMO_DEVELOPER_HUB=off HNMO_ALLOW_DIRTY_BUILD=1 TMPDIR=$LAB_ROOT/hnmo-tmp
$LAB_TOOLS/heavy.sh bash client/web/tools/package-hnmo.sh $PWD/server linux-x64 $LAB_ROOT/livepkg --no-data > $LAB_ROOT/demo/join/pkg.log 2>&1; echo "package rc=$?"; tail -4 $LAB_ROOT/demo/join/pkg.log | cut -c1-250; du -sh $LAB_ROOT/livepkg
