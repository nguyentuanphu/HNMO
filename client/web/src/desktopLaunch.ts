/** Metadata entry for a selectable game season from /api/website/launcher-info. */
export interface LauncherSeasonInfo {
  id?: unknown;
  name?: unknown;
  port?: unknown;
  online?: unknown;
}

/** Subset of /api/website/launcher-info needed to build an hnmo://join target. */
export interface LauncherInfoSummary {
  connectPort?: unknown;
  seasons?: unknown;
}

export interface DesktopLaunchTarget {
  season: string;
  port: number;
}

const DEFAULT_SEASON = 's6';
const DEFAULT_CONNECT_PORT = 44406;
const SAFE_SEASON_ID = /^[a-z0-9_-]{1,16}$/;
const FALLBACK_SEASONS = new Set(['s6', 's9', 'arena', 'classic']);

function readValidPort(value: unknown): number | null {
  return typeof value === 'number' && Number.isInteger(value) && value >= 1 && value <= 65535
    ? value
    : null;
}

function readSafeSeasonId(value: unknown): string | null {
  if (typeof value !== 'string') return null;
  const normalized = value.trim().toLowerCase();
  return SAFE_SEASON_ID.test(normalized) ? normalized : null;
}

/**
 * Resolves the target desktop launch season and connect port from the page's `?season=` query
 * parameter and `/api/website/launcher-info` metadata, failing closed to `s6`.
 */
export function resolveDesktopLaunchTarget(search: string, info: LauncherInfoSummary | null | undefined): DesktopLaunchTarget {
  const basePort = readValidPort(info?.connectPort) ?? DEFAULT_CONNECT_PORT;
  const rawQuery = typeof search === 'string' ? search : '';
  const requested = readSafeSeasonId(new URLSearchParams(rawQuery).get('season'));

  const seasons = Array.isArray(info?.seasons)
    ? (info.seasons as LauncherSeasonInfo[])
      .map((entry) => {
        const id = readSafeSeasonId(entry?.id);
        return id ? { id, port: readValidPort(entry?.port), online: entry?.online !== false } : null;
      })
      .filter((entry): entry is { id: string; port: number | null; online: boolean } => entry !== null)
    : [];

  if (seasons.length > 0) {
    const available = seasons.filter((entry) => entry.online);
    const pool = available.length > 0 ? available : seasons;

    if (requested) {
      const matched = pool.find((entry) => entry.id === requested);
      if (matched) {
        return { season: matched.id, port: matched.port ?? basePort };
      }
    }

    const fallback = pool.find((entry) => entry.id === DEFAULT_SEASON) ?? pool[0];
    return { season: fallback.id, port: fallback.port ?? basePort };
  }

  const season = requested && FALLBACK_SEASONS.has(requested) ? requested : DEFAULT_SEASON;
  return { season, port: basePort };
}

export function buildClientDownloadHref(search: string, info: LauncherInfoSummary | null | undefined): string {
  const { season } = resolveDesktopLaunchTarget(search, info);
  return `/download/client?season=${encodeURIComponent(season)}`;
}

export interface DesktopDownloadLinkRoot {
  getElementById(id: string): { setAttribute(name: string, value: string): void } | null;
  querySelector(selector: string): { setAttribute(name: string, value: string): void } | null;
}

/** Rewrites both desktop-client download links on the account page to preserve the active season. */
export function applyDesktopDownloadLinks(root: DesktopDownloadLinkRoot, season: string): string {
  const href = `/download/client?season=${encodeURIComponent(season)}`;
  root.getElementById('downloadDesktopLink')?.setAttribute('href', href);
  root.querySelector('#desktopFallbackNotice a')?.setAttribute('href', href);
  return href;
}
