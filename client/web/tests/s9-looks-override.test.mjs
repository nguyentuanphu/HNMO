import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const { parseThemeIni, documentLook } = await import(
  pathToFileURL(path.resolve(__dirname, '../public/js/ui/seasonNineLayout.js')).href
);

const S9_THEME_INI = path.resolve(
  __dirname,
  '../../src/bin/Data/Interface/RmlUi/themes/s9/theme.ini',
);

test('themes/s9/theme.ini [Looks] overrides all 28 windows to legacy', () => {
  const text = fs.readFileSync(S9_THEME_INI, 'utf8');
  const sections = parseThemeIni(text);
  const looks = sections.get('Looks');
  assert.ok(looks, '[Looks] section must exist in themes/s9/theme.ini');

  const entries = [...looks.entries()];
  assert.equal(entries.length, 28, `expected 28 [Looks] entries, got ${entries.length}`);

  for (const [fileName, target] of entries) {
    assert.ok(fileName.endsWith('.rml'), `expected .rml key, got ${fileName}`);
    const docName = fileName.slice(0, -4);
    assert.equal(target, 'legacy', `${fileName} must map to legacy in [Looks]`);
    assert.equal(
      documentLook(sections, docName),
      'legacy',
      `documentLook(${docName}) must return 'legacy'`,
    );
  }
});

test('documentLook returns null for windows not listed in [Looks]', () => {
  const text = fs.readFileSync(S9_THEME_INI, 'utf8');
  const sections = parseThemeIni(text);
  assert.equal(documentLook(sections, 'my_inventory'), null);
  assert.equal(documentLook(sections, 'does_not_exist'), null);
});
