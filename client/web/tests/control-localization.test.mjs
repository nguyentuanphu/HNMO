import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { runInNewContext } from 'node:vm';

const control = readFileSync(new URL('../public/control.html', import.meta.url), 'utf8');
const script = readFileSync(new URL('../public/js/controlPage.js', import.meta.url), 'utf8');
const { i18n, consoleCopy, dynamicCopy, locales } = runInNewContext(
  script.slice(script.indexOf('const i18n ='), script.indexOf('const locales =')) +
    script.slice(script.indexOf('const locales ='), script.indexOf('function copy(')) +
    '\n({ i18n, consoleCopy, dynamicCopy, locales })',
);

function placeholders(copyText) {
  return [...copyText.matchAll(/\{(\w+)\}/g)].map(match => match[1]).sort();
}

test('control page exposes English and Vietnamese translations only', () => {
  const englishKeys = Object.keys(i18n.en).sort();
  const usedKeys = [...control.matchAll(/data-i18n="([^"]+)"/g)].map(match => match[1]);
  assert.deepEqual([...locales], ['en', 'vi']);
  assert.deepEqual(Object.keys(i18n).sort(), ['en', 'vi']);
  assert.deepEqual(Object.keys(consoleCopy).sort(), ['en', 'vi']);
  assert.doesNotMatch(control, /\bid="lang(?:De|Zh)"/);

  for (const locale of ['en', 'vi']) {
    assert.deepEqual(Object.keys(i18n[locale]).sort(), englishKeys, locale);
    assert.equal(consoleCopy[locale].length, consoleCopy.en.length, locale);

    for (const key of usedKeys) {
      assert.ok(i18n[locale][key]?.trim(), `${locale}: missing HTML label ${key}`);
    }
    for (const [key, text] of Object.entries(i18n[locale])) {
      assert.ok(text.trim(), `${locale}: empty translation ${key}`);
    }
    for (const text of consoleCopy[locale]) {
      assert.ok(text.trim(), `${locale}: empty action label`);
    }
  }

  const dynamicKeys = [...(control + '\n' + script).matchAll(/(?:data-copy(?:-title)?="|\bcopy\(\s*')([\w]+)/g)].map(match => match[1]);
  for (const key of dynamicKeys) {
    assert.ok(Object.hasOwn(dynamicCopy, key), `missing runtime key ${key}`);
  }
  for (const [key, translations] of Object.entries(dynamicCopy)) {
    assert.equal(translations.length, locales.length, key);
    for (const [index, text] of translations.entries()) {
      assert.ok(text?.trim(), `${locales[index]}: missing runtime key ${key}`);
      assert.deepEqual(placeholders(text), placeholders(translations[0]), `${locales[index]}: ${key}`);
    }
  }
});
