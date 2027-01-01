import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, '..');
const repoRoot = path.resolve(webRoot, '../..');

class FakeClassList {
  constructor(el) { this.el = el; this.set = new Set(); }
  _sync() {
    this.el._className = [...this.set].join(' ');
    if (this.el._className) this.el._attrs.set('class', this.el._className);
    else this.el._attrs.delete('class');
  }
  add(...names) { for (const n of names) if (n) this.set.add(n); this._sync(); }
  remove(...names) { for (const n of names) this.set.delete(n); this._sync(); }
  toggle(name, force) {
    const on = force === undefined ? !this.set.has(name) : Boolean(force);
    if (on) this.set.add(name); else this.set.delete(name);
    this._sync();
    return on;
  }
  contains(name) { return this.set.has(name); }
}

class FakeElement {
  constructor(tag) {
    this.tagName = tag.toUpperCase();
    this.children = [];
    this.parentElement = null;
    this.style = { setProperty: (k, v) => { this.style[k] = v; }, getPropertyValue: (k) => this.style[k] ?? '', removeProperty: (k) => { delete this.style[k]; } };
    this.dataset = {};
    this._attrs = new Map();
    this.listeners = new Map();
    this.classList = new FakeClassList(this);
    this._className = '';
    this.id = '';
    this.hidden = false;
    this.value = '';
    this._textContent = '';
    this.lang = '';
  }
  get nodeType() { return this.tagName === '#TEXT' ? 3 : 1; }
  get data() { return this._textContent; }
  set data(v) { this._textContent = String(v); }
  get isConnected() {
    let cur = this;
    while (cur.parentElement) cur = cur.parentElement;
    return cur.tagName === 'HTML' || cur.tagName === 'BODY' || cur.tagName === 'SHADOW-ROOT';
  }
  get className() { return this._className; }
  set className(v) { this.classList.set = new Set(String(v).split(/\s+/).filter(Boolean)); this._className = [...this.classList.set].join(' '); }
  get textContent() { return this.nodeType === 3 || this.children.length === 0 ? this._textContent : this.children.map((c) => c.textContent ?? '').join(''); }
  set textContent(v) { this.children = []; this._textContent = String(v); }
  get attributes() { return [...this._attrs.entries()].map(([name, value]) => ({ name, value })); }
  setAttribute(k, v) {
    const val = String(v);
    this._attrs.set(k, val);
    if (k === 'id') this.id = val;
    if (k === 'class') this.className = val;
    if (k.startsWith('data-')) this.dataset[k.slice(5).replace(/-([a-z])/g, (_, ch) => ch.toUpperCase())] = val;
  }
  getAttribute(k) {
    if (k === 'class') return this._className || null;
    if (k.startsWith('data-')) {
      const camel = k.slice(5).replace(/-([a-z])/g, (_, ch) => ch.toUpperCase());
      if (this.dataset[camel] !== undefined) return String(this.dataset[camel]);
    }
    return this._attrs.get(k) ?? null;
  }
  removeAttribute(k) {
    this._attrs.delete(k);
    if (k.startsWith('data-')) delete this.dataset[k.slice(5).replace(/-([a-z])/g, (_, ch) => ch.toUpperCase())];
  }
  hasAttribute(k) { return this.getAttribute(k) !== null; }
  cloneNode(deep = false) {
    const copy = new FakeElement(this.tagName === '#TEXT' ? '#text' : this.tagName === '#COMMENT' ? '#comment' : this.tagName.toLowerCase());
    copy._textContent = this._textContent;
    for (const [k, v] of this._attrs) copy.setAttribute(k, v);
    if (deep) for (const c of this.children) copy.append(c.cloneNode(true));
    return copy;
  }
  replaceWith(...nodes) {
    if (!this.parentElement) return;
    const list = this.parentElement.children;
    const idx = list.indexOf(this);
    if (idx < 0) return;
    const inserted = nodes.map((n) => typeof n === 'string' ? Object.assign(new FakeElement('#text'), { _textContent: n }) : n);
    for (const n of inserted) n.parentElement = this.parentElement;
    list.splice(idx, 1, ...inserted);
    this.parentElement = null;
  }
  after(...nodes) {
    if (!this.parentElement) return;
    const list = this.parentElement.children;
    const idx = list.indexOf(this);
    if (idx < 0) return;
    const inserted = nodes.map((n) => typeof n === 'string' ? Object.assign(new FakeElement('#text'), { _textContent: n }) : n);
    for (const n of inserted) n.parentElement = this.parentElement;
    list.splice(idx + 1, 0, ...inserted);
  }
  append(...nodes) {
    for (const n of nodes) {
      if (typeof n === 'string') {
        const t = new FakeElement('#text');
        t._textContent = n;
        t.parentElement = this;
        this.children.push(t);
      } else if (n) {
        n.parentElement = this;
        this.children.push(n);
      }
    }
  }
  prepend(...nodes) {
    for (let i = nodes.length - 1; i >= 0; i--) {
      const n = nodes[i];
      const node = typeof n === 'string' ? Object.assign(new FakeElement('#text'), { _textContent: n }) : n;
      if (node) { node.parentElement = this; this.children.unshift(node); }
    }
  }
  appendChild(n) { this.append(n); return n; }
  remove() {
    if (!this.parentElement) return;
    this.parentElement.children = this.parentElement.children.filter((c) => c !== this);
    this.parentElement = null;
  }
  addEventListener(type, fn) { if (!this.listeners.has(type)) this.listeners.set(type, []); this.listeners.get(type).push(fn); }
  removeEventListener() {}
  getBoundingClientRect() { return { left: 0, top: 0, right: 200, bottom: 429, width: 200, height: 429 }; }
  getClientRects() { return [this.getBoundingClientRect()]; }
  closest() { return null; }
  attachShadow() {
    const sr = new FakeElement('shadow-root');
    sr.host = this;
    sr.parentElement = this;
    this.shadowRoot = sr;
    return sr;
  }
  get childNodes() { return this.children; }
  findAll(pred) {
    const out = [];
    const walk = (n) => {
      if (pred(n)) out.push(n);
      for (const c of n.children ?? []) walk(c);
    };
    walk(this);
    return out;
  }
  querySelectorAll(sel) {
    return this.findAll((el) => {
      if (el.nodeType === 3) return false;
      return sel.split(',').some((branch) => {
        const part = branch.trim();
        if (part.startsWith('#')) return el.id === part.slice(1);
        if (part.startsWith('.')) return el.classList.contains(part.slice(1));
        if (part.startsWith('[') && part.endsWith(']')) return el.hasAttribute(part.slice(1, -1));
        return el.tagName === part.toUpperCase();
      });
    });
  }
  querySelector(sel) { return this.querySelectorAll(sel)[0] ?? null; }
}

