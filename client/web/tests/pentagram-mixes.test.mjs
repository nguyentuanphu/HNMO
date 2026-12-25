// The pentagram mixes and the materials of a level-up and a rank-up: the cards, what is missing, and the packet.
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const pentagram = await import(pathToFileURL(path.resolve(__dirname, '../public/js/game/pentagram.js')).href);
const window = await import(pathToFileURL(path.resolve(__dirname, '../public/js/ui/pentagramWindow.js')).href);

const material = (name, have, need = 1) => ({ group: 12, number: 150, name, need, have });
const errtel = { number: 221, element: 1, options: [{ index: 0, level: 2, value: 50, name: 'Elemental Dmg +%d' }] };
const state = {
  v: 1, enabled: true, details: 2, worn: null,
  items: [{
    slot: 12, number: 221, element: 1, errtel,
    levelUp: { toLevel: 3, zen: 150000, successRate: 8000, terms: 11, materials: [material('Frame', 1), material('Bless', 2)] },
    rankUp: { toRank: 3, zen: 100000, successRate: 5000, terms: 12, materials: [material('Spirit Powder', 0, 2)] },
  }],
  mixes: [
    { mix: 3, slot: 0, zen: 100000, successRate: 5000, terms: 13, materials: [material('Mithril', 1)], results: [{ number: 221, name: 'Anger', share: 4000 }, { number: 231, name: 'Blessing', share: 3000 }, { number: 241, name: 'Integrity', share: 3000 }] },
    { mix: 7, slot: 20, zen: 100000, successRate: 5000, terms: 14, materials: [material('Harmony', 5)], results: [{ number: 144, name: 'Fragment', share: 10000 }], pentagram: { name: 'Blessed Pentagram', element: 2, hasErrtels: true } },
  ],
  costs: { levelUpZenPerLevel: 50000, rankUpZen: 1000000, extractZen: 100000, mixNpc: 0, npcName: 'Adniel' },
};
const line = (card, label) => card.lines.find((l) => l.label.startsWith(label))?.text;

test('a level-up and a rank-up name their materials, and no second Errtel', () => {
  assert.equal(pentagram.hasMixDetails(state), true);
  const level = pentagram.levelUpCard(state, state.items[0]);
  assert.equal(line(level, 'Materials'), 'Frame 1/1, Bless 2/1');
  assert.match(level.warning, /materials/);
  assert.equal(level.blocked, null);
  const rank = pentagram.rankUpCard(state, state.items[0]);
  assert.equal(line(rank, 'Second Errtel'), undefined);
  assert.match(rank.blocked, /Spirit Powder ×2/);
  assert.equal(rank.index, 0);
});

test('a mix shows its price, place, materials and the share of each result', () => {
  const card = pentagram.mixCard(state, state.mixes[0]);
  assert.equal(line(card, 'Price'), '100,000 Zen');
  assert.equal(line(card, 'Where'), 'Next to Adniel');
  assert.equal(line(card, 'A success gives'), 'Anger 40%, Blessing 30%, Integrity 30%');
  assert.match(card.warning, /LOST/);
  assert.equal(card.blocked, null);
});

test('a pentagram with Errtels is not mixed', () => {
  const card = pentagram.mixCard(state, state.mixes[1]);
  assert.match(card.title, /Blessed Pentagram \(Water\)/);
  assert.match(card.blocked, /Take all Errtels out/);
});

test('a mix sends action 8 with the slot, the number and the token; a blocked one sends nothing', () => {
  const session = new pentagram.PentagramCardSession();
  session.setState(state, false);
  const card = pentagram.mixCard(state, state.mixes[0]);
  session.show(card);
  const bytes = session.confirm(card);
  assert.deepEqual([...bytes], [0xc1, 11, 0xf5, 0x5b, 8, 0, 3, 13, 0, 0, 0]);
  assert.equal(session.confirm(card), null, 'only once');
  for (const blocked of [pentagram.mixCard(state, state.mixes[1]), pentagram.rankUpCard(state, state.items[0])]) {
    session.show(blocked);
    assert.equal(session.confirm(blocked), null, blocked.kind);
  }
});

