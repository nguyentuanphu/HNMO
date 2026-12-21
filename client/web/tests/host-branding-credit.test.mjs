import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, '..');
const repoRoot = path.resolve(webRoot, '../..');

test('U4: index.html, topup.html, and runtime scripts do not flash HenryN Mu Online before host name loads', async () => {
  const indexHtml = fs.readFileSync(path.join(webRoot, 'public/index.html'), 'utf8');
  const topupHtml = fs.readFileSync(path.join(webRoot, 'public/topup.html'), 'utf8');

  assert.equal(/HenryN Mu Online/i.test(indexHtml), false, 'index.html must not hardcode HenryN Mu Online');
  assert.equal(/HenryN Mu Online/i.test(topupHtml), false, 'topup.html must not hardcode HenryN Mu Online');

  const prevFetch = globalThis.fetch;
  const prevDoc = globalThis.document;
  try {
    const titleTargets = [{ dataset: { gameName: '{game}' }, textContent: '' }];
    const fakeDoc = {
      title: '{game} · Top up',
      querySelectorAll(sel) {
        return sel === '[data-game-name]' ? titleTargets : [];
      },
    };
    globalThis.document = fakeDoc;
    globalThis.fetch = async (url) => {
      if (String(url).startsWith('/game-name.json')) {
        return new Response(JSON.stringify({ name: 'Asteria MU', links: {} }), { status: 200 });
      }
      return new Response('{}', { status: 200 });
    };

    const { loadGameName } = await import(`../public/js/gameName.js?u4=${Date.now()}`);
    const loaded = await loadGameName();
    assert.equal(loaded, 'Asteria MU');
    assert.equal(fakeDoc.title, 'Asteria MU · Top up');
    assert.equal(titleTargets[0].textContent, 'Asteria MU');
  } finally {
    globalThis.fetch = prevFetch;
    globalThis.document = prevDoc;
  }
});

test('U4: developer credit and disclaimer stay on website, web game login, /control, and admin footer', async () => {
  const prevFetch = globalThis.fetch;
  const prevDoc = globalThis.document;
  const prevWindow = globalThis.window;
  const prevObserver = globalThis.MutationObserver;
  const prevMatchMedia = globalThis.matchMedia;
  const prevHtmlElement = globalThis.HTMLElement;

  try {
    for (const pageKind of ['home', 'topup', 'game']) {
      const children = [];
      const container = {
        children,
        dataset: {},
        style: { cssText: '', setProperty() {}, removeProperty() {} },
        querySelector: () => null,
        append(...nodes) { children.push(...nodes); },
        before() {},
      };
      const createdNodes = [];
      const observers = [];
      globalThis.HTMLElement = class {};
      globalThis.MutationObserver = class {
        constructor(cb) { observers.push(cb); }
        observe() {}
      };
      globalThis.matchMedia = () => ({ matches: false, addEventListener() {} });
      globalThis.document = {
        documentElement: { lang: 'en', dataset: {}, style: { setProperty() {}, removeProperty() {} } },
        head: { querySelector: () => null },
        body: {
          dataset: { websitePage: pageKind },
          append() {},
        },
        querySelector(sel) {
          if (pageKind === 'game' && sel === '#login .panel') return container;
          if (pageKind !== 'game' && sel === 'body > footer') return container;
          return null;
        },
        getElementById: () => null,
        querySelectorAll: () => [],
        createElement: (tag) => {
          const el = {
            tagName: tag.toUpperCase(),
            id: '',
            className: '',
            textContent: '',
            dataset: {},
            style: { cssText: '', setProperty() {}, removeProperty() {} },
            append(...nodes) { children.push(...nodes); },
            querySelector: () => null,
          };
          createdNodes.push(el);
          return el;
        },
      };
      globalThis.window = {
        document: globalThis.document,
        addEventListener() {},
      };
      globalThis.fetch = async () => new Response(JSON.stringify({ theme: 'classic' }), { status: 200 });

      await import(`../public/js/websiteThemeEntry.js?u4=${pageKind}-${Date.now()}`);
      const credit = createdNodes.find((n) => n.className.split(/\s+/).includes('website-powered-by'))
        ?? children.find((n) => n.className.split(/\s+/).includes('website-powered-by'));
      assert.ok(credit, `${pageKind} must mount .website-powered-by`);
      assert.equal(credit.textContent, 'Powered by HNMO, developed by HenryN');

      globalThis.document.documentElement.lang = 'vi';
      for (const cb of observers) cb([]);
      assert.equal(credit.textContent, 'Vận hành bởi HNMO, phát triển bởi HenryN');
    }
  } finally {
    globalThis.fetch = prevFetch;
    globalThis.document = prevDoc;
    globalThis.window = prevWindow;
    globalThis.MutationObserver = prevObserver;
    globalThis.matchMedia = prevMatchMedia;
    globalThis.HTMLElement = prevHtmlElement;
  }

  const createHostRazor = fs.readFileSync(path.join(repoRoot, 'server/src/Web/AdminPanel/Pages/CreateHostAccount.razor'), 'utf8');
  const loginLayoutRazor = fs.readFileSync(path.join(repoRoot, 'server/src/Web/AdminPanel/Components/Layout/LoginLayout.razor'), 'utf8');
  assert.match(loginLayoutRazor, /id="hnmo-dev-credit"[^>]*>@Resources\.PoweredByHnmoDevelopedBy/);
  assert.match(createHostRazor, /id="haDisclaimerBox"[\s\S]*HNMO Developments only develops the HNMO software/);

  const mainLayoutRazor = fs.readFileSync(path.join(repoRoot, 'server/src/Web/AdminPanel/Components/Layout/MainLayout.razor'), 'utf8');
  assert.match(mainLayoutRazor, /id="admin-footer"[^>]*><span[^>]*id="hnmo-dev-credit"[^>]*>@Resources\.PoweredByHnmoDevelopedBy[\s\S]*HNMO Developments only develops the software/);
});
