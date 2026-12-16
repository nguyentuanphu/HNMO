# HNMO Mobile App Shell (Capacitor 6)

Standalone Android & iOS Capacitor wrapper around `client/web` (`HNMO.Web`).

## Architecture Overview

- **Hybrid Community-Host Shell:** Boots immediately from local bundled `public/launcher.html` (`webDir: 'public'`) over `https://app.hnmo.local`. Players pick an official cluster, scan/paste `hnmo://join?...` invites, or probe LAN / Tailscale (`*.ts.net`) / VPS hosts via `CapacitorHttp` (`GET /health` expecting `"ok"`, `/game-name.json`, `/website/settings`, `/data/seasons.json`).
- **Same-Origin WebView Navigation:** Tapping **Play Now** or **Account** navigates the WebView directly to the selected `HNMO.Web` origin (`https://host/index.html#...`), preserving `SameSite=Strict` HttpOnly session cookies, `X-HNMO-Session: 1`, `/relay` WebSocket origin checks, and server-matched `/data/*` assets.
- **Persistent Native Bridge:** `MainActivity.kt` (Android) and `HnmoBridgeViewController.swift` (iOS) inject `window.HNMONative` and `window.open` external-host protection on every page load, paired with single-source [`mobileBridge.ts`](../client/web/src/mobileBridge.ts).

## Orientation, Keyboard & Store Compliance

- **Orientation policy:** Phones (`smallestScreenWidthDp < 600` on Android, `.phone` on iOS) lock strictly to landscape (`sensorLandscape` / `UIInterfaceOrientationLandscapeLeft|Right`). Tablets/iPads allow free landscape and portrait rotation.
- **Software keyboard:** `Keyboard.resize = 'none'` and Android `windowSoftInputMode="adjustNothing"` prevent WebGL/RmlUi re-layout while exposing `--hnmo-keyboard-inset` CSS offsets for chat/form fields.
- **Apple 3.1.1 / Google Play Store toggle:**
  - **Android:** `AndroidManifest.xml` `<meta-data android:name="au.hnmo.mobile.STORE_MODE" android:value="false" />` (set `"true"` for Play Store builds).
  - **iOS:** `Info.plist` `<key>HNMOStoreMode</key><true/>` (App Store compliant by default; set `<false/>` for internal BYOS/sideload builds).
  - When active, `html.hnmo-store-mode` hides top-up entry links, disables `/topup.html` Bank/Stripe forms, and displays a compliant notice.
- **External Checkout / Social links:** Stripe Checkout, PayOS, Discord, Facebook, Zalo, and YouTube open in Chrome Custom Tabs / `SFSafariViewController`. Google Identity (`accounts.google.com`) stays in-WebView until external PKCE + `hnmo://` single-use ticket handoff lands.

## Development & Build Commands

```bash
# 1. Verify bridge parity & TypeScript types (works standalone or via ../client/web TypeScript)
npm run typecheck

# 2. Sync mobile/src/mobileBridge.ts from client/web/src/mobileBridge.ts and compile public/js/
npm run build:launcher

# 3. Run unit tests (bridge byte-parity, /health validation, realm pills, URL handoff)
npm test

# 4. Generate native Capacitor projects and apply Android/iOS overrides
npm install
npx cap add android
npx cap add ios
# Copy android/ and ios/ overrides into generated projects, set HnmoBridgeViewController in Main.storyboard,
# generate store icons from resources/icon.png & resources/splash.png, then:
npm run cap:sync
```

See [ARCHITECTURE.md](./ARCHITECTURE.md) for endpoint contracts, iOS `URLCache` sizing, and Store signing instructions.
