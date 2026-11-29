// Season 9 pentagram: the tooltip lines of pentagrams and errtels, the option texts, the element colours, the result
// texts, and finding an item's slot for its tooltip.
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const pentagram = await import(pathToFileURL(path.resolve(__dirname, '../public/js/game/pentagram.js')).href);
const window = await import(pathToFileURL(path.resolve(__dirname, '../public/js/ui/pentagramWindow.js')).href);

const errtel = { number: 221, element: 1, options: [{ index: 0, level: 3, value: 51, name: 'Elemental Dmg +%d' }] };

test('an option text puts the value in and shows the level', () => {
  assert.equal(pentagram.optionText({ index: 10, level: 2, value: 7, name: '+%d%% Attack Against Fire Element' }), '+7% Attack Against Fire Element (+2)');
  assert.equal(pentagram.optionText(errtel.options[0]), 'Elemental Dmg +51 (+3)');
});

test('pentagrams and errtels are recognised, other items not', () => {
  assert.equal(pentagram.isPentagramItem(12, 200), true);
  assert.equal(pentagram.isPentagramItem(12, 214), true);
  assert.equal(pentagram.isPentagramItem(12, 231), true);
  assert.equal(pentagram.isPentagramItem(12, 215), false);
  assert.equal(pentagram.isPentagramItem(14, 221), false);
});

test('a pentagram tooltip shows its element and each usable slot', () => {
  const lines = pentagram.pentagramTooltipTexts({ slot: 20, number: 210, element: 2, usable: 3, errtels: [errtel, null, null, null, null] });
  assert.deepEqual(lines.map((l) => l.text), ['Element: Water', 'Slot 1: Elemental Dmg +51 (+3)', 'Slot 2: empty', 'Slot 3: empty']);
});

test('an errtel tooltip shows its element and its options by rank', () => {
  const lines = pentagram.pentagramTooltipTexts({ slot: 30, number: 221, element: 1, errtel });
  assert.deepEqual(lines.map((l) => l.text), ['Element: Fire', 'Rank 1: Elemental Dmg +51 (+3)']);
});

test('an item finds its tooltip lines through its inventory slot, only once the state is on', () => {
  const item = { group: 12, number: 221 };
  pentagram.bindPentagramInventory(new Map([[30, item]]));
  assert.deepEqual(pentagram.pentagramTooltipFor(item), []);
  pentagram.setPentagramState({ v: 1, enabled: true, worn: null, items: [{ slot: 30, number: 221, element: 1, errtel }] });
  assert.equal(pentagram.pentagramTooltipFor(item).length, 2);
  assert.deepEqual(pentagram.pentagramTooltipFor({ group: 12, number: 221 }), [], 'another object of the same kind is not in the bag');
});

test('each element has its own damage colour, none is white', () => {
  const colors = [1, 2, 3, 4, 5].map((e) => pentagram.elementColor(e).join(','));
  assert.equal(new Set(colors).size, 5);
  assert.deepEqual(pentagram.elementColor(0), [1, 1, 1]);
});

test('every server result has a text, an unknown one none', () => {
  for (const result of ['Ok', 'Disabled', 'InvalidItem', 'Occupied', 'Empty', 'ElementMismatch', 'BagFull', 'SaveFailed', 'WrongPlace', 'NotEnoughZen', 'MaximumReached', 'Failed', 'Broken']) {
    assert.notEqual(window.pentagramResultText(result), '', result);
  }

  assert.equal(window.pentagramResultText('Whatever'), '');
  assert.equal(window.pentagramResultText(null), '');
});

