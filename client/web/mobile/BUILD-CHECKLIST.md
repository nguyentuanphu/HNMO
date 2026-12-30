# HNMO Mobile (Capacitor) Build & Deep-Link Prep Checklist

> **Status:** Scaffold only (no `@capacitor/*` packages installed; zero edits to `client/web/src/`).  
> **Target:** Thin wrapper bundling `client/web` output (`../dist`) for **Android APK**, **Google Play**, and **iOS TestFlight**.

## 1. Non-Negotiable Security & Product Invariants
- **Direct host connection only:** Gameplay, combat, drops, party voice, and live events connect directly player -> host over HTTPS/WSS. The Hub never relays gameplay.
- **Strict TLS:** `cleartext: false`, `allowMixedContent: false`, never disable certificate validation.
- **EN/VI only:** Zero GitHub links in any player-facing mobile screen.
- **Landscape lock & safe areas:** `landscape-left` / `landscape-right` only, `viewport-fit=cover`, respect `env(safe-area-inset-*)`.
- **Deep links (`hnmo://`):** Validate every incoming URI with `deepLinkAllowlist.ts` (`connect`, `server-bookmark`, `arena-invite`, `planner`). Reject open redirects, non-HTTPS target URLs, raw IP literals, and credentials/tokens.
- **Classic `0.97d`:** AutoPlay Power Saver stays strictly locked `OFF`.

## 2. Android Prep (APK & Google Play)
- [ ] Build `client/web` production bundle into `client/web/dist`.
- [ ] Install `@capacitor/core`, `@capacitor/cli`, and `@capacitor/android` (in `client/web/mobile/`, separate lockfile until approved).
- [ ] Configure `AndroidManifest.xml`:
  - `android:screenOrientation="sensorLandscape"`
  - `android:usesCleartextTraffic="false"`
  - `<intent-filter>` for `<data android:scheme="hnmo" />` on `connect`, `server-bookmark`, `arena-invite`, `planner`.
- [ ] Sign release `.apk` / `.aab` with a dedicated mobile release keystore (never reuse server/Hub signing keys).
- [ ] Verify offline Flight Mode opens the read-only Build Planner (`hnmo-b1.*`) with zero errors.

## 3. iOS Prep (TestFlight)
- [ ] Install `@capacitor/ios` and sync `../dist` on a macOS build host with Xcode.
- [ ] Configure `Info.plist`:
  - `UISupportedInterfaceOrientations`: `UIInterfaceOrientationLandscapeLeft`, `UIInterfaceOrientationLandscapeRight`
  - `CFBundleURLTypes`: register `hnmo` scheme (`org.hnmo.mobile`)
  - `NSAppTransportSecurity`: strict HTTPS (no arbitrary loads)
- [ ] Verify notch / Dynamic Island / Home Indicator safe-area padding on real iPhone landscape viewport.
- [ ] Confirm `AutoPlay Power Saver` halts WebGL2 rendering immediately when backgrounded/locked.
- [ ] Archive and upload to TestFlight with separate App Store Connect credentials.

## 4. Pre-Release Smoke Checks
- [ ] Incoming `hnmo://connect?url=http://...` -> rejected (`insecure-target-url`).
- [ ] Incoming `hnmo://connect?host=127.0.0.1` -> rejected (`raw-ip-literal`).
- [ ] Incoming `hnmo://connect?redirect=https://evil.example` -> rejected (`open-redirect`).
- [ ] Incoming `hnmo://connect?token=secret` -> rejected (`credentials-in-url`).
- [ ] Incoming `hnmo://connect?url=https://play.example.com&utm=1` -> accepted, `utm` stripped.
- [ ] Zero console errors and zero local paths/secrets in packaged mobile assets.
