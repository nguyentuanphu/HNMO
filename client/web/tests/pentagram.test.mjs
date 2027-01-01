// Season 9 pentagram: the tooltip lines of pentagrams and errtels, the option texts, the element colours, the result
// texts, and finding an item's slot for its tooltip.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const pentagram = await import(pathToFileURL(path.resolve(__dirname, '../public/js/game/pentagram.js')).href);
const i18n = await import(pathToFileURL(path.resolve(__dirname, '../public/js/i18n.js')).href);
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

// ---- the F5 5B sender (7 bytes for 1-4, 11 bytes only for 5-8) and the card lifecycle ----
const u32 = (bytes, at) => new DataView(bytes.buffer, bytes.byteOffset).getUint32(at, true);

test('the actions 1 to 4 send exactly 7 bytes with their own header length', () => {
  for (const action of [1, 2, 3, 4]) {
    const bytes = pentagram.encodePentagramCommand(action, 20, 2);
    assert.equal(bytes.length, 7, `action ${action}`);
    assert.deepEqual([...bytes], [0xc1, 7, 0xf5, 0x5b, action, 20, 2]);
  }
});

test('the actions 5 to 8 send exactly 11 bytes with the token as a little-endian uint32', () => {
  for (const action of [5, 6, 7, 8]) {
    const bytes = pentagram.encodePentagramCommand(action, 12, 3, 0xdeadbeef);
    assert.equal(bytes.length, 11);
    assert.equal(bytes[1], 11);
    assert.deepEqual([...bytes.slice(4, 7)], [action, 12, 3]);
    assert.equal(u32(bytes, 7), 0xdeadbeef);
    assert.deepEqual([...bytes.slice(7, 11)], [0xef, 0xbe, 0xad, 0xde]);
  }
});

test('no packet for a bad action, a bad byte, or a missing or invalid token', () => {
  assert.equal(pentagram.encodePentagramCommand(0, 0, 0), null);
  assert.equal(pentagram.encodePentagramCommand(9, 0, 0, 1), null);
  assert.equal(pentagram.encodePentagramCommand(2, 256, 0), null);
  assert.equal(pentagram.encodePentagramCommand(2, 0, -1), null);
  assert.equal(pentagram.encodePentagramCommand(5, 0, 0), null, 'a mix without a token');
  assert.equal(pentagram.encodePentagramCommand(6, 0, 0, -1), null);
  assert.equal(pentagram.encodePentagramCommand(6, 0, 0, 2 ** 32), null);
  assert.equal(pentagram.encodePentagramCommand(7, 0, 0, 1.5), null);
  assert.equal(pentagram.encodePentagramCommand(7, 0, 0, Number.NaN), null);
  assert.notEqual(pentagram.encodePentagramCommand(7, 0, 0, 0), null, 'token 0 is a valid uint32');
});

test('a mix is sent only for the card on screen that still matches the state', () => {
  const session = new pentagram.PentagramCardSession();
  session.setState(detailed, false);
  const item = detailed.items[0];
  const card = pentagram.levelUpCard(detailed, item);
  session.show(card);
  assert.equal(session.card, card);
  assert.equal(session.confirm({ ...card }), null, 'another object is not the card shown');
  assert.equal(session.card, null, 'a refused confirmation drops the card');
  session.show(card);
  const bytes = session.confirm(card);
  assert.equal(bytes.length, 11);
  assert.deepEqual([...bytes.slice(4, 7)], [6, 12, 0]);
  assert.equal(u32(bytes, 7), 111);
  assert.equal(session.card, null);
  assert.equal(session.confirm(card), null, 'it can only be confirmed once');
});

test('a rank-up and an extraction send their own action and slots', () => {
  const session = new pentagram.PentagramCardSession();
  session.setState(detailed, false);
  const rank = pentagram.rankUpCard(detailed, detailed.items[0]);
  session.show(rank);
  const r = session.confirm(rank);
  assert.deepEqual([...r.slice(4, 7)], [7, 12, rank.index]);
  const extract = pentagram.extractCard(detailed, 0);
  session.show(extract);
  const e = session.confirm(extract);
  assert.deepEqual([...e.slice(4, 7)], [5, 0, 0]);
  assert.equal(e.length, 11);
});

