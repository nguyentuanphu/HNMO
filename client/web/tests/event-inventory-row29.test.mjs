import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const js = (file) => import(pathToFileURL(path.resolve(__dirname, '../public/js', file)).href);

function makeF581(payload) {
  const json = new TextEncoder().encode(JSON.stringify(payload));
  const buf = new Uint8Array(5 + json.length);
  buf[0] = 0xc2;
  buf[1] = (buf.length >> 8) & 0xff;
  buf[2] = buf.length & 0xff;
  buf[3] = 0xf5;
  buf[4] = 0x81;
  buf.set(json, 5);
  return buf;
}

function decodeF580(bytes) {
  assert.equal(bytes[0], 0xc2);
  assert.equal(bytes[3], 0xf5);
  assert.equal(bytes[4], 0x80);
  return JSON.parse(new TextDecoder().decode(bytes.subarray(5)));
}

function installDom() {
  const prevDoc = globalThis.document;
  const prevWin = globalThis.window;
  class FakeEl {
    constructor(tag) {
      this.tagName = tag.toUpperCase();
      this.children = [];
      this.parentElement = null;
      this.className = '';
      this.style = {};
      this.dataset = {};
      this.attrs = {};
      this.listeners = {};
      this.hidden = false;
      this.disabled = false;
      this._text = '';
      this.id = '';
    }
    get textContent() { return this._text; }
    set textContent(v) { this._text = String(v ?? ''); if (!this._text) this.children = []; }
    setAttribute(k, v) { this.attrs[k] = String(v); }
    getAttribute(k) { return this.attrs[k] ?? null; }
    append(...nodes) { for (const n of nodes) { n.parentElement = this; this.children.push(n); } }
    appendChild(n) { this.append(n); return n; }
    prepend(n) { n.parentElement = this; this.children.unshift(n); }
    remove() {
      if (this.parentElement) this.parentElement.children = this.parentElement.children.filter((c) => c !== this);
      this.parentElement = null;
    }
    addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); }
    dispatch(type, ev = {}) {
      ev.stopPropagation ??= () => {};
      for (const fn of this.listeners[type] ?? []) fn(ev);
    }
    queryAll(pred, out = []) {
      if (pred(this)) out.push(this);
      for (const c of this.children) c.queryAll(pred, out);
      return out;
    }
  }
  const body = new FakeEl('body');
  const head = new FakeEl('head');
  globalThis.document = {
    body,
    head,
    getElementById: (id) => head.queryAll((e) => e.id === id)[0] ?? body.queryAll((e) => e.id === id)[0] ?? null,
    createElement: (tag) => new FakeEl(tag),
  };
  globalThis.window = {
    innerWidth: 1280,
    innerHeight: 720,
    addEventListener: () => {},
    removeEventListener: () => {},
  };
  return {
    body,
    restore() {
      globalThis.document = prevDoc;
      globalThis.window = prevWin;
    },
  };
}

