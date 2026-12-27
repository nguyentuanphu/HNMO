import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { EXTRA_NPC_WINDOW, LAHAP_JEWEL_MIXES, installExtraNpcWindows } from '../public/js/ui/npcWindows.js';

const here = path.dirname(fileURLToPath(import.meta.url));
const itemWindowsTs = fs.readFileSync(path.join(here, '..', 'src', 'ui', 'itemWindows.ts'), 'utf8');

test('LAHAP_JEWEL_MIXES covers all 10 jewel mixes (0..9)', () => {
  assert.equal(LAHAP_JEWEL_MIXES.length, 10);
  assert.deepEqual(LAHAP_JEWEL_MIXES.map((m) => m.id), [0, 1, 2, 3, 4, 5, 6, 7, 8, 9]);
});

test('Lahap coordinator offers Compress for Chaos (7) and Unmix for packed bundles in bag', async () => {
  const sent = [];
  let presentedTitle = '';
  let presentedOptions = [];
  const items = new Map([
    [12, { group: 12, number: 141, level: 1 }], // Packed Chaos x20
  ]);
  let onInvChange = null;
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
    choose: async (title, options) => {
      presentedTitle = title;
      presentedOptions = options;
      return options.findIndex((o) => o.label.includes('Unmix Jewel of Chaos x20'));
    },
  });

  assert.ok(onInvChange);
  onInvChange('window');
  await new Promise((r) => setTimeout(r, 10));

  assert.equal(presentedTitle, 'Lahap — Jewel Mix');
  assert.ok(presentedOptions.some((o) => o.label === 'Compress Jewel of Chaos x10'));
  assert.ok(sent.some((s) => s.name === 'LahapJewelMixRequest' && s.fields.Operation === 1 && s.fields.Item === 7 && s.fields.MixingStackSize === 1 && s.fields.UnmixingSourceSlot === 12));
  assert.ok(sent.some((s) => s.name === 'CloseNpcRequest'));
});

test('ItemWindows clears selfRepairMode on close, fold, secondary/mix, and trade, and skips Equipment.PET', () => {
  assert.match(itemWindowsTs, /willOpenSecondary\(\): void \{\s*this\.selfRepairMode = false;/);
  assert.match(itemWindowsTs, /'hnmo-windows-folded', \(\) => \{\s*this\.selfRepairMode = false;/);
  assert.match(itemWindowsTs, /closeAll\(\): void \{[\s\S]*?this\.selfRepairMode = false;/);
  assert.match(itemWindowsTs, /openTrade\(\): Promise<void> \{[\s\S]*?this\.selfRepairMode = false;/);
  assert.match(itemWindowsTs, /if \(!this\.shop\.isOpen && this\.selfRepairMode\) \{\s*if \(slot === Equipment\.PET\) return false;/);
});
