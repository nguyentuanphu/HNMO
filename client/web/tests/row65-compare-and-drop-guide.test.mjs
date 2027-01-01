import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

function installTestEnv() {
  const prevDoc = globalThis.document;
  const prevWin = globalThis.window;
  const prevSetTimeout = globalThis.setTimeout;
  const prevClearTimeout = globalThis.clearTimeout;
  class FakeEl {
    constructor(tag, connected = false) {
      this.tagName = tag.toUpperCase();
      this.children = [];
      this.parentElement = null;
      this.className = '';
      this.style = { cssText: '' };
      this._text = '';
      this.value = '';
      this.placeholder = '';
      this.type = '';
      this._rootConnected = connected;
    }
    get textContent() {
      return this.children.length ? this.children.map((c) => c.textContent).join(' ') : this._text;
    }
    set textContent(v) { this._text = String(v ?? ''); }
    get isConnected() { return this._rootConnected || Boolean(this.parentElement?.isConnected); }
    append(...nodes) { for (const n of nodes) this.appendChild(n); }
    appendChild(n) { n.parentElement = this; this.children.push(n); return n; }
    replaceChildren(...nodes) { this.children = []; this.append(...nodes); }
    remove() { if (this.parentElement) this.parentElement.children = this.parentElement.children.filter((c) => c !== this); this.parentElement = null; }
    addEventListener() {}
  }
  const body = new FakeEl('body', true);
  const timers = new Set();
  const trackedSetTimeout = (fn, ms) => {
    const id = prevSetTimeout(() => { timers.delete(id); fn(); }, ms);
    timers.add(id);
    return id;
  };
  const trackedClearTimeout = (id) => { timers.delete(id); prevClearTimeout(id); };
  globalThis.document = {
    body,
    head: new FakeEl('head', true),
    createElement: (tag) => new FakeEl(tag),
  };
  globalThis.setTimeout = trackedSetTimeout;
  globalThis.clearTimeout = trackedClearTimeout;
  globalThis.window = { setTimeout: trackedSetTimeout, clearTimeout: trackedClearTimeout };
  return {
    restore() {
      for (const id of timers) prevClearTimeout(id);
      timers.clear();
      globalThis.document = prevDoc;
      globalThis.window = prevWin;
      globalThis.setTimeout = prevSetTimeout;
      globalThis.clearTimeout = prevClearTimeout;
    },
  };
}

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '../../..');
const js = (file) => import(pathToFileURL(path.resolve(__dirname, '../public/js', file)).href);
const originalFetch = globalThis.fetch;