test('Row 29: EventInventoryPanel handles 32 slots, deposit, withdraw, full bag, and closing mid-flow against F5 80/81', async (t) => {
  const dom = installDom();
  try {
    const { EventInventoryPanel } = await js('ui/eventInventory.js');
    const sent = [];
    let picked = { storage: 0, slot: 14 };
    let cleared = 0;

    const panel = new EventInventoryPanel({
      language: () => 'en',
      send: (bytes) => sent.push(decodeF580(bytes)),
      getPickedItem: () => picked,
      clearPickedItem: () => { cleared += 1; picked = null; },
      inventoryStorageId: 0,
    });

    const root = dom.body.children.find((e) => e.className.includes('hnmo-ei-panel'));
    assert.ok(root);

    // Show -> sends list, 32 slots rendered
    panel.show();
    assert.deepEqual(sent.shift(), { action: 'list' });
    panel.handlePacket(makeF581({ enabled: true, capacity: 32, status: 'List', entries: [] }));
    const slots = root.queryAll((e) => e.className.includes('hnmo-ei-slot'));
    assert.equal(slots.length, 32);

    // Deposit into slot 3 + in-flight guard blocks duplicate deposit before F5 81
    slots[3].dispatch('pointerup');
    assert.equal(cleared, 1);
    assert.deepEqual(sent.shift(), { action: 'deposit', mainBagSlot: 14, slot: 3 });
    picked = { storage: 0, slot: 15 };
    slots[4].dispatch('pointerup');
    assert.equal(sent.length, 0, 'in-flight guard blocks second deposit before F5 81');

    // F5 81 confirms deposit -> clears pending, renders entry at slot 3
    panel.handlePacket(makeF581({
      enabled: true,
      capacity: 32,
      status: 'Deposited',
      messageEn: 'Moved item to Event Inventory.',
      entries: [{ entryId: 'e-1', slot: 3, group: 14, number: 13, itemName: 'Jewel of Bless', level: 0, durability: 1, source: 'bag' }],
    }));

    // Select & withdraw + close in the middle
    const slotsAfterDeposit = root.queryAll((e) => e.className.includes('hnmo-ei-slot'));
    picked = null;
    slotsAfterDeposit[3].dispatch('click');
    const detail = root.queryAll((e) => e.className.includes('hnmo-ei-detail'))[0];
    assert.equal(detail.hidden, false);

    const withdrawBtn = detail.queryAll((e) => e.tagName === 'BUTTON')[0];
    withdrawBtn.dispatch('click');
    assert.equal(withdrawBtn.disabled, true);
    withdrawBtn.dispatch('click');
    assert.deepEqual(sent, [{ action: 'withdraw', entryId: 'e-1' }], 'duplicate withdraw blocked while pending');
    sent.length = 0;

    // Close mid-flight -> clears selected/detail, F5 81 still updates state
    panel.hide();
    assert.equal(panel.isOpen, false);
    assert.equal(detail.hidden, true);
    panel.handlePacket(makeF581({
      enabled: true,
      capacity: 32,
      status: 'Withdrawn',
      messageEn: 'Moved item to your bag.',
      entries: [],
    }));
    assert.equal(withdrawBtn.disabled, false);

    // Full bag (32/32): deposit blocked client-side without clearing picked item
    const fullEntries = Array.from({ length: 32 }, (_, i) => ({
      entryId: `full-${i}`, slot: i, group: 14, number: 13, itemName: 'Jewel of Bless', level: 0, durability: 1, source: 'bag',
    }));
    panel.show();
    sent.length = 0;
    panel.handlePacket(makeF581({ enabled: true, capacity: 32, status: 'List', entries: fullEntries }));
    picked = { storage: 0, slot: 20 };
    const fullSlots = root.queryAll((e) => e.className.includes('hnmo-ei-slot'));
    assert.equal(fullSlots.length, 32);
    fullSlots[0].dispatch('click');
    assert.equal(sent.length, 0, 'full 32/32 bag does not send F5 80 deposit');
    assert.deepEqual(picked, { storage: 0, slot: 20 }, 'picked item is preserved when bag is full');
    const msgEl = root.queryAll((e) => e.className.includes('hnmo-ei-msg'))[0];
    assert.ok(msgEl.className.includes('hnmo-err'));
    assert.match(msgEl.textContent, /32\/32/);

    // Server error F5 81 ("bagFull") also marks msgEl as error
    panel.handlePacket(makeF581({
      enabled: true,
      capacity: 32,
      status: 'bagFull',
      messageEn: 'Not enough space in your main bag.',
      entries: fullEntries,
    }));
    assert.ok(msgEl.className.includes('hnmo-err'));
    assert.equal(msgEl.textContent, 'Not enough space in your main bag.');

    // A request without an answer: the buttons work again, and the list is asked for once more.
    t.mock.timers.enable({ apis: ['setTimeout'] });
    panel.handlePacket(makeF581({ enabled: true, capacity: 32, status: 'List', entries: [fullEntries[0]] }));
    sent.length = 0;
    panel.depositFromMainBag(20);
    panel.depositFromMainBag(21);
    assert.deepEqual(sent.map((packet) => packet.action), ['deposit']);
    t.mock.timers.tick(6000);
    assert.deepEqual(sent.map((packet) => packet.action), ['deposit', 'list']);
    panel.depositFromMainBag(21);
    assert.equal(sent.length, 3);

    panel.dispose();
  } finally {
    dom.restore();
  }
});
