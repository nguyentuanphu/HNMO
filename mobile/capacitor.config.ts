import type { CapacitorConfig } from '@capacitor/cli';

/**
 * HNMO 1.0.8+ Mobile App Shell (Capacitor 6) configuration.
 *
 * Hybrid community-host architecture:
 * - Launches local bundled `public/launcher.html` on `https://app.hnmo.local` (`webDir: 'public'`),
 *   giving instant offline-capable server picker, QR scan, saved hosts, and `hnmo://` handling.
 * - Navigating to a player's chosen HNMO.Web origin preserves same-origin cookies (`SameSite=Strict`),
 *   `X-HNMO-Session`, `/relay` WebSocket Origin checks, and `/data/*` asset paths.
 * - For a single-server App Store / Google Play binary with App Store 3.1.1 compliance, set
 *   `HNMONative.storeMode = true` in native config and restrict `allowNavigation`.
 */
const config: CapacitorConfig = {
  appId: 'au.hnmo.mobile',
  appName: 'HenryN Mu Online',
  webDir: 'public',
  loggingBehavior: 'production',

  server: {
    androidScheme: 'https',
    iosScheme: 'https',
    hostname: 'app.hnmo.local',
    allowNavigation: ['*'],
    cleartext: true,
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
