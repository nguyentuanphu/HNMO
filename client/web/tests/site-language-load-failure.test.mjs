// The account page when the Vietnamese texts can't be loaded: the page stays English, so its sections and the saved
// choice must not end up in another language than the rest.
import assert from 'node:assert/strict';
import { test } from 'node:test';

const GLOBALS = ['document', 'Element', 'Text', 'Document', 'DocumentFragment', 'NodeFilter', 'MutationObserver', 'localStorage', 'fetch'];

/** A page with the shared picker and one account section, which keeps and saves its own language as account.html does. */
function fakePage(saved) {
  const clickListeners = [];
  const storage = new Map(saved ? [['hnmo.language', saved]] : []);

  class FakeElement {
    constructor(dataset = {}, onClick = () => {}) {
      this.dataset = dataset;
      this.onClick = onClick;
      this.attributes = new Map();
    }
    setAttribute(name, value) { this.attributes.set(name, String(value)); }
    getAttribute(name) { return this.attributes.get(name) ?? null; }
    closest() { return this; }
    click() {
      this.onClick();
      for (const listener of clickListeners) listener({ target: this });
    }
  }

  const section = { language: saved === 'vi' ? 'vi' : 'en' };
  const pick = (language) => () => { section.language = language; storage.set('hnmo.language', language); };
  const site = { en: new FakeElement({ siteLanguage: 'en' }), vi: new FakeElement({ siteLanguage: 'vi' }) };
  const gift = { en: new FakeElement({ giftLang: 'en' }, pick('en')), vi: new FakeElement({ giftLang: 'vi' }, pick('vi')) };

  Object.assign(globalThis, {
    Element: FakeElement,
    Text: class {},
    Document: class {},
    DocumentFragment: class {},
    NodeFilter: { SHOW_TEXT: 4, SHOW_ELEMENT: 1 },
    MutationObserver: class { observe() {} disconnect() {} },
    localStorage: {
      getItem: (key) => storage.get(key) ?? null,
      setItem: (key, value) => { storage.set(key, String(value)); },
    },
    fetch: async (url) => (String(url).includes('/data/lang/')
      ? { ok: false, status: 503, json: async () => ({}) }
      : { ok: true, json: async () => ({ name: 'HNMO', links: {} }) }),
    document: {
      title: '',
      documentElement: new FakeElement(),
      body: new FakeElement({ pageLabel: 'Account' }),
      getElementById: () => null,
      querySelector: () => null,
      querySelectorAll: (selector) => {
        if (selector === '[data-site-language]') return [site.en, site.vi];
        return selector.includes('[data-gift-lang]') ? [site.en, site.vi, gift.en, gift.vi] : [];
      },
      createTreeWalker: () => ({ nextNode: () => null }),
      addEventListener: (type, listener) => { if (type === 'click') clickListeners.push(listener); },
    },
  });
  return { section, site, gift, saved: () => storage.get('hnmo.language') };
}

const settled = () => new Promise((resolve) => setTimeout(resolve, 20));

async function withPage(saved, check) {
  const before = GLOBALS.map((name) => [name, Object.getOwnPropertyDescriptor(globalThis, name)]);
  try {
    const page = fakePage(saved);
    await import(`../public/js/siteLanguage.js?${saved}`);
    await settled();
    await check(page);
  } finally {
    for (const [name, descriptor] of before) {
      if (descriptor) Object.defineProperty(globalThis, name, descriptor);
      else delete globalThis[name];
    }
  }
}

test('a language whose texts cannot be loaded leaves the sections and the saved choice as they were', async () => {
  await withPage('en', async ({ section, site, gift, saved }) => {
    for (const picker of [site.vi, gift.vi]) {
      picker.click();
      await settled();
      assert.equal(section.language, 'en', 'the section shows the language of the page');
      assert.equal(saved(), 'en');
      assert.equal(site.en.getAttribute('aria-pressed'), 'true');
      assert.equal(site.vi.getAttribute('aria-pressed'), 'false');
    }
  });
});

test('a saved language which cannot be loaded at the start is still remembered for the next visit', async () => {
  await withPage('vi', async ({ section, site, saved }) => {
    assert.equal(section.language, 'en', 'the section shows the language of the page');
    assert.equal(site.en.getAttribute('aria-pressed'), 'true');
    assert.equal(saved(), 'vi');
  });
});
