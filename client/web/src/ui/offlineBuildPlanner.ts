/**
 * Offline / Flight-Mode Character Build & Stat Planner.
 *
 * Strictly read-only: emits zero network/server requests, stores presets only in
 * local browser/Capacitor storage under `hnmo.planner.v1.`, and encodes share
 * codes using `hnmo-b1.` + base64url + `sha256-trunc8` checksum with zero PII,
 * tokens, or server URLs.
 */

export type PlannerLocale = 'en' | 'vi';

export type CharacterClassCode = 'DW' | 'DK' | 'ELF' | 'MG' | 'DL' | 'SUM' | 'RF';

export type ClassicClassCode = 'DW' | 'DK' | 'ELF' | 'MG';

export type StatKey = 'str' | 'agi' | 'vit' | 'ene' | 'cmd';

export type PlannerRealmKey = 'classic' | 's6' | 's9' | 'arena' | (string & {});

export interface StatAllocation {
  str: number;
  agi: number;
  vit: number;
  ene: number;
  cmd: number;
}

export interface DerivedStatsPreview {
  attackMin: number;
  attackMax: number;
  bowAttackMin?: number;
  bowAttackMax?: number;
  magicAttackMin: number;
  magicAttackMax: number;
  defense: number;
  attackSpeed: number;
  magicSpeed: number;
  maxHp: number;
  maxMp: number;
  maxStamina: number;
  totalAllocated: number;
  availablePoints: number;
  remainingPoints: number;
  overBudgetBy: number;
  isOverBudget: boolean;
}

export interface BuildPreset {
  id: string;
  name: string;
  classCode: CharacterClassCode;
  realmKey: PlannerRealmKey;
  level: number;
  resets: number;
  stats: StatAllocation;
  updatedAtUtc: string;
}

export interface KeyValueStorageLike {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
  removeItem(key: string): void;
}

export interface SavePresetResult {
  ok: boolean;
  preset?: BuildPreset;
  reason?: 'invalid-class-for-realm' | 'storage-full' | 'storage-unavailable' | 'max-presets-reached';
  message: { en: string; vi: string };
}

export interface DecodeShareCodeResult {
  ok: boolean;
  preset?: Omit<BuildPreset, 'id' | 'updatedAtUtc'>;
  reason?: 'invalid-format' | 'too-long' | 'bad-checksum' | 'invalid-payload';
  message: { en: string; vi: string };
}

export const PLANNER_STORAGE_PREFIX = 'hnmo.planner.v1.';
export const PLANNER_PRESETS_KEY = `${PLANNER_STORAGE_PREFIX}presets`;
export const PLANNER_SHARE_PREFIX = 'hnmo-b1.';
export const PLANNER_SHARE_MAX_LENGTH = 512;
export const PLANNER_MAX_SAVED_BUILDS = 12;
export const PLANNER_MAX_STAT_PER_ATTR = 32767;
export const PLANNER_MAX_LEVEL_STANDARD = 400;
export const PLANNER_MAX_LEVEL_CLASSIC = 350;

export const SUPPORTED_CLASSES: readonly CharacterClassCode[] = [
  'DW',
  'DK',
  'ELF',
  'MG',
  'DL',
  'SUM',
  'RF',
];

export const CLASSIC_ALLOWED_CLASSES: readonly ClassicClassCode[] = [
  'DW',
  'DK',
  'ELF',
  'MG',
];

export const PLANNER_READ_ONLY_CONTRACT = Object.freeze({
  readOnlyPlanning: true,
  zeroServerWriteback: true,
  localStorageOnly: true,
  stripPiiAndSecrets: true,
  stripServerUrlsAndTokens: true,
});

export const PLANNER_SHARE_CODE_REGEX = /^hnmo-b1\.[A-Za-z0-9_-]{8,512}$/;

