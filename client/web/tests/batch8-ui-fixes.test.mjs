import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, '..');

function makeClassList() {
  const classes = new Set();
  return {
    add(...names) { for (const n of names) for (const part of String(n).split(/\s+/).filter(Boolean)) classes.add(part); },
    remove(...names) { for (const n of names) classes.delete(n); },
    contains(name) { return classes.has(name); },
    toggle(name, force) {
      const next = force === undefined ? !classes.has(name) : Boolean(force);
      if (next) classes.add(name);
      else classes.delete(name);
      return next;
    },
    get value() { return [...classes].join(' '); },
  };
}

function makeFakeDom({ innerWidth = 1280, innerHeight = 720 } = {}) {
  const windowListeners = new Map();
  const makeNode = (tag) => {
    const classList = makeClassList();
    let clsStr = '';
    const node = {
      tagName: String(tag).toUpperCase(),
      id: '',
      type: '',
      title: '',
      hidden: false,
      disabled: false,
      isConnected: String(tag).toLowerCase() !== 'style',
      textContent: '',
      style: {},
      dataset: {},
      attributes: new Map(),
      children: [],
      listeners: new Map(),
      shadowRoot: null,
      offsetWidth: 78,
      offsetHeight: 150,
      rect: { left: 0, top: 0, right: 0, bottom: 0, width: 0, height: 0 },
      get className() { return clsStr; },
      set className(v) {
        clsStr = String(v);
        classList.value.split(/\s+/).filter(Boolean).forEach((c) => classList.remove(c));
        classList.add(clsStr);
      },
      classList,
      setAttribute(k, v) { this.attributes.set(k, String(v)); },
      getAttribute(k) { return this.attributes.get(k) ?? null; },
      removeAttribute(k) { this.attributes.delete(k); },
      append(...nodes) {
        for (const n of nodes) {
          if (typeof n === 'object' && n !== null) this.children.push(n);
        }
      },
      appendChild(n) { this.children.push(n); return n; },
      replaceChildren(...nodes) { this.children = []; this.append(...nodes); },
      remove() { this.isConnected = false; },
      addEventListener(t, fn) {
        const list = this.listeners.get(t) ?? [];
        list.push(fn);
        this.listeners.set(t, list);
      },
      removeEventListener(t, fn) {
        const list = this.listeners.get(t);
        if (list) this.listeners.set(t, list.filter((x) => x !== fn));
      },
      dispatchEvent(ev) {
        for (const fn of this.listeners.get(ev.type) ?? []) fn(ev);
      },
      getBoundingClientRect() { return this.rect; },
      querySelector(sel) {
        return this.querySelectorAll(sel)[0] ?? null;
      },
      querySelectorAll(sel) {
        const results = [];
        const parts = String(sel).split(',').map((s) => s.trim()).filter(Boolean);
        const matchesSimple = (el, s) => {
          let rest = s;
          const notHidden = rest.includes(':not([hidden])');
          rest = rest.replace(/:not\(\[hidden\]\)/g, '');
          if (notHidden && el.hidden) return false;
          if (rest.startsWith('#')) return el.id === rest.slice(1);
          if (rest.startsWith('.')) return el.classList.contains(rest.slice(1));
          if (rest.startsWith('button[data-kind="')) {
            const k = rest.slice('button[data-kind="'.length, -2);
            return el.tagName === 'BUTTON' && el.dataset?.kind === k;
          }
          return false;
        };
        const visit = (cur, ancestors) => {
          for (const ch of cur.children ?? []) {
            if (parts.some((p) => {
              const tokens = p.split(/\s+/).filter(Boolean);
              if (tokens.length === 1) return matchesSimple(ch, tokens[0]);
              if (tokens.length === 2) return matchesSimple(ch, tokens[1]) && ancestors.some((a) => matchesSimple(a, tokens[0]));
              return false;
            })) {
              results.push(ch);
            }
            visit(ch, [...ancestors, ch]);
          }
        };
        visit(this, [this]);
        return results;
      },
    };
    return node;
  };

  const body = makeNode('body');
  const head = makeNode('head');
  const doc = {
    body,
    head,
    documentElement: { lang: 'en', style: { setProperty() {} } },
    createElement: (tag) => makeNode(tag),
    getElementById(id) { return body.querySelector(`#${id}`); },
    querySelector(sel) { return body.querySelector(sel) ?? head.querySelector(sel); },
    querySelectorAll(sel) { return [...head.querySelectorAll(sel), ...body.querySelectorAll(sel)]; },
    addEventListener(t, fn) { docListeners(t).push(fn); },
    removeEventListener() {},
  };
  const docListenerMap = new Map();
  const docListeners = (t) => {
    let list = docListenerMap.get(t);
    if (!list) { list = []; docListenerMap.set(t, list); }
    return list;
  };
  const win = {
    innerWidth,
    innerHeight,
    addEventListener(t, fn) {
      const list = windowListeners.get(t) ?? [];
      list.push(fn);
      windowListeners.set(t, list);
    },
    removeEventListener(t, fn) {
      const list = windowListeners.get(t);
      if (list) windowListeners.set(t, list.filter((x) => x !== fn));
    },
    dispatchKey(key) {
      const ev = { key, preventDefault() {}, stopPropagation() {} };
      for (const fn of windowListeners.get('keydown') ?? []) fn(ev);
    },
    matchMedia: () => ({ matches: false }),
  };
  return { doc, win, makeNode };
}

