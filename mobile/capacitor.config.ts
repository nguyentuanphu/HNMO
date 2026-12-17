import type { CapacitorConfig } from '@capacitor/cli';

/**
 * HNMO 1.0.8+ Mobile App Shell (Capacitor 6) configuration.
 *
 * Hybrid community-host architecture:
 * - Launches local bundled `public/launcher.html` (`webDir: 'public'`) on `https://app.hnmo.local`
 *   (Android) or `capacitor://app.hnmo.local` (iOS, since WKWebView forbids custom `https` scheme handlers),
 *   giving instant offline-capable server picker, QR scan, saved hosts, and `hnmo://` handling.
 * - Navigating to a player's chosen HNMO.Web origin preserves same-origin cookies (`SameSite=Strict`),
 *   `X-HNMO-Session`, `/relay` WebSocket Origin checks, and `/data/*` asset paths.
 * - Security: `allowNavigation` only exposes the Capacitor bridge to official `*.hnmo.au` HTTPS origins;
 *   user-confirmed community HTTPS and private/LAN HTTP origins are gated natively in `MainActivity.kt` and `HnmoBridgeViewController.swift`.
 * - TestFlight / APK test builds keep `STORE_MODE = false` / `HNMOStoreMode = NO` until a store release is chosen.
 */
const config: CapacitorConfig = {
  appId: 'au.hnmo.mobile',
  appName: 'HenryN Mu Online',
  webDir: 'public',
  loggingBehavior: 'production',

  server: {
    androidScheme: 'https',
    // WKWebView reserves https:// for real network loading and falls back to capacitor:// for bundled assets.
    iosScheme: 'capacitor',
    hostname: 'app.hnmo.local',
    allowNavigation: ['play.hnmo.au', '*.hnmo.au'],
    cleartext: false,
    errorPath: 'launcher.html',
  },

  android: {
    backgroundColor: '#0a0d14',
    allowMixedContent: false,
    captureInput: false,
    webContentsDebuggingEnabled: false,
  },

  ios: {
    backgroundColor: '#0a0d14',
    contentInset: 'never',
    allowsLinkPreview: false,
    scrollEnabled: false,
    limitsNavigationsToAppBoundDomains: false,
    preferredContentMode: 'mobile',
  },

  plugins: {
    SplashScreen: {
      launchShowDuration: 600,
      launchAutoHide: true,
      backgroundColor: '#0a0d14',
      showSpinner: false,
      splashFullScreen: true,
      splashImmersive: true,
    },
    StatusBar: {
      overlaysWebView: true,
      style: 'DARK',
      backgroundColor: '#0a0d14',
    },
    Keyboard: {
      resize: 'none',
      style: 'DARK',
      resizeOnFullScreen: false,
    },
    CapacitorHttp: {
      enabled: false,
    },
    CapacitorCookies: {
      enabled: false,
    },
  },
};

export default config;
