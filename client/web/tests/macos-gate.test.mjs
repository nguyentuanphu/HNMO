import test from 'node:test';
import assert from 'node:assert/strict';
import cp from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '../../..');
const testScript = path.join(repoRoot, 'client/web/tools/ci/test-macos-gate.sh');
const workflowPath = path.join(repoRoot, '.github/workflows/hnmo-package.yml');

function findBash() {
  const candidates = ['bash'];
  if (process.platform === 'win32') {
    if (process.env.ProgramFiles) {
      candidates.unshift(path.join(process.env.ProgramFiles, 'Git', 'bin', 'bash.exe'));
    }
    if (process.env['ProgramFiles(x86)']) {
      candidates.push(path.join(process.env['ProgramFiles(x86)'], 'Git', 'bin', 'bash.exe'));
    }
  }
  for (const cmd of candidates) {
    if (!cmd) continue;
    const res = cp.spawnSync(cmd, ['--version'], { stdio: 'ignore' });
    if (res.status === 0) return cmd;
  }
  return null;
}

test('macos-gate.sh handles >200 KB diffs without SIGPIPE, empty diffs fail-safe, and sparse checkout', (t) => {
  const bash = findBash();
  if (!bash) {
    t.skip('bash is not available');
    return;
  }
  const res = cp.spawnSync(bash, [testScript], { cwd: repoRoot, encoding: 'utf8' });
  assert.equal(res.status, 0, `test-macos-gate.sh failed:\n${res.stdout}\n${res.stderr}`);
  assert.match(res.stdout, /, 0 failed/);
});

test('hnmo-package.yml changes job sparse-checks out client/web/tools/ci and calls macos-gate.sh', () => {
  const yml = fs.readFileSync(workflowPath, 'utf8');
  assert.match(yml, /sparse-checkout:\s*\|\r?\n\s*\.github\r?\n\s*client\/web\/tools\/ci/);
  assert.match(yml, /bash client\/web\/tools\/ci\/macos-gate\.sh/);
});
