# HNMO Mobile App Shell (Capacitor 6)

Standalone Android & iOS Capacitor wrapper around `client/web` (`HNMO.Web`).

## Architecture Overview

- **Hybrid Community-Host Shell:** Boots immediately from local bundled `public/launcher.html` (`webDir: 'public'`) over `https://app.hnmo.local` (Android) or `capacitor://app.hnmo.local` (iOS). Players pick an official cluster, scan/paste `hnmo://join?...` invites (with explicit confirmation before saving/connecting to unrecognized hosts), probe Tailscale (`*.ts.net`) / public VPS HTTPS hosts, or connect to private/LAN `http://` hosts (`10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`, `100.64.0.0/10`, `.local`, loopback) with a `"LAN connection, not encrypted"` (`"Kết nối LAN, không mã hóa"`) warning. Public `http://` hosts are rejected.
- **Same-Origin WebView Navigation:** Tapping **Play Now** or **Account** navigates the WebView directly to the selected `HNMO.Web` origin (`https://host/index.html#...` or verified LAN `http://...`), preserving `SameSite=Strict` HttpOnly session cookies, `X-HNMO-Session: 1`, `/relay` WebSocket origin checks, and server-matched `/data/*` assets.
- **Persistent Native Bridge & Origin+Frame Gating:** `MainActivity.kt` (Android via `WebViewCompat.addWebMessageListener` `hnmoNativeChannel` enforcing Chromium `isMainFrame` + `sourceOrigin`) and `HnmoBridgeViewController.swift` (iOS `WKScriptMessageHandler` enforcing `frameInfo.isMainFrame` + `securityOrigin`, forwarding `WKNavigationDelegate` handlers, and forwarding `WKUIDelegate` media/camera permissions while providing `UIAlertController` JS panels) restrict WebView navigation and `window.HNMONative` access strictly to the bundled launcher origin, saved/verified HTTPS origins, and saved private/LAN `http://` hosts, paired with single-source [`mobileBridge.ts`](../client/web/src/mobileBridge.ts).
- **Network Security Config (Android/iOS):** `AndroidManifest.xml` keeps `android:usesCleartextTraffic="false"` while `network_security_config.xml` sets `<base-config cleartextTrafficPermitted="true">` (since Android XML supports domain names only and not IPv4 CIDR ranges like `10/8`, `172.16/12`, `192.168/16`, `100.64/10`), paired with strict dual-gate enforcement blocking public `http://` hosts in both [`mobileLauncher.ts`](./src/mobileLauncher.ts) and [`MainActivity.kt`](./android/app/src/main/java/au/hnmo/mobile/MainActivity.kt) (`shouldOverrideUrlLoading`, `shouldInterceptRequest`, `WebMessageListener`); iOS `Info.plist` sets `NSAllowsArbitraryLoads=false` and `NSAllowsLocalNetworking=true`.
- **HTTPS-Only External Routing:** `openExternalUrl` / `openExternalBrowser` / `SFSafariViewController` / Chrome Custom Tabs strictly allow `https:` URLs only (`javascript:`, `file:`, `intent:`, `tel:`, and `http:` are rejected).

## Orientation, Keyboard & Store Compliance

- **Orientation policy:** Phones (`smallestScreenWidthDp < 600` on Android, `.phone` on iOS) lock strictly to landscape (`sensorLandscape` / `UIInterfaceOrientationLandscapeLeft|Right`). Tablets/iPads allow free landscape and portrait rotation.
- **Software keyboard:** `Keyboard.resize = 'none'` and Android `windowSoftInputMode="adjustNothing"` prevent WebGL/RmlUi re-layout while exposing `--hnmo-keyboard-inset` CSS offsets for chat/form fields.
- **Test Builds Default & Store Compliance Toggle (Owner Decision):**
  - Current builds ship as **test builds only (TestFlight / sideload APK)** without blocking Cash Shop or web top-up in WebViews:
    - **Android:** `AndroidManifest.xml` `<meta-data android:name="au.hnmo.mobile.STORE_MODE" android:value="false" />`, `android:allowBackup="false"`, `android:usesCleartextTraffic="false"`.
    - **iOS:** `Info.plist` `<key>HNMOStoreMode</key><false/>` (TestFlight / non-store test builds default to `false`).
  - If/when publishing an App Store / Google Play release, set `au.hnmo.mobile.STORE_MODE="true"` (Android) / `HNMOStoreMode` `<true/>` (iOS): when active, `html.hnmo-store-mode` hides top-up entry links, disables `/topup.html` Bank/Stripe forms, and displays a compliant notice.
- **External Checkout / Social links:** Stripe Checkout, PayOS, Discord, Facebook, Zalo, and YouTube open in Chrome Custom Tabs / `SFSafariViewController` over `https:`. Google Identity (`accounts.google.com`) stays in-WebView (without `HNMONative` bridge exposure) until external PKCE + `hnmo://` single-use ticket handoff lands.

## Development & Build Commands

```bash
# 1. Verify bridge parity & TypeScript types (works standalone or via ../client/web TypeScript)
npm run typecheck

# 2. Sync mobile/src/mobileBridge.ts, generate PNG icons/splash from resources/*.svg, and compile public/js/
npm run build:launcher

# 3. Run unit tests (no committed binary images, security hardening, /health, real seasons.json, URL handoff)
npm test

# 4. Generate native Capacitor projects and apply Android/iOS overrides
npm install
npx cap add android
npx cap add ios
# Copy android/ and ios/ overrides into generated projects, set HnmoBridgeViewController in Main.storyboard,
# then build generated PNGs + sync Capacitor assets:
npm run cap:sync
```

> **Generated Assets:** Binary PNG icons (`public/images/icon-*.png`, `resources/icon.png`, `resources/splash.png`) are NOT committed in git; `npm run generate:assets` (included in `npm run build:launcher` and `npm run cap:sync`) renders them at build/CI time from vector `resources/icon.svg` and `resources/splash.svg`.

See [ARCHITECTURE.md](./ARCHITECTURE.md) for endpoint contracts, iOS `URLCache` sizing, and TestFlight / APK signing instructions.
