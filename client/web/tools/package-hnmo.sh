#!/usr/bin/env bash
# Builds the HNMO folder: the game server with its admin panel, the web client and
# HNMO.Web (web server + relay), ready to start with one click. Nothing has to be
# installed on the computer that runs it: .NET is included.
#
# Usage: web/tools/package-hnmo.sh <path to the server source (the HNMO server)> [runtime] [output folder] [--no-data] [--strip-ktx2-sources] [--keep-m4a-ios]
#   runtime: portable (one folder for Windows, Linux and macOS), or one system: win-x64 (default), linux-x64, osx-arm64, ...
#   --no-data: leave the game data out (copy src/bin/Data into HNMO/Data yourself)
#   --strip-ktx2-sources: drop paired .ozj/.ozt/.jpg/.tga/.png sources once .ktx2 is generated (or set HNMO_STRIP_KTX2_SOURCES=1)
#   --keep-m4a-ios: also encode .m4a (AAC) audio fallbacks alongside .opus for iOS WKWebView (or set HNMO_KEEP_M4A_IOS=1)
# Environment:
#   POSTGRES_UNIX_DIR: portable PostgreSQL folders named by .NET runtime identifier.
#   POSTGRES_DIR: a portable PostgreSQL (with bin/, lib/, share/) to put into the folder,
#     e.g. the extracted Windows binaries zip of EnterpriseDB. Without it, the folder
#     uses POSTGRES_BIN (default /usr/lib/postgresql/16/bin), a PostgreSQL installed on the computer.
#   HNMO_ALLOW_DIRTY_BUILD=1: build a local package from a checkout with changes (it is marked dirty).
#   HNMO_RELEASE_BUILD=1: a release build outside CI (a changed checkout or no git stops it, as in CI).
#   HNMO_SIGNING_KEY / HNMO_SIGNING_KEY_FILE: the Ed25519 package signing key (tools/package-signing.py); none: unsigned.
#   HNMO_REMOTE_SIGNER=1 (with HUB_URL, RELEASE_PUBLISH_KEY, HNMO_OFFICIAL_RELEASE=1): the developer hub signs instead.
#   HNMO_OFFICIAL_RELEASE=1: an official release: a release build that must be signed with the authorized key.
#   HNMO_TRUSTED_PUBLIC_KEY: (tests, not official) the public half of a disposable test signing key.
#   HNMO_DATA_FROM: a finished HNMO folder (the portable one of the same commit) whose Data, Data_S9 and web game sounds
#     are copied as they are instead of being made again (I7: the per-OS packages carry the same bytes as the portable
#     one, so a portable folder that moves to its system's package downloads only the program files).
# The folder records which source built it: version.json and manifest.json get "buildMetadata"
# (tools/build-metadata.py: the checked-out commit, clean/dirty, local/CI, the target).
set -euo pipefail

POSITIONAL=()
WITH_DATA=1
STRIP_KTX2_SOURCES="${HNMO_STRIP_KTX2_SOURCES:-0}"
KEEP_M4A_IOS="${HNMO_KEEP_M4A_IOS:-0}"
for arg in "$@"; do
  case "$arg" in
    --no-data) WITH_DATA=0 ;;
    --strip-ktx2-sources) STRIP_KTX2_SOURCES=1 ;;
    --keep-m4a-ios) KEEP_M4A_IOS=1 ;;
    *) POSITIONAL+=("$arg") ;;
  esac
done

SERVER_SOURCE="${POSITIONAL[0]:?Give the path of the server source (the server folder of HNMO)}"
RUNTIME="${POSITIONAL[1]:-win-x64}"
WEB="$(cd "$(dirname "$0")/.." && pwd)"
CLIENT_REPO="$(cd "$WEB/.." && pwd)"
OUT="${POSITIONAL[2]:-$CLIENT_REPO/dist/HNMO-$RUNTIME}"
REPO_ROOT="$(cd "$CLIENT_REPO/.." && pwd)"

# Which source this is, before anything is built: a CI build of a changed checkout stops here (build-metadata.py).
BUILD_META_DIR="$(mktemp -d)"
trap 'rm -rf "$BUILD_META_DIR"' EXIT
python3 "$WEB/tools/build-metadata.py" precheck --repo "$REPO_ROOT" --target "$RUNTIME" \
  --state "$BUILD_META_DIR/state.json" --exclude "$OUT"
# An official release must be signed: stop before the build when no signing key is given (package-signing.py checks it
# again, and that the key is the authorized one).
if [ "${HNMO_OFFICIAL_RELEASE:-0}" = 1 ] && [ "${HNMO_REMOTE_SIGNER:-0}" != 1 ] && [ -z "${HNMO_SIGNING_KEY_FILE:-}${HNMO_SIGNING_KEY:-}" ]; then
  echo "ERROR: HNMO_OFFICIAL_RELEASE=1 needs HNMO_SIGNING_KEY, HNMO_SIGNING_KEY_FILE or HNMO_REMOTE_SIGNER=1: an official release is never unsigned." >&2
  exit 3
fi

# SHA-512 of a file, lower-case hex (sha512sum on Linux and Git Bash, shasum on macOS).
sha512_of() {
  if command -v sha512sum >/dev/null 2>&1; then sha512sum "$1" | awk '{print tolower($1)}'
  else shasum -a 512 "$1" | awk '{print tolower($1)}'; fi
}

