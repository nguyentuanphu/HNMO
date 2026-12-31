// Autoplay-policy unlock, safe playback wrapper, volume clamping, and mute persistence
// for WebAudio / HTMLMediaElement SFX & BGM (zero dependencies, strict TypeScript).

export const AUDIO_PREFS_STORAGE_KEY = 'hnmo.audio.prefs.v1';

export interface AudioContextLike {
  readonly state: 'suspended' | 'running' | 'closed' | string;
  resume(): Promise<void>;
}

export interface MediaElementLike {
  readonly paused: boolean;
  readonly src: string;
  volume: number;
  play(): Promise<void>;
}

export interface AudioPrefsStorage {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
}

export interface AudioPreferences {
  muted: boolean;
  sfxVolume: number;
  musicVolume: number;
}

export const DEFAULT_AUDIO_PREFS: Readonly<AudioPreferences> = {
  muted: false,
  sfxVolume: 0.8,
  musicVolume: 0.5,
};

export function clampAudioVolume(value: unknown, fallback = 1): number {
  if (typeof value !== 'number' || !Number.isFinite(value)) return fallback;
  return Math.min(1, Math.max(0, value));
}

export async function safeResumeAudioContext(context: AudioContextLike | null | undefined): Promise<boolean> {
  if (!context || context.state === 'closed') return false;
  if (context.state === 'running') return true;
  try {
    await context.resume();
    return true;
  } catch {
    return false;
  }
}

export async function safePlayMedia(media: MediaElementLike | null | undefined): Promise<boolean> {
  if (!media || media.src === '') return false;
  try {
    await media.play();
    return true;
  } catch {
    return false;
  }
}

export class AudioPolicyController {
  private readonly storage: AudioPrefsStorage | undefined;
  private prefs: AudioPreferences;
  private unlocked = false;

  constructor(storage?: AudioPrefsStorage) {
    this.storage = storage;
    this.prefs = this.loadPrefs();
  }

  get isUnlocked(): boolean {
    return this.unlocked;
  }

  getPreferences(): Readonly<AudioPreferences> {
    return { ...this.prefs };
  }

  getEffectiveSfxVolume(): number {
    return this.prefs.muted ? 0 : this.prefs.sfxVolume;
  }

  getEffectiveMusicVolume(): number {
    return this.prefs.muted ? 0 : this.prefs.musicVolume;
  }

  setSfxVolume(value: number): void {
    this.prefs = { ...this.prefs, sfxVolume: clampAudioVolume(value, this.prefs.sfxVolume) };
    this.savePrefs();
  }

  setMusicVolume(value: number): void {
    this.prefs = { ...this.prefs, musicVolume: clampAudioVolume(value, this.prefs.musicVolume) };
    this.savePrefs();
  }

  setMuted(muted: boolean): void {
    this.prefs = { ...this.prefs, muted };
    this.savePrefs();
  }

  toggleMute(): boolean {
    this.setMuted(!this.prefs.muted);
    return this.prefs.muted;
  }

  async unlockOnGesture(
    context: AudioContextLike | null | undefined,
    music?: MediaElementLike | null,
  ): Promise<{ contextReady: boolean; musicStarted: boolean }> {
    const contextReady = await safeResumeAudioContext(context);
    let musicStarted = false;
    if (music && music.paused && music.src !== '') {
      music.volume = this.getEffectiveMusicVolume();
      musicStarted = await safePlayMedia(music);
    }
    this.unlocked = contextReady || musicStarted;
    return { contextReady, musicStarted };
  }

  private loadPrefs(): AudioPreferences {
    if (!this.storage) return { ...DEFAULT_AUDIO_PREFS };
    try {
      const raw = this.storage.getItem(AUDIO_PREFS_STORAGE_KEY);
      if (!raw) return { ...DEFAULT_AUDIO_PREFS };
      const parsed = JSON.parse(raw) as Partial<AudioPreferences>;
      return {
        muted: Boolean(parsed.muted),
        sfxVolume: clampAudioVolume(parsed.sfxVolume, DEFAULT_AUDIO_PREFS.sfxVolume),
        musicVolume: clampAudioVolume(parsed.musicVolume, DEFAULT_AUDIO_PREFS.musicVolume),
      };
    } catch {
      return { ...DEFAULT_AUDIO_PREFS };
    }
  }

  private savePrefs(): void {
    if (!this.storage) return;
    try {
      this.storage.setItem(AUDIO_PREFS_STORAGE_KEY, JSON.stringify(this.prefs));
    } catch {
      // Ignore quota / private browsing errors.
    }
  }
}
