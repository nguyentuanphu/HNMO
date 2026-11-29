import test from 'node:test';
import assert from 'node:assert/strict';
import { readWebsiteBrand } from '../public/js/websiteBrand.js';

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