# Downloads <url> to <file> and checks it against the SHA-512 Microsoft publishes next to it (<url>.sha512,
# the same hash as in the release metadata). A cut connection (curl 18, 28, 56, ...) is resumed from the
# bytes already on disk; a file whose hash doesn't match is thrown away and downloaded again. After
# HNMO_DOWNLOAD_ATTEMPTS (default 5) tries, or without a valid published hash, the build stops: a
# truncated or altered runtime never goes into the folder.
download_verified() {
  local url="$1" file="$2" expected actual attempt rc size
  local attempts="${HNMO_DOWNLOAD_ATTEMPTS:-5}"
  # The .sha512 file is "<hash>" or "<hash>  <file name>" (sha512sum format): the first word is the hash.
  expected="$(curl -fsSL --retry 5 --retry-delay 5 --retry-all-errors --connect-timeout 30 "$url.sha512" \
    | tr -d '\r' | awk 'NR == 1 {print tolower($1)}')" || expected=""
  if ! printf '%s' "$expected" | grep -Eq '^[0-9a-f]{128}$'; then
    echo "ERROR: no published SHA-512 for $url (got '${expected:0:40}')" >&2
    exit 1
  fi
  rm -f "$file"
  for ((attempt = 1; attempt <= attempts; attempt++)); do
    rc=0
    curl -fSL --no-progress-meter --connect-timeout 30 --speed-limit 1024 --speed-time 60 \
      -C - -o "$file" "$url" || rc=$?
    size=0
    if [ -f "$file" ]; then size="$(wc -c < "$file" | tr -d ' ')"; fi
    if [ "$rc" = 0 ]; then
      actual="$(sha512_of "$file")"
      if [ "$actual" = "$expected" ]; then
        echo "  $(basename "$file"): $size bytes, SHA-512 OK"
        return 0
      fi
      echo "  attempt $attempt: SHA-512 mismatch for $url ($size bytes); downloading it again" >&2
      rm -f "$file"
    else
      echo "  attempt $attempt: curl exit $rc for $url ($size bytes so far)" >&2
      # 22: an HTTP error (e.g. 416 on a resume past the end), 33/36: the server can't resume -> start over.
      case "$rc" in 22|33|36) rm -f "$file" ;; esac
    fi
    if [ "$attempt" -lt "$attempts" ]; then sleep $((attempt * 5)); fi
  done
  rm -f "$file"
  echo "ERROR: $url did not download with the published SHA-512 after $attempts attempts" >&2
  exit 1
}

echo "Building HNMO for $RUNTIME into $OUT"
rm -rf "$OUT"
mkdir -p "$OUT"

if [ "$RUNTIME" = portable ] || [ "$RUNTIME" = macos ]; then
  # One folder for every system: the server and the web server as portable .NET programs (built once),
  # and Microsoft's .NET runtime for each system next to them (runtime/<system>). The start files pick
  # the runtime of the computer they run on; the web server starts the game server with the same one.
  # Lighter than a self-contained build per system (that carries the runtime twice: server and web).
  # (No UseAppHost=false here: it would reach the build's own code generator, which needs its app host.
  #  The two app hosts of this build machine's system are removed below instead.)
  dotnet publish "$SERVER_SOURCE/src/Startup/HNMO.Startup.csproj" -c Release --no-self-contained \
    -p:DebugType=none -p:DebugSymbols=false -p:GenerateDocumentationFile=false \
    -p:AllowedReferenceRelatedFileExtensions=.no-related-files \
    -o "$OUT/server" -v quiet
  dotnet publish "$WEB/bridge/HNMO.Web.csproj" -c Release --no-self-contained -o "$OUT/web" -v quiet \
    -p:HnmoServerSource="$SERVER_SOURCE" -p:DebugType=none -p:DebugSymbols=false -p:GenerateDocumentationFile=false \
    -p:AllowedReferenceRelatedFileExtensions=.no-related-files
  rm -f "$OUT/server/HNMO.Startup" "$OUT/server/HNMO.Startup.exe" "$OUT/web/HNMO" "$OUT/web/HNMO.exe"
  # Debug symbols and the code documentation (HNMO.*.xml) aren't needed to run.
  find "$OUT/server" "$OUT/web" -maxdepth 1 \( -name "*.pdb" -o -name "HNMO.*.xml" \) -delete
  # The newest installed runtime of the version HNMO is built for (net10.0 -> 10.x), not simply the
  # newest one: a newer major version (11) doesn't run it.
  NET_MAJOR="$(sed -n 's#.*<TargetFramework>net\([0-9]*\)\..*#\1#p' "$WEB/bridge/HNMO.Web.csproj" | head -1)"
  ASPNET_VERSION="${HNMO_RUNTIME_VERSION:-$(dotnet --list-runtimes | awk -v major="$NET_MAJOR" '$1 == "Microsoft.AspNetCore.App" && index($2, major ".") == 1 {v=$2} END{print v}')}"
  if [ -z "$ASPNET_VERSION" ]; then echo "No .NET $NET_MAJOR runtime installed here (dotnet --list-runtimes)" >&2; exit 1; fi
  if [ "$RUNTIME" = macos ]; then
    echo "Adding the .NET runtime $ASPNET_VERSION for macOS (osx-arm64, osx-x64)"
    runtime_rids=(osx-arm64 osx-x64)
  else
    echo "Adding the .NET runtime $ASPNET_VERSION for Windows, Linux and macOS"
    runtime_rids=(win-x64 linux-x64 linux-arm64 osx-arm64 osx-x64)
  fi
  for rid in "${runtime_rids[@]}"; do
    ext=$([ "$rid" = win-x64 ] && echo zip || echo tar.gz)
    url="https://builds.dotnet.microsoft.com/dotnet/aspnetcore/Runtime/$ASPNET_VERSION/aspnetcore-runtime-$ASPNET_VERSION-$rid.$ext"
    mkdir -p "$OUT/runtime/$rid"
    download_verified "$url" "$OUT/runtime/$rid.$ext"
    if [ "$ext" = zip ]; then unzip -q "$OUT/runtime/$rid.$ext" -d "$OUT/runtime/$rid"; else tar -xzf "$OUT/runtime/$rid.$ext" -C "$OUT/runtime/$rid"; fi
    rm -f "$OUT/runtime/$rid.$ext"
    # The runtime's own licence texts stay with it (ThirdPartyNotices, LICENSE).
  done
