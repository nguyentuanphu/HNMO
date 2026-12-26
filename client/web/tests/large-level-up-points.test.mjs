// More than 65,535 unspent points come with a message of their own, after the one which has only 16 bits for them.
import test from 'node:test';
import assert from 'node:assert/strict';

const { CharacterStats } = await import('../public/js/game/stats.js');
const { read, write } = await import('../public/js/net/packets.js');

test('all unspent points are shown and count down from the right number', () => {
  let receive;
  const stats = new CharacterStats({ onPacket: (listener) => { receive = listener; return () => {}; } }, 400, { LevelUpPoints: 65535 });
  const shown = [];
  stats.onChange(() => shown.push(stats.levelUpPoints));

  const message = write('ServerToClient', 'HnmoLevelUpPoints', { LevelUpPoints: 1234567 });
  assert.deepEqual([...message], [0xc1, 8, 0xf5, 0x6e, 0x87, 0xd6, 0x12, 0x00]);
  receive(message);
  receive(write('ServerToClient', 'CharacterStatIncreaseResponseExtended', { Attribute: 0, AddedAmount: 567 }));
  assert.deepEqual(shown, [1234567, 1234000]);

  // With fewer points the older message is right again.
  receive(write('ServerToClient', 'CharacterLevelUpdateExtended', { Level: 400, LevelUpPoints: 500 }));
  assert.equal(stats.levelUpPoints, 500);
  assert.equal(read('ServerToClient', 'HnmoLevelUpPoints', message).LevelUpPoints, 1234567);
});
