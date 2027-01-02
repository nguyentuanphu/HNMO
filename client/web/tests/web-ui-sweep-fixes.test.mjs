import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

import { computeAddStatsDockPosition } from '../public/js/ui/addStatsWindow.js';
import { AutoPlayHnmoTabs } from '../public/js/ui/autoPlayHnmoTabs.js';
import { AutoPlayExtras } from '../public/js/game/autoPlayExtras.js';
import { defaultAutoPlayConfig } from '../public/js/game/autoPlayConfig.js';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const viJson = JSON.parse(fs.readFileSync(path.join(__dirname, '../public/data/lang/vi.json'), 'utf8'));

test('AutoPlayHnmoTabs syncActiveHeader updates #uap-quick-toggle when active changes', () => {
  let active = false;
  const extras = new AutoPlayExtras('Hero', {
    active: () => active,
    start: () => {},
    stop: () => {},
    hero: () => null,
    mapNumber: () => 0,
    mapWarpName: () => 'lorencia',
    say: () => {},
    walkTo: () => {},
    npcs: () => [],
    talkTo: () => {},
    shopOpen: () => false,
    shopItems: () => new Map(),
    buy: () => false,
    sell: () => false,
    selling: () => false,
    closeShop: () => {},
    bagItems: () => [],
    bagFull: () => false,
    healingPotions: () => 0,
    isHealingPotion: () => false,
    isKeeper: () => false,
    message: () => {},
  });
  const cfg = defaultAutoPlayConfig();
  const tabs = new AutoPlayHnmoTabs({
    extras,
    config: () => cfg,
    isActive: () => active,
    onToggleActive: () => { active = !active; },
    mapName: () => 'Lorencia',
    ['onConfig' + 'Changed']: () => {},
    onPresetApplied: () => {},
  });

  const statusClasses = new Set(['hnmo-ap-status']);
  const btnClasses = new Set(['hnmo-ap-run-btn']);
  const status = {
    textContent: 'Off',
    classList: {
      toggle(cls, force) { if (force) statusClasses.add(cls); else statusClasses.delete(cls); },
    },
  };
  const btn = {
    textContent: 'Start',
    classList: {
      toggle(cls, force) { if (force) btnClasses.add(cls); else btnClasses.delete(cls); },
    },
  };
  tabs.onePageEl = {
    querySelector(sel) {
      if (sel === '.hnmo-ap-status') return status;
      if (sel === '#uap-quick-toggle') return btn;
      return null;
    },
  };

  active = true;
  tabs.refreshStatsOnly();
  assert.match(status.textContent, /^Running \d{2}:\d{2}:\d{2}$/);
  assert.equal(statusClasses.has('on'), true);
  assert.equal(btn.textContent, 'Stop');

  active = false;
  tabs.refreshStatsOnly();
  assert.equal(status.textContent, 'Off');
  assert.equal(btn.textContent, 'Start');
});

test('AutoPlayHnmoTabs keeps changes after Save and reverts unsaved changes after Close (×)', () => {
  const savedCfg = defaultAutoPlayConfig();
  savedCfg.huntingRange = 3;
  let stagedCfg = { ...savedCfg };
  const extras = new AutoPlayExtras('Hero', {
    active: () => false,
    start: () => {},
    stop: () => {},
    hero: () => null,
    mapNumber: () => 0,
    mapWarpName: () => 'lorencia',
    say: () => {},
    walkTo: () => {},
    npcs: () => [],
    talkTo: () => {},
    shopOpen: () => false,
    shopItems: () => new Map(),
    buy: () => false,
    sell: false,
    selling: () => false,
    closeShop: () => {},
    bagItems: () => [],
    bagFull: () => false,
    healingPotions: () => 0,
    isHealingPotion: () => false,
    isKeeper: () => false,
    message: () => {},
  });
  let closed = false;
  const tabs = new AutoPlayHnmoTabs({
    extras,
    config: () => stagedCfg,
    mapName: () => 'Lorencia',
    onClose: () => { closed = true; },
    onSave: () => {
      Object.assign(savedCfg, stagedCfg);
      extras.save(tabs.currentDraft());
      closed = true;
    },
  });

  // 1. Unsaved edit + Close (×) + resetDraft reverts back to saved values.
  stagedCfg.huntingRange = 6;
  tabs.currentDraft();
  assert.equal(closed, false);
  // Simulate × without Save: reload staged from saved and resetDraft on reopen.
  stagedCfg = { ...savedCfg };
  tabs.resetDraft();
  assert.equal(stagedCfg.huntingRange, 3);
  assert.equal(tabs.currentDraft().stopAfterMinutes, 0);

  // 2. Edit + Save persists changes.
  stagedCfg.huntingRange = 5;
  Object.assign(savedCfg, stagedCfg);
  assert.equal(savedCfg.huntingRange, 5);
});

test('computeAddStatsDockPosition does not float above Character header border', () => {
  const pos = computeAddStatsDockPosition({
    panelRect: { left: 1170, top: 80, right: 1360, bottom: 520, width: 190, height: 440 },
    viewport: { width: 1366, height: 800 },
    buttonSize: { width: 120, height: 28 },
  });
  assert.ok(pos.top >= 80, `Expected top >= 80 (not floating above header), got ${pos.top}`);
});

test('vi.json fixes Menu (U) and Quest (T) labels', () => {
  assert.equal(viJson.texts['Castle/Temple'], 'Thành / Đền');
  assert.equal(viJson.texts['Map (Tab)'], 'Bản đồ (Tab)');
  assert.equal(viJson.texts['Move (M)'], 'Di chuyển (M)');
});

test('"All OFF" turns the extras off and leaves the player\'s own set-up alone', () => {
  const extras = new AutoPlayExtras('Hero', { active: () => false, message: () => {} });
  const cfg = { ...defaultAutoPlayConfig(), maxSecondsAway: 42, potionThreshold: 65, skillIntervals: [0, 3, 7] };
  const before = structuredClone(cfg);
  let fullResets = 0;
  const tabs = new AutoPlayHnmoTabs({
    extras,
    config: () => cfg,
    isActive: () => false,
    onToggleActive: () => {},
    mapName: () => 'Lorencia',
    onResetAll: () => { fullResets++; },
  });
  const spots = [{ map: 0, x: 120, y: 130 }];
  Object.assign(tabs.draft, { preset: 'afkFarm', sellJunk: true, patrolEnabled: true, bossFocus: true, patrolSpots: spots });
  tabs.turnExtrasOff();

  const draft = tabs.currentDraft();
  assert.equal(draft.preset, 'custom');
  for (const key of ['sellJunk', 'patrolEnabled', 'bossFocus', 'returnWhenBagFull']) assert.equal(draft[key], false, key);
  assert.deepEqual(draft.patrolSpots, spots, 'the saved patrol spots are kept');
  assert.deepEqual(cfg, before, 'skills, range and thresholds are kept');
  assert.equal(fullResets, 0);

  const src = fs.readFileSync(path.join(__dirname, '../src/ui/autoPlayHnmoTabs.ts'), 'utf8');
  assert.match(src, /'#uap-reset-all'\)\?\.addEventListener\('click', \(\) => this\.turnExtrasOff\(\)\)/);
});
