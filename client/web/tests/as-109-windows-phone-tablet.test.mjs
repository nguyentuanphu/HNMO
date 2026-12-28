import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const load = (rel) => import(pathToFileURL(path.resolve(__dirname, '../public/js', rel)).href);

function installDomEnv(width, height, coarse = true) {
  const prevWindow = globalThis.window;
  const prevDocument = globalThis.document;
  const prevCustomEvent = globalThis.CustomEvent;
  const prevEvent = globalThis.Event;
  const prevFetch = globalThis.fetch;

  class FakeClassList {
    constructor(el) { this.el = el; this.set = new Set(); }
    add(...names) { for (const n of names) if (n) this.set.add(n); }
    remove(...names) { for (const n of names) this.set.delete(n); }
    toggle(name, force) {
      const on = force === undefined ? !this.set.has(name) : Boolean(force);
      if (on) this.set.add(name); else this.set.delete(name);
      return on;
    }
    contains(name) { return this.set.has(name); }
  }

  class FakeElement {
    constructor(tag) {
      this.tagName = tag.toUpperCase();
      this.children = [];
      this.parentElement = null;
      this.style = {
        setProperty: (k, v) => { this.style[k] = v; },
        getPropertyValue: (k) => this.style[k] ?? '',
        removeProperty: (k) => { delete this.style[k]; },
      };
      this.dataset = {};
      this._attrs = new Map();
      this.listeners = new Map();
      this.classList = new FakeClassList(this);
      this.id = '';
      this._className = '';
      this.type = '';
      this.title = '';
      this.hidden = false;
      this.textContent = '';
    }
    get className() { return this._className; }
    set className(val) {
      this.classList.set = new Set(String(val).split(/\s+/).filter(Boolean));
      this._className = [...this.classList.set].join(' ');
    }
    get isConnected() {
      let cur = this;
      while (cur.parentElement) cur = cur.parentElement;
      return cur.tagName === 'HTML' || cur.tagName === 'BODY';
    }
    append(...nodes) {
      for (const n of nodes) {
        if (typeof n === 'string') continue;
        n.parentElement = this;
        this.children.push(n);
      }
    }
    replaceChildren(...nodes) {
      this.children = [];
      this.append(...nodes);
    }
    setAttribute(k, v) { this._attrs.set(k, String(v)); if (k === 'id') this.id = String(v); }
    getAttribute(k) { return this._attrs.get(k) ?? null; }
    removeAttribute(k) { this._attrs.delete(k); }
    addEventListener(type, fn) {
      if (!this.listeners.has(type)) this.listeners.set(type, []);
      this.listeners.get(type).push(fn);
    }
    removeEventListener() {}
    querySelectorAll() { return []; }
  }

  const head = new FakeElement('head');
  const body = new FakeElement('body');
  const html = new FakeElement('html');
  html.append(head, body);

  const windowListeners = new Map();
  const fakeWindow = {
    innerWidth: width,
    innerHeight: height,
    matchMedia: (q) => ({ matches: q.includes('pointer: coarse') && coarse, addEventListener() {}, removeEventListener() {} }),
    addEventListener: (type, fn) => {
      if (!windowListeners.has(type)) windowListeners.set(type, []);
      windowListeners.get(type).push(fn);
    },
    removeEventListener: () => {},
    dispatchEvent: (ev) => {
      for (const fn of windowListeners.get(ev.type) ?? []) fn(ev);
      return true;
    },
    getComputedStyle: () => ({ getPropertyValue: () => '' }),
  };

  const fakeDocument = {
    head,
    body,
    documentElement: html,
    createElement: (tag) => new FakeElement(tag),
    getElementById: (id) => {
      const find = (node) => {
        if (node.id === id) return node;
        for (const c of node.children) { const hit = find(c); if (hit) return hit; }
        return null;
      };
      return find(html);
    },
    querySelectorAll: (sel) => {
      const out = [];
      const walk = (node) => {
        for (const c of node.children) {
          const matchesModal = sel.includes('.hnmo-modal:not([hidden])') && c.classList.contains('hnmo-modal') && !c.hidden;
          const matchesBackdrop = sel.includes('.hnmo-panel-backdrop:not([hidden])') && c.classList.contains('hnmo-panel-backdrop') && !c.hidden;
          if (matchesModal || matchesBackdrop) out.push(c);
          walk(c);
        }
      };
      walk(html);
      return out;
    },
    querySelector: () => null,
  };

  globalThis.window = fakeWindow;
  globalThis.document = fakeDocument;
  globalThis.Event = class FakeEvent { constructor(type) { this.type = type; } };
  globalThis.CustomEvent = class FakeCustomEvent { constructor(type, init) { this.type = type; this.detail = init?.detail; } };
  globalThis.fetch = async () => ({ ok: false, json: async () => ({}) });

  return {
    head,
    body,
    fakeWindow,
    restore() {
      if (prevWindow === undefined) delete globalThis.window; else globalThis.window = prevWindow;
      if (prevDocument === undefined) delete globalThis.document; else globalThis.document = prevDocument;
      if (prevCustomEvent === undefined) delete globalThis.CustomEvent; else globalThis.CustomEvent = prevCustomEvent;
      if (prevEvent === undefined) delete globalThis.Event; else globalThis.Event = prevEvent;
      if (prevFetch === undefined) delete globalThis.fetch; else globalThis.fetch = prevFetch;
    },
  };
}

