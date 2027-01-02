import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

import { T } from '../public/js/game/events.js';

const here = path.dirname(fileURLToPath(import.meta.url));
const viCatalogPath = path.join(here, '../public/data/lang/vi.json');

test('every English event string in T exists in public/data/lang/vi.json', () => {
  const catalog = JSON.parse(fs.readFileSync(viCatalogPath, 'utf8'));
  const texts = catalog.texts;
  assert.ok(texts && typeof texts === 'object', 'vi.json must contain a texts map');

  const keys = [];
  for (const name of Object.keys(T)) {
    const val = T[name];
    if (Array.isArray(val)) {
      keys.push(...val);
    } else if (typeof val === 'string') {
      keys.push(val);
    }
  }

  const missing = keys.filter((k) => !(k in texts));
  assert.deepEqual(missing, [], `Missing in vi.json: ${missing.join(' | ')}`);
  assert.ok(keys.length >= 60, `Expected at least 60 event strings, got ${keys.length}`);
});
