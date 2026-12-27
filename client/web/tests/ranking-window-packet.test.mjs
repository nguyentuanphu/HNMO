import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const js = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../public/js');
const load = (file) => import(pathToFileURL(path.join(js, file)).href);

const { write } = await load('net/packets.js');
const { RankingWindow, formatPlayTime, localizeRankingClassName } = await load('ui/rankingWindow.js');
const { setLanguage, currentLanguage } = await load('i18n.js');

function makeMockDom() {
  const prevDoc = globalThis.document;
  const prevWin = globalThis.window;
  const prevFetch = globalThis.fetch;
  const prevText = globalThis.Text;
  const prevElement = globalThis.Element;
  const prevDocument = globalThis.Document;
  const prevDocFrag = globalThis.DocumentFragment;
  const prevNodeFilter = globalThis.NodeFilter;
  const prevObserver = globalThis.MutationObserver;

  class MockText {}
  class MockElement {}
  class MockDocument {}
  class MockDocumentFragment {}
  globalThis.Text = MockText;
  globalThis.Element = MockElement;
  globalThis.Document = MockDocument;
  globalThis.DocumentFragment = MockDocumentFragment;
  globalThis.NodeFilter = { SHOW_TEXT: 4, SHOW_ELEMENT: 1 };
  globalThis.MutationObserver = class { observe() {} disconnect() {} };
  globalThis.fetch = async (url) => {
    if (String(url).includes('/data/lang/')) return new Response(JSON.stringify({ texts: {} }), { status: 200 });
    return new Response('', { status: 404 });
  };

  const makeEl = (tag = 'div') => {
    const el = {
      tagName: tag.toUpperCase(),
      id: '',
      className: '',
      hidden: false,
      disabled: false,
      type: '',
      title: '',
      textContent: '',
      _innerHTML: '',
      get innerHTML() { return this._innerHTML; },
      set innerHTML(v) { this._innerHTML = String(v); if (v === '') this.children = []; },
      style: { cssText: '' },
      dataset: {},
      children: [],
      listeners: {},
      tBodies: [{ rows: [], insertRow() { const row = makeEl('tr'); this.rows.push(row); return row; } }],
      append(...nodes) { this.children.push(...nodes); },
      appendChild(node) { this.children.push(node); return node; },
      createTHead() { const head = makeEl('thead'); const tr = makeEl('tr'); tr.cells = []; tr.insertCell = () => { const c = makeEl('td'); tr.cells.push(c); tr.children.push(c); return c; }; head.rows = [tr]; head.children.push(tr); this.tHead = head; this.children.push(head); return head; },
      createTBody() { const bodyEl = makeEl('tbody'); bodyEl.rows = []; bodyEl.insertRow = () => { const r = makeEl('tr'); r.cells = []; r.insertCell = () => { const c = makeEl('td'); r.cells.push(c); r.children.push(c); return c; }; bodyEl.rows.push(r); bodyEl.children.push(r); return r; }; this.tBodies = [bodyEl]; this.children.push(bodyEl); return bodyEl; },
      insertRow() { const row = makeEl('tr'); row.cells = []; row.insertCell = () => { const c = makeEl('td'); row.cells.push(c); row.children.push(c); return c; }; this.children.push(row); return row; },
      insertCell() { const cell = makeEl('td'); this.children.push(cell); return cell; },
      setAttribute() {},
      addEventListener(ev, fn) { (this.listeners[ev] ||= []).push(fn); },
      removeEventListener() {},
      querySelector() { return null; },
      querySelectorAll() { return []; },
    };
    return el;
  };

  globalThis.window = { addEventListener() {}, removeEventListener() {}, dispatchEvent() { return true; } };
  const head = makeEl('head');
  Object.defineProperty(head, 'isConnected', { get: () => false });
  globalThis.document = {
    body: makeEl('body'),
    head,
    documentElement: makeEl('html'),
    getElementById: () => null,
    querySelectorAll: () => [],
    createElement: (tag) => makeEl(tag),
    createTreeWalker: () => ({ nextNode: () => null }),
  };

  return () => {
    globalThis.document = prevDoc;
    globalThis.window = prevWin;
    globalThis.fetch = prevFetch;
    globalThis.Text = prevText;
    globalThis.Element = prevElement;
    globalThis.Document = prevDocument;
    globalThis.DocumentFragment = prevDocFrag;
    globalThis.NodeFilter = prevNodeFilter;
    globalThis.MutationObserver = prevObserver;
  };
}

