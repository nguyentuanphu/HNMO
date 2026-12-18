// Part B repository hygiene guard for web, mobile, and admin web surfaces.
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import {
  assertCleanWorldEditorOutputs,
  buildWorldEditor,
  normalizeBundleSourcePath,
  sanitizeWorldEditorBundle,
  sanitizeWorldEditorSourceMap,
} from '../tools/build-world-editor.mjs';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '../../..');

const BANNED_SEQ_SHA256 = 'b7b147d5ee37576596219f9b3ae33bb92cff7062881e594ba69accac68def322';
const BANNED_TRIGRAM_CACHE = new Uint8Array(26 * 26 * 26);

const HANDLE_NAME = ['nguyen', 'tuanphu'].join('');
const WORKSPACE_WORD = ['Work', 'Space'].join('');
const QA_I135 = ['qa-', 'i135'].join('');
const QA_I129 = ['qa-', 'i129'].join('');
const DEMO_WT = ['HNMO-', 'c508'].join('');
const WIN_WT = ['HNMO-', 'win'].join('');
const DESKTOP_WT = ['HNMO-', 'desktop'].join('');
const FRESH_WT = ['HNMO-', 'fresh'].join('');
const S9ART_WT = ['HNMO-', 's9art'].join('');
const S9SCREENS_WT = ['HNMO-', 's9screens'].join('');
const S9ITEMS_WT = ['HNMO-', 's9-items'].join('');
const BENCHA_WT = ['HNMO-', 'benchA'].join('');
const BALLOON_WT = ['HNMO-', '509balloon'].join('');
const BUILD_WT = ['HNMO-', 'build'].join('');
const CLAUDE_DESKTOP_WT = ['HNMO-', 'claude-desktop'].join('');
const CLIP_WT = ['HNMO-', 'clip'].join('');
const DATA_WT = ['HNMO-', 'data'].join('');
const FIX3B_WT = ['HNMO-', 'fix3b'].join('');
const SWEEP_WT = ['HNMO-', 'sweep'].join('');
const JOB9_WT = ['HNMO-', 'job9'].join('');
const AG_WT = ['HNMO-', 'ag'].join('');
const REF_WT = ['hnmo-', 'reference'].join('');
const RELEASE_WT_RE = ['HNMO-', '10[0-9]-[A-Za-z][A-Za-z0-9_-]*(?![A-Za-z0-9_.-]*\\.patch)'].join('');

const IDENTIFIER_TOKEN_RE = /[A-Za-z0-9_]+/g;

const WIN_DRIVE_RE = /(?<![\p{L}\p{N}_:\\.%])[A-Za-z]:(?:\\\\|\\|\/)/gu;
const MSYS_DRIVE_RE = new RegExp(`/(?:c|d)/(?:Users|${WORKSPACE_WORD}|MuOnline|hnmo)/`, 'gi');
const UNIX_HOME_RE = /\/(?:Users|home)\/[A-Za-z0-9._-]+/g;
const WORKSPACE_RE = new RegExp(
  `(?<![A-Za-z0-9])(?:${WORKSPACE_WORD}|${QA_I135}|${QA_I129}|${DEMO_WT}|${WIN_WT}(?!-(?:x64|arm64))|${DESKTOP_WT}|${FRESH_WT}|${S9ART_WT}|${S9SCREENS_WT}|${S9ITEMS_WT}|${BENCHA_WT}|${BALLOON_WT}|${BUILD_WT}|${CLAUDE_DESKTOP_WT}|${CLIP_WT}|${DATA_WT}|${FIX3B_WT}|${SWEEP_WT}|${JOB9_WT}|${AG_WT}|${REF_WT}|${RELEASE_WT_RE})(?![A-Za-z0-9])`,
  'g',
);
const HNMO_PREFIX = ['HN', 'MO'].join('');
const WORKTREE_MENTION_RE = new RegExp(
  `(?:\\bworktree\\s+[\`'"]?(?:${HNMO_PREFIX}|hnmo)-[A-Za-z0-9_.-]+|\\b(?:${HNMO_PREFIX}|hnmo)-[A-Za-z0-9_.-]+[\`'"]?\\s+worktree\\b)`,
  'g',
);
const WORKTREE_TRAVERSAL_RE = new RegExp(
  `(?:(?:\\.\\.[\\\\/])+(?:${HNMO_PREFIX}|hnmo)-[A-Za-z0-9_.-]+[\\\\/]|(?<![A-Za-z0-9._-])(?:${HNMO_PREFIX}|hnmo)-[A-Za-z0-9_.-]+[\\\\/](?:client|server|docs|mobile|tools|web|save)\\b)`,
  'g',
);
const BUNDLED_ANCESTOR_BANNER_RE = /^\/\/\s*(?:\.\.[\\/])+/;
const AT_HANDLE_RE = new RegExp(`@${HANDLE_NAME}(?![A-Za-z0-9])`, 'gi');
const BARE_HANDLE_RE = new RegExp(`(?<![A-Za-z0-9])${HANDLE_NAME}(?![A-Za-z0-9])`, 'gi');
const GITHUB_URL_RE = /https?:\/\/(?:[\w.-]+\.)?github\.(?:com|io|usercontent\.com)\/[^\s)>\]"']+/gi;

