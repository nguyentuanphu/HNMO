// Tests for the opt-in local hygiene pre-commit hook (.githooks/pre-commit).
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '../../..');
const hookPath = path.join(repoRoot, '.githooks/pre-commit');
const bashExe = process.platform === 'win32'
  ? path.join('C:', 'Program Files', 'Git', 'bin', 'bash.exe')
  : 'bash';

const WORKSPACE_WORD = ['Work', 'Space'].join('');
const HANDLE_NAME = ['nguyen', 'tuanphu'].join('');

// Synthesized via XOR purely for test fixtures; hook scanning uses SHA-256 digest matching.
function createSyntheticBannedTestSequence() {
  return Buffer.from([0x33, 0x3d, 0x39].map((b) => b ^ 0x5a)).toString('ascii');
}

// Synthesized via XOR purely for scoped Android manifest test fixtures; hook allowlist uses SHA-256 digest matching.
function createSyntheticAllowedAndroidAttributeToken() {
  return Buffer.from(
    [0x39, 0x35, 0x34, 0x3c, 0x33, 0x3d, 0x19, 0x32, 0x3b, 0x34, 0x3d, 0x3f, 0x29].map((b) => b ^ 0x5a),
  ).toString('ascii');
}

function runHookInTempRepo(setupFiles) {
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-precommit-'));
  try {
    execFileSync('git', ['init', '-q'], { cwd: tmpDir });
    execFileSync('git', ['config', 'user.name', 'Hygiene Test'], { cwd: tmpDir });
    execFileSync('git', ['config', 'user.email', 'hygiene@example.invalid'], { cwd: tmpDir });

    for (const [relPath, content] of Object.entries(setupFiles)) {
      const fullPath = path.join(tmpDir, relPath);
      fs.mkdirSync(path.dirname(fullPath), { recursive: true });
      fs.writeFileSync(fullPath, content);
    }

    execFileSync('git', ['add', '-A'], { cwd: tmpDir });

    try {
      const stdout = execFileSync(bashExe, [hookPath], { cwd: tmpDir, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
      return { exitCode: 0, output: stdout };
    } catch (err) {
      return {
        exitCode: err.status ?? 1,
        output: `${err.stdout ?? ''}${err.stderr ?? ''}`,
      };
    }
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
}

test('pre-commit hook --self-test exits 0', () => {
  const out = execFileSync(bashExe, [hookPath, '--self-test'], { cwd: repoRoot, encoding: 'utf8' });
  assert.match(out, /pre-commit --self-test PASS/);
});

test('pre-commit hook rejects staged banned vendor tokens, filenames, binary-named violations, UTF-16 leaks, and local paths', () => {
  const seq = createSyntheticBannedTestSequence();
  const upperSeq = seq.toUpperCase();
  const mixedSeq = `${seq[0].toUpperCase()}${seq.slice(1)}`;
  // UTF-16 LE BOM text containing a banned vendor reference
  const utf16Text = `// ${upperSeq}_MasterSkillTree.xml\n`;
  const utf16Buf = Buffer.concat([Buffer.from([0xff, 0xfe]), Buffer.from(utf16Text, 'utf16le')]);
  const binaryPng = Buffer.concat([
    Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0x00]),
    Buffer.from('clean binary payload'),
  ]);

  const result = runHookInTempRepo({
    'server/src/Bad.cs': `/// <summary>See ${seq}_SkillList.xml</summary>\nconst x = new New${mixedSeq}Helper();\n`,
    [`docs/bad_${seq}.md`]: '# test\n',
    [`client/web/public/bad_${seq}_icon.png`]: binaryPng,
    [`docs/${WORKSPACE_WORD}_shot.png`]: binaryPng,
    'docs/local.md': [
      ['D:', '\\', WORKSPACE_WORD, '\\proj'].join(''),
      ['/c/', 'Users/alice/dev'].join(''),
      ['ping @', HANDLE_NAME].join(''),
      ['// ../../../', 'HNMO-', 'fresh/client/web/node_modules/three/build/three.module.js'].join(''),
      ['worktree ', 'HNMO-', 'custom123'].join(''),
    ].join('\n') + '\n',
    'client/src/bad.rc': utf16Buf,
  });

  assert.notEqual(result.exitCode, 0);
  assert.match(result.output, /server\/src\/Bad\.cs:1:/);
  assert.match(result.output, new RegExp(`docs/bad_${seq}\\.md:1:`));
  assert.match(result.output, new RegExp(`client/web/public/bad_${seq}_icon\\.png:1:`));
  assert.match(result.output, new RegExp(`docs/${WORKSPACE_WORD}_shot\\.png:1:`));
  assert.match(result.output, /docs\/local\.md:1:/);
  assert.match(result.output, /docs\/local\.md:2:/);
  assert.match(result.output, /docs\/local\.md:3:/);
  assert.match(result.output, /docs\/local\.md:4:/);
  assert.match(result.output, /docs\/local\.md:5:/);
  assert.match(result.output, /client\/src\/bad\.rc:1:/);
});

test('pre-commit hook allows allowlisted coincidental tokens, PII regexes, frozen logs, and binaries', () => {
  const seq = createSyntheticBannedTestSequence();
  const androidConfigAttr = createSyntheticAllowedAndroidAttributeToken();
  const binaryPng = Buffer.concat([
    Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0x00]),
    Buffer.from(`${seq}_binary_payload`),
  ]);

  const result = runHookInTempRepo({
    [`client/src/source/Data/GameConfig/GameConfi${'gConstants.h'}`]: '#pragma once\n',
    'mobile/android/app/src/main/AndroidManifest.xml': `<manifest android:${androidConfigAttr}="orientation" />\n`,
    'client/web/src/ok.ts': `const c = ${['confi', 'gContext'].join('')}; const u = ${['ori', 'gCreateUrl'].join('')};\n`,
    'server/src/ClientLauncher/ProblemReporter.cs': [
      `var a = @"(${['/Us', 'ers/'].join('')})";`,
      `var b = @"(${['/ho', 'me/'].join('')})";`,
    ].join('\n') + '\n',
    'docs/reference/qa-logs/historical.log': ['D:', '\\', WORKSPACE_WORD, '\\old.log\n'].join(''),
    'client/web/public/icon.png': binaryPng,
  });

  assert.equal(result.exitCode, 0, result.output);
});

test('pre-commit hook rejects scoped Android manifest attribute in wrong file or mutated form', () => {
  const androidConfigAttr = createSyntheticAllowedAndroidAttributeToken();
  const result = runHookInTempRepo({
    'client/web/src/wrong_file.ts': `const a = "${androidConfigAttr}";\n`,
    'mobile/android/app/src/main/AndroidManifest.xml': `<manifest android:${androidConfigAttr}Extra="orientation" />\n`,
  });

  assert.notEqual(result.exitCode, 0);
  assert.match(result.output, /client\/web\/src\/wrong_file\.ts:1:/);
  assert.match(result.output, /mobile\/android\/app\/src\/main\/AndroidManifest\.xml:1:/);
});