interface ClassBaseProfile {
  labelEn: string;
  labelVi: string;
  baseStats: StatAllocation;
  pointsPerLevel: number;
  baseHp: number;
  hpPerLevel: number;
  hpPerVit: number;
  baseMp: number;
  mpPerLevel: number;
  mpPerEne: number;
  mpEneOffset?: number;
  physFormula: (s: StatAllocation) => { min: number; max: number };
  bowFormula?: (s: StatAllocation) => { min: number; max: number };
  hasMagicAttack: boolean;
  magicDivisor: { min: number; max: number };
  defensePerAgi: number;
  speedPerAgi: number;
  magicSpeedPerAgi: number;
  agWeights: { str: number; agi: number; vit: number; ene: number; cmd?: number };
}

export function roundHalfToEven(value: number): number {
  if (!Number.isFinite(value)) return 0;
  const floor = Math.floor(value);
  const diff = value - floor;
  if (Math.abs(diff - 0.5) < 1e-9) {
    return floor % 2 === 0 ? floor : floor + 1;
  }
  return Math.round(value);
}

export const CLASS_PROFILES: Readonly<Record<CharacterClassCode, ClassBaseProfile>> = Object.freeze({
  DW: {
    labelEn: 'Dark Wizard',
    labelVi: 'Phù Thủy',
    baseStats: { str: 18, agi: 18, vit: 15, ene: 30, cmd: 0 },
    pointsPerLevel: 5,
    baseHp: 30,
    hpPerLevel: 1,
    hpPerVit: 2,
    baseMp: 0,
    mpPerLevel: 2,
    mpPerEne: 2,
    physFormula: (s) => ({ min: s.str / 8, max: s.str / 4 }),
    hasMagicAttack: true,
    magicDivisor: { min: 9, max: 4 },
    defensePerAgi: 4,
    speedPerAgi: 20,
    magicSpeedPerAgi: 10,
    agWeights: { str: 0.2, agi: 0.4, vit: 0.3, ene: 0.2 },
  },
  DK: {
    labelEn: 'Dark Knight',
    labelVi: 'Chiến Binh',
    baseStats: { str: 28, agi: 20, vit: 25, ene: 10, cmd: 0 },
    pointsPerLevel: 5,
    baseHp: 35,
    hpPerLevel: 2,
    hpPerVit: 3,
    baseMp: 10,
    mpPerLevel: 0.5,
    mpPerEne: 1,
    physFormula: (s) => ({ min: s.str / 6, max: s.str / 4 }),
    hasMagicAttack: false,
    magicDivisor: { min: 9, max: 4 },
    defensePerAgi: 3,
    speedPerAgi: 15,
    magicSpeedPerAgi: 20,
    agWeights: { str: 0.15, agi: 0.2, vit: 0.3, ene: 1.0 },
  },
  ELF: {
    labelEn: 'Fairy Elf',
    labelVi: 'Tiên Nữ',
    baseStats: { str: 22, agi: 25, vit: 20, ene: 15, cmd: 0 },
    pointsPerLevel: 5,
    baseHp: 39,
    hpPerLevel: 1,
    hpPerVit: 2,
    baseMp: 6,
    mpPerLevel: 1.5,
    mpPerEne: 1.5,
    physFormula: (s) => ({ min: (s.str + s.agi) / 7, max: (s.str + s.agi) / 4 }),
    bowFormula: (s) => ({ min: s.agi / 7 + s.str / 14, max: s.agi / 4 + s.str / 8 }),
    hasMagicAttack: false,
    magicDivisor: { min: 9, max: 4 },
    defensePerAgi: 10,
    speedPerAgi: 50,
    magicSpeedPerAgi: 50,
    agWeights: { str: 0.3, agi: 0.2, vit: 0.3, ene: 0.2 },
  },
  MG: {
    labelEn: 'Magic Gladiator',
    labelVi: 'Đấu Sĩ',
    baseStats: { str: 26, agi: 26, vit: 26, ene: 26, cmd: 0 },
    pointsPerLevel: 7,
    baseHp: 57,
    hpPerLevel: 1,
    hpPerVit: 2,
    baseMp: 7,
    mpPerLevel: 1,
    mpPerEne: 2,
    physFormula: (s) => ({ min: s.str / 6 + s.ene / 12, max: s.str / 4 + s.ene / 8 }),
    hasMagicAttack: true,
    magicDivisor: { min: 9, max: 4 },
    defensePerAgi: 4,
    speedPerAgi: 15,
    magicSpeedPerAgi: 20,
    agWeights: { str: 0.2, agi: 0.25, vit: 0.3, ene: 0.15 },
  },
  DL: {
    labelEn: 'Dark Lord',
    labelVi: 'Chúa Tể',
    baseStats: { str: 26, agi: 20, vit: 20, ene: 15, cmd: 25 },
    pointsPerLevel: 7,
    baseHp: 48.5,
    hpPerLevel: 1.5,
    hpPerVit: 2,
    baseMp: 38,
    mpPerLevel: 1,
    mpPerEne: 1.5,
    mpEneOffset: 15,
    physFormula: (s) => ({ min: s.str / 7 + s.ene / 14, max: s.str / 5 + s.ene / 10 }),
    hasMagicAttack: false,
    magicDivisor: { min: 9, max: 4 },
    defensePerAgi: 7,
    speedPerAgi: 10,
    magicSpeedPerAgi: 10,
    agWeights: { str: 0.3, agi: 0.2, vit: 0.1, ene: 0.15, cmd: 0.3 },
  },
  SUM: {
    labelEn: 'Summoner',
    labelVi: 'Thuật Sĩ',
    baseStats: { str: 21, agi: 21, vit: 18, ene: 23, cmd: 0 },
    pointsPerLevel: 5,
    baseHp: 39,
    hpPerLevel: 1,
    hpPerVit: 2,
    baseMp: 6,
    mpPerLevel: 1.5,
    mpPerEne: 1.7,
    physFormula: (s) => ({ min: (s.str + s.agi) / 7, max: (s.str + s.agi) / 4 }),
    hasMagicAttack: true,
    magicDivisor: { min: 9, max: 4 },
    defensePerAgi: 3,
    speedPerAgi: 20,
    magicSpeedPerAgi: 20,
    agWeights: { str: 0.2, agi: 0.25, vit: 0.3, ene: 0.15 },
  },
  RF: {
    labelEn: 'Rage Fighter',
    labelVi: 'Thiết Binh',
    baseStats: { str: 32, agi: 27, vit: 25, ene: 20, cmd: 0 },
    pointsPerLevel: 7,
    baseHp: 57,
    hpPerLevel: 1.3,
    hpPerVit: 2,
    baseMp: 7,
    mpPerLevel: 1,
    mpPerEne: 1.3,
    physFormula: (s) => ({ min: s.str / 7 + s.vit / 15, max: s.str / 5 + s.vit / 12 }),
    hasMagicAttack: false,
    magicDivisor: { min: 9, max: 4 },
    defensePerAgi: 8,
    speedPerAgi: 9,
    magicSpeedPerAgi: 9,
    agWeights: { str: 0.15, agi: 0.2, vit: 0.3, ene: 1.0 },
  },
});

