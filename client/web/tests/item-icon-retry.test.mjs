import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');

test('itemIcons evicts failed/null models and resets WebGL renderer on context loss', () => {
  const src = fs.readFileSync(path.join(root, 'src/ui/itemIcons.ts'), 'utf8');
  assert.match(src, /webglcontextlost/, 'shared item icon renderer must handle webglcontextlost');
  assert.match(src, /models\.delete\(key\)/, 'failed or null item model loads must be evicted so they retry');
  const deletes = src.match(/models\.delete\(key\)/g) ?? [];
  assert.ok(deletes.length >= 2, `expected eviction on both null return and catch, found ${deletes.length}`);
});

test('itemWindows clears entry.signature when drawItem resolves false so refresh retries', () => {
  const src = fs.readFileSync(path.join(root, 'src/ui/itemWindows.ts'), 'utf8');
  assert.match(
    src,
    /void drawItem\(canvas, item,[^\n]*\)\.then\(\(ok\) => \{\s*if \(!ok && currentEntry\.signature === signature\) currentEntry\.signature = undefined;/,
    'drawItem returning false must clear entry.signature so the next refresh redraws the slot',
  );
});
