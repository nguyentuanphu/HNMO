import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';

test('siteLanguage.ts includes data-play-lang in shared picker synchronization', () => {
  const source = readFileSync(new URL('../src/siteLanguage.ts', import.meta.url), 'utf8');
  assert.match(source, /\[data-play-lang\]/);
  assert.match(source, /button\.dataset\.playLang/);
});

test('accountPlay.ts subscribes to onLanguageChange and updates #play live without reload', () => {
  const source = readFileSync(new URL('../src/accountPlay.ts', import.meta.url), 'utf8');
  assert.match(source, /import\s*\{[^}]*\bonLanguageChange\b[^}]*\}\s*from\s*'\.\/i18n\.js'/);
  assert.match(source, /onLanguageChange\(\s*\(next\)\s*=>/);
  assert.match(source, /if\s*\(playLang !== normalized\)\s*\{\s*playLang = normalized;\s*applyPlayLanguage\(\);/);
});

test('account.html keeps Playwright-asserted [data-*-lang] hooks while siteLanguage.ts syncs them', () => {
  const html = readFileSync(new URL('../public/account.html', import.meta.url), 'utf8');
  for (const attr of ['data-site-language', 'data-play-lang', 'data-gift-lang', 'data-reset-lang', 'data-safety-lang']) {
    assert.ok(html.includes(attr), `expected account.html to keep ${attr}`);
  }
});