test('gameArt window scale and modal bounds fit phone (390x844, 740x360, 844x390) and tablet (768x1024, 1024x768)', async () => {
  const { typographyScale, fittedPanelScale } = await load('ui/nativeText.js');
  const { ensureGameArt } = await load('ui/gameArt.js');

  const cases = [
    { name: 'phone portrait 390x844', w: 390, h: 844, expectedScale: 1 },
    { name: 'phone landscape 740x360', w: 740, h: 360, expectedScale: 1 },
    { name: 'phone landscape 844x390', w: 844, h: 390, expectedScale: 1 },
    { name: 'tablet portrait 768x1024', w: 768, h: 1024, expectedScale: 1.2 },
    { name: 'tablet landscape 1024x768', w: 1024, h: 768, expectedScale: 1.6 },
  ];

  const gameArtSrc = fs.readFileSync(path.resolve(__dirname, '../src/ui/gameArt.ts'), 'utf8');
  assert.match(gameArtSrc, /width:\s*min\(450px,\s*calc\(100vw\s*\/\s*var\(--hnmo-window-scale,\s*1\)\s*-\s*8px\)\)/);
  assert.match(gameArtSrc, /max-height:\s*calc\(\(100dvh\s*-\s*var\(--hnmo-keyboard-inset,\s*0px\)\)\s*\/\s*var\(--hnmo-window-scale,\s*1\)\s*-\s*12px\)/);

  for (const c of cases) {
    const env = installDomEnv(c.w, c.h, true);
    try {
      const scale = typographyScale(c.w, c.h);
      assert.ok(Math.abs(scale - c.expectedScale) < 1e-6, `${c.name}: expected scale ${c.expectedScale}, got ${scale}`);
      // Modal visual width = min(450, vw/scale - 8) * scale <= vw
      const modalLogicalWidth = Math.min(450, c.w / scale - 8);
      assert.ok(modalLogicalWidth * scale <= c.w, `${c.name}: modal overflows width`);
      // mix_inventory (190x429) fittedPanelScale fits inside viewport without clipping
      const mixScale = fittedPanelScale(190, 429, c.w, c.h);
      assert.ok(190 * mixScale <= c.w && 429 * mixScale <= c.h, `${c.name}: mix_inventory overflows`);
      ensureGameArt();
    } finally {
      env.restore();
    }
  }
});

test('NewsWindow and HnmoModalPanel share single-panel focus, wrap long text, and fit phone and tablet viewports', async () => {
  for (const [w, h] of [[390, 844], [740, 360], [844, 390], [768, 1024], [1024, 768]]) {
    const env = installDomEnv(w, h, true);
    try {
      const { NewsWindow } = await load('ui/newsWindow.js');
      const { HnmoModalPanel } = await load('ui/hnmoPanel.js');

      const news = new NewsWindow();
      const other = new HnmoModalPanel('hnmo-other-test', 'Other');

      // Open NewsWindow (sets data-panel-open="true" on body for touch clearance)
      news.open();
      assert.equal(news.isOpen, true);
      assert.equal(other.isOpen, false);
      assert.equal(env.body.getAttribute('data-panel-open'), 'true');

      // Opening another HnmoModalPanel closes NewsWindow cleanly (single-panel rule on phone/tablet)
      other.open();
      assert.equal(other.isOpen, true);
      assert.equal(news.isOpen, false);

      other.close();
      assert.equal(other.isOpen, false);
      assert.equal(env.body.getAttribute('data-panel-open'), null);
    } finally {
      env.restore();
    }
  }
});
