// A time-limited item: the packet which brings its end, and the texts of its tooltip.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

process.env.TZ = 'Australia/Sydney';
const { Inventory } = await import(new URL('../public/js/game/inventory.js', import.meta.url).href);
const { expiryText, timeLeftText } = await import(new URL('../public/js/game/itemTooltip.js', import.meta.url).href);

const END = Date.UTC(2027, 0, 1, 0, 0, 0) / 1000;

function periodItemInfo(slot, seconds) {
  const bytes = new Uint8Array(12);
  bytes.set([0xc1, 12, 0xd2, 0x12, 0xaa, 0xaa, slot & 0xff, slot >> 8]);
  new DataView(bytes.buffer).setUint32(8, seconds, true);
  return bytes;
}

function setUp() {
  let changes = 0;
  const inventory = new Inventory({ onPacket: () => () => {}, send() {} });
  // C3 22 <slot> <item>: a pet (13/0) into slots 20 and 21.
  for (const slot of [20, 21]) inventory.handle(new Uint8Array([0xc3, 9, 0x22, slot, 0xd0, 0, 0, 255, 0]));
  inventory.onChange?.(() => { changes++; });
  return { inventory, changes: () => changes };
}

test('the end belongs to the item at its slot only', () => {
  const { inventory } = setUp();
  inventory.handle(periodItemInfo(20, END));
  assert.equal(inventory.items.get(20).expiresAt, END);
  assert.equal(inventory.items.get(21).expiresAt, undefined);
});

test('an end for an empty slot or a cut packet changes nothing', () => {
  const { inventory } = setUp();
  inventory.handle(periodItemInfo(60, END));
  inventory.handle(periodItemInfo(20, END).slice(0, 8));
  assert.equal(inventory.items.has(60), false);
  assert.equal(inventory.items.get(20).expiresAt, undefined);
});

test('a permanent item which takes the slot later has no end', () => {
  const { inventory } = setUp();
  inventory.handle(periodItemInfo(20, END));
  inventory.handle(new Uint8Array([0xc3, 9, 0x22, 20, 0xd0, 1, 0, 255, 0]));
  assert.equal(inventory.items.get(20).expiresAt, undefined);
});

test('the end is shown in the local time of the player', () => {
  assert.equal(expiryText(END), '2027-01-01  11:00'); // Sydney summer time
});

test('the time left has no seconds and never goes below zero', () => {
  const left = (seconds) => timeLeftText(END, (END - seconds) * 1000);
  assert.equal(left(7 * 86400 - 1), '6 Day 23 Hour 59 Minute');
  assert.equal(left(86400), '1 Day 0 Hour 0 Minute');
  assert.equal(left(3661), '1 Hour 1 Minute');
  assert.equal(left(60), '1 Minute');
  assert.equal(left(59), 'Less than 1 minutes');
  assert.equal(left(-100), 'Less than 1 minutes');
});

test('the tooltip lines exist in English and Vietnamese', () => {
  const read = (path) => JSON.parse(readFileSync(new URL(path, import.meta.url), 'utf8').replace(/^\uFEFF/, ''));
  const { texts } = read('../public/data/lang/vi.json');
  const tooltip = read('../../src/bin/Data/Items/Tooltips/Tooltip.json');
  const lines = tooltip.layouts.find((layout) => layout.name === 'default').lines.filter((line) => line.when?.includes('timed'));
  assert.deepEqual(lines.map((line) => line.text), ['@expiredItem', '@expirationDay', '{expireDate}', '{timeLeft}', '@expirationRunsOffline']);
  for (const { text } of lines.filter((line) => line.text.startsWith('@'))) {
    const { en, vi } = tooltip.texts[text.slice(1)];
    assert.ok(en && vi, text);
    assert.equal(texts[en], vi);
  }
  for (const pattern of ['%d Day %d Hour %d Minute', '%d Hour %d Minute', '%d Minute', 'Less than 1 minutes']) assert.ok(texts[pattern], pattern);
});
