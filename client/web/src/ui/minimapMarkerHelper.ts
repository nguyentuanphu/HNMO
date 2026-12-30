// Deterministic minimap marker prioritization, MU coordinate clamping (0..255),
// and EN + VI map title registry across Classic, S6.3, S9, and Arena.
// Zero deps, strict TS.

export type MinimapLocale = 'en' | 'vi';
export type MinimapSeason = 'classic' | 's6.3' | 's9' | 'arena';
export type MarkerKind = 'self' | 'party' | 'boss' | 'npc' | 'portal';

export interface MinimapMarker {
  id: string;
  kind: MarkerKind;
  x: number;
  y: number;
  label?: string;
}

export interface ClampedMinimapMarker {
  id: string;
  kind: MarkerKind;
  x: number;
  y: number;
  zIndex: number;
  label?: string;
}

export interface MapTitleEntry {
  readonly mapNumber: number;
  readonly en: string;
  readonly vi: string;
  readonly minSeason: MinimapSeason;
}

export const MU_COORD_MIN = 0;
export const MU_COORD_MAX = 255;

export const MARKER_PRIORITY: Readonly<Record<MarkerKind, number>> = Object.freeze({
  self: 5,
  party: 4,
  boss: 3,
  npc: 2,
  portal: 1,
});

const SEASON_RANK: Readonly<Record<MinimapSeason, number>> = Object.freeze({
  classic: 0,
  arena: 0,
  's6.3': 1,
  s9: 2,
});

export const MAP_TITLES: readonly MapTitleEntry[] = Object.freeze([
  { mapNumber: 0, en: 'Lorencia', vi: 'Lorencia', minSeason: 'classic' },
  { mapNumber: 1, en: 'Dungeon', vi: 'Hầm Ngục', minSeason: 'classic' },
  { mapNumber: 2, en: 'Devias', vi: 'Devias', minSeason: 'classic' },
  { mapNumber: 3, en: 'Noria', vi: 'Noria', minSeason: 'classic' },
  { mapNumber: 4, en: 'Lost Tower', vi: 'Tháp Thất Lạc', minSeason: 'classic' },
  { mapNumber: 6, en: 'Arena', vi: 'Đấu Trường Arena', minSeason: 'arena' },
  { mapNumber: 7, en: 'Atlans', vi: 'Atlans', minSeason: 'classic' },
  { mapNumber: 8, en: 'Tarkan', vi: 'Tarkan', minSeason: 'classic' },
  { mapNumber: 51, en: 'Elbeland', vi: 'Elbeland', minSeason: 's6.3' },
  { mapNumber: 56, en: 'Swamp of Calmness', vi: 'Đầm Lầy Tĩnh Lặng', minSeason: 's6.3' },
  { mapNumber: 57, en: 'Raklion', vi: 'Raklion', minSeason: 's6.3' },
  { mapNumber: 80, en: 'Karutan 1', vi: 'Karutan 1', minSeason: 's6.3' },
  { mapNumber: 91, en: 'Acheron', vi: 'Acheron', minSeason: 's9' },
  { mapNumber: 95, en: 'Debenter', vi: 'Debenter', minSeason: 's9' },
]);

export function clampMuCoord(value: number): number {
  if (!Number.isFinite(value)) {
    return MU_COORD_MIN;
  }
  return Math.min(MU_COORD_MAX, Math.max(MU_COORD_MIN, Math.round(value)));
}

export function normalizeMinimapMarkers(
  markers: readonly MinimapMarker[],
): ClampedMinimapMarker[] {
  return markers
    .map((m): ClampedMinimapMarker => ({
      id: m.id,
      kind: m.kind,
      x: clampMuCoord(m.x),
      y: clampMuCoord(m.y),
      zIndex: MARKER_PRIORITY[m.kind],
      label: m.label,
    }))
    .sort((a, b) => {
      if (a.zIndex !== b.zIndex) {
        return a.zIndex - b.zIndex; // Paint lower priority first, highest on top.
      }
      return a.id.localeCompare(b.id);
    });
}

export function pickTopMarkerAt(
  markers: readonly MinimapMarker[],
  x: number,
  y: number,
): ClampedMinimapMarker | null {
  const cx = clampMuCoord(x);
  const cy = clampMuCoord(y);
  const matching = normalizeMinimapMarkers(markers).filter((m) => m.x === cx && m.y === cy);
  if (matching.length === 0) {
    return null;
  }
  return matching[matching.length - 1];
}

export function getMapTitle(
  mapNumber: number,
  season: MinimapSeason,
  locale: MinimapLocale,
): string {
  const entry = MAP_TITLES.find((m) => m.mapNumber === mapNumber);
  if (!entry) {
    return locale === 'vi' ? `Bản đồ #${mapNumber}` : `Map #${mapNumber}`;
  }
  if (SEASON_RANK[season] < SEASON_RANK[entry.minSeason]) {
    return locale === 'vi' ? `Bản đồ #${mapNumber}` : `Map #${mapNumber}`;
  }
  return entry[locale];
}