export const PLANNER_LABELS = Object.freeze({
  title: {
    en: 'Offline Build & Stat Planner',
    vi: 'Bảng Tính Chỉ Số Ngoại Tuyến',
  },
  disclaimer: {
    en: 'Estimated stats are for reference only; in-game values may differ.',
    vi: 'Chỉ số chỉ để tham khảo, trong game có thể khác.',
  },
  flightModeReady: {
    en: 'Works offline in Flight Mode',
    vi: 'Hoạt động ngoại tuyến (chế độ máy bay)',
  },
  stats: {
    str: { en: 'Strength', vi: 'Sức mạnh' },
    agi: { en: 'Agility', vi: 'Nhanh nhẹn' },
    vit: { en: 'Vitality', vi: 'Thể lực' },
    ene: { en: 'Energy', vi: 'Năng lượng' },
    cmd: { en: 'Command', vi: 'Mệnh lệnh' },
  },
  derived: {
    attack: { en: 'Attack', vi: 'Tấn công' },
    magicAttack: { en: 'Magic Attack', vi: 'Phép thuật' },
    defense: { en: 'Defense', vi: 'Phòng thủ' },
    attackSpeed: { en: 'Attack Speed', vi: 'Tốc độ đánh' },
    maxHp: { en: 'Max HP', vi: 'HP tối đa' },
    maxMp: { en: 'Max MP', vi: 'MP tối đa' },
    maxStamina: { en: 'AG', vi: 'AG' },
    remainingPoints: { en: 'Remaining Points', vi: 'Điểm còn lại' },
  },
});

