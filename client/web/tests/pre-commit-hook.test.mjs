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
const HANDLE_NAME = ['nguyen', 'tuan', 'phu'].join('');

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

test('pre-commit hook rejects staged banned vendor tokens, filenames, binary-named violations, UTF-16 leaks, local paths, qa-logs, secrets, public IPs, K5 links, NUL, .map & redacts output', () => {
  const seq = createSyntheticBannedTestSequence();
  const upperSeq = seq.toUpperCase();
  const mixedSeq = `${seq[0].toUpperCase()}${seq.slice(1)}`;
  const utf16Text = `// ${upperSeq}_MasterSkillTree.xml\n`;
  const utf16Buf = Buffer.concat([Buffer.from([0xff, 0xfe]), Buffer.from(utf16Text, 'utf16le')]);
  const binaryPng = Buffer.concat([
    Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0x00]),
    Buffer.from('IHDR_clean_binary_payload'),
  ]);
  const leakPng = Buffer.concat([
    Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0x00]),
    Buffer.from([`// ${seq}_payload `, 'D:', '\\', WORKSPACE_WORD, '\\bin_leak'].join('')),
  ]);
  const pemHdr = ['-----BEGIN ', 'REDACTHEAD KEY REDACTTAIL PRIVATE KEY-----'].join('');
  const ghTok = ['gh', 'p_REDACTHEAD0123456789abcdefREDACTTAIL'].join('');
  const ghDomain = ['git', 'hub.com'].join('');
  const altHandle = ['H', 'Nguyen'].join('');

  const pubIp = ['8.8.', '8.8'].join('');
  const vpsIp = ['45.77.', '12.34'].join('');
  const kvCfg = ['api_key_', 'config = "REDACTHEAD9876543210', 'TsRqPoNmLkREDACTTAIL"'].join('');
  const kvCode = ['secret_', 'code = "REDACTHEAD1234567890', 'RuTyAlSkDjREDACTTAIL"'].join('');

  const result = runHookInTempRepo({
    'server/src/Bad.cs': `/// <summary>See ${seq}_REDACTHEAD_Vendor_REDACTTAIL.xml</summary>\nconst x = new New${mixedSeq}Helper();\n`,
    [`docs/bad_${seq}.md`]: '# test\n',
    [`client/web/public/bad_${seq}_icon.png`]: binaryPng,
    [`docs/${WORKSPACE_WORD}_shot.png`]: binaryPng,
    'docs/local.md': [
      ['D:', '\\', WORKSPACE_WORD, '\\REDACTHEAD\\REDACTTAIL'].join(''),
      ['/c/', 'Users/alice/dev'].join(''),
      ['ping @', HANDLE_NAME].join(''),
      ['// ../../../', 'HNMO-', 'fresh/client/web/node_modules/three/build/three.module.js'].join(''),
      ['worktree ', 'HNMO-', 'custom123'].join(''),
      `author=${altHandle}`,
    ].join('\n') + '\n',
    'client/src/bad.rc': utf16Buf,
    'docs/reference/qa-logs/historical.log': ['D:', '\\', WORKSPACE_WORD, '\\qa_leak.log\n'].join(''),
    'server/docs-website/docs/guide.mdx': `See https://${ghDomain}/example/k5-shipped\n`,
    'server/src/secrets.ts': `${pemHdr}\nconst t = "${ghTok}";\nconst ip = "${pubIp}";\nVPS (${vpsIp})\nLinux server connected to ${vpsIp}\nversion = "1.0" connecting to ${vpsIp}\nconst ${kvCfg};\nconst ${kvCode};\n`,
    'client/web/src/nul-bypass.ts': Buffer.concat([Buffer.from('const a = 1;\0\n'), Buffer.from(['// D:', '\\', WORKSPACE_WORD, '\\nul\n'].join(''))]),
    'client/web/public/app.js.map': `{"version":3,"sources":["https://${ghDomain}/example/map-leak"],"sourcesContent":["const api_secre\\u0074\\u003d\\u0022ESCAPEDSECRET\\u005fHEAD99body88\\u005fTAIL\\u0022;\\n// D\\u003A\\\\\\u0057orkSpace\\\\ESCAPEDPATH_HEAD\\\\leak\\\\ESCAPEDPATH_TAIL\\nconst ep\\u003d\\u002245\\u002e77\\u002e88\\u002e99\\u0022;"]}\n`,
    'client/web/public/malformed.js.map': '{"version":3,"sourcesContent":["BROKENMAP_HEAD_NOT_ECHOED_TAIL"',
    'client/web/public/leak_payload.png': leakPng,
  });

  assert.notEqual(result.exitCode, 0);
  assert.match(result.output, /server\/src\/Bad\.cs:1: \[banned-vendor\] sha256:/);
  assert.match(result.output, new RegExp(`docs/bad_${seq}\\.md:1: \\[banned-vendor-path\\] sha256:`));
  assert.match(result.output, new RegExp(`client/web/public/bad_${seq}_icon\\.png:1: \\[banned-vendor-path\\] sha256:`));
  assert.match(result.output, new RegExp(`docs/${WORKSPACE_WORD}_shot\\.png:1: \\[local-path-or-handle-path\\] sha256:`));
  assert.match(result.output, /docs\/local\.md:1: \[local-path-or-handle\] sha256:/);
  assert.match(result.output, /docs\/local\.md:2: \[local-path-or-handle\] sha256:/);
  assert.match(result.output, /docs\/local\.md:3: \[local-path-or-handle\] sha256:/);
  assert.match(result.output, /docs\/local\.md:4: \[local-path-or-handle\] sha256:/);
  assert.match(result.output, /docs\/local\.md:5: \[local-path-or-handle\] sha256:/);
  assert.match(result.output, /docs\/local\.md:6: \[local-path-or-handle\] sha256:/);
  assert.match(result.output, /client\/src\/bad\.rc:1: \[banned-vendor\] sha256:/);
  assert.match(result.output, /docs\/reference\/qa-logs\/historical\.log:1: \[local-path-or-handle\] sha256:/);
  assert.match(result.output, /server\/docs-website\/docs\/guide\.mdx:1: \[github-link\] sha256:/);
  assert.match(result.output, /server\/src\/secrets\.ts:1: \[secret\] sha256:/);
  assert.match(result.output, /server\/src\/secrets\.ts:2: \[secret\] sha256:/);
  assert.match(result.output, /server\/src\/secrets\.ts:3: \[public-ipv4\] sha256:/);
  assert.match(result.output, /server\/src\/secrets\.ts:4: \[public-ipv4\] sha256:/);
  assert.match(result.output, /server\/src\/secrets\.ts:5: \[public-ipv4\] sha256:/);
  assert.match(result.output, /server\/src\/secrets\.ts:6: \[public-ipv4\] sha256:/);
  assert.match(result.output, /server\/src\/secrets\.ts:7: \[secret\] sha256:/);
  assert.match(result.output, /server\/src\/secrets\.ts:8: \[secret\] sha256:/);
  assert.match(result.output, /client\/web\/src\/nul-bypass\.ts:2: \[local-path-or-handle\] sha256:/);
  assert.match(result.output, /client\/web\/public\/app\.js\.map:1: \[github-link\] sha256:/);
  assert.match(result.output, /client\/web\/public\/app\.js\.map:4: \[secret\] sha256:/);
  assert.match(result.output, /client\/web\/public\/app\.js\.map:5: \[local-path-or-handle\] sha256:/);
  assert.match(result.output, /client\/web\/public\/app\.js\.map:6: \[public-ipv4\] sha256:/);
  assert.match(result.output, /client\/web\/public\/malformed\.js\.map:1: \[malformed-source-map\] sha256:/);
  assert.match(result.output, /client\/web\/public\/leak_payload\.png:1: \[banned-vendor\] sha256:/);
  for (const leak of ['REDACTHEAD', 'REDACTTAIL', 'ESCAPEDSECRET', '99body88', 'ESCAPEDPATH', 'BROKENMAP', 'example/k5-shipped', '45.77', '12.34', '88.99', ghTok, pemHdr]) {
    assert.equal(result.output.includes(leak), false, `hook leaked unredacted marker: ${leak}`);
  }
});

