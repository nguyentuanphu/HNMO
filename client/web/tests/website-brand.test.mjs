import test from 'node:test';
import assert from 'node:assert/strict';
import { applyWebsiteBrand, readWebsiteBrand } from '../public/js/websiteBrand.js';
import { loadGameName } from '../public/js/gameName.js';

test('host colors and logo are a narrow validated public projection', () => {
  assert.deepEqual(readWebsiteBrand({ accentColor: '#A1b2C3', backgroundColor: '#101010', panelColor: '#202020', textColor: '#fafafa', logoUrl: '/images/own-logo.png', adminPath: 'private', email: 'private@example.test' }), {
    accentColor: '#A1b2C3', backgroundColor: '#101010', panelColor: '#202020', textColor: '#fafafa', logoUrl: '/images/own-logo.png',
  });
  assert.deepEqual(readWebsiteBrand({ logoUrl: 'https://example.test/logo.png' }), { logoUrl: 'https://example.test/logo.png' });
});

test('bad metadata cannot become CSS, markup, an external protocol or URL credentials', () => {
  for (const value of [undefined, null, false, 'red', []]) assert.deepEqual(readWebsiteBrand(value), {});
  for (const logoUrl of ['//example.test/logo.png', '/\\example.test/logo.png', 'javascript:alert(1)', 'data:image/svg+xml,test', 'http://example.test/logo.png', 'https://user:secret@example.test/logo.png', '/logo x.png', '/<img>.png', '/'+ 'x'.repeat(501)]) assert.deepEqual(readWebsiteBrand({ logoUrl }), {});
  for (const accentColor of ['red', '#fff', '#123456;display:none', '#12345g', 123456]) assert.deepEqual(readWebsiteBrand({ accentColor }), {});
});

test('the short description and the links are plain text and https only', () => {
  assert.deepEqual(
    readWebsiteBrand({ shortDescription: '  A friendly server\u0000 for friends.  ', websiteLink: 'https://example.test/home', discordLink: 'https://discord.gg/abc' }),
    { shortDescription: 'A friendly server for friends.', websiteLink: 'https://example.test/home', discordLink: 'https://discord.gg/abc' },
  );
  assert.deepEqual(readWebsiteBrand({ shortDescription: 'x'.repeat(300) }), { shortDescription: 'x'.repeat(200) });
  for (const link of ['http://example.test', 'javascript:alert(1)', '//example.test', 'https://user:pw@example.test', 'https://exa mple.test', 'https://a.test/<b>', 7]) {
    assert.deepEqual(readWebsiteBrand({ websiteLink: link, discordLink: link }), {});
  }
  assert.deepEqual(readWebsiteBrand({ logoUrl: 'nonsense', shortDescription: 'kept' }), { shortDescription: 'kept' });
});

test('Must-Fix #3: website footer brand and description strip bidi, zero-width, backslash, and angle-bracket chars', async () => {
  const hiddenSample = 'Hero\u200B\u200F\u202A\u202E\u2066\u2069\uFEFF<b>Name</b>';
  const brand = readWebsiteBrand({ shortDescription: hiddenSample });
  assert.equal(brand.shortDescription, 'HerobName/b');
  assert.equal(/[\u200b-\u200f\u202a-\u202e\u2066-\u2069\ufeff<>]/.test(brand.shortDescription ?? ''), false);

  const footerBrandSpan = { dataset: { gameName: '' }, textContent: '', setAttribute(k, v) { this[k] = v; } };
  const prevDoc = globalThis.document;
  const prevFetch = globalThis.fetch;
  globalThis.document = {
    title: '{game}',
    querySelectorAll: (sel) => (sel === '[data-game-name]' ? [footerBrandSpan] : []),
  };
  globalThis.fetch = async () => ({
    ok: true,
    json: async () => ({ name: '<script>evil</script>\u202E\u200B\\Valkyrie\u2066MU\uFEFF', links: {} }),
  });
  try {
    await loadGameName();
    assert.equal(/[\u200b-\u200f\u202a-\u202e\u2066-\u2069\ufeff<>\\]/.test(footerBrandSpan.textContent), false);
    assert.ok(footerBrandSpan.textContent.includes('ValkyrieMU'));
  } finally {
    globalThis.document = prevDoc;
    globalThis.fetch = prevFetch;
  }
});

test('N124: iconUrl updates favicon and backgroundUrl updates --theme-art, then both restore when cleared', () => {
  assert.deepEqual(
    readWebsiteBrand({ iconUrl: '/website/brand-icon?v=1', backgroundUrl: 'https://example.test/bg.png' }),
    { iconUrl: '/website/brand-icon?v=1', backgroundUrl: 'https://example.test/bg.png' },
  );
  assert.deepEqual(
    readWebsiteBrand({ iconUrl: 'javascript:alert(1)', backgroundUrl: '//evil.test/bg.png' }),
    {},
  );

  const props = new Map();
  const dataset = {};
  const iconLink = {
    href: '/default-icon.png',
    dataset: {},
    getAttribute(k) { return k === 'href' ? this.href : null; },
    removeAttribute(k) { if (k === 'href') this.href = ''; },
  };
  const prevDoc = globalThis.document;
  globalThis.document = {
    documentElement: {
      dataset,
      style: {
        setProperty: (k, v) => props.set(k, v),
        removeProperty: (k) => props.delete(k),
      },
    },
    querySelectorAll: (sel) => (sel.includes('link[rel="icon"]') ? [iconLink] : []),
  };
  try {
    applyWebsiteBrand({ iconUrl: '/website/brand-icon?v=2', backgroundUrl: '/website/brand-background?v=3' });
    assert.equal(iconLink.href, '/website/brand-icon?v=2');
    assert.equal(props.get('--theme-art'), 'url("/website/brand-background?v=3")');
    assert.equal(dataset.brandBackground, 'custom');

    applyWebsiteBrand({});
    assert.equal(iconLink.href, '/default-icon.png');
    assert.equal(props.has('--theme-art'), false);
    assert.equal(dataset.brandBackground, undefined);
  } finally {
    globalThis.document = prevDoc;
  }
});
