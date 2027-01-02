import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');

test('itemIcons caps retries with backoff pause, evicts failed/null models, and handles context loss', () => {
  const src = fs.readFileSync(path.join(root, 'src/ui/itemIcons.ts'), 'utf8');
  assert.match(src, /webglcontextlost/, 'shared item icon renderer must handle webglcontextlost');
  assert.match(src, /const MAX_MODEL_RETRIES = 3;/, 'retry cap must prevent hammering missing assets');
  assert.match(src, /MODEL_RETRY_DELAYS_MS\s*=\s*\[1000,\s*3000,\s*6000\]/, 'retries must pause with backoff');
  assert.match(src, /failure\.count >= MAX_MODEL_RETRIES \|\| Date\.now\(\) < failure\.retryAt/, 'modelOf must honor cap and pause');
  assert.match(src, /modelFailures\.delete\(key\)/, 'successful load must clear failure state');
  const deletes = src.match(/models\.delete\(key\)/g) ?? [];
  assert.ok(deletes.length >= 2, `expected eviction on both null return and catch, found ${deletes.length}`);
});

test('itemWindows clears entry.signature and schedules one retry redraw when drawItem resolves false', () => {
  const src = fs.readFileSync(path.join(root, 'src/ui/itemWindows.ts'), 'utf8');
  assert.match(src, /itemModelRetryDelayMs/, 'itemWindows must consult the retry backoff delay');
  assert.match(src, /currentEntry\.signature = undefined;/, 'drawItem returning false must clear entry.signature');
  assert.match(src, /this\.retryTimer = window\.setTimeout\(/, 'itemWindows must schedule a redraw after the pause expires');
  assert.match(src, /if \(this\.retryTimer !== null\) \{ clearTimeout\(this\.retryTimer\);/, 'close() must clear any pending retry timer');
});

test('bmd.fetchBytes evicts rejected fetches so loadModel retry actually hits the network', () => {
  const src = fs.readFileSync(path.join(root, 'src/bmd.ts'), 'utf8');
  assert.match(src, /fileCache\.delete\(resolved\)/, 'fetchBytes must evict rejected promises from fileCache');
});

test('itemIcons clears caches on season change, guards zero-sized canvases and lost WebGL context, and cleans up in finally', () => {
  const src = fs.readFileSync(path.join(root, 'src/ui/itemIcons.ts'), 'utf8');
  assert.match(src, /onSeasonChange\(\(\) => \{\s*models\.clear\(\);\s*modelFailures\.clear\(\);\s*\}\);/, 'season switch must clear item icon caches');
  assert.match(src, /canvas\.width <= 0 \|\| canvas\.height <= 0/, 'drawItem must refuse zero-sized canvases instead of caching blank icons');
  assert.match(src, /isContextLost\?\.\(\) === true/, 'itemIcons must detect lost WebGL contexts before returning true');
  assert.match(src, /\} finally \{\s*holder\.remove\(model\.group\);/, 'drawItem must always detach and reset model.group');
});

test('TradeWindow partner grid clears entry.signature when drawItem fails', () => {
  const src = fs.readFileSync(path.join(root, 'src/ui/itemWindows.ts'), 'utf8');
  const matches = src.match(/currentEntry\.signature = undefined;/g) ?? [];
  assert.ok(matches.length >= 2, `expected both ItemWindow and TradeWindow partner grid to clear signature on failed draw, found ${matches.length}`);
});
