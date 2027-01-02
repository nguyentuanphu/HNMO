import { currentLanguage } from '../i18n.js';

export const AUTO_PLAY_PREFS_GROUP = 0xf5;
export const AUTO_PLAY_PREFS_REQUEST = 0x84;
export const AUTO_PLAY_PREFS_RESPONSE = 0x85;

export interface AutoPlayPrefsState {
  autoStatEnabled: boolean;
  strPercent: number;
  agiPercent: number;
  vitPercent: number;
  enePercent: number;
  cmdPercent: number;
  antiPkRetreat: boolean;
  autoMapProgression: boolean;
  autoJoinEvents: boolean;
  autoReset: boolean;
  autoResetStopAt: number;
  afkSummary: boolean;
  retreatBelowHpPercent?: number;
  returnAfterDeath?: boolean;
  townTripForPotionsAndRepair?: boolean;
  autoStopMinutes?: number;
  jewelsToVault?: boolean;
  useSdPotion?: boolean;
  allowAutoStat: boolean;
  allowAntiPkRetreat: boolean;
  allowAutoMapProgression: boolean;
  allowAutoJoinEvents: boolean;
  allowAutoReset: boolean;
  allowAfkSummary: boolean;
}

export const AUTO_PLAY_SPLIT_KEYS = ['strPercent', 'agiPercent', 'vitPercent', 'enePercent', 'cmdPercent'] as const;
export type AutoPlaySplit = Record<(typeof AUTO_PLAY_SPLIT_KEYS)[number], number>;

export interface AutoPlayPrefsResponse {
  ok: boolean;
  error: string | null;
  state: AutoPlayPrefsState;
}

export function defaultAutoPlayPrefsState(): AutoPlayPrefsState {
  return {
    autoStatEnabled: false,
    strPercent: 0,
    agiPercent: 0,
    vitPercent: 0,
    enePercent: 0,
    cmdPercent: 0,
    antiPkRetreat: false,
    autoMapProgression: false,
    autoJoinEvents: false,
    autoReset: false,
    autoResetStopAt: 0,
    afkSummary: true,
    retreatBelowHpPercent: 0,
    returnAfterDeath: false,
    townTripForPotionsAndRepair: undefined,
    autoStopMinutes: 0,
    jewelsToVault: false,
    useSdPotion: false,
    allowAutoStat: false,
    allowAntiPkRetreat: false,
    allowAutoMapProgression: false,
    allowAutoJoinEvents: false,
    allowAutoReset: false,
    allowAfkSummary: false,
  };
}

function encodeF5Packet(subCode: number, payload: unknown): Uint8Array {
  const jsonBytes = new TextEncoder().encode(JSON.stringify(payload));
  const total = 5 + jsonBytes.length;
  const frame = new Uint8Array(total);
  frame[0] = 0xc2;
  frame[1] = (total >> 8) & 0xff;
  frame[2] = total & 0xff;
  frame[3] = AUTO_PLAY_PREFS_GROUP;
  frame[4] = subCode;
  frame.set(jsonBytes, 5);
  return frame;
}

export function encodeAutoPlayPrefsQuery(): Uint8Array {
  return encodeF5Packet(AUTO_PLAY_PREFS_REQUEST, { queryOnly: true });
}

export interface OffLevelExtrasFields {
  retreatBelowHpPercent: number;
  returnAfterDeath: boolean;
  townTripForPotionsAndRepair?: boolean;
  autoStopMinutes: number;
  jewelsToVault: boolean;
  useSdPotion: boolean;
}

export type AutoPlayPrefsChange = Partial<Pick<AutoPlayPrefsState, AutoPlayPrefSwitchKey | 'autoResetStopAt'> & AutoPlaySplit & OffLevelExtrasFields>;

/** Only what the player changed: the server keeps every choice that isn't named. */
export function encodeAutoPlayPrefsSave(change: AutoPlayPrefsChange): Uint8Array {
  return encodeF5Packet(AUTO_PLAY_PREFS_REQUEST, change);
}

