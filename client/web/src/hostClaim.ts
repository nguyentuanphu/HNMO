// The host's way into the game from the test tools page (i230): the page opens the game with the launcher's secret behind
// "#host=". It is taken out of the address at once and sent to the launcher, which gives it back as a cookie of this
// browser. With it the server knows that this player sits at the host computer.
import { isTestHost } from './devLogin.js';

export async function claimHost(
  where: Pick<Location, 'hash' | 'hostname' | 'pathname' | 'search'> = location,
  replaceAddress: (address: string) => void = (address) => history.replaceState(null, '', address),
  fetchFn: typeof fetch = fetch,
): Promise<boolean> {
  if (!where.hash.startsWith('#host=')) return false;
  const secret = where.hash.slice('#host='.length).split('&')[0];
  replaceAddress(where.pathname + where.search);
  if (!isTestHost(where.hostname) || !/^[0-9a-f]{16,128}$/i.test(secret)) return false;
  try {
    const answer = await fetchFn('/api/control/claim', {
      method: 'POST',
      credentials: 'same-origin',
      cache: 'no-store',
      headers: { 'X-HNMO-Host-Token': secret },
    });
    return answer.ok;
  } catch {
    return false;
  }
}
