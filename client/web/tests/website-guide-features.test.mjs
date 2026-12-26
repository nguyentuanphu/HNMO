import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

import { resolveRequestedGuideSeason } from '../public/js/websiteGuide.js';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const guideHtml = fs.readFileSync(path.resolve(__dirname, '../public/guide.html'), 'utf8');

test('resolveRequestedGuideSeason normalizes ?season= and ?realm= parameters', () => {
  assert.equal(resolveRequestedGuideSeason('?season=s9'), 's9');
  assert.equal(resolveRequestedGuideSeason('?season=Season6.3'), 's6');
  assert.equal(resolveRequestedGuideSeason('?realm=classic'), 'classic');
  assert.equal(resolveRequestedGuideSeason('?season=arena'), 'arena');
  assert.equal(resolveRequestedGuideSeason('?season=unknown'), null);
  assert.equal(resolveRequestedGuideSeason(''), null);
});

test('guide.html tags matching data-feature attributes across EN and VI tables', () => {
  const enFeatures = [...guideHtml.matchAll(/<table data-guide-lang="en">([\s\S]*?)<\/table>/g)]
    .flatMap((m) => [...m[1].matchAll(/data-feature="([^"]+)"/g)].map((x) => x[1]))
    .sort();
  const viFeatures = [...guideHtml.matchAll(/<table data-guide-lang="vi"[^>]*>([\s\S]*?)<\/table>/g)]
    .flatMap((m) => [...m[1].matchAll(/data-feature="([^"]+)"/g)].map((x) => x[1]))
    .sort();
  assert.ok(enFeatures.length > 0);
  assert.deepEqual(enFeatures, viFeatures);
});
