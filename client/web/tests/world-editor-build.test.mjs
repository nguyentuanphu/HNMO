import assert from 'node:assert/strict';
import fsp from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

import { checkWorldEditorMatchesSource } from '../tools/build-world-editor.mjs';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const COMMITTED_BUNDLE = path.resolve(HERE, '../../../server/src/Web/AdminPanel/wwwroot/js/world-editor.js');

test('i304(a): committed world-editor.js matches source build without CI', async () => {
  const result = await checkWorldEditorMatchesSource(COMMITTED_BUNDLE);
  assert.equal(result.ok, true, result.reason || 'committed world-editor.js is stale relative to src/worldEditor.ts');
});

test('i304(a) negative control: checkWorldEditorMatchesSource fails when bundle drifts or .map exists', async () => {
  const dir = await fsp.mkdtemp(path.join(os.tmpdir(), 'hnmo-we-drift-'));
  try {
    const staleJs = path.join(dir, 'world-editor.js');
    await fsp.writeFile(staleJs, 'console.log("stale bundle");\n', 'utf8');
    const drift = await checkWorldEditorMatchesSource(staleJs);
    assert.equal(drift.ok, false);
    assert.match(drift.reason, /differs from source build/);

    const cleanContent = await fsp.readFile(COMMITTED_BUNDLE, 'utf8');
    await fsp.writeFile(staleJs, cleanContent, 'utf8');
    await fsp.writeFile(`${staleJs}.map`, '{"version":3,"sources":[]}', 'utf8');
    const withMap = await checkWorldEditorMatchesSource(staleJs);
    assert.equal(withMap.ok, false);
    assert.match(withMap.reason, /Unexpected source map/);
  } finally {
    await fsp.rm(dir, { recursive: true, force: true });
  }
});
