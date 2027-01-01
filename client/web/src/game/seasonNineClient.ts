// A realm's client settings (F5 58 / F5 59): the web game asks once it is in the world, in every season, and the
// server answers with what the host set (the Season 9 minimap markers, the realm's features) and which windows this
// player doesn't have. Without an answer the defaults stay.

import { currentSeason } from '../dataRoot.js';
import { read, type PacketValues } from '../net/packets.js';
import { setSeasonNineMinimapMarkers } from './miniMapData.js';

const SUBCODE_STATE = 0x59;

/** The settings the server sends (v1: S9 minimap; v2: realm-wide Classic/S6/S9 feature flags). */
export interface SeasonNineClientState {
  v: number;
  minimap: boolean;
}

export type MuHelperFeatureKey =
  | 'huntingRange'
  | 'longRangeCounterAttack'
  | 'returnToOriginalPosition'
  | 'fallbackBasicAttack'
  | 'selfDefense'
  | 'basicSkill'
  | 'activationSkill1'
  | 'activationSkill2'
  | 'combo'
  | 'buffs'
  | 'partySupport'
  | 'partyHeal'
  | 'autoHealPotion'
  | 'autoHealSkill'
  | 'drainLife'
  | 'darkRaven'
  | 'autoRepair'
  | 'obtainRange'
  | 'pickAllItems'
  | 'pickSelectItems'
  | 'pickJewel'
  | 'pickZen'
  | 'pickAncient'
  | 'pickExcellent'
  | 'pickExtraItems'
  | 'autoAcceptFriend'
  | 'autoAcceptGuild';

export interface MuHelperFeatureAccess {
  mode: number;
  allowed: boolean;
  vipRequired: boolean;
  requiredVipLevel?: number;
}

export interface MuHelperClientPolicy {
  v: number;
  enabled: boolean;
  vipLevel: number;
  features: Partial<Record<MuHelperFeatureKey, MuHelperFeatureAccess>>;
  defaults?: Record<string, unknown>;
}

export interface RealmFeatureFlags {
  season: string;
  isClassic: boolean;
  minimap: boolean;
  cashShop: boolean;
  muHelper: boolean;
  masterLevel: boolean;
  sdShield: boolean;
  gens: boolean;
  sockets: boolean;
  eventsTableReminders: boolean;
  inspectEquipment: boolean;
  /** The windows this player doesn't have here: switched off, or closed and with nothing of the player's left in them. */
  windowsOff: readonly string[];
  muHelperPolicy?: MuHelperClientPolicy;
}

const listeners = new Set<() => void>();

function defaultRealmFeatures(season = currentSeason()): RealmFeatureFlags {
  const isClassic = season === 'classic';
  return {
    season,
    isClassic,
    minimap: true,
    cashShop: !isClassic,
    muHelper: !isClassic,
    masterLevel: !isClassic,
    sdShield: !isClassic,
    gens: !isClassic,
    sockets: !isClassic,
    eventsTableReminders: false,
    inspectEquipment: false,
    windowsOff: [],
  };
}

let activeRealmFeatures: RealmFeatureFlags = defaultRealmFeatures();

export function realmFeatures(): Readonly<RealmFeatureFlags> {
  return activeRealmFeatures;
}

export function isMuHelperFeatureAllowed(key: MuHelperFeatureKey): boolean {
  if (!activeRealmFeatures.muHelper) return false;
  const policy = activeRealmFeatures.muHelperPolicy;
  if (!policy) return true;
  if (!policy.enabled) return false;
  return policy.features[key]?.allowed ?? true;
}

export function isMuHelperFeatureVipLocked(key: MuHelperFeatureKey): boolean {
  const policy = activeRealmFeatures.muHelperPolicy;
  if (!activeRealmFeatures.muHelper || !policy?.enabled) return false;
  return Boolean(policy.features[key]?.vipRequired);
}

