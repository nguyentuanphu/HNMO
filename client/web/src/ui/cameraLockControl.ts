// Camera lock + Reset Home (O / Settings) controller (zero dependencies, strict TypeScript).

export interface CameraOrbitState {
  locked: boolean;
  yawDeg: number;
  pitchDeg: number;
  zoom: number;
}

export interface CameraStorage {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
}

export const CAMERA_LOCK_STORAGE_KEY = 'hnmo.camera.lock.v1';

export const DEFAULT_ISOMETRIC_CAMERA: Readonly<CameraOrbitState> = {
  locked: false,
  yawDeg: 0,
  pitchDeg: 45,
  zoom: 1,
};

export const CAMERA_LABELS = {
  en: { lockCamera: 'Lock camera', resetHome: 'Reset Home' },
  vi: { lockCamera: 'Khóa góc nhìn', resetHome: 'Đặt lại góc nhìn' },
} as const;

export class CameraLockController {
  private readonly storage: CameraStorage | undefined;
  private state: CameraOrbitState;

  constructor(storage?: CameraStorage) {
    this.storage = storage;
    const saved = this.storage?.getItem(CAMERA_LOCK_STORAGE_KEY);
    this.state = {
      ...DEFAULT_ISOMETRIC_CAMERA,
      locked: saved === 'true',
    };
  }

  getState(): Readonly<CameraOrbitState> {
    return { ...this.state };
  }

  setLocked(locked: boolean): void {
    this.state = { ...this.state, locked };
    this.storage?.setItem(CAMERA_LOCK_STORAGE_KEY, locked ? 'true' : 'false');
  }

  toggleLocked(): boolean {
    this.setLocked(!this.state.locked);
    return this.state.locked;
  }

  onDragYaw(deltaYawDeg: number): boolean {
    if (this.state.locked) return false;
    if (!Number.isFinite(deltaYawDeg)) return false;
    this.state = { ...this.state, yawDeg: (this.state.yawDeg + deltaYawDeg) % 360 };
    return true;
  }

  onWheel(deltaZoom: number, deltaYawDeg = 0): boolean {
    if (this.state.locked) return false;
    if (!Number.isFinite(deltaZoom) || !Number.isFinite(deltaYawDeg)) return false;
    const nextZoom = Math.min(2.5, Math.max(0.5, this.state.zoom + deltaZoom));
    this.state = {
      ...this.state,
      zoom: nextZoom,
      yawDeg: (this.state.yawDeg + deltaYawDeg) % 360,
    };
    return true;
  }

  resetHome(): CameraOrbitState {
    this.state = {
      ...DEFAULT_ISOMETRIC_CAMERA,
      locked: this.state.locked,
    };
    return this.getState();
  }
}
