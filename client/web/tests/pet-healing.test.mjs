import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { healPetAtTrainer, petHealingPrice } from '../public/js/game/petHealing.js';
import { loadItemValueData } from '../public/js/game/itemValue.js';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const dataDirectory = path.resolve(__dirname, '../../src/bin/Data');
const horse = (durability) => ({ group: 13, number: 4, level: 0, durability, excellent: 0, option: 0 });
const raven = (durability) => ({ group: 13, number: 5, level: 0, durability, excellent: 0, option: 0 });

globalThis.fetch = async (url) => {
  const match = /^\/data\/(.+)$/.exec(String(url));
  if (!match) return { ok: false, status: 404, json: async () => null };
  try {
    const text = await readFile(path.join(dataDirectory, match[1]), 'utf8');
    return { ok: true, status: 200, json: async () => JSON.parse(text.replace(/^﻿/, '')) };
  } catch {
    return { ok: false, status: 404, json: async () => null };
  }
};

test.before(() => loadItemValueData());

// ItemPriceCalculator.CalculateRepairPrice of a trainable pet at an NPC: the whole price, not a third of it.
function serverPrice(value, durability, max) {
  const root = Math.fround(Math.sqrt(Math.min(value, 400_000_000)));
  let price = Math.fround(3 * root * Math.fround(Math.sqrt(root)) * (1 - durability / max) + 1);
  if (durability <= 0) price *= 2;
  price = Math.trunc(price);
  return price >= 1000 ? Math.floor(price / 100) * 100 : price >= 100 ? Math.floor(price / 10) * 10 : price;
}

function trainer(items, { money = 1e9, pick = 0, answer = { 1: 7, 0: 3 } } = {}) {
  const sent = [], listeners = new Set();
  let shown;
  return {
    sent, shown: () => shown, listeners,
    options: {
      items, money: () => money, waitMs: 20,
      send: (name, fields) => {
        sent.push([name, fields]);
        const level = name === 'PetInfoRequest' ? answer[fields.Pet] : undefined;
        if (level === undefined) return;
        const bytes = Uint8Array.of(0xc1, 13, 0xa9, fields.Pet, 0, fields.ItemSlot, level, 0, 0, 0, 0, 0, 255);
        queueMicrotask(() => { for (const listener of [...listeners]) listener(bytes); });
      },
      onPacket: (listener) => { listeners.add(listener); return () => listeners.delete(listener); },
      choose: async (_title, rows) => { shown = rows; return pick; },
    },
  };
}

test('the price is the one the server takes, for both pets', () => {
  for (const level of [1, 7, 30, 70]) {
    for (const durability of [0, 1, 100, 254]) {
      assert.ok(Math.abs(petHealingPrice(horse(durability), level) - serverPrice(level * 2_000_000, durability, 255)) <= 100, `horse ${level} ${durability}`);
      assert.ok(Math.abs(petHealingPrice(raven(durability), level) - serverPrice(level * 1_000_000, durability, 255)) <= 100, `raven ${level} ${durability}`);
    }
    assert.equal(petHealingPrice(horse(255), level), 0);
  }
});

test('the chosen pet is repaired where it is worn', async () => {
  const both = new Map([[8, horse(100)], [1, raven(50)]]);
  for (const [pick, slot] of [[0, 8], [1, 1]]) {
    const t = trainer(both, { pick });
    await healPetAtTrainer(t.options);
    assert.deepEqual(t.sent.filter(([name]) => name === 'RepairItemRequest'), [['RepairItemRequest', { ItemSlot: slot, IsSelfRepair: false }]]);
    assert.match(t.shown()[pick].lines[0], /^[\d,]+ zen is required/);
    assert.equal(t.listeners.size, 0);
  }
});

test('nothing is sent for a missing or healthy pet, without the money, or after Close', async () => {
  const cases = [
    [new Map(), {}, 'Pet is not equipped.'],
    [new Map([[8, horse(255)]]), {}, 'Life has been recovered'],
    [new Map([[8, horse(1)]]), { money: 5 }, /zen is lacking/],
    [new Map([[8, horse(1)]]), { pick: null }, /zen is required/],
    [new Map([[8, horse(1)]]), { answer: {} }, 'Pet is not equipped.'],
  ];
  for (const [items, setup, text] of cases) {
    const t = trainer(items, setup);
    await healPetAtTrainer(t.options);
    assert.equal(t.sent.some(([name]) => name === 'RepairItemRequest'), false);
    if (text instanceof RegExp) assert.match(t.shown()[0].lines[0], text); else assert.equal(t.shown()[0].lines[0], text);
  }
});
