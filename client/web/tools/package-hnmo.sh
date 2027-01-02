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
#   POSTGRES_WIN_CRT_DIR: folder containing Windows VC++ runtime DLLs (vcruntime140.dll,
#     vcruntime140_1.dll, msvcp140.dll) to bundle into postgres/bin/ when POSTGRES_DIR is used.
#   HNMO_ALLOW_MISSING_PG_CRT=1: warn instead of failing if any of the 3 VC++ runtime DLLs is missing.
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
S9_STAGE=""
S9_WORK=""
ALLOWLIST_FILE=""
S9_ALLOWLIST_FILE=""
trap 'rm -rf "$BUILD_META_DIR" ${S9_STAGE:+"$S9_STAGE"} ${S9_WORK:+"$S9_WORK"} ${ALLOWLIST_FILE:+"$ALLOWLIST_FILE"} ${S9_ALLOWLIST_FILE:+"$S9_ALLOWLIST_FILE"}' EXIT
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
NET_MAJOR="$(sed -n 's#.*<TargetFramework>net\([0-9]*\)\..*#\1#p' "$WEB/bridge/HNMO.Web.csproj" | head -1)"
NET_MAJOR="${NET_MAJOR:-10}"
OBF_TARGETS="$WEB/tools/hnmo/HnmoObfuscar.targets"
STARTUP_OBF_TARGETS="$WEB/tools/hnmo/HnmoStartupBundleObfuscar.targets"
OBF_RUNNER="$WEB/tools/hnmo/run-obfuscar.mjs"
HNMO_PACKAGED_PROPS=(-p:HnmoPackagedBuild=true)
if [ "${HNMO_OFFICIAL_RELEASE:-0}" = 1 ]; then
  HNMO_PACKAGED_PROPS+=(-p:HnmoOfficialRelease=true)
fi
_HNMO_TEST_KEY="${HNMO_TEST_INTEGRITY_PUBLIC_KEY_PATH:-${HNMO_TEST_KEY:-}}"
if [ -n "$_HNMO_TEST_KEY" ]; then
  HNMO_PACKAGED_PROPS+=("-p:HnmoTestIntegrityPublicKeyPath=$_HNMO_TEST_KEY")
fi

# The native security library (HNMO.Security.Native) for the systems of this package. It has to be there before the programs
# are built: they get the list of the systems which really have it (HnmoNativeRequiredRids), so that only a package which came
# with the library misses it later. HNMO_BUILD_NATIVE_SECURITY=1 builds it, or stops here when it can't be had; without the
# switch the package has none: one left over from an earlier build must not get into a release. Each library has to have the
# current checks and the key of this package; the one for this computer then checks the finished package (at the end).
native_lib_name_for_rid() {
  case "$1" in
    win-*) echo "HNMO.Security.Native.dll" ;;
    osx-*) echo "libHNMO.Security.Native.dylib" ;;
    *) echo "libHNMO.Security.Native.so" ;;
  esac
}
native_lib_path_for_rid() { echo "$SERVER_SOURCE/bin/Release/Native/$1/publish/$(native_lib_name_for_rid "$1")"; }
case "$RUNTIME" in
  portable) native_rids=(win-x64 linux-x64 linux-arm64 osx-x64 osx-arm64) ;;
  macos) native_rids=(osx-x64 osx-arm64) ;;
  *) native_rids=("$RUNTIME") ;;
esac
NATIVE_PROJECT="$SERVER_SOURCE/src/Security/HNMO.Security.Native/HNMO.Security.Native.csproj"
if [ "${HNMO_BUILD_NATIVE_SECURITY:-0}" = 1 ] && [ "$RUNTIME" != portable ] && [ "$RUNTIME" != macos ]; then
  if [ ! -f "$(native_lib_path_for_rid "$RUNTIME")" ] || [ "${HNMO_REBUILD_NATIVE_SECURITY:-0}" = 1 ]; then
    if [ ! -f "$NATIVE_PROJECT" ]; then
      echo "ERROR: HNMO_BUILD_NATIVE_SECURITY=1 cannot build HNMO.Security.Native (missing $NATIVE_PROJECT) and prebuilt $(native_lib_path_for_rid "$RUNTIME") is absent." >&2
      exit 1
    fi
    echo "Building NativeAOT HNMO.Security.Native for $RUNTIME"
    dotnet publish "$NATIVE_PROJECT" -c Release -r "$RUNTIME" \
      "${HNMO_PACKAGED_PROPS[@]}" \
      -p:DebugType=none -p:DebugSymbols=false -p:GenerateDocumentationFile=false \
      -p:AllowedReferenceRelatedFileExtensions=.no-related-files -v quiet
  fi
fi
native_required=()
missing_native=()
native_package_key="${_HNMO_TEST_KEY:-$WEB/tools/hnmo/integrity-pub.pem}"
for nrid in "${native_rids[@]}"; do
  if [ "${HNMO_BUILD_NATIVE_SECURITY:-0}" != 1 ]; then
    if [ -f "$(native_lib_path_for_rid "$nrid")" ]; then
      echo "Not taking the security library for $nrid which is already built: HNMO_BUILD_NATIVE_SECURITY isn't 1"
    fi
  elif [ -f "$(native_lib_path_for_rid "$nrid")" ]; then
    python3 "$WEB/tools/hnmo/check-native-library.py" "$(native_lib_path_for_rid "$nrid")" --key "$native_package_key"
    native_required+=("$nrid")
  else
    missing_native+=("$nrid/$(native_lib_name_for_rid "$nrid") ($(native_lib_path_for_rid "$nrid"))")
  fi
done
if [ "${HNMO_BUILD_NATIVE_SECURITY:-0}" = 1 ] && [ "${#missing_native[@]}" -gt 0 ]; then
  echo "ERROR: HNMO_BUILD_NATIVE_SECURITY=1 requires prebuilt native security libraries for $RUNTIME, missing:" >&2
  printf '  - %s\n' "${missing_native[@]}" >&2
  exit 1
