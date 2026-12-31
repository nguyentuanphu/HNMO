/** Target integrated loudness (LUFS) for normalized web/desktop audio playback (CL-112w). */
export const AUDIO_NORM_TARGET_LUFS = -16.0;

/** One entry from `audio-norm.json` matching `contracts/client-lighting-and-shows.schema.json`. */
export interface AudioNormEntry {
  id: string;
  onsetSec: number;
  gainDb: number;
}

/** Parsed `audio-norm.json` manifest (schema version 1, target `-16.0 LUFS`). */
export interface AudioNormManifest {
  version: 1;
  targetLufs: number;
  entries: readonly AudioNormEntry[];
}

/** Clamped linear gain factor corresponding to a decibel offset (`[-48, +24]` dB). */
export function dbToLinearGain(gainDb: number): number {
  if (!Number.isFinite(gainDb)) return 1;
  const clamped = Math.max(-48, Math.min(24, gainDb));
  return 10 ** (clamped / 20);
}

/** Parses and validates an `audio-norm.json` payload into a lowercase-id lookup table. */
export function parseAudioNormManifest(raw: unknown): Map<string, AudioNormEntry> {
  const table = new Map<string, AudioNormEntry>();
  if (typeof raw !== 'object' || raw === null || Array.isArray(raw)) return table;
  const obj = raw as Record<string, unknown>;
  if (obj.version !== 1 || obj.targetLufs !== AUDIO_NORM_TARGET_LUFS || !Array.isArray(obj.entries)) return table;
  for (const item of obj.entries) {
    if (typeof item !== 'object' || item === null || Array.isArray(item)) continue;
    const e = item as Record<string, unknown>;
    if (typeof e.id !== 'string' || e.id.length < 1 || e.id.length > 96) continue;
    if (typeof e.onsetSec !== 'number' || !Number.isFinite(e.onsetSec) || e.onsetSec < 0 || e.onsetSec > 5) continue;
    if (typeof e.gainDb !== 'number' || !Number.isFinite(e.gainDb) || e.gainDb < -48 || e.gainDb > 24) continue;
    table.set(e.id.trim().toLowerCase(), { id: e.id, onsetSec: e.onsetSec, gainDb: e.gainDb });
  }
  return table;
}

/** Resolves normalized onset offset (seconds) and linear gain multiplier for a sound ID. */
export function resolveAudioNorm(
  table: ReadonlyMap<string, AudioNormEntry> | null | undefined,
  soundId: string,
): { onsetSec: number; linearGain: number } {
  const entry = table?.get(soundId.trim().toLowerCase());
  if (!entry) return { onsetSec: 0, linearGain: 1 };
  return { onsetSec: entry.onsetSec, linearGain: dbToLinearGain(entry.gainDb) };
}