const EXCLUDED_DIRS = new Set([
  '.git',
  'bin',
  'obj',
  'out',
  'dist',
  'node_modules',
  '.vs',
  'TestResults',
  'playwright-report',
  'test-results',
  '.gradle',
  'Pods',
  '.vite',
]);

const EXCLUDED_REL_DIRS = new Set([
  'client/web/public/js',
  'client/web/save',
]);

const BINARY_EXTS = new Set([
  '.png', '.jpg', '.jpeg', '.webp', '.gif', '.ico', '.bmp', '.tga',
  '.ozj', '.ozt', '.ozb', '.ozg', '.ozd', '.bmd', '.map', '.att',
  '.obj', '.mp3', '.wav', '.ogg', '.opus', '.otf', '.ttf', '.swf',
  '.psd', '.lib', '.dll', '.exe', '.pdb', '.pak', '.hpk', '.zip',
  '.tar', '.gz', '.pdf', '.woff2', '.ktx2', '.tsbuildinfo',
  '.wasm', '.node', '.so', '.dylib', '.a', '.o', '.class', '.jar',
  '.dex', '.apk', '.aab',
]);

const REQUIRED_SCAN_ROOTS = [
  'client/web/src',
  'client/web/public',
  'client/web/bridge',
  'client/web/tray',
  'client/web/tools',
  'client/web/tests',
  'server/src/Web',
];

const OPTIONAL_SCAN_ROOTS = [
  'mobile',
];

const REQUIRED_OPAQUE_ALLOWLIST = [
  {
    relPath: 'client/web/public/vendor/three/examples/jsm/libs/zstddec.module.js',
    substring: 'let A,I,B;const g={env:{emscripten_notify_memory_growth:',
  },
];

const REQUIRED_ALLOWED_TOKENS = [
  ['Confi', 'gChecks'].join(''),
  ['Confi', 'gCreateAsync'].join(''),
  ['ori', 'gCreate'].join(''),
  ['__ori', 'gCreate'].join(''),
];

const TRANSITIONAL_ALLOWED_TOKENS = new Set([
  ['ori', 'gCreateUrl'].join(''),
  ['confi', 'gClassic'].join(''),
]);

const REQUIRED_SCOPED_TOKEN_HASHES = [
  {
    relPath: 'mobile/android/app/src/main/AndroidManifest.xml',
    tokenSha256: '2588f788f5e11078f4b8566cf1a79d44b27479fd06467c7944df9dcd62f14b45',
  },
];

const REQUIRED_LOCAL_PATH_ALLOWLIST = [
  { relPath: 'client/web/tests/reconnect-real/.env.example', substring: ['/home/', 'hnmo/rc'].join('') },
  { relPath: 'client/web/tests/reconnect-real/README.md', substring: ['/home/', 'hnmo/rc-publish'].join('') },
  { relPath: 'client/web/tests/reconnect-real/reconnect-real-ticket.spec.ts', substring: ['/home/', 'hnmo/rc'].join('') },
  { relPath: 'client/web/tests/reconnect-real/run-audit.sh', substring: ['/home/', 'hnmo/rc'].join('') },
  { relPath: 'client/web/tests/reconnect-real/stack.sh', substring: ['/home/', 'hnmo/rc'].join('') },
  { relPath: 'client/web/tests/reconnect-real/support.ts', substring: ['/home/', 'hnmo/rc'].join('') },
  { relPath: 'client/web/tests/auto-errors.test.mjs', substring: ['/home/', 'private-name.js'].join('') },
  { relPath: 'client/web/tests/e2e/crash-watch.spec.ts', substring: ["'C:", "\\\\'"].join('') },
  { relPath: 'client/web/tests/launchers.test.mjs', substring: ['C:', '\\\\Program Files\\\\Git\\\\bin\\\\bash.exe'].join('') },
  { relPath: 'client/web/tests/r2-upload.test.mjs', substring: ['C:', '\\\\Program Files\\\\Git\\\\bin\\\\bash.exe'].join('') },
  { relPath: 'client/web/tools/hnmo/smoke-security-obfuscated.py', substring: ['C:', '\\Program Files\\nodejs\\node.exe'].join('') },
  { relPath: 'client/web/tools/test_update_manifest.py', substring: ['C:', '\\\\Users\\\\x'].join('') },
  { relPath: 'server/src/Web/Map/wwwroot/js/system-production.js', substring: ['/g:', '/file:'].join('') },
  { relPath: 'server/src/Web/AdminPanel/Pages/ImportServer.razor', substring: ['placeholder="C:', '\\MuServer"'].join('') },
];