fi
if [ "${#native_required[@]}" -gt 0 ]; then
  HNMO_PACKAGED_PROPS+=("-p:HnmoNativeRequiredRids=$(IFS=+; echo "${native_required[*]}")")
fi

if [ "$RUNTIME" = portable ] || [ "$RUNTIME" = macos ]; then
  # The newest installed runtime of the version HNMO is built for (net10.0 -> 10.x), not simply the
  # newest one: a newer major version (11) doesn't run it.
  ASPNET_VERSION="${HNMO_RUNTIME_VERSION:-$(dotnet --list-runtimes | awk -v major="$NET_MAJOR" '$1 == "Microsoft.AspNetCore.App" && index($2, major ".") == 1 {v=$2} END{print v}')}"
  if [ -z "$ASPNET_VERSION" ]; then echo "No .NET $NET_MAJOR runtime installed here (dotnet --list-runtimes)" >&2; exit 1; fi
  # One folder for every system: the server and the web server as portable .NET programs (built once),
  # and Microsoft's .NET runtime for each system next to them (runtime/<system>). The start files pick
  # the runtime of the computer they run on; the web server starts the game server with the same one.
  # Lighter than a self-contained build per system (that carries the runtime twice: server and web).
  # (No UseAppHost=false here: it would reach the build's own code generator, which needs its app host.
  #  The two app hosts of this build machine's system are removed below instead.)
  dotnet publish "$SERVER_SOURCE/src/Startup/HNMO.Startup.csproj" -c Release --no-self-contained \
    -p:DebugType=none -p:DebugSymbols=false -p:GenerateDocumentationFile=false \
    -p:AllowedReferenceRelatedFileExtensions=.no-related-files \
    "${HNMO_PACKAGED_PROPS[@]}" \
    -p:SatelliteResourceLanguages=en%3Bvi \
    -o "$OUT/server" -v quiet
  dotnet publish "$WEB/bridge/HNMO.Web.csproj" -c Release --no-self-contained -o "$OUT/web" -v quiet \
    -p:HnmoServerSource="$SERVER_SOURCE" -p:DebugType=none -p:DebugSymbols=false -p:GenerateDocumentationFile=false \
    "${HNMO_PACKAGED_PROPS[@]}" \
    -p:AllowedReferenceRelatedFileExtensions=.no-related-files \
    -p:SatelliteResourceLanguages=en%3Bvi
  rm -f "$OUT/server/HNMO.Startup" "$OUT/server/HNMO.Startup.exe" "$OUT/web/HNMO" "$OUT/web/HNMO.exe"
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
  # Per-OS archive: publish server/ and web/ self-contained single-file with native apphosts so 1.0.7 -> 1.0.8
  # upgrades, Run keys, services, shortcuts and the stripped-env updater runner all keep working without DOTNET_ROOT.
  STARTUP_OBF_ARGS=()
  STARTUP_OBF_STAMP=""
  if [ "${HNMO_SKIP_OBFUSCAR:-0}" != 1 ]; then
    STARTUP_OBF_CONFIG="$WEB/tools/hnmo/obfuscar.xml.in"
    if [ ! -f "$STARTUP_OBF_TARGETS" ]; then
      echo "ERROR: missing pre-bundle Obfuscar targets file: $STARTUP_OBF_TARGETS" >&2
      exit 1
    fi
    if [ ! -f "$STARTUP_OBF_CONFIG" ]; then
      echo "ERROR: missing Obfuscar config template: $STARTUP_OBF_CONFIG" >&2
      exit 1
    fi
    if [ ! -f "$OBF_RUNNER" ]; then
      echo "ERROR: missing Obfuscar runner: $OBF_RUNNER" >&2
      exit 1
    fi
    STARTUP_OBF_STAMP="$BUILD_META_DIR/hnmo-startup-obf.stamp"
    rm -f "$STARTUP_OBF_STAMP"
    STARTUP_OBF_TARGETS_MSBUILD="$STARTUP_OBF_TARGETS"
    STARTUP_OBF_CONFIG_MSBUILD="$STARTUP_OBF_CONFIG"
    STARTUP_OBF_STAMP_MSBUILD="$STARTUP_OBF_STAMP"
    if command -v cygpath >/dev/null 2>&1; then
      STARTUP_OBF_TARGETS_MSBUILD="$(cygpath -m "$STARTUP_OBF_TARGETS")"
      STARTUP_OBF_CONFIG_MSBUILD="$(cygpath -m "$STARTUP_OBF_CONFIG")"
      STARTUP_OBF_STAMP_MSBUILD="$(cygpath -m "$STARTUP_OBF_STAMP")"
    fi
    STARTUP_OBF_ARGS=(
      "-p:CustomAfterMicrosoftCommonTargets=$STARTUP_OBF_TARGETS_MSBUILD"
      "-p:HnmoObfuscateStartupBundle=true"
      "-p:HnmoObfuscarConfig=$STARTUP_OBF_CONFIG_MSBUILD"
      "-p:HnmoObfuscarStampFile=$STARTUP_OBF_STAMP_MSBUILD"
    )
  fi
  dotnet publish "$SERVER_SOURCE/src/Startup/HNMO.Startup.csproj" -c Release -r "$RUNTIME" --self-contained \
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
    "${STARTUP_OBF_ARGS[@]}" \
    -p:DebugType=none -p:DebugSymbols=false -p:GenerateDocumentationFile=false \
    -p:AllowedReferenceRelatedFileExtensions=.no-related-files \
    "${HNMO_PACKAGED_PROPS[@]}" \
    -p:SatelliteResourceLanguages=en%3Bvi \
    -o "$OUT/server" -v quiet
  if [ "${HNMO_SKIP_OBFUSCAR:-0}" != 1 ]; then
    if [ ! -s "$STARTUP_OBF_STAMP" ] || ! tr -d '\r' < "$STARTUP_OBF_STAMP" | grep -qxF 'HNMO.Startup.dll'; then
      echo "ERROR: pre-bundle Obfuscar did not run for HNMO.Startup (missing or invalid stamp: $STARTUP_OBF_STAMP)." >&2
      exit 1
    fi
  fi
  BRIDGE_OBF_ARGS=()
  if [ "${HNMO_SKIP_OBFUSCAR:-0}" != 1 ]; then
    BRIDGE_OBF_ARGS=(
      "-p:CustomAfterMicrosoftCommonTargets=$OBF_TARGETS"
      "-p:HnmoObfuscate=true"
      "-p:HnmoObfuscateProject=HNMO.Web"
      "-p:HnmoObfuscarConfig=$WEB/tools/hnmo/obfuscar-bridge.xml.in"
    )
  fi
  dotnet publish "$WEB/bridge/HNMO.Web.csproj" -c Release -r "$RUNTIME" --self-contained \
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
    "${BRIDGE_OBF_ARGS[@]}" \
    "${HNMO_PACKAGED_PROPS[@]}" \
    -p:HnmoServerSource="$SERVER_SOURCE" -p:DebugType=none -p:DebugSymbols=false -p:GenerateDocumentationFile=false \
    -p:AllowedReferenceRelatedFileExtensions=.no-related-files \
    -p:SatelliteResourceLanguages=en%3Bvi -o "$OUT/web" -v quiet