export function getAllowedClassesForRealm(realmKey: PlannerRealmKey): readonly CharacterClassCode[] {
  return realmKey === 'classic' ? CLASSIC_ALLOWED_CLASSES : SUPPORTED_CLASSES;
}

export function isClassAllowedOnRealm(classCode: CharacterClassCode, realmKey: PlannerRealmKey): boolean {
  return getAllowedClassesForRealm(realmKey).includes(classCode);
}

export function getMaxLevelForRealm(realmKey: PlannerRealmKey): number {
  return realmKey === 'classic' ? PLANNER_MAX_LEVEL_CLASSIC : PLANNER_MAX_LEVEL_STANDARD;
}

export function clampInt(value: number, min: number, max: number): number {
  if (!Number.isFinite(value)) return min;
  return Math.max(min, Math.min(max, Math.floor(value)));
}

export function sanitizePresetName(raw: string): string {
  const cleaned = String(raw ?? '')
    .replace(/[\u0000-\u001F\u007F]/g, '')
    .replace(/https?:\/\/\S+/gi, '')
    .replace(/[\w.+-]+@[\w-]+\.[\w.-]+/g, '')
    .replace(/\s+/g, ' ')
    .trim();
  return cleaned.length > 0 ? cleaned.slice(0, 32) : 'Build';
}

export function normalizeStatsForClass(
  classCode: CharacterClassCode,
  rawStats: Partial<StatAllocation>,
): StatAllocation {
  const base = CLASS_PROFILES[classCode].baseStats;
  return {
    str: clampInt(rawStats.str ?? base.str, 0, PLANNER_MAX_STAT_PER_ATTR),
    agi: clampInt(rawStats.agi ?? base.agi, 0, PLANNER_MAX_STAT_PER_ATTR),
    vit: clampInt(rawStats.vit ?? base.vit, 0, PLANNER_MAX_STAT_PER_ATTR),
    ene: clampInt(rawStats.ene ?? base.ene, 0, PLANNER_MAX_STAT_PER_ATTR),
    cmd: classCode === 'DL' ? clampInt(rawStats.cmd ?? base.cmd, 0, PLANNER_MAX_STAT_PER_ATTR) : 0,
  };
}

export function calculateAvailableStatPoints(
  classCode: CharacterClassCode,
  realmKey: PlannerRealmKey,
  level: number,
  resets: number,
  bonusPointsPerReset = 500,
  pointsPerLevelOverride?: number,
  maxLevelOverride?: number,
): number {
  const profile = CLASS_PROFILES[classCode];
  const maxLv = clampInt(maxLevelOverride ?? getMaxLevelForRealm(realmKey), 1, 1000);
  const clampedLevel = clampInt(level, 1, maxLv);
  const clampedResets = clampInt(resets, 0, 500);
  const safeResetBonus = clampInt(bonusPointsPerReset, 0, 5000);
  const perLevel = clampInt(pointsPerLevelOverride ?? profile.pointsPerLevel, 1, 100);
  return (clampedLevel - 1) * perLevel + clampedResets * safeResetBonus;
}