function collectText(node, out = []) {
  if (!node) return out;
  if (node.textContent) out.push(node.textContent);
  for (const child of node.children ?? []) collectText(child, out);
  return out;
}

function findButtons(node, out = []) {
  if (!node) return out;
  if (node.tagName === 'BUTTON') out.push(node);
  for (const child of node.children ?? []) findButtons(child, out);
  return out;
}

test('RankingWindow.handle reads C2 F5 47 header at offsets 3 and 4', () => {
  const restore = makeMockDom();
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
    restore();
  }
});

test('RankingWindow renders byClass, defeated, and playTime tabs across EN/VI and Classic mode', async () => {
  const restore = makeMockDom();
  const prevLang = currentLanguage();
  try {
    await setLanguage('en');
    const win = new RankingWindow(() => {});
    win.open();
    const payload = {
      enableRankings: true,
      enableBulkAddStats: false,
      showByClass: true,
      showDefeated: true,
      showPlayTime: true,
      showOnline: true,
      showGuilds: true,
      showEvents: true,
      topCount: 10,
      updatedAtUtc: '2026-12-25T01:02:03Z',
      myRank: { name: 'RankHero', rank: 1, level: 400, masterLevel: 50, resets: 2, levelUpPoints: 0, defeatedPlayers: 4, playMinutes: 185 },
      characters: [{ rank: 1, name: 'RankHero', className: 'Blade Knight', level: 400, masterLevel: 50, resets: 2, online: true }],
      byClass: [
        { className: 'Dark Knight', entries: [{ rank: 1, name: 'RankHero', className: 'Blade Knight', level: 400, masterLevel: 50, resets: 2, online: true }] },
        { className: 'Dark Wizard', entries: [{ rank: 1, name: 'WizTop', className: 'Soul Master', level: 350, masterLevel: 0, resets: 1, online: false }] },
      ],
      defeated: [{ rank: 1, name: 'RankHero', className: 'Blade Knight', level: 400, masterLevel: 50, resets: 2, defeatedPlayers: 4, online: true }],
      playTime: [{ rank: 1, name: 'RankHero', className: 'Blade Knight', level: 400, masterLevel: 50, resets: 2, playMinutes: 185, online: true }],
      online: [],
      guilds: [],
      events: [],
    };
    win.handle(write('ServerToClient', 'HnmoRankingState', { Json: JSON.stringify(payload) }));

    assert.equal(formatPlayTime(45), '45m');
    assert.equal(formatPlayTime(185), '3h 5m');
    assert.equal(formatPlayTime(1500), '1d 1h');
    assert.equal(localizeRankingClassName('Dark Knight'), 'Dark Knight');

    // Switch to By Class tab.
    findButtons(win.panel.body).find((b) => b.textContent === 'By Class').listeners.click[0]();
    let texts = collectText(win.panel.body);
    assert.ok(texts.includes('Dark Knight'));
    assert.ok(texts.includes('Dark Wizard'));
    assert.ok(texts.includes('Master Lv'));

    // Classic mode hides Master Lv column on By Class tab.
    win.setClassicMode(true);
    texts = collectText(win.panel.body);
    assert.ok(!texts.includes('Master Lv'));

    // Switch to Defeated tab in Vietnamese and verify translation + omission of +ML on Classic.
    await setLanguage('vi');
    findButtons(win.panel.body).find((b) => b.textContent === 'Hạ Người Chơi').listeners.click[0]();
    texts = collectText(win.panel.body);
    assert.equal(localizeRankingClassName('Dark Knight'), 'Chiến Binh');
    assert.equal(formatPlayTime(185), '3g 5p');
    assert.ok(texts.includes('4'));
    assert.ok(texts.includes('400'));
    assert.ok(!texts.some((t) => t.includes('+50')));

    // Switch to Play Time tab in non-Classic.
    win.setClassicMode(false);
    findButtons(win.panel.body).find((b) => b.textContent === 'Thời Gian Chơi').listeners.click[0]();
    texts = collectText(win.panel.body);
    assert.ok(texts.includes('3g 5p'));
    assert.ok(texts.includes('400 (+50)'));

    // Hidden tabs fall back cleanly to Characters.
    win.handle(write('ServerToClient', 'HnmoRankingState', {
      Json: JSON.stringify({ ...payload, showByClass: false, showDefeated: false, showPlayTime: false }),
    }));
    assert.equal(findButtons(win.panel.body).some((b) => b.textContent === 'Thời Gian Chơi'), false);
  } finally {
    await setLanguage(prevLang);
    restore();
  }
});