fi

# Debug symbols, code documentation (HNMO.*.xml; ConnectionSettings.xml must stay), source maps, crash dumpers, unused satellite locales, and build configs aren't needed at runtime.
strip_debug_artifacts() {
  local dir
  for dir in "$@"; do
    [ -d "$dir" ] || continue
    find "$dir" -type f \( -name "*.pdb" -o -name "*.pdb.tmp" -o -name "*.js.map" -o -name "*.css.map" -o -name "*.mjs.map" -o -name "*.cjs.map" -o -name "HNMO.*.xml" -o -name "createdump" -o -name "createdump.exe" -o -name "tsconfig.json" \) -delete
    # Retain only en and vi satellite resource folders.
    find "$dir" -type f -name "*.resources.dll" | while IFS= read -r res; do
      local locale_dir
      locale_dir="$(basename "$(dirname "$res")")"
      case "$locale_dir" in
        en|vi|en-*|vi-*) ;;
        *) rm -f "$res" ;;
      esac
    done
  done
}
strip_debug_artifacts "$OUT/server" "$OUT/web" "$OUT/launcher"

# The native security libraries found above.
native_lib_name="$(native_lib_name_for_rid "$RUNTIME")"
if [ "${#native_required[@]}" -gt 0 ]; then
  for nrid in "${native_required[@]}"; do
    if [ "$RUNTIME" = portable ] || [ "$RUNTIME" = macos ]; then
      mkdir -p "$OUT/server/runtimes/$nrid/native"
      cp -f "$(native_lib_path_for_rid "$nrid")" "$OUT/server/runtimes/$nrid/native/$(native_lib_name_for_rid "$nrid")"
    else
      cp -f "$(native_lib_path_for_rid "$nrid")" "$OUT/server/$native_lib_name"
    fi
  done
fi

# Layer 3 hardening: obfuscate loose server and bridge assemblies for portable/macos via modular Obfuscar templates.
# Per-OS builds obfuscate HNMO.Startup and HNMO.Web assemblies pre-bundle via MSBuild targets above.
assert_no_loose_server_artifacts() {
  if [ "$RUNTIME" = portable ] || [ "$RUNTIME" = macos ]; then
    return 0
  fi
  local out_server="${OUT%/}/server"
  local leaked=""
  if [ -d "$out_server" ]; then
    if [[ "$RUNTIME" == win-* ]]; then
      leaked="$(find "$out_server" \( -type f -o -type l \) \( -iname '*.dll' -o -iname 'HNMO.Startup.deps.json' -o -iname 'HNMO.Startup.runtimeconfig.json' \) ! -path "$out_server/HNMO.Security.Native.dll" -print)"
    else
      leaked="$(find "$out_server" \( -type f -o -type l \) \( -iname '*.dll' -o -iname 'HNMO.Startup.deps.json' -o -iname 'HNMO.Startup.runtimeconfig.json' \) -print)"
    fi
  fi
  if [ -n "$leaked" ]; then
    echo "ERROR: loose server assembly or startup config leaked into single-file package ($RUNTIME) — refusing to ship:" >&2
    echo "$leaked" >&2
    exit 1
  fi
}
if [ "${HNMO_SKIP_OBFUSCAR:-0}" != 1 ] && { [ "$RUNTIME" = portable ] || [ "$RUNTIME" = macos ]; }; then
  echo "Obfuscating server assemblies (Obfuscar)"
  node "$OBF_RUNNER" --config "$WEB/tools/hnmo/obfuscar.xml.in" --in-dir "$OUT/server" --net-major "$NET_MAJOR"
  echo "Obfuscating web bridge assembly (Obfuscar)"
  node "$OBF_RUNNER" --config "$WEB/tools/hnmo/obfuscar-bridge.xml.in" --in-dir "$OUT/web" --net-major "$NET_MAJOR"
else
  assert_no_loose_server_artifacts
fi

# Strip any precompressed .br/.gz copies from server/wwwroot and pack ItemEditor icons into items.zip.
if [ -d "$OUT/server/wwwroot" ]; then
  SERVER_WWWROOT_BEFORE_FILES="$(find "$OUT/server/wwwroot" -type f | wc -l | tr -d ' ')"
  SERVER_WWWROOT_BEFORE_MB="$(du -sm "$OUT/server/wwwroot" | awk '{print $1}')"
  find "$OUT/server/wwwroot" -type f \( -name '*.br' -o -name '*.gz' -o -name '*.js.map' \) -delete
  ITEM_ICONS_DIR="$OUT/server/wwwroot/_content/HNMO.Web.ItemEditor/img/items"
  if [ -d "$ITEM_ICONS_DIR" ]; then
    echo "Packing ItemEditor icons"
    dotnet run --project "$WEB/bridge/HNMO.Web.csproj" -c Release -p:HnmoServerSource="$SERVER_SOURCE" -- \
      --pack-icons "$ITEM_ICONS_DIR" "$OUT/server/wwwroot/_content/HNMO.Web.ItemEditor/img/items.zip"
    rm -rf "$ITEM_ICONS_DIR"
  fi
  echo "Minifying server/Razor JS assets (esbuild)"
  node "$WEB/tools/minify-server-js.mjs" "$OUT/server"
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

