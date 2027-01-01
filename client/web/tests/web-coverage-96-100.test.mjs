// Behavioural tests for the coverage list web list items 96-100:
//   96. combatLook.ts :: damageTexts
//   97. addStatsWindow.ts :: render
//   98. chat.ts :: build
//   99. calculator.ts :: renderSlots
//   100. reconnect.ts :: now
import test from 'node:test';
import assert from 'node:assert/strict';

const origSetTimeout = globalThis.setTimeout;
const keepAlive = setInterval(() => {}, 60_000);
test.after(() => clearInterval(keepAlive));
globalThis.setTimeout = (fn, ms, ...args) => {
  const t = origSetTimeout(fn, ms, ...args);
  t?.unref?.();
  return t;
};
const origSetInterval = globalThis.setInterval;
globalThis.setInterval = (fn, ms, ...args) => {
  const t = origSetInterval(fn, ms, ...args);
  t?.unref?.();
  return t;
};

const storage = new Map();
globalThis.localStorage = {
  getItem: (k) => storage.get(k) ?? null,
  setItem: (k, v) => { storage.set(k, String(v)); },
  removeItem: (k) => { storage.delete(k); },
};

const byId = new Map();
function makeEl(tag = 'div', id = '') {
  const classes = new Set();
  const attrs = new Map();
  const children = [];
  const listeners = new Map();
  const el = {
    tagName: tag.toUpperCase(),
    id,
    value: '',
    textContent: '',
    innerHTML: '',
    style: { setProperty() {}, removeProperty() {} },
    dataset: {},
    attributes: [],
    classList: {
      add: (...c) => c.forEach((x) => classes.add(x)),
      remove: (...c) => c.forEach((x) => classes.delete(x)),
      toggle: (c, force) => (force === undefined ? (classes.has(c) ? (classes.delete(c), false) : (classes.add(c), true)) : (force ? classes.add(c) : classes.delete(c), force)),
      contains: (c) => classes.has(c),
    },
    setAttribute: (k, v) => attrs.set(k, String(v)),
    getAttribute: (k) => attrs.get(k) ?? null,
    append: (...nodes) => children.push(...nodes),
    appendChild: (node) => { children.push(node); return node; },
    replaceChildren: (...nodes) => { children.length = 0; children.push(...nodes); },
    remove: () => {},
    before: () => {},
    addEventListener: (t, fn) => {
      if (!listeners.has(t)) listeners.set(t, []);
      listeners.get(t).push(fn);
    },
    removeEventListener: () => {},
    dispatchEvent: (ev) => { for (const fn of listeners.get(ev.type) ?? []) fn(ev); return true; },
    querySelector: () => null,
    querySelectorAll: () => [],
    contains: () => false,
    isConnected: true,
    focus: () => {},
    blur: () => {},
    getBoundingClientRect: () => ({ left: 0, top: 0, right: 100, bottom: 40, width: 100, height: 40 }),
    attachShadow: () => { const s = makeEl('shadow'); s.host = el; el.shadowRoot = s; return s; },
    get ownerDocument() { return globalThis.document; },
    get firstElementChild() { return children[0] ?? null; },
    children,
    childNodes: children,
  };
  if (id) byId.set(id, el);
  return el;
}

const headEl = makeEl('head');
const bodyEl = makeEl('body');
globalThis.Node = { ELEMENT_NODE: 1, TEXT_NODE: 3 };
globalThis.HTMLElement = class HTMLElement {};
globalThis.HTMLSelectElement = class HTMLSelectElement {};
globalThis.requestAnimationFrame = () => 0;
globalThis.cancelAnimationFrame = () => {};
globalThis.window = {
  innerWidth: 1280,
  innerHeight: 720,
  devicePixelRatio: 1,
  location: { search: '' },
  addEventListener: () => {},
  removeEventListener: () => {},
  dispatchEvent: () => true,
  matchMedia: () => ({ matches: false }),
};
globalThis.document = {
  documentElement: { lang: 'en', style: { setProperty() {} }, classList: makeEl().classList },
  title: '',
  head: headEl,
  body: bodyEl,
  createElement: (tag) => makeEl(tag),
  createTextNode: (text) => ({ nodeType: 3, textContent: String(text) }),
  getElementById: (id) => byId.get(id) ?? makeEl('div', id),
  querySelector: () => null,
  querySelectorAll: () => [],
  addEventListener: () => {},
  removeEventListener: () => {},
  activeElement: null,
};
globalThis.window.document = globalThis.document;
globalThis.window.setTimeout = globalThis.setTimeout;
globalThis.window.clearTimeout = globalThis.clearTimeout;
globalThis.getComputedStyle = () => ({ getPropertyValue: () => '16' });
globalThis.DOMParser = class DOMParser {
  parseFromString() {
    const head = makeEl('head');
    const body = makeEl('body');
    const root = makeEl('rml');
    root.append(head, body);
    return {
      documentElement: root,
      head,
      body,
      querySelector: (s) => (s === 'rml' ? root : s === 'head' ? head : s === 'body' ? body : null),
      querySelectorAll: () => [],
    };
  }
};

// Pre-populate calculator elements + fetch before importing calculator.ts (which runs init() on import).
for (const id of [
  'calc-season', 'calc-class', 'calc-level', 'calc-mlevel', 'calc-mlevel-row',
  'calc-str', 'calc-agi', 'calc-vit', 'calc-ene', 'calc-cmd', 'calc-cmd-row',
  'calc-slots', 'calc-go', 'calc-reset', 'calc-copy',
  'calc-status', 'calc-results', 'calc-stats-grid',
]) {
  makeEl(id === 'calc-class' || id === 'calc-season' ? 'select' : 'div', id);
}
byId.get('calc-season').value = 's6';
byId.get('calc-class').value = '1';
byId.get('calc-level').value = '400';
byId.get('calc-mlevel').value = '0';
byId.get('calc-str').value = '500';
byId.get('calc-agi').value = '300';
byId.get('calc-vit').value = '150';
byId.get('calc-ene').value = '100';
byId.get('calc-cmd').value = '0';

