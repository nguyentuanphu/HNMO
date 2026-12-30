// Concise EN + VI helper hint for the Google Sign-In / Account modal when
// third-party cookies are blocked in embedded/private browser contexts.
// Zero deps, strict TS.

export type AuthHintLocale = 'en' | 'vi';

export interface CookieHintState {
  cookiesBlocked: boolean;
  isEmbeddedOrPrivate?: boolean;
}

export interface GoogleSignInCookieHint {
  visible: boolean;
  title: string;
  message: string;
  ariaLive: 'polite';
}

export function buildGoogleSignInCookieHint(
  state: CookieHintState,
  locale: AuthHintLocale = 'en',
): GoogleSignInCookieHint {
  const isVi = locale === 'vi';
  const visible = Boolean(state.cookiesBlocked || state.isEmbeddedOrPrivate);

  return {
    visible,
    title: isVi ? 'Cần bật Cookie để đăng nhập Google' : 'Cookies Required for Google Sign-In',
    message: isVi
      ? 'Hãy bật cookie hoặc mở trang trong cửa sổ trình duyệt thông thường nếu Google báo cookie bị tắt.'
      : 'Enable cookies or open in a standard browser window if Google sign-in says cookies are disabled.',
    ariaLive: 'polite',
  };
}
