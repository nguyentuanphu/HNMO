# HNMO Mobile App Shell Architecture (`1.0.8+`)

Engineering specification for the Android and iOS Capacitor wrapper around `client/web` (`HNMO.Web`).

---

## 1. Runtime & Stack Baseline

- **Release Priority:** Android + iOS mobile app shell wrapping `client/web` (`mobileHud.ts`, `touchControls.ts`, `mobileBridge.ts`) ships ahead of macOS Desktop support.
- **No Bundler Required on Web Client:** `client/web/public/index.html` executes unbundled ES modules from `public/js/` via `<script type="importmap">` (`three`, `KTX2Loader.js`). `mobileBridge.ts` therefore avoids runtime `@capacitor/*` ES imports and binds dynamically to `window.HNMONative`, `window.Capacitor?.Plugins`, and standard Web APIs.
- **Graphics & WASM:** Uses WebGL2 (`Three.js`) plus `basis_transcoder.wasm`. Does **not** require `SharedArrayBuffer` or COOP/COEP (`crossOriginIsolated`), simplifying self-hosted reverse proxies and Tailscale Serve/Funnel setups.

---

## 2. Host HTTP / WebSocket Contract (`HNMO.Web`)

| Path / Scheme | Auth / Origin Constraint | Mobile Shell Usage |
|---|---|---|
| `GET /health` | Anonymous, plain text `"ok"` | Server probe, captive-portal rejection, and WebView keepalive ping (`main.ts`) |
| `GET /game-name.json` | Anonymous `{ name, links }` | Community host title inside Server Picker |
| `GET /website/settings` | `GET` (`requireWebsiteLogin`, `googleClientId`, theme) | Auth mode discovery during launcher probe |
| `GET /data/seasons.json` | `no-store`; `{ s6, s9, classic, arena, connect, realms }` | Interactive realm pills (`Classic 0.97d`, `Season 6.3`, `Season 9`, `Arena`) |
| `GET /data/*` | `public, max-age=31536000, immutable`, `ETag`, `206` Range | On-demand streaming (`.bmd`, `.ktx2`, `.rml`, `.rcss`, `.opus`, `.m4a`, `.map`) |
| `POST /portal/login-ticket` | `SameSite=Strict` cookie + `X-HNMO-Session: 1` | Account Play transition to `/index.html#ticket=...` |
| `hnmo://join?...` & App Links | Universal Link / custom URI scheme | Direct realm + one-time ticket launch into native shell |
| `WS/WSS /relay?host=..&port=..` | `IsRelayOriginAllowed` (same-origin) | Encrypted/binary MU protocol tunnel inside WebView |

---

## 3. Why Hybrid Local Launcher + Same-Origin WebView

1. `Program.cs` enforces strict same-origin cookies (`SameSite=Strict`), `X-HNMO-Session`, and `/relay` WebSocket Origin validation without cross-origin CORS wildcards.
2. Bundled `mobile/public/launcher.html` uses `CapacitorHttp` purely for pre-connection server probes (`/health`, `/game-name.json`, `/website/settings`, `/data/seasons.json`).
3. Navigating the WebView to the host origin keeps cookies, `/relay`, and client/server packet versions natively aligned while `MainActivity.kt` / `HnmoBridgeViewController.swift` preserve native bridge hooks (`window.HNMONative`).

---

## 4. Caching & iOS `WKWebView` Constraints

- Full `Data` + `Data_S9` assets exceed `1.2 GiB`, and iOS `WKWebView` enforces ~1 GB soft quotas on script storage plus restricts Service Workers to up to 10 static `WKAppBoundDomains`.
- Accordingly, `capacitor.config.ts` sets `limitsNavigationsToAppBoundDomains: false` so unlimited community hosts work, while `AppDelegate.swift` provisions a `768 MB` disk / `64 MB` memory `URLCache.shared` (`hnmo_asset_cache`) for immutable `/data/*` HTTP caching on demand.
- `AppDelegate.swift` configures `AVAudioSession` with `.ambient` and `.mixWithOthers`; `HnmoBridgeViewController.swift` enables `allowsInlineMediaPlayback` and `mediaTypesRequiringUserActionForPlayback = []`.

---

## 5. Safe Area, Keyboard, Back Button & External Links

- **Cutout Insets:** `MainActivity.kt` (`ceil` from `WindowInsetsCompat.Type.systemBars() | displayCutout()`) and `HnmoBridgeViewController.swift` (`ceil` from `view.safeAreaInsets`) publish `--hnmo-safe-top/right/bottom/left` plus `hnmo-safe-area-changed` events.
- **Hardware Back:** `MainActivity.kt` invokes `window.__hnmoHandleBackButton()` first to blur inputs, dismiss mobile sheets (`#mobileHudSheet`, `#touchMore`, `#hnmoTouchAssign`, `#hnmoShare`, `#guide`), close open `.hnmo-panel-backdrop` / `dialog[open]` / non-passive RmlUi panels (ignoring `PERSISTENT_HUD_DOCS`), and dispatch `Escape` in-game (`SysMenu`).
- **External Links & `window.open`:** Payment (`checkout.stripe.com`, `pay.payos.vn`) and social URLs (`discord.*`, `facebook.com`, `zalo.me`, `youtu*`) route to Chrome Custom Tabs / `SFSafariViewController` via both `<a href>` interception and `window.open` wrapping.

---

## 6. Test Builds & Future Store Distribution Roadmap

| Build Profile | Flags | Payment / Host Access |
|---|---|---|
| **Test Builds (TestFlight / APK Sideload — Current Default)** | `au.hnmo.mobile.STORE_MODE=false`, `HNMOStoreMode=NO`, `usesCleartextTraffic="false"`, `networkSecurityConfig` (`base-config` cleartext for CIDR LAN + `MainActivity` dual-gate), `NSAllowsArbitraryLoads=false`, `NSAllowsLocalNetworking=true`, `cleartext: false` | Saved/verified HTTPS hosts (`*.ts.net`, VPS) + LAN `http://` (`10/8`, `172.16/12`, `192.168/16`, `100.64/10`, `.local`, loopback) with EN/VI unencrypted warning; Cash Shop & web top-up active |
| **Future Apple App Store / Google Play Release** | `HNMOStoreMode=YES` / `STORE_MODE=true`, `cleartext=false`, `NSAllowsLocalNetworking=false`, restricted `allowNavigation` | BYOS client positioning; `html.hnmo-store-mode` hides external purchase links and `/topup.html` checkout |

### Signing Steps

1. **Android (`./gradlew bundleRelease` / `assembleRelease`):** Generate an upload keystore (`keytool -genkeypair`), configure Play App Signing, host `/.well-known/assetlinks.json` for App Links verification, keep `android:allowBackup="false"` and `usesCleartextTraffic="false"`, and toggle `au.hnmo.mobile.STORE_MODE` cleanly per product flavor (`false` for APK test builds, `true` for Play Store).
2. **iOS (`xcodebuild archive`):** Configure Associated Domains (`applinks:play.hnmo.au`), host `/.well-known/apple-app-site-association`, verify landscape phone lock, Dynamic Island safe-area padding, and `.m4a` WebAudio playback in **TestFlight** (`HNMOStoreMode=NO` for test builds; toggle `YES` only for App Store review if required).
