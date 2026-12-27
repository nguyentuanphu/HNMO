// The admin panel ships the committed world-editor.js as it is: neither the server build nor the package builds it.
// This test fails when the file no longer matches its source.
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { buildWorldEditor } from '../tools/build-world-editor.mjs';

const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../..');
const bundle = 'server/src/Web/AdminPanel/wwwroot/js/world-editor.js';

function readShippedBundle() {
  // CI runs "npm run build" before the tests, which overwrites the file, so there the committed one is read.
  const text = process.env.CI
    ? execFileSync('git', ['show', `HEAD:${bundle}`], { cwd: repoRoot, encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 })
    : fs.readFileSync(path.join(repoRoot, bundle), 'utf8');
  return text.replaceAll('\r\n', '\n');
}

test('the shipped world-editor.js is valid and matches its source', async () => {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-world-editor-'));
  try {
    const shipped = readShippedBundle();
    const shippedFile = path.join(directory, 'shipped.mjs');
    fs.writeFileSync(shippedFile, shipped);
    execFileSync(process.execPath, ['--check', shippedFile], { stdio: 'pipe' });

    const rebuiltFile = path.join(directory, 'rebuilt.js');
    await buildWorldEditor(rebuiltFile);

    // Not assert.equal: its message would print both files.
    assert.ok(
      shipped === fs.readFileSync(rebuiltFile, 'utf8'),
      `${bundle} is out of date. Run "node client/web/tools/build-world-editor.mjs" and commit the file.`,
    );
  } finally {
    fs.rmSync(directory, { recursive: true, force: true });
  }
});