test('a card goes when its mix is gone', () => {
  const session = new pentagram.PentagramCardSession();
  session.setState(state, false);
  const card = pentagram.mixCard(state, state.mixes[0]);
  session.show(card);
  assert.equal(session.setState({ ...state, mixes: [] }, false), true);
  assert.equal(session.confirm(card), null);
});

test('the new results have a text', () => {
  for (const result of ['MissingMaterials', 'Busy', 'ErrtelsInside']) assert.notEqual(window.pentagramResultText(result), '', result);
});

const mixWindow = await import(pathToFileURL(path.resolve(__dirname, '../public/js/ui/pentagramMixWindow.js')).href);

test('the mixing window shows the item, the materials, the price and the chance of a card', () => {
  const level = pentagram.mixViewOf(state, pentagram.levelUpCard(state, state.items[0]));
  assert.deepEqual({ ...level, materials: level.materials.length }, { zen: 150000, successRate: 8000, subject: 12, partner: 0, materials: 2 });
  const used = pentagram.mixViewOf(state, pentagram.mixCard(state, state.mixes[1]));
  assert.equal(used.subject, 20);
  assert.equal(pentagram.mixViewOf({ ...state, items: [] }, pentagram.levelUpCard(state, state.items[0])), null);
});

test('a choice of the menu has the card of the newest state, or none', () => {
  assert.equal(mixWindow.cardOf(state, { kind: 'mix', mix: 3, slot: 0 }).terms, 13);
  assert.equal(mixWindow.cardOf(state, { kind: 'levelUp', slot: 12 }).terms, 11);
  assert.equal(mixWindow.cardOf(state, { kind: 'levelUp', slot: 13 }), null);
  assert.equal(mixWindow.cardOf({ ...state, mixes: [] }, { kind: 'mix', mix: 3, slot: 0 }), null);
});

test('the menu names a pentagram by its element, so the text stays on the button', () => {
  assert.equal(mixWindow.menuLabel(state.mixes[1]), 'Break down (Water)');
  assert.equal(mixWindow.menuLabel(state.mixes[0]), 'Make an Errtel');
});

test('the elements stand from the one the wearer is weak against to the one he is strong against', () => {
  assert.deepEqual(pentagram.elementsByStrength(1), [2, 3, 1, 4, 5]);
  for (const own of [1, 2, 3, 4, 5]) {
    const order = pentagram.elementsByStrength(own);
    assert.equal(order[2], own);
    assert.equal(new Set(order).size, 5);
    assert.equal(pentagram.elementsByStrength(order[4])[0], own);
  }
  assert.deepEqual(pentagram.elementsByStrength(0), []);
});

test('the bonus against an element adds the options of all usable places', () => {
  const option = (index, value) => ({ index, level: 1, value, name: '' });
  const worn = { number: 210, element: 1, usable: 2, errtels: [
    { number: 221, element: 1, options: [option(0, 50), option(13, 7), option(63, 4)] },
    { number: 221, element: 1, options: [option(113, 2), option(163, 3)] },
    { number: 221, element: 1, options: [option(13, 90)] }, null, null] };
  assert.deepEqual(pentagram.bonusAgainst(worn, 4), { attack: 9, defense: 7 });
  assert.deepEqual(pentagram.bonusAgainst(worn, 1), { attack: 0, defense: 0 });
});

test('a set option says what it needs until it counts', () => {
  const entry = { option: 4, active: false, needs: [{ number: 221, rank: 3, level: 5 }, { number: 231, rank: 3, level: 5 }] };
  const name = (number) => `E${number}`;
  assert.equal(pentagram.setOptionText(entry, name), '5% of your defense counts as elemental defense (needs E221 rank 3 +5, E231 rank 3 +5)');
  assert.equal(pentagram.setOptionText({ ...entry, active: true }, name), '5% of your defense counts as elemental defense');
  assert.equal(pentagram.setOptionText({ ...entry, option: 99 }, name), '');
});