# Drop PostgreSQL dev/translation assets and unused CLI tools not needed at runtime while keeping
# timezone, timezonesets, tsearch_data, extension, runtime libraries, and core PG16 tools.
trim_postgres_dir() {
  local pg="$1"
  [ -d "$pg" ] || return 0
  rm -rf "$pg/share/locale" "$pg/lib/pkgconfig" "$pg/include"
  if [ -d "$pg/lib" ]; then
    find "$pg/lib" -type f -name '*.lib' -delete
  fi
  if [ -d "$pg/bin" ]; then
    local tool
    for tool in pgbench clusterdb reindexdb vacuumdb oid2name pg_test_fsync pg_test_timing pg_upgrade pg_waldump pg_verifybackup pg_amcheck pg_receivewal pg_recvlogical; do
      rm -f "$pg/bin/$tool" "$pg/bin/$tool.exe"
    done
  fi
}

to_posix_path() {
  local p="$1"
  if command -v cygpath >/dev/null 2>&1; then
    cygpath -u "$p"
  else
    printf '%s' "$p"
  fi
}

find_dll_in_dir() {
  local dir="$1" dll="$2"
  [ -d "$dir" ] || return 0
  find "$dir" -maxdepth 1 -type f -iname "$dll" 2>/dev/null | head -1
}

bundle_postgres_win_crt() {
  local pg_bin="$1"
  [ -f "$pg_bin/postgres.exe" ] || return 0
  local required_dlls=(vcruntime140.dll vcruntime140_1.dll msvcp140.dll)
  local search_dirs=()
  if [ -n "${POSTGRES_WIN_CRT_DIR:-}" ]; then
    search_dirs+=("$(to_posix_path "$POSTGRES_WIN_CRT_DIR")")
  fi
  local vc_redist="${VCToolsRedistDir:-${VCTOOLSREDISTDIR:-}}"
  if [ -n "$vc_redist" ]; then
    local vc_posix crt_dir
    vc_posix="$(to_posix_path "$vc_redist")"
    vc_posix="${vc_posix%/}"
    for crt_dir in "$vc_posix"/x64/Microsoft.VC*.CRT; do
      [ -d "$crt_dir" ] && search_dirs+=("$crt_dir")
    done
  fi
  local sysroot="${SYSTEMROOT:-${SystemRoot:-}}"
  if [ -n "$sysroot" ]; then
    local sys_posix
    sys_posix="$(to_posix_path "$sysroot")"
    sys_posix="${sys_posix%/}"
    [ -d "$sys_posix/System32" ] && search_dirs+=("$sys_posix/System32")
  elif [ -d "/c/Windows/System32" ]; then
    search_dirs+=("/c/Windows/System32")
  fi

  local missing_dlls=()
  local dll match dir
  for dll in "${required_dlls[@]}"; do
    if [ -n "$(find_dll_in_dir "$pg_bin" "$dll")" ]; then
      continue
    fi
    match=""
    for dir in "${search_dirs[@]}"; do
      match="$(find_dll_in_dir "$dir" "$dll")"
      if [ -n "$match" ]; then
        cp -f "$match" "$pg_bin/$dll"
        break
      fi
    done
    if [ -z "$(find_dll_in_dir "$pg_bin" "$dll")" ]; then
      missing_dlls+=("$dll")
    fi
  done

  if [ "${#missing_dlls[@]}" -gt 0 ]; then
    if [ "${HNMO_ALLOW_MISSING_PG_CRT:-0}" = 1 ]; then
      echo "WARNING: missing Windows VC++ runtime DLL(s) in $pg_bin: ${missing_dlls[*]} (allowed by HNMO_ALLOW_MISSING_PG_CRT=1)" >&2
    else
      echo "ERROR: missing required Windows VC++ runtime DLL(s) in $pg_bin: ${missing_dlls[*]} (set POSTGRES_WIN_CRT_DIR or HNMO_ALLOW_MISSING_PG_CRT=1)" >&2
      exit 1
    fi
  fi
}

# The save game database: bundled, or one installed on the computer
POSTGRES_BIN_IN_FOLDER="../postgres/bin"
if [ -n "${POSTGRES_DIR:-}" ] && { [ "$RUNTIME" = portable ] || [ "$RUNTIME" = win-x64 ]; }; then
  mkdir -p "$OUT/postgres"
  for part in bin lib share; do cp -r "$POSTGRES_DIR/$part" "$OUT/postgres/$part"; done
  trim_postgres_dir "$OUT/postgres"
  bundle_postgres_win_crt "$OUT/postgres/bin"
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
      trim_postgres_dir "$OUT/postgres/$rid"
    fi
  done
fi

# The game server talks to the folder's own database on its own port
sed -i 's/Port=5432;/Port=55432;/g' "$OUT/server/ConnectionSettings.xml"

# Keep OnMismatch at "warn" on shipped builds so modified or quarantined files keep the server
# running with the 10-player cap and an admin warning instead of blocking startup.
if [ -f "$OUT/server/appsettings.json" ]; then
  node -e '
    const fs = require("fs");
    const file = process.argv[1];
    const data = JSON.parse(fs.readFileSync(file, "utf8"));
    data.Integrity = { ...(data.Integrity || {}), OnMismatch: "warn" };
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
  if [ -d "$HNMO_DATA_FROM/Data_S9" ]; then
    echo "ERROR: HNMO_DATA_FROM=$HNMO_DATA_FROM uses legacy Data_S9; expected Data/packs/s9." >&2
    exit 1
  fi
  if [ -d "$HNMO_DATA_FROM/web/wwwroot/data/Sound" ]; then
    rm -rf "$OUT/web/wwwroot/data/Sound"
    cp -r "$HNMO_DATA_FROM/web/wwwroot/data/Sound" "$OUT/web/wwwroot/data/Sound"
  fi
