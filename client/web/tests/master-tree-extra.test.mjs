// The Season 6.3 realm's extra master tree nodes (public/data/Season6/master-tree-extra.json): the rank 6-9 nodes of the
// server's Season 6.3 tree which the Season 6.3 client's MasterSkillTreeData.bmd lacks, merged into the tree the window draws.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const master = await import(pathToFileURL(path.resolve(__dirname, '../public/js/game/masterLevel.js')).href);
const extra = JSON.parse(fs.readFileSync(path.resolve(__dirname, '../public/data/Season6/master-tree-extra.json'), 'utf8')).nodes;
const s9 = JSON.parse(fs.readFileSync(path.resolve(__dirname, '../public/data/Season9/master-tree.json'), 'utf8')).nodes;
const s6Csv = fs.readFileSync(path.resolve(__dirname, '../../../docs/audit/data/client-s6/master_tree.csv'), 'utf8').trim().split(/\r?\n/).slice(1)
  .map((line) => line.split(',')).map((f) => ({ index: Number(f[2]), classCode: Number(f[3]), skill: Number(f[9]) }));
const bits = [1, 2, 4, 8, 16, 32, 64];
const perClass = (rows, key) => new Set(rows.flatMap((r) => bits.filter((b) => (r.classCode & b) !== 0).map((b) => `${b}:${r[key]}`)));

test('the extra nodes are the Season 6.3 rank 6-9 nodes the client file lacks, without the Season 9-only ones', () => {
  const s6Skills = perClass(s6Csv, 'skill');
  const s6Places = perClass(s6Csv, 'index');
  assert.equal(extra.length, 181);
  for (const node of extra) {
    assert.equal(s6Skills.has(`${node.classCode}:${node.skill}`), false, `${node.skill} is already in the client file`);
    assert.equal(s6Places.has(`${node.classCode}:${node.index}`), false, `${node.classCode}:${node.index} is a place of the client file`);
    assert.ok(![314, 321, 374, 409].includes(node.skill), `${node.skill} is a Season 9-only node`);
    assert.ok(s9.some((n) => n.classCode === node.classCode && n.skill === node.skill && n.index === node.index), `${node.skill} as in the Season 9 tree`);
  }
  // The new active nodes and masteries of ranks 6-9 are there, e.g. Blood Storm (Blade Master) and Spirit Lord (Lord Emperor).
  assert.ok(extra.some((n) => n.classCode === 1 && n.skill === 344 && n.index === 66 && n.requiredPoints === 10 && n.maxLevel === 10));
  assert.ok(extra.some((n) => n.classCode === 32 && n.skill === 539 && n.requires[0] === 538));
  // Cast Invincibility is in neither suite's tree for the Dimension Master, Duel Master and Lord Emperor.
  assert.ok(!extra.some((n) => n.skill === 314));
});

test('merging adds the new nodes, but no node twice and never on a used place', () => {
  const nodes = [{ index: 1, classCode: 1, group: 0, requiredPoints: 1, maxLevel: 20, arrow: 0, requires: [0, 0], skill: 300, defaultValue: 0 }];
  const added = master.mergeExtraNodes(nodes, [
    { index: 1, classCode: 1, group: 0, requiredPoints: 1, maxLevel: 20, requires: [0, 0], skill: 999, name: 'taken place' },
    { index: 5, classCode: 1, group: 0, requiredPoints: 1, maxLevel: 20, requires: [0, 0], skill: 300, name: 'known skill' },
    { index: 66, classCode: 1, group: 1, requiredPoints: 10, maxLevel: 10, requires: [0, 0], skill: 344, name: 'Blood Storm' },
    { index: 66, classCode: 1, group: 1, requiredPoints: 10, maxLevel: 10, requires: [0, 0], skill: 344, name: 'Blood Storm' },
  ]);
  assert.deepEqual(added.map((n) => n.skill), [344]);
  assert.deepEqual(nodes.map((n) => n.skill), [300, 344]);
  assert.equal(master.plainTooltip(344, 1, 'Blood Storm').info[1], 'Blood Storm: %0.2f');
});

test('the rank 6-9 active skills and their strengtheners show a ported effect', async () => {
  const skills = await import(pathToFileURL(path.resolve(__dirname, '../public/js/game/skills.js')).href);
  const effects = await import(pathToFileURL(path.resolve(__dirname, '../public/js/render/effects/skillEffects.js')).href);
  for (const skill of [344, 346, 495, 497, 521, 524, 425, 426, 429, 430, 433, 427, 434, 432, 461, 463, 565, 567]) {
    assert.ok(effects.isPortedSkill(skills.skillEffectOf(skill)), `${skill} shows ${skills.skillEffectOf(skill)}`);
  }
  assert.equal(skills.skillEffectOf(346), 41, 'Blood Storm Strengthener looks like Blood Storm');
  assert.equal(skills.skillEffectOf(326), 22, 'a rank 2 strengthener keeps its base skill');
});
