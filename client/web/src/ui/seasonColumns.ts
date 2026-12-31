// Pure season grouping and text helpers used by the 3D Stage server_select window.
// The flat HTML #servers / mountSeasonChooser UI has been removed completely.

import type { SeasonKey } from '../dataRoot.js';
import { realmTexts } from '../net/realmDiscovery.js';
import type { RealmColumnView } from '../net/realmServers.js';

/** A realm column of the server choice: a season's, or the Arena's (battles across servers and seasons). */
export type ColumnKey = SeasonKey | 'arena';

/** The columns, Season 6.3 first, each in the order the servers came in. */
export interface SeasonColumns<T> {
  s6: T[];
  s9: T[];
  classic: T[];
  arena: T[];
}

/** Splits servers into the columns; a server without a known season is Season 6.3's. */
export function groupBySeason<T>(servers: readonly T[], seasonOf: (server: T) => ColumnKey | undefined): SeasonColumns<T> {
  const columns: SeasonColumns<T> = { s6: [], s9: [], classic: [], arena: [] };
  for (const server of servers) {
    const key = seasonOf(server);
    columns[key === 's9' || key === 'arena' || key === 'classic' ? key : 's6'].push(server);
  }
  return columns;
}

/** Forces Season 6.3 base-program servers to stay 's6' regardless of any Worlds-page label. */
export function normalizeBaseServerSeason<T extends { season?: SeasonKey; worldSeason?: SeasonKey | 'arena' }>(meta: T | undefined): T | undefined {
  if (!meta) return undefined;
  return { ...meta, season: 's6', worldSeason: 's6' };
}

/** The texts of the realm headings, in English and Vietnamese. */
export function seasonColumnTexts(vi: boolean): { heading: Record<ColumnKey, string>; hint: Record<ColumnKey, string>; empty: string; title: string } {
  return vi
    ? {
      title: 'Chọn máy chủ',
      heading: { s6: 'Season 6.3', s9: 'Season 9', classic: 'Cổ điển 0.97d', arena: 'Đấu trường' },
      hint: { s6: 'Thế giới Season 6.3', s9: 'Thế giới mới, nhiều bản đồ hơn', classic: '0.97d · 4 lớp nhân vật cổ điển', arena: 'Đấu giữa các server và season' },
      empty: 'Chưa có thế giới nào mở.',
    }
    : {
      title: 'Choose a server',
      heading: { s6: 'Season 6.3', s9: 'Season 9', classic: 'Classic 0.97d', arena: 'Arena' },
      hint: { s6: 'The Season 6.3 worlds', s9: 'The newer worlds, more maps', classic: '0.97d · 4 classic classes', arena: 'Battles across servers and seasons' },
      empty: 'No world open yet.',
    };
}

/** The text of a realm column's note and whether it has a Retry button. */
export function realmNote(view: RealmColumnView, vi: boolean): { text: string; retry: boolean } {
  const texts = realmTexts(vi);
  if (view.state === 'loading') return { text: texts.checking, retry: false };
  if (view.state === 'unknown') return { text: texts.reason(view.reason), retry: true };
  if (view.state === 'active' && view.stale) return { text: `${texts.stale} ${texts.reason(view.reason)}`.trim(), retry: true };
  return { text: '', retry: false };
}