function parseSimpleXml(xmlText) {
  const cleaned = xmlText.replace(/<\?[\s\S]*?\?>/g, '').replace(/<!--[\s\S]*?-->/g, '');
  const root = new FakeElement('root');
  const stack = [root];
  const tokenRe = /<(\/?)([A-Za-z0-9_:-]+)((?:"[^"]*"|'[^']*'|[^>"'])*?)(\/?)>|([^<]+)/g;
  let m;
  while ((m = tokenRe.exec(cleaned)) !== null) {
    if (m[5] !== undefined) {
      if (m[5].length) {
        const t = new FakeElement('#text');
        t._textContent = m[5];
        t.parentElement = stack[stack.length - 1];
        stack[stack.length - 1].children.push(t);
      }
      continue;
    }
    const [, close, tag, rawAttrs, selfClose] = m;
    if (close) {
      while (stack.length > 1 && stack.pop().tagName !== tag.toUpperCase()) { /* unwind */ }
      continue;
    }
    const node = new FakeElement(tag);
    const attrRe = /([A-Za-z0-9_:-]+)\s*=\s*"([^"]*)"/g;
    let am;
    while ((am = attrRe.exec(rawAttrs)) !== null) node.setAttribute(am[1], am[2]);
    node.parentElement = stack[stack.length - 1];
    stack[stack.length - 1].children.push(node);
    if (!selfClose) stack.push(node);
  }
  return root;
}