test('pre-commit hook allows allowlisted coincidental tokens, PII regexes, non-shipped docs links, private IPs, and clean binaries', () => {
  const androidConfigAttr = createSyntheticAllowedAndroidAttributeToken();
  const ghDomain = ['git', 'hub.com'].join('');
  const binaryPng = Buffer.concat([
    Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0x00]),
    Buffer.from('IHDR_clean_binary_payload'),
  ]);

  const result = runHookInTempRepo({
    [`client/src/source/Data/GameConfig/GameConfi${'gConstants.h'}`]: '#pragma once\n',
    'mobile/android/app/src/main/AndroidManifest.xml': `<manifest android:${androidConfigAttr}="orientation" />\n`,
    'client/web/src/ok.ts': `const c = ${['confi', 'gContext'].join('')}; const u = ${['ori', 'gCreateUrl'].join('')};\n`,
    'server/src/ClientLauncher/ProblemReporter.cs': [
      `var a = @"(${['/Us', 'ers/'].join('')})";`,
      `var b = @"(${['/ho', 'me/'].join('')})";`,
    ].join('\n') + '\n',
    'client/web/src/App.axaml': `<Application xmlns="https://${ghDomain}/avaloniaui" />\n`,
    'docs/audit/dev-note.md': `Internal reference: https://${ghDomain}/example/dev-only\n`,
    'client/web/src/net.ts': `const ips = ["10.0.0.1", "172.16.0.1", "192.168.1.1", "127.0.0.1", "100.64.0.1", "192.0.2.1"]; // Version=${['4.0.', '0.0'].join('')} OID (${['2.5.', '29.17'].join('')})\n`,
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
