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
  assert.equal(btnClasses.has('danger'), true);

  active = false;
  tabs.refreshStatsOnly();
  assert.equal(status.textContent, 'Off');
  assert.equal(btn.textContent, 'Start');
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
