// The Muun window's Wizardry Stone exchange card: it shows cost and reward from the server's payload (English and Vietnamese),
// disables its button while an exchange waits, shows what was really received after the commit, keeps one intent through a
// retry and makes a new one for the next click (ui/muunWindow.ts).
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

class FakeElement {
  constructor(tag) { this.tag = tag; this.children = []; this.style = {}; this.attrs = {}; this.listeners = {}; this.className = ''; this.id = ''; this.disabled = false; this._text = ''; this.dataset = {}; }
  get textContent() { return this._text + this.children.map((c) => c.textContent).join(''); }
  set textContent(value) { this._text = String(value); this.children = []; }
  append(...nodes) { this.children.push(...nodes); }
  appendChild(node) { this.children.push(node); return node; }
  replaceChildren(...nodes) { this._text = ''; this.children = [...nodes]; }
  setAttribute(name, value) { this.attrs[name] = value; }
  addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); }
  click() { if (!this.disabled) for (const fn of this.listeners.click ?? []) fn({ target: this }); }
  walk(visit) { visit(this); for (const c of this.children) c.walk(visit); }
  byId(id) { let found = null; this.walk((e) => { if (e.id === id) found = e; }); return found; }
  querySelector(selector) { return selector.startsWith('#') ? this.byId(selector.slice(1)) : null; }
}
globalThis.document = { getElementById: () => null, createTreeWalker: () => ({ nextNode: () => null }), addEventListener() {}, createElement: (tag) => new FakeElement(tag), documentElement: { lang: 'en' }, head: new FakeElement('head'), body: new FakeElement('body') };
globalThis.Document = class {};
globalThis.DocumentFragment = class {};
globalThis.Text = class {};
globalThis.Node = class {};
globalThis.Element = class {};
globalThis.ShadowRoot = class {};
globalThis.MutationObserver = class { observe() {} disconnect() {} };
globalThis.window = { addEventListener() {}, innerWidth: 800, innerHeight: 600 };
globalThis.localStorage = { getItem() { return null; }, setItem() {} };

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const packets = await import(pathToFileURL(path.resolve(__dirname, '../public/js/net/packets.js')).href);
const muun = await import(pathToFileURL(path.resolve(__dirname, '../public/js/ui/muunWindow.js')).href);

const offers = [
  { index: 0, name: 'Scolpy', stones: 2, evolutionStones: 3, rewardNameEn: 'Evolution Stone', rewardNameVi: 'Đá Tiến Hóa' },
  { index: 2, name: 'Mantis', stones: 3, evolutionStones: 3, rewardNameEn: 'Evolution Stone', rewardNameVi: 'Đá Tiến Hóa' },
];
const statePacket = (extra = {}) => packets.write('ServerToClient', 'HnmoMuunState', {
  Json: JSON.stringify({ v: 1, enabled: true, active: null, bag: [], energy: 0, wizardryStones: 2, exchange: offers, ...extra }),
});

function setUp(retryAfterMs = 60000) {
  const sent = [];
  let counter = 0;
  const window = new muun.MuunWindow({
    send: (name, fields) => sent.push({ name, fields }),
    sendBytes: (bytes) => sent.push({ bytes }),
    message: () => {},
    newIntent: () => Uint8Array.from({ length: 16 }, (_, i) => (i === 0 ? ++counter : 0xa0 + i)),
    retryAfterMs,
  });
  window.open();
  sent.length = 0;
  const root = document.body.children.at(-1);
  return { window, sent, root, text: () => root.textContent, button: (index) => root.byId(`muun-exchange-${index}`) };
}

test('the card shows cost and reward from the server payload', () => {
  const { window, text } = setUp();
  window.handle(statePacket());
  assert.match(text(), /2 Wizardry Stones → Scolpy \+ 3 Evolution Stone/);
  assert.match(text(), /3 Wizardry Stones → Mantis \+ 3 Evolution Stone/);
});

test('the card is Vietnamese in Vietnamese', async () => {
  globalThis.fetch = async () => ({ ok: true, json: async () => ({ texts: {} }) });
  const i18n = await import(pathToFileURL(path.resolve(__dirname, '../public/js/i18n.js')).href);
  await i18n.setLanguage('vi');
  try {
    const { window, text } = setUp();
    window.handle(statePacket());
    assert.match(text(), /2 Đá Pháp Thuật → Scolpy \+ 3 Đá Tiến Hóa/);
    assert.equal(muun.describeReceived({ muun: 'Scolpy', stones: 2, evolutionStones: 3 }), 'Đã nhận: Scolpy + 3 Đá Tiến Hóa (tốn 2 Đá Pháp Thuật)');
  } finally {
    await i18n.setLanguage('en');
  }
});

