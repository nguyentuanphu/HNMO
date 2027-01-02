#!/usr/bin/env bash
# Package the macOS Desktop Player & Launcher bundle (HNMO.app) and HNMO-client-macos[-x64|-arm64].zip.
# Usage:
#   package-client-macos.sh -b <build-dir> -l <published-launcher-dir> -v <version> -o <out-app-or-dir> [-a <x64|arm64>] [-z <out-zip>]
set -euo pipefail

BUILD_DIR=""
LAUNCHER_DIR=""
VERSION=""
OUT_TARGET=""
OUT_ZIP=""
REQUESTED_ARCH=""

while [ "$#" -gt 0 ]; do
  case "$1" in
    -b|--build-dir)
      BUILD_DIR="${2:?Missing value for $1}"
      shift 2
      ;;
    -l|--launcher-dir)
      LAUNCHER_DIR="${2:?Missing value for $1}"
      shift 2
      ;;
    -v|--version)
      VERSION="${2:?Missing value for $1}"
      shift 2
      ;;
    -o|--output)
      OUT_TARGET="${2:?Missing value for $1}"
      shift 2
      ;;
    -a|--arch)
      REQUESTED_ARCH="${2:?Missing value for $1}"
      shift 2
      ;;
    -z|--zip)
      OUT_ZIP="${2:?Missing value for $1}"
      shift 2
      ;;
    -h|--help)
      echo "Usage: $0 -b <build-dir> -l <published-launcher-dir> -v <version> -o <out-app-or-dir> [-a <x64|arm64>] [-z <out-zip>]"
      exit 0
      ;;
    *)
      echo "Unknown option: $1" >&2
      exit 2
      ;;
  esac
done

case "$(printf '%s' "$REQUESTED_ARCH" | tr '[:upper:]' '[:lower:]')" in
  '') REQUESTED_ARCH="" ;;
  x64|x86_64) REQUESTED_ARCH="x64" ;;
  arm64|aarch64) REQUESTED_ARCH="arm64" ;;
  *)
    echo "ERROR: -a/--arch must be x64 or arm64 (got '$REQUESTED_ARCH')." >&2
    exit 2
    ;;
esac

if [ -z "$BUILD_DIR" ] || [ -z "$LAUNCHER_DIR" ] || [ -z "$VERSION" ] || [ -z "$OUT_TARGET" ]; then
  echo "ERROR: -b, -l, -v, and -o are required." >&2
  exit 2
fi

if [ ! -d "$BUILD_DIR" ]; then
  echo "ERROR: Build directory does not exist: $BUILD_DIR" >&2
  exit 1
fi

if [ ! -d "$LAUNCHER_DIR" ]; then
  echo "ERROR: Published launcher directory does not exist: $LAUNCHER_DIR" >&2
  exit 1
fi

TOOLS_DIR="$(cd "$(dirname "$0")" && pwd)"
REPO_ROOT="$(cd "$TOOLS_DIR/../../../.." && pwd)"
PYTHON_BIN="${PYTHON_BIN:-}"
if [ -z "$PYTHON_BIN" ]; then
  if command -v python3 >/dev/null 2>&1; then
    PYTHON_BIN="python3"
  elif command -v python >/dev/null 2>&1; then
    PYTHON_BIN="python"
  else
    echo "ERROR: python3 is required to package HNMO.app." >&2
    exit 1
  fi
fi

CLEAN_VERSION="${VERSION#v}"
BUNDLE_VERSION="${CLEAN_VERSION%%-*}"
if ! printf '%s' "$BUNDLE_VERSION" | grep -Eq '^[0-9]+(\.[0-9]+){1,2}$'; then
  BUNDLE_VERSION="1.0.0"
fi

STAGING_DIR="$(mktemp -d)"
cleanup() {
  rm -rf "$STAGING_DIR"
}
trap cleanup EXIT

APP_DIR="$STAGING_DIR/HNMO.app"
CONTENTS_DIR="$APP_DIR/Contents"
MACOS_DIR="$CONTENTS_DIR/MacOS"
RESOURCES_DIR="$CONTENTS_DIR/Resources"
mkdir -p "$MACOS_DIR" "$RESOURCES_DIR"

# 1. Stage launcher executable (and any companion Mach-O .dylibs).
#    Single-file builds live directly in Contents/MacOS/. Non-single-file builds place companion managed
#    .dll/.deps.json/.runtimeconfig.json files under Contents/Resources/launcher/ with a thin exec wrapper at
#    Contents/MacOS/HNMO so codesign --strict never rejects non-Mach-O payloads inside Contents/MacOS/.
LAUNCHER_EXE=""
if [ -f "$LAUNCHER_DIR/HNMO" ]; then
  LAUNCHER_EXE="$LAUNCHER_DIR/HNMO"
elif [ -f "$LAUNCHER_DIR/HNMO.ClientLauncher.MacOs" ]; then
  LAUNCHER_EXE="$LAUNCHER_DIR/HNMO.ClientLauncher.MacOs"
fi

if [ -z "$LAUNCHER_EXE" ]; then
  echo "ERROR: Launcher Mach-O binary 'HNMO' not found in: $LAUNCHER_DIR" >&2
  exit 1
fi

