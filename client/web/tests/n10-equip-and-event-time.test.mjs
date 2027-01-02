import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

globalThis.fetch = async (url) => {
  const path = String(url).split('?')[0].replace(/^.*\/data\//i, '');
  try { return new Response(await readFile(new URL(`../../src/bin/Data/${path}`, import.meta.url))); } catch { return new Response(null, { status: 404 }); }
};

const { formatEventOpeningMinutes } = await import('../public/js/game/events.js');
const { rightClickBagItem } = await import('../public/js/game/itemUse.js');
const { loadItemCatalog } = await import('../public/js/game/items.js');
const { Equipment } = await import('../public/js/game/inventory.js');
await loadItemCatalog();

test('N10: formatEventOpeningMinutes handles 0, minutes, hours+minutes, exact hours, and 0xFFFF cleanly in EN/VI', () => {
  assert.equal(formatEventOpeningMinutes(0, 'Chaos Castle', 'en'), 'You can enter Chaos Castle now.');
  assert.equal(formatEventOpeningMinutes(0, 'Chaos Castle', 'vi'), 'Bạn có thể vào Chaos Castle ngay bây giờ.');
  assert.equal(formatEventOpeningMinutes(25, 'Chaos Castle', 'en'), 'After 25 minutes you may enter Chaos Castle.');
  assert.equal(formatEventOpeningMinutes(25, 'Chaos Castle', 'vi'), 'Chaos Castle sẽ mở sau 25 phút.');
  assert.equal(formatEventOpeningMinutes(90, 'Chaos Castle', 'en'), 'Chaos Castle will open in 1h 30m.');
  assert.equal(formatEventOpeningMinutes(90, 'Chaos Castle', 'vi'), 'Chaos Castle sẽ mở sau 1 giờ 30 phút.');
  assert.equal(formatEventOpeningMinutes(120, 'Chaos Castle', 'en'), 'Chaos Castle will open in 2h.');
  assert.equal(formatEventOpeningMinutes(120, 'Chaos Castle', 'vi'), 'Chaos Castle sẽ mở sau 2 giờ.');
  assert.equal(formatEventOpeningMinutes(0xFFFF, 'Chaos Castle', 'en'), 'Chaos Castle is not currently scheduled.');
  assert.equal(formatEventOpeningMinutes(0xFFFF, 'Chaos Castle', 'vi'), 'Chaos Castle hiện chưa có lịch mở.');
});

test('N10: right-clicking a wearable item whose slot is occupied emits a clear message instead of failing silently', () => {
  const messages = [];
  const equippedHelm = { group: 7, number: 0, level: 0, durability: 20, width: 2, height: 2, bytes: new Uint8Array(12), length: 12 };
  const bagHelm = { group: 7, number: 0, level: 3, durability: 20, width: 2, height: 2, bytes: new Uint8Array(12), length: 12 };

  const items = new Map([
    [Equipment.HELM, equippedHelm],
    [12, bagHelm],
  ]);

  rightClickBagItem(12, bagHelm, {
    inventory: {
      openWindow: null,
      items,
      vault: new Map(),
      firstEmptySlot: () => null,
      move: () => { throw new Error('must not send move when slot is taken'); },
      dropToGround: () => { throw new Error('must not drop wearable item to ground'); },
    },
    user: { use: () => { throw new Error('must not consume wearable item'); } },
    level: 100,
    strength: 100,
    energy: 100,
    safeZone: true,
    classIndex: 0,
    message: (text) => messages.push(text),
    heroCell: () => ({ x: 100, y: 100 }),
  });

  assert.equal(messages.length, 1);
  assert.match(messages[0], /Take off the item you wear there first\.|Hãy cất món bạn đang mặc ở ô đó trước\./);
});