test('a button is off without enough stones and while an exchange waits', () => {
  const { window, button } = setUp();
  window.handle(statePacket());
  assert.equal(button(0).disabled, false);
  assert.equal(button(2).disabled, true, 'Mantis costs 3, the bag has 2');
  button(0).click();
  assert.equal(window.isExchangePending(), true);
  assert.equal(button(0).disabled, true);
  assert.match(button(0).textContent, /Waiting/);
});

test('a click sends the command with its 16 byte intent after the fixed part', () => {
  const { window, sent, button } = setUp();
  window.handle(statePacket());
  button(0).click();
  assert.equal(sent.length, 1);
  const bytes = sent[0].bytes;
  assert.equal(bytes.length, 22);
  assert.equal(bytes[1], 22, 'the C1 length covers the intent');
  assert.equal(bytes[2], 0xf5);
  assert.equal(bytes[3], 0x2b);
  assert.equal(bytes[4], 8, 'the exchange action');
  assert.equal(bytes[5], 0, 'the offer number');
  assert.equal(muun.intentHex(bytes.subarray(6)), '01a1a2a3a4a5a6a7a8a9aaabacadaeaf');
});

test('the really received result shows after the commit and the button comes back', () => {
  const { window, button, text } = setUp();
  window.handle(statePacket());
  button(0).click();
  const received = { muun: 'Scolpy', stones: 2, evolutionStones: 3 };
  window.handle(statePacket({ wizardryStones: 0, event: { result: 'Exchanged', textEn: 'done', operation: '01a1a2a3a4a5a6a7a8a9aaabacadaeaf', received } }));
  assert.equal(window.isExchangePending(), false);
  assert.match(text(), /Received: Scolpy \+ 3 Evolution Stone \(cost 2 Wizardry Stones\)/);
});

test('a refusal ends the wait and shows the server text', () => {
  const { window, root, button } = setUp();
  window.handle(statePacket());
  button(0).click();
  window.handle(statePacket({ event: { result: 'NoSpace', textEn: 'Your bag needs room', operation: '01a1a2a3a4a5a6a7a8a9aaabacadaeaf' } }));
  assert.equal(window.isExchangePending(), false);
  assert.match(root.byId('muun-exchange-result').textContent, /Your bag needs room/);
});

test('a state for another intent does not end the wait', () => {
  const { window, button } = setUp();
  window.handle(statePacket());
  button(0).click();
  window.handle(statePacket({ event: { result: 'Exchanged', operation: 'ffffffffffffffffffffffffffffffff', received: { muun: 'X', stones: 2, evolutionStones: 1 } } }));
  assert.equal(window.isExchangePending(), true);
});

test('a retry repeats the same intent and the next click makes a new one', async () => {
  const { window, sent, button } = setUp(5);
  window.handle(statePacket());
  button(0).click();
  await new Promise((resolve) => setTimeout(resolve, 30));
  assert.match(button(0).textContent, /Retry/);
  button(0).click();
  assert.equal(sent.length, 2);
  assert.deepEqual([...sent[1].bytes], [...sent[0].bytes], 'the retry is the same intent');
  window.handle(statePacket({ event: { result: 'Exchanged', operation: '01a1a2a3a4a5a6a7a8a9aaabacadaeaf', received: { muun: 'Scolpy', stones: 2, evolutionStones: 3 }, replayed: true } }));
  button(0).click();
  assert.equal(sent.length, 3);
  assert.notDeepEqual([...sent[2].bytes.subarray(6)], [...sent[0].bytes.subarray(6)], 'a new click is a new intent');
});

test('a click while waiting is ignored', () => {
  const { window, sent, button } = setUp();
  window.handle(statePacket());
  button(0).click();
  window.exchange(0);
  assert.equal(sent.length, 1);
});

test('the NPC answer opens the card', () => {
  const { window, root } = setUp();
  window.close();
  assert.equal(window.isOpen(), false);
  window.handle(statePacket({ openExchange: true }));
  assert.equal(window.isOpen(), true);
  assert.ok(root.byId('muun-exchange'));
});