test('the card is dropped when the state changes its terms, answers an action, or the server has no details', () => {
  const session = new pentagram.PentagramCardSession();
  session.setState(detailed, false);
  const card = pentagram.levelUpCard(detailed, detailed.items[0]);
  session.show(card);
  assert.equal(session.setState(detailed, false), false, 'the same terms keep it');
  assert.equal(session.card, card);
  const changed = { ...detailed, items: [{ ...detailed.items[0], levelUp: { ...detailed.items[0].levelUp, terms: 999 } }, detailed.items[1]] };
  assert.equal(session.setState(changed, false), true, 'new terms drop it and say so');
  assert.equal(session.card, null);
  session.setState(detailed, false);
  session.show(card);
  assert.equal(session.setState({ ...detailed, result: 'Ok' }, true), false, 'an answer ends it without the stale message');
  assert.equal(session.card, null);
  session.setState(detailed, false);
  session.show(card);
  session.setState({ ...detailed, details: undefined }, false);
  assert.equal(session.card, null, 'a server without details cannot confirm');
  assert.equal(session.confirm(card), null);
});

test('close, disconnect and a restored page drop the card; a card cannot be shown without details', () => {
  const session = new pentagram.PentagramCardSession();
  session.setState(detailed, false);
  const card = pentagram.levelUpCard(detailed, detailed.items[0]);
  session.show(card);
  session.clear();
  assert.equal(session.confirm(card), null);
  session.show(card);
  session.reset();
  assert.equal(session.card, null);
  assert.equal(session.confirm(card), null, 'no state after a reset');
  session.show(card);
  assert.equal(session.card, null, 'no card without a state');
  session.setState({ ...detailed, details: 0 }, false);
  session.show(card);
  assert.equal(session.card, null);
});

test('an NPC opens the mixing window with its state, a plain state opens nothing', async () => {
  const packets = await import(pathToFileURL(path.resolve(__dirname, '../public/js/net/packets.js')).href);
  const saved = { window: globalThis.window, document: globalThis.document };
  const element = () => ({
    hidden: false, dataset: {}, style: {}, classList: { add() {}, remove() {}, toggle() {} }, listeners: {},
    append() {}, appendChild() {}, prepend() {}, replaceChildren() {}, setAttribute() {}, querySelector: () => null, querySelectorAll: () => [],
    addEventListener(name, call) { this.listeners[name] = call; },
  });
  globalThis.document = { ...element(), body: element(), head: element(), documentElement: element(), getElementById: () => null, createElement: element, createTextNode: () => element() };
  globalThis.window = { ...element(), location: { search: '' } };
  try {
    const itemWindows = { picked: null, bag: {}, dock() {}, closeAll() {} };
    const pane = new window.PentagramWindow({ inventory: { onChange() {} }, itemWindows, sendBytes() {}, message() {}, elementalHit() {} });
    let opened = 0;
    pane.mixes.open = async () => { opened++; };
    const send = (state) => pane.handle(packets.write('ServerToClient', 'HnmoPentagramState', { Json: JSON.stringify({ v: 1, enabled: true, worn: null, items: [], ...state }) }));
    send({ open: false });
    assert.equal(opened, 0, 'a plain state opens nothing');
    send({ open: true });
    assert.equal(opened, 1);
    assert.equal(pane.isOpen(), false, 'the window of the worn pentagram stays closed');
  } finally {
    Object.assign(globalThis, saved);
  }
});