const TRANSITIONAL_LOCAL_PATH_ALLOWLIST = [
  { relPath: 'client/web/tools/hnmo/smoke-security-obfuscated.py', substring: ['C:', '\\Program Files\\Git\\'].join('') },
  { relPath: 'client/web/tools/hnmo/verify-linux-container.sh', substring: ['/home/', 'hnmo'].join('') },
];

function decodeTextBuffer(buf) {
  if (buf.length >= 2 && buf[0] === 0xff && buf[1] === 0xfe) {
    return buf.subarray(2).toString('utf16le');
  }
  if (buf.length >= 2 && buf[0] === 0xfe && buf[1] === 0xff) {
    const swapped = Buffer.allocUnsafe(buf.length - 2);
    for (let i = 2; i + 1 < buf.length; i += 2) {
      swapped[i - 2] = buf[i + 1];
      swapped[i - 1] = buf[i];
    }
    return swapped.toString('utf16le');
  }
  if (buf.includes(0)) return null;
  return buf.toString('utf8');
}

function collectTextFiles(rootDir, requiredRoots, optionalRoots = []) {
  const presentRoots = [];
  for (const relRoot of requiredRoots) {
    const absRoot = path.join(rootDir, relRoot);
    if (!fs.existsSync(absRoot)) {
      throw new Error(`Expected hygiene scan root is missing: ${relRoot}`);
    }
    presentRoots.push(relRoot);
  }
  for (const relRoot of optionalRoots) {
    if (fs.existsSync(path.join(rootDir, relRoot))) {
      presentRoots.push(relRoot);
    }
  }

  if (fs.existsSync(path.join(rootDir, '.git'))) {
    const raw = execFileSync('git', ['-C', rootDir, 'ls-files', '-z'], {
      maxBuffer: 50 * 1024 * 1024,
    });
    const out = [];
    for (const rawPath of raw.toString('utf8').split('\0')) {
      if (!rawPath) continue;
      const rel = rawPath.replace(/\\/g, '/');
      if (!presentRoots.some((r) => rel.startsWith(`${r}/`))) continue;
      const full = path.join(rootDir, rel);
      if (!fs.existsSync(full) || !fs.statSync(full).isFile()) continue;
      const ext = path.extname(rel).toLowerCase();
      if (BINARY_EXTS.has(ext)) {
        out.push({ relPath: rel, lines: [], hasTextContent: false });
        continue;
      }
      const text = decodeTextBuffer(fs.readFileSync(full));
      if (text === null) {
        out.push({ relPath: rel, lines: [], hasTextContent: false });
        continue;
      }
      out.push({ relPath: rel, lines: text.split(/\r?\n/), hasTextContent: true });
    }
    return out;
  }

  const out = [];
  for (const relRoot of presentRoots) {
    const stack = [path.join(rootDir, relRoot)];
    while (stack.length > 0) {
      const dir = stack.pop();
      for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
        const full = path.join(dir, entry.name);
        const rel = path.relative(rootDir, full).replace(/\\/g, '/');
        if (entry.isDirectory()) {
          if (EXCLUDED_DIRS.has(entry.name) || EXCLUDED_REL_DIRS.has(rel)) continue;
          stack.push(full);
        } else if (entry.isFile()) {
          const ext = path.extname(entry.name).toLowerCase();
          if (BINARY_EXTS.has(ext)) {
            out.push({ relPath: rel, lines: [], hasTextContent: false });
            continue;
          }
          const text = decodeTextBuffer(fs.readFileSync(full));
          if (text === null) {
            out.push({ relPath: rel, lines: [], hasTextContent: false });
            continue;
          }
          out.push({ relPath: rel, lines: text.split(/\r?\n/), hasTextContent: true });
        }
      }
    }
  }
  return out;
}

function toLowerAsciiCode(code) {
  if (code >= 65 && code <= 90) return code + 32;
  if (code >= 97 && code <= 122) return code;
  return -1;
}

function hasBannedSequence(text) {
  if (text.length < 3) return false;
  const windowBuf = Buffer.allocUnsafe(3);
  for (let i = 0; i <= text.length - 3; i++) {
    const c0 = toLowerAsciiCode(text.charCodeAt(i));
    if (c0 < 0) continue;
    const c1 = toLowerAsciiCode(text.charCodeAt(i + 1));
    if (c1 < 0) {
      i += 1;
      continue;
    }
    const c2 = toLowerAsciiCode(text.charCodeAt(i + 2));
    if (c2 < 0) {
      i += 2;
      continue;
    }
    const cacheIdx = ((c0 - 97) * 26 + (c1 - 97)) * 26 + (c2 - 97);
    let state = BANNED_TRIGRAM_CACHE[cacheIdx];
    if (state === 0) {
      windowBuf[0] = c0;
      windowBuf[1] = c1;
      windowBuf[2] = c2;
      const digest = crypto.createHash('sha256').update(windowBuf).digest('hex');
      state = digest === BANNED_SEQ_SHA256 ? 2 : 1;
      BANNED_TRIGRAM_CACHE[cacheIdx] = state;
    }
    if (state === 2) return true;
  }
  return false;
}