function c2Packet(subCode, payload) {
  const bytes = Buffer.from(JSON.stringify(payload), 'utf8');
  const total = 5 + bytes.length + 1;
  const out = new Uint8Array(total);
  out[0] = 0xc2;
  out[1] = (total >> 8) & 0xff;
  out[2] = total & 0xff;
  out[3] = 0xf5;
  out[4] = subCode;
  out.set(bytes, 5);
  return out;
}

test('ItemStacks & VaultPages use authentic game-art panels/tabs/buttons (and drop plain index.html styles) + support S9', async () => {
  const indexHtml = fs.readFileSync(path.join(webRoot, 'public/index.html'), 'utf8');
  assert.doesNotMatch(indexHtml, /\.hnmo-stacks-panel\s*\{/, 'index.html must not keep plain custom CSS box for .hnmo-stacks-panel');
  assert.doesNotMatch(indexHtml, /\.hnmo-vault-pages\s*\{/, 'index.html must not keep plain custom CSS box for .hnmo-vault-pages');

  const { doc, win } = makeFakeDom();
  const prevDoc = globalThis.document;
  const prevWin = globalThis.window;
  const prevRaf = globalThis.requestAnimationFrame;
  const prevLs = globalThis.localStorage;
  globalThis.document = doc;
  globalThis.window = win;
  globalThis.requestAnimationFrame = () => 0;
  globalThis.localStorage = { getItem() { return null; }, setItem() {} };

  const { setSeason } = await import(pathToFileURL(path.join(webRoot, 'public/js/dataRoot.js')).href);
  const { ItemStacks } = await import(pathToFileURL(path.join(webRoot, 'public/js/ui/itemStacks.js')).href);
  const { VaultPages } = await import(pathToFileURL(path.join(webRoot, 'public/js/ui/vaultPages.js')).href);

  try {
    setSeason('s6');
    const stacks = new ItemStacks({ send() {}, message() {} });
    assert.ok(stacks.button.classList.contains('hnmo-btn'), 'Stacks button must use shared .hnmo-btn game art');
    assert.ok(stacks.button.classList.contains('hnmo-stacks-button'));

    stacks.handle(c2Packet(0x51, {
      enabled: true,
      coinType: 0,
      balance: 1000,
      kinds: [
        { key: 'potions', name: 'Potions', limit: 20, price: 0, unlocked: true, free: true, items: [] },
        { key: 'jewels', name: 'Jewels', limit: 20, price: 500, unlocked: false, free: false, items: [] },
      ],
    }));

    const pages = new VaultPages({
      extra: stacks.button,
      send() {},
      message() {},
      anchor: () => ({ left: 323, top: 0, right: 642, bottom: 720, width: 319, height: 720 }),
    });
    pages.show();
    pages.handle(c2Packet(0x4f, { enabled: true, unlocked: 2, active: 0, max: 5, coinType: 0, price: 200, balance: 1000 }));

    assert.ok(pages.bar.classList.contains('hnmo-vault-pages'));
    assert.equal(pages.bar.classList.contains('hnmo-s9'), false);
    const tab0 = pages.bar.children.find((c) => c.dataset?.page === '0');
    const buyBtn = pages.bar.children.find((c) => c.classList.contains('hnmo-vault-page-buy'));
    assert.ok(tab0.classList.contains('hnmo-tab'), 'Vault page button must use .hnmo-tab game art');
    assert.ok(tab0.classList.contains('active'));
    assert.equal(tab0.getAttribute('aria-pressed'), 'true');
    assert.ok(buyBtn.classList.contains('hnmo-btn'), 'Vault + buy button must use .hnmo-btn game art');

    // Open stacks modal in S6, then switch to S9 and reopen.
    stacks.togglePanel();
    assert.ok(stacks.panel.classList.contains('hnmo-panel'));
    assert.ok(stacks.panel.classList.contains('hnmo-stacks-panel'));
    assert.equal(doc.body.getAttribute('data-panel-open'), 'true');
    const unlockBtn = stacks.panel.querySelector('button[data-kind="jewels"]');
    assert.ok(unlockBtn?.classList.contains('hnmo-btn'), 'Unlock button must use .hnmo-btn');
    const closeBtn = doc.body.querySelector('.hnmo-stacks-close');
    assert.ok(closeBtn?.classList.contains('hnmo-panel-close'), 'Close button must reuse .hnmo-panel-close');

    // Escape closes ItemStacks modal cleanly.
    win.dispatchKey('Escape');
    assert.equal(stacks.isPanelOpen, false);
    assert.equal(doc.body.getAttribute('data-panel-open'), null);

    setSeason('s9');
    pages.render();
    assert.equal(pages.bar.classList.contains('hnmo-s9'), true, 'VaultPages must toggle hnmo-s9 in Season 9');
    stacks.togglePanel();
    await Promise.resolve();
    const backdrop = doc.body.querySelector('.hnmo-panel-backdrop');
    assert.ok(backdrop?.classList.contains('hnmo-s9'), 'ItemStacks backdrop must toggle hnmo-s9 in Season 9');
    stacks.hidePanel();
  } finally {
    setSeason('s6');
    for (const s of doc.head.children) s.remove();
    globalThis.document = prevDoc;
    globalThis.window = prevWin;
    globalThis.requestAnimationFrame = prevRaf;
    globalThis.localStorage = prevLs;
  }
});

test('computeVaultPagesPosition prevents overlap with Storage and touch HUD across Desktop, Landscape & Portrait phone', async () => {
  const { computeVaultPagesPosition } = await import(pathToFileURL(path.join(webRoot, 'public/js/ui/vaultPages.js')).href);

  // Desktop 1280x720 with Storage + Inventory + Character: Storage at [323..642].
  const desktop = computeVaultPagesPosition({
    anchorRect: { left: 323, top: 0, right: 642, bottom: 720, width: 319, height: 720 },
    viewport: { width: 1280, height: 720 },
    verticalSize: { width: 78, height: 150 },
    horizontalSize: { width: 220, height: 38 },
    touchHud: false,
  });
  assert.equal(desktop.layout, 'side');
  assert.ok(desktop.left + 78 <= 323, 'Desktop VaultPages must sit strictly left of Storage without overlap');

  // Landscape phone 844x390 with touch HUD: stays left of Storage and below 50px touchBar.
  const landscape = computeVaultPagesPosition({
    anchorRect: { left: 326, top: 0, right: 500, bottom: 390, width: 174, height: 390 },
    viewport: { width: 844, height: 390 },
    verticalSize: { width: 78, height: 170 },
    horizontalSize: { width: 220, height: 48 },
    touchHud: true,
  });
  assert.equal(landscape.layout, 'side');
  assert.ok(landscape.left + 78 <= 326);
  assert.ok(landscape.top >= 56, 'Landscape VaultPages must clear top touchBar');

  // Portrait phone 390x844 where Storage reaches left=16: switches horizontally above Storage.
  const portrait = computeVaultPagesPosition({
    anchorRect: { left: 16, top: 210, right: 200, bottom: 630, width: 184, height: 420 },
    viewport: { width: 390, height: 844 },
    verticalSize: { width: 78, height: 170 },
    horizontalSize: { width: 240, height: 48 },
    touchHud: true,
  });
  assert.equal(portrait.layout, 'above');
  assert.ok(portrait.top + 48 <= 210, 'Portrait VaultPages must sit strictly above Storage');
  assert.ok(portrait.left >= 6 && portrait.left + 240 <= 384);
});

test('AddStatsWindow resolves #panel inside .rml-character_info shadowRoot and avoids Inventory & Character header overlaps', async () => {
  const { doc, win, makeNode } = makeFakeDom({ innerWidth: 1280, innerHeight: 720 });
  const prevDoc = globalThis.document;
  const prevWin = globalThis.window;
  const prevRaf = globalThis.requestAnimationFrame;
  globalThis.document = doc;
  globalThis.window = win;
  globalThis.requestAnimationFrame = () => 0;

  // Mock Character host with 0x0 outer box (as rml.ts sets :host width:0 height:0) and inner Shadow DOM #panel.
  const charHost = makeNode('div');
  charHost.className = 'rml-document rml-character_info';
  charHost.rect = { left: 0, top: 0, right: 0, bottom: 0, width: 0, height: 0 };
  const charPanel = makeNode('div');
  charPanel.id = 'panel';
  charPanel.rect = { left: 961, top: 0, right: 1280, bottom: 720, width: 319, height: 720 };
  const shadow = makeNode('div');
  shadow.append(charPanel);
  charHost.shadowRoot = shadow;

  // Neighbor Inventory host + Shadow DOM #panel at [642..961, 0..720].
  const invHost = makeNode('div');
  invHost.className = 'rml-document rml-my_inventory';
  invHost.rect = { left: 0, top: 0, right: 0, bottom: 0, width: 0, height: 0 };
  const invPanel = makeNode('div');
  invPanel.id = 'panel';
  invPanel.rect = { left: 642, top: 0, right: 961, bottom: 720, width: 319, height: 720 };
  const invShadow = makeNode('div');
  invShadow.append(invPanel);
  invHost.shadowRoot = invShadow;

  doc.body.append(invHost, charHost);

  const { AddStatsWindow, computeAddStatsDockPosition } = await import(pathToFileURL(path.join(webRoot, 'public/js/ui/addStatsWindow.js')).href);
  const { findRmlPanel } = await import(pathToFileURL(path.join(webRoot, 'public/js/ui/rml.js')).href);

  try {
    assert.equal(findRmlPanel('.rml-character_info'), charPanel, 'findRmlPanel must cross shadowRoot to inner #panel');

    const stats = {
      levelUpPoints: 150, strength: 20, agility: 20, vitality: 20, energy: 20, leadership: 0,
      onChange() { return () => {}; },
    };
    const addStats = new AddStatsWindow(stats, 0, () => {}, () => {});
    addStats.setCharacterWindowOpen(true);

    const dockBtn = doc.body.children.find((c) => c.id === 'hnmo-add-stats-dock-btn');
    assert.ok(dockBtn);
    const leftPx = Number.parseFloat(dockBtn.style.left);
    const topPx = Number.parseFloat(dockBtn.style.top);
    assert.equal(dockBtn.style.right, 'auto');
    assert.ok(leftPx >= 961, `dockBtn left (${leftPx}) must stay clear of Inventory [642..961]`);
    assert.ok(topPx >= 80, `dockBtn top (${topPx}) must stay below Character header [0..79] when rect.top === 0`);

    // S9 framed Character (rect.top = 42 at 1280x720) docks AddStats attached inside Character instead of floating above top header border.
    const s9Pos = computeAddStatsDockPosition({
      panelRect: { left: 950, top: 42, right: 1280, bottom: 682, width: 330, height: 640 },
      viewport: { width: 1280, height: 720 },
      buttonSize: { width: 120, height: 28 },
      neighborRects: [{ left: 620, top: 42, right: 950, bottom: 682, width: 330, height: 640 }],
    });
    assert.ok(s9Pos.insidePanel, 'S9 Character with Inventory neighbor must dock AddStats inside Character instead of floating above header');
    assert.ok(s9Pos.top >= 42);
    assert.ok(s9Pos.left >= 950);

    // Character alone at 1280x720 keeps dockBtn inside the panel, below the header.
    const alonePos = computeAddStatsDockPosition({
      panelRect: { left: 961, top: 0, right: 1280, bottom: 720, width: 319, height: 720 },
      viewport: { width: 1280, height: 720 },
      buttonSize: { width: 120, height: 28 },
      neighborRects: [],
    });
    assert.ok(alonePos.insidePanel, 'Character alone must dock AddStats inside the panel');
    assert.ok(alonePos.left >= 961 && alonePos.left + 120 <= 1280, `alonePos left (${alonePos.left}) must stay inside Character [961..1280]`);
    assert.ok(alonePos.top >= 48, `alonePos top (${alonePos.top}) must stay below the header`);

    // Phone landscape Character alone also keeps dockBtn inside the panel, below the header.
    const alonePhone = computeAddStatsDockPosition({
      panelRect: { left: 672, top: 0, right: 844, bottom: 390, width: 172, height: 390 },
      viewport: { width: 844, height: 390 },
      buttonSize: { width: 120, height: 28 },
      neighborRects: [],
    });
    assert.ok(alonePhone.insidePanel, 'Phone Character alone must dock AddStats inside the panel');
    assert.ok(alonePhone.left >= 672 && alonePhone.left + 90 <= 844, `alonePhone left (${alonePhone.left}) must stay inside Character [672..844]`);
    assert.ok(alonePhone.top >= 48, `alonePhone top (${alonePhone.top}) must stay below the header`);

    // Portrait S9 Character + VaultPages bar below Character: AddStats yields below VaultPages cleanly.
    const portraitYield = computeAddStatsDockPosition({
      panelRect: { left: 260, top: 3, right: 389, bottom: 260, width: 129, height: 257 },
      viewport: { width: 390, height: 844 },
      buttonSize: { width: 140, height: 32 },
      neighborRects: [{ left: 16, top: 266, right: 340, bottom: 314, width: 324, height: 48 }],
    });
    assert.ok(portraitYield.top >= 314, `portraitYield top (${portraitYield.top}) must shift below VaultPages [266..314]`);

    // Narrow S6 landscape fallback clamps button strictly inside Character column so Inventory never overlaps.
    const narrowFallback = computeAddStatsDockPosition({
      panelRect: { left: 672, top: 0, right: 844, bottom: 390, width: 172, height: 390 },
      viewport: { width: 844, height: 390 },
      buttonSize: { width: 180, height: 22 },
      neighborRects: [{ left: 500, top: 0, right: 672, bottom: 390, width: 172, height: 390 }],
    });
    assert.ok(narrowFallback.insidePanel);
    assert.ok(narrowFallback.left >= 672, `narrowFallback left (${narrowFallback.left}) must stay inside Character [672..844]`);

    addStats.dispose();
  } finally {
    globalThis.document = prevDoc;
    globalThis.window = prevWin;
    globalThis.requestAnimationFrame = prevRaf;
  }
});

test('welcomeMapMessage localizes initial VI greeting and preserves literal /move devias and /move noria commands', async () => {
  const { welcomeMapMessage } = await import(pathToFileURL(path.join(webRoot, 'public/js/i18n.js')).href);
  assert.equal(
    welcomeMapMessage('Lorencia', 'en'),
    'Welcome to Lorencia. Try /move devias or /move noria.',
  );
  const viLine = welcomeMapMessage('Lorencia', 'vi');
  assert.equal(viLine, 'Chào mừng đến Lorencia. Thử /move devias hoặc /move noria.');
  assert.ok(viLine.includes('/move devias') && viLine.includes('/move noria'));

  const viJson = JSON.parse(fs.readFileSync(path.join(webRoot, 'public/data/lang/vi.json'), 'utf8')).texts;
  const viOverrides = JSON.parse(fs.readFileSync(path.join(webRoot, 'tools/lang/vi-overrides.json'), 'utf8'));
  const key = 'Welcome to %s. Try /move devias or /move noria.';
  assert.equal(viJson[key], 'Chào mừng đến với %s. Hãy thử /move devias hoặc /move noria.');
  assert.equal(viOverrides[key], 'Chào mừng đến với %s. Hãy thử /move devias hoặc /move noria.');
  assert.doesNotMatch(viJson[key], /\/di chuyển/);
  assert.doesNotMatch(viOverrides[key], /\/di chuyển/);

  const mainTs = fs.readFileSync(path.join(webRoot, 'src/main.ts'), 'utf8');
  assert.match(mainTs, /welcomeMapMessage\(mapName\(info\.MapId\)\)/);
});
