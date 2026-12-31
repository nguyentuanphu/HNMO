export function areCookiesEnabled(): boolean {
  return Boolean(typeof navigator !== 'undefined' && navigator && navigator.cookieEnabled);
}
