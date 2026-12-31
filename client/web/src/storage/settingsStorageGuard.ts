// Corruption-resilient Web Storage wrapper, schema-version migration, and cross-tab sync
// for client settings (zero dependencies, strict TypeScript).

export const SETTINGS_STORAGE_KEY = 'hnmo.settings.v2';
export const SETTINGS_SCHEMA_VERSION = 2;

export type ClientLanguage = 'en' | 'vi';

export interface SavedServerRecord {
  key: string;
  name: string;
  host: string;
  port: number;
}

export interface WebClientSettings {
  version: number;
  language: ClientLanguage;
  cameraLocked: boolean;
  volume: number;
  musicVolume: number;
  hudScale: number;
  savedServers: SavedServerRecord[];
}

export interface StorageLike {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
  removeItem?(key: string): void;
}

export interface StorageEventLike {
  key: string | null;
  newValue: string | null;
}

export interface EventTargetLike {
  addEventListener(type: string, listener: (event: StorageEventLike) => void): void;
  removeEventListener(type: string, listener: (event: StorageEventLike) => void): void;
}

export const DEFAULT_CLIENT_SETTINGS: Readonly<WebClientSettings> = {
  version: SETTINGS_SCHEMA_VERSION,
  language: 'en',
  cameraLocked: false,
  volume: 0.8,
  musicVolume: 0.5,
  hudScale: 1,
  savedServers: [],
};

function clampNumber(value: unknown, min: number, max: number, fallback: number): number {
  if (typeof value !== 'number' || !Number.isFinite(value)) return fallback;
  return Math.min(max, Math.max(min, value));
}

function normalizeLanguage(value: unknown): ClientLanguage {
  return value === 'vi' ? 'vi' : 'en';
}

function normalizeSavedServers(raw: unknown): SavedServerRecord[] {
  if (!Array.isArray(raw)) return [];
  const result: SavedServerRecord[] = [];
  for (const item of raw) {
    if (!item || typeof item !== 'object') continue;
    const entry = item as Partial<SavedServerRecord>;
    if (
      typeof entry.key === 'string' && entry.key.trim().length > 0
      && typeof entry.name === 'string' && entry.name.trim().length > 0
      && typeof entry.host === 'string' && entry.host.trim().length > 0
      && typeof entry.port === 'number' && Number.isInteger(entry.port) && entry.port >= 1 && entry.port <= 65535
    ) {
      result.push({
        key: entry.key.trim(),
        name: entry.name.trim(),
        host: entry.host.trim(),
        port: entry.port,
      });
    }
  }
  return result;
}

export function createDefaultSettings(): WebClientSettings {
  return { ...DEFAULT_CLIENT_SETTINGS, savedServers: [] };
}

export function parseAndMigrateSettings(rawJson: string | null | undefined): WebClientSettings {
  if (!rawJson) return createDefaultSettings();
  let parsed: unknown;
  try {
    parsed = JSON.parse(rawJson);
  } catch {
    return createDefaultSettings();
  }
  if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
    return createDefaultSettings();
  }

  const obj = parsed as Record<string, unknown>;
  // Handle v1 legacy field names (`lang`, `sfxVolume`, `uiScale`) transparently during migration.
  const rawLang = obj.language ?? obj.lang;
  const rawVolume = obj.volume ?? obj.sfxVolume;
  const rawHudScale = obj.hudScale ?? (typeof obj.uiScale === 'number' ? obj.uiScale / 100 : undefined);

  return {
    version: SETTINGS_SCHEMA_VERSION,
    language: normalizeLanguage(rawLang),
    cameraLocked: Boolean(obj.cameraLocked),
    volume: clampNumber(rawVolume, 0, 1, DEFAULT_CLIENT_SETTINGS.volume),
    musicVolume: clampNumber(obj.musicVolume, 0, 1, DEFAULT_CLIENT_SETTINGS.musicVolume),
    hudScale: clampNumber(rawHudScale, 0.75, 1.5, DEFAULT_CLIENT_SETTINGS.hudScale),
    savedServers: normalizeSavedServers(obj.savedServers),
  };
}

export function safeReadSettings(storage: StorageLike | null | undefined, key = SETTINGS_STORAGE_KEY): WebClientSettings {
  if (!storage) return createDefaultSettings();
  try {
    return parseAndMigrateSettings(storage.getItem(key));
  } catch {
    return createDefaultSettings();
  }
}

export function safeWriteSettings(
  storage: StorageLike | null | undefined,
  settings: WebClientSettings,
  key = SETTINGS_STORAGE_KEY,
): boolean {
  if (!storage) return false;
  try {
    storage.setItem(key, JSON.stringify({ ...settings, version: SETTINGS_SCHEMA_VERSION }));
    return true;
  } catch {
    // Gracefully absorb QuotaExceededError and private-browsing SecurityError.
    return false;
  }
}

export function subscribeCrossTabSettings(
  target: EventTargetLike,
  onSettings: (settings: WebClientSettings) => void,
  key = SETTINGS_STORAGE_KEY,
): () => void {
  const listener = (event: StorageEventLike): void => {
    if (event.key !== key) return;
    onSettings(parseAndMigrateSettings(event.newValue));
  };
  target.addEventListener('storage', listener);
  return () => {
    target.removeEventListener('storage', listener);
  };
}