test('toggling EN -> VI -> EN through global [data-site-language] updates #play live without reload', async () => {
  const prev = {
    document: globalThis.document,
    Element: globalThis.Element,
    Text: globalThis.Text,
    Document: globalThis.Document,
    DocumentFragment: globalThis.DocumentFragment,
    NodeFilter: globalThis.NodeFilter,
    MutationObserver: globalThis.MutationObserver,
    localStorage: globalThis.localStorage,
    location: globalThis.location,
    fetch: globalThis.fetch,
  };

  class FakeText {
    constructor(data = '') {
      this.data = data;
      this.parentElement = null;
    }
  }

  class FakeElement {
    constructor(tagName, { id = '', dataset = {}, textContent = '' } = {}) {
      this.tagName = tagName.toUpperCase();
      this.id = id;
      this.dataset = { ...dataset };
      this.textContent = textContent;
      this.attributes = new Map();
      this.listeners = new Map();
      this.children = [];
      this.parentElement = null;
      this.className = '';
      this.hidden = false;
      this.disabled = false;
      this.value = '';
      this.lang = '';
      this.isConnected = true;
    }
    setAttribute(k, v) { this.attributes.set(k, String(v)); }
    getAttribute(k) { return this.attributes.get(k) ?? null; }
    addEventListener(type, fn) {
      if (!this.listeners.has(type)) this.listeners.set(type, []);
      this.listeners.get(type).push(fn);
    }
    append(...nodes) {
      for (const node of nodes) {
        if (node && typeof node === 'object') node.parentElement = this;
        this.children.push(node);
      }
    }
    replaceChildren(...nodes) {
      this.children = [];
      this.append(...nodes);
    }
    closest(selector) {
      const parts = selector.split(',').map((s) => s.trim());
      for (const part of parts) {
        const attrMatch = /^\[data-([a-z0-9-]+)\]$/i.exec(part);
        if (attrMatch) {
          const camel = attrMatch[1].replace(/-([a-z])/g, (_, c) => c.toUpperCase());
          if (this.dataset[camel] !== undefined) return this;
        }
      }
      return null;
    }
    click() {
      for (const fn of this.listeners.get('click') ?? []) fn({ target: this });
      for (const fn of docListeners.get('click') ?? []) fn({ target: this });
    }
  }

  class FakeDocument {}
  class FakeDocumentFragment {}
  class FakeMutationObserver {
    observe() {}
    disconnect() {}
  }

  const docListeners = new Map();
  const storage = new Map();

  const siteEn = new FakeElement('button', { dataset: { siteLanguage: 'en' } });
  const siteVi = new FakeElement('button', { dataset: { siteLanguage: 'vi' } });
  const playEn = new FakeElement('button', { dataset: { playLang: 'en' } });
  const playVi = new FakeElement('button', { dataset: { playLang: 'vi' } });
  const playTitle = new FakeElement('h2', { dataset: { pt: 'title' }, textContent: 'Play in browser' });
  const playLoginBtn = new FakeElement('button', { dataset: { pt: 'login' }, textContent: 'Sign in' });
  const playMessage = new FakeElement('div', { id: 'playMessage' });
  const playLogin = new FakeElement('form', { id: 'playLogin' });
  const playNowButton = new FakeElement('button', { id: 'playNowButton' });
  const playSignOutButton = new FakeElement('button', { id: 'playSignOutButton' });

  const byIdMap = new Map([
    ['playMessage', playMessage],
    ['playLogin', playLogin],
    ['playNowButton', playNowButton],
    ['playSignOutButton', playSignOutButton],
  ]);

  const docEl = new FakeElement('html');
  const bodyEl = new FakeElement('body', { dataset: { pageLabel: 'Account' } });

  globalThis.Element = FakeElement;
  globalThis.Text = FakeText;
  globalThis.Document = FakeDocument;
  globalThis.DocumentFragment = FakeDocumentFragment;
  globalThis.NodeFilter = { SHOW_TEXT: 4, SHOW_ELEMENT: 1 };
  globalThis.MutationObserver = FakeMutationObserver;
  globalThis.localStorage = {
    getItem: (k) => (storage.has(k) ? storage.get(k) : null),
    setItem: (k, v) => { storage.set(k, String(v)); },
    removeItem: (k) => { storage.delete(k); },
  };
  globalThis.location = { search: '', href: 'http://localhost/account.html' };
  globalThis.fetch = async (url) => {
    const target = String(url);
    if (target.includes('/data/lang/vi.json')) {
      return { ok: true, json: async () => ({ texts: { Account: 'Tài khoản' } }) };
    }
    if (target.includes('/website-info')) {
      return { ok: true, json: async () => ({ name: 'HNMO', links: {} }) };
    }
    if (target.includes('/launcher-info.json')) {
      return { ok: false, json: async () => ({}) };
    }
    return { ok: false, json: async () => ({}) };
  };
  globalThis.document = {
    title: 'HNMO',
    documentElement: docEl,
    body: bodyEl,
    createElement: (tag) => new FakeElement(tag),
    getElementById: (id) => byIdMap.get(id) ?? null,
    querySelector: () => null,
    addEventListener: (type, fn) => {
      if (!docListeners.has(type)) docListeners.set(type, []);
      docListeners.get(type).push(fn);
    },
    createTreeWalker: () => ({ nextNode: () => null }),
    querySelectorAll: (selector) => {
      if (selector === '[data-site-language]') return [siteEn, siteVi];
      if (selector === '[data-play-lang]') return [playEn, playVi];
      if (selector === '#play [data-pt]') return [playTitle, playLoginBtn];
      if (selector.includes('[data-site-language]') && selector.includes('[data-play-lang]')) {
        return [siteEn, siteVi, playEn, playVi];
      }
      return [];
    },
  };

  const flush = async () => {
    for (let i = 0; i < 6; i++) await Promise.resolve();
    await new Promise((resolve) => setTimeout(resolve, 10));
  };

  try {
    await import('../public/js/siteLanguage.js');
    await import('../public/js/accountPlay.js');
    await flush();

    assert.equal(playTitle.textContent, 'Play in browser');
    assert.equal(playLoginBtn.textContent, 'Sign in');

    // Toggle EN -> VI via global switch
    siteVi.click();
    await flush();
    assert.equal(docEl.lang, 'vi');
    assert.equal(playTitle.textContent, 'Chơi trên trình duyệt');
    assert.equal(playLoginBtn.textContent, 'Đăng nhập');
    assert.equal(siteVi.getAttribute('aria-pressed'), 'true');
    assert.equal(playVi.getAttribute('aria-pressed'), 'true');

    // Toggle VI -> EN via global switch
    siteEn.click();
    await flush();
    assert.equal(docEl.lang, 'en');
    assert.equal(playTitle.textContent, 'Play in browser');
    assert.equal(playLoginBtn.textContent, 'Sign in');
    assert.equal(siteEn.getAttribute('aria-pressed'), 'true');
    assert.equal(playEn.getAttribute('aria-pressed'), 'true');
  } finally {
    Object.assign(globalThis, prev);
  }
});
