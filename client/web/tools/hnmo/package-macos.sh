#!/usr/bin/env bash
# A standalone Finder application, with its portable HNMO folder inside.
set -euo pipefail

archive="${1:?Pass HNMO.zip}"
output="${2:?Pass the output ZIP path}"
launcher="${3:?Pass the universal Mach-O launcher}"
output="$(cd "$(dirname "$output")" && pwd)/$(basename "$output")"
tools="$(cd "$(dirname "$0")" && pwd)"
staging="$(mktemp -d)"
trap 'rm -rf "$staging"' EXIT
app="$staging/Start HNMO.app"
cp -R "$tools/Start HNMO.app" "$app"
entry="$app/Contents/MacOS/start"
resources="$app/Contents/Resources"
install -d "$resources"
# The start script goes to Resources: a script left in Contents/MacOS is treated as code and cannot be sealed.
mv "$entry" "$resources/start.sh"
chmod 0755 "$resources/start.sh"
install -m 0755 "$launcher" "$entry"
install -m 0644 "$archive" "$resources/HNMO.zip"
install -m 0755 "$tools/install-user-folder.sh" "$resources/install-user-folder.sh"

plist="$app/Contents/Info.plist"
plist_buddy="${HNMO_PLIST_BUDDY:-/usr/libexec/PlistBuddy}"
if [ -x "$plist_buddy" ]; then
  # Stamp CFBundleShortVersionString from bundled version.json (fallback: repo VERSION).
  app_version="$(unzip -p "$archive" 'HNMO/version.json' 2>/dev/null | sed -n 's/.*"version"[[:space:]]*:[[:space:]]*"\([0-9][0-9A-Za-z._-]*\)".*/\1/p' | head -n 1 || true)"
  if [ -z "$app_version" ] && [ -r "$tools/../../../../VERSION" ]; then
    app_version="$(tr -d '[:space:]' < "$tools/../../../../VERSION")"
  fi
  if [ -n "$app_version" ]; then
    "$plist_buddy" -c "Set :CFBundleShortVersionString $app_version" "$plist" 2>/dev/null \
      || "$plist_buddy" -c "Add :CFBundleShortVersionString string $app_version" "$plist"
  fi

  # Set LSMinimumSystemVersion honestly from the highest minos among bundled PostgreSQL binaries (at least 13.0).
  min_os="13.0"
  if command -v otool >/dev/null 2>&1; then
    pg_check="$staging/pg-check"
    mkdir -p "$pg_check"
    for pg_entry in "HNMO/postgres/osx-x64/bin/postgres" "HNMO/postgres/osx-arm64/bin/postgres"; do
      if unzip -p "$archive" "$pg_entry" > "$pg_check/postgres" 2>/dev/null && [ -s "$pg_check/postgres" ]; then
        minos="$(otool -l "$pg_check/postgres" 2>/dev/null | awk '/LC_BUILD_VERSION/{f=1} f && $1=="minos"{print $2; exit}' || true)"
        if [ -n "$minos" ]; then
          min_os="$(awk -v a="$min_os" -v b="$minos" 'BEGIN {
            split(a, av, "."); split(b, bv, ".");
            if ((bv[1]+0 > av[1]+0) || (bv[1]+0 == av[1]+0 && bv[2]+0 > av[2]+0)) print bv[1] "." (bv[2]+0);
            else print a;
          }')"
        fi
      fi
    done
    rm -rf "$pg_check"
  fi
  "$plist_buddy" -c "Set :LSMinimumSystemVersion $min_os" "$plist" 2>/dev/null \
    || "$plist_buddy" -c "Add :LSMinimumSystemVersion string $min_os" "$plist"

  # Build app icon from existing repo game icon asset using macOS sips + iconutil (no hand-drawn art).
  icon_src=""
  for candidate in \
    "$tools/../../../src/source/App/Resources/HNMOIcon1024.png" \
    "$tools/../../public/images/icon-512.png"; do
    if [ -f "$candidate" ]; then
      icon_src="$candidate"
      break
    fi
  done
  if [ -n "$icon_src" ] && command -v sips >/dev/null 2>&1 && command -v iconutil >/dev/null 2>&1; then
    iconset="$staging/Start HNMO.iconset"
    mkdir -p "$iconset"
    for spec in "16:icon_16x16.png" "32:icon_16x16@2x.png" "32:icon_32x32.png" "64:icon_32x32@2x.png" "128:icon_128x128.png" "256:icon_128x128@2x.png" "256:icon_256x256.png" "512:icon_256x256@2x.png" "512:icon_512x512.png" "1024:icon_512x512@2x.png"; do
      px="${spec%%:*}"
      name="${spec#*:}"
      sips -z "$px" "$px" "$icon_src" --out "$iconset/$name" >/dev/null 2>&1 || true
    done
    if iconutil -c icns "$iconset" -o "$resources/Start HNMO.icns" >/dev/null 2>&1 && [ -s "$resources/Start HNMO.icns" ]; then
      "$plist_buddy" -c "Set :CFBundleIconFile Start HNMO.icns" "$plist" 2>/dev/null \
        || "$plist_buddy" -c "Add :CFBundleIconFile string Start HNMO.icns" "$plist"
    else
      echo "WARNING: could not generate Start HNMO.icns from $icon_src; continuing without app icon." >&2
    fi
  else
    echo "WARNING: icon source or sips/iconutil unavailable; continuing without app icon." >&2
  fi
fi

# Seal the assembled app, including the ZIP and scripts in Resources.
codesign --force --sign - "$app"
codesign --verify --strict "$app"
ditto -c -k --sequesterRsrc --keepParent "$app" "$output"
