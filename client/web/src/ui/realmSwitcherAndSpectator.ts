// Multi-season realm switcher, feature-flag gating (Classic 0.97d purity), camera lock/Home
// persistence, and LiveEvents spectator overlay state (zero dependencies, strict TypeScript).

export type RealmId = 's6' | 's9' | 'arena' | 'classic';

export type SpectatableEventKind =
  | 'blood-castle'
  | 'devil-square'
  | 'chaos-castle'
  | 'illusion-temple'
  | 'castle-siege'
  | 'arena-5v5'
  | 'doppelganger'
  | 'imperial-guardian';

export interface RealmFeatureFlags {
  autoPlay: boolean;
  endgame: boolean;
  seasonNineUi: boolean;
  liveEventsSpectator: boolean;
  connectPortOffset: number;
}

export interface CameraState {
  locked: boolean;
  yaw: number;
  pitch: number;
  zoom: number;
  panX: number;
  panY: number;
}

export interface SpectatorOverlayState {
  active: boolean;
  eventKind: SpectatableEventKind | null;
  eventLevel: number;
  hideHealthBarsInPvp: boolean;
}

export interface KeyValueStorage {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
}

export interface RealmSessionState {
  activeRealm: RealmId;
  flags: RealmFeatureFlags;
  camera: CameraState;
  spectator: SpectatorOverlayState;
  openWindows: string[];
  cachedEntityIds: number[];
  generation: number;
}

export const DEFAULT_CAMERA_STATE: Readonly<CameraState> = {
  locked: false,
  yaw: 0,
  pitch: 45,
  zoom: 1,
  panX: 0,
  panY: 0,
};

const CAMERA_STORAGE_PREFIX = 'hnmo.camera.v1.';

export function normalizeRealmId(raw: string | null | undefined): RealmId {
  const value = (raw ?? '').trim().toLowerCase();
  if (value === 'classic' || value === '0.97d' || value === '097d' || value === 'classic-097d') {
    return 'classic';
  }
  if (value === 's9' || value === 'season9') return 's9';
  if (value === 'arena') return 'arena';
  return 's6';
}

export function resolveRealmFeatureFlags(
  realm: RealmId,
  options: { liveEventsEnabled?: boolean; forceAutoPlay?: boolean; forceEndgame?: boolean } = {},
): RealmFeatureFlags {
  const liveEventsSpectator = Boolean(options.liveEventsEnabled);
  if (realm === 'classic') {
    // Classic 0.97d always hides AutoPlay, Endgame, and Season 9 UI regardless of overrides.
    return {
      autoPlay: false,
      endgame: false,
      seasonNineUi: false,
      liveEventsSpectator,
      connectPortOffset: 300,
    };
  }
  return {
    autoPlay: options.forceAutoPlay ?? true,
    endgame: options.forceEndgame ?? true,
    seasonNineUi: realm === 's9',
    liveEventsSpectator,
    connectPortOffset: 0,
  };
}

export function isSpectatableOnRealm(
  realm: RealmId,
  kind: SpectatableEventKind,
  level: number,
): boolean {
  if (!Number.isInteger(level) || level < 1) return false;
  if (realm !== 'classic') return true;
  if (kind === 'blood-castle') return level <= 6;
  if (kind === 'devil-square') return level <= 4;
  return false;
}

export function emptySpectatorState(): SpectatorOverlayState {
  return { active: false, eventKind: null, eventLevel: 0, hideHealthBarsInPvp: false };
}

export function resetCameraHome(current: CameraState): CameraState {
  return {
    ...DEFAULT_CAMERA_STATE,
    locked: current.locked,
  };
}

function loadCameraState(storage: KeyValueStorage | undefined, realm: RealmId): CameraState {
  if (!storage) return { ...DEFAULT_CAMERA_STATE };
  const raw = storage.getItem(`${CAMERA_STORAGE_PREFIX}${realm}`);
  if (!raw) return { ...DEFAULT_CAMERA_STATE };
  try {
    const parsed = JSON.parse(raw) as Partial<CameraState>;
    return {
      locked: Boolean(parsed.locked),
      yaw: typeof parsed.yaw === 'number' && Number.isFinite(parsed.yaw) ? parsed.yaw : 0,
      pitch: typeof parsed.pitch === 'number' && Number.isFinite(parsed.pitch) ? parsed.pitch : 45,
      zoom: typeof parsed.zoom === 'number' && Number.isFinite(parsed.zoom) && parsed.zoom > 0 ? parsed.zoom : 1,
      panX: typeof parsed.panX === 'number' && Number.isFinite(parsed.panX) ? parsed.panX : 0,
      panY: typeof parsed.panY === 'number' && Number.isFinite(parsed.panY) ? parsed.panY : 0,
    };
  } catch {
    return { ...DEFAULT_CAMERA_STATE };
  }
}