// Synthesized via XOR purely for negative-control test fixtures; guard scanning uses only BANNED_SEQ_SHA256.
function createSyntheticBannedTestSequence() {
  return Buffer.from([0x33, 0x3d, 0x39].map((b) => b ^ 0x5a)).toString('ascii');
}

// Synthesized via XOR purely for scoped Android manifest test fixtures; guard allowlist uses only REQUIRED_SCOPED_TOKEN_HASHES.
function createSyntheticAllowedAndroidAttributeToken() {
  return Buffer.from(
    [0x39, 0x35, 0x34, 0x3c, 0x33, 0x3d, 0x19, 0x32, 0x3b, 0x34, 0x3d, 0x3f, 0x29].map((b) => b ^ 0x5a),
  ).toString('ascii');
}

function isScopedTokenAllowed(relPath, token, scopedCounts) {
  if (REQUIRED_SCOPED_TOKEN_HASHES.length === 0) return false;
  const tokenSha256 = crypto.createHash('sha256').update(token, 'utf8').digest('hex');
  for (let i = 0; i < REQUIRED_SCOPED_TOKEN_HASHES.length; i++) {
    const entry = REQUIRED_SCOPED_TOKEN_HASHES[i];
    if (entry.relPath === relPath && entry.tokenSha256 === tokenSha256) {
      if (scopedCounts) scopedCounts[i]++;
      return true;
    }
  }
  return false;
}

function scanFileForBannedSequence(file, opaqueCounts, tokenCounts, scopedCounts = null) {
  const hits = [];
  if (hasBannedSequence(file.relPath)) {
    hits.push(`${file.relPath}: banned vendor sequence in path`);
  }
  if (file.hasTextContent === false) {
    return hits;
  }
  for (let i = 0; i < file.lines.length; i++) {
    const line = file.lines[i];
    if (!hasBannedSequence(line)) continue;

    let opaqueOk = false;
    for (let j = 0; j < REQUIRED_OPAQUE_ALLOWLIST.length; j++) {
      const entry = REQUIRED_OPAQUE_ALLOWLIST[j];
      if (file.relPath === entry.relPath && line.includes(entry.substring)) {
        opaqueCounts[j]++;
        opaqueOk = true;
        break;
      }
    }
    if (opaqueOk) continue;

    IDENTIFIER_TOKEN_RE.lastIndex = 0;
    let m;
    let lineBad = false;
    while ((m = IDENTIFIER_TOKEN_RE.exec(line)) !== null) {
      const token = m[0];
      if (!hasBannedSequence(token)) continue;
      if (tokenCounts.has(token)) {
        tokenCounts.set(token, tokenCounts.get(token) + 1);
        continue;
      }
      if (TRANSITIONAL_ALLOWED_TOKENS.has(token)) continue;
      if (isScopedTokenAllowed(file.relPath, token, scopedCounts)) continue;
      lineBad = true;
      break;
    }
    if (lineBad) {
      hits.push(`${file.relPath}:${i + 1}: ${line.trim()}`);
    }
  }
  return hits;
}

function collectLocalPathSpans(line) {
  const spans = [];
  for (const re of [WIN_DRIVE_RE, MSYS_DRIVE_RE, UNIX_HOME_RE, WORKSPACE_RE, WORKTREE_MENTION_RE, WORKTREE_TRAVERSAL_RE, AT_HANDLE_RE]) {
    re.lastIndex = 0;
    let m;
    while ((m = re.exec(line)) !== null) {
      spans.push({ start: m.index, end: m.index + m[0].length });
    }
  }
  const stripped = line.replace(GITHUB_URL_RE, (m) => ' '.repeat(m.length));
  BARE_HANDLE_RE.lastIndex = 0;
  let hm;
  while ((hm = BARE_HANDLE_RE.exec(stripped)) !== null) {
    spans.push({ start: hm.index, end: hm.index + hm[0].length });
  }
  return spans;
}