export function decodeAutoPlayPrefsResponse(bytes: Uint8Array, prev: AutoPlayPrefsState = defaultAutoPlayPrefsState()): AutoPlayPrefsResponse | null {
  if (bytes.length < 5 || bytes[0] !== 0xc2 || bytes[3] !== AUTO_PLAY_PREFS_GROUP || bytes[4] !== AUTO_PLAY_PREFS_RESPONSE) {
    return null;
  }
  const raw = new TextDecoder().decode(bytes.subarray(5)).replace(/\0+$/, '').trim();
  if (!raw) return null;
  let parsed: Record<string, unknown>;
  try {
    parsed = JSON.parse(raw) as Record<string, unknown>;
  } catch {
    return null;
  }
  const boolOr = (key: string, fallback: boolean): boolean => (typeof parsed[key] === 'boolean' ? (parsed[key] as boolean) : fallback);
  const numOr = (key: string, fallback: number): number => (typeof parsed[key] === 'number' && Number.isFinite(parsed[key]) ? (parsed[key] as number) : fallback);
  const features = parsed.features && typeof parsed.features === 'object' ? (parsed.features as Record<string, unknown>) : null;
  const allowMap = typeof parsed.allowAutoMapProgression === 'boolean'
    ? parsed.allowAutoMapProgression
    : typeof parsed.autoMapProgressionAllowed === 'boolean'
      ? parsed.autoMapProgressionAllowed
      : typeof features?.autoMapProgression === 'boolean'
        ? (features.autoMapProgression as boolean)
        : prev.allowAutoMapProgression;
  const allowEvents = typeof parsed.allowAutoJoinEvents === 'boolean'
    ? parsed.allowAutoJoinEvents
    : typeof parsed.autoJoinEventsAllowed === 'boolean'
      ? parsed.autoJoinEventsAllowed
      : typeof features?.autoJoinEvents === 'boolean'
        ? (features.autoJoinEvents as boolean)
        : prev.allowAutoJoinEvents;

  const state: AutoPlayPrefsState = {
    autoStatEnabled: boolOr('autoStatEnabled', prev.autoStatEnabled),
    strPercent: numOr('strPercent', prev.strPercent),
    agiPercent: numOr('agiPercent', prev.agiPercent),
    vitPercent: numOr('vitPercent', prev.vitPercent),
    enePercent: numOr('enePercent', prev.enePercent),
    cmdPercent: numOr('cmdPercent', prev.cmdPercent),
    antiPkRetreat: boolOr('antiPkRetreat', prev.antiPkRetreat),
    autoMapProgression: boolOr('autoMapProgression', prev.autoMapProgression),
    autoJoinEvents: boolOr('autoJoinEvents', prev.autoJoinEvents),
    autoReset: boolOr('autoReset', prev.autoReset),
    autoResetStopAt: Math.max(0, Math.floor(numOr('autoResetStopAt', prev.autoResetStopAt))),
    afkSummary: boolOr('afkSummary', prev.afkSummary),
    retreatBelowHpPercent: Math.max(0, Math.min(95, Math.floor(numOr('retreatBelowHpPercent', prev.retreatBelowHpPercent ?? 0)))),
    returnAfterDeath: boolOr('returnAfterDeath', prev.returnAfterDeath ?? false),
    townTripForPotionsAndRepair: typeof parsed.townTripForPotionsAndRepair === 'boolean'
      ? parsed.townTripForPotionsAndRepair
      : prev.townTripForPotionsAndRepair,
    autoStopMinutes: Math.max(0, Math.min(1440, Math.floor(numOr('autoStopMinutes', prev.autoStopMinutes ?? 0)))),
    jewelsToVault: boolOr('jewelsToVault', prev.jewelsToVault ?? false),
    useSdPotion: boolOr('useSdPotion', prev.useSdPotion ?? false),
    allowAutoStat: boolOr('allowAutoStat', prev.allowAutoStat),
    allowAntiPkRetreat: boolOr('allowAntiPkRetreat', prev.allowAntiPkRetreat),
    allowAutoMapProgression: allowMap,
    allowAutoJoinEvents: allowEvents,
    allowAutoReset: boolOr('allowAutoReset', prev.allowAutoReset),
    allowAfkSummary: boolOr('allowAfkSummary', prev.allowAfkSummary),
  };
  return {
    ok: parsed.ok !== false,
    error: typeof parsed.error === 'string' && parsed.error.trim() ? parsed.error.trim() : null,
    state,
  };
}