test('every option of the server has a Vietnamese name, which keeps the value and the kind of fight', async () => {
  const catalog = readFileSync(path.resolve(__dirname, '../../../server/src/GameLogic/PlugIns/SeasonNineSystems/SeasonNineSystemsCatalog.cs'), 'utf8');
  const list = catalog.slice(catalog.indexOf('ErrtelOptions { get; } ='), catalog.indexOf('ErrtelExtractionRates { get; } ='));
  const names = [...new Set([...list.matchAll(/"([^"]+)"/g)].map((match) => match[1]))];
  assert.ok(names.length > 40);
  const saved = { document: globalThis.document, fetch: globalThis.fetch, MutationObserver: globalThis.MutationObserver };
  globalThis.document = { body: null, documentElement: { lang: 'en' }, querySelectorAll: () => [], addEventListener() {} };
  globalThis.MutationObserver = class { observe() {} };
  for (const name of ['Text', 'Element', 'DocumentFragment', 'Document']) globalThis[name] ??= class {};
  globalThis.fetch = async () => ({ ok: true, json: async () => ({ texts: {} }) });
  try {
    await i18n.setLanguage('vi');
    for (const name of names) {
      const text = pentagram.optionText({ index: 0, level: 3, value: 7, name });
      assert.notEqual(text, `${name.replace('%d', '7').replace('%%', '%')} (+3)`, name);
      assert.equal(text.includes('7%'), name.includes('%%'), name);
      assert.equal(text.includes('(PvP)'), name.includes('(in PvP)'), name);
      assert.equal(text.includes('(đánh quái)'), name.includes('(in Raids)'), name);
    }
  } finally {
    await i18n.setLanguage('en');
    Object.assign(globalThis, saved);
  }
});

test('row 44: renderElements renders worn element strengths/bonuses and empty-pentagram message in EN and VI', async () => {
  const saved = { document: globalThis.document, window: globalThis.window, fetch: globalThis.fetch, MutationObserver: globalThis.MutationObserver, HTMLElement: globalThis.HTMLElement };
  const texts = [];
  class FakeElement {
    constructor() {
      this.style = { setProperty() {} };
      this.classList = { add() {}, remove() {}, toggle() {} };
      this.dataset = {};
      this.children = [];
      this.listeners = {};
    }
    setAttribute() {}
    append(...nodes) { this.children.push(...nodes); }
    appendChild(node) { this.children.push(node); return node; }
    replaceChildren(...nodes) { this.children = [...nodes]; }
    remove() {}
    addEventListener(name, call) { this.listeners[name] = call; }
    set textContent(v) { if (v) texts.push(String(v)); }
    get textContent() { return ''; }
  }
  const element = () => new FakeElement();
  globalThis.HTMLElement = FakeElement;
  globalThis.document = { ...element(), body: element(), head: element(), documentElement: { ...element(), lang: 'en' }, getElementById: () => null, createElement: element, createTextNode: () => element(), querySelectorAll: () => [], addEventListener() {} };
  globalThis.window = { location: { search: '' }, innerWidth: 1280, innerHeight: 800, addEventListener() {} };
  globalThis.MutationObserver = class { observe() {} };
  globalThis.fetch = async () => ({ ok: true, json: async () => ({ texts: {} }) });
  try {
    const itemWindows = { picked: null, bag: {}, tooltip: { hide() {} }, dock() {}, closeAll() {} };
    const pane = new window.PentagramWindow({ inventory: { onChange() {} }, itemWindows, sendBytes() {}, message() {}, elementalHit() {} });
    pane.tab = 'elements';
    await i18n.setLanguage('en');
    pane.host = element();
    texts.length = 0;
    pane.renderElements({ v: 1, enabled: true, worn: null, items: [] });
    assert.ok(texts.includes('No pentagram is worn.'));

    pane.host = null;
    await i18n.setLanguage('vi');
    pane.host = element();
    texts.length = 0;
    pane.renderElements({ v: 1, enabled: true, worn: null, items: [] });
    assert.ok(texts.includes('Chưa đeo ngũ hành.'));

    pane.host = null;
    await i18n.setLanguage('en');
    pane.host = element();
    texts.length = 0;
    pane.renderElements({ v: 1, enabled: true, worn: { number: 210, element: 1, usable: 1, errtels: [errtel] }, items: [] });
    assert.ok(texts.includes('Weak against'));
    assert.ok(texts.includes('Your own'));
    assert.ok(texts.includes('Strong against'));
    assert.ok(texts.some((t) => /^\+\d+%$/.test(t)));

    pane.host = null;
    await i18n.setLanguage('vi');
    pane.host = element();
    texts.length = 0;
    pane.renderElements({ v: 1, enabled: true, worn: { number: 210, element: 1, usable: 1, errtels: [errtel] }, items: [] });
    assert.ok(texts.includes('Yếu trước'));
    assert.ok(texts.includes('Của bạn'));
    assert.ok(texts.includes('Mạnh trước'));
  } finally {
    await i18n.setLanguage('en');
    Object.assign(globalThis, saved);
  }
});