elif [ "$WITH_DATA" = 1 ]; then
  echo "Copying the game data"
  cp -r "$CLIENT_REPO/src/bin/Data" "$OUT/Data"
  # The Season 9 pack lives at Data/packs/s9, served under /data/s9/ (the pack first, Data/packs for the rest) to
  # players of Season 9 worlds only. It is made from the repository's Season 9 data (client/src/bin/Data_S9: the
  # files Season 9 adds or changes over Data, and Data_S9.same-as-Data.txt) by build-s9-pack.mjs, with the
  # allowlist of the base game, so it also holds the base files a Season 9 model needs and this folder's Data
  # leaves out. HNMO_S9_DATA_DIR points at a ready-made pack instead. Stage outside $OUT so $OUT/Data_S9 is never created.
  S9_STAGE=""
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
  if [ -n "${HNMO_S9_DATA_DIR:-}" ]; then
    if [ ! -d "$HNMO_S9_DATA_DIR" ]; then
      echo "ERROR: HNMO_S9_DATA_DIR=$HNMO_S9_DATA_DIR does not exist or is not a directory." >&2
      exit 1
    fi
    echo "Staging the Season 9 data pack from $HNMO_S9_DATA_DIR outside package output"
    S9_STAGE="$(mktemp -d)"
    cp -rf "$HNMO_S9_DATA_DIR/." "$S9_STAGE/"
    for dir in Sound Music; do [ -d "$S9_STAGE/$dir" ] && S9_SOUND_DIRS+=("$S9_STAGE/$dir"); done
  fi
  [ -n "${S9_WORK:-}" ] && rm -rf "$S9_WORK"
  # Strip unneeded editor/source leftovers (.psd, .attbak, .bak, .tmp, .xcf, .pdn, .orig) and OS folder caches from staged Data and S9 delta before packing.
  for staged_dir in "$OUT/Data" ${S9_STAGE:+"$S9_STAGE"}; do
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
  # pack indexes, this one names the loose file). Season 9 files are packed separately into Data/packs/s9.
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

  if [ -n "$S9_STAGE" ] && [ -d "$S9_STAGE" ]; then
    S9_BEFORE_FILES="$(find "$S9_STAGE" -type f | wc -l | tr -d ' ')"
    S9_BEFORE_MB="$(du -sm "$S9_STAGE" | awk '{print $1}')"
    S9_ALLOWLIST_FILE="$(mktemp)"
    (cd "$S9_STAGE" && find . -type f ! -path './packs/*' ! -regex '^\./[^/]*\.[hH][pP][kK]$' \
      ! -iname '*.psd' ! -iname '*.attbak' ! -iname '*.bak' ! -iname '*.tmp' \
      ! -iname '*.xcf' ! -iname '*.pdn' ! -iname '*.orig' \
      ! -iname 'thumbs.db' ! -iname 'desktop.ini' ! -iname 'descript.ion' ! -iname '.ds_store' \
      | sed 's|^\./||') > "$S9_ALLOWLIST_FILE"
    S9_LOOSE_COUNT="$(wc -l < "$S9_ALLOWLIST_FILE" | tr -d ' ')"
    S9_PREPACKED_TOP="$(find "$S9_STAGE" -maxdepth 1 -type f -iname '*.hpk' | wc -l | tr -d ' ')"
    S9_PREPACKED_SUB=0
    if [ -d "$S9_STAGE/packs" ]; then
      S9_PREPACKED_SUB="$(find "$S9_STAGE/packs" -maxdepth 1 -type f -iname '*.hpk' | wc -l | tr -d ' ')"
    fi
    if [ "$S9_PREPACKED_TOP" -gt 0 ] && [ "$S9_PREPACKED_SUB" -gt 0 ]; then
      rm -f "$S9_ALLOWLIST_FILE"
      echo "ERROR: HNMO_S9_DATA_DIR=$HNMO_S9_DATA_DIR contains .hpk packs at both the root and packs/; layout is ambiguous." >&2
      exit 1
    fi
    if [ "$S9_LOOSE_COUNT" -gt 0 ] && { [ "$S9_PREPACKED_TOP" -gt 0 ] || [ "$S9_PREPACKED_SUB" -gt 0 ]; }; then
      rm -f "$S9_ALLOWLIST_FILE"
      echo "ERROR: HNMO_S9_DATA_DIR=$HNMO_S9_DATA_DIR mixes loose Season 9 files and pre-packed .hpk files; provide either loose source files or a pre-packed directory." >&2
      exit 1
    fi
    if [ "$S9_LOOSE_COUNT" -eq 0 ]; then
      if [ "$S9_PREPACKED_TOP" -gt 0 ]; then
        echo "Copying pre-packed Season 9 .hpk files into Data/packs/s9"
        mkdir -p "$OUT/Data/packs/s9"
        find "$S9_STAGE" -maxdepth 1 -type f -iname '*.hpk' -exec cp -f {} "$OUT/Data/packs/s9/" \;
      elif [ "$S9_PREPACKED_SUB" -gt 0 ]; then
        echo "Copying pre-packed Season 9 .hpk files from packs/ into Data/packs/s9"
        mkdir -p "$OUT/Data/packs/s9"
        find "$S9_STAGE/packs" -maxdepth 1 -type f -iname '*.hpk' -exec cp -f {} "$OUT/Data/packs/s9/" \;
      else
        rm -f "$S9_ALLOWLIST_FILE"
        echo "ERROR: HNMO_S9_DATA_DIR=$HNMO_S9_DATA_DIR contains no loose Season 9 files or .hpk packs." >&2
        exit 1
      fi
    else
      echo "Building web Season 9 allowlist and packing Data/packs/s9"
      if [ "${HNMO_SKIP_KTX2:-0}" != 1 ]; then
        echo "Converting Season 9 3D textures to KTX2 (UASTC/ETC1S with mipmaps)"
        node "$WEB/tools/convert-textures-ktx2.mjs" "$S9_STAGE" "$S9_ALLOWLIST_FILE"
      fi
      mkdir -p "$OUT/Data/packs/s9"
      dotnet run --project "$WEB/bridge/HNMO.Web.csproj" --no-build -c Release -p:HnmoServerSource="$SERVER_SOURCE" -- \
        --pack "$S9_STAGE" "$OUT/Data/packs/s9" --allowlist "$S9_ALLOWLIST_FILE" --base-packs "$OUT/Data/packs" "${PACK_ARGS[@]}"
    fi
    rm -f "$S9_ALLOWLIST_FILE"
    rm -rf "$S9_STAGE"
    S9_STAGE=""
    S9_AFTER_FILES="$(find "$OUT/Data/packs/s9" -type f | wc -l | tr -d ' ')"
    S9_AFTER_MB="$(du -sm "$OUT/Data/packs/s9" | awk '{print $1}')"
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
  notice 'Liberation fonts (SIL Open Font License), the text of the Season 9 windows'
  cat "$WEB/public/fonts/LiberationSans-LICENSE"; printf '\n\n'
  notice 'Noto Serif (SIL Open Font License 1.1), the headings of the website'
  cat "$WEB/public/fonts/NotoSerif-LICENSE"; printf '\n\n'
  notice 'Be Vietnam Pro (SIL Open Font License 1.1), the text of the website'
  cat "$WEB/public/fonts/BeVietnamPro-LICENSE"; printf '\n\n'
  notice 'LibJpeg.NET (BSD licence), reads and writes the JPG pictures of the cash shop banner'
  cat "$SERVER_SOURCE/licenses/LibJpeg.NET-LICENSE.txt"; printf '\n\n'
  if [ -n "${POSTGRES_DIR:-}${POSTGRES_UNIX_DIR:-}" ]; then
    notice 'PostgreSQL (PostgreSQL License), the save game database'
    printf 'PostgreSQL is released under the PostgreSQL License: https://www.postgresql.org/about/licence/\n'
  fi
} > "$OUT/licenses/THIRD-PARTY-NOTICES.txt"
cp "$WEB/tools/hnmo/README.txt" "$OUT/README.txt"
# Only ship launcher scripts that belong to the target OS (portable keeps all of them).
case "$RUNTIME" in
  portable)
    cp "$WEB/tools/hnmo/start-hnmo.sh" "$WEB/tools/hnmo/stop-hnmo.sh" "$WEB/tools/hnmo/Start HNMO.command" "$WEB/tools/hnmo/Start HNMO.bat" "$OUT/"
    ;;
  win-*)
    cp "$WEB/tools/hnmo/Start HNMO.bat" "$OUT/"
    ;;
  macos|osx-*)
    cp "$WEB/tools/hnmo/start-hnmo.sh" "$WEB/tools/hnmo/stop-hnmo.sh" "$WEB/tools/hnmo/Start HNMO.command" "$OUT/"
    ;;
  linux-*)
    cp "$WEB/tools/hnmo/start-hnmo.sh" "$WEB/tools/hnmo/stop-hnmo.sh" "$OUT/"
    ;;
  *)
    echo "ERROR: unsupported runtime '$RUNTIME' for launcher scripts" >&2
    exit 1
    ;;
