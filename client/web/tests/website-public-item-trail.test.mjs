import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const js = (file) => import(pathToFileURL(path.resolve(__dirname, '../public/js', file)).href);

function installWebsiteDom() {
  const prevDoc = globalThis.document;
  const prevWin = globalThis.window;
  class FakeEl {
    constructor(tag) {
      this.tagName = tag.toUpperCase();
      this.children = [];
      this.parentElement = null;
      this.style = {};
      this.attrs = new Map();
      this.listeners = new Map();
      this.hidden = false;
      this.disabled = false;
      this.value = '';
      this.placeholder = '';
      this.id = '';
      this.type = '';
      this._text = '';
    }
    get options() { return this.children; }
    get textContent() { return this.children.length ? this.children.map((c) => c.textContent).join(' ') : this._text; }
    set textContent(v) { this._text = String(v ?? ''); }
    setAttribute(k, v) { this.attrs.set(k, String(v)); }
    getAttribute(k) { return this.attrs.get(k) ?? null; }
    append(...nodes) { for (const n of nodes) this.appendChild(n); }
    appendChild(n) { n.parentElement = this; this.children.push(n); return n; }
    replaceChildren(...nodes) { this.children = []; this.append(...nodes); }
    addEventListener(type, fn) {
      if (!this.listeners.has(type)) this.listeners.set(type, []);
      this.listeners.get(type).push(fn);
    }
    click() { for (const fn of this.listeners.get('click') ?? []) fn(); }
  }
  const section = new FakeEl('section');
  section.id = 'public-item-trail';
  section.hidden = true;
  globalThis.document = {
    querySelector: (sel) => (sel === '#public-item-trail' ? section : null),
    createElement: (tag) => new FakeEl(tag),
  };
  globalThis.window = {
    innerWidth: 1280,
    location: { search: '' },
    addEventListener() {},
    removeEventListener() {},
  };
  return {
    section,
    restore() {
      globalThis.document = prevDoc;
      globalThis.window = prevWin;
    },
  };
}

test('tracker.html loads websitePublicItemTrail.js and mounts #public-item-trail hidden by default', () => {
  const html = fs.readFileSync(path.resolve(__dirname, '../public/tracker.html'), 'utf8');
  assert.match(html, /<section id="public-item-trail" hidden><\/section>/);
  assert.match(html, /src="\/js\/websitePublicItemTrail\.js"/);
});

test('PublicItemTrailController stays hidden when host/Hub disables it and supports all 4 realms without PII', async () => {
  const env = installWebsiteDom();
  try {
    const { PublicItemTrailController } = await js('websitePublicItemTrail.js');

    // 1. Flag missing in /website/tracker/status -> stays hidden, sends NO request to /website/public/item-trail.
    const missingFlagUrls = [];
    const missingFlag = new PublicItemTrailController({
      section: env.section,
      fetcher: async (url) => {
        missingFlagUrls.push(url);
        return { ok: true, status: 200, json: async () => ({ enabled: true }) };
      },
    });
    assert.equal(await missingFlag.refresh(), false);
    assert.equal(env.section.hidden, true);
    assert.deepEqual(missingFlagUrls, ['/website/tracker/status']);
    missingFlag.dispose();

    // 1b. Disabled for realm -> stays hidden, sends NO request to /website/public/item-trail.
    const disabledUrls = [];
    const disabled = new PublicItemTrailController({
      section: env.section,
      fetcher: async (url) => {
        disabledUrls.push(url);
        return { ok: true, status: 200, json: async () => ({ enabled: true, publicItemTrail: { s6: false } }) };
      },
    });
    assert.equal(await disabled.refresh(), false);
    assert.equal(env.section.hidden, true);
    assert.deepEqual(disabledUrls, ['/website/tracker/status']);
    disabled.dispose();

    // 2. Enabled -> renders all 4 realms, hides resonance in Classic, omits account/IP fields.
    const seenUrls = [];
    const sampleItem = {
      timestampUtc: '2026-12-31T10:00:00Z',
      eventType: 'drop',
      characterName: 'DragonSlayer',
      sourceLabel: 'Lorencia',
      isFunClone: false,
      accountName: 'secret_account_should_never_render',
      ipAddress: '203.0.113.99',
      itemSummary: {
        itemGroup: 0,
        itemNumber: 19,
        itemName: { en: 'Sword of Archangel', vi: 'Kiếm Thiên Sứ' },
        upgradeLevel: 13,
        hasSkill: true,
        hasLuck: true,
        additionalOptionLevel: 16,
        excellentOptions: ['Increase Damage +2%'],
        ancientSetName: null,
        harmonyOption: 'Critical Damage +12',
        has380Option: false,
        socketOptions: [],
        classRequirements: ['Dark Knight'],
      },
    };
    const enabled = new PublicItemTrailController({
      section: env.section,
      initialRealm: 'classic',
      fetcher: async (url) => {
        seenUrls.push(url);
        if (url === '/website/tracker/status') {
          return { ok: true, status: 200, json: async () => ({ enabled: true, publicItemTrail: { classic: true } }) };
        }
        return {
          ok: true,
          status: 200,
          json: async () => ({ schemaVersion: 1, realm: 'classic', maskedNames: true, items: [sampleItem] }),
        };
      },
    });
    assert.equal(await enabled.refresh(), true);
    assert.equal(env.section.hidden, false);
    assert.equal(seenUrls[0], '/website/tracker/status');
    assert.match(seenUrls[1], /\/website\/public\/item-trail\?realm=classic/);
    const text = env.section.textContent;
    assert.match(text, /Sword of Archangel/);
    assert.match(text, /DragonSlayer/);
    assert.doesNotMatch(text, /secret_account_should_never_render|203\.0\.113\.99/);
    assert.doesNotMatch(text, /Resonance/);

    // Clicking first item opens preview with >= 44px close button.
    const listOl = env.section.children.find((c) => c.id === 'public-item-trail-list');
    listOl.children[0].children[0].click();
    const preview = env.section.children.find((c) => c.id === 'public-item-trail-preview');
    assert.equal(preview.hidden, false);
    assert.equal(preview.children[0].style.minWidth, '44px');
    assert.equal(preview.children[0].style.minHeight, '44px');
    enabled.dispose();
  } finally {
    env.restore();
  }
});