function installTestEnv() {
  const prev = {
    window: globalThis.window, document: globalThis.document, Element: globalThis.Element,
    Text: globalThis.Text, Document: globalThis.Document, DocumentFragment: globalThis.DocumentFragment,
    HTMLElement: globalThis.HTMLElement, Node: globalThis.Node, NodeFilter: globalThis.NodeFilter,
    MutationObserver: globalThis.MutationObserver, DOMParser: globalThis.DOMParser,
    requestAnimationFrame: globalThis.requestAnimationFrame, cancelAnimationFrame: globalThis.cancelAnimationFrame,
    ImageData: globalThis.ImageData,
    createObjectURL: URL.createObjectURL,
    localStorage: globalThis.localStorage, fetch: globalThis.fetch, getComputedStyle: globalThis.getComputedStyle,
  };

  const head = new FakeElement('head');
  const body = new FakeElement('body');
  const html = new FakeElement('html');
  html.lang = 'en';
  html.append(head, body);
  const storage = new Map();
  const intervals = [];

  const doc = {
    head,
    body,
    documentElement: html,
    fonts: { load: async () => [], ready: Promise.resolve() },
    createElement: (tag) => {
      const el = new FakeElement(tag);
      if (tag.toLowerCase() === 'canvas') {
        el.width = 1;
        el.height = 1;
        el.getContext = () => ({ putImageData() {}, drawImage() {}, fillRect() {}, clearRect() {}, getImageData: () => ({ data: new Uint8ClampedArray(4) }) });
        el.toBlob = (cb) => cb(new Blob([new Uint8Array(1)], { type: 'image/png' }));
      }
      return el;
    },
    createTextNode: (text) => new FakeElement('#text'),
    createComment: (text) => Object.assign(new FakeElement('#comment'), { _textContent: String(text) }),
    importNode(node) {
      if (node.nodeType === 3) {
        const t = new FakeElement('#text');
        t._textContent = node.textContent ?? '';
        return t;
      }
      const el = new FakeElement(node.tagName || 'div');
      for (const a of node.attributes ?? []) el.setAttribute(a.name, a.value);
      for (const c of node.children ?? []) el.append(this.importNode(c));
      return el;
    },
    getElementById: (id) => html.findAll((n) => n.id === id)[0] ?? null,
    createRange: () => { let node = null; return { selectNodeContents: (element) => { node = element; }, getBoundingClientRect: () => node.getBoundingClientRect() }; },
    querySelector: (sel) => html.querySelector(sel),
    querySelectorAll: (sel) => html.querySelectorAll(sel),
    createTreeWalker: () => ({ nextNode: () => null }),
  };
  const defaultCreateTextNode = doc.createTextNode;
  doc.createTextNode = (text) => {
    const t = defaultCreateTextNode(text);
    t._textContent = String(text);
    return t;
  };

  globalThis.Node = { ELEMENT_NODE: 1, TEXT_NODE: 3 };
  globalThis.document = doc;
  globalThis.Element = FakeElement;
  globalThis.HTMLElement = FakeElement;
  globalThis.Text = FakeElement;
  globalThis.Document = class {};
  globalThis.DocumentFragment = class {};
  globalThis.NodeFilter = { SHOW_TEXT: 4, SHOW_ELEMENT: 1 };
  globalThis.ImageData = class {
    constructor(data, width, height) { this.data = data; this.width = width; this.height = height; }
  };
  URL.createObjectURL = () => 'blob:fake-s9-asset';
  globalThis.MutationObserver = class { observe() {} disconnect() {} };
  globalThis.requestAnimationFrame = (cb) => { cb(0); return 1; };
  globalThis.cancelAnimationFrame = () => {};
  globalThis.getComputedStyle = (el) => ({ display: el.hidden ? 'none' : 'block', visibility: 'visible', getPropertyValue: (k) => el.style[k] ?? '' });
  globalThis.localStorage = {
    getItem: (k) => storage.get(k) ?? null,
    setItem: (k, v) => storage.set(k, String(v)),
    removeItem: (k) => storage.delete(k),
  };
  globalThis.DOMParser = class {
    parseFromString(text) {
      const parsed = parseSimpleXml(text);
      const rml = parsed.querySelector('rml') ?? parsed;
      const bodyNode = rml.querySelector('body') ?? new FakeElement('body');
      return {
        documentElement: rml,
        body: bodyNode,
        getElementById: (id) => rml.findAll((n) => n.id === id)[0] ?? null,
        querySelector: (s) => rml.querySelector(s),
        querySelectorAll: (s) => rml.querySelectorAll(s),
        createElement: (tag) => doc.createElement(tag),
        createTextNode: (txt) => doc.createTextNode(txt),
      };
    }
  };
  globalThis.window = {
    innerWidth: 1280,
    innerHeight: 720,
    addEventListener() {},
    removeEventListener() {},
    setInterval(fn) { intervals.push(fn); return intervals.length; },
    clearInterval() {},
  };
  globalThis.fetch = async (url) => {
    const clean = String(url).split('?')[0];
    const rel = clean.startsWith('/') ? clean.slice(1) : clean;
    const candidates = [path.resolve(webRoot, 'public', rel)];
    if (rel.startsWith('data/s9/')) {
      const tail = rel.slice('data/s9/'.length);
      candidates.push(path.resolve(repoRoot, 'client/src/bin/Data_S9', tail), path.resolve(repoRoot, 'client/src/bin/Data', tail));
    } else if (rel.startsWith('data/')) {
      candidates.push(path.resolve(repoRoot, 'client/src/bin/Data', rel.slice('data/'.length)));
    }
    for (const candidate of candidates) {
      if (fs.existsSync(candidate) && fs.statSync(candidate).isFile()) {
        return new Response(fs.readFileSync(candidate), { status: 200 });
      }
    }
    if (clean.endsWith('tokens.json')) return new Response('{}', { status: 200 });
    if (clean.endsWith('.json')) return new Response('{"items":[]}', { status: 200 });
    if (clean.endsWith('.rcss')) return new Response('', { status: 200 });
    return new Response('', { status: 404 });
  };

  return {
    body,
    tickIntervals: () => { for (const fn of intervals) fn(); },
    restore: () => {
      URL.createObjectURL = prev.createObjectURL;
      for (const [k, v] of Object.entries(prev)) if (k !== 'createObjectURL') globalThis[k] = v;
    },
  };
}

