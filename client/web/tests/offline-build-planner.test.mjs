import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import {
  SUPPORTED_CLASSES,
  CLASSIC_ALLOWED_CLASSES,
  PLANNER_MAX_SAVED_BUILDS,
  PLANNER_PRESETS_KEY,
  PLANNER_READ_ONLY_CONTRACT,
  PLANNER_SHARE_CODE_REGEX,
  PLANNER_LABELS,
  CLASS_PROFILES,
  getAllowedClassesForRealm,
  getMaxLevelForRealm,
  simulateDerivedStats,
  resetBuildToBase,
  encodeShareCode,
  decodeShareCode,
  loadLocalPresets,
  saveLocalPreset,
  deleteLocalPreset,
  sanitizePresetName,
} from '../public/js/ui/offlineBuildPlanner.js';

function createMemoryStorage() {
  const map = new Map();
  return {
    getItem: (k) => (map.has(k) ? map.get(k) : null),
    setItem: (k, v) => {
      map.set(k, String(v));
    },
    removeItem: (k) => {
      map.delete(k);
    },
  };
}

test('supports all 7 classes with Classic 0.97d class and level caps', () => {
  assert.deepEqual(SUPPORTED_CLASSES, ['DW', 'DK', 'ELF', 'MG', 'DL', 'SUM', 'RF']);
  assert.deepEqual(CLASSIC_ALLOWED_CLASSES, ['DW', 'DK', 'ELF', 'MG']);
  assert.equal(getAllowedClassesForRealm('classic').length, 4);
  assert.equal(getAllowedClassesForRealm('s6').length, 7);
  assert.equal(getAllowedClassesForRealm('s9').length, 7);
  assert.equal(getMaxLevelForRealm('classic'), 350);
  assert.equal(getMaxLevelForRealm('s6'), 400);

  for (const cls of SUPPORTED_CLASSES) {
    assert.ok(CLASS_PROFILES[cls].labelEn.length > 0);
    assert.ok(CLASS_PROFILES[cls].labelVi.length > 0);
  }
  assert.ok(PLANNER_LABELS.disclaimer.en.length > 0);
  assert.ok(PLANNER_LABELS.disclaimer.vi.length > 0);
  assert.equal(PLANNER_READ_ONLY_CONTRACT.readOnlyPlanning, true);
  assert.equal(PLANNER_READ_ONLY_CONTRACT.zeroServerWriteback, true);
  assert.equal(PLANNER_READ_ONLY_CONTRACT.localStorageOnly, true);
});

test('simulates stats, restricts CMD to DL, and detects over-budget allocations', () => {
  const dkPreview = simulateDerivedStats({
    classCode: 'DK',
    realmKey: 's6',
    level: 400,
    resets: 0,
    stats: { str: 1000, agi: 500, vit: 300, ene: 100, cmd: 999 },
  });
  assert.equal(dkPreview.availablePoints, 399 * 5);
  assert.equal(dkPreview.isOverBudget, false);
  assert.ok(dkPreview.attackMax >= dkPreview.attackMin);
  assert.ok(dkPreview.defense > 0);
  assert.ok(dkPreview.attackSpeed > 0);
  assert.ok(dkPreview.maxHp > 0);

  // CMD must not count against DK budget (DL only).
  const dkWithoutCmd = simulateDerivedStats({
    classCode: 'DK',
    realmKey: 's6',
    level: 400,
    resets: 0,
    stats: { str: 1000, agi: 500, vit: 300, ene: 100, cmd: 0 },
  });
  assert.equal(dkPreview.totalAllocated, dkWithoutCmd.totalAllocated);

  const dlPreview = simulateDerivedStats({
    classCode: 'DL',
    realmKey: 's6',
    level: 400,
    resets: 0,
    stats: { str: 500, agi: 300, vit: 200, ene: 100, cmd: 1000 },
  });
  assert.ok(dlPreview.totalAllocated > 1000);

  const overBudget = simulateDerivedStats({
    classCode: 'DW',
    realmKey: 'classic',
    level: 350,
    resets: 0,
    stats: { str: 18, agi: 18, vit: 15, ene: 5000, cmd: 0 },
  });
  assert.equal(overBudget.isOverBudget, true);
  assert.ok(overBudget.overBudgetBy > 0);

  assert.deepEqual(resetBuildToBase('MG'), CLASS_PROFILES.MG.baseStats);
});

