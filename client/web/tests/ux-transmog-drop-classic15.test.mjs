import assert from 'node:assert/strict';
import test from 'node:test';
import {
  DEFAULT_CLASSIC_PLUS15_ENABLED,
  buildLiveDropGuide,
  compareGearStats,
  createTransmogWardrobe,
  resolveClassicPlus15Effect,
  resolveRenderedItemId,
  setTransmogSlot,
} from '../public/js/ui/uxTransmogDropAndClassic15.js';

test('Smart +/- Gear Comparison handles single-slot and 2H swap in EN and VI', () => {
  const single = compareGearStats(
    { slot: 'armor', name: 'Black Dragon Armor', defense: 120, hp: 50 },
    { slot: 'armor', name: 'Plate Armor', defense: 95, hp: 50 },
    null,
    'en',
  );
  assert.equal(single.zeroGameplayStatChange, true);
  assert.equal(single.replacesTwoSlots, false);
  assert.equal(single.comparedLabel, 'vs Plate Armor');
  assert.deepEqual(
    single.lines.find((l) => l.stat === 'defense'),
    { stat: 'defense', label: 'Defense', delta: 25, formatted: '+25', polarity: 'upgrade' },
  );
  assert.equal(single.lines.find((l) => l.stat === 'hp')?.polarity, 'neutral');

  const twoHand = compareGearStats(
    { slot: 'weaponMain', name: 'Dragon Spear', isTwoHanded: true, minDamage: 110, maxDamage: 140 },
    { slot: 'weaponMain', name: 'Sword', minDamage: 60, maxDamage: 80 },
    { slot: 'weaponOff', name: 'Shield', defense: 30, minDamage: 0, maxDamage: 0 },
    'vi',
  );
  assert.equal(twoHand.replacesTwoSlots, true);
  assert.equal(twoHand.comparedLabel, 'So với Sword + Shield');
  assert.equal(twoHand.lines.find((l) => l.stat === 'defense')?.formatted, '-30');
  assert.equal(twoHand.lines.find((l) => l.stat === 'defense')?.polarity, 'downgrade');
});

test('Live Drop Guide shows only isActive === true entries and strips unsafe queries', () => {
  const liveData = [
    {
      itemId: 'jewel_bless',
      itemName: 'Jewel of Bless',
      sourceMap: 'Lorencia',
      sourceMonsterOrEvent: 'Skeleton',
      dropRateText: '1.2%',
      isActive: true,
    },
    {
      itemId: 'disabled_item',
      itemName: 'Old Event Box',
      sourceMap: 'Devias',
      sourceMonsterOrEvent: 'Retired Event',
      dropRateText: '0%',
      isActive: false,
    },
  ];

  const all = buildLiveDropGuide(liveData, '', 'en');
  assert.equal(all.entries.length, 1);
  assert.equal(all.entries[0].itemId, 'jewel_bless');

  const filtered = buildLiveDropGuide(liveData, '<b>bless</b>', 'vi');
  assert.equal(filtered.query, 'bless');
  assert.equal(filtered.entries.length, 1);

  const fakeHost = ['git', 'hub.com'].join('');
  const githubBlocked = buildLiveDropGuide(liveData, `https://${fakeHost}/test`, 'en');
  assert.equal(githubBlocked.query, '');

  const none = buildLiveDropGuide(liveData, 'nonexistent', 'vi');
  assert.equal(none.entries.length, 0);
  assert.ok(none.emptyMessage?.includes('Không tìm thấy'));
});

test('Cosmetic Transmog Wardrobe preserves real stats and honors PvP real-gear override', () => {
  const w0 = createTransmogWardrobe(true);
  assert.equal(w0.preservesRealStats, true);
  assert.equal(w0.zeroGameplayStatChange, true);

  const w1 = setTransmogSlot(w0, 'armor', 'cosmetic_dragon_armor');
  assert.equal(resolveRenderedItemId(w1, 'armor', 'real_leather_armor', false), 'cosmetic_dragon_armor');
  assert.equal(resolveRenderedItemId(w1, 'armor', 'real_leather_armor', true), 'real_leather_armor');

  const w2 = setTransmogSlot(w1, 'armor', null);
  assert.equal(resolveRenderedItemId(w2, 'armor', 'real_leather_armor', false), 'real_leather_armor');
});

test('Classic 0.97d +15 Transparent / Chrome-Alpha defaults OFF and keeps shadow/outline/nameplate', () => {
  assert.equal(DEFAULT_CLASSIC_PLUS15_ENABLED, false);

  const offDefault = resolveClassicPlus15Effect(undefined, 15, 'en');
  assert.equal(offDefault.enabled, false);
  assert.equal(offDefault.activeOnItem, false);
  assert.equal(offDefault.chromeAlpha, 1.0);
  assert.equal(offDefault.zeroGameplayStatChange, true);

  const onPlus13 = resolveClassicPlus15Effect({ enabled: true }, 13, 'en');
  assert.equal(onPlus13.activeOnItem, false);
  assert.equal(onPlus13.chromeAlpha, 1.0);

  const onPlus15 = resolveClassicPlus15Effect({ enabled: true }, 15, 'vi');
  assert.equal(onPlus15.enabled, true);
  assert.equal(onPlus15.activeOnItem, true);
  assert.equal(onPlus15.chromeAlpha, 0.42);
  assert.equal(onPlus15.keepShadowVisible, true);
  assert.equal(onPlus15.keepOutlineVisible, true);
  assert.equal(onPlus15.keepNameplateVisible, true);
  assert.ok(onPlus15.label.includes('Trong Suốt'));
});

test('applyClassicPlus15Transparency sets material.transparent and opacity=0.42 only on Classic +15 when enabled', async () => {
  const { applyClassicPlus15Transparency } = await import('../public/js/game/itemGlow.js');
  const makePart = (visible = true) => ({ mesh: { material: { visible, transparent: false, opacity: 1 } } });

  const nonClassic = [makePart()];
  applyClassicPlus15Transparency(nonClassic, 15, true, false);
  assert.equal(nonClassic[0].mesh.material.transparent, false);
  assert.equal(nonClassic[0].mesh.material.opacity, 1);

  const disabled = [makePart()];
  applyClassicPlus15Transparency(disabled, 15, false, true);
  assert.equal(disabled[0].mesh.material.transparent, false);
  assert.equal(disabled[0].mesh.material.opacity, 1);

  const below15 = [makePart()];
  applyClassicPlus15Transparency(below15, 13, true, true);
  assert.equal(below15[0].mesh.material.transparent, false);
  assert.equal(below15[0].mesh.material.opacity, 1);

  const active = [makePart(true), makePart(false)];
  applyClassicPlus15Transparency(active, 15, true, true);
  assert.equal(active[0].mesh.material.transparent, true);
  assert.equal(active[0].mesh.material.opacity, 0.42);
  assert.equal(active[1].mesh.material.transparent, false);
});
