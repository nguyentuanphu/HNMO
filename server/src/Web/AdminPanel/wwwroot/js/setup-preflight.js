export function areCookiesEnabled() {
    return Boolean(typeof navigator !== 'undefined' && navigator && navigator.cookieEnabled);
}
