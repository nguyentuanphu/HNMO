import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const js = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../public/js');
const { sanitizeHostBannerLink } = await import(pathToFileURL(path.join(js, 'game/cashShopScript.js')).href);

test('sanitizeHostBannerLink allows only host-website paths and rejects external URLs', () => {
  assert.equal(sanitizeHostBannerLink('', 'https://play.example.com'), '');
  assert.equal(sanitizeHostBannerLink('#', 'https://play.example.com'), '');
  assert.equal(sanitizeHostBannerLink('/topup.html', 'https://play.example.com'), '/topup.html');
  assert.equal(sanitizeHostBannerLink('https://play.example.com/topup.html?season=s9', 'https://play.example.com'), '/topup.html?season=s9');
  assert.equal(sanitizeHostBannerLink('https://external.example.org/News/Notice', 'https://play.example.com'), '');
  assert.equal(sanitizeHostBannerLink('//evil.com/topup.html', 'https://play.example.com'), '');
  assert.equal(sanitizeHostBannerLink('javascript:alert(1)', 'https://play.example.com'), '');
});
