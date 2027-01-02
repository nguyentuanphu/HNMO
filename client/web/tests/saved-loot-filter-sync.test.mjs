import test from 'node:test';
import assert from 'node:assert/strict';
import {
  LOOT_FILTER_STORAGE_KEY,
  DEFAULT_SMART_LOOT_FILTER,
} from '../public/js/ui/autoPlayPresetsAndLoot.js';
import {
  smartLootFilterToServerPayload,
  lootModeToServerPayload,
  syncBrowserLootFilterToServer,
  syncAutoLootModeToServer,
  resetLootFilterSyncCacheForTests,
} from '../public/js/ui/savedLootFilterSync.js';

test('smartLootFilterToServerPayload clamps name and maps jewel/ancient/excellent/extra flags', () => {
  const payload = smartLootFilterToServerPayload(
    '  Very Long Loot Filter Name Exceeding Thirty Two Characters  ',
    {
      ...DEFAULT_SMART_LOOT_FILTER,
      pickJewelBless: false,
      pickJewelSoul: false,
      pickJewelChaos: false,
      pickJewelLife: false,
      pickJewelCreation: false,
      pickAncient: false,
      pickExcellent: true,
      pickBoxOfKundun: true,
      pickEventMaterials: false,
    },
    's6',
    'KnightOne',
  );

  assert.equal(payload.name.length, 32);
  assert.equal(payload.pickJewel, false);
  assert.equal(payload.pickAncient, false);
  assert.equal(payload.pickExcellent, true);
  assert.equal(payload.pickExtraItems, true);
  assert.equal(payload.realm, 's6');
  assert.equal(payload.characterName, 'KnightOne');
});

test('syncBrowserLootFilterToServer preserves browser localStorage and sends only on real change', async () => {
  resetLootFilterSyncCacheForTests();
  const data = new Map([
    [LOOT_FILTER_STORAGE_KEY, JSON.stringify({ ...DEFAULT_SMART_LOOT_FILTER, pickAncient: false })],
  ]);
  const calls = [];
  const fetchFn = async (url, init) => {
    calls.push({ url, init });
    return { ok: true, status: 200 };
  };
  const storage = { getItem: (k) => data.get(k) ?? null };

  const first = await syncBrowserLootFilterToServer({ storage, fetchFn, realm: 's6', characterName: 'Elf' });
  const second = await syncBrowserLootFilterToServer({ storage, fetchFn, realm: 's6', characterName: 'Elf' });

  assert.equal(first, true);
  assert.equal(second, false);
  assert.equal(calls.length, 1);
  assert.equal(calls[0].url, '/portal/afk-companion/loot-filters');
  assert.ok(data.has(LOOT_FILTER_STORAGE_KEY), 'existing browser filter must be kept');
});

test('syncAutoLootModeToServer maps all/jewels/zen and deduplicates identical calls', async () => {
  resetLootFilterSyncCacheForTests();
  const sent = [];
  const fetchFn = async (url, init) => {
    sent.push(JSON.parse(init.body));
    return { ok: true, status: 200 };
  };

  assert.equal(await syncAutoLootModeToServer('jewels', { fetchFn }), false, 'must refuse without season/realm');
  assert.equal(await syncAutoLootModeToServer('jewels', { fetchFn, realm: 's9', characterName: 'DK' }), true);
  assert.equal(await syncAutoLootModeToServer('jewels', { fetchFn, realm: 's9', characterName: 'DK' }), false);
  assert.equal(await syncAutoLootModeToServer('zen', { fetchFn, realm: 'classic', characterName: 'DW' }), true);
  assert.deepEqual(
    sent.map((p) => `${p.realm}:${p.characterName}:${p.name}`),
    ['s9:DK:Jewels', 'classic:DW:Zen'],
  );
  assert.equal(lootModeToServerPayload('all').pickAllItems, true);
});
