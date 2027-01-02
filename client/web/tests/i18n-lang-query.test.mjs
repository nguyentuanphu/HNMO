import test from 'node:test';
import assert from 'node:assert/strict';

const store = new Map();
globalThis.localStorage = {
  getItem: (k) => (store.has(k) ? store.get(k) : null),
  setItem: (k, v) => { store.set(k, String(v)); },
  removeItem: (k) => { store.delete(k); },
};

const { initialLanguage } = await import('../public/js/i18n.js');

test('?lang=vi wins over saved en and empty storage', () => {
  store.clear();
  assert.equal(initialLanguage('?lang=vi'), 'vi');
  store.set('hnmo.language', 'en');
  assert.equal(initialLanguage('?lang=vi'), 'vi');
});

test('?lang=en wins over saved vi', () => {
  store.set('hnmo.language', 'vi');
  assert.equal(initialLanguage('?lang=en'), 'en');
});

test('missing or unsupported ?lang= falls back to saved choice or en', () => {
  store.clear();
  assert.equal(initialLanguage(''), 'en');
  assert.equal(initialLanguage('?lang=fr'), 'en');
  store.set('hnmo.language', 'vi');
  assert.equal(initialLanguage(''), 'vi');
  assert.equal(initialLanguage('?lang=de'), 'vi');
});
