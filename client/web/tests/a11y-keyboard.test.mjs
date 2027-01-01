import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const HERE = path.dirname(fileURLToPath(import.meta.url));

test('settingsWindow.ts exposes role=dialog, aria-modal=true, and Escape-to-close', () => {
  const src = fs.readFileSync(path.join(HERE, '..', 'src', 'ui', 'settingsWindow.ts'), 'utf8');
  assert.match(src, /event\.key === 'Escape'/);
  assert.match(src, /setAttribute\('role',\s*'dialog'\)/);
  assert.match(src, /setAttribute\('aria-modal',\s*'true'\)/);
  assert.match(src, /setAttribute\('aria-label'/);
});