const terms = (zen, successRate, token) => ({ zen, successRate, terms: token });
const wornFire = { number: 210, element: 1, usable: 3, errtels: [{ number: 221, element: 1, options: [{ index: 0, level: 8, value: 50, name: 'Elemental Dmg +%d' }] }, null, null, null, null], extract: [{ slot: 0, ...terms(100000, 9000, 777) }] };
const anger8 = { number: 221, element: 1, options: [{ index: 0, level: 8, value: 50, name: 'Elemental Dmg +%d' }] };
const detailed = {
  v: 1, enabled: true, details: 1, worn: wornFire,
  items: [
    { slot: 12, number: 221, element: 1, errtel: anger8, levelUp: { toLevel: 9, ...terms(450000, 5000, 111) }, rankUp: { toRank: 2, partnerSlot: 20, partnerOptions: [{ index: 0, level: 1 }], ...terms(1000000, 6000, 222) } },
    { slot: 20, number: 221, element: 1, errtel: { ...anger8, options: [{ ...anger8.options[0], level: 1 }] }, levelUp: { toLevel: 2, ...terms(100000, 9000, 333) }, rankUp: null },
  ],
  costs: { levelUpZenPerLevel: 100000, rankUpZen: 1000000, extractZen: 100000, mixNpc: 0 },
};
const oldServer = { v: 1, enabled: true, worn: { ...wornFire, extract: undefined }, items: detailed.items.map(({ levelUp, rankUp, ...rest }) => rest) };

test('the level-up card shows price, rate, place, materials, result and warning', () => {
  const card = pentagram.levelUpCard(detailed, detailed.items[0]);
  const text = JSON.stringify(card.lines);
  assert.match(text, /450,000 Zen/);
  assert.match(text, /50%/);
  assert.match(text, /safe zone/);
  assert.match(text, /Materials/);
  assert.match(text, /\+9/);
  assert.ok(card.warning);
  assert.deepEqual([card.slot, card.index, card.terms], [12, 0, 111]);
});

test('the rank-up card names the slot and options of the Errtel that is used up', () => {
  const card = pentagram.rankUpCard(detailed, detailed.items[0]);
  const used = card.lines.find((l) => l.label === 'Second Errtel used up');
  assert.match(used.text, /row 2, column 1/);
  assert.match(used.text, /\(\+1\)/);
  assert.match(card.lines.find((l) => l.label === 'Price').text, /1,000,000 Zen/);
  assert.match(card.lines.find((l) => l.label === 'Success rate').text, /60%/);
  assert.match(card.warning, /LOST/);
  assert.deepEqual([card.slot, card.index, card.terms], [12, 20, 222]);
  assert.equal(pentagram.rankUpCard(detailed, detailed.items[1]), null, 'no partner, no card');
});

test('the extraction card says the Errtel can break', () => {
  const card = pentagram.extractCard({ ...detailed, costs: { ...detailed.costs, mixNpc: 543 } }, 0);
  assert.match(card.lines.find((l) => l.label === 'Where').text, /543/);
  assert.match(card.lines.find((l) => l.label === 'Success rate').text, /90%/);
  assert.match(card.warning, /10%.*BREAKS/);
  assert.deepEqual([card.slot, card.index, card.terms], [0, 0, 777]);
  assert.equal(pentagram.extractCard(detailed, 1), null, 'an empty slot has no card');
});

test('an old server has no details: no cards, and the window says so', () => {
  assert.equal(pentagram.hasMixDetails(oldServer), false);
  assert.equal(pentagram.hasMixDetails(detailed), true);
  assert.equal(pentagram.hasMixDetails(null), false);
  assert.equal(pentagram.levelUpCard(oldServer, oldServer.items[0]), null);
  assert.equal(pentagram.rankUpCard(oldServer, oldServer.items[0]), null);
  assert.equal(pentagram.extractCard(oldServer, 0), null);
});

test('rates and Zen read well', () => {
  assert.equal(pentagram.rateText(5000), '50%');
  assert.equal(pentagram.rateText(3350), '33.5%');
  assert.equal(pentagram.zenText(1000000), '1,000,000 Zen');
});

test('the terms-changed result has a text', () => {
  assert.notEqual(window.pentagramResultText('TermsChanged'), '');
});