export function formatAutoPlayPrefsError(error: string | null): string {
  const vi = currentLanguage() === 'vi';
  if (error === 'save_failed' || !error) {
    return vi ? 'Không lưu được lựa chọn Auto Play.' : 'Could not save Auto Play choice.';
  }
  return vi ? `Không lưu được lựa chọn Auto Play (${error}).` : `Could not save Auto Play choice (${error}).`;
}

export type AutoPlayPrefSwitchKey = 'autoStatEnabled' | 'antiPkRetreat' | 'autoMapProgression' | 'autoJoinEvents' | 'autoReset' | 'afkSummary';

export class AutoPlayPrefsClient {
  private confirmed: AutoPlayPrefsState = defaultAutoPlayPrefsState();
  private draft: AutoPlayPrefsState = { ...this.confirmed };
  private readonly listeners = new Set<() => void>();
  private hasInitialReply = false;

  get hasServerReply(): boolean {
    return this.hasInitialReply;
  }

  constructor(
    private readonly sendPacket: (bytes: Uint8Array) => boolean | void,
    private readonly onError?: (message: string) => void,
  ) {}

  get state(): Readonly<AutoPlayPrefsState> {
    return this.draft;
  }

  onChange(listener: () => void): () => void {
    this.listeners.add(listener);
    return () => { this.listeners.delete(listener); };
  }

  private emit(): void {
    for (const listener of this.listeners) listener();
  }

  query(): void {
    this.sendPacket(encodeAutoPlayPrefsQuery());
  }

  setSwitch(key: AutoPlayPrefSwitchKey, next: boolean): boolean {
    return this.save({ [key]: next });
  }

  /** Sets the player's own auto-reset stop limit (0 = no own limit). */
  setAutoResetStopAt(limit: number): boolean {
    const clean = Number.isFinite(limit) ? Math.max(0, Math.floor(limit)) : 0;
    return this.save({ autoResetStopAt: clean });
  }

  /** Saves how the points are split; the five shares have to make 100. */
  setSplit(split: AutoPlaySplit): boolean {
    return this.save(split);
  }

  /** Sends the extra settings that persist across /offlevel (C2 F5 84), omitting townTripForPotionsAndRepair when undefined. */
  syncOffLevelSettings(fields: OffLevelExtrasFields): boolean {
    const payload: AutoPlayPrefsChange = {
      retreatBelowHpPercent: Math.max(0, Math.min(95, Math.floor(Number(fields.retreatBelowHpPercent) || 0))),
      returnAfterDeath: Boolean(fields.returnAfterDeath),
      autoStopMinutes: Math.max(0, Math.min(1440, Math.floor(Number(fields.autoStopMinutes) || 0))),
      jewelsToVault: Boolean(fields.jewelsToVault),
      useSdPotion: Boolean(fields.useSdPotion),
    };
    if (typeof fields.townTripForPotionsAndRepair === 'boolean') {
      payload.townTripForPotionsAndRepair = fields.townTripForPotionsAndRepair;
    }
    return this.save(payload);
  }

  private save(change: AutoPlayPrefsChange): boolean {
    this.draft = { ...this.draft, ...change };
    this.emit();
    const sent = this.sendPacket(encodeAutoPlayPrefsSave(change));
    if (sent === false) {
      this.draft = { ...this.confirmed };
      this.emit();
      this.onError?.(formatAutoPlayPrefsError('save_failed'));
      return false;
    }
    return true;
  }

  handlePacket(bytes: Uint8Array): boolean {
    const decoded = decodeAutoPlayPrefsResponse(bytes, this.confirmed);
    if (!decoded) return false;
    this.hasInitialReply = true;
    if (!decoded.ok) {
      this.confirmed = { ...decoded.state };
      this.draft = { ...this.confirmed };
      this.emit();
      this.onError?.(formatAutoPlayPrefsError(decoded.error));
      return true;
    }
    this.confirmed = { ...decoded.state };
    this.draft = { ...this.confirmed };
    this.emit();
    return true;
  }
}