esac
case "$RUNTIME" in
  portable|win-*)
    # Windows: HNMO without a console window, its icon next to the clock (launcher/hnmo-tray.ps1, started hidden by
    # launcher/start-hidden.vbs from "Start HNMO.bat"). Passing /window or setting ConsoleWindow=true shows the console.
    mkdir -p "$OUT/launcher"
    cp "$WEB/tools/hnmo/launcher/hnmo-tray.ps1" "$WEB/tools/hnmo/launcher/start-hidden.vbs" "$OUT/launcher/"
    if [ "$RUNTIME" = "win-x64" ] || [ "$RUNTIME" = "portable" ]; then
      dotnet publish "$WEB/tray/HNMO.Tray.csproj" -c Release -r win-x64 --self-contained -o "$OUT/launcher/" -p:PublishSingleFile=false -p:DebugType=none -p:DebugSymbols=false "${HNMO_PACKAGED_PROPS[@]}" -p:SatelliteResourceLanguages=en%3Bvi
      rm -f "$OUT/launcher/"*.pdb "$OUT/launcher/"*.xml
      if [ "${HNMO_SKIP_OBFUSCAR:-0}" != 1 ] && [ -f "$OUT/launcher/Start HNMO.dll" ]; then
        echo "Obfuscating tray launcher (Obfuscar)"
        TRAY_SEARCH_FILE="$BUILD_META_DIR/tray-search.txt"
        (dotnet msbuild "$WEB/tray/HNMO.Tray.csproj" -p:Configuration=Release -p:RuntimeIdentifier=win-x64 -p:SelfContained=true -t:ResolveReferences -getItem:ReferencePath -v:q -nologo \
          | python3 -c 'import json,os,sys; raw=sys.stdin.read(); i=raw.find("{"); data=json.loads(raw[i:]) if i>=0 else {}; items=data.get("Items",{}).get("ReferencePath",[]); print("\n".join(sorted({os.path.dirname(p["FullPath"]) for p in items if p.get("FullPath")})))' \
          > "$TRAY_SEARCH_FILE") || : > "$TRAY_SEARCH_FILE"
        node "$OBF_RUNNER" --config "$WEB/tools/hnmo/obfuscar-tray.xml.in" --in-dir "$OUT/launcher" --net-major "$NET_MAJOR" --desktop --search-file "$TRAY_SEARCH_FILE"
        rm -f "$TRAY_SEARCH_FILE"
      fi
    fi
    ;;
  linux-x64|linux-arm64)
    # The same host window for Linux; start-hnmo.sh --gui opens it where there is a screen.
    "$WEB/tools/hnmo/publish-host-window.sh" "$OUT" "$RUNTIME" "${HNMO_PACKAGED_PROPS[@]}"
    ;;
