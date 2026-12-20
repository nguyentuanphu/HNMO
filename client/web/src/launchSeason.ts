export type LaunchSeasonKey = 's6' | 's9' | 'classic' | 'arena';

const VALID_LAUNCH_SEASONS: ReadonlySet<string> = new Set(['s6', 's9', 'classic', 'arena']);

/** Parses a validated realm/season query or hash parameter. */
export function parseLaunchSeason(value: string | null | undefined): LaunchSeasonKey | undefined {
  if (typeof value !== 'string') return undefined;
  const normalized = value.trim().toLowerCase();
  return VALID_LAUNCH_SEASONS.has(normalized) ? (normalized as LaunchSeasonKey) : undefined;
}

export interface LaunchHashState {
  account: string;
  ticket: string;
  go?: 'arena' | 'home';
  season?: LaunchSeasonKey;
  resume: boolean;
}

/** Reads ticket, account, navigation intent, and preferred season from URL hash/search. */
export function readLaunchParamsFromUrl(hash: string, search = ''): LaunchHashState {
  const cleanHash = hash.startsWith('#') ? hash.slice(1) : hash;
  const hashParams = new URLSearchParams(cleanHash);
  const cleanSearch = search.startsWith('?') ? search.slice(1) : search;
  const searchParams = new URLSearchParams(cleanSearch);

  const ticket = hashParams.get('ticket')?.trim() ?? '';
  const account = hashParams.get('account')?.trim() ?? '';
  const goValue = hashParams.get('go') ?? searchParams.get('go');
  const go = goValue === 'arena' || goValue === 'home' ? goValue : undefined;
  const season = parseLaunchSeason(hashParams.get('season')) ?? parseLaunchSeason(searchParams.get('season'));
  const resume = hashParams.get('resume') === '1';

  return { account, ticket, go, season, resume };
}

/** Appends `season` to a target URL's query or hash if not already present. */
export function appendSeasonToUrl(baseUrl: string, season: LaunchSeasonKey | undefined, inHash = false): string {
  if (!season) return baseUrl;
  const parsed = new URL(baseUrl, 'http://127.0.0.1');
  if (inHash) {
    const hashParams = new URLSearchParams(parsed.hash.startsWith('#') ? parsed.hash.slice(1) : parsed.hash);
    if (!hashParams.has('season')) hashParams.set('season', season);
    parsed.hash = hashParams.toString();
  } else if (!parsed.searchParams.has('season')) {
    parsed.searchParams.set('season', season);
  }
  return baseUrl.startsWith('/') ? `${parsed.pathname}${parsed.search}${parsed.hash}` : parsed.toString();
}

/** Appends the validated `?season=` query param from `search` (defaults to `location.search`) when present. */
export function appendRequestedSeason(baseUrl: string, search = typeof location === 'undefined' ? '' : location.search): string {
  return appendSeasonToUrl(baseUrl, readLaunchParamsFromUrl('', search).season);
}