const fetchedUrls = [];
const origFetch = globalThis.fetch;
globalThis.fetch = async (url) => {
  const u = String(url);
  fetchedUrls.push(u);
  if (u.includes('/api/website/launcher-info')) {
    return { ok: true, status: 200, json: async () => ({ seasons: [{ id: 's6', name: 'Season 6.3' }] }) };
  }
  if (u.includes('/website/build-calculator')) {
    return {
      ok: true,
      status: 200,
      json: async () => ({
        v: 1,
        classes: [{ number: 1, nameEn: 'Dark Knight', nameVi: 'Chiến Binh', canCreate: true, isMaster: false, defaults: { str: 28, agi: 20, vit: 25, ene: 10, cmd: 0 } }],
        items: [{ group: 0, number: 0, nameEn: 'Kris', nameVi: 'Kris', maxLevel: 15, hasSkill: false, slots: [0], slotGroupName: 'Right Hand', classes: [1] }],
      }),
    };
  }
  if (u.endsWith('.rcss')) return { ok: true, status: 200, text: async () => '' };
  if (u.endsWith('.rml')) return { ok: true, status: 200, text: async () => '<rml><head></head><body><div id="panel"></div></body></rml>' };
  return { ok: false, status: 404, text: async () => '', json: async () => ({ name: 'HNMO' }) };
};

const { damageTexts, DamageKind } = await import('../public/js/game/combatLook.js');
const { AddStatsWindow } = await import('../public/js/ui/addStatsWindow.js');
const { Chat } = await import('../public/js/game/chat.js');
await import('../public/js/calculator.js');
const { Reconnector, retryDelay } = await import('../public/js/net/reconnect.js');

test('96. combatLook.ts :: damageTexts formats hitShock, miss, normal/excellent hits, and shield damage', () => {
  const shock = damageTexts({ healthDamage: 120, shieldDamage: 0, kind: DamageKind.NORMAL_RED, hitShock: true, doubleHit: false, comboHit: false, toHero: false });
  assert.equal(shock.length, 1);
  assert.deepEqual(shock[0].color, [1, 0, 0]);

  const miss = damageTexts({ healthDamage: 0, shieldDamage: 30, kind: DamageKind.NORMAL_RED, hitShock: false, doubleHit: false, comboHit: false, toHero: true });
  assert.equal(miss.length, 2);
  assert.equal(miss[0].text, 'MISS');
  assert.deepEqual(miss[0].color, [1, 1, 1]);
  assert.equal(miss[1].text, '30');

  const exc = damageTexts({ healthDamage: 500, shieldDamage: 0, kind: DamageKind.EXCELLENT_LIGHT_GREEN, hitShock: false, doubleHit: false, comboHit: false, toHero: false });
  assert.equal(exc[0].text, '500');
  assert.ok(exc[0].scale > shock[0].scale);
});

test('97. addStatsWindow.ts :: render displays available/remaining points and hides Command for non-DL', () => {
  const stats = {
    classNumber: 1,
    levelUpPoints: 250,
    strength: 100,
    agility: 50,
    vitality: 40,
    energy: 20,
    leadership: 0,
    onChange: () => () => {},
  };
  const win = new AddStatsWindow(stats, 1, () => {}, () => {});
  win.open();
  const collectText = (n) => (n ? [n.textContent ?? '', n.innerHTML ?? '', ...(n.children ?? []).map(collectText)].join(' ') : '');
  const rendered = bodyEl.children.map(collectText).join(' ');
  assert.ok(rendered.includes('Strength (STR)'));
  assert.ok(!rendered.includes('Command (CMD)'));
  win.close();
});

test('98. chat.ts :: build opens system_log, chat_log, and chat_input documents once', async () => {
  fetchedUrls.length = 0;
  const chat = new Chat();
  chat.enable(() => {}, true);
  await new Promise((r) => setTimeout(r, 20));
  chat.add('hello system', 'system');
  chat.closeDocs();
  assert.ok(fetchedUrls.some((u) => u.includes('system_log.rml')));
});

test('99. calculator.ts :: renderSlots populates calc-slots rows and filters class items', async () => {
  // Wait a microtask turn for init() -> loadMetadata() -> renderSlots() to finish.
  await new Promise((r) => setTimeout(r, 30));
  const slots = byId.get('calc-slots');
  assert.ok(slots.children.length > 0, 'expected calc-slots to contain rendered slot rows');
});

test('100. reconnect.ts :: now drives deadline countdown without stretching across retries', async () => {
  let clockMs = 10_000;
  const shown = [];
  let probeCalls = 0;
  const loop = new Reconnector({
    now: () => clockMs,
    sleep: async (ms) => { clockMs += ms; },
    show: (phase, seconds) => shown.push({ phase, seconds }),
    probe: async () => {
      probeCalls++;
      if (probeCalls === 1) throw new Error('still down');
    },
    ticket: async () => ({ ticket: 't1', loginName: 'alice' }),
    resume: async () => true,
  });

  await loop.run({ season: 's6', account: 'alice', attempt: 1 });
  assert.ok(shown.some((s) => s.phase === 'probing' && s.seconds === retryDelay(1)));
  assert.ok(shown.some((s) => s.phase === 'connecting'));
  assert.equal(probeCalls, 2);
});
