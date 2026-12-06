#!/usr/bin/env bash
# Dry-run distribution signing & notarization validator (i091/i093).
# Uses environment variable names only — never performs real signing, notarization, or publishing.
set -euo pipefail

BUNDLE_DIR="${1:?Pass unpacked HNMO bundle directory}"
DRY_RUN="${HNMO_SIGN_DRY_RUN:-1}"

if [ "$DRY_RUN" != "1" ]; then
  echo "Refusing live signing in dry-run validator. Set HNMO_SIGN_DRY_RUN=1." >&2
  exit 1
fi

echo "=== Signing & Manifest Order Dry-Run ($BUNDLE_DIR) ==="
echo "Required macOS variables: APPLE_SIGNING_IDENTITY, APPLE_TEAM_ID, APPLE_NOTARY_APPLE_ID, APPLE_NOTARY_PASSWORD"
echo "Required Windows variables: WINDOWS_CERT_PFX_BASE64, WINDOWS_CERT_PASSWORD, HNMO_TIMESTAMP_URL"

echo "1. Checking inner binaries to sign BEFORE integrity manifest generation:"
find "$BUNDLE_DIR" -maxdepth 4 -type f \( -name "*.exe" -o -name "*.dll" -o -name "*.dylib" -o -name "HNMO*" \) | sort | head -n 40

echo "2. Dry-run macOS codesign command (ad-hoc fallback when APPLE_SIGNING_IDENTITY unset):"
echo "   codesign --force --options runtime --timestamp --sign \"\${APPLE_SIGNING_IDENTITY:--}\" <binary>"

echo "3. Dry-run Windows signtool command:"
echo "   signtool sign /fd SHA256 /tr \"\${HNMO_TIMESTAMP_URL:-http://timestamp.digicert.com}\" /td SHA256 /f \"\$CERT_PATH\" <binary>"

echo "4. Integrity manifest must be generated AFTER binary signing so SHA-256 hashes match."
if [ -f "$BUNDLE_DIR/hnmo-integrity.json" ]; then
  echo "   Found hnmo-integrity.json"
else
  echo "   Note: hnmo-integrity.json not present in raw directory (generated during packaging)."
fi

echo "5. Dry-run macOS notarization & stapling (never submitted in dry-run):"
echo "   xcrun notarytool submit Start-HNMO-macos.zip --apple-id \"\$APPLE_NOTARY_APPLE_ID\" --team-id \"\$APPLE_TEAM_ID\" --password \"\$APPLE_NOTARY_PASSWORD\" --wait"
echo "   xcrun stapler staple \"Start HNMO.app\""
echo "Dry-run completed cleanly."