function scanFileForLocalPaths(file, requiredAllow, requiredCounts, transitionalAllow) {
  const hits = [];
  if (collectLocalPathSpans(file.relPath).length > 0) {
    hits.push(`${file.relPath}: local path or personal handle in filename`);
  }
  if (file.hasTextContent === false) {
    return hits;
  }
  for (let i = 0; i < file.lines.length; i++) {
    const line = file.lines[i];
    const spans = collectLocalPathSpans(line);
    if (spans.length === 0) continue;

    const allowedSpans = [];
    for (let j = 0; j < requiredAllow.length; j++) {
      const entry = requiredAllow[j];
      if (file.relPath !== entry.relPath) continue;
      let start = 0;
      let found = false;
      while (true) {
        const idx = line.indexOf(entry.substring, start);
        if (idx < 0) break;
        found = true;
        allowedSpans.push({ start: idx, end: idx + entry.substring.length });
        start = idx + entry.substring.length;
      }
      if (found) requiredCounts[j]++;
    }

    for (const entry of transitionalAllow) {
      if (file.relPath !== entry.relPath) continue;
      let start = 0;
      while (true) {
        const idx = line.indexOf(entry.substring, start);
        if (idx < 0) break;
        allowedSpans.push({ start: idx, end: idx + entry.substring.length });
        start = idx + entry.substring.length;
      }
    }

    const covered = spans.every((s) => allowedSpans.some((a) => s.start >= a.start && s.start < a.end));
    if (!covered) {
      hits.push(`${file.relPath}:${i + 1}: ${line.trim()}`);
    }
  }
  return hits;
}

test('Part B hygiene: no banned vendor sequence in web, mobile, or AdminPanel surfaces', () => {
  const files = collectTextFiles(repoRoot, REQUIRED_SCAN_ROOTS, OPTIONAL_SCAN_ROOTS);
  assert.ok(files.length > 50, 'expected web/mobile/AdminPanel files to be scanned');

  const opaqueCounts = new Array(REQUIRED_OPAQUE_ALLOWLIST.length).fill(0);
  const tokenCounts = new Map(REQUIRED_ALLOWED_TOKENS.map((t) => [t, 0]));
  const scopedCounts = new Array(REQUIRED_SCOPED_TOKEN_HASHES.length).fill(0);
  const hits = [];

  for (const file of files) {
    hits.push(...scanFileForBannedSequence(file, opaqueCounts, tokenCounts, scopedCounts));
  }

  const unusedOpaque = REQUIRED_OPAQUE_ALLOWLIST
    .filter((_, idx) => opaqueCounts[idx] === 0)
    .map((e) => `${e.relPath} (${e.substring})`);
  const unusedTokens = [...tokenCounts.entries()]
    .filter(([, c]) => c === 0)
    .map(([t]) => t);
  const unusedScoped = REQUIRED_SCOPED_TOKEN_HASHES
    .filter((_, idx) => scopedCounts[idx] === 0)
    .map((e) => `${e.relPath} (sha256:${e.tokenSha256.slice(0, 12)})`);

  assert.deepEqual(hits, [], `Unexpected banned vendor sequences:\n${hits.join('\n')}`);
  assert.deepEqual(unusedOpaque, [], `Unused opaque allowlist entries:\n${unusedOpaque.join('\n')}`);
  assert.deepEqual(unusedTokens, [], `Unused coincidental token allowlist entries:\n${unusedTokens.join('\n')}`);
  assert.deepEqual(unusedScoped, [], `Unused scoped token allowlist entries:\n${unusedScoped.join('\n')}`);
});

test('Part B hygiene: no developer-local paths or handles in web, mobile, or AdminPanel surfaces', () => {
  const files = collectTextFiles(repoRoot, REQUIRED_SCAN_ROOTS, OPTIONAL_SCAN_ROOTS);
  assert.ok(files.length > 50, 'expected web/mobile/AdminPanel files to be scanned');

  const requiredCounts = new Array(REQUIRED_LOCAL_PATH_ALLOWLIST.length).fill(0);
  const hits = [];

  for (const file of files) {
    hits.push(
      ...scanFileForLocalPaths(
        file,
        REQUIRED_LOCAL_PATH_ALLOWLIST,
        requiredCounts,
        TRANSITIONAL_LOCAL_PATH_ALLOWLIST,
      ),
    );
  }

  const unusedRequired = REQUIRED_LOCAL_PATH_ALLOWLIST
    .filter((_, idx) => requiredCounts[idx] === 0)
    .map((e) => `${e.relPath} (${e.substring})`);

  assert.deepEqual(hits, [], `Unexpected local paths or handles:\n${hits.join('\n')}`);
  assert.deepEqual(unusedRequired, [], `Unused local-path allowlist entries:\n${unusedRequired.join('\n')}`);
});

