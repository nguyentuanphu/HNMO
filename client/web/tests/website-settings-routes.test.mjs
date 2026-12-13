import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));

test('main.ts fetches public website settings via /website/settings, never unproxied /api/website/settings paths', () => {
  const mainSrc = fs.readFileSync(path.resolve(__dirname, '../src/main.ts'), 'utf8');
  assert.doesNotMatch(mainSrc, /['"]\/api\/website\/settings(?:\/public)?['"]/);
  assert.match(mainSrc, /fetch\(\s*'\/website\/settings'\s*\)/);
  assert.match(mainSrc, /fetch\(\s*'\/website\/settings'\s*,\s*\{\s*method:\s*'HEAD'/);
});
