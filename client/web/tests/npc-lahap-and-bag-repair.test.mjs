import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { EXTRA_NPC_WINDOW, installExtraNpcWindows } from '../public/js/ui/npcWindows.js';
import { JEWEL_KINDS } from '../public/js/game/jewelMixer.js';

const here = path.dirname(fileURLToPath(import.meta.url));
const itemWindowsTs = fs.readFileSync(path.join(here, '..', 'src', 'ui', 'itemWindows.ts'), 'utf8');

test('JEWEL_KINDS covers all 10 jewel mixes (0..9)', () => {
  assert.equal(JEWEL_KINDS.length, 10);
  assert.deepEqual(JEWEL_KINDS.map((m) => m.item), [0, 1, 2, 3, 4, 5, 6, 7, 8, 9]);
  assert.deepEqual(JEWEL_KINDS[7], { item: 7, single: [12, 15], bundle: [12, 141] });
});

test('Lahap coordinator offers Combine for Chaos (7) and Unmix for packed bundles in bag', async () => {
  const sent = [];
  const presentedTitles = [];
  const presentedOptionsByTitle = new Map();
  const items = new Map([
    [12, { group: 12, number: 141, level: 1, durability: 1 }], // Packed Chaos x20
    [13, { group: 12, number: 15, level: 0, durability: 10 }], // Single Chaos x10
  ]);
  let onInvChange = null;
  let modeChoice = 1;
  const inventory = {
    items,
    openWindow: EXTRA_NPC_WINDOW.LAHAP,
    onChange: (fn) => { onInvChange = fn; return () => {}; },
  };

  installExtraNpcWindows({
    inventory,
    send: (name, fields) => sent.push({ name, fields }),
    onPacket: () => () => {},
    message: () => {},
    itemName: (g, n) => (g === 12 && (n === 15 || n === 141) ? 'Jewel of Chaos' : `Item ${g}:${n}`),
    confirm: async () => true,
    choose: async (title, options) => {
      presentedTitles.push(title);
      presentedOptionsByTitle.set(title, options);
      if (title === 'Lahap') return modeChoice;
      return 0;
    },
  });

  assert.ok(onInvChange);

  // Mode 1: Unmix packed Chaos x20 at slot 12
  modeChoice = 1;
  onInvChange('window');
  await new Promise((r) => setTimeout(r, 15));
  assert.ok(presentedTitles.includes('Dismantle Jewel'));
  assert.ok(presentedOptionsByTitle.get('Dismantle Jewel')?.some((o) => o.label === 'Jewel of Chaos x 20'));
  assert.ok(sent.some((s) => s.name === 'LahapJewelMixRequest' && s.fields.Operation === 1 && s.fields.Item === 7 && s.fields.MixingStackSize === 1 && s.fields.UnmixingSourceSlot === 12));
  assert.ok(sent.some((s) => s.name === 'CloseNpcRequest'));

  // Mode 0: Combine Chaos x10 at slot 13
  sent.length = 0;
  modeChoice = 0;
  inventory.openWindow = EXTRA_NPC_WINDOW.LAHAP;
  onInvChange('window');
  await new Promise((r) => setTimeout(r, 15));
  assert.ok(presentedTitles.includes('Jewel Combination'));
  assert.ok(presentedOptionsByTitle.get('Jewel Combination')?.some((o) => o.label === 'Jewel of Chaos (10)'));
  assert.ok(sent.some((s) => s.name === 'LahapJewelMixRequest' && s.fields.Operation === 0 && s.fields.Item === 7 && s.fields.MixingStackSize === 0 && s.fields.UnmixingSourceSlot === 0));
  assert.ok(sent.some((s) => s.name === 'CloseNpcRequest'));
});

test('ItemWindows clears selfRepairMode on close, fold, secondary/mix, and trade, and skips Equipment.PET', () => {
  assert.match(itemWindowsTs, /willOpenSecondary\(\): void \{\s*this\.selfRepairMode = false;/);
  assert.match(itemWindowsTs, /'hnmo-windows-folded', \(\) => \{\s*this\.selfRepairMode = false;/);
  assert.match(itemWindowsTs, /closeAll\([^)]*\): void \{[\s\S]*?this\.selfRepairMode = false;/);
  assert.match(itemWindowsTs, /openTrade\(\): Promise<void> \{[\s\S]*?this\.selfRepairMode = false;/);
  assert.match(itemWindowsTs, /if \(!this\.shop\.isOpen && this\.selfRepairMode\) \{\s*if \(slot === Equipment\.PET\) return false;/);
});