export function simulateDerivedStats(input: {
  classCode: CharacterClassCode;
  realmKey: PlannerRealmKey;
  level: number;
  resets?: number;
  bonusPointsPerReset?: number;
  pointsPerLevelOverride?: number;
  maxLevelOverride?: number;
  stats: Partial<StatAllocation>;
}): DerivedStatsPreview {
  const profile = CLASS_PROFILES[input.classCode];
  const base = profile.baseStats;
  const maxLv = clampInt(input.maxLevelOverride ?? getMaxLevelForRealm(input.realmKey), 1, 1000);
  const level = clampInt(input.level, 1, maxLv);
  const resets = clampInt(input.resets ?? 0, 0, 500);
  const stats = normalizeStatsForClass(input.classCode, input.stats);

  const addedStr = Math.max(0, stats.str - base.str);
  const addedAgi = Math.max(0, stats.agi - base.agi);
  const addedVit = Math.max(0, stats.vit - base.vit);
  const addedEne = Math.max(0, stats.ene - base.ene);
  const addedCmd = input.classCode === 'DL' ? Math.max(0, stats.cmd - base.cmd) : 0;

  const totalAllocated = addedStr + addedAgi + addedVit + addedEne + addedCmd;
  const availablePoints = calculateAvailableStatPoints(
    input.classCode,
    input.realmKey,
    level,
    resets,
    input.bonusPointsPerReset,
    input.pointsPerLevelOverride,
    maxLv,
  );
  const remainingPoints = availablePoints - totalAllocated;

  const phys = profile.physFormula(stats);
  const attackMin = roundHalfToEven(phys.min);
  const attackMax = roundHalfToEven(phys.max);
  const bow = profile.bowFormula?.(stats);
  const bowAttackMin = bow ? roundHalfToEven(bow.min) : undefined;
  const bowAttackMax = bow ? roundHalfToEven(bow.max) : undefined;

  const magicAttackMin = profile.hasMagicAttack ? roundHalfToEven(stats.ene / profile.magicDivisor.min) : 0;
  const magicAttackMax = profile.hasMagicAttack ? roundHalfToEven(stats.ene / profile.magicDivisor.max) : 0;

  const defense = roundHalfToEven((stats.agi / profile.defensePerAgi) * 0.5);
  const attackSpeed = roundHalfToEven(stats.agi / profile.speedPerAgi);
  const magicSpeed = roundHalfToEven(stats.agi / profile.magicSpeedPerAgi);

  const maxHp = roundHalfToEven(profile.baseHp + level * profile.hpPerLevel + stats.vit * profile.hpPerVit);
  const mpEne = stats.ene - (profile.mpEneOffset ?? 0);
  const maxMp = roundHalfToEven(profile.baseMp + level * profile.mpPerLevel + mpEne * profile.mpPerEne);
  const w = profile.agWeights;
  const maxStamina = roundHalfToEven(
    stats.str * w.str + stats.agi * w.agi + stats.vit * w.vit + stats.ene * w.ene + stats.cmd * (w.cmd ?? 0),
  );

  return {
    attackMin,
    attackMax,
    ...(bowAttackMin !== undefined && bowAttackMax !== undefined ? { bowAttackMin, bowAttackMax } : {}),
    magicAttackMin,
    magicAttackMax,
    defense,
    attackSpeed,
    magicSpeed,
    maxHp,
    maxMp,
    maxStamina,
    totalAllocated,
    availablePoints,
    remainingPoints,
    overBudgetBy: remainingPoints < 0 ? -remainingPoints : 0,
    isOverBudget: remainingPoints < 0,
  };
}

export function resetBuildToBase(classCode: CharacterClassCode): StatAllocation {
  return { ...CLASS_PROFILES[classCode].baseStats };
}

// Synchronous compact SHA-256 (FIPS 180-4) so checksums work in Web, Capacitor, Flight Mode, and Node 22 with zero deps.
const SHA256_K = new Uint32Array([
  0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
  0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
  0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
  0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
  0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
  0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
  0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
  0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2,
]);

function rotr(value: number, bits: number): number {
  return (value >>> bits) | (value << (32 - bits));
}