LAUNCHER_PAYLOAD_DIR="$RESOURCES_DIR/launcher"
HAS_LOOSE_DLL=0
shopt -s nullglob
LOOSE_DLLS=("$LAUNCHER_DIR"/*.dll)
if [ "${#LOOSE_DLLS[@]}" -gt 0 ]; then
  HAS_LOOSE_DLL=1
fi
shopt -u nullglob

if [ "$HAS_LOOSE_DLL" -eq 1 ]; then
  mkdir -p "$LAUNCHER_PAYLOAD_DIR"
  cp "$LAUNCHER_EXE" "$LAUNCHER_PAYLOAD_DIR/HNMO"
  chmod 0755 "$LAUNCHER_PAYLOAD_DIR/HNMO"
  LAUNCHER_REAL_BIN="$LAUNCHER_PAYLOAD_DIR/HNMO"
  shopt -s nullglob
  for dylib in "$LAUNCHER_DIR"/*.dylib; do
    cp "$dylib" "$LAUNCHER_PAYLOAD_DIR/"
    chmod 0755 "$LAUNCHER_PAYLOAD_DIR/$(basename "$dylib")"
  done
  for dll in "$LAUNCHER_DIR"/*.dll; do
    cp "$dll" "$LAUNCHER_PAYLOAD_DIR/"
    chmod 0644 "$LAUNCHER_PAYLOAD_DIR/$(basename "$dll")"
  done
  for cfg in "$LAUNCHER_DIR"/*.deps.json "$LAUNCHER_DIR"/*.runtimeconfig.json; do
    cp "$cfg" "$LAUNCHER_PAYLOAD_DIR/"
    chmod 0644 "$LAUNCHER_PAYLOAD_DIR/$(basename "$cfg")"
  done
  shopt -u nullglob
  cat > "$MACOS_DIR/HNMO" <<'SH'
#!/usr/bin/env bash
set -euo pipefail
APP_MACOS_DIR="$(cd "$(dirname "$0")" && pwd)"
exec "$APP_MACOS_DIR/../Resources/launcher/HNMO" "$@"
SH
  chmod 0755 "$MACOS_DIR/HNMO"
else
  cp "$LAUNCHER_EXE" "$MACOS_DIR/HNMO"
  chmod 0755 "$MACOS_DIR/HNMO"
  LAUNCHER_REAL_BIN="$MACOS_DIR/HNMO"
  shopt -s nullglob
  for dylib in "$LAUNCHER_DIR"/*.dylib; do
    cp "$dylib" "$MACOS_DIR/"
    chmod 0755 "$MACOS_DIR/$(basename "$dylib")"
  done
  shopt -u nullglob
fi

# 2. Bundle icon (Info.plist files are written after staging HNMO-game.app so LSMinimumSystemVersion inspects all Mach-O binaries).
ICON_SRC="$REPO_ROOT/client/src/source/App/Platform/macOS/MuMain.icns"
if [ -f "$ICON_SRC" ]; then
  cp "$ICON_SRC" "$RESOURCES_DIR/HNMO.icns"
  chmod 0644 "$RESOURCES_DIR/HNMO.icns"
fi

# 3. Locate and stage the C++ game client bundle as Contents/Resources/HNMO-game.app.
SOURCE_GAME_APP=""
if [ -d "$BUILD_DIR/Main.app" ]; then
  SOURCE_GAME_APP="$BUILD_DIR/Main.app"
elif [ -d "$BUILD_DIR/HNMO-game.app" ]; then
  SOURCE_GAME_APP="$BUILD_DIR/HNMO-game.app"
fi

GAME_ASSET_ROOT=""
TARGET_GAME_APP="$RESOURCES_DIR/HNMO-game.app"

if [ -n "$SOURCE_GAME_APP" ]; then
  cp -R "$SOURCE_GAME_APP" "$TARGET_GAME_APP"
  GAME_MACOS_DIR="$TARGET_GAME_APP/Contents/MacOS"
  GAME_RESOURCES_DIR="$TARGET_GAME_APP/Contents/Resources"
  mkdir -p "$GAME_MACOS_DIR" "$GAME_RESOURCES_DIR"

  if [ -d "$GAME_MACOS_DIR/Data" ]; then
    GAME_ASSET_ROOT="$GAME_MACOS_DIR"
  elif [ -d "$GAME_RESOURCES_DIR/Data" ]; then
    GAME_ASSET_ROOT="$GAME_RESOURCES_DIR"
  fi

  # Drop the single build-seeded config.ini written beside Main by CMake POST_BUILD (SeedConfigIfMissing.cmake),
  # matching Windows package-client.ps1's $leaveOut. Any stray config.ini or client.ini anywhere else fails below.
  rm -f "$GAME_MACOS_DIR/config.ini"

  rm -f "$GAME_RESOURCES_DIR/MuMain.icns" "$GAME_RESOURCES_DIR"/MuMainIcon* 2>/dev/null || true
  if [ -f "$RESOURCES_DIR/HNMO.icns" ]; then
    cp "$RESOURCES_DIR/HNMO.icns" "$GAME_RESOURCES_DIR/HNMO.icns"
  fi

  # Ensure Main and *.dylib inside HNMO-game.app/Contents/MacOS are executable.
  if [ -f "$GAME_MACOS_DIR/Main" ]; then
    chmod 0755 "$GAME_MACOS_DIR/Main"
  fi
  shopt -s nullglob
  for gdylib in "$GAME_MACOS_DIR"/*.dylib; do
    chmod 0755 "$gdylib"
  done
  shopt -u nullglob
elif [ -f "$BUILD_DIR/Main" ]; then
  mkdir -p "$TARGET_GAME_APP/Contents/MacOS" "$TARGET_GAME_APP/Contents/Resources"
  cp "$BUILD_DIR/Main" "$TARGET_GAME_APP/Contents/MacOS/Main"
  chmod 0755 "$TARGET_GAME_APP/Contents/MacOS/Main"
  shopt -s nullglob
  for gdylib in "$BUILD_DIR"/*.dylib; do
    cp "$gdylib" "$TARGET_GAME_APP/Contents/MacOS/"
    chmod 0755 "$TARGET_GAME_APP/Contents/MacOS/$(basename "$gdylib")"
  done
  shopt -u nullglob
  GAME_ASSET_ROOT="$BUILD_DIR"
else
  echo "ERROR: Could not find Main.app, HNMO-game.app, or Main binary in $BUILD_DIR" >&2
  exit 1
fi

# Collect all bundled Mach-O executables and .dylibs (launcher, HNMO-game.app Main, HNMO.Client.Library.dylib, etc.).
MACHO_FILES=()
if [ -f "$LAUNCHER_REAL_BIN" ]; then
  MACHO_FILES+=("$LAUNCHER_REAL_BIN")
fi
if [ -f "$TARGET_GAME_APP/Contents/MacOS/Main" ]; then
  MACHO_FILES+=("$TARGET_GAME_APP/Contents/MacOS/Main")
fi
MACHO_SEARCH_DIRS=("$MACOS_DIR" "$TARGET_GAME_APP/Contents/MacOS")
if [ -d "$LAUNCHER_PAYLOAD_DIR" ]; then
  MACHO_SEARCH_DIRS+=("$LAUNCHER_PAYLOAD_DIR")
fi
while IFS= read -r -d '' dylib_bin; do
  MACHO_FILES+=("$dylib_bin")
done < <(find "${MACHO_SEARCH_DIRS[@]}" -type f -name '*.dylib' -print0)

# The oldest macOS the bundle runs on is the highest minimum across EVERY Mach-O binary and fat-binary slice
# (LC_BUILD_VERSION minos and legacy LC_VERSION_MIN_MACOSX version), including HNMO.Client.Library.dylib.
MIN_MACOS="15.0"
if command -v otool >/dev/null 2>&1 && [ "${#MACHO_FILES[@]}" -gt 0 ]; then
  MIN_MACOS="$("$PYTHON_BIN" - "${MACHO_FILES[@]}" <<'PY'
import re
import subprocess
import sys

ver_re = re.compile(r"^(\d+)(?:\.(\d+))?(?:\.(\d+))?$")

def parse_ver(raw: str):
    m = ver_re.match(raw.strip())
    if not m:
        return None
    return (int(m.group(1)), int(m.group(2) or 0), int(m.group(3) or 0))

def fmt_ver(v):
    return f"{v[0]}.{v[1]}.{v[2]}" if v[2] else f"{v[0]}.{v[1]}"

best = None
for path in sys.argv[1:]:
    res = subprocess.run(["otool", "-l", path], text=True, capture_output=True)
    if res.returncode != 0:
        continue
    in_min_macosx = False
    for line in res.stdout.splitlines():
        s = line.strip()
        parts = s.split()
        if not parts:
            continue
        if parts[0] == "cmd":
            in_min_macosx = (len(parts) > 1 and parts[1] == "LC_VERSION_MIN_MACOSX")
            continue
        if parts[0] == "minos" and len(parts) >= 2:
            v = parse_ver(parts[1])
            if v and (best is None or v > best):
                best = v
        elif in_min_macosx and parts[0] == "version" and len(parts) >= 2:
            v = parse_ver(parts[1])
            if v and (best is None or v > best):
                best = v
            in_min_macosx = False

print(fmt_ver(best) if best else "15.0")
PY
)"
fi

# Write outer HNMO.app Info.plist with hnmo:// deep-link scheme and inner HNMO-game.app Info.plist cleanly.
# Bundle IDs remain distinct from server LaunchAgent/build-dmg.sh (com.hnmo.launcher) and match MacOsCredentialStore (org.hnmo.launcher.account).
"$PYTHON_BIN" - "$CONTENTS_DIR/Info.plist" "$BUNDLE_VERSION" "$CLEAN_VERSION" "$MIN_MACOS" <<'PY'
import plistlib
import sys
from pathlib import Path

out_path = Path(sys.argv[1])
short_ver = sys.argv[2]
full_ver = sys.argv[3]
min_macos = sys.argv[4]

plist = {
    "CFBundleDevelopmentRegion": "en",
    "CFBundleDisplayName": "HNMO",
    "CFBundleExecutable": "HNMO",
    "CFBundleIconFile": "HNMO.icns",
    "CFBundleIdentifier": "org.hnmo.launcher",
    "CFBundleInfoDictionaryVersion": "6.0",
    "CFBundleName": "HNMO",
    "CFBundlePackageType": "APPL",
    "CFBundleShortVersionString": short_ver,
    "CFBundleVersion": full_ver,
    "LSApplicationCategoryType": "public.app-category.games",
    "LSMinimumSystemVersion": min_macos,
    "NSHighResolutionCapable": True,
    "NSSupportsAutomaticGraphicsSwitching": True,
    "CFBundleURLTypes": [
        {
            "CFBundleURLName": "org.hnmo.join",
            "CFBundleURLSchemes": ["hnmo"],
        }
    ],
}

with out_path.open("wb") as fh:
    plistlib.dump(plist, fh)
PY
chmod 0644 "$CONTENTS_DIR/Info.plist"

"$PYTHON_BIN" - "$TARGET_GAME_APP/Contents/Info.plist" "$BUNDLE_VERSION" "$CLEAN_VERSION" "$MIN_MACOS" <<'PY'
import plistlib
import sys
from pathlib import Path

plist_path = Path(sys.argv[1])
short_ver = sys.argv[2]
full_ver = sys.argv[3]
min_macos = sys.argv[4]

if plist_path.is_file():
    with plist_path.open("rb") as fh:
        data = plistlib.load(fh)
else:
    data = {}

data["CFBundleDisplayName"] = "HNMO Game"
data["CFBundleName"] = "HNMO Game"
data["CFBundleIdentifier"] = "org.hnmo.game"
data["CFBundleIconFile"] = "HNMO.icns"
data["CFBundleExecutable"] = data.get("CFBundleExecutable", "Main")
data["CFBundleShortVersionString"] = short_ver
data["CFBundleVersion"] = full_ver
data["LSMinimumSystemVersion"] = min_macos
data["NSHighResolutionCapable"] = True

with plist_path.open("wb") as fh:
    plistlib.dump(data, fh)
PY
chmod 0644 "$TARGET_GAME_APP/Contents/Info.plist"

if [ -z "$GAME_ASSET_ROOT" ]; then
  if [ -d "$BUILD_DIR/Data" ]; then
    GAME_ASSET_ROOT="$BUILD_DIR"
  elif [ -d "$REPO_ROOT/client/src/bin/Data" ]; then
    GAME_ASSET_ROOT="$REPO_ROOT/client/src/bin"
  else
    echo "ERROR: Could not locate Data/ assets in $BUILD_DIR or repository checkout." >&2
    exit 1
  fi
fi

# 4. Stage data and fonts to prepare the data packs (converting .wav -> .ogg when ffmpeg is present).
PACK_STAGE="$STAGING_DIR/pack-stage"
mkdir -p "$PACK_STAGE/Data"
cp -R "$GAME_ASSET_ROOT/Data/." "$PACK_STAGE/Data/"
if [ -d "$GAME_ASSET_ROOT/Data_S9" ]; then
  mkdir -p "$PACK_STAGE/Data_S9"
  cp -R "$GAME_ASSET_ROOT/Data_S9/." "$PACK_STAGE/Data_S9/"
fi
if [ -d "$GAME_ASSET_ROOT/shaders" ]; then
  mkdir -p "$PACK_STAGE/shaders"
  cp -R "$GAME_ASSET_ROOT/shaders/." "$PACK_STAGE/shaders/"
fi

# Stage fonts into PACK_STAGE/fonts (optional pyftsubset), copying licence/notice files to Contents/Resources/licenses/.
FONT_SRC=""
if [ -d "$GAME_ASSET_ROOT/fonts" ]; then
  FONT_SRC="$GAME_ASSET_ROOT/fonts"
elif [ -d "$BUILD_DIR/fonts" ]; then
  FONT_SRC="$BUILD_DIR/fonts"
elif [ -d "$REPO_ROOT/client/src/bin/fonts" ]; then
  FONT_SRC="$REPO_ROOT/client/src/bin/fonts"
fi

if [ -z "$FONT_SRC" ]; then
  echo "ERROR: Could not locate bundled fonts/ directory for the data packs." >&2
  exit 1
fi

mkdir -p "$PACK_STAGE/fonts"
cp -R "$FONT_SRC/." "$PACK_STAGE/fonts/"
if command -v pyftsubset >/dev/null 2>&1; then
  while IFS= read -r -d '' font_file; do
    font_base_lc="$(basename "$font_file" | tr '[:upper:]' '[:lower:]')"
    case "$font_base_lc" in
      nanum*|notosanscjk*|notoserifcjk*|notosansjp*|notosanskr*|notosanssc*|notosanstc*|*cjk*|*hangul*|sourcehansans*|sourcehanserif*)
        continue
        ;;
    esac
    sub_tmp="${font_file}.subset.tmp"
    if pyftsubset "$font_file" --unicodes="U+0020-007E,U+00A0-024F,U+1E00-1EFF,U+2000-206F,U+20A0-20CF" --layout-features='*' --output-file="$sub_tmp" >/dev/null 2>&1 && [ -s "$sub_tmp" ]; then
      mv "$sub_tmp" "$font_file"
    else
      rm -f "$sub_tmp"
    fi
  done < <(find "$PACK_STAGE/fonts" -type f \( -iname '*.ttf' -o -iname '*.otf' \) -print0)
fi
while IFS= read -r -d '' lic_file; do
  rel_lic="${lic_file#"$PACK_STAGE/fonts/"}"
  if [ "$rel_lic" = "$lic_file" ] || [ -z "$rel_lic" ]; then
    echo "ERROR: Font license file escaped fonts staging directory: $lic_file" >&2
    exit 1
  fi
  dest_lic="$RESOURCES_DIR/licenses/$rel_lic"
  dest_dir="$(dirname "$dest_lic")"
  dest_base_lc="$(basename "$dest_lic" | tr '[:upper:]' '[:lower:]')"
  if [ -e "$dest_lic" ]; then
    echo "ERROR: Duplicate font license destination path: $rel_lic" >&2
    exit 1
  fi
  if [ -d "$dest_dir" ]; then
    while IFS= read -r -d '' existing_lic; do
      existing_base_lc="$(basename "$existing_lic" | tr '[:upper:]' '[:lower:]')"
      if [ "$existing_base_lc" = "$dest_base_lc" ]; then
        echo "ERROR: Duplicate font license destination path: $rel_lic" >&2
        exit 1
      fi
    done < <(find "$dest_dir" -maxdepth 1 -type f -print0)
  fi
  mkdir -p "$dest_dir"
  cp "$lic_file" "$dest_lic"
done < <(find "$PACK_STAGE/fonts" -type f \( \
  -iname 'ofl.txt' -o -iname 'license*' -o -iname 'notice*' -o \
  -iname '*-license' -o -iname '*-license.txt' -o \
  -iname '*-notice' -o -iname '*-notice.txt' \
\) -print0)

if [ ! -d "$RESOURCES_DIR/licenses" ] || [ -z "$(find "$RESOURCES_DIR/licenses" -type f -print -quit)" ]; then
  echo "ERROR: Missing or empty Contents/Resources/licenses/ directory." >&2
  exit 1
fi

if command -v ffmpeg >/dev/null 2>&1; then
  while IFS= read -r -d '' wav_file; do
    ogg_file="${wav_file%.*}.ogg"
    if [ ! -f "$ogg_file" ]; then
      # Bit-exact: without these flags every file gets a random stream number, and the sound pack changes with every build.
      if ffmpeg -nostdin -hide_banner -loglevel error -y -i "$wav_file" -map_metadata -1 -fflags +bitexact -flags:a +bitexact -c:a libvorbis -q:a 4 "$ogg_file" </dev/null; then
        if [ -s "$ogg_file" ]; then
          rm -f "$wav_file"
        else
          rm -f "$ogg_file"
        fi
      else
        rm -f "$ogg_file"
      fi
    fi
  done < <(find "$PACK_STAGE/Data" -type f \( -iname '*.wav' \) -print0)
fi

# Fail before pack-client-data.py if any stray config.ini or client.ini exists in Data/, Data_S9/, Contents/MacOS/, or staging sources.
if [ -n "$(find "$PACK_STAGE" \( -iname 'config.ini' -o -iname 'client.ini' \) -print -quit)" ] || \
   [ -n "$(find "$APP_DIR" \( -iname 'config.ini' -o -iname 'client.ini' \) -print -quit)" ]; then
  echo "ERROR: config.ini or client.ini must not exist in Data/, Data_S9/, Contents/MacOS/, or client staging source (settings live in ~/Library/Application Support/HNMO/client.ini)." >&2
  find "$PACK_STAGE" "$APP_DIR" \( -iname 'config.ini' -o -iname 'client.ini' \) >&2 || true
  exit 1
fi

if find "$PACK_STAGE" -iname 'hnmo-server.json' | grep -q .; then
  echo "ERROR: hnmo-server.json must not be embedded inside HNMO-client-macos package." >&2
  exit 1
fi

mkdir -p "$RESOURCES_DIR/Data"
"$PYTHON_BIN" "$TOOLS_DIR/pack-client-data.py" pack \
  --client-dir "$PACK_STAGE" \
  --out-data-dir "$RESOURCES_DIR/Data" \
  --require-s9-interface

# Copy shaders/ alongside Data/ inside HNMO.app/Contents/Resources/. Data_S9 is only inside its pack, as in the
# Windows package: loose Season 9 files are refused by check-s9-leak.py.
if [ -d "$GAME_ASSET_ROOT/shaders" ]; then
  mkdir -p "$RESOURCES_DIR/shaders"
  cp -R "$GAME_ASSET_ROOT/shaders/." "$RESOURCES_DIR/shaders/"
elif [ -d "$BUILD_DIR/shaders" ]; then
  mkdir -p "$RESOURCES_DIR/shaders"
  cp -R "$BUILD_DIR/shaders/." "$RESOURCES_DIR/shaders/"
fi

# 5. Fonts are packed inside Data/hnmo.pak; strip any loose fonts or icon files copied from the build tree.
rm -f "$TARGET_GAME_APP/Contents/MacOS/HNMOIcon.png" \
      "$TARGET_GAME_APP/Contents/MacOS/HNMO.ico" \
      "$TARGET_GAME_APP/Contents/Resources/HNMOIcon.png" \
      "$TARGET_GAME_APP/Contents/Resources/HNMO.ico" 2>/dev/null || true

# 6. Strip duplicated Data/Data_S9/fonts/shaders from inner HNMO-game.app/Contents/MacOS
#    so codesign --strict sees ONLY Mach-O binaries inside Contents/MacOS/.
#    (Only the single CMake POST_BUILD-seeded Contents/MacOS/config.ini is dropped in step 3; stray config.ini/client.ini fail.)
rm -rf "$TARGET_GAME_APP/Contents/MacOS/Data" \
       "$TARGET_GAME_APP/Contents/MacOS/Data_S9" \
       "$TARGET_GAME_APP/Contents/MacOS/fonts" \
       "$TARGET_GAME_APP/Contents/MacOS/shaders" \
       "$TARGET_GAME_APP/Contents/Resources/Data" \
       "$TARGET_GAME_APP/Contents/Resources/Data_S9" \
       "$TARGET_GAME_APP/Contents/Resources/fonts" \
       "$TARGET_GAME_APP/Contents/Resources/shaders" \
       "$TARGET_GAME_APP/Contents/MacOS/config.ini.template" \
       "$TARGET_GAME_APP/Contents/MacOS/version.txt" \
       "$TARGET_GAME_APP/Contents/MacOS/release-version.txt" 2>/dev/null || true

# Check architecture consistency across all Mach-O binaries before writing README/zip name.
FINAL_ARCH="$REQUESTED_ARCH"
if command -v lipo >/dev/null 2>&1 && [ "${#MACHO_FILES[@]}" -gt 0 ]; then
  FINAL_ARCH="$("$PYTHON_BIN" - "$APP_DIR" "$REQUESTED_ARCH" "${MACHO_FILES[@]}" <<'PY'
import subprocess
import sys
from pathlib import Path

app_dir = Path(sys.argv[1])
requested = sys.argv[2]
binaries = [Path(p) for p in sys.argv[3:]]

seen = {}
for b in binaries:
    res = subprocess.run(["lipo", "-archs", str(b)], text=True, capture_output=True)
    if res.returncode != 0:
        sys.stderr.write(f"ERROR: lipo -archs failed for {b.relative_to(app_dir)}: {res.stderr.strip()}\n")
        sys.exit(1)
    archs = tuple(sorted(set(res.stdout.split())))
    if not archs:
        sys.stderr.write(f"ERROR: lipo -archs returned no architecture for {b.relative_to(app_dir)}.\n")
        sys.exit(1)
    seen[str(b.relative_to(app_dir))] = archs

unique_sets = set(seen.values())
if len(unique_sets) != 1:
    sys.stderr.write("ERROR: Architecture mismatch inside HNMO.app:\n")
    for rel, archs in sorted(seen.items()):
        sys.stderr.write(f"  {rel}: {' '.join(archs)}\n")
    sys.exit(1)

archs = next(iter(unique_sets))
if archs == ("x86_64",):
    detected = "x64"
elif archs == ("arm64",):
    detected = "arm64"
elif archs == ("arm64", "x86_64"):
    detected = "universal"
else:
    detected = "-".join(archs)

if requested and detected != "universal" and detected != requested:
    sys.stderr.write(f"ERROR: Requested arch '{requested}' does not match binary arch '{detected}' ({' '.join(archs)}).\n")
    sys.exit(1)

print(requested or detected)
PY
)"
fi

case "$FINAL_ARCH" in
  x64)
    ARCH_TEXT_EN="an Intel Mac (x64)"
    ARCH_TEXT_VI="máy Mac dùng chip Intel (x64)"
    ;;
  arm64)
    ARCH_TEXT_EN="a Mac with Apple silicon (M1 or newer)"
    ARCH_TEXT_VI="máy Mac dùng chip Apple (M1 trở lên)"
    ;;
  *)
    ARCH_TEXT_EN="an Intel or Apple silicon Mac"
    ARCH_TEXT_VI="máy Mac dùng chip Intel hoặc Apple (M1 trở lên)"
    ;;
esac

# 7. Write version markers and clean macOS README.txt into Contents/Resources/.
# User settings (~/Library/Application Support/HNMO/client.ini), logs, saves, and updates stay outside HNMO.app.
printf '%s\n' "$CLEAN_VERSION" > "$RESOURCES_DIR/version.txt"
printf '%s\n' "$CLEAN_VERSION" > "$RESOURCES_DIR/release-version.txt"

"$PYTHON_BIN" - "$RESOURCES_DIR/README.txt" "${MIN_MACOS%.0}" "$ARCH_TEXT_EN" "$ARCH_TEXT_VI" <<'PY'
import sys
from pathlib import Path

out_path, min_macos, arch_en, arch_vi = sys.argv[1:5]
text = f"""HNMO Desktop Player & Launcher (macOS)
======================================

Getting Started
---------------
HNMO needs {arch_en} and macOS {min_macos} or newer.

1. Drag HNMO.app to the Applications folder first. Do not open it straight from Downloads:
   macOS may otherwise run a temporary read-only copy where hnmo-server.json beside the app
   is not seen and updates cannot apply cleanly.
2. Double-click HNMO.app to open the launcher (see "First open" below).
   - Or click "Play" on an HNMO server website to open the hnmo://join link automatically.
3. Choose your server and realm (Season 6.3, Season 9, Arena, or Classic 0.97d), then click Play.
   - To pre-configure a server offline, place hnmo-server.json beside HNMO.app.
   - All user data stays outside HNMO.app (never inside the app bundle):
     - Game settings: ~/Library/Application Support/HNMO/client.ini
     - Game logs (HNMO-error.log): ~/Library/Application Support/HNMO/logs/
     - Screenshots (Print Screen): ~/Pictures/HNMO/
       (fallback: ~/Library/Application Support/HNMO/screenshots/)
     - Launcher settings, updates, and launcher-errors.log:
       ~/Library/Application Support/HNMO-client/
   - Tip: ~/Library is hidden in Finder. Press Cmd+Shift+G (Go -> Go to Folder...) and paste
     one of the paths above.

First open
----------
HNMO is not registered with Apple, so macOS blocks it the first time and says it
cannot check the app. Only continue if you downloaded HNMO from its official page
or from a server you trust.
1. Double-click HNMO.app, then click "Done" (do not move the app to the Trash).
2. Open System Settings -> Privacy & Security and scroll down to Security.
3. Next to the message about HNMO, click "Open Anyway" and confirm with your password or Touch ID.
macOS asks only once. Later you open HNMO with a normal double-click.

Support & Maintenance
---------------------
- Settings: adjust resolution, windowed mode, graphics quality, sound/music volume, and language.
- Support -> Verify & repair game files: checks every data pack in Data/ against the signed list and downloads only what is damaged.
- Support -> Export problem report (.zip): creates a redacted diagnostic archive without passwords/tickets.


HNMO cho máy Mac (tiếng Việt)
=============================

HNMO cần {arch_vi} và macOS {min_macos} trở lên.

Bắt đầu
-------
1. Kéo HNMO.app vào thư mục Applications (Ứng dụng) trước. Đừng mở thẳng từ mục
   Tải về (Downloads): macOS có thể chạy một bản tạm chỉ đọc, không thấy tệp
   hnmo-server.json đặt cạnh ứng dụng và không áp dụng được bản cập nhật.
2. Nhấp đúp vào HNMO.app để mở (xem mục "Mở lần đầu" bên dưới).
   - Hoặc bấm "Play" / "Chơi" trên trang web server HNMO để tự mở liên kết hnmo://join.
3. Chọn server và season (Season 6.3, Season 9, Arena hoặc Classic 0.97d) rồi bấm "Vào game".
   - Để cấu hình sẵn server ngoại tuyến, đặt hnmo-server.json cạnh HNMO.app.
   - Mọi dữ liệu người dùng luôn nằm ngoài HNMO.app (không bao giờ ghi vào trong gói ứng dụng):
     - Cài đặt game: ~/Library/Application Support/HNMO/client.ini
     - Nhật ký game (HNMO-error.log): ~/Library/Application Support/HNMO/logs/
     - Ảnh chụp màn hình (Print Screen): ~/Pictures/HNMO/
       (dự phòng: ~/Library/Application Support/HNMO/screenshots/)
     - Cài đặt launcher, bản cập nhật và launcher-errors.log:
       ~/Library/Application Support/HNMO-client/
   - Mẹo: thư mục ~/Library bị ẩn trong Finder. Bấm Cmd+Shift+G (Đi -> Đi tới Thư mục...)
     rồi dán một trong các đường dẫn trên.

Mở lần đầu
----------
HNMO chưa đăng ký với Apple nên lần đầu macOS sẽ chặn và báo không kiểm tra được
ứng dụng. Chỉ mở tiếp nếu bạn tải HNMO từ trang chính thức hoặc từ server bạn tin tưởng.
1. Nhấp đúp vào HNMO.app rồi bấm "Xong" (Done) — đừng chuyển ứng dụng vào Thùng rác.
2. Mở Cài đặt hệ thống -> Quyền riêng tư & Bảo mật, kéo xuống phần Bảo mật.
3. Bên cạnh thông báo về HNMO, bấm "Vẫn mở" (Open Anyway) rồi xác nhận bằng mật khẩu hoặc Touch ID.
macOS chỉ hỏi một lần. Những lần sau bạn chỉ cần nhấp đúp để mở.

Hỗ trợ & Bảo trì
----------------
- Cài đặt: chỉnh độ phân giải, chế độ cửa sổ, chất lượng đồ họa, âm lượng và ngôn ngữ.
- Hỗ trợ -> Sửa lỗi tệp game: kiểm tra từng gói dữ liệu trong Data/ theo danh sách đã ký và chỉ tải lại phần bị hỏng.
- Hỗ trợ -> Xuất báo lỗi (.zip): tạo tệp chẩn đoán đã ẩn mật khẩu và vé đăng nhập.
"""
with Path(out_path).open("w", encoding="utf-8", newline="\n") as fh:
    fh.write(text)
PY

# 8. Strip debug bloat and verify zero forbidden/leaked artifacts anywhere inside HNMO.app.
find "$APP_DIR" -type f \( \
  -name '*.pdb' -o -name '*.dbg' -o -name '*.map' -o -name '*.a' -o \
  -name 'hnmo_s9_import*' -o -name 'Data_S9.same-as-Data.txt' -o \
  -name 'config.ini.template' -o -name '.DS_Store' \
\) -delete

find "$APP_DIR" -type d -name '*.dSYM' -exec rm -rf {} + 2>/dev/null || true

if find "$APP_DIR" -iname 'hnmo-server.json' | grep -q .; then
  echo "ERROR: hnmo-server.json must not be embedded inside HNMO-client-macos package." >&2
  exit 1
fi

if [ -n "$(find "$APP_DIR" \( -iname 'config.ini' -o -iname 'client.ini' \) -print -quit)" ]; then
  echo "ERROR: config.ini or client.ini must not be bundled inside HNMO.app (settings live in ~/Library/Application Support/HNMO/client.ini)." >&2
  exit 1
fi

if [ -n "$(find "$APP_DIR" \( -type d \( -iname 'save' -o -iname 'logs' -o -iname 'updates' \) -o -type f -iname '*.update' \) -print -quit)" ]; then
  echo "ERROR: Writable runtime state or updates (save/, logs/, updates/, *.update) must not be bundled inside HNMO.app." >&2
  exit 1
fi

if find "$APP_DIR" \( -iname 'main.exe' -o -iname 'muerror.log' -o -iname 'mumainicon*' -o -iname 'rocket_16x*' \) | grep -q .; then
  echo "ERROR: Forbidden legacy filenames found inside HNMO.app." >&2
  exit 1
fi

if find "$APP_DIR" \( -type d -iname 'fonts' -o -type f \( -iname '*.ttf' -o -iname '*.otf' -o -iname 'hnmoicon.png' -o -iname 'hnmo.ico' \) \) | grep -q .; then
  echo "ERROR: Loose fonts or icon files found inside HNMO.app." >&2
  exit 1
fi

if [ ! -d "$RESOURCES_DIR/licenses" ] || [ -z "$(find "$RESOURCES_DIR/licenses" -type f -print -quit)" ]; then
  echo "ERROR: Missing or empty Contents/Resources/licenses/ directory." >&2
  exit 1
fi

# Reject Windows drive-letter paths (A:-Z:) or Unix home-directory path leaks across text, config, JSON, and plist files.
"$PYTHON_BIN" - "$APP_DIR" <<'PY'
import re
import sys
from pathlib import Path

app_dir = Path(sys.argv[1])
drive_re = re.compile(r"(?<![A-Za-z0-9_:/\\])[A-Za-z]:[\\/]")
home_re = re.compile(r"/(?:Users|home)/[A-Za-z0-9._-]+")
scan_exts = {".plist", ".json", ".txt", ".xml", ".ini", ".sh"}
hits = []
for path in sorted(app_dir.rglob("*")):
    if not path.is_file():
        continue
    rel = path.relative_to(app_dir)
    parts_low = {p.lower() for p in rel.parts}
    if "licenses" in parts_low or "shaders" in parts_low:
        continue
    if path.suffix.lower() not in scan_exts and path.name not in ("README.txt", "Info.plist"):
        continue
    text = path.read_text(encoding="utf-8", errors="ignore")
    for line_no, line in enumerate(text.splitlines(), 1):
        if drive_re.search(line) or home_re.search(line):
            hits.append(f"{rel.as_posix()}:{line_no}: {line.strip()}")
if hits:
    sys.stderr.write("ERROR: Local path leak detected inside HNMO.app:\n" + "\n".join(hits) + "\n")
    sys.exit(1)
PY

# Every program must run on a Mac without developer tools: it may only use macOS's own libraries and libraries inside the
# app. A library from the build machine (Homebrew) would stop the game at start on every other Mac.
if command -v otool >/dev/null 2>&1 && [ "${#MACHO_FILES[@]}" -gt 0 ]; then
  "$PYTHON_BIN" - "$APP_DIR" "${MACHO_FILES[@]}" <<'PY'
import os
import subprocess
import sys
from pathlib import Path

app_dir = Path(sys.argv[1])
binaries = [Path(p) for p in sys.argv[2:]]

foreign = 0
for binary in binaries:
    rel_bin = binary.relative_to(app_dir)
    own_res = subprocess.run(["otool", "-D", str(binary)], text=True, capture_output=True)
    own_ids = set()
    if own_res.returncode == 0:
        for line in own_res.stdout.splitlines():
            s = line.strip()
            if s and not s.endswith(":"):
                own_ids.add(s)
    link_res = subprocess.run(["otool", "-L", str(binary)], text=True, capture_output=True)
    if link_res.returncode != 0:
        sys.stderr.write(f"ERROR: otool cannot read {rel_bin}.\n")
        sys.exit(1)
    # Locate enclosing bundle Contents/Frameworks when present.
    frameworks_dir = None
    for parent in binary.parents:
        if parent.name == "Contents":
            frameworks_dir = parent / "Frameworks"
            break
    for line in link_res.stdout.splitlines():
        if not line or not line[0].isspace():
            continue
        lib = line.strip().split()[0]
        if not lib or lib in own_ids or lib.startswith("/usr/lib/") or lib.startswith("/System/Library/"):
            continue
        if lib.startswith(("@rpath/", "@loader_path/", "@executable_path/")):
            suffix = lib.split("/", 1)[1]
            candidates = [
                binary.parent / Path(suffix).name,
                binary.parent / suffix,
                binary.parent.parent / "Frameworks" / suffix,
            ]
            if frameworks_dir is not None:
                candidates.append(frameworks_dir / suffix)
            if any(c.is_file() for c in candidates):
                continue
        sys.stderr.write(f"ERROR: {rel_bin} needs {lib}, which is not in the app.\n")
        foreign = 1

if foreign:
    sys.exit(1)
PY
fi

# 9. Strip quarantine and apply inside-out ad-hoc macOS codesign (NO deprecated --deep on signing; --deep stays on --verify).
if command -v xattr >/dev/null 2>&1; then
  xattr -cr "$APP_DIR" || true
fi

if command -v codesign >/dev/null 2>&1; then
  shopt -s nullglob
  for gdylib in "$TARGET_GAME_APP/Contents/MacOS"/*.dylib; do
    codesign --force --sign - "$gdylib"
  done
  if [ -f "$TARGET_GAME_APP/Contents/MacOS/Main" ]; then
    codesign --force --sign - "$TARGET_GAME_APP/Contents/MacOS/Main"
  fi
  codesign --force --sign - "$TARGET_GAME_APP"
  if [ -d "$LAUNCHER_PAYLOAD_DIR" ]; then
    for ldylib in "$LAUNCHER_PAYLOAD_DIR"/*.dylib; do
      codesign --force --sign - "$ldylib"
    done
    if [ -f "$LAUNCHER_PAYLOAD_DIR/HNMO" ]; then
      codesign --force --sign - "$LAUNCHER_PAYLOAD_DIR/HNMO"
    fi
  fi
  for ldylib in "$MACOS_DIR"/*.dylib; do
    codesign --force --sign - "$ldylib"
  done
  if [ "$HAS_LOOSE_DLL" -eq 0 ] && [ -f "$MACOS_DIR/HNMO" ]; then
    codesign --force --sign - "$MACOS_DIR/HNMO"
  fi
  shopt -u nullglob
  codesign --force --sign - "$APP_DIR"
  codesign --verify --strict --deep "$APP_DIR"
fi

# 10. Deliver HNMO.app and optional HNMO-client-macos[-x64|-arm64].zip + .sha256.
if [[ "$OUT_TARGET" == *.app ]]; then
  FINAL_APP_DIR="$OUT_TARGET"
  mkdir -p "$(dirname "$FINAL_APP_DIR")"
  rm -rf "$FINAL_APP_DIR"
  if command -v ditto >/dev/null 2>&1 && [ "$(uname -s 2>/dev/null || echo '')" = "Darwin" ]; then
    ditto "$APP_DIR" "$FINAL_APP_DIR"
  else
    cp -R "$APP_DIR" "$FINAL_APP_DIR"
  fi
  FINAL_ZIP="$OUT_ZIP"
else
  mkdir -p "$OUT_TARGET"
  FINAL_APP_DIR="$OUT_TARGET/HNMO.app"
  rm -rf "$FINAL_APP_DIR"
  if command -v ditto >/dev/null 2>&1 && [ "$(uname -s 2>/dev/null || echo '')" = "Darwin" ]; then
    ditto "$APP_DIR" "$FINAL_APP_DIR"
  else
    cp -R "$APP_DIR" "$FINAL_APP_DIR"
  fi
  if [ -n "$OUT_ZIP" ]; then
    FINAL_ZIP="$OUT_ZIP"
  elif [ "$FINAL_ARCH" = "x64" ] || [ "$FINAL_ARCH" = "arm64" ]; then
    FINAL_ZIP="$OUT_TARGET/HNMO-client-macos-$FINAL_ARCH.zip"
  else
    FINAL_ZIP="$OUT_TARGET/HNMO-client-macos.zip"
  fi
fi

if [ -n "$FINAL_ZIP" ]; then
  mkdir -p "$(dirname "$FINAL_ZIP")"
  rm -f "$FINAL_ZIP" "${FINAL_ZIP}.sha256"
  if command -v ditto >/dev/null 2>&1 && [ "$(uname -s 2>/dev/null || echo '')" = "Darwin" ]; then
    ditto -c -k --sequesterRsrc --keepParent "$FINAL_APP_DIR" "$FINAL_ZIP"
  elif command -v zip >/dev/null 2>&1; then
    (cd "$(dirname "$FINAL_APP_DIR")" && zip -qry "$(basename "$FINAL_ZIP")" "$(basename "$FINAL_APP_DIR")")
    if [ "$(dirname "$FINAL_APP_DIR")/$(basename "$FINAL_ZIP")" != "$FINAL_ZIP" ]; then
      mv "$(dirname "$FINAL_APP_DIR")/$(basename "$FINAL_ZIP")" "$FINAL_ZIP"
    fi
  else
    "$PYTHON_BIN" - "$FINAL_APP_DIR" "$FINAL_ZIP" <<'PY'
import os
import stat
import sys
import zipfile
from pathlib import Path

app_dir = Path(sys.argv[1]).resolve()
zip_path = Path(sys.argv[2]).resolve()
root_parent = app_dir.parent

with zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED) as zf:
    for path in sorted(app_dir.rglob("*")):
        rel = path.relative_to(root_parent).as_posix()
        if path.is_dir():
            continue
        info = zipfile.ZipInfo(rel)
        mode = path.stat().st_mode
        if os.access(path, os.X_OK) or "/Contents/MacOS/" in ("/" + rel) or rel.endswith(".dylib"):
            info.external_attr = ((stat.S_IFREG | 0o755) & 0xFFFF) << 16
        else:
            info.external_attr = ((stat.S_IFREG | (mode & 0o644 or 0o644)) & 0xFFFF) << 16
        info.compress_type = zipfile.ZIP_DEFLATED
        zf.writestr(info, path.read_bytes())
PY
  fi

  if command -v shasum >/dev/null 2>&1; then
    (cd "$(dirname "$FINAL_ZIP")" && shasum -a 256 "$(basename "$FINAL_ZIP")" > "$(basename "$FINAL_ZIP").sha256")
  elif command -v sha256sum >/dev/null 2>&1; then
    (cd "$(dirname "$FINAL_ZIP")" && sha256sum "$(basename "$FINAL_ZIP")" > "$(basename "$FINAL_ZIP").sha256")
  else
    "$PYTHON_BIN" - "$FINAL_ZIP" <<'PY'
import hashlib
import sys
from pathlib import Path

zip_path = Path(sys.argv[1])
digest = hashlib.sha256(zip_path.read_bytes()).hexdigest()
zip_path.with_name(zip_path.name + ".sha256").write_text(f"{digest}  {zip_path.name}\n", encoding="utf-8")
PY
  fi
fi

echo "Packaged macOS client: $FINAL_APP_DIR"
if [ -n "$FINAL_ZIP" ]; then
  echo "Packaged macOS archive: $FINAL_ZIP"
fi
