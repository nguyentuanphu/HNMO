import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const js = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../public/js');
const load = (file) => import(pathToFileURL(path.join(js, file)).href);

const { write } = await load('net/packets.js');
const { RankingWindow } = await load('ui/rankingWindow.js');

test('RankingWindow.handle reads C2 F5 47 header at offsets 3 and 4', () => {
  const prevDoc = globalThis.document;
  const prevWin = globalThis.window;

  const makeEl = (tag = 'div') => ({
    tagName: tag.toUpperCase(),
    id: '',
    className: '',
    hidden: false,
    disabled: false,
    type: '',
    title: '',
    textContent: '',
    innerHTML: '',
    style: { cssText: '' },
    dataset: {},
    children: [],
    tBodies: [{ rows: [], insertRow() { const row = makeEl('tr'); this.rows.push(row); return row; } }],
    append(...nodes) { this.children.push(...nodes); },
    appendChild(node) { this.children.push(node); return node; },
    createTHead() { const el = makeEl('thead'); this.children.push(el); return el; },
    createTBody() { const el = makeEl('tbody'); this.tBodies = [el]; this.children.push(el); return el; },
    insertRow() { const row = makeEl('tr'); this.children.push(row); return row; },
    insertCell() { const cell = makeEl('td'); this.children.push(cell); return cell; },
    setAttribute() {},
    addEventListener() {},
    removeEventListener() {},
    querySelector() { return null; },
    querySelectorAll() { return []; },
  });

  globalThis.window = { addEventListener() {}, removeEventListener() {}, dispatchEvent() { return true; } };
  globalThis.document = {
    body: makeEl('body'),
    head: makeEl('head'),
    getElementById: () => null,
    querySelectorAll: () => [],
    createElement: (tag) => makeEl(tag),
  };

  try {
    const win = new RankingWindow(() => {});
    const payload = {
      enableRankings: true,
      enableBulkAddStats: false,
      showOnline: true,
      showGuilds: true,
      showEvents: true,
      topCount: 10,
      updatedAtUtc: '2026-12-21T07:00:00Z',
      myRank: { name: 'Hero', rank: 1, level: 400, masterLevel: 50, resets: 10, levelUpPoints: 0 },
      characters: [{ rank: 1, name: 'Hero', className: 'DK', level: 400, masterLevel: 50, resets: 10, online: true }],
      online: [],
      guilds: [],
      events: [],
    };

    const packet = write('ServerToClient', 'HnmoRankingState', { Json: JSON.stringify(payload) });
    assert.equal(packet[0], 0xc2);
    assert.equal(packet[3], 0xf5);
    assert.equal(packet[4], 0x47);

    // Wrong C2 offsets (0xF5 at index 2, 0x47 at index 3) must be ignored.
    const wrongOffsets = new Uint8Array([0xc2, 0x00, 0xf5, 0x47, 0x00, 0x7b, 0x7d, 0x00]);
    win.handle(wrongOffsets);
    assert.equal(win.state, null);

    // Short packet must be ignored.
    win.handle(new Uint8Array([0xc2, 0x00, 0x04, 0xf5]));
    assert.equal(win.state, null);

    // Valid C2 F5 47 packet must be parsed.
    win.handle(packet);
    assert.equal(win.state?.myRank?.name, 'Hero');
    assert.equal(win.state?.characters?.length, 1);
  } finally {
    globalThis.document = prevDoc;
    globalThis.window = prevWin;
  }
});
