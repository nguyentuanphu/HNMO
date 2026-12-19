/**
 * Exchanges the host setup secret in the URL fragment (`#host=<hex>`) for an HttpOnly host cookie
 * before subsequent `fetch()` requests run, removing the secret from the address bar and history.
 */
export function claimHostFromHash(): void {
  if (typeof window === 'undefined' || !window.location || typeof window.fetch !== 'function') {
    return;
  }

  const found = /(?:^#|&)host=([0-9a-fA-F]{16,128})(?:&|$)/.exec(window.location.hash);
  if (!found) {
    return;
  }

  history.replaceState(null, '', window.location.pathname + window.location.search);
  const realFetch = window.fetch.bind(window);
  const claimed = realFetch('/api/control/claim', {
    method: 'POST',
    credentials: 'same-origin',
    cache: 'no-store',
    headers: { 'X-HNMO-Host-Token': found[1] },
  }).catch(() => null);

  window.fetch = (input: RequestInfo | URL, init?: RequestInit): Promise<Response> =>
    claimed.then(() => realFetch(input, init));
}
