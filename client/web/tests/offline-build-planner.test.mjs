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

test('matches server BuildCalculatorService formulas at lv 1, 200, 400 and 1000 AGI with half-to-even rounding', () => {
  // MG baseMp = 7 (lv 1 -> 60, lv 200 -> 259, lv 400 -> 459).
  assert.equal(simulateDerivedStats({ classCode: 'MG', realmKey: 's6', level: 1, stats: CLASS_PROFILES.MG.baseStats }).maxMp, 60);
  assert.equal(simulateDerivedStats({ classCode: 'MG', realmKey: 's6', level: 200, stats: CLASS_PROFILES.MG.baseStats }).maxMp, 259);
  assert.equal(simulateDerivedStats({ classCode: 'MG', realmKey: 's6', level: 400, stats: CLASS_PROFILES.MG.baseStats }).maxMp, 459);

  // DefenseFinal / DefensePvm (half of DefenseBase) with half-to-even rounding at base AGI and 1000 AGI.
  const expectedBaseDef = { DW: 2, DK: 3, ELF: 1, MG: 3, DL: 1, SUM: 4, RF: 2 };
  const expected1000Def = { DW: 125, DK: 167, ELF: 50, MG: 125, DL: 71, SUM: 167, RF: 62 };
  for (const cls of SUPPORTED_CLASSES) {
    const base = CLASS_PROFILES[cls].baseStats;
    assert.equal(simulateDerivedStats({ classCode: cls, realmKey: 's6', level: 1, stats: base }).defense, expectedBaseDef[cls], `${cls} base def`);
    assert.equal(simulateDerivedStats({ classCode: cls, realmKey: 's6', level: 1, stats: { ...base, agi: 1000 } }).defense, expected1000Def[cls], `${cls} 1000 agi def`);
  }

  // Elf separates melee and bow damage.
  const elfBase = simulateDerivedStats({ classCode: 'ELF', realmKey: 's6', level: 1, stats: CLASS_PROFILES.ELF.baseStats });
  assert.equal(elfBase.attackMin, 7);
  assert.equal(elfBase.attackMax, 12);
  assert.equal(elfBase.bowAttackMin, 5);
  assert.equal(elfBase.bowAttackMax, 9);

  // DW, DK, MG attackSpeed vs magicSpeed at 1000 AGI.
  const dw1k = simulateDerivedStats({ classCode: 'DW', realmKey: 's6', level: 1, stats: { ...CLASS_PROFILES.DW.baseStats, agi: 1000 } });
  assert.equal(dw1k.attackSpeed, 50);
  assert.equal(dw1k.magicSpeed, 100);
  const dk1k = simulateDerivedStats({ classCode: 'DK', realmKey: 's6', level: 1, stats: { ...CLASS_PROFILES.DK.baseStats, agi: 1000 } });
  assert.equal(dk1k.attackSpeed, 67);
  assert.equal(dk1k.magicSpeed, 50);
  const mg1k = simulateDerivedStats({ classCode: 'MG', realmKey: 's6', level: 1, stats: { ...CLASS_PROFILES.MG.baseStats, agi: 1000 } });
  assert.equal(mg1k.attackSpeed, 67);
  assert.equal(mg1k.magicSpeed, 50);
});