function saveCameraState(storage: KeyValueStorage | undefined, realm: RealmId, camera: CameraState): void {
  if (!storage) return;
  storage.setItem(`${CAMERA_STORAGE_PREFIX}${realm}`, JSON.stringify(camera));
}

export class RealmSwitcherController {
  private readonly storage: KeyValueStorage | undefined;
  private state: RealmSessionState;

  constructor(
    initialRealm: RealmId,
    options: { liveEventsEnabled?: boolean; storage?: KeyValueStorage } = {},
  ) {
    this.storage = options.storage;
    this.state = {
      activeRealm: initialRealm,
      flags: resolveRealmFeatureFlags(initialRealm, { liveEventsEnabled: options.liveEventsEnabled }),
      camera: loadCameraState(this.storage, initialRealm),
      spectator: emptySpectatorState(),
      openWindows: [],
      cachedEntityIds: [],
      generation: 1,
    };
  }

  getState(): Readonly<RealmSessionState> {
    return {
      ...this.state,
      flags: { ...this.state.flags },
      camera: { ...this.state.camera },
      spectator: { ...this.state.spectator },
      openWindows: [...this.state.openWindows],
      cachedEntityIds: [...this.state.cachedEntityIds],
    };
  }

  openWindow(name: string): void {
    if (!this.state.openWindows.includes(name)) {
      this.state.openWindows.push(name);
    }
  }

  applyEntitySnapshot(generation: number, entityIds: number[]): boolean {
    if (generation !== this.state.generation) {
      return false;
    }
    this.state.cachedEntityIds = [...entityIds];
    return true;
  }

  setCameraLocked(locked: boolean): void {
    this.state.camera = { ...this.state.camera, locked };
    saveCameraState(this.storage, this.state.activeRealm, this.state.camera);
  }

  moveCamera(delta: { yaw?: number; pitch?: number; zoom?: number; panX?: number; panY?: number }): boolean {
    if (this.state.camera.locked) {
      return false;
    }
    this.state.camera = {
      ...this.state.camera,
      yaw: delta.yaw ?? this.state.camera.yaw,
      pitch: delta.pitch ?? this.state.camera.pitch,
      zoom: delta.zoom ?? this.state.camera.zoom,
      panX: delta.panX ?? this.state.camera.panX,
      panY: delta.panY ?? this.state.camera.panY,
    };
    saveCameraState(this.storage, this.state.activeRealm, this.state.camera);
    return true;
  }

  pressHomeReset(): void {
    this.state.camera = resetCameraHome(this.state.camera);
    saveCameraState(this.storage, this.state.activeRealm, this.state.camera);
  }

  enterSpectator(kind: SpectatableEventKind, level: number, hideHealthBarsInPvp = false): boolean {
    if (!this.state.flags.liveEventsSpectator) return false;
    if (!isSpectatableOnRealm(this.state.activeRealm, kind, level)) return false;
    this.state.spectator = { active: true, eventKind: kind, eventLevel: level, hideHealthBarsInPvp };
    return true;
  }

  exitSpectator(): void {
    this.state.spectator = emptySpectatorState();
  }

  switchRealm(nextRealm: RealmId, options: { liveEventsEnabled?: boolean } = {}): RealmSessionState {
    saveCameraState(this.storage, this.state.activeRealm, this.state.camera);
    this.state = {
      activeRealm: nextRealm,
      flags: resolveRealmFeatureFlags(nextRealm, { liveEventsEnabled: options.liveEventsEnabled }),
      camera: loadCameraState(this.storage, nextRealm),
      spectator: emptySpectatorState(),
      openWindows: [],
      cachedEntityIds: [],
      generation: this.state.generation + 1,
    };
    return this.getState();
  }
}