else
  # The game server with loose HNMO.*.dll files on disk so Obfuscar can harden
  # HNMO.GameLogic / HNMO.Startup / HNMO.Persistence before the integrity manifest signs them.
  # Plugin discovery scans loaded assemblies in AppContext/AppDomain, so [PlugIn] and the admin
  # panel continue to work cleanly. .pdb / .xml are dropped to keep the folder small.
  dotnet publish "$SERVER_SOURCE/src/Startup/HNMO.Startup.csproj" -c Release -r "$RUNTIME" --self-contained \
    -p:PublishSingleFile=false \
    -p:DebugType=none -p:DebugSymbols=false -p:GenerateDocumentationFile=false \
    -p:AllowedReferenceRelatedFileExtensions=.no-related-files \
    -o "$OUT/server" -v quiet
  find "$OUT/server" -maxdepth 1 \( -name "*.pdb" -o -name "HNMO.*.xml" \) -delete
  dotnet publish "$WEB/bridge/HNMO.Web.csproj" -c Release -r "$RUNTIME" --self-contained \
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:HnmoServerSource="$SERVER_SOURCE" -p:DebugType=none -p:DebugSymbols=false -p:GenerateDocumentationFile=false \
    -p:AllowedReferenceRelatedFileExtensions=.no-related-files -o "$OUT/web" -v quiet
  find "$OUT/web" -maxdepth 1 \( -name "*.pdb" -o -name "*.xml" \) -delete
fi

# Layer 3 hardening: obfuscate internal/private symbols in HNMO.GameLogic, HNMO.Startup and
# HNMO.Persistence while excluding EF Core entities/models/migrations, Blazor components,
# packet handlers, and plug-in types/configurations/strategies.
if [ "${HNMO_SKIP_OBFUSCAR:-0}" != 1 ]; then
  echo "Obfuscating server assemblies (Obfuscar)"
  to_native_path() {
    if command -v cygpath >/dev/null 2>&1; then cygpath -w "$1"; else printf '%s' "$1"; fi
  }

  OBFUSCAR_BIN=""
  OBFUSCAR_TMP_TOOL=""
  if command -v obfuscar.console >/dev/null 2>&1; then
    OBFUSCAR_BIN="$(command -v obfuscar.console)"
  elif [ -x "$HOME/.dotnet/tools/obfuscar.console" ] || [ -x "$HOME/.dotnet/tools/obfuscar.console.exe" ]; then
    OBFUSCAR_BIN="$HOME/.dotnet/tools/obfuscar.console"
  else
    OBFUSCAR_TMP_TOOL="$(mktemp -d)"
    dotnet tool install --tool-path "$OBFUSCAR_TMP_TOOL" Obfuscar.GlobalTool --version 2.2.50 >/dev/null
    OBFUSCAR_BIN="$OBFUSCAR_TMP_TOOL/obfuscar.console"
  fi

  OBF_WORK="$(mktemp -d)"
  OBF_OUT="$OBF_WORK/out"
  mkdir -p "$OBF_OUT"
  SEARCH_XML="  <AssemblySearchPath path=\"$(to_native_path "$OUT/server")\" />"
  if [ "$RUNTIME" = portable ] || [ "$RUNTIME" = macos ]; then
    NET_BASE="$(dirname "$(dotnet --list-runtimes | awk -v major="$NET_MAJOR" '$1 == "Microsoft.NETCore.App" && index($2, major ".") == 1 {p=$NF; sub(/\[/,"",p); gsub(/\]/,"",p); dir=p} END{print dir}')" 2>/dev/null || true)"
    # A portable server has no framework assemblies of its own: Obfuscar reads them from the newest installed .NET and
    # ASP.NET Core runtimes of this major version, one of each (a machine with two .NET runtimes of the major version
    # would otherwise give two .NET folders and no ASP.NET Core one).
    for fwname in Microsoft.NETCore.App Microsoft.AspNetCore.App; do
      fwline="$(dotnet --list-runtimes | awk -v name="$fwname" -v major="$NET_MAJOR" '$1 == name && index($2, major ".") == 1' | sort -V -k2,2 | tail -n 1)"
      [ -n "$fwline" ] || { echo "ERROR: no $fwname $NET_MAJOR runtime for Obfuscar" >&2; exit 1; }
      fwver="$(printf '%s' "$fwline" | awk '{print $2}')"
      fwdir="$(printf '%s' "$fwline" | sed -n 's#.*\[\(.*\)\].*#\1#p')/$fwver"
      [ -d "$fwdir" ] || { echo "ERROR: $fwdir not found for Obfuscar" >&2; exit 1; }
      SEARCH_XML="$SEARCH_XML"$'\n'"  <AssemblySearchPath path=\"$(to_native_path "$fwdir")\" />"
    done
  fi

  IN_NATIVE="$(to_native_path "$OUT/server")"
  OUT_NATIVE="$(to_native_path "$OBF_OUT")"
  export OBF_IN_NATIVE="$IN_NATIVE" OBF_OUT_NATIVE="$OUT_NATIVE" OBF_SEARCH_XML="$SEARCH_XML"
  node -e '
