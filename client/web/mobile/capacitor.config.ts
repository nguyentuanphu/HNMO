/**
 * Capacitor wrapper configuration scaffold for HNMO mobile (Android APK, Google Play, iOS TestFlight).
 *
 * Strictly additive prep config wrapping `client/web` build output (`../dist`) with:
 * - direct player-to-host HTTPS/WSS only (no Hub gameplay relay)
 * - strict TLS validation (no cleartext, no mixed content)
 * - landscape orientation lock & safe-area inset handling
 * - `hnmo://` deep-link scheme validated by `deepLinkAllowlist.ts`
 *
 * Note: keep dependency-free so it parses cleanly before `@capacitor/cli` is installed.
 */

export interface HnmoCapacitorConfig {
  appId: string;
  appName: string;
  webDir: string;
  server: {
    androidScheme: 'https';
    iosScheme: 'capacitor';
    cleartext: false;
    allowNavigation: string[];
  };
  android: {
    allowMixedContent: false;
    backgroundColor: string;
    captureInput: boolean;
  };
  ios: {
    contentInset: 'always';
    backgroundColor: string;
    preferredContentMode: 'mobile';
  };
  hnmo: {
    targetWebClientPath: 'client/web';
    platforms: readonly ('android' | 'ios')[];
    distributionTracks: readonly ('android-apk' | 'google-play' | 'ios-testflight')[];
    orientationLock: 'landscape';
    allowedOrientations: readonly ('landscape-left' | 'landscape-right')[];
    deepLinkScheme: 'hnmo';
    deepLinkUriPrefix: 'hnmo://';
    allowedDeepLinkRoutes: readonly ('connect' | 'server-bookmark' | 'arena-invite' | 'planner')[];
    hostDirectConnectionOnly: true;
    validateTlsStrict: true;
    uiNativeScaleLocked: 1.0;
    zeroGithubLinksInUi: true;
  };
}

export const CAPACITOR_CONFIG: HnmoCapacitorConfig = {
  appId: 'org.hnmo.mobile',
  appName: 'HNMO',
  webDir: '../dist',
  server: {
    androidScheme: 'https',
    iosScheme: 'capacitor',
    cleartext: false,
    allowNavigation: [],
  },
  android: {
    allowMixedContent: false,
    backgroundColor: '#111613',
    captureInput: true,
  },
  ios: {
    contentInset: 'always',
    backgroundColor: '#111613',
    preferredContentMode: 'mobile',
  },
  hnmo: {
    targetWebClientPath: 'client/web',
    platforms: ['android', 'ios'],
    distributionTracks: ['android-apk', 'google-play', 'ios-testflight'],
    orientationLock: 'landscape',
    allowedOrientations: ['landscape-left', 'landscape-right'],
    deepLinkScheme: 'hnmo',
    deepLinkUriPrefix: 'hnmo://',
    allowedDeepLinkRoutes: ['connect', 'server-bookmark', 'arena-invite', 'planner'],
    hostDirectConnectionOnly: true,
    validateTlsStrict: true,
    uiNativeScaleLocked: 1.0,
    zeroGithubLinksInUi: true,
  },
};

export default CAPACITOR_CONFIG;