esac
strip_debug_artifacts "$OUT/server" "$OUT/web" "$OUT/launcher"
# Windows reads batch files reliably only with Windows line endings (CRLF), whereas Unix/macOS scripts require LF.
case "$RUNTIME" in
  portable)
    sed -i 's/\r*$/\r/' "$OUT/Start HNMO.bat" "$OUT/launcher/start-hidden.vbs" "$OUT/launcher/hnmo-tray.ps1"
    sed -i 's/\r$//' "$OUT/start-hnmo.sh" "$OUT/stop-hnmo.sh" "$OUT/Start HNMO.command"
    chmod +x "$OUT/start-hnmo.sh" "$OUT/stop-hnmo.sh" "$OUT/Start HNMO.command"
    ;;
  win-*)
    sed -i 's/\r*$/\r/' "$OUT/Start HNMO.bat" "$OUT/launcher/start-hidden.vbs" "$OUT/launcher/hnmo-tray.ps1"
    ;;
  macos|osx-*)
    sed -i 's/\r$//' "$OUT/start-hnmo.sh" "$OUT/stop-hnmo.sh" "$OUT/Start HNMO.command"
    chmod +x "$OUT/start-hnmo.sh" "$OUT/stop-hnmo.sh" "$OUT/Start HNMO.command"
    ;;
  linux-*)
    sed -i 's/\r$//' "$OUT/start-hnmo.sh" "$OUT/stop-hnmo.sh"
    chmod +x "$OUT/start-hnmo.sh" "$OUT/stop-hnmo.sh"
    ;;
esac

# HNMO ownership watermark. The marker locations are documented in the (unshipped)
# note, which is kept outside this repository. See also PROTECTION.md.
PROJECT_ID="$(cat "$REPO_ROOT/PROJECT_ID.txt")"
STAMP="HNMO-$PROJECT_ID-$(date -u +%Y%m%d)"
# 1) A hidden dot-file at a non-obvious path.
printf '%s\n' "$STAMP" > "$OUT/web/wwwroot/.hnmo-build"
# 2) A few bytes appended after a newline at the end of an existing shipped file
#    (an HTML comment is not rendered, so it stays out of sight but travels with the build).
printf '\n<!-- %s -->\n' "$STAMP" >> "$OUT/web/wwwroot/index.html"

# HNMO_WEB_PAK=1: the web game's own files in one file, web/web.pak, in place of web/wwwroot. Off by default: the update
# manifest then has one entry for all of them, so each update downloads the whole file again.
if [ "${HNMO_WEB_PAK:-0}" = 1 ]; then
  dotnet run --project "$WEB/bridge/HNMO.Web.csproj" -c Release -p:HnmoServerSource="$SERVER_SOURCE" -- \
    --pack-web "$OUT/web/wwwroot" "$OUT/web/web.pak"
  rm -rf "$OUT/web/wwwroot"
fi

# The build metadata, made once after the last step that builds from the checkout (the tree is checked again: a build
# that changed its own sources counts as a changed checkout), and version.json with it, before the signing below lists
# version.json. write-update-manifest.py writes the same bytes again at the end.
HNMO_VERSION="$(tr -d '[:space:]' < "$REPO_ROOT/VERSION")"
BUILD_META="$BUILD_META_DIR/build-metadata.json"
python3 "$WEB/tools/build-metadata.py" finalize --repo "$REPO_ROOT" --state "$BUILD_META_DIR/state.json" --out "$BUILD_META"
python3 "$WEB/tools/write-update-manifest.py" "$OUT" "$HNMO_VERSION" "$STAMP" --build-metadata "$BUILD_META" --version-only

# Guard: no source or debug/map artifacts must ever leak into a shared folder. Fail hard if it did.
echo "Checking that no source leaked into the folder"
LEAKED="$(find "$OUT" \( -name '*.ts' -o -name '*.cs' -o -name '*.csproj' -o -name '.git' \) -print)"
if [ -n "$LEAKED" ]; then
  echo "ERROR: source files leaked into the package — refusing to ship:" >&2
  echo "$LEAKED" >&2
  exit 1
fi
LEAKED_ARTIFACTS="$(for d in "$OUT/server" "$OUT/web" "$OUT/launcher"; do if [ -d "$d" ]; then find "$d" -type f \( -name '*.pdb' -o -name '*.pdb.tmp' -o -name '*.js.map' -o -name '*.css.map' -o -name '*.mjs.map' -o -name '*.cjs.map' \) -print; fi; done)"
if [ -n "$LEAKED_ARTIFACTS" ]; then
  echo "ERROR: debug symbols or source maps leaked into the package — refusing to ship:" >&2
  echo "$LEAKED_ARTIFACTS" >&2
  exit 1
fi
assert_no_loose_server_artifacts
if [ -d "$OUT/server" ]; then
  LEAKED_DEV_STATE="$(find "$OUT/server" -type f \( -name 'hnmo-state.json*' -o -name 'hnmo-worlds.json' \) -print)"
  if [ -n "$LEAKED_DEV_STATE" ]; then
    echo "ERROR: developer-machine state files leaked into the package — refusing to ship:" >&2
    echo "$LEAKED_DEV_STATE" >&2
    exit 1
  fi
fi
# S9 leak guard and editor-junk check on the finished folder: loose files, zips (nested too) and the Data/packs/*.hpk indexes.
# HNMO.zip and HNMO-macos.zip are made by the workflow, which should run this same script on them.
python3 "$WEB/tools/hnmo/check-s9-leak.py" --reject-editor-files --require-s9-gfx "$OUT"

# Optional 1.1.0 clean root layout (SO-HVR-02) and pre-seeded pgdata-template (SO-HVR-04) — applied BEFORE
# manifest generation and signing so manifest.json, HNMO.integrity.json, and signatures match the final paths.
# Default stays off (HNMO_CLEAN_ROOT_LAYOUT=0) until switched on.
if [ "${HNMO_BUILD_PGDATA_TEMPLATE:-0}" = 1 ]; then
  PG_TEMPLATE_BIN="${POSTGRES_DIR:+$POSTGRES_DIR/bin}"
  PG_TEMPLATE_BIN="${PG_TEMPLATE_BIN:-${POSTGRES_BIN:-/usr/lib/postgresql/16/bin}}"
  if [ -x "$PG_TEMPLATE_BIN/initdb" ] || [ -x "$PG_TEMPLATE_BIN/initdb.exe" ]; then
    bash "$WEB/tools/hnmo/build-pgdata-template.sh" "$PG_TEMPLATE_BIN" "$OUT/pgdata-template" "$HNMO_VERSION"
  else
    echo "ERROR: HNMO_BUILD_PGDATA_TEMPLATE=1 but initdb was not found in '$PG_TEMPLATE_BIN'." >&2
    exit 1
  fi
