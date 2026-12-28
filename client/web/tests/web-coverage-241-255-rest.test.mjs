// Unit tests for remaining web coverage items in 241-255:
// - 250: client/web/src/game/combat.ts :: updateRageHits
// - 252: client/web/src/ui/seasonNineFrame.ts :: readEdges
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const load = (file) => import(pathToFileURL(path.resolve(here, '../public/js', file)).href);

const { SeasonNineFrame } = await load('ui/seasonNineFrame.js');
const { decryptModulusPayload } = await load('modulusCipher.js');
const { Combat } = await load('game/combat.js');

test('252: SeasonNineFrame readEdges parses Alarm.ozg shape fills and bounds', () => {
  const file = path.resolve(here, '../../src/bin/Data_S9/Interface/GFx/Alarm.ozg');
  const bytes = decryptModulusPayload(new Uint8Array(fs.readFileSync(file)));
  const frame = new SeasonNineFrame(bytes);
  assert.ok(frame.canvas.width > 0 && frame.canvas.height > 0);
  assert.ok(frame.shapes.size > 0);

  let nonZeroExtentFills = 0;
  for (const shape of frame.shapes.values()) {
    for (const fill of shape.fills) {
      if (fill.extent && (fill.extent.xMax > fill.extent.xMin || fill.extent.yMax > fill.extent.yMin)) {
        nonZeroExtentFills++;
      }
    }
  }
  assert.ok(nonZeroExtentFills > 0, 'readEdges should compute non-zero fill extents');
});

test('250: Combat updateRageHits sends TargetedSkill on first and second hit frames', () => {
  const sent = [];
  const target = { id: 42, kind: 'monster', dead: false, cell: { x: 105, y: 105 } };
  const hero = {
    id: 1,
    dead: false,
    cell: { x: 100, y: 100 },
    time: 3,
    clock: 1,
    oneShot: { action: 100, keysPerSecond: 10 },
    model: { skeleton: { actions: { 100: { numKeys: 20 } } } },
    keysPerSecond: () => 10,
    faceTo: () => undefined,
  };
  const online = {
    hero,
    characters: new Map([[42, target]]),
    sendInstantMove: () => true,
  };
  const combat = new Combat(
    { send: (dir, name, fields) => sent.push({ dir, name, fields }), onPacket: () => undefined },
    online,
    {},
    () => ({ flags: new Uint8Array(256 * 256) }),
    {},
  );
  combat.sendInstantMove = () => true;
  combat.rageHits = {
    skill: 263,
    target,
    action: 100,
    shown: 100,
    frames: [2, 5],
    state: 0,
    effectDone: false,
    lastClock: 1,
    footFrame: 0,
  };

  combat.update(0.016); // frame=3 >= first(2) -> sends 1 packet, state=1
  assert.equal(sent.length, 1);
  assert.equal(sent[0].name, 'TargetedSkill');
  assert.equal(sent[0].fields.SkillId, 263);
  assert.equal(sent[0].fields.TargetId, 42);

  hero.time = 6; // frame=6 >= second(5) -> sends 2nd packet, state=2
  combat.update(0.016);
  assert.equal(sent.length, 2);

  hero.dead = true;
  combat.update(0.016);
  assert.equal(combat.rageHits, null);
});
