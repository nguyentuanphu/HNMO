#!/usr/bin/env bash
# Package the macOS Desktop Player & Launcher bundle (HNMO.app) and HNMO-client-macos.zip.
# Usage:
#   package-client-macos.sh -b <build-dir> -l <published-launcher-dir> -v <version> -o <out-app-or-dir> [-z <out-zip>]
set -euo pipefail

BUILD_DIR=""
LAUNCHER_DIR=""
VERSION=""
OUT_TARGET=""
OUT_ZIP=""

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
    -z|--zip)
      OUT_ZIP="${2:?Missing value for $1}"
      shift 2
      ;;
    -h|--help)
      echo "Usage: $0 -b <build-dir> -l <published-launcher-dir> -v <version> -o <out-app-or-dir> [-z <out-zip>]"
      exit 0
      ;;
    *)
      echo "Unknown option: $1" >&2
      exit 2
      ;;
  esac
done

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

# 1. Stage launcher executable (and any companion Mach-O .dylibs, keeping non-Mach-O debug files out of Contents/MacOS).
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

cp "$LAUNCHER_EXE" "$MACOS_DIR/HNMO"
chmod 0755 "$MACOS_DIR/HNMO"

shopt -s nullglob
for dylib in "$LAUNCHER_DIR"/*.dylib; do
  cp "$dylib" "$MACOS_DIR/"
  chmod 0755 "$MACOS_DIR/$(basename "$dylib")"
done
shopt -u nullglob

# Check if launcher was built non-single-file with companion managed DLLs (for Obfuscar / framework-dependent verification).
HAS_LOOSE_DLL=0
shopt -s nullglob
for dll in "$LAUNCHER_DIR"/*.dll; do
  HAS_LOOSE_DLL=1
  cp "$dll" "$MACOS_DIR/"
done
if [ "$HAS_LOOSE_DLL" -eq 1 ]; then
  for cfg in "$LAUNCHER_DIR"/*.deps.json "$LAUNCHER_DIR"/*.runtimeconfig.json; do
    cp "$cfg" "$MACOS_DIR/"
  done
fi
shopt -u nullglob

# 2. Bundle icon and outer HNMO.app Info.plist with hnmo:// deep-link scheme.
ICON_SRC="$REPO_ROOT/client/src/source/App/Platform/macOS/MuMain.icns"
if [ -f "$ICON_SRC" ]; then
  cp "$ICON_SRC" "$RESOURCES_DIR/HNMO.icns"
  chmod 0644 "$RESOURCES_DIR/HNMO.icns"
fi

"$PYTHON_BIN" - "$CONTENTS_DIR/Info.plist" "$BUNDLE_VERSION" "$CLEAN_VERSION" <<'PY'
import plistlib
import sys
from pathlib import Path

out_path = Path(sys.argv[1])
short_ver = sys.argv[2]
full_ver = sys.argv[3]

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
    "LSMinimumSystemVersion": "13.0",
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

  # Rewrite inner HNMO-game.app Info.plist cleanly (zero leftover MuMainIcon/original product strings).
  "$PYTHON_BIN" - "$TARGET_GAME_APP/Contents/Info.plist" "$BUNDLE_VERSION" "$CLEAN_VERSION" <<'PY'
import plistlib
import sys
from pathlib import Path

plist_path = Path(sys.argv[1])
short_ver = sys.argv[2]
full_ver = sys.argv[3]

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
data["NSHighResolutionCapable"] = True

with plist_path.open("wb") as fh:
    plistlib.dump(data, fh)
PY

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

# 4. Stage data and fonts to prepare Data/hnmo.pak (converting .wav -> .ogg when ffmpeg is present).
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
  echo "ERROR: Could not locate bundled fonts/ directory for Data/hnmo.pak." >&2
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
      if ffmpeg -nostdin -hide_banner -loglevel error -y -i "$wav_file" -c:a libvorbis -q:a 4 "$ogg_file" </dev/null; then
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

mkdir -p "$RESOURCES_DIR/Data"
"$PYTHON_BIN" "$TOOLS_DIR/pack-client-data.py" pack \
  --client-dir "$PACK_STAGE" \
  --out-pak "$RESOURCES_DIR/Data/hnmo.pak" \
  --out-manifest "$RESOURCES_DIR/Data/hnmo.pak.manifest.json"

# Copy Data_S9 (when present) and shaders/ alongside Data/hnmo.pak inside HNMO.app/Contents/Resources/.
if [ -d "$GAME_ASSET_ROOT/Data_S9" ]; then
  mkdir -p "$RESOURCES_DIR/Data_S9"
  cp -R "$GAME_ASSET_ROOT/Data_S9/." "$RESOURCES_DIR/Data_S9/"
  rm -rf "$RESOURCES_DIR/Data_S9/s9_cache" 2>/dev/null || true
fi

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

# 7. Write version markers and clean macOS README.txt into Contents/Resources/.
# User settings live in ~/Library/Application Support/HNMO/client.ini (never inside the app bundle).
printf '%s\n' "$CLEAN_VERSION" > "$RESOURCES_DIR/version.txt"
printf '%s\n' "$CLEAN_VERSION" > "$RESOURCES_DIR/release-version.txt"

cat > "$RESOURCES_DIR/README.txt" <<'TXT'
HNMO Desktop Player & Launcher (macOS)
======================================

Getting Started
---------------
1. Drag HNMO.app to /Applications or keep it in any writable folder.
2. Double-click HNMO.app to open the launcher.
   - Or click "Play" on an HNMO server website to open the hnmo://join link automatically.
3. Choose your server and realm (Season 6.3, Season 9, Arena, or Classic 0.97d), then click Play.
   - To pre-configure a server offline, place hnmo-server.json beside HNMO.app.

Gatekeeper & Code Signing (macOS)
---------------------------------
If macOS displays an unidentified-developer prompt on first launch:
  - Right-click HNMO.app -> Open (or open System Settings -> Privacy & Security -> Open Anyway), OR
  - Run in Terminal:
      xattr -cr HNMO.app
      codesign --force --sign - --deep HNMO.app
      codesign --verify --strict --deep HNMO.app

Support & Maintenance
---------------------
- Options: adjust resolution, windowed mode, graphics quality, sound/music volume, and language.
- Support -> Verify & repair game files: re-hashes Data/hnmo.pak against its signed manifest.
- Support -> Export problem report (.zip): creates a redacted diagnostic archive without passwords/tickets.
TXT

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

# Reject Windows drive-letter or home-directory path leaks in text/config/plist artifacts.
if grep -rnE '([CD]:[\\/]|/(Users|home)/[A-Za-z0-9._-]+)' "$RESOURCES_DIR/README.txt" "$CONTENTS_DIR/Info.plist" 2>/dev/null; then
  echo "ERROR: Local Windows path leak detected inside HNMO.app." >&2
  exit 1
fi

# 9. Strip quarantine and apply ad-hoc macOS codesign (inner app first, then outer app).
if command -v xattr >/dev/null 2>&1; then
  xattr -cr "$APP_DIR" || true
fi

if command -v codesign >/dev/null 2>&1; then
  codesign --force --sign - --deep "$TARGET_GAME_APP"
  codesign --force --sign - --deep "$APP_DIR"
  codesign --verify --strict --deep "$APP_DIR"
fi

# 10. Deliver HNMO.app and optional HNMO-client-macos.zip + .sha256.
if [[ "$OUT_TARGET" == *.app ]]; then
  FINAL_APP_DIR="$OUT_TARGET"
  mkdir -p "$(dirname "$FINAL_APP_DIR")"
  rm -rf "$FINAL_APP_DIR"
  cp -R "$APP_DIR" "$FINAL_APP_DIR"
  FINAL_ZIP="$OUT_ZIP"
else
  mkdir -p "$OUT_TARGET"
  FINAL_APP_DIR="$OUT_TARGET/HNMO.app"
  rm -rf "$FINAL_APP_DIR"
  cp -R "$APP_DIR" "$FINAL_APP_DIR"
  if [ -n "$OUT_ZIP" ]; then
    FINAL_ZIP="$OUT_ZIP"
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