const fs = require("fs");
let tpl = fs.readFileSync(process.argv[1], "utf8");
tpl = tpl.replace("__IN_PATH__", () => process.env.OBF_IN_NATIVE);
tpl = tpl.replace("__OUT_PATH__", () => process.env.OBF_OUT_NATIVE);
tpl = tpl.replace("__SEARCH_PATHS__", () => process.env.OBF_SEARCH_XML);
fs.writeFileSync(process.argv[2], tpl, "utf8");
' "$WEB/tools/hnmo/obfuscar.xml.in" "$OBF_WORK/obfuscar.xml"

  "$OBFUSCAR_BIN" "$(to_native_path "$OBF_WORK/obfuscar.xml")"
  for asm in HNMO.GameLogic.dll HNMO.Startup.dll HNMO.Persistence.dll; do
    if [ ! -f "$OBF_OUT/$asm" ]; then
      echo "ERROR: Obfuscar did not produce $asm" >&2
      exit 1
    fi
    cp -f "$OBF_OUT/$asm" "$OUT/server/$asm"
  done
  rm -rf "$OBF_WORK" ${OBFUSCAR_TMP_TOOL:+"$OBFUSCAR_TMP_TOOL"}
fi

# Strip any precompressed .br/.gz copies from server/wwwroot and pack ItemEditor icons into items.zip.
if [ -d "$OUT/server/wwwroot" ]; then
  SERVER_WWWROOT_BEFORE_FILES="$(find "$OUT/server/wwwroot" -type f | wc -l | tr -d ' ')"
  SERVER_WWWROOT_BEFORE_MB="$(du -sm "$OUT/server/wwwroot" | awk '{print $1}')"
  find "$OUT/server/wwwroot" -type f \( -name '*.br' -o -name '*.gz' \) -delete
  ITEM_ICONS_DIR="$OUT/server/wwwroot/_content/HNMO.Web.ItemEditor/img/items"
  if [ -d "$ITEM_ICONS_DIR" ]; then
    echo "Packing ItemEditor icons"
    dotnet run --project "$WEB/bridge/HNMO.Web.csproj" -c Release -p:HnmoServerSource="$SERVER_SOURCE" -- \
      --pack-icons "$ITEM_ICONS_DIR" "$OUT/server/wwwroot/_content/HNMO.Web.ItemEditor/img/items.zip"
    rm -rf "$ITEM_ICONS_DIR"
  fi
  # The server's static asset manifest still names the deleted files; without this the admin panel
  # gets empty scripts (integrity error, no styles, nothing saves).
  node "$WEB/tools/prune-static-endpoints.mjs" "$OUT/server"
  SERVER_WWWROOT_AFTER_FILES="$(find "$OUT/server/wwwroot" -type f | wc -l | tr -d ' ')"
  SERVER_WWWROOT_AFTER_MB="$(du -sm "$OUT/server/wwwroot" | awk '{print $1}')"
fi

# The web client (TypeScript, built and type-checked here; a type error stops the build) and its library
echo "Building the web client"
(cd "$WEB" && rm -rf public/js && npx tsc -p .)
mkdir -p "$OUT/web/wwwroot" "$OUT/web/vendor/three"
cp -r "$WEB/public/." "$OUT/web/wwwroot/"
find "$OUT/web/wwwroot" -name '*.js.map' -delete
cp -r "$WEB/node_modules/three/build" "$OUT/web/vendor/three/build"

