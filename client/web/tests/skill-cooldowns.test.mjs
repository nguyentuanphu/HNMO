import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const { SkillCooldowns, parseServerCooldownsPacket } = await import(
  pathToFileURL(path.resolve(__dirname, '../public/js/game/skills.js')).href
);
const { Combat } = await import(
  pathToFileURL(path.resolve(__dirname, '../public/js/game/combat.js')).href
);

function buildF562Packet(payload) {
  const json = JSON.stringify(payload);
  const enc = new TextEncoder().encode(json);
  const len = 5 + enc.length + 1;
  const bytes = new Uint8Array(len);
  bytes[0] = 0xc2;
  bytes[1] = (len >> 8) & 0xff;
  bytes[2] = len & 0xff;
  bytes[3] = 0xf5;
  bytes[4] = 0x62;
  bytes.set(enc, 5);
  bytes[len - 1] = 0;
  return bytes;
}

test('W01 & W07: delayed skill cools down and shrinks fraction while zero-delay skills never lock', () => {
  const cd = new SkillCooldowns();
  cd.setScope('s9:0', 'acct1', 'Hero');

  assert.equal(cd.tryStart(17, 0, 1000), true);
  assert.equal(cd.tryStart(17, 0, 1000), true);

  assert.equal(cd.tryStart(62, 10_000, 1000), true);
  assert.equal(cd.tryStart(62, 10_000, 2000), false);
  assert.equal(cd.remaining(62, 4000), 7000);
  assert.equal(cd.fraction(62, 4000), 0.7);
  assert.equal(cd.remaining(62, 11_000), 0);
  assert.equal(cd.fraction(62, 11_000), 0);
  assert.equal(cd.tryStart(62, 10_000, 11_000), true);
});

test('W02-W04: cooldowns isolate strictly across character, account, and Realm switches', () => {
  const cd = new SkillCooldowns();
  cd.setScope('s9:0', 'acct1', 'CharA');
  assert.equal(cd.tryStart(62, 10_000, 1000), true);

  // W02: another character on same account/Realm
  cd.setScope('s9:0', 'acct1', 'CharB');
  assert.equal(cd.remaining(62, 2000), 0);
  assert.equal(cd.tryStart(62, 10_000, 2000), true);

  // W03: another account on same Realm with identical char name
  cd.setScope('s9:0', 'acct2', 'CharA');
  assert.equal(cd.remaining(62, 2000), 0);

  // W04: another Realm with identical account & char name
  cd.setScope('s6:0', 'acct1', 'CharA');
  assert.equal(cd.remaining(62, 2000), 0);

  // Returning to original (Realm, account, character) preserves original timer
  cd.setScope('s9:0', 'acct1', 'CharA');
  assert.equal(cd.remaining(62, 3000), 8000);
});

test('W05: master/strengthener variants share cooldown with their canonical base skill', () => {
  const cd = new SkillCooldowns();
  cd.setScope('s9:0', 'acct1', 'Hero');

  assert.equal(cd.tryStart(512, 10_000, 1000), true); // Earthshake Strengthener -> base 62
  assert.equal(cd.remaining(62, 2000), 9000);
  assert.equal(cd.remaining(516, 2000), 9000); // Earthshake Mastery -> base 62
  assert.equal(cd.tryStart(62, 10_000, 2000), false);
});

test('W06: Combat.cast rejected cast starts no cooldown', () => {
  const cd = new SkillCooldowns();
  cd.setScope('s9:0', 'acct1', 'RejectTester');
  const combat = new Combat(
    { onPacket: () => () => {} },
    { hero: { id: 1, dead: false, cell: { x: 100, y: 100 } }, world: { flags: new Uint16Array(256 * 256) } },
    { items: new Map() },
    1,
    {},
  );
  combat.skills = {
    current: () => 62,
    requirementsMet: () => false,
    canCast: () => true,
  };
  assert.equal(combat.cast({ id: 2, dead: false, cell: { x: 101, y: 101 } }, { x: 101, y: 101 }, 62), false);
  assert.equal(cd.remaining(62, 1000), 0);
});

test('W08 & W09: C2 F5 62 packet parses safely and applyServerSnapshot restores fraction + clears stale state', () => {
  const bytes = buildF562Packet({ c: [[62, 6000, 10000], [521, 30000, 60000]] });
  const parsed = parseServerCooldownsPacket(bytes);
  assert.deepEqual(parsed, [
    { skill: 62, remainingMs: 6000, totalMs: 10000 },
    { skill: 521, remainingMs: 30000, totalMs: 60000 },
  ]);

  assert.equal(parseServerCooldownsPacket(new Uint8Array([0xc2, 0x00, 0x06, 0xf5, 0x01, 0])), null);

  const cd = new SkillCooldowns();
  cd.setScope('s9:0', 'acct1', 'Hero');
  cd.tryStart(461, 10_000, 500);
  cd.applyServerSnapshot(parsed, 1000);
  assert.equal(cd.remaining(512, 1000), 6000);
  assert.equal(cd.fraction(512, 1000), 0.6);
  assert.equal(cd.fraction(524, 1000), 0.5);
  assert.equal(cd.remaining(461, 1000), 0); // cleared by snapshot
});
