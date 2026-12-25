import test from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

// Georgia on Windows has no letters like "ắ", "ầ" or "ề": the browser puts the accent beside the letter ("Bă ́t đâ ̀u").
// The round help button shows only the letter "i" and may keep it.
const ONLY_LATIN = /#guideButton \{[^}]*\}/;

test('No website or game text uses a font without the Vietnamese letters', () => {
  const root = fileURLToPath(new URL('../public/', import.meta.url));
  const files = readdirSync(root).filter(name => /\.(css|html)$/.test(name)).map(name => root + name);
  files.push(fileURLToPath(new URL('../../../server/src/Web/AdminPanel/Pages/WebsiteAppearance.razor.css', import.meta.url)));
  assert.ok(files.length > 10);
  const found = files.filter(file => /\bGeorgia\b/.test(readFileSync(file, 'utf8').replace(ONLY_LATIN, '')));
  assert.deepEqual(found, []);
});