# Bundle the page entry points together so they can share modules for language,
# themes and site navigation. The packaged pages use the generated bundles.
echo "Bundling the web client (esbuild)"
node "$WEB/tools/hnmo/bundle-web.mjs" "$OUT/web/wwwroot"
# Every script a page loads must be in the folder (a missing one leaves the page empty).
missing=0
for page in "$OUT/web/wwwroot"/*.html; do
  for src in $(grep -o '<script[^>]*src="/[^"]*"' "$page" | sed 's#.*src="/\([^"]*\)"#\1#'); do
    if [ ! -f "$OUT/web/wwwroot/$src" ] && [ ! -f "$OUT/web/$src" ]; then
      echo "Missing script for $(basename "$page"): /$src" >&2
      missing=1
    fi
  done
done
[ "$missing" = 0 ] || { echo "The packaged pages need scripts that aren't in the folder." >&2; exit 1; }

# The save game database: bundled, or one installed on the computer
POSTGRES_BIN_IN_FOLDER="../postgres/bin"
if [ -n "${POSTGRES_DIR:-}" ] && { [ "$RUNTIME" = portable ] || [ "$RUNTIME" = win-x64 ]; }; then
  mkdir -p "$OUT/postgres"
  for part in bin lib share; do cp -r "$POSTGRES_DIR/$part" "$OUT/postgres/$part"; done
else
  POSTGRES_BIN_IN_FOLDER="${POSTGRES_BIN:-/usr/lib/postgresql/16/bin}"
fi

if [ -n "${POSTGRES_UNIX_DIR:-}" ] && [ "$RUNTIME" != win-x64 ]; then
  POSTGRES_BIN_IN_FOLDER="../postgres/bin"
  mkdir -p "$OUT/postgres"
  case "$RUNTIME" in
    portable) pg_rids=(linux-x64 linux-arm64 osx-x64 osx-arm64) ;;
    macos)    pg_rids=(osx-x64 osx-arm64) ;;
    *)        pg_rids=("$RUNTIME") ;;
  esac
  for rid in "${pg_rids[@]}"; do
    if [ -d "$POSTGRES_UNIX_DIR/$rid" ]; then
      test -x "$POSTGRES_UNIX_DIR/$rid/bin/pg_ctl"
      cp -R "$POSTGRES_UNIX_DIR/$rid" "$OUT/postgres/"
    fi
  done
fi

# The game server talks to the folder's own database on its own port
sed -i 's/Port=5432;/Port=55432;/g' "$OUT/server/ConnectionSettings.xml"

# A shipped build is signed: a changed file in it must stop the server (not just warn). The dev
# appsettings keeps "warn" so a local unsigned build still runs; here it is forced to refuse.
if [ -f "$OUT/server/appsettings.json" ]; then
  node -e '
    const fs = require("fs");
    const file = process.argv[1];
    const data = JSON.parse(fs.readFileSync(file, "utf8"));
    data.Integrity = { ...(data.Integrity || {}), OnMismatch: "refuse" };
    fs.writeFileSync(file, JSON.stringify(data, null, 2) + "\n");
  ' "$OUT/server/appsettings.json"
fi

cat > "$OUT/web/appsettings.json" <<JSON
{
  "Urls": "http://0.0.0.0:8080",
  "Logging": { "LogLevel": { "Default": "Information", "Microsoft.AspNetCore": "Warning" } },
  "HNMO": { "WebRoot": "wwwroot", "DataPath": "../Data", "VendorPath": "vendor" },
  "Relay": { "AllowedHosts": [ "127.0.0.1", "localhost" ], "AllowLoopback": true, "ConnectTimeoutSeconds": 10 },
  "Launcher": {
    "Enabled": true,
    "PostgresPath": "$POSTGRES_BIN_IN_FOLDER",
    "SavePath": "../save",
    "DatabasePort": 55432,
    "ServerPath": "../server",
    "AdminUrl": "http://127.0.0.1:8095",
    "OpenBrowserUrl": "http://localhost:8080/"
  }
}
JSON

if [ "$WITH_DATA" = 1 ] && [ -n "${HNMO_DATA_FROM:-}" ]; then
  # The finished data of another package of this commit, byte for byte (I7). The leak guard below reads it again.
  if [ ! -d "$HNMO_DATA_FROM/Data/packs" ]; then
    echo "ERROR: HNMO_DATA_FROM=$HNMO_DATA_FROM has no Data/packs (give a finished HNMO folder)." >&2
    exit 1
  fi
  echo "Copying the finished game data from $HNMO_DATA_FROM"
  cp -r "$HNMO_DATA_FROM/Data" "$OUT/Data"
  if [ -d "$HNMO_DATA_FROM/Data_S9" ]; then cp -r "$HNMO_DATA_FROM/Data_S9" "$OUT/Data_S9"; fi
  if [ -d "$HNMO_DATA_FROM/web/wwwroot/data/Sound" ]; then
    rm -rf "$OUT/web/wwwroot/data/Sound"
    cp -r "$HNMO_DATA_FROM/web/wwwroot/data/Sound" "$OUT/web/wwwroot/data/Sound"
  fi
elif [ "$WITH_DATA" = 1 ]; then
  echo "Copying the game data"
  cp -r "$CLIENT_REPO/src/bin/Data" "$OUT/Data"
  # The Season 9 pack gets its own folder, Data_S9, served under /data/s9/ (the pack first, Data for the rest) to
  # players of Season 9 worlds only. It is made from the repository's Season 9 data (client/src/bin/Data_S9: the
  # files Season 9 adds or changes over Data, and Data_S9.same-as-Data.txt) by build-s9-pack.mjs, with the
  # allowlist of the base game, so it also holds the base files a Season 9 model needs and this folder's Data
  # leaves out. HNMO_S9_DATA_DIR points at a ready-made pack instead. It must never be copied into Data: files of
  # the same name would replace what Season 6 worlds show.
  S9_SOUND_DIRS=()
  S9_REPO_DATA="$CLIENT_REPO/src/bin/Data_S9"
  if [ -z "${HNMO_S9_DATA_DIR:-}" ] && [ -d "$S9_REPO_DATA" ]; then
    echo "Making the Season 9 pack from $S9_REPO_DATA"
    S9_WORK="$(mktemp -d)"
    node "$WEB/tools/build-allowlist.mjs" "$CLIENT_REPO/src/bin/Data" "$S9_WORK/base-allowlist.txt"
    node "$WEB/tools/build-s9-pack-from-repo.mjs" "$CLIENT_REPO/src/bin/Data" "$S9_REPO_DATA" \
      "$CLIENT_REPO/src/bin/Data_S9.same-as-Data.txt" "$S9_WORK/pack" --base-allowlist "$S9_WORK/base-allowlist.txt"
    HNMO_S9_DATA_DIR="$S9_WORK/pack"
  fi
  if [ -n "${HNMO_S9_DATA_DIR:-}" ] && [ -d "$HNMO_S9_DATA_DIR" ]; then
    echo "Copying the Season 9 data pack from $HNMO_S9_DATA_DIR to Data_S9"
    mkdir -p "$OUT/Data_S9"
    cp -rf "$HNMO_S9_DATA_DIR/." "$OUT/Data_S9/"
    for dir in Sound Music; do [ -d "$OUT/Data_S9/$dir" ] && S9_SOUND_DIRS+=("$OUT/Data_S9/$dir"); done
  fi
  [ -n "${S9_WORK:-}" ] && rm -rf "$S9_WORK"
  # Strip unneeded editor/source leftovers (.psd, .attbak, .bak, .tmp, .xcf, .pdn, .orig) and OS folder caches from staged Data and Data_S9 before packing.
  for staged_dir in "$OUT/Data" "$OUT/Data_S9"; do
    if [ -d "$staged_dir" ]; then
      find "$staged_dir" -type f \( \
        -iname '*.psd' -o -iname '*.attbak' -o -iname '*.bak' -o -iname '*.tmp' \
        -o -iname '*.xcf' -o -iname '*.pdn' -o -iname '*.orig' \
        -o -iname 'thumbs.db' -o -iname 'desktop.ini' -o -iname 'descript.ion' -o -iname '.ds_store' \
      \) -delete
    fi
  done
  # Sounds and music as Opus: about 250 MB less (WAV effects shrink ~95 %). The web game asks for
  # the .opus names when Data/Audio/Opus.json is there and the browser plays Opus. Set
  # HNMO_KEEP_WAV=1 to keep the original files.
  if [ "${HNMO_KEEP_WAV:-0}" != 1 ] && command -v ffmpeg >/dev/null; then
    echo "Converting the sounds and music to Opus"
    export KEEP_M4A_IOS
    convert_audio() {
      local file="$1" rate out m4a_out m4a_ok=1
      out="${file%.*}.opus"
      m4a_out="${file%.*}.m4a"
      case "$file" in */[Mm]usic/*) rate=96k ;; *) rate=48k ;; esac
      if [ "${KEEP_M4A_IOS:-0}" = 1 ] && [ ! -s "$m4a_out" ]; then
        if ! ffmpeg -nostdin -v error -y -i "$file" -c:a aac -b:a "$rate" -movflags +faststart "$m4a_out" || [ ! -s "$m4a_out" ]; then
          rm -f "$m4a_out"
          m4a_ok=0
          echo "  kept $file (could not convert .m4a fallback)" >&2
        fi
      fi
      if ffmpeg -nostdin -v error -y -i "$file" -c:a libopus -b:a "$rate" -vbr on "$out" && [ -s "$out" ]; then
        if [ "$m4a_ok" = 1 ]; then
          rm -f "$file"
        fi
      else
        rm -f "$out"; echo "  kept $file (could not convert)" >&2
      fi
    }
    export -f convert_audio
    # The web game's own sounds (the HNMO skills', web/wwwroot/data/Sound) go with them.
    find "$OUT/Data/Sound" "$OUT/Data/Music" "$OUT/web/wwwroot/data/Sound" ${S9_SOUND_DIRS[@]+"${S9_SOUND_DIRS[@]}"} -type f \( -iname '*.wav' -o -iname '*.mp3' -o -iname '*.ogg' \) -print0 \
      | xargs -0 -P "$(nproc)" -I{} bash -c 'convert_audio "$1"' _ {}
    mkdir -p "$OUT/Data/Audio"
    printf '{ "opus": true }\n' > "$OUT/Data/Audio/Opus.json"
    du -sh "$OUT/Data/Sound" "$OUT/Data/Music"
  elif [ "${HNMO_KEEP_WAV:-0}" != 1 ]; then
    echo "WARNING: ffmpeg not found: the sounds stay WAV / MP3 (about 250 MB more)."
  fi

  # S9 leak guard on the loose Data tree, before it is packed into .hpk (the final check below also reads the
  # pack indexes, this one names the loose file). Data_S9 is a separate folder: Season 9 files belong there.
  python3 "$WEB/tools/hnmo/check-s9-leak.py" --reject-editor-files "$OUT/Data"
  PACK_ARGS=()
  if [ "$STRIP_KTX2_SOURCES" = 1 ]; then
    PACK_ARGS+=(--strip-ktx2-sources)
  fi
  DATA_BEFORE_FILES="$(find "$OUT/Data" -type f | wc -l | tr -d ' ')"
  DATA_BEFORE_MB="$(du -sm "$OUT/Data" | awk '{print $1}')"
  ALLOWLIST_FILE="$(mktemp)"
  echo "Building web Data allowlist and packing Data/packs"
  node "$WEB/tools/build-allowlist.mjs" "$OUT/Data" "$ALLOWLIST_FILE"
  if [ "${HNMO_SKIP_KTX2:-0}" != 1 ]; then
    echo "Converting 3D textures to KTX2 (UASTC/ETC1S with mipmaps)"
    node "$WEB/tools/convert-textures-ktx2.mjs" "$OUT/Data" "$ALLOWLIST_FILE"
  fi
  dotnet run --project "$WEB/bridge/HNMO.Web.csproj" -c Release -p:HnmoServerSource="$SERVER_SOURCE" -- \
    --pack "$OUT/Data" "$OUT/Data/packs" --allowlist "$ALLOWLIST_FILE" "${PACK_ARGS[@]}"
  rm -f "$ALLOWLIST_FILE"
  find "$OUT/Data" -mindepth 1 -maxdepth 1 ! -name 'packs' -exec rm -rf {} +
  DATA_AFTER_FILES="$(find "$OUT/Data" -type f | wc -l | tr -d ' ')"
  DATA_AFTER_MB="$(du -sm "$OUT/Data" | awk '{print $1}')"

  if [ -d "$OUT/Data_S9" ]; then
    S9_BEFORE_FILES="$(find "$OUT/Data_S9" -type f | wc -l | tr -d ' ')"
    S9_BEFORE_MB="$(du -sm "$OUT/Data_S9" | awk '{print $1}')"
    S9_ALLOWLIST_FILE="$(mktemp)"
    echo "Building web Data_S9 allowlist and packing Data_S9/packs"
    (cd "$OUT/Data_S9" && find . -type f ! -path './packs/*' \
      ! -iname '*.psd' ! -iname '*.attbak' ! -iname '*.bak' ! -iname '*.tmp' \
      ! -iname '*.xcf' ! -iname '*.pdn' ! -iname '*.orig' \
      ! -iname 'thumbs.db' ! -iname 'desktop.ini' ! -iname 'descript.ion' ! -iname '.ds_store' \
      | sed 's|^\./||') > "$S9_ALLOWLIST_FILE"
    if [ "${HNMO_SKIP_KTX2:-0}" != 1 ]; then
      echo "Converting Data_S9 3D textures to KTX2 (UASTC/ETC1S with mipmaps)"
      node "$WEB/tools/convert-textures-ktx2.mjs" "$OUT/Data_S9" "$S9_ALLOWLIST_FILE"
    fi
    dotnet run --project "$WEB/bridge/HNMO.Web.csproj" --no-build -c Release -p:HnmoServerSource="$SERVER_SOURCE" -- \
      --pack "$OUT/Data_S9" "$OUT/Data_S9/packs" --allowlist "$S9_ALLOWLIST_FILE" --base-packs "$OUT/Data/packs" "${PACK_ARGS[@]}"
    rm -f "$S9_ALLOWLIST_FILE"
    find "$OUT/Data_S9" -mindepth 1 -maxdepth 1 ! -name 'packs' -exec rm -rf {} +
    S9_AFTER_FILES="$(find "$OUT/Data_S9" -type f | wc -l | tr -d ' ')"
    S9_AFTER_MB="$(du -sm "$OUT/Data_S9" | awk '{print $1}')"
  fi
else
  mkdir -p "$OUT/Data"
fi

# HNMO's own licence is licenses/LICENSE.txt. The parts HNMO is built on keep their licence
# texts word for word (their copyright notices must stay in every copy) in one separate file,
# licenses/THIRD-PARTY-NOTICES.txt.
mkdir -p "$OUT/licenses"
{
  printf 'HNMO\nCopyright %s HNMO. All rights reserved.\n\n' "$(date -u +%Y)"
  printf 'This folder also contains parts made by others, each under its own licence:\n'
  printf 'see THIRD-PARTY-NOTICES.txt next to this file.\n'
} > "$OUT/licenses/LICENSE.txt"
notice() { printf '================================================================================\n%s\n================================================================================\n\n' "$1"; }
{
  printf 'Third-party notices\n\nHNMO includes the following parts, under their own licences.\n\n'
  notice 'Game server and admin panel (MIT License)'
  cat "$SERVER_SOURCE/licenses/LICENSE.txt"; printf '\n\n'
  notice 'three.js (MIT License), the 3D library of the web game'
  cat "$WEB/node_modules/three/LICENSE"; printf '\n\n'
  notice 'DejaVu fonts (Bitstream Vera / DejaVu licence), the text of the web game'
  cat "$WEB/public/fonts/DejaVuSans-LICENSE"; printf '\n\n'
  if [ -n "${POSTGRES_DIR:-}${POSTGRES_UNIX_DIR:-}" ]; then
    notice 'PostgreSQL (PostgreSQL License), the save game database'
    printf 'PostgreSQL is released under the PostgreSQL License: https://www.postgresql.org/about/licence/\n'
  fi
} > "$OUT/licenses/THIRD-PARTY-NOTICES.txt"
cp "$WEB/tools/hnmo/README.txt" "$OUT/README.txt"
cp "$WEB/tools/hnmo/start-hnmo.sh" "$WEB/tools/hnmo/stop-hnmo.sh" "$WEB/tools/hnmo/Start HNMO.command" "$WEB/tools/hnmo/Start HNMO.bat" "$OUT/"
# Windows: HNMO without a console window, its icon next to the clock (launcher/hnmo-tray.ps1, started hidden by
# launcher/start-hidden.vbs from "Start HNMO.bat"). Passing /window or setting ConsoleWindow=true shows the console.
mkdir -p "$OUT/launcher"
cp "$WEB/tools/hnmo/launcher/hnmo-tray.ps1" "$WEB/tools/hnmo/launcher/start-hidden.vbs" "$OUT/launcher/"
if [ "$RUNTIME" = "win-x64" ] || [ "$RUNTIME" = "portable" ]; then
  dotnet publish "$WEB/tray/HNMO.Tray.csproj" -c Release -r win-x64 --no-self-contained -o "$OUT/launcher/" -p:PublishSingleFile=false
fi
# Windows reads batch files reliably only with Windows line endings (CRLF), whereas Unix/macOS scripts require LF.
sed -i 's/\r*$/\r/' "$OUT/Start HNMO.bat" "$OUT/launcher/start-hidden.vbs" "$OUT/launcher/hnmo-tray.ps1"
sed -i 's/\r$//' "$OUT/start-hnmo.sh" "$OUT/stop-hnmo.sh" "$OUT/Start HNMO.command"
chmod +x "$OUT/start-hnmo.sh" "$OUT/stop-hnmo.sh" "$OUT/Start HNMO.command"

# HNMO ownership watermark. The marker locations are documented in the (unshipped)
# note client/web/tools/hnmo/WATERMARKS.private.md. See also PROTECTION.md.
PROJECT_ID="$(cat "$REPO_ROOT/PROJECT_ID.txt")"
STAMP="HNMO-$PROJECT_ID-$(date -u +%Y%m%d)"
# 1) A hidden dot-file at a non-obvious path.
printf '%s\n' "$STAMP" > "$OUT/web/wwwroot/.hnmo-build"
# 2) A few bytes appended after a newline at the end of an existing shipped file
#    (an HTML comment is not rendered, so it stays out of sight but travels with the build).
printf '\n<!-- %s -->\n' "$STAMP" >> "$OUT/web/wwwroot/index.html"

# The build metadata, made once after the last step that builds from the checkout (the tree is checked again: a build
# that changed its own sources counts as a changed checkout), and version.json with it, before the signing below lists
# version.json. write-update-manifest.py writes the same bytes again at the end.
HNMO_VERSION="$(tr -d '[:space:]' < "$REPO_ROOT/VERSION")"
BUILD_META="$BUILD_META_DIR/build-metadata.json"
python3 "$WEB/tools/build-metadata.py" finalize --repo "$REPO_ROOT" --state "$BUILD_META_DIR/state.json" --out "$BUILD_META"
python3 "$WEB/tools/write-update-manifest.py" "$OUT" "$HNMO_VERSION" "$STAMP" --build-metadata "$BUILD_META" --version-only

# Guard: no source must ever leak into a shared folder. Fail hard if it did.
echo "Checking that no source leaked into the folder"
LEAKED="$(find "$OUT" \( -name '*.ts' -o -name '*.cs' -o -name '*.csproj' -o -name '.git' \) -print)"
if [ -n "$LEAKED" ]; then
  echo "ERROR: source files leaked into the package — refusing to ship:" >&2
  echo "$LEAKED" >&2
  exit 1
fi
# S9 leak guard and editor-junk check on the finished folder: loose files, zips (nested too) and the Data/packs/*.hpk indexes.
# HNMO.zip and HNMO-macos.zip are made by the workflow, which should run this same script on them.
python3 "$WEB/tools/hnmo/check-s9-leak.py" --reject-editor-files "$OUT"

# The update manifest (every file with its size and SHA-256), for the updater: it downloads only the files that changed
# (owner, 2026-11-21). Written after everything else is in place.
python3 "$WEB/tools/write-update-manifest.py" "$OUT" "$HNMO_VERSION" "$STAMP" --build-metadata "$BUILD_META"

# Signing (tools/package-signing.py, Ed25519): the installed integrity manifest (server/HNMO.integrity.json + .sig, the
# server re-hashes it while it runs) from the files that really exist (exact names: a Windows package lists
# server/HNMO.Startup.exe, never an extensionless alias), then manifest.json again (it lists the integrity files) and its
# detached signature manifest.json.sig, then both are verified. The private key comes from HNMO_SIGNING_KEY (PEM text) or
# HNMO_SIGNING_KEY_FILE (a path) and never goes into the folder. HNMO_OFFICIAL_RELEASE=1: signing is required and the key
# must be the authorized one (its public half is the embedded integrity-pub.pem). HNMO_REMOTE_SIGNER=1: the developer hub
# makes both signatures (HUB_URL, RELEASE_PUBLISH_KEY; package-signing.py reads HNMO_REMOTE_SIGNER itself) and they are
# checked against the embedded key. Without a key: an UNSIGNED dev build.
if [ -n "${HNMO_SIGNING_KEY_FILE:-}${HNMO_SIGNING_KEY:-}" ] || [ "${HNMO_OFFICIAL_RELEASE:-0}" = 1 ] || [ "${HNMO_REMOTE_SIGNER:-0}" = 1 ]; then
  echo "Signing the integrity manifest and the update manifest"
  sign_args=(sign --folder "$OUT" --target "$RUNTIME")
  [ -n "${HNMO_TRUSTED_PUBLIC_KEY:-}" ] && sign_args+=(--trusted-public-key "$HNMO_TRUSTED_PUBLIC_KEY")
  python3 "$WEB/tools/package-signing.py" "${sign_args[@]}"
else
  echo "WARNING: no signing key (HNMO_SIGNING_KEY / HNMO_SIGNING_KEY_FILE) — this is an UNSIGNED dev build; the server will start with an integrity warning."
fi
python3 -c 'import json,sys; m=json.load(open(sys.argv[1],encoding="utf-8"))["buildMetadata"]; print("Build %s: %s, %s, %s" % (m["buildId"], m["commitSha"] or "no commit (UNVERIFIED)", m["revisionState"], m["source"]))' "$OUT/version.json"

echo ""
echo "Package summary ($OUT):"
printf '  %-16s %10s %10s\n' "Folder" "Files" "MB"
for dir in Data Data_S9 server web postgres licenses; do
  if [ -d "$OUT/$dir" ]; then
    fcount="$(find "$OUT/$dir" -type f | wc -l | tr -d ' ')"
    mb="$(du -sm "$OUT/$dir" | awk '{print $1}')"
    printf '  %-16s %10s %10s\n' "$dir" "$fcount" "${mb} MB"
  fi
done
if [ -n "${DATA_BEFORE_FILES:-}" ]; then
  printf '  Data before pack: %s files, %s MB -> after pack: %s files, %s MB\n' \
    "$DATA_BEFORE_FILES" "$DATA_BEFORE_MB" "$DATA_AFTER_FILES" "$DATA_AFTER_MB"
fi
if [ -n "${S9_BEFORE_FILES:-}" ]; then
  printf '  Data_S9 before pack: %s files, %s MB -> after pack: %s files, %s MB\n' \
    "$S9_BEFORE_FILES" "$S9_BEFORE_MB" "$S9_AFTER_FILES" "$S9_AFTER_MB"
fi
if [ -n "${SERVER_WWWROOT_BEFORE_FILES:-}" ]; then
  printf '  server/wwwroot before: %s files, %s MB -> after: %s files, %s MB\n' \
    "$SERVER_WWWROOT_BEFORE_FILES" "$SERVER_WWWROOT_BEFORE_MB" "$SERVER_WWWROOT_AFTER_FILES" "$SERVER_WWWROOT_AFTER_MB"
fi
TOTAL_FILES="$(find "$OUT" -type f | wc -l | tr -d ' ')"
TOTAL_MB="$(du -sm "$OUT" | awk '{print $1}')"
printf '  %-16s %10s %10s\n' "TOTAL" "$TOTAL_FILES" "${TOTAL_MB} MB"
echo "Done: $OUT"