test('encodes and decodes hnmo-b1 share codes with sha256-trunc8 integrity and strips PII', () => {
  const code = encodeShareCode({
    name: 'PvP Knight user@example.com https://evil.test/x',
    classCode: 'DK',
    realmKey: 's6',
    level: 400,
    resets: 5,
    stats: { str: 1200, agi: 600, vit: 400, ene: 150, cmd: 500 },
  });
  assert.match(code, PLANNER_SHARE_CODE_REGEX);
  assert.ok(code.startsWith('hnmo-b1.'));

  const decoded = decodeShareCode(code);
  assert.equal(decoded.ok, true);
  assert.equal(decoded.preset.classCode, 'DK');
  assert.equal(decoded.preset.stats.cmd, 0);
  assert.equal(decoded.preset.name.includes('@'), false);
  assert.equal(decoded.preset.name.includes('http'), false);

  // Tampering with checksum or payload must fail closed.
  const tampered = code.slice(0, -1) + (code.endsWith('0') ? '1' : '0');
  const bad = decodeShareCode(tampered);
  assert.equal(bad.ok, false);
  assert.equal(bad.reason, 'bad-checksum');

  assert.equal(decodeShareCode('not-a-code').reason, 'invalid-format');
  assert.equal(sanitizePresetName('a@b.com https://x.com/y   Hero'), 'Hero');
});

test('persists, caps, deletes, and survives corrupted or throwing localStorage', () => {
  const storage = createMemoryStorage();
  const saved = saveLocalPreset(
    storage,
    {
      id: 'b1',
      name: 'Classic Elf',
      classCode: 'ELF',
      realmKey: 'classic',
      level: 350,
      resets: 0,
      stats: { str: 100, agi: 900, vit: 200, ene: 100, cmd: 0 },
    },
    '2026-12-30T05:36:00.000Z',
  );
  assert.equal(saved.ok, true);
  assert.equal(loadLocalPresets(storage).length, 1);

  // Classic rejects DL/SUM/RF.
  const rejected = saveLocalPreset(storage, {
    id: 'bad-dl',
    name: 'No DL',
    classCode: 'DL',
    realmKey: 'classic',
    level: 350,
    resets: 0,
    stats: { str: 100, agi: 100, vit: 100, ene: 100, cmd: 100 },
  });
  assert.equal(rejected.ok, false);
  assert.equal(rejected.reason, 'invalid-class-for-realm');

  // Enforces max saved builds cap (12).
  for (let i = 2; i <= PLANNER_MAX_SAVED_BUILDS; i++) {
    assert.equal(
      saveLocalPreset(storage, {
        id: `b${i}`,
        name: `Build ${i}`,
        classCode: 'DW',
        realmKey: 's9',
        level: 400,
        resets: 0,
        stats: { str: 18, agi: 18, vit: 15, ene: 300, cmd: 0 },
      }).ok,
      true,
    );
  }
  const overCap = saveLocalPreset(storage, {
    id: 'b13',
    name: 'Overflow',
    classCode: 'RF',
    realmKey: 's9',
    level: 400,
    resets: 0,
    stats: { str: 32, agi: 27, vit: 25, ene: 20, cmd: 0 },
  });
  assert.equal(overCap.ok, false);
  assert.equal(overCap.reason, 'max-presets-reached');

  assert.equal(deleteLocalPreset(storage, 'b1'), true);
  assert.equal(loadLocalPresets(storage).length, PLANNER_MAX_SAVED_BUILDS - 1);

  // Corrupted JSON and throwing storage fail safely.
  storage.setItem(PLANNER_PRESETS_KEY, '{broken');
  assert.deepEqual(loadLocalPresets(storage), []);

  const throwingStorage = {
    getItem: () => {
      throw new Error('blocked');
    },
    setItem: () => {
      throw new Error('quota');
    },
    removeItem: () => {
      throw new Error('blocked');
    },
  };
  assert.deepEqual(loadLocalPresets(throwingStorage), []);
  assert.equal(
    saveLocalPreset(throwingStorage, {
      id: 'x',
      name: 'X',
      classCode: 'DK',
      realmKey: 's6',
      level: 10,
      resets: 0,
      stats: { str: 28, agi: 20, vit: 25, ene: 10, cmd: 0 },
    }).reason,
    'storage-full',
  );
});

test('source enforces zero network calls and zero GitHub links', () => {
  const src = readFileSync(new URL('../src/ui/offlineBuildPlanner.ts', import.meta.url), 'utf8');
  assert.doesNotMatch(src, /\bfetch\s*\(/);
  assert.doesNotMatch(src, /\bWebSocket\b/);
  assert.doesNotMatch(src, /\bXMLHttpRequest\b/);
  assert.doesNotMatch(src, /github\.com/i);
});