export function sha256Trunc8Hex(input: string): string {
  const bytes = new TextEncoder().encode(input);
  const bitLen = bytes.length * 8;
  const paddedLen = Math.ceil((bytes.length + 9) / 64) * 64;
  const padded = new Uint8Array(paddedLen);
  padded.set(bytes);
  padded[bytes.length] = 0x80;
  const view = new DataView(padded.buffer);
  view.setUint32(paddedLen - 8, Math.floor(bitLen / 0x100000000), false);
  view.setUint32(paddedLen - 4, bitLen >>> 0, false);

  let h0 = 0x6a09e667;
  let h1 = 0xbb67ae85;
  let h2 = 0x3c6ef372;
  let h3 = 0xa54ff53a;
  let h4 = 0x510e527f;
  let h5 = 0x9b05688c;
  let h6 = 0x1f83d9ab;
  let h7 = 0x5be0cd19;

  const w = new Uint32Array(64);
  for (let offset = 0; offset < paddedLen; offset += 64) {
    for (let i = 0; i < 16; i++) {
      w[i] = view.getUint32(offset + i * 4, false);
    }
    for (let i = 16; i < 64; i++) {
      const s0 = rotr(w[i - 15], 7) ^ rotr(w[i - 15], 18) ^ (w[i - 15] >>> 3);
      const s1 = rotr(w[i - 2], 17) ^ rotr(w[i - 2], 19) ^ (w[i - 2] >>> 10);
      w[i] = (w[i - 16] + s0 + w[i - 7] + s1) >>> 0;
    }

    let a = h0;
    let b = h1;
    let c = h2;
    let d = h3;
    let e = h4;
    let f = h5;
    let g = h6;
    let h = h7;

    for (let i = 0; i < 64; i++) {
      const s1 = rotr(e, 6) ^ rotr(e, 11) ^ rotr(e, 25);
      const ch = (e & f) ^ (~e & g);
      const temp1 = (h + s1 + ch + SHA256_K[i] + w[i]) >>> 0;
      const s0 = rotr(a, 2) ^ rotr(a, 13) ^ rotr(a, 22);
      const maj = (a & b) ^ (a & c) ^ (b & c);
      const temp2 = (s0 + maj) >>> 0;

      h = g;
      g = f;
      f = e;
      e = (d + temp1) >>> 0;
      d = c;
      c = b;
      b = a;
      a = (temp1 + temp2) >>> 0;
    }

    h0 = (h0 + a) >>> 0;
    h1 = (h1 + b) >>> 0;
    h2 = (h2 + c) >>> 0;
    h3 = (h3 + d) >>> 0;
    h4 = (h4 + e) >>> 0;
    h5 = (h5 + f) >>> 0;
    h6 = (h6 + g) >>> 0;
    h7 = (h7 + h) >>> 0;
  }

  return h0.toString(16).padStart(8, '0');
}