export function muHelperFeatureRequiredVipLevel(key: MuHelperFeatureKey): number {
  const access = activeRealmFeatures.muHelperPolicy?.features[key];
  if (!access) return 0;
  if (typeof access.requiredVipLevel === 'number') return access.requiredVipLevel;
  return access.mode >= 3 ? 2 : access.mode === 2 ? 1 : 0;
}

export function onRealmFeaturesChange(listener: () => void): () => void {
  listeners.add(listener);
  return () => { listeners.delete(listener); };
}

export function resetRealmFeatures(season = currentSeason()): void {
  activeRealmFeatures = defaultRealmFeatures(season);
  for (const listener of [...listeners]) listener();
}

/** Parses the state packet; anything else gives null. */
export function parseSeasonNineClientState(bytes: Uint8Array): SeasonNineClientState | null {
  if (bytes.length < 5 || bytes[0] !== 0xC2 || bytes[3] !== 0xF5 || bytes[4] !== SUBCODE_STATE) return null;
  const parsed = read('ServerToClient', 'HnmoSeasonNineClientState', bytes);
  const json = typeof parsed.Json === 'string' ? parsed.Json : '';
  try {
    const value = JSON.parse(json) as Partial<SeasonNineClientState>;
    return { v: Number(value.v ?? 1), minimap: value.minimap !== false };
  } catch {
    return null;
  }
}

/** Parses v1 or v2 realm feature flags from F5 59. */
export function parseRealmFeatureState(bytes: Uint8Array): RealmFeatureFlags | null {
  if (bytes.length < 5 || bytes[0] !== 0xC2 || bytes[3] !== 0xF5 || bytes[4] !== SUBCODE_STATE) return null;
  const parsed = read('ServerToClient', 'HnmoSeasonNineClientState', bytes);
  const json = typeof parsed.Json === 'string' ? parsed.Json : '';
  try {
    const value = JSON.parse(json) as Partial<RealmFeatureFlags>;
    const season = typeof value.season === 'string' ? value.season : currentSeason();
    const isClassic = typeof value.isClassic === 'boolean' ? value.isClassic : season === 'classic';
    const flags: RealmFeatureFlags = {
      season,
      isClassic,
      minimap: value.minimap !== false,
      cashShop: typeof value.cashShop === 'boolean' ? value.cashShop : !isClassic,
      muHelper: typeof value.muHelper === 'boolean' ? value.muHelper : !isClassic,
      masterLevel: typeof value.masterLevel === 'boolean' ? value.masterLevel : !isClassic,
      sdShield: typeof value.sdShield === 'boolean' ? value.sdShield : !isClassic,
      gens: typeof value.gens === 'boolean' ? value.gens : !isClassic,
      sockets: typeof value.sockets === 'boolean' ? value.sockets : !isClassic,
      eventsTableReminders: typeof value.eventsTableReminders === 'boolean' ? value.eventsTableReminders : false,
      inspectEquipment: typeof value.inspectEquipment === 'boolean' ? value.inspectEquipment : false,
      windowsOff: Array.isArray(value.windowsOff) ? value.windowsOff.filter((name) => typeof name === 'string') : [],
    };
    if (value.muHelperPolicy && typeof value.muHelperPolicy === 'object') {
      flags.muHelperPolicy = value.muHelperPolicy;
    }
    return flags;
  } catch {
    return null;
  }
}

/** Applies a state packet; returns whether it was one. */
export function handleSeasonNineClientState(bytes: Uint8Array): boolean {
  const state = parseSeasonNineClientState(bytes);
  if (!state) return false;
  setSeasonNineMinimapMarkers(state.minimap);
  const features = parseRealmFeatureState(bytes);
  if (features) {
    activeRealmFeatures = features;
    for (const listener of [...listeners]) listener();
  }
  return true;
}

/** Whether this player has a window here (see {@link RealmFeatureFlags.windowsOff}). */
export function realmHasWindow(name: string): boolean {
  return !activeRealmFeatures.windowsOff.includes(name);
}

/** Asks the server for its realm's client settings, in every season. */
export function requestSeasonNineClientState(send: (name: string, fields: PacketValues) => void): void {
  send('HnmoSeasonNineClientRequest', {});
}
