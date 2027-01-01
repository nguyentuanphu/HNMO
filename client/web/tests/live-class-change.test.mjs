import test from 'node:test';
import assert from 'node:assert/strict';
import { MasterLevel } from '../public/js/game/masterLevel.js';
import { classDisplayName, classStepFromNumber, thirdClassNumber } from '../public/js/net/session.js';

function makeFakeConnection() {
  return {
    onPacket() {},
    send() {},
  };
}

test('live class change: 1st -> 2nd (201) and 2nd -> 3rd (203) update classDisplayName, step, and MasterLevel.isMaster', () => {
  const prevFetch = globalThis.fetch;
  globalThis.fetch = async () => new Response(new Uint8Array(0), { status: 200 });
  try {
    const events = [];
    const baseClass = 2; // Fairy Elf
    const master = new MasterLevel(
      makeFakeConnection(),
      baseClass << 2, // 8 = Fairy Elf
      { knowsSkill: () => false, weaponSkills: () => [] },
    );
    master.onChange((ev) => events.push(ev));

    assert.equal(classDisplayName(baseClass << 2, baseClass, 'en'), 'Fairy Elf');
    assert.equal(classStepFromNumber(baseClass << 2), 0);
    assert.equal(master.isMaster, false);

    // LegacyQuestReward 201: 1st -> 2nd class (Muse Elf, raw class byte 10)
    const second = (baseClass << 2) | 2;
    master.setClassNumber(second);
    assert.equal(second, 10);
    assert.equal(classDisplayName(second, baseClass, 'en'), 'Muse Elf');
    assert.equal(classStepFromNumber(second), 1);
    assert.equal(master.isMaster, false);
    assert.deepEqual(events, ['stats']);

    // LegacyQuestReward 203: 2nd -> 3rd class (High Elf, raw class byte 11)
    const third = thirdClassNumber(baseClass);
    assert.equal(third, 11);
    master.setClassNumber(third);
    assert.equal(classDisplayName(third, baseClass, 'en'), 'High Elf');
    assert.equal(classStepFromNumber(third), 2);
    assert.equal(master.isMaster, true);
    assert.deepEqual(events, ['stats', 'stats']);

    // Verify all 7 classes' 3rd-class numbers match masterTreeClass switch
    assert.deepEqual(
      [0, 1, 2, 3, 4, 5, 6].map((b) => thirdClassNumber(b)),
      [3, 7, 11, 13, 17, 23, 25],
    );
  } finally {
    globalThis.fetch = prevFetch;
  }
});