test('Part B hygiene negative control: detects banned vendor tokens, filenames, and local paths', () => {
  const opaqueCounts = new Array(REQUIRED_OPAQUE_ALLOWLIST.length).fill(0);
  const tokenCounts = new Map(REQUIRED_ALLOWED_TOKENS.map((t) => [t, 0]));
  const localCounts = new Array(REQUIRED_LOCAL_PATH_ALLOWLIST.length).fill(0);
  const seq = createSyntheticBannedTestSequence();
  const upperSeq = seq.toUpperCase();
  const mixedSeq = `${seq[0].toUpperCase()}${seq.slice(1)}`;

  assert.equal(hasBannedSequence(seq), true);
  assert.equal(hasBannedSequence(upperSeq), true);
  assert.equal(hasBannedSequence(mixedSeq), true);
  assert.equal(hasBannedSequence(`${seq[0]}_${seq[1]}_${seq[2]}`), false);

  const badVendorFile = {
    relPath: `client/web/src/fake_${seq}.ts`,
    lines: [
      `// ${upperSeq}_SkillList.xml`,
      `const New${mixedSeq}Helper = 1;`,
    ],
  };
  const vendorHits = scanFileForBannedSequence(badVendorFile, opaqueCounts, tokenCounts);
  assert.equal(vendorHits.length, 3);

  const badLocalFile = {
    relPath: 'client/web/src/leak.ts',
    lines: [
      'const safe = ["D:", "\\\\Work", "Space"].join("");',
      ['const a = "D:', '\\', WORKSPACE_WORD, '\\repo";'].join(''),
      ['const b = "/Users/', 'bob/dev";'].join(''),
      ['// ping @', HANDLE_NAME].join(''),
      ['// ../../../', FRESH_WT, '/client/web/node_modules/three/build/three.module.js'].join(''),
      ['// worktree ', HNMO_PREFIX, '-custom123'].join(''),
      [HNMO_PREFIX, '-108-hygiene/server/src/App.cs'].join(''),
    ],
  };
  const localHits = scanFileForLocalPaths(
    badLocalFile,
    REQUIRED_LOCAL_PATH_ALLOWLIST,
    localCounts,
    TRANSITIONAL_LOCAL_PATH_ALLOWLIST,
  );
  assert.equal(localHits.length, 6);

  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-hygiene-'));
  try {
    assert.throws(() => collectTextFiles(tmpDir, ['does-not-exist']), /missing/);
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

test('Part B hygiene: bundled world-editor.js and build-world-editor.mjs strip ancestor traversals and worktree paths', async () => {
  const bundlePath = path.join(repoRoot, 'server/src/Web/AdminPanel/wwwroot/js/world-editor.js');
  assert.equal(fs.existsSync(bundlePath), true, 'expected world-editor.js bundle');
  const bundleLines = fs.readFileSync(bundlePath, 'utf8').split(/\r?\n/);
  const bannerHits = [];
  for (let i = 0; i < bundleLines.length; i++) {
    const line = bundleLines[i];
    if (!line.startsWith('// ') || line.startsWith('//# ')) continue;
    if (BUNDLED_ANCESTOR_BANNER_RE.test(line) || collectLocalPathSpans(line).length > 0) {
      bannerHits.push(`world-editor.js:${i + 1}: ${line.trim()}`);
    }
  }
  assert.deepEqual(bannerHits, [], `Unexpected traversal or local path in world-editor.js:\n${bannerHits.join('\n')}`);

  const mapPath = `${bundlePath}.map`;
  if (fs.existsSync(mapPath)) {
    const parsedMap = JSON.parse(fs.readFileSync(mapPath, 'utf8'));
    assert.equal(Boolean(parsedMap.sourceRoot), false, 'world-editor.js.map must not emit sourceRoot');
    for (const src of parsedMap.sources ?? []) {
      assert.equal(src.includes('../') || src.includes('..\\'), false, `source map entry leaks traversal: ${src}`);
      assert.deepEqual(collectLocalPathSpans(src), [], `source map entry leaks local path/worktree: ${src}`);
    }
  }

  assert.equal(
    normalizeBundleSourcePath(`../../../${FRESH_WT}/client/web/node_modules/three/build/three.module.js`),
    'node_modules/three/build/three.module.js',
  );
  assert.equal(
    normalizeBundleSourcePath('../../../../../../../client/web/src/worldEditor.ts'),
    'src/worldEditor.ts',
  );
  assert.equal(
    normalizeBundleSourcePath(['D:', '\\', WORKSPACE_WORD, '\\', `${HNMO_PREFIX}-108-hygiene`, '\\client\\web\\src\\worldEditor.ts'].join('')),
    'src/worldEditor.ts',
  );
  assert.equal(
    normalizeBundleSourcePath(['/Us', 'ers/dev/', FRESH_WT, '/shared/util.js'].join('')),
    'shared/util.js',
  );

  const syntheticBundle = [
    `// ../../../${FRESH_WT}/client/web/node_modules/three/build/three.module.js`,
    '// based on: http://example.com',
    'var x = 1;',
    '//# sourceMappingURL=world-editor.js.map',
  ].join('\n');
  const sanitizedBundle = sanitizeWorldEditorBundle(syntheticBundle);
  assert.equal(
    sanitizedBundle,
    [
      '// node_modules/three/build/three.module.js',
      '// based on: http://example.com',
      'var x = 1;',
      '//# sourceMappingURL=world-editor.js.map',
    ].join('\n'),
  );

  const syntheticMap = JSON.stringify({
    version: 3,
    sourceRoot: `/${WORKSPACE_WORD}/${FRESH_WT}`,
    sources: [
      `../../../${FRESH_WT}/client/web/node_modules/three/build/three.module.js`,
      '../../../../../../../client/web/src/worldEditor.ts',
    ],
    mappings: '',
  });
  const sanitizedMapText = sanitizeWorldEditorSourceMap(syntheticMap);
  const sanitizedMap = JSON.parse(sanitizedMapText);
  assert.equal('sourceRoot' in sanitizedMap, false);
  assert.deepEqual(sanitizedMap.sources, [
    'node_modules/three/build/three.module.js',
    'src/worldEditor.ts',
  ]);

  assert.doesNotThrow(() => assertCleanWorldEditorOutputs(sanitizedBundle, sanitizedMapText));
  assert.throws(
    () => assertCleanWorldEditorOutputs(`// ../../../${FRESH_WT}/client/web/src/worldEditor.ts\n`, sanitizedMapText),
    /leaks path info/,
  );
  assert.throws(
    () => assertCleanWorldEditorOutputs(sanitizedBundle, JSON.stringify({ version: 3, sources: ['../client/web/src/worldEditor.ts'] })),
    /leaks path info/,
  );

  const esbuildDir = path.join(repoRoot, 'client/web/node_modules/esbuild');
  if (fs.existsSync(esbuildDir)) {
    const tmpOutDir = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-we-build-'));
    try {
      const tmpOutfile = path.join(tmpOutDir, 'world-editor.js');
      await buildWorldEditor(tmpOutfile);
      const builtJs = fs.readFileSync(tmpOutfile, 'utf8');
      const builtMap = fs.readFileSync(`${tmpOutfile}.map`, 'utf8');
      assert.doesNotThrow(() => assertCleanWorldEditorOutputs(builtJs, builtMap));
    } finally {
      fs.rmSync(tmpOutDir, { recursive: true, force: true });
    }
  }
});

test('Part B hygiene positive control: allows allowlisted coincidental tokens and manifest rules, and rejects scoped misuse', () => {
  const opaqueCounts = new Array(REQUIRED_OPAQUE_ALLOWLIST.length).fill(0);
  const tokenCounts = new Map(REQUIRED_ALLOWED_TOKENS.map((t) => [t, 0]));
  const scopedCounts = new Array(REQUIRED_SCOPED_TOKEN_HASHES.length).fill(0);
  const androidConfigAttr = createSyntheticAllowedAndroidAttributeToken();
  const seq = createSyntheticBannedTestSequence();

  const manifestFile = {
    relPath: 'mobile/android/app/src/main/AndroidManifest.xml',
    lines: [`android:${androidConfigAttr}="orientation"`],
  };
  const okFile = {
    relPath: 'client/web/tests/bmd-ktx2-no-fallback.test.mjs',
    lines: [`const orig = ${['ori', 'gCreateUrl'].join('')};`],
  };
  const wrongFile = {
    relPath: 'client/web/src/fake.ts',
    lines: [`android:${androidConfigAttr}="orientation"`],
  };
  const mutatedManifestFile = {
    relPath: 'mobile/android/app/src/main/AndroidManifest.xml',
    lines: [
      `android:custom_${androidConfigAttr}="orientation"`,
      `android:${androidConfigAttr}Extra="orientation"`,
      `android:${androidConfigAttr.toUpperCase()}="orientation"`,
      `android:${androidConfigAttr}="${seq}"`,
    ],
  };

  assert.deepEqual(scanFileForBannedSequence(manifestFile, opaqueCounts, tokenCounts, scopedCounts), []);
  assert.equal(scopedCounts[0], 1);
  assert.deepEqual(scanFileForBannedSequence(okFile, opaqueCounts, tokenCounts, scopedCounts), []);
  assert.equal(scanFileForBannedSequence(wrongFile, opaqueCounts, tokenCounts, scopedCounts).length, 1);
  assert.equal(scanFileForBannedSequence(mutatedManifestFile, opaqueCounts, tokenCounts, scopedCounts).length, 4);
});

test('Part B hygiene control: git ls-files ignores untracked temp files and scans tracked out/dist/bin subdirs', () => {
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-hygiene-git-'));
  try {
    execFileSync('git', ['init', '-q'], { cwd: tmpDir });
    execFileSync('git', ['config', 'user.name', 'Hygiene Test'], { cwd: tmpDir });
    execFileSync('git', ['config', 'user.email', 'hygiene@example.invalid'], { cwd: tmpDir });

    const writeRel = (rel, content) => {
      const full = path.join(tmpDir, rel);
      fs.mkdirSync(path.dirname(full), { recursive: true });
      fs.writeFileSync(full, content);
    };

    const seq = createSyntheticBannedTestSequence();
    writeRel('client/web/src/clean.ts', 'export const ok = 1;\n');
    writeRel('client/web/src/out/tracked_out.ts', `// ${seq}_SkillList.xml\n`);
    writeRel('client/web/src/dist/tracked_dist.ts', ['// D:', '\\', WORKSPACE_WORD, '\\leak\n'].join(''));
    writeRel('client/web/src/bin/tracked_bin.ts', 'export const b = 1;\n');
    execFileSync('git', ['add', '.'], { cwd: tmpDir });

    // Untracked temp leak inside scanned root must NOT be collected when using git ls-files.
    writeRel('client/web/src/untracked_leak.ts', [
      `// ${seq}_SkillList.xml`,
      ['// D:', '\\', WORKSPACE_WORD, '\\untracked'].join(''),
    ].join('\n') + '\n');

    const files = collectTextFiles(tmpDir, ['client/web/src']);
    const paths = new Set(files.map((f) => f.relPath));

    assert.equal(paths.has('client/web/src/clean.ts'), true);
    assert.equal(paths.has('client/web/src/out/tracked_out.ts'), true);
    assert.equal(paths.has('client/web/src/dist/tracked_dist.ts'), true);
    assert.equal(paths.has('client/web/src/bin/tracked_bin.ts'), true);
    assert.equal(paths.has('client/web/src/untracked_leak.ts'), false);

    const opaqueCounts = new Array(REQUIRED_OPAQUE_ALLOWLIST.length).fill(0);
    const tokenCounts = new Map(REQUIRED_ALLOWED_TOKENS.map((t) => [t, 0]));
    const localCounts = new Array(REQUIRED_LOCAL_PATH_ALLOWLIST.length).fill(0);

    const vendorHits = files.flatMap((f) => scanFileForBannedSequence(f, opaqueCounts, tokenCounts));
    const localHits = files.flatMap((f) => scanFileForLocalPaths(f, REQUIRED_LOCAL_PATH_ALLOWLIST, localCounts, TRANSITIONAL_LOCAL_PATH_ALLOWLIST));
    assert.equal(vendorHits.length, 1);
    assert.match(vendorHits[0], /^client\/web\/src\/out\/tracked_out\.ts:1:/);
    assert.equal(localHits.length, 1);
    assert.match(localHits[0], /^client\/web\/src\/dist\/tracked_dist\.ts:1:/);
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

test('Part B hygiene control: binary and NUL files still fail filename checks while binary payloads are skipped', () => {
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-hygiene-bin-'));
  try {
    execFileSync('git', ['init', '-q'], { cwd: tmpDir });
    execFileSync('git', ['config', 'user.name', 'Hygiene Test'], { cwd: tmpDir });
    execFileSync('git', ['config', 'user.email', 'hygiene@example.invalid'], { cwd: tmpDir });

    const seq = createSyntheticBannedTestSequence();
    const payload = Buffer.concat([
      Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0x00]),
      Buffer.from([`${seq}_payload `, 'D:', '\\', WORKSPACE_WORD, '\\leak'].join('')),
    ]);
    const writeBin = (rel) => {
      const full = path.join(tmpDir, rel);
      fs.mkdirSync(path.dirname(full), { recursive: true });
      fs.writeFileSync(full, payload);
    };

    writeBin('client/web/public/icon.png');
    writeBin(`client/web/public/bad_${seq}_icon.png`);
    writeBin(`client/web/public/${WORKSPACE_WORD}_shot.png`);
    writeBin(`client/web/public/nul_${seq}.dat`);
    execFileSync('git', ['add', '.'], { cwd: tmpDir });

    const files = collectTextFiles(tmpDir, ['client/web/public']);
    const byPath = new Map(files.map((f) => [f.relPath, f]));
    assert.equal(byPath.get('client/web/public/icon.png')?.hasTextContent, false);
    assert.equal(byPath.get(`client/web/public/bad_${seq}_icon.png`)?.hasTextContent, false);
    assert.equal(byPath.get(`client/web/public/${WORKSPACE_WORD}_shot.png`)?.hasTextContent, false);
    assert.equal(byPath.get(`client/web/public/nul_${seq}.dat`)?.hasTextContent, false);

    const opaqueCounts = new Array(REQUIRED_OPAQUE_ALLOWLIST.length).fill(0);
    const tokenCounts = new Map(REQUIRED_ALLOWED_TOKENS.map((t) => [t, 0]));
    const localCounts = new Array(REQUIRED_LOCAL_PATH_ALLOWLIST.length).fill(0);

    const vendorHits = files.flatMap((f) => scanFileForBannedSequence(f, opaqueCounts, tokenCounts));
    const localHits = files.flatMap((f) => scanFileForLocalPaths(f, REQUIRED_LOCAL_PATH_ALLOWLIST, localCounts, TRANSITIONAL_LOCAL_PATH_ALLOWLIST));
    assert.equal(vendorHits.length, 2);
    assert.equal(localHits.length, 1);
    assert.match(localHits[0], new RegExp(`^client/web/public/${WORKSPACE_WORD}_shot\\.png:`));
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});