test('Season 9 CharacterWindow and PetInfoWindow localize Level, Point, Pet, Quest in VI and survive refresh + live language toggles', async () => {
  const env = installTestEnv();
  try {
    const i18n = await import('../public/js/i18n.js');
    const { setTheme } = await import('../public/js/ui/rml.js');
    const { CharacterWindow } = await import('../public/js/ui/characterWindow.js');
    const { PetInfoWindow } = await import('../public/js/ui/petInfoWindow.js');

    setTheme('s9');
    await i18n.setLanguage('vi');

    const stats = {
      level: 400, resets: 5, levelUpPoints: 100, experience: 1000, nextExperience: 2000,
      strength: 250, agility: 200, vitality: 150, energy: 300, leadership: 400,
      usedFruitPoints: 0, usedNegativeFruitPoints: 0, maxFruitPoints: 50, maxNegativeFruitPoints: 50,
      onChange: () => () => {},
    };
    const items = new Map([
      [8, { group: 13, number: 4, level: 1, durability: 220, excellent: 0, ancientSet: 0 }],
      [1, { group: 13, number: 5, level: 2, durability: 210, excellent: 0, ancientSet: 0 }],
    ]);
    const inventory = { items, onChange: () => () => {} };
    const connection = { onPacket: () => () => {}, send: () => {} };

    const charWin = new CharacterWindow({
      connection, stats, inventory, classIndex: 4, name: 'DarkLordHero', parent: env.body,
    });
    const petWin = new PetInfoWindow({
      connection, earlyPackets: [], inventory, stats,
    });

    await charWin.open();
    await petWin.open();

    // Let periodic refresh run too (previously overwrote data-hint="Pet" every 100ms).
    env.tickIntervals();

    const charDoc = charWin.doc;
    assert.ok(charDoc, 'CharacterWindow opened');
    assert.equal(charWin.model.language, 'vi');
    assert.equal(charWin.model.level_label, 'Cấp độ');
    assert.equal(charWin.model.levelup_point_label, 'Điểm');
    assert.equal(charWin.model.pet_tooltip, 'Thú nuôi');
    assert.equal(charWin.model.quest_tooltip, 'Nhiệm vụ(T)');
    assert.equal(charDoc.$('#btn_quest')?.textContent, 'Nhiệm vụ');
    assert.equal(charDoc.$('#btn_pet')?.getAttribute('data-hint'), 'Thú nuôi');
    assert.equal(charDoc.$('.level-label')?.textContent, 'Cấp độ');
    assert.equal(charDoc.$('.levelup-point-label')?.textContent, 'Điểm');
    assert.ok(charDoc.$('.s9-frame')?.classList.contains('lang-vi'), 'S9 frame carries lang-vi class');

    assert.equal(petWin.model.window_title, 'Thú nuôi');
    assert.equal(petWin.model.dh_level_label, 'Cấp');
    assert.equal(petWin.model.dh_exp_label, 'Kinh nghiệm');
    assert.equal(petWin.model.dh_dmg_label, 'Sát thương');
    assert.equal(petWin.model.dh_atkspeed_label, 'Tốc độ');
    assert.equal(petWin.model.ds_charisma_label, 'Yêu cầu về sức hút');
    assert.equal(petWin.model.commands_label, 'Hướng dẫn');

    // Switch live VI -> EN without reopening
    await i18n.setLanguage('en');
    env.tickIntervals();
    assert.equal(charWin.model.language, 'en');
    assert.equal(charWin.model.level_label, 'Level');
    assert.equal(charWin.model.levelup_point_label, 'Point');
    assert.equal(charWin.model.pet_tooltip, 'Pet');
    assert.equal(charDoc.$('#btn_quest')?.textContent, 'Quest');
    assert.equal(charDoc.$('#btn_pet')?.getAttribute('data-hint'), 'Pet');
    assert.equal(petWin.model.window_title, 'Pet');
    assert.equal(petWin.model.dh_level_label, 'Level');

    // Switch live EN -> VI again
    await i18n.setLanguage('vi');
    env.tickIntervals();
    assert.equal(charWin.model.level_label, 'Cấp độ');
    assert.equal(charWin.model.levelup_point_label, 'Điểm');
    assert.equal(charWin.model.pet_tooltip, 'Thú nuôi');
    assert.equal(charDoc.$('#btn_quest')?.textContent, 'Nhiệm vụ');
    assert.equal(petWin.model.window_title, 'Thú nuôi');

    charWin.close();
    petWin.close();
    await i18n.setLanguage('en');
  } finally {
    env.restore();
  }
});

