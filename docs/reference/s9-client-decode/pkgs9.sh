#!/usr/bin/env bash
set -euo pipefail

REPO_ROOT="${REPO_ROOT:-$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)}"
OUT_DIR="${OUT_DIR:-${REPO_ROOT}/dist/hnmo-s9-pkg}"

if [ -n "${PYTHON3_SHIM_DIR:-}" ]; then
  export PATH="${PYTHON3_SHIM_DIR}:$PATH"
fi

cd "$REPO_ROOT"
: "${POSTGRES_DIR:?Set POSTGRES_DIR to portable PostgreSQL directory}"
: "${HNMO_S9_DATA_DIR:?Set HNMO_S9_DATA_DIR to Season 9 Data_S9 directory}"
export POSTGRES_DIR HNMO_S9_DATA_DIR

dotnet build server/src/Persistence/SourceGenerator/HNMO.Persistence.SourceGenerator.csproj -c Release -v q -nologo
rm -rf "$OUT_DIR"
bash client/web/tools/package-hnmo.sh "$PWD/server" win-x64 "$OUT_DIR"
mkdir -p "$OUT_DIR/save"
if [ -n "${BASE_SETTINGS_JSON:-}" ] && [ -f "$BASE_SETTINGS_JSON" ]; then
  cp "$BASE_SETTINGS_JSON" "$OUT_DIR/save/hnmo-settings.json"
fi
echo "PKGS9 DONE"
