import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import {
  createSampleAfkSnapshot,
  defaultAfkAlerts,
  filterLootFeed,
  formatExpPerHour,
  formatItemTooltipLines,
  getAfkCompanionLabels,
  nextLootFilter,
  percent,
} from '../public/js/ui/afkCompanionModel.js';

test('MAFK-AM-01: afk-companion.html contains zero 3D canvas or Three.js dependencies', () => {
  const html = fs.readFileSync(new URL('../public/afk-companion.html', import.meta.url), 'utf8');
  assert.equal(/<canvas/i.test(html), false, 'must not include a 3D canvas');
  assert.equal(/three(\.min)?\.js/i.test(html), false, 'must not load Three.js');
  assert.match(html, /afkCompanionEntry\.js/);
});

test('MAFK-AM-01: EN/VI labels and opt-in alerts default strictly OFF', () => {
  const en = getAfkCompanionLabels('en');
  const vi = getAfkCompanionLabels('vi');
  assert.equal(en.btnSafeTown, 'Safe Town');
  assert.equal(vi.btnSafeTown, 'Về thành an toàn');
  assert.deepEqual(defaultAfkAlerts(), { death: false, bagFull: false, lowPotions: false, rareDrop: false });
});

test('MAFK-AM-01: percentages, EXP/hr formatting, loot filter cycling, and item tooltips work', () => {
  assert.equal(percent(1480, 1850), 80);
  assert.equal(percent(0, 0), 0);
  assert.equal(formatExpPerHour(12_480_000), '12.48M');
  assert.equal(formatExpPerHour(45_200), '45.2K');

  assert.equal(nextLootFilter('all'), 'jewels');
  assert.equal(nextLootFilter('jewels'), 'excellent');
  assert.equal(nextLootFilter('excellent'), 'ancient');
  assert.equal(nextLootFilter('ancient'), 'all');

  const snap = createSampleAfkSnapshot();
  assert.equal(filterLootFeed(snap.lootFeed, 'all').length, 3);
  assert.equal(filterLootFeed(snap.lootFeed, 'jewels').length, 1);
  assert.equal(filterLootFeed(snap.lootFeed, 'excellent').length, 1);
  assert.equal(filterLootFeed(snap.lootFeed, 'ancient').length, 1);

  const tt = formatItemTooltipLines(snap.lootFeed[0].item, 'vi');
  assert.equal(tt.title, 'Kiếm Hủy Diệt +13');
  assert.equal(tt.meta, 'Skill · Luck · +16');
  assert.equal(tt.classes, 'BK, MG');
});
