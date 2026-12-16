// Ambient declarations allowing standalone `tsc --noEmit` validation without requiring
// `@capacitor/cli` installed in `mobile/node_modules`.
declare module '@capacitor/cli' {
  export interface CapacitorConfig {
    appId?: string;
    appName?: string;
    webDir?: string;
    bundledWebRuntime?: boolean;
    loggingBehavior?: 'none' | 'debug' | 'production';
    server?: {
      url?: string;
      cleartext?: boolean;
      hostname?: string;
      androidScheme?: 'http' | 'https';
      iosScheme?: string;
      allowNavigation?: string[];
      errorPath?: string;
    };
    android?: {
      path?: string;
      buildOptions?: {
        keystorePath?: string;
        keystoreAlias?: string;
        releaseType?: 'AAB' | 'APK';
        signingType?: 'apksigner' | 'jarsigner';
      };
      allowMixedContent?: boolean;
      captureInput?: boolean;
      webContentsDebuggingEnabled?: boolean;
      backgroundColor?: string;
      useLegacyBridge?: boolean;
    };
    ios?: {
      path?: string;
      scheme?: string;
      contentInset?: 'automatic' | 'scrollableAxes' | 'never' | 'always';
      allowsLinkPreview?: boolean;
      scrollEnabled?: boolean;
      backgroundColor?: string;
      limitsNavigationsToAppBoundDomains?: boolean;
      preferredContentMode?: 'recommended' | 'mobile' | 'desktop';
    };
    plugins?: {
      SplashScreen?: {
        launchShowDuration?: number;
        launchAutoHide?: boolean;
        backgroundColor?: string;
        showSpinner?: boolean;
        androidScaleType?: string;
        splashFullScreen?: boolean;
        splashImmersive?: boolean;
      };
      StatusBar?: {
        overlaysWebView?: boolean;
        style?: 'DARK' | 'LIGHT' | 'DEFAULT';
        backgroundColor?: string;
      };
      Keyboard?: {
        resize?: 'body' | 'ionic' | 'native' | 'none';
        style?: 'DARK' | 'LIGHT' | 'DEFAULT';
        resizeOnFullScreen?: boolean;
      };
      CapacitorHttp?: {
        enabled?: boolean;
      };
      CapacitorCookies?: {
        enabled?: boolean;
      };
    };
  }
}