fi

if [ "${HNMO_CLEAN_ROOT_LAYOUT:-0}" = 1 ]; then
  echo "Applying 1.1.0 clean root layout (HNMO Server.exe + app/ + save/)"
  mkdir -p "$OUT/app"
  for item in server web postgres pgdata-template runtime licenses launcher README.txt Data; do
    if [ -e "$OUT/$item" ]; then
      mv "$OUT/$item" "$OUT/app/"
    fi
  done
  rm -f "$OUT/Start HNMO.bat" "$OUT/app/launcher/"WebView2*.xml "$OUT/app/launcher/"*.xml
  if [ -f "$OUT/app/README.txt" ]; then
    sed -i 's/double-click "Start HNMO.bat"/double-click "HNMO Server.exe"/g; s/Bấm đúp "Start HNMO.bat"/Bấm đúp "HNMO Server.exe"/g' "$OUT/app/README.txt"
  fi
  if [[ "$RUNTIME" == win-* ]] && [ -f "$WEB/tools/hnmo/launcher-stub/HNMO.Server.Launcher.csproj" ]; then
    dotnet publish "$WEB/tools/hnmo/launcher-stub/HNMO.Server.Launcher.csproj" -c Release -o "$OUT/" -p:DebugType=none -p:DebugSymbols=false
    rm -f "$OUT/"*.pdb "$OUT/HNMO Server.dll" "$OUT/HNMO Server.runtimeconfig.json" "$OUT/HNMO Server.deps.json"
  fi
fi

# The update manifest (every file with its size and SHA-256), for the updater: it downloads only the files that changed
# (owner, 2026-11-21). Written after everything else is in place.
python3 "$WEB/tools/write-update-manifest.py" "$OUT" "$HNMO_VERSION" "$STAMP" --build-metadata "$BUILD_META"

# In the 1.1.0 tidy layout, ensure app/postgres is present in the generated manifest AND
# app/web/appsettings.json points Launcher.PostgresPath to "../postgres/bin" (not a Linux path)
# so self-updates from 1.0.9 never drop postgres/ and Windows starts find the bundled database.
if [ "${HNMO_CLEAN_ROOT_LAYOUT:-0}" = 1 ] && [ "${HNMO_ALLOW_MISSING_POSTGRES:-0}" != 1 ]; then
  python3 -c '
import json, sys
manifest_path, appsettings_path = sys.argv[1], sys.argv[2]
with open(manifest_path, encoding="utf-8") as fh:
    data = json.load(fh)
files = data.get("files") or []
has_pg = any(isinstance(f, dict) and str(f.get("path", "")).startswith("app/postgres/") for f in files)
if not has_pg:
    sys.stderr.write("ERROR: tidy layout manifest is missing app/postgres/ entries. Pass POSTGRES_DIR (or POSTGRES_UNIX_DIR), or set HNMO_ALLOW_MISSING_POSTGRES=1 for local tests.\n")
    sys.exit(1)
with open(appsettings_path, encoding="utf-8") as fh:
    cfg = json.load(fh)
pg_path = str(((cfg.get("Launcher") or {}).get("PostgresPath")) or "").strip().replace("\\", "/")
if pg_path != "../postgres/bin":
    sys.stderr.write(f"ERROR: app/web/appsettings.json Launcher.PostgresPath is {pg_path!r}, expected \"../postgres/bin\". Pass POSTGRES_DIR (or POSTGRES_UNIX_DIR), or set HNMO_ALLOW_MISSING_POSTGRES=1 for local tests.\n")
    sys.exit(1)
' "$OUT/app/manifest.json" "$OUT/app/web/appsettings.json"
fi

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
  if [ "${#native_required[@]}" -gt 0 ]; then
    python3 "$WEB/tools/hnmo/check-native-library.py" --package "$OUT" "$RUNTIME"
  fi
else
  echo "WARNING: no signing key (HNMO_SIGNING_KEY / HNMO_SIGNING_KEY_FILE) — this is an UNSIGNED dev build; the server will start with an integrity warning."
fi
python3 -c 'import json,sys; m=json.load(open(sys.argv[1],encoding="utf-8"))["buildMetadata"]; print("Build %s: %s, %s, %s" % (m["buildId"], m["commitSha"] or "no commit (UNVERIFIED)", m["revisionState"], m["source"]))' "$OUT/version.json"

echo ""
echo "Package summary ($OUT):"
printf '  %-16s %10s %10s\n' "Folder" "Files" "MB"
for dir in Data Data/packs/s9 server web runtime postgres licenses; do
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
  printf '  Data/packs/s9 before pack: %s files, %s MB -> after pack: %s files, %s MB\n' \
    "$S9_BEFORE_FILES" "$S9_BEFORE_MB" "$S9_AFTER_FILES" "$S9_AFTER_MB"
fi
if [ -n "${SERVER_WWWROOT_BEFORE_FILES:-}" ]; then
  printf '  server/wwwroot before: %s files, %s MB -> after: %s files, %s MB\n' \
    "$SERVER_WWWROOT_BEFORE_FILES" "$SERVER_WWWROOT_BEFORE_MB" "$SERVER_WWWROOT_AFTER_FILES" "$SERVER_WWWROOT_AFTER_MB"
fi
TOTAL_FILES="$(find "$OUT" -type f | wc -l | tr -d ' ')"
TOTAL_MB="$(du -sm "$OUT" | awk '{print $1}')"
printf '  %-16s %10s %10s\n' "TOTAL" "$TOTAL_FILES" "${mb:-$TOTAL_MB} MB"

echo "Done: $OUT"
