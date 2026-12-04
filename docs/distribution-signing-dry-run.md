# Distribution Signing & Notarization Dry-Run (i091 / i093)

> **Status:** Draft & dry-run only. No live certificates, credentials, notarization submissions, or releases are executed.

## Signing & Manifest Order
1. Publish & obfuscate (`client/web/tools/package-hnmo.sh`).
2. Sign inner binaries **before** generating `hnmo-integrity.json` so manifest SHA-256 hashes match the signed binaries:
   - **Windows PE** (`HNMO.Web.exe`, `HNMO.Startup.exe`, `HNMO.*.dll`, `pgsql/bin/*.exe`):
     `signtool sign /fd SHA256 /tr "$HNMO_TIMESTAMP_URL" /td SHA256 /f "$CERT_PATH" /p "$WINDOWS_CERT_PASSWORD" <file>`
   - **macOS Mach-O** (`Start HNMO.app/Contents/MacOS/start`, `runtime/osx-*/*`, `postgres/osx-*/*`):
     `codesign --force --options runtime --timestamp --sign "$APPLE_SIGNING_IDENTITY" <file>`
3. Generate `hnmo-integrity.json` manifest.
4. Seal `Start HNMO.app` (`client/web/tools/hnmo/package-macos.sh`) and archive with `ditto -c -k --sequesterRsrc --keepParent`.
5. Submit to Apple Notary (`xcrun notarytool submit ... --apple-id "$APPLE_NOTARY_APPLE_ID" --team-id "$APPLE_TEAM_ID" --password "$APPLE_NOTARY_PASSWORD" --wait`) and `xcrun stapler staple "Start HNMO.app"`.

## Required CI Secrets (Variable Names Only)
- macOS: `APPLE_SIGNING_IDENTITY`, `APPLE_CERT_P12_BASE64`, `APPLE_CERT_PASSWORD`, `APPLE_TEAM_ID`, `APPLE_NOTARY_APPLE_ID`, `APPLE_NOTARY_PASSWORD`
- Windows: `WINDOWS_CERT_PFX_BASE64`, `WINDOWS_CERT_PASSWORD`, `HNMO_TIMESTAMP_URL`

## Dry-Run Verification
- `client/web/tools/hnmo/sign-dry-run.sh <bundle-dir>`
- `node --test client/web/tests/signing-dry-run.test.mjs`