function bytesToBase64Url(bytes: Uint8Array): string {
  let binary = '';
  for (let i = 0; i < bytes.length; i++) {
    binary += String.fromCharCode(bytes[i]);
  }
  return btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

function base64UrlToBytes(encoded: string): Uint8Array {
  const normalized = encoded.replace(/-/g, '+').replace(/_/g, '/');
  const padLen = (4 - (normalized.length % 4)) % 4;
  const binary = atob(normalized + '='.repeat(padLen));
  const out = new Uint8Array(binary.length);
  for (let i = 0; i < binary.length; i++) {
    out[i] = binary.charCodeAt(i);
  }
  return out;
}

function normalizeRealmKey(raw: string): PlannerRealmKey {
  const lower = String(raw ?? '').toLowerCase().trim();
  return /^[a-z][a-z0-9_-]{1,15}$/.test(lower) ? (lower as PlannerRealmKey) : 's6';
}

export function encodeShareCode(input: {
  name: string;
  classCode: CharacterClassCode;
  realmKey: PlannerRealmKey;
  level: number;
  resets?: number;
  stats: Partial<StatAllocation>;
}): string {
  const realmKey = normalizeRealmKey(input.realmKey);
  const classCode = isClassAllowedOnRealm(input.classCode, realmKey) ? input.classCode : 'DK';
  const payload = {
    c: classCode,
    r: realmKey,
    l: clampInt(input.level, 1, getMaxLevelForRealm(realmKey)),
    rs: clampInt(input.resets ?? 0, 0, 500),
    n: sanitizePresetName(input.name),
    s: normalizeStatsForClass(classCode, input.stats),
  };
  const b64 = bytesToBase64Url(new TextEncoder().encode(JSON.stringify(payload)));
  const checksum = sha256Trunc8Hex(b64);
  const code = `${PLANNER_SHARE_PREFIX}${b64}_${checksum}`;
  if (code.length > PLANNER_SHARE_MAX_LENGTH) {
    throw new Error('Share code exceeds maximum allowed length.');
  }
  return code;
}

export function decodeShareCode(rawCode: string): DecodeShareCodeResult {
  const code = String(rawCode ?? '').trim();
  if (code.length > PLANNER_SHARE_MAX_LENGTH) {
    return {
      ok: false,
      reason: 'too-long',
      message: {
        en: 'Share code is too long.',
        vi: 'Mã chia sẻ quá dài.',
      },
    };
  }
  if (!PLANNER_SHARE_CODE_REGEX.test(code)) {
    return {
      ok: false,
      reason: 'invalid-format',
      message: {
        en: 'Invalid share code format (expected hnmo-b1.*).',
        vi: 'Định dạng mã chia sẻ không hợp lệ (cần bắt đầu bằng hnmo-b1.).',
      },
    };
  }

  const body = code.slice(PLANNER_SHARE_PREFIX.length);
  const sepIdx = body.lastIndexOf('_');
  if (sepIdx <= 0 || body.length - sepIdx - 1 !== 8) {
    return {
      ok: false,
      reason: 'invalid-format',
      message: {
        en: 'Share code is missing its integrity checksum.',
        vi: 'Mã chia sẻ thiếu mã kiểm tra toàn vẹn.',
      },
    };
  }

  const b64 = body.slice(0, sepIdx);
  const checksum = body.slice(sepIdx + 1).toLowerCase();
  if (sha256Trunc8Hex(b64) !== checksum) {
    return {
      ok: false,
      reason: 'bad-checksum',
      message: {
        en: 'Share code checksum mismatch (corrupted or modified).',
        vi: 'Mã kiểm tra không khớp (mã bị lỗi hoặc đã bị chỉnh sửa).',
      },
    };
  }

  try {
    const parsed: unknown = JSON.parse(new TextDecoder().decode(base64UrlToBytes(b64)));
    if (!parsed || typeof parsed !== 'object') {
      throw new Error('Not an object');
    }
    const obj = parsed as Record<string, unknown>;
    const classCode = obj.c as CharacterClassCode;
    if (!SUPPORTED_CLASSES.includes(classCode)) {
      throw new Error('Invalid class');
    }
    const realmKey = normalizeRealmKey(String(obj.r ?? 's6'));
    if (!isClassAllowedOnRealm(classCode, realmKey)) {
      const profile = CLASS_PROFILES[classCode];
      return {
        ok: false,
        reason: 'invalid-format',
        message: {
          en: `${profile.labelEn} does not exist in ${realmKey}.`,
          vi: `${profile.labelVi} không có trong ${realmKey}.`,
        },
      };
    }
    const level = clampInt(Number(obj.l), 1, 1000);
    const resets = clampInt(Number(obj.rs ?? 0), 0, 500);
    const name = sanitizePresetName(String(obj.n ?? 'Build'));
    const rawStats = (obj.s && typeof obj.s === 'object' ? obj.s : {}) as Partial<StatAllocation>;
    const stats = normalizeStatsForClass(classCode, rawStats);
    return {
      ok: true,
      preset: { name, classCode, realmKey, level, resets, stats },
      message: {
        en: 'Share code loaded offline.',
        vi: 'Đã nạp mã chia sẻ ngoại tuyến.',
      },
    };
  } catch {
    return {
      ok: false,
      reason: 'invalid-payload',
      message: {
        en: 'Share code payload is invalid.',
        vi: 'Nội dung mã chia sẻ không hợp lệ.',
      },
    };
  }
}

export function loadLocalPresets(storage: KeyValueStorageLike | null | undefined): BuildPreset[] {
  if (!storage) return [];
  try {
    const raw = storage.getItem(PLANNER_PRESETS_KEY);
    if (!raw) return [];
    const parsed: unknown = JSON.parse(raw);
    if (!Array.isArray(parsed)) return [];
    const out: BuildPreset[] = [];
    for (const item of parsed) {
      if (!item || typeof item !== 'object') continue;
      const obj = item as Record<string, unknown>;
      const classCode = obj.classCode as CharacterClassCode;
      if (!SUPPORTED_CLASSES.includes(classCode)) continue;
      const realmKey = normalizeRealmKey(String(obj.realmKey ?? 's6'));
      const rawStats = (obj.stats && typeof obj.stats === 'object' ? obj.stats : {}) as Partial<StatAllocation>;
      out.push({
        id: String(obj.id ?? '').slice(0, 48) || `preset-${out.length + 1}`,
        name: sanitizePresetName(String(obj.name ?? 'Build')),
        classCode,
        realmKey,
        level: clampInt(Number(obj.level ?? 1), 1, 1000),
        resets: clampInt(Number(obj.resets ?? 0), 0, 500),
        stats: normalizeStatsForClass(classCode, rawStats),
        updatedAtUtc:
          typeof obj.updatedAtUtc === 'string' && /^\d{4}-\d{2}-\d{2}T/.test(obj.updatedAtUtc)
            ? obj.updatedAtUtc
            : new Date(0).toISOString(),
      });
      if (out.length >= PLANNER_MAX_SAVED_BUILDS) break;
    }
    return out;
  } catch {
    return [];
  }
}

export function saveLocalPreset(
  storage: KeyValueStorageLike | null | undefined,
  input: Omit<BuildPreset, 'updatedAtUtc'>,
  nowIso: string = new Date().toISOString(),
): SavePresetResult {
  if (!storage) {
    return {
      ok: false,
      reason: 'storage-unavailable',
      message: {
        en: 'Local storage is unavailable on this device.',
        vi: 'Không thể truy cập bộ nhớ cục bộ trên thiết bị này.',
      },
    };
  }
  const realmKey = normalizeRealmKey(input.realmKey);
  if (!isClassAllowedOnRealm(input.classCode, realmKey)) {
    return {
      ok: false,
      reason: 'invalid-class-for-realm',
      message: {
        en: `${input.classCode} is not available on Classic 0.97d.`,
        vi: `${input.classCode} không khả dụng trên Classic 0.97d.`,
      },
    };
  }

  const preset: BuildPreset = {
    id: String(input.id).trim().slice(0, 48) || `preset-${Date.now()}`,
    name: sanitizePresetName(input.name),
    classCode: input.classCode,
    realmKey,
    level: clampInt(input.level, 1, 1000),
    resets: clampInt(input.resets, 0, 500),
    stats: normalizeStatsForClass(input.classCode, input.stats),
    updatedAtUtc: nowIso,
  };

  const existing = loadLocalPresets(storage);
  const idx = existing.findIndex((p) => p.id === preset.id);
  if (idx >= 0) {
    existing[idx] = preset;
  } else if (existing.length >= PLANNER_MAX_SAVED_BUILDS) {
    return {
      ok: false,
      reason: 'max-presets-reached',
      message: {
        en: `Maximum ${PLANNER_MAX_SAVED_BUILDS} saved offline builds reached.`,
        vi: `Đã đạt tối đa ${PLANNER_MAX_SAVED_BUILDS} bản phối chỉ số ngoại tuyến.`,
      },
    };
  } else {
    existing.push(preset);
  }

  try {
    storage.setItem(PLANNER_PRESETS_KEY, JSON.stringify(existing));
    return {
      ok: true,
      preset,
      message: {
        en: 'Build saved locally (offline).',
        vi: 'Đã lưu bản phối cục bộ (ngoại tuyến).',
      },
    };
  } catch {
    return {
      ok: false,
      reason: 'storage-full',
      message: {
        en: 'Could not save build: local storage is full or blocked.',
        vi: 'Không thể lưu bản phối: bộ nhớ cục bộ đã đầy hoặc bị chặn.',
      },
    };
  }
}

export function deleteLocalPreset(
  storage: KeyValueStorageLike | null | undefined,
  id: string,
): boolean {
  if (!storage) return false;
  const existing = loadLocalPresets(storage);
  const next = existing.filter((p) => p.id !== id);
  if (next.length === existing.length) return false;
  try {
    storage.setItem(PLANNER_PRESETS_KEY, JSON.stringify(next));
    return true;
  } catch {
    return false;
  }
}
