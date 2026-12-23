// The experience after a reset without going back to the character selection: the server only sends the new level,
// so the client starts at the experience of that level, like the server does.
import test from 'node:test';
import assert from 'node:assert/strict';

const { CharacterStats, experienceForLevel } = await import(new URL('../public/js/game/stats.js', import.meta.url).href);

function levelUpdate(level) {
  const bytes = new Uint8Array(32);
  bytes.set([0xc1, 32, 0xf3, 0x05, level & 0xff, level >> 8]);
  return bytes;
}

function makeStats(level, experience) {
  return new CharacterStats({ onPacket: () => () => {} }, level, {
    CurrentExperience: experience, ExperienceForNextLevel: experienceForLevel(level + 1),
  });
}

test('a reset to a lower level starts at the experience of that level', () => {
  for (const level of [1, 10]) {
    const stats = makeStats(400, experienceForLevel(400) + 1234);
    stats.handle(levelUpdate(level));
    assert.equal(stats.level, level);
    assert.equal(stats.experience, experienceForLevel(level));
    assert.equal(stats.nextExperience, experienceForLevel(level + 1));
  }
  assert.equal(experienceForLevel(1), 0);
  assert.equal(experienceForLevel(10), 14580);
});

test('a level up and an update of the same level keep the collected experience', () => {
  const experience = experienceForLevel(11) + 5;
  const stats = makeStats(10, experience);
  stats.handle(levelUpdate(11));
  assert.equal(stats.experience, experience);
  stats.handle(levelUpdate(11));
  assert.equal(stats.experience, experience);
});