test('every CharacterWindow summary and stat line has a Vietnamese translation in vi.json', () => {
  const vi = JSON.parse(fs.readFileSync(path.resolve(repoRoot, 'client/web/public/data/lang/vi.json'), 'utf8')).texts;
  const required = [
    'Level: %d | Resets: %d',
    'EXP: %d / %d',
    'Point: %d',
    '+ Add Stats',
    'Dmg (rate): %d~%d (%d)',
    'Dmg: %d~%d',
    'Attack rate: %d (+%d)',
    'Attack rate: %d',
    'Defense (rate): %d (%d +%d)',
    'Defense (rate): %d (%d)',
    'Defense: %d (+%d)',
    'Defense: %d',
    'Attack speed: %d',
    'Defense rate: %d (+%d)',
    'Defense rate: %d',
    'HP: %d / %d',
    'Mana: %d / %d',
    'Wizardry Dmg: %d~%d (+%d)',
    'Wizardry Dmg: %d~%d',
    'Skill Damage: %d%%',
    'Critical damage rate: %d%%',
  ];
  const allowSameInVi = new Set(['HP: %d / %d', 'Mana: %d / %d']);
  for (const key of required) {
    assert.ok(typeof vi[key] === 'string' && vi[key].trim().length > 0,
      `Missing Vietnamese translation in vi.json for CharacterWindow key: ${key}`);
    if (!allowSameInVi.has(key)) {
      assert.notEqual(vi[key], key,
        `Untranslated Vietnamese string in vi.json for CharacterWindow key: ${key}`);
    }
  }
});

test('Desktop Season 9 CharacterInfoWindow and PetInfoWindow sync labels in SyncRmlModel and define lang-vi CSS', () => {
  const charCpp = fs.readFileSync(path.resolve(repoRoot, 'client/src/source/UI/Character/CharacterInfoWindow.cpp'), 'utf8');
  const petCpp = fs.readFileSync(path.resolve(repoRoot, 'client/src/source/UI/Character/PetInfoWindow.cpp'), 'utf8');
  const s9Rcss = fs.readFileSync(path.resolve(repoRoot, 'client/src/bin/Data/Interface/RmlUi/themes/s9/s9_frames.rcss'), 'utf8');
  assert.match(charCpp, /CCharacterInfoWindow::SyncRmlModel\(\)\s*\{[\s\S]*?SyncStaticLabels\(&m_RmlView\.Binder\(\)\)/);
  assert.match(petCpp, /CPetInfoWindow::SyncRmlModel\(\)\s*\{[\s\S]*?SyncStaticLabels\(&m_RmlView\.Binder\(\)\)/);
  assert.match(s9Rcss, /\.s9-frame\.lang-vi\s+\.level-label/);
});

test('Web Season 9 character window VI label rules cancel desktop translateX so labels never double-shift', async () => {
  const { applySeasonNineFrame, parseThemeIni } = await import('../public/js/ui/seasonNineLayout.js');
  const themeIni = fs.readFileSync(path.resolve(repoRoot, 'client/src/bin/Data/Interface/RmlUi/themes/s9/theme.ini'), 'utf8');
  const rml = fs.readFileSync(path.resolve(repoRoot, 'client/src/bin/Data/Interface/RmlUi/themes/s9/character_info.rml'), 'utf8');
  const env = installTestEnv();
  try {
    const xml = new globalThis.DOMParser().parseFromString(rml, 'text/html');
    const frame = await applySeasonNineFrame(xml, 'character_info', parseThemeIni(themeIni));
    assert.match(frame.css, /\.s9w-character_info\.lang-vi\s+\.attr-label[^}]*left:\s*30px\s*!important[^}]*transform:\s*none\s*!important/);
    assert.match(frame.css, /\.s9w-character_info\.lang-vi\s+\.level-label[^}]*left:\s*24px\s*!important[^}]*transform:\s*none\s*!important/);
  } finally {
    env.restore();
  }
});
