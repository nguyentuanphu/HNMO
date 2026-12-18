import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));

test('main.ts fetches public website settings via /website/settings and measures ping via GET /health', () => {
  const mainSrc = fs.readFileSync(path.resolve(__dirname, '../src/main.ts'), 'utf8');
  assert.doesNotMatch(mainSrc, /['"]\/api\/website\/settings(?:\/public)?['"]/);
  assert.match(mainSrc, /fetch\(\s*'\/website\/settings'\s*\)/);
  assert.match(mainSrc, /websiteSettingsUrlForSeason\(/);
  assert.match(mainSrc, /syncVipBodyClass\(/);
  assert.match(mainSrc, /window\.addEventListener\(\s*'hnmo-vip-open'\s*,\s*\(\)\s*=>\s*\{\s*if\s*\(\s*!vipEnabled\s*\)\s*return;/);
  assert.doesNotMatch(mainSrc, /fetch\(\s*'\/website\/settings'\s*,\s*\{\s*method:\s*'HEAD'/);
  assert.match(mainSrc, /fetch\(\s*'\/health'\s*,\s*\{\s*method:\s*'GET'/);
});
