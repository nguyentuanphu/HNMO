// The Talismans of Resurrection and Mobility: the questions before they're used and the remembered places.
import test from 'node:test';
import assert from 'node:assert/strict';

const { Talismans, talismanTooltipLines } = await import(new URL('../public/js/game/talismans.js', import.meta.url).href);

const RESURRECTION = { group: 13, number: 69, durability: 1 };
const FRESH = { group: 13, number: 70, durability: 2 };
const SAVED = { group: 13, number: 70, durability: 1 };
const command = (type) => new Uint8Array([0xc1, 7, 0xf3, 0x40, type, 0, 0]);

function setUp({ answer = true, map = 0 } = {}) {
  const log = { asked: 0, messages: [], used: [] };
  const here = { map, x: 100, y: 120 };
  let packet = () => {};
  const talismans = new Talismans({ onPacket: (listener) => { packet = listener; return () => {}; } }, {
    place: () => ({ ...here }),
    confirm: () => { log.asked++; return Promise.resolve(answer); },
    message: (text) => log.messages.push(text),
    use: (slot) => log.used.push(slot),
  });
  const use = async (slot, item) => { const known = talismans.tryUse(slot, item); await new Promise((done) => { setTimeout(done, 0); }); return known; };
  return { talismans, log, here, use, packet: (bytes) => packet(bytes) };
}

test('the Talisman of Resurrection needs a place of death and forgets it after the return', async () => {
  const { talismans, log, use, packet } = setUp();
  // Without a place the server is asked, which tells the player why nothing happens.
  assert.equal(await use(12, RESURRECTION), true);
  assert.deepEqual([log.asked, log.used], [0, [12]]);
  assert.deepEqual(talismanTooltipLines(RESURRECTION), []);

  talismans.heroDied();
  assert.deepEqual(talismanTooltipLines(RESURRECTION), ['Move by a right-mouse-click.', 'Lorencia (100, 120)']);
  await use(12, RESURRECTION);
  assert.deepEqual([log.asked, log.used], [1, [12, 12]]);

  packet(command(60));
  assert.deepEqual(talismanTooltipLines(RESURRECTION), []);
});

test('the Talisman of Mobility saves the place, shows it and returns once', async () => {
  const { log, here, use, packet } = setUp();
  await use(12, FRESH);
  here.x = 5;
  assert.deepEqual(talismanTooltipLines(SAVED), ['Lorencia (100, 120)']);
  assert.deepEqual(talismanTooltipLines(FRESH), []);

  await use(13, FRESH); // another one, while the place is saved
  assert.deepEqual(log.used, [12]);
  assert.equal(log.messages.length, 1);

  await use(12, SAVED);
  assert.deepEqual(log.used, [12, 12]);
  packet(command(61));
  assert.deepEqual(talismanTooltipLines(SAVED), []);
});

test('Cancel and other maps use nothing', async () => {
  const cancelled = setUp({ answer: false });
  await cancelled.use(12, FRESH);
  assert.deepEqual([cancelled.log.asked, cancelled.log.used.length], [1, 0]);
  assert.deepEqual(talismanTooltipLines(SAVED), []);

  const event = setUp({ map: 9 });
  await event.use(12, FRESH);
  event.talismans.heroDied();
  await event.use(14, RESURRECTION);
  assert.deepEqual([event.log.asked, event.log.used, event.log.messages.length], [0, [14], 1]);
});

test('other items are left alone', async () => {
  const { use } = setUp();
  assert.equal(await use(12, { group: 14, number: 3, durability: 1 }), false);
});
