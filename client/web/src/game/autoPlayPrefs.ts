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
  allowAutoMapProgression: boolean;
  allowAutoJoinEvents: boolean;
}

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
    allowAutoMapProgression: false,
    allowAutoJoinEvents: false,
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

export function encodeAutoPlayPrefsSave(state: AutoPlayPrefsState): Uint8Array {
  return encodeF5Packet(AUTO_PLAY_PREFS_REQUEST, {
    autoStatEnabled: state.autoStatEnabled,
    strPercent: state.strPercent,
    agiPercent: state.agiPercent,
    vitPercent: state.vitPercent,
    enePercent: state.enePercent,
    cmdPercent: state.cmdPercent,
    antiPkRetreat: state.antiPkRetreat,
    autoMapProgression: state.autoMapProgression,
    autoJoinEvents: state.autoJoinEvents,
  });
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
    allowAutoMapProgression: allowMap,
    allowAutoJoinEvents: allowEvents,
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

export type AutoPlayPrefSwitchKey = 'autoStatEnabled' | 'antiPkRetreat' | 'autoMapProgression' | 'autoJoinEvents';

export class AutoPlayPrefsClient {
  private confirmed: AutoPlayPrefsState = defaultAutoPlayPrefsState();
  private draft: AutoPlayPrefsState = { ...this.confirmed };
  private readonly listeners = new Set<() => void>();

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
    const previous = this.confirmed[key];
    this.draft = { ...this.draft, [key]: next };
    this.emit();
    const sent = this.sendPacket(encodeAutoPlayPrefsSave(this.draft));
    if (sent === false) {
      this.draft = { ...this.confirmed, [key]: previous };
      this.emit();
      this.onError?.(formatAutoPlayPrefsError('save_failed'));
      return false;
    }
    return true;
  }

  handlePacket(bytes: Uint8Array): boolean {
    const decoded = decodeAutoPlayPrefsResponse(bytes, this.confirmed);
    if (!decoded) return false;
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