function dataFile(relative) {
  const parts = relative.replace(/^\/data\//, '').split('/').filter(Boolean);
  let cur = path.resolve(repoRoot, 'client/src/bin/Data');
  for (const part of parts) {
    const match = fs.existsSync(cur) && fs.readdirSync(cur).find((e) => e.toLowerCase() === part.toLowerCase());
    if (!match) return null;
    cur = path.join(cur, match);
  }
  return cur;
}

test('buildItemComparisonTooltipLines compares equipable gear, excludes server-dependent stats, and explains equip blocks', async () => {
  globalThis.fetch = async (url) => {
    const file = dataFile(decodeURIComponent(String(url)));
    return file ? new Response(fs.readFileSync(file)) : new Response(null, { status: 404 });
  };
  try {
    const { loadItemCatalog } = await js('game/items.js');
    const { loadTooltipData } = await js('game/itemTooltip.js');
    const { Inventory, Storage } = await js('game/inventory.js');
    const { buildItemComparisonTooltipLines } = await js('ui/itemCompareTooltip.js');
    await Promise.all([loadItemCatalog(), loadTooltipData()]);

    const inv = new Inventory({ onPacket: () => () => {}, send() {} });
    // Equipped Dark Knight Kris (Group 0, Number 0, +0) in slot 0.
    const kris = { group: 0, number: 0, level: 0, durability: 20, excellent: 0, ancient: 0, optionLevel: 0, luck: false, skill: false, width: 1, height: 2, harmony: null, socketCount: 0, sockets: [] };
    // Better Short Sword (Group 0, Number 1, +7) in bag slot 12.
    const shortSword = { group: 0, number: 1, level: 7, durability: 22, excellent: 0, ancient: 0, optionLevel: 0, luck: false, skill: false, width: 1, height: 3, harmony: null, socketCount: 0, sockets: [] };
    inv.items.set(0, kris);
    inv.items.set(12, shortSword);

    const dkReady = { classIndex: 1, classLevel: 1, level: 100, strength: 300, agility: 200, vitality: 100, energy: 50, leadership: 0 };
    const lines = buildItemComparisonTooltipLines(shortSword, Storage.INVENTORY, 12, inv, dkReady, 'en');
    assert.ok(lines.some((l) => l.text.startsWith('vs ')), 'expected vs <equipped> header');
    assert.ok(lines.some((l) => l.color === 'green' && /\+\d+/.test(l.text)), 'expected positive delta line');
    assert.equal(lines.some((l) => /HP|MP|Mana|Máu/i.test(l.text)), false, 'must omit server-dependent HP/MP lines');

    // Already worn item at slot 0 produces no comparison lines.
    assert.deepEqual(buildItemComparisonTooltipLines(kris, Storage.INVENTORY, 0, inv, dkReady, 'en'), []);

    // Wrong class (Dark Wizard trying to wear Knight-only gear or low stats) explains why instead of showing deltas.
    const lowDk = { classIndex: 1, classLevel: 1, level: 1, strength: 10, agility: 10, vitality: 10, energy: 10, leadership: 0 };
    const blocked = buildItemComparisonTooltipLines(shortSword, Storage.INVENTORY, 12, inv, lowDk, 'vi');
    assert.ok(blocked.some((l) => l.color === 'red' && l.text.startsWith('Không thể mặc:')));
    assert.equal(blocked.some((l) => l.color === 'green'), false);
  } finally {
    globalThis.fetch = originalFetch;
  }
});

test('DropGuideWindow stays hidden when disabled, matches current realm, and filters live active drops', async () => {
  const env = installTestEnv();
  try {
    const { DropGuideWindow, matchRealmServerId } = await js('ui/dropGuideWindow.js');

    // Disabled by host -> stays closed and isEnabled === false.
    const disabledWin = new DropGuideWindow({
      parent: document.body,
      fetcher: async () => ({ enabled: false }),
    });
    assert.equal(await disabledWin.checkEnabled(), false);
    assert.equal(disabledWin.isEnabled, false);
    assert.equal(await disabledWin.openForItem(0, 1), false);
    assert.equal(disabledWin.isOpen, false);
    disabledWin.dispose();

    // Enabled by host -> matches realm server and renders .hnmo-panel with live entries.
    assert.equal(
      matchRealmServerId([{ id: 1, name: 'Season 6' }, { id: 2, name: 'Classic 0.97d' }], 'Classic'),
      2,
    );
    const enabledWin = new DropGuideWindow({
      parent: document.body,
      realmLabel: () => 'Classic',
      fetcher: async () => ({
        enabled: true,
        serverId: 2,
        servers: [{ id: 1, name: 'Season 6' }, { id: 2, name: 'Classic 0.97d' }],
        guide: {
          item: {
            number: 1,
            name: { en: 'Short Sword', vi: 'Kiếm Ngắn' },
            sources: [
              { map: { en: 'Lorencia', vi: 'Lorencia' }, monster: { en: 'Spider', vi: 'Nhện' }, level: 2, monsterPool: true, mapPool: false },
            ],
            worldPools: [],
            foundInBoxes: [],
          },
        },
      }),
    });
    assert.equal(await enabledWin.checkEnabled(), true);
    assert.equal(await enabledWin.openForItem(0, 1), true);
    assert.equal(enabledWin.isOpen, true);
    assert.equal(enabledWin.panel.className, 'hnmo-panel');
    assert.match(enabledWin.panel.textContent ?? '', /Lorencia/);
    assert.match(enabledWin.panel.textContent ?? '', /Spider|Nhện/);
    enabledWin.dispose();
  } finally {
    env.restore();
  }
});
