// Syncs web-game loot filters to the server (/portal/afk-companion/loot-filters)
// while keeping existing browser localStorage filters intact for players who already have them.

import {
  LOOT_FILTER_STORAGE_KEY,
  parseLootFilter,
  type SmartLootFilter,
} from './autoPlayPresetsAndLoot.js';

export type WebLootFilterMode = 'all' | 'jewels' | 'zen';

export interface ServerLootFilterPayload {
  realm?: string;
  characterName?: string;
  name: string;
  obtainRange: number;
  pickAllItems: boolean;
  pickSelectItems: boolean;
  pickJewel: boolean;
  pickAncient: boolean;
  pickExcellent: boolean;
  pickZen: boolean;
  pickExtraItems: boolean;
  extraItemNames: string[];
}

export function smartLootFilterToServerPayload(
  name: string,
  filter: SmartLootFilter,
  realm?: string,
  characterName?: string,
): ServerLootFilterPayload {
  const pickJewel =
    filter.pickJewelBless ||
    filter.pickJewelSoul ||
    filter.pickJewelChaos ||
    filter.pickJewelLife ||
    filter.pickJewelCreation;
  return {
    ...(realm ? { realm } : {}),
    ...(characterName ? { characterName } : {}),
    name: name.trim().slice(0, 32) || 'Default',
    obtainRange: 8,
    pickAllItems: false,
    pickSelectItems: true,
    pickJewel,
    pickAncient: filter.pickAncient,
    pickExcellent: filter.pickExcellent,
    pickZen: true,
    pickExtraItems: filter.pickBoxOfKundun || filter.pickEventMaterials,
    extraItemNames: [],
  };
}

export function lootModeToServerPayload(
  mode: WebLootFilterMode,
  realm?: string,
  characterName?: string,
): ServerLootFilterPayload {
  if (mode === 'jewels') {
    return {
      ...(realm ? { realm } : {}),
      ...(characterName ? { characterName } : {}),
      name: 'Jewels',
      obtainRange: 8,
      pickAllItems: false,
      pickSelectItems: true,
      pickJewel: true,
      pickAncient: false,
      pickExcellent: false,
      pickZen: false,
      pickExtraItems: false,
      extraItemNames: [],
    };
  }
  if (mode === 'zen') {
    return {
      ...(realm ? { realm } : {}),
      ...(characterName ? { characterName } : {}),
      name: 'Zen',
      obtainRange: 8,
      pickAllItems: false,
      pickSelectItems: true,
      pickJewel: false,
      pickAncient: false,
      pickExcellent: false,
      pickZen: true,
      pickExtraItems: false,
      extraItemNames: [],
    };
  }
  return {
    ...(realm ? { realm } : {}),
    ...(characterName ? { characterName } : {}),
    name: 'All',
    obtainRange: 8,
    pickAllItems: true,
    pickSelectItems: false,
    pickJewel: true,
    pickAncient: true,
    pickExcellent: true,
    pickZen: true,
    pickExtraItems: false,
    extraItemNames: [],
  };
}

export interface StorageLike {
  getItem(key: string): string | null;
}

export type FetchLike = (input: string, init?: RequestInit) => Promise<{ ok: boolean; status: number }>;

const lastSentPayloads = new Map<string, string>();

/**
 * Reads any existing browser SmartLootFilter from localStorage (without deleting it)
 * and saves it to the server once per real change. Safe to call when offline or unauthenticated.
 */
export async function syncBrowserLootFilterToServer(
  options: {
    storage?: StorageLike;
    fetchFn?: FetchLike;
    realm?: string;
    characterName?: string;
    name?: string;
  } = {},
): Promise<boolean> {
  const storage = options.storage ?? (typeof localStorage !== 'undefined' ? localStorage : undefined);
  const fetchFn = options.fetchFn ?? (typeof fetch === 'function' ? fetch : undefined);
  if (!storage || !fetchFn || !options.realm || options.realm.trim().length === 0) {
    return false;
  }

  let raw: string | null = null;
  try {
    raw = storage.getItem(LOOT_FILTER_STORAGE_KEY);
  } catch {
    return false;
  }
  if (!raw || raw.trim().length === 0) {
    return false;
  }

  const filter = parseLootFilter(raw);
  const payload = smartLootFilterToServerPayload(
    options.name ?? 'Browser',
    filter,
    options.realm,
    options.characterName,
  );
  return postLootFilterIfChanged(payload, fetchFn);
}

/** Saves a web quick-mode selection (`all` / `jewels` / `zen`) to the server when it changes. */
export async function syncAutoLootModeToServer(
  mode: WebLootFilterMode,
  options: {
    fetchFn?: FetchLike;
    realm?: string;
    characterName?: string;
  } = {},
): Promise<boolean> {
  const fetchFn = options.fetchFn ?? (typeof fetch === 'function' ? fetch : undefined);
  if (!fetchFn || !options.realm || options.realm.trim().length === 0) {
    return false;
  }

  const payload = lootModeToServerPayload(mode, options.realm.trim(), options.characterName?.trim());
  return postLootFilterIfChanged(payload, fetchFn);
}

export function resetLootFilterSyncCacheForTests(): void {
  lastSentPayloads.clear();
}

async function postLootFilterIfChanged(payload: ServerLootFilterPayload, fetchFn: FetchLike): Promise<boolean> {
  const body = JSON.stringify(payload);
  const cacheKey = `${payload.realm ?? ''}|${payload.characterName ?? ''}|${payload.name.toLowerCase()}`;
  if (lastSentPayloads.get(cacheKey) === body) {
    return false;
  }

  try {
    const res = await fetchFn('/portal/afk-companion/loot-filters', {
      method: 'POST',
      cache: 'no-store',
      credentials: 'same-origin',
      headers: { 'Content-Type': 'application/json' },
      body,
    });
    if (res.ok) {
      lastSentPayloads.set(cacheKey, body);
      return true;
    }
    return false;
  } catch {
    return false;
  }
}
