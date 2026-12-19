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

const HANDLE_NAME = ['nguyen', 'tuan', 'phu'].join('');
const SECOND_HANDLE = ['tuan', 'phu'].join('');
const ALT_HANDLE = ['H', 'Nguyen'].join('');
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
const BARE_HANDLE_RE = new RegExp(
  `(?<![A-Za-z0-9])(?:${HANDLE_NAME}|nguyen[._-]${SECOND_HANDLE}(?:@[A-Za-z0-9.-]+)?|${SECOND_HANDLE}|${ALT_HANDLE})(?![A-Za-z0-9])`,
  'gi',
);
const BIN_WIN_DRIVE_RE = new RegExp(
  `(?<![A-Za-z0-9_:\\\\.%~$?^\`|{}<>])[A-Za-z]:(?:\\\\\\\\|\\\\|/)(?:[A-Za-z0-9_ .@-]{1,}(?:\\\\\\\\|\\\\|/)[A-Za-z0-9_ .@-]+|(?:Users|${WORKSPACE_WORD}|MuOnline|hnmo|Games|repos|home|tmp|build|Program Files|Windows|Documents and Settings)(?![A-Za-z0-9]))`,
  'gi',
);
const PEM_SECRET_RE = /-----BEGIN (?:[A-Z0-9 ]+ )?PRIVATE KEY(?:\s+BLOCK)?-----/g;
const TOKEN_PREFIX_SECRET_RE = /\b(?:gh[pousr]_[A-Za-z0-9_]{16,}|github_pat_[A-Za-z0-9_]{20,}|glpat-[A-Za-z0-9_-]{20,}|xox[bpas]-[A-Za-z0-9-]{10,}|[rs]k_live_[A-Za-z0-9]{16,}|AKIA[0-9A-Z]{16}|AIza[0-9A-Za-z_-]{35})\b/g;
const KV_SECRET_RE = /(?<![A-Za-z0-9_.-])["']?([A-Za-z0-9_.-]{0,64}(?:secret|token|password|passwd|pwd|api_?key|private_?key|access_?key|signing_?key|client_?secret|auth_?key)[A-Za-z0-9_.-]{0,64})["']?\s*[:=]\s*["']?([A-Za-z0-9+/=_-]{24,})["']?/gi;
const IGNORED_SECRET_ID_SUFFIX_RE = /(?:sha256|hash|digest|path|url|uri|route|prefix|pattern|regex|message|title|label|placeholder|description|error|exception|status|count|limit|size|length|max|min|timeout|ttl|ms|seconds|minutes|hours|days)$/i;
const GUID_RE = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const IPV4_QUAD_RE = /(?<![0-9.])(?:25[0-5]|2[0-4]\d|1\d\d|[01]?\d?\d)(?:\.(?:25[0-5]|2[0-4]\d|1\d\d|[01]?\d?\d)){3}(?![0-9.])/g;
const VERSION_OR_OID_PREFIX_RE = /(?:Version=|version\s*=\s*"|"(?:version|assemblyVersion|fileVersion)"\s*:\s*"|GeneratedCodeAttribute\("[^"]*",\s*"|Chrome\/|Linux\s+|\bOID\s+|\bOID\.Value\s*(?:-eq|==|=)\s*['"])$/i;
const PARENTHESIZED_VERSION_OR_OID_PREFIX_RE = /(?:\b(?:Assembly(?:File)?Version|Version|OID)\s*\()$/i;
const UBUNTU_REVISION_SUFFIX_RE = /^-1ubuntu\d+(?:\.\d+)*(?![A-Za-z0-9.])/i;
const GITHUB_URL_RE = /https?:\/\/(?:[\w.-]+\.)?github\.(?:com|io|usercontent\.com)\/[^\s)>\]"']+/gi;

const MEDIA_BINARY_NOISE_CHARS = ['^', '~', '{', '}', '[', ']', '`', '|', '<', '>'];
const GFX_EMBEDDED_VERSION = ['1.1.', '0.52'].join('');

function ip4(a, b, c, d) {
  return `${a}.${b}.${c}.${d}`;
}

const QA_LOG_CLIENT_BUILD_VERSION = ip4(1, 3, 34, 0);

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
  '.ozj', '.ozt', '.ozb', '.ozg', '.ozd', '.bmd', '.att',
  '.obj', '.mp3', '.wav', '.ogg', '.opus', '.otf', '.ttf', '.swf',
  '.psd', '.lib', '.dll', '.exe', '.pdb', '.pak', '.hpk', '.zip',
  '.tar', '.gz', '.pdf', '.woff', '.woff2', '.ktx2', '.tsbuildinfo',
  '.wasm', '.node', '.so', '.dylib', '.a', '.o', '.class', '.jar',
  '.dex', '.apk', '.aab',
]);

const MEDIA_ASSET_EXTS = new Set([
  '.png', '.jpg', '.jpeg', '.webp', '.gif', '.ico', '.bmp', '.tga',
  '.ozj', '.ozt', '.ozb', '.ozg', '.ozd', '.bmd', '.att', '.map',
  '.obj', '.mp3', '.wav', '.ogg', '.opus', '.otf', '.ttf', '.swf',
  '.psd', '.gfx', '.woff', '.woff2',
]);

// Static image/font binary formats skipped for content reads during full repoRoot scans
// (relPath filename checks still run; synthetic tmpDir tests still scan all file bytes).
const REPO_SCAN_SKIP_IMAGE_FONT_EXTS = new Set([
  '.png', '.jpg', '.jpeg', '.webp', '.gif', '.ico', '.bmp',
  '.otf', '.ttf', '.woff', '.woff2', '.eot',
]);

const REPO_SCAN_CONCURRENCY = 24;
const repoScanCache = new Map();

const TEXT_LIKE_EXTS = new Set([
  '.cs', '.csproj', '.sln', '.slnx', '.props', '.targets', '.config', '.json', '.jsonc',
  '.js', '.mjs', '.cjs', '.ts', '.mts', '.cts', '.jsx', '.tsx', '.css', '.scss', '.html', '.htm',
  '.xml', '.xaml', '.axaml', '.resx', '.razor', '.md', '.mdx', '.txt', '.log', '.yml', '.yaml',
  '.ps1', '.psm1', '.sh', '.bash', '.cmd', '.bat', '.py', '.cpp', '.c', '.cc', '.h', '.hpp',
  '.kt', '.kts', '.java', '.gradle', '.gitignore', '.gitattributes', '.editorconfig', '.manifest',
  '.svg', '.csv', '.ini', '.toml', '.rml', '.rcss', '.cmake', '.sql', '.env',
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

const REQUIRED_SECRET_FIXTURE_ALLOWLIST = [];

const REQUIRED_PUBLIC_IP_ALLOWLIST = [
  { relPath: 'client/web/tests/mobile-bridge.test.mjs', ip: ip4(172, 15, 255, 255) },
  { relPath: 'client/web/tests/mobile-bridge.test.mjs', ip: ip4(172, 32, 0, 1) },
  { relPath: 'client/web/tests/mobile-bridge.test.mjs', ip: ip4(100, 63, 255, 255) },
  { relPath: 'client/web/tests/mobile-bridge.test.mjs', ip: ip4(100, 63, 0, 1) },
  { relPath: 'client/web/tests/mobile-bridge.test.mjs', ip: ip4(100, 128, 0, 1) },
  { relPath: 'client/web/tests/mobile-bridge.test.mjs', ip: ip4('012', 0, 0, 1) },
  { relPath: 'client/web/tests/mobile-bridge.test.mjs', ip: ip4(8, 8, 8, 8) },
  { relPath: 'client/web/tests/mobile-bridge.test.mjs', ip: ip4(11, 0, 0, 1) },
  { relPath: 'client/web/tests/mobile-bridge.test.mjs', ip: ip4(192, 169, 1, 1) },
  { relPath: 'mobile/android/app/src/test/java/au/hnmo/mobile/LanOriginPolicyTest.kt', ip: ip4(8, 8, 8, 8) },
  { relPath: 'mobile/android/app/src/test/java/au/hnmo/mobile/LanOriginPolicyTest.kt', ip: ip4(172, 15, 255, 255) },
  { relPath: 'mobile/android/app/src/test/java/au/hnmo/mobile/LanOriginPolicyTest.kt', ip: ip4(172, 32, 0, 1) },
  { relPath: 'mobile/android/app/src/test/java/au/hnmo/mobile/LanOriginPolicyTest.kt', ip: ip4(100, 63, 255, 255) },
  { relPath: 'mobile/android/app/src/test/java/au/hnmo/mobile/LanOriginPolicyTest.kt', ip: ip4(100, 128, 0, 1) },
  { relPath: 'mobile/android/app/src/test/java/au/hnmo/mobile/LanOriginPolicyTest.kt', ip: ip4(11, 0, 0, 1) },
  { relPath: 'mobile/android/app/src/test/java/au/hnmo/mobile/LanOriginPolicyTest.kt', ip: ip4(192, 169, 1, 1) },
  { relPath: 'mobile/android/app/src/test/java/au/hnmo/mobile/LanOriginPolicyTest.kt', ip: ip4('012', 0, 0, 1) },
  { relPath: 'mobile/tests/mobile-launcher.test.mjs', ip: ip4('012', 0, 0, 1) },
  { relPath: 'mobile/tests/mobile-launcher.test.mjs', ip: ip4(172, 15, 255, 255) },
  { relPath: 'mobile/tests/mobile-launcher.test.mjs', ip: ip4(172, 15, 0, 1) },
  { relPath: 'mobile/tests/mobile-launcher.test.mjs', ip: ip4(172, 32, 0, 1) },
  { relPath: 'mobile/tests/mobile-launcher.test.mjs', ip: ip4(100, 63, 0, 1) },
  { relPath: 'mobile/tests/mobile-launcher.test.mjs', ip: ip4(100, 63, 255, 255) },
  { relPath: 'mobile/tests/mobile-launcher.test.mjs', ip: ip4(100, 128, 0, 1) },
  { relPath: 'mobile/tests/mobile-launcher.test.mjs', ip: ip4(8, 8, 8, 8) },
  { relPath: 'mobile/tests/mobile-launcher.test.mjs', ip: ip4(11, 0, 0, 1) },
  { relPath: 'mobile/tests/mobile-launcher.test.mjs', ip: ip4(192, 167, 1, 1) },
  { relPath: 'mobile/tests/mobile-launcher.test.mjs', ip: ip4(192, 169, 1, 1) },
  // Cloudflare published IPv4 proxy ranges for HNMO_TRUST_CLOUDFLARE forwarded headers
  { relPath: 'client/web/bridge/Program.cs', ip: ip4(173, 245, 48, 0) },
  { relPath: 'client/web/bridge/Program.cs', ip: ip4(103, 21, 244, 0) },
  { relPath: 'client/web/bridge/Program.cs', ip: ip4(103, 22, 200, 0) },
  { relPath: 'client/web/bridge/Program.cs', ip: ip4(103, 31, 4, 0) },
  { relPath: 'client/web/bridge/Program.cs', ip: ip4(141, 101, 64, 0) },
  { relPath: 'client/web/bridge/Program.cs', ip: ip4(108, 162, 192, 0) },
  { relPath: 'client/web/bridge/Program.cs', ip: ip4(190, 93, 240, 0) },
  { relPath: 'client/web/bridge/Program.cs', ip: ip4(188, 114, 96, 0) },
  { relPath: 'client/web/bridge/Program.cs', ip: ip4(197, 234, 240, 0) },
  { relPath: 'client/web/bridge/Program.cs', ip: ip4(198, 41, 128, 0) },
  { relPath: 'client/web/bridge/Program.cs', ip: ip4(162, 158, 0, 0) },
  { relPath: 'client/web/bridge/Program.cs', ip: ip4(104, 16, 0, 0) },
  { relPath: 'client/web/bridge/Program.cs', ip: ip4(104, 24, 0, 0) },
  { relPath: 'client/web/bridge/Program.cs', ip: ip4(172, 64, 0, 0) },
  { relPath: 'client/web/bridge/Program.cs', ip: ip4(131, 0, 72, 0) },
];

function redactToken(token) {
  const hex = crypto
    .createHash('sha256')
    .update(`hnmo-hygiene-v1:${String(token ?? '')}`, 'utf8')
    .digest('hex')
    .slice(0, 12);
  return `sha256:${hex}`;
}

function redactVendorToken(token) {
  return redactToken(token);
}

function isTextLikeMap(relPath, buf) {
  const lower = relPath.toLowerCase();
  if (lower.endsWith('.js.map') || lower.endsWith('.mjs.map') || lower.endsWith('.cjs.map') || lower.endsWith('.css.map')) {
    return true;
  }
  if (!lower.endsWith('.map')) return false;
  for (let i = 0; i < Math.min(buf.length, 256); i++) {
    const b = buf[i];
    if (b === 0x20 || b === 0x09 || b === 0x0d || b === 0x0a || b === 0x00) continue;
    return b === 0x7b;
  }
  return false;
}

function isBinaryTerrainMap(relPath, buf) {
  const lower = relPath.toLowerCase();
  if (!lower.endsWith('.map')) return false;
  if (lower.endsWith('.js.map') || lower.endsWith('.mjs.map') || lower.endsWith('.cjs.map') || lower.endsWith('.css.map')) {
    return false;
  }
  try {
    new TextDecoder('utf-8', { fatal: true }).decode(buf);
    return false;
  } catch {
    return true;
  }
}

function hasMediaBinaryNoise(text) {
  return MEDIA_BINARY_NOISE_CHARS.some((ch) => text.includes(ch));
}

function isLikelyMediaIdentifierToken(tok) {
  if (tok.length < 6 || !hasBannedSequence(tok)) return false;
  const us = tok.indexOf('_');
  return us >= 3 && tok.length - us - 1 >= 3 && /[a-z]/.test(tok.slice(0, us)) && /[a-z]/.test(tok.slice(us + 1));
}

function isLikelyMediaBinaryIdentifierLeak(buf, start, end) {
  const sub = buf.subarray(start, end);
  for (const ch of MEDIA_BINARY_NOISE_CHARS) {
    if (sub.includes(ch.charCodeAt(0))) return false;
  }
  const s = sub.toString('ascii');
  IDENTIFIER_TOKEN_RE.lastIndex = 0;
  let m;
  while ((m = IDENTIFIER_TOKEN_RE.exec(s)) !== null) {
    if (isLikelyMediaIdentifierToken(m[0])) return true;
  }
  return false;
}

function hasBufferBannedTrigger(buf, start, end, isMediaAsset) {
  const len = end - start;
  if (len < 3) return false;
  const winBuf = Buffer.allocUnsafe(3);
  for (let i = start; i <= end - 3; i++) {
    const c0 = toLowerAsciiCode(buf[i]);
    if (c0 < 0) continue;
    const c1 = toLowerAsciiCode(buf[i + 1]);
    if (c1 < 0) {
      i += 1;
      continue;
    }
    const c2 = toLowerAsciiCode(buf[i + 2]);
    if (c2 < 0) {
      i += 2;
      continue;
    }
    const cacheIdx = ((c0 - 97) * 26 + (c1 - 97)) * 26 + (c2 - 97);
    let state = BANNED_TRIGRAM_CACHE[cacheIdx];
    if (state === 0) {
      winBuf[0] = c0;
      winBuf[1] = c1;
      winBuf[2] = c2;
      state = crypto.createHash('sha256').update(winBuf).digest('hex') === BANNED_SEQ_SHA256 ? 2 : 1;
      BANNED_TRIGRAM_CACHE[cacheIdx] = state;
    }
    if (state === 2) {
      if (!isMediaAsset || isLikelyMediaBinaryIdentifierLeak(buf, start, end)) return true;
    }
  }
  return false;
}

function shouldDecodeBinaryRun(buf, start, end, isMediaAsset) {
  if (hasBufferBannedTrigger(buf, start, end, isMediaAsset)) {
    return true;
  }
  const sub = buf.subarray(start, end);
  if (sub.includes(0x3a) && (sub.includes(0x5c) || sub.includes(0x2f))) return true;
  if (sub.includes(0x2f) && (sub.includes('Users') || sub.includes('home') || sub.includes('/c/') || sub.includes('/d/'))) return true;
  if (sub.includes(0x40) || sub.includes('Work') || sub.includes('HNMO-') || sub.includes('hnmo-') || sub.includes('qa-')
    || sub.includes('nguyen') || sub.includes('Nguyen') || sub.includes('NGUYEN')
    || sub.includes('PRIVATE KEY') || sub.includes('github_pat_') || sub.includes('glpat-')
    || sub.includes('sk_live_') || sub.includes('rk_live_') || sub.includes('AKIA') || sub.includes('AIza')
    || sub.includes('ghp_') || sub.includes('gho_') || sub.includes('ghu_') || sub.includes('ghs_') || sub.includes('ghr_')
    || sub.includes('xox')) {
    return true;
  }
  if (sub.length >= 24 && (sub.includes(0x3d) || sub.includes(0x3a))) return true;
  if (sub.length >= 7 && sub.includes(0x2e)) {
    for (let j = 0; j < sub.length; j++) {
      if (sub[j] >= 0x30 && sub[j] <= 0x39) return true;
    }
  }
  return false;
}

function extractRelevantBinaryRuns(buf, isMediaAsset) {
  const runs = [];
  let start = -1;
  let prevWasVersion = false;
  for (let i = 0; i <= buf.length; i++) {
    const b = i < buf.length ? buf[i] : 0;
    if ((b >= 0x20 && b <= 0x7e) || b === 0x09) {
      if (start < 0) start = i;
    } else if (start >= 0) {
      const len = i - start;
      if (len >= 4) {
        const sub = buf.subarray(start, i);
        const isVer = len === 7 && sub.toString('ascii').toLowerCase() === 'version';
        if (shouldDecodeBinaryRun(buf, start, i, isMediaAsset)) {
          const decoded = sub.toString('ascii');
          runs.push(prevWasVersion && decoded === GFX_EMBEDDED_VERSION ? `__gfx_ver__:${decoded}` : decoded);
        }
        prevWasVersion = isVer;
      } else {
        prevWasVersion = false;
      }
      start = -1;
    }
  }
  return runs;
}

function computeNormalizedTextSha256Hex(buf) {
  const out = Buffer.allocUnsafe(buf.length);
  let outIdx = 0;
  for (let i = 0; i < buf.length; i++) {
    if (buf[i] === 0x0d && i + 1 < buf.length && buf[i + 1] === 0x0a) continue;
    out[outIdx++] = buf[i];
  }
  return crypto.createHash('sha256').update(out.subarray(0, outIdx)).digest('hex');
}

function collectSourceMapJsonStrings(node, out) {
  if (!node || typeof node !== 'object') return;
  for (const key of ['file', 'sourceRoot']) {
    if (typeof node[key] === 'string') out.push(...node[key].split(/\r?\n/));
  }
  for (const arrKey of ['sources', 'names', 'sourcesContent']) {
    if (Array.isArray(node[arrKey])) {
      for (const item of node[arrKey]) {
        if (typeof item === 'string') out.push(...item.split(/\r?\n/));
      }
    }
  }
  if (Array.isArray(node.sections)) {
    for (const sec of node.sections) {
      if (sec && typeof sec === 'object' && sec.map) collectSourceMapJsonStrings(sec.map, out);
    }
  }
}

function decodeTextAndSourceMapLines(relPath, rawText) {
  const rawLines = rawText.split(/\r?\n/);
  const lower = relPath.toLowerCase();
  if (!lower.endsWith('.map')) return { lines: rawLines, hasMalformedSourceMap: false };
  const trimmed = rawText.replace(/^\uFEFF/, '');
  const isExplicit = lower.endsWith('.js.map') || lower.endsWith('.mjs.map') || lower.endsWith('.cjs.map') || lower.endsWith('.css.map');
  if (!isExplicit && !trimmed.trimStart().startsWith('{')) return { lines: rawLines, hasMalformedSourceMap: false };
  try {
    const parsed = JSON.parse(trimmed);
    const combined = [...rawLines];
    collectSourceMapJsonStrings(parsed, combined);
    return { lines: combined, hasMalformedSourceMap: false };
  } catch {
    return { lines: rawLines, hasMalformedSourceMap: true };
  }
}

function createSkippedBinaryMetadata(relPath) {
  return {
    relPath,
    lines: [],
    hasTextContent: false,
    binaryRuns: [],
    fileSha256Hex: null,
    hasMalformedSourceMap: false,
  };
}

function parseScannedRepoBuffer(relPath, buf, computeTextSha = false) {
  const ext = path.extname(relPath).toLowerCase();
  const knownBinary = BINARY_EXTS.has(ext);
  const needsTextSha = computeTextSha || REQUIRED_SECRET_FIXTURE_ALLOWLIST.some((e) => e.relPath === relPath);

  if (buf.length >= 2 && buf[0] === 0xff && buf[1] === 0xfe) {
    const text = buf.subarray(2).toString('utf16le').replace(/\0/g, ' ');
    return {
      relPath,
      lines: text.split(/\r?\n/),
      hasTextContent: true,
      binaryRuns: [],
      fileSha256Hex: needsTextSha ? computeNormalizedTextSha256Hex(Buffer.from(text, 'utf8')) : null,
      hasMalformedSourceMap: false,
    };
  }
  if (buf.length >= 2 && buf[0] === 0xfe && buf[1] === 0xff) {
    const swapped = Buffer.allocUnsafe(buf.length - 2);
    for (let i = 2; i + 1 < buf.length; i += 2) {
      swapped[i - 2] = buf[i + 1];
      swapped[i - 1] = buf[i];
    }
    const text = swapped.toString('utf16le').replace(/\0/g, ' ');
    return {
      relPath,
      lines: text.split(/\r?\n/),
      hasTextContent: true,
      binaryRuns: [],
      fileSha256Hex: needsTextSha ? computeNormalizedTextSha256Hex(Buffer.from(text, 'utf8')) : null,
      hasMalformedSourceMap: false,
    };
  }

  if (!knownBinary && !isBinaryTerrainMap(relPath, buf) && (!buf.includes(0) || TEXT_LIKE_EXTS.has(ext) || isTextLikeMap(relPath, buf))) {
    const decoded = decodeTextAndSourceMapLines(relPath, buf.toString('utf8'));
    return {
      relPath,
      lines: decoded.lines,
      hasTextContent: true,
      binaryRuns: [],
      fileSha256Hex: needsTextSha ? computeNormalizedTextSha256Hex(buf) : null,
      hasMalformedSourceMap: decoded.hasMalformedSourceMap,
    };
  }

  const binaryRuns = extractRelevantBinaryRuns(buf, MEDIA_ASSET_EXTS.has(ext));
  return {
    relPath,
    lines: [],
    hasTextContent: false,
    binaryRuns,
    fileSha256Hex: binaryRuns.length > 0 ? crypto.createHash('sha256').update(buf).digest('hex') : null,
    hasMalformedSourceMap: false,
  };
}

function readScannedRepoFile(relPath, fullPath, computeTextSha = false) {
  return parseScannedRepoBuffer(relPath, fs.readFileSync(fullPath), computeTextSha);
}

async function readScannedRepoFileAsync(relPath, fullPath, computeTextSha = false) {
  const buf = await fs.promises.readFile(fullPath);
  return parseScannedRepoBuffer(relPath, buf, computeTextSha);
}

async function mapWithConcurrency(items, concurrency, worker) {
  const out = new Array(items.length);
  let nextIdx = 0;
  const count = Math.min(concurrency, items.length);
  await Promise.all(
    Array.from({ length: count }, async () => {
      while (true) {
        const idx = nextIdx++;
        if (idx >= items.length) return;
        out[idx] = await worker(items[idx]);
      }
    }),
  );
  return out;
}

async function collectTextFilesUncached(rootDir, presentRoots, isMainRepoScan) {
  const results = [];
  const toRead = [];
  if (fs.existsSync(path.join(rootDir, '.git'))) {
    const raw = execFileSync('git', ['-C', rootDir, 'ls-files', '-s', '-z'], {
      maxBuffer: 50 * 1024 * 1024,
    });
    for (const entry of raw.toString('utf8').split('\0')) {
      if (!entry) continue;
      const tabIdx = entry.indexOf('\t');
      if (tabIdx < 0) continue;
      const mode = entry.slice(0, entry.indexOf(' '));
      if (mode !== '100644' && mode !== '100755') continue;
      const rel = entry.slice(tabIdx + 1).replace(/\\/g, '/');
      if (!presentRoots.some((r) => rel.startsWith(`${r}/`))) continue;
      if (isMainRepoScan && REPO_SCAN_SKIP_IMAGE_FONT_EXTS.has(path.extname(rel).toLowerCase())) {
        results.push(createSkippedBinaryMetadata(rel));
      } else {
        toRead.push({ rel, full: path.join(rootDir, rel) });
      }
    }
  } else {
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
            if (isMainRepoScan && REPO_SCAN_SKIP_IMAGE_FONT_EXTS.has(path.extname(rel).toLowerCase())) {
              results.push(createSkippedBinaryMetadata(rel));
            } else {
              toRead.push({ rel, full });
            }
          }
        }
      }
    }
  }

  const readFiles = await mapWithConcurrency(toRead, REPO_SCAN_CONCURRENCY, async ({ rel, full }) => {
    try {
      return await readScannedRepoFileAsync(rel, full);
    } catch (err) {
      if (err && (err.code === 'ENOENT' || err.code === 'EISDIR')) return null;
      throw err;
    }
  });
  for (const file of readFiles) {
    if (file) results.push(file);
  }
  return results;
}

async function collectTextFiles(rootDir, requiredRoots, optionalRoots = []) {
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

  const isMainRepoScan = path.resolve(rootDir) === repoRoot;
  if (!isMainRepoScan) {
    return collectTextFilesUncached(rootDir, presentRoots, false);
  }

  const cacheKey = presentRoots.join('\0');
  let pending = repoScanCache.get(cacheKey);
  if (!pending) {
    pending = collectTextFilesUncached(rootDir, presentRoots, true).catch((err) => {
      repoScanCache.delete(cacheKey);
      throw err;
    });
    repoScanCache.set(cacheKey, pending);
  }
  return pending;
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
    hits.push(`${file.relPath}:1: [banned-vendor-path] ${redactVendorToken(path.basename(file.relPath))}`);
  }
  const isMediaAsset = file.hasTextContent === false && MEDIA_ASSET_EXTS.has(path.extname(file.relPath).toLowerCase());
  const linesToScan = file.hasTextContent !== false ? (file.lines ?? []) : (file.binaryRuns ?? []);
  for (let i = 0; i < linesToScan.length; i++) {
    const rawLine = linesToScan[i];
    const line = rawLine.replace(/\0/g, ' ');
    if (isMediaAsset && hasMediaBinaryNoise(line)) continue;
    if (!hasBannedSequence(line) && (!rawLine.includes('\0') || !hasBannedSequence(rawLine.replace(/\0/g, '')))) continue;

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

    const variants = rawLine.includes('\0') ? [line, rawLine.replace(/\0/g, '')] : [line];
    let badToken = null;
    for (const variant of variants) {
      IDENTIFIER_TOKEN_RE.lastIndex = 0;
      let m;
      while ((m = IDENTIFIER_TOKEN_RE.exec(variant)) !== null) {
        const token = m[0];
        if (!hasBannedSequence(token)) continue;
        if (isMediaAsset && !isLikelyMediaIdentifierToken(token)) continue;
        if (tokenCounts.has(token)) {
          tokenCounts.set(token, tokenCounts.get(token) + 1);
          continue;
        }
        if (TRANSITIONAL_ALLOWED_TOKENS.has(token)) continue;
        if (isScopedTokenAllowed(file.relPath, token, scopedCounts)) continue;
        badToken = token;
        break;
      }
      if (badToken !== null) break;
    }
    if (badToken !== null) {
      hits.push(`${file.relPath}:${i + 1}: [banned-vendor] ${redactVendorToken(badToken)}`);
    }
  }
  return hits;
}

function collectLocalPathSpans(line, isBinaryPayload = false, isMediaAsset = false) {
  const spans = [];
  const res = isBinaryPayload && isMediaAsset && hasMediaBinaryNoise(line)
    ? [MSYS_DRIVE_RE, UNIX_HOME_RE, WORKSPACE_RE, WORKTREE_MENTION_RE, WORKTREE_TRAVERSAL_RE, AT_HANDLE_RE]
    : [isBinaryPayload ? BIN_WIN_DRIVE_RE : WIN_DRIVE_RE, MSYS_DRIVE_RE, UNIX_HOME_RE, WORKSPACE_RE, WORKTREE_MENTION_RE, WORKTREE_TRAVERSAL_RE, AT_HANDLE_RE];
  for (const re of res) {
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
  const pathSpans = collectLocalPathSpans(file.relPath);
  if (pathSpans.length > 0) {
    const first = pathSpans[0];
    hits.push(`${file.relPath}:1: [local-path-or-handle-path] ${redactToken(file.relPath.slice(first.start, first.end))}`);
  }
  const isBinaryPayload = file.hasTextContent === false;
  const isMediaAsset = isBinaryPayload && MEDIA_ASSET_EXTS.has(path.extname(file.relPath).toLowerCase());
  const linesToScan = isBinaryPayload ? (file.binaryRuns ?? []) : (file.lines ?? []);
  for (let i = 0; i < linesToScan.length; i++) {
    const rawLine = linesToScan[i];
    const line = rawLine.replace(/\0/g, ' ');
    const spans = collectLocalPathSpans(line, isBinaryPayload, isMediaAsset);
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

    const uncovered = spans.find((s) => !allowedSpans.some((a) => s.start >= a.start && s.start < a.end));
    if (uncovered) {
      hits.push(`${file.relPath}:${i + 1}: [local-path-or-handle] ${redactToken(line.slice(uncovered.start, uncovered.end))}`);
    }
  }
  return hits;
}

function hasLetterAndDigit(val) {
  return /[A-Za-z]/.test(val) && /[0-9]/.test(val);
}

function scanFileForSecrets(file, allowedFixtures = REQUIRED_SECRET_FIXTURE_ALLOWLIST, allowedCounts = []) {
  const hits = [];
  const linesToScan = file.hasTextContent !== false ? (file.lines ?? []) : (file.binaryRuns ?? []);
  const allowedIdx = file.fileSha256Hex
    ? allowedFixtures.findIndex((e) => e.relPath === file.relPath && e.sha256 === file.fileSha256Hex)
    : -1;

  for (let i = 0; i < linesToScan.length; i++) {
    const rawLine = linesToScan[i];
    if (rawLine.length < 16) continue;
    const hasPem = rawLine.includes('PRIVATE');
    const hasKv = rawLine.length >= 30 && (rawLine.includes('=') || rawLine.includes(':'));
    const hasPrefix = rawLine.includes('_') || rawLine.includes('-') || rawLine.includes('AKIA') || rawLine.includes('AIza');
    if (!hasPem && !hasKv && !hasPrefix) continue;

    const variants = rawLine.includes('\0') ? [rawLine.replace(/\0/g, ' '), rawLine.replace(/\0/g, '')] : [rawLine];
    const seen = new Set();
    for (const line of variants) {
      if (hasPem) {
        PEM_SECRET_RE.lastIndex = 0;
        let m;
        while ((m = PEM_SECRET_RE.exec(line)) !== null) {
          if (seen.has(m[0])) continue;
          seen.add(m[0]);
          if (allowedIdx >= 0) {
            allowedCounts[allowedIdx]++;
            continue;
          }
          hits.push(`${file.relPath}:${i + 1}: [secret] ${redactToken(m[0])}`);
        }
      }
      if (hasPrefix) {
        TOKEN_PREFIX_SECRET_RE.lastIndex = 0;
        let m;
        while ((m = TOKEN_PREFIX_SECRET_RE.exec(line)) !== null) {
          if (seen.has(m[0])) continue;
          seen.add(m[0]);
          if (allowedIdx >= 0) {
            allowedCounts[allowedIdx]++;
            continue;
          }
          hits.push(`${file.relPath}:${i + 1}: [secret] ${redactToken(m[0])}`);
        }
      }
      if (hasKv && /(?:secret|token|pass|pwd|key)/i.test(line)) {
        KV_SECRET_RE.lastIndex = 0;
        let kv;
        while ((kv = KV_SECRET_RE.exec(line)) !== null) {
          const [, id, val] = kv;
          if (IGNORED_SECRET_ID_SUFFIX_RE.test(id) || GUID_RE.test(val) || !hasLetterAndDigit(val)) continue;
          if (seen.has(val)) continue;
          seen.add(val);
          if (allowedIdx >= 0) {
            allowedCounts[allowedIdx]++;
            continue;
          }
          hits.push(`${file.relPath}:${i + 1}: [secret] ${redactToken(val)}`);
        }
      }
    }
  }
  return hits;
}

function isAllowlistedIpv4(ip) {
  const parts = ip.split('.').map(Number);
  if (parts.length !== 4 || parts.some((x) => Number.isNaN(x) || x < 0 || x > 255)) return true;
  const [a, b, c] = parts;
  if (a === 0 || a === 10 || a === 127) return true;
  if (a === 169 && b === 254) return true;
  if (a === 172 && b >= 16 && b <= 31) return true;
  if (a === 192 && b === 168) return true;
  if (a === 100 && b >= 64 && b <= 127) return true;
  if ((a === 192 && b === 0 && c === 2) || (a === 198 && b === 51 && c === 100) || (a === 203 && b === 0 && c === 113)) {
    return true;
  }
  return a === 255 && b >= 240;
}

function isVersionOrOidContext(relPath, line, idx, ip, isBinaryPayload) {
  if (isBinaryPayload && ip === GFX_EMBEDDED_VERSION && line.startsWith('__gfx_ver__:')) return true;
  const prefix = line.slice(Math.max(0, idx - 80), idx);
  const suffix = line.slice(idx + ip.length, idx + ip.length + 30);
  if (VERSION_OR_OID_PREFIX_RE.test(prefix)) return true;
  if (UBUNTU_REVISION_SUFFIX_RE.test(suffix)) return true;
  if (suffix.startsWith(')')) {
    if (PARENTHESIZED_VERSION_OR_OID_PREFIX_RE.test(prefix)) return true;
    if (
      relPath.startsWith('docs/reference/qa-logs/')
      && ip === QA_LOG_CLIENT_BUILD_VERSION
      && prefix.includes('Mu online ')
      && prefix.endsWith('executed. (')
    ) {
      return true;
    }
  }
  return false;
}

function scanFileForPublicIpv4(file, requiredAllow = REQUIRED_PUBLIC_IP_ALLOWLIST, requiredCounts = []) {
  if (file.relPath.endsWith('.deps.json')) return [];
  const hits = [];
  const isBinaryPayload = file.hasTextContent === false;
  const linesToScan = isBinaryPayload ? (file.binaryRuns ?? []) : (file.lines ?? []);
  for (let i = 0; i < linesToScan.length; i++) {
    const line = linesToScan[i];
    if (line.length < 7 || !line.includes('.')) continue;
    IPV4_QUAD_RE.lastIndex = 0;
    let m;
    while ((m = IPV4_QUAD_RE.exec(line)) !== null) {
      const ip = m[0];
      if (isAllowlistedIpv4(ip) || isVersionOrOidContext(file.relPath, line, m.index, ip, isBinaryPayload)) continue;
      let allowed = false;
      for (let j = 0; j < requiredAllow.length; j++) {
        const entry = requiredAllow[j];
        if (file.relPath === entry.relPath && ip === entry.ip) {
          requiredCounts[j]++;
          allowed = true;
          break;
        }
      }
      if (!allowed) {
        hits.push(`${file.relPath}:${i + 1}: [public-ipv4] ${redactToken(ip)}`);
      }
    }
  }
  return hits;
}

test('Part B hygiene: no banned vendor sequence in web, mobile, or AdminPanel surfaces', async () => {
  const files = await collectTextFiles(repoRoot, REQUIRED_SCAN_ROOTS, OPTIONAL_SCAN_ROOTS);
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

test('Part B hygiene: no developer-local paths or handles in web, mobile, or AdminPanel surfaces', async () => {
  const files = await collectTextFiles(repoRoot, REQUIRED_SCAN_ROOTS, OPTIONAL_SCAN_ROOTS);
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

test('Part B hygiene: no secrets, malformed source maps, or public IPv4 addresses in web, mobile, or AdminPanel surfaces', async () => {
  const files = await collectTextFiles(repoRoot, REQUIRED_SCAN_ROOTS, OPTIONAL_SCAN_ROOTS);
  assert.ok(files.length > 50, 'expected web/mobile/AdminPanel files to be scanned');

  const malformedMapHits = files
    .filter((f) => f.hasMalformedSourceMap)
    .map((f) => `${f.relPath}:1: [malformed-source-map] ${redactToken(f.relPath)}`);
  const secretHits = files.flatMap((f) => scanFileForSecrets(f));
  const ipCounts = new Array(REQUIRED_PUBLIC_IP_ALLOWLIST.length).fill(0);
  const ipHits = files.flatMap((f) => scanFileForPublicIpv4(f, REQUIRED_PUBLIC_IP_ALLOWLIST, ipCounts));

  const mobilePresent = fs.existsSync(path.join(repoRoot, 'mobile'));
  const unusedIps = REQUIRED_PUBLIC_IP_ALLOWLIST
    .filter((e, idx) => ipCounts[idx] === 0 && (mobilePresent || !e.relPath.startsWith('mobile/')))
    .map((e) => `${e.relPath} (${e.ip})`);

  assert.deepEqual(malformedMapHits, [], `Malformed source map files found:\n${malformedMapHits.join('\n')}`);
  assert.deepEqual(secretHits, [], `Unexpected secrets found:\n${secretHits.join('\n')}`);
  assert.deepEqual(ipHits, [], `Unexpected public IPv4 addresses found:\n${ipHits.join('\n')}`);
  assert.deepEqual(unusedIps, [], `Unused public-IP allowlist entries:\n${unusedIps.join('\n')}`);
});

test('Part B hygiene negative control: detects banned vendor tokens, filenames, and local paths', async () => {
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
    await assert.rejects(() => collectTextFiles(tmpDir, ['does-not-exist']), /missing/);
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

function scanWorldEditorBannerLines(bundleLines) {
  const bannerHits = [];
  for (let i = 0; i < bundleLines.length; i++) {
    const line = bundleLines[i];
    if (!line.startsWith('// ') || line.startsWith('//# ')) continue;
    if (BUNDLED_ANCESTOR_BANNER_RE.test(line) || collectLocalPathSpans(line).length > 0) {
      bannerHits.push(`world-editor.js:${i + 1}: [world-editor-banner] ${redactToken(line.trim())}`);
    }
  }
  return bannerHits;
}

function scanWorldEditorSourceMap(mapText) {
  const mapHits = [];
  let parsedMap;
  try {
    parsedMap = JSON.parse(mapText);
  } catch {
    return [`world-editor.js.map:1: [malformed-source-map] ${redactToken('world-editor.js.map')}`];
  }
  if (typeof parsedMap.sourceRoot === 'string' && parsedMap.sourceRoot.length > 0) {
    mapHits.push(`world-editor.js.map:1: [world-editor-map] ${redactToken(parsedMap.sourceRoot)}`);
  }
  for (const src of parsedMap.sources ?? []) {
    if (src.includes('../') || src.includes('..\\') || collectLocalPathSpans(src).length > 0) {
      mapHits.push(`world-editor.js.map:1: [world-editor-map] ${redactToken(src)}`);
    }
  }
  return mapHits;
}

test('Part B hygiene: bundled world-editor.js and build-world-editor.mjs strip ancestor traversals and worktree paths', async () => {
  const bundlePath = path.join(repoRoot, 'server/src/Web/AdminPanel/wwwroot/js/world-editor.js');
  assert.equal(fs.existsSync(bundlePath), true, 'expected world-editor.js bundle');
  const bundleText = fs.readFileSync(bundlePath, 'utf8');
  const bundleLines = bundleText.split(/\r?\n/);
  const bannerHits = scanWorldEditorBannerLines(bundleLines);
  assert.deepEqual(bannerHits, [], `Unexpected traversal or local path in world-editor.js:\n${bannerHits.join('\n')}`);
  assert.equal(bundleLines.some((l) => /^\/\/\s*src\//.test(l)), false, 'world-editor.js must not emit // src/*.ts path comments');
  assert.equal(/\/\/#\s*sourceMappingURL=/i.test(bundleText), false, 'world-editor.js must not emit //# sourceMappingURL');

  const mapPath = `${bundlePath}.map`;
  assert.equal(fs.existsSync(mapPath), false, 'world-editor.js.map must not be emitted by default');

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
      // Default build: minified, no .js.map, no sourceMappingURL, no // src/*.ts banners.
      await buildWorldEditor(tmpOutfile);
      const builtJs = fs.readFileSync(tmpOutfile, 'utf8');
      assert.equal(fs.existsSync(`${tmpOutfile}.map`), false, 'default build must not emit .js.map');
      assert.doesNotMatch(builtJs, /^\/\/\s*src\//m);
      assert.doesNotMatch(builtJs, /\/\/#\s*sourceMappingURL=/);
      assert.doesNotThrow(() => assertCleanWorldEditorOutputs(builtJs));

      // Explicit dev sourcemap option emits sanitized .js.map and passes output checks.
      await buildWorldEditor(tmpOutfile, { sourcemap: true });
      const builtJsWithMap = fs.readFileSync(tmpOutfile, 'utf8');
      const builtMap = fs.readFileSync(`${tmpOutfile}.map`, 'utf8');
      assert.match(builtJsWithMap, /\/\/#\s*sourceMappingURL=/);
      assert.doesNotThrow(() => assertCleanWorldEditorOutputs(builtJsWithMap, builtMap));

      // Re-running default build removes stale .js.map left by dev --sourcemap run.
      await buildWorldEditor(tmpOutfile);
      assert.equal(fs.existsSync(`${tmpOutfile}.map`), false, 'default rebuild must remove stale .js.map');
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

test('Part B hygiene control: git ls-files ignores untracked temp files and scans tracked out/dist/bin subdirs', async () => {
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

    const files = await collectTextFiles(tmpDir, ['client/web/src']);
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

test('Part B hygiene control: binary files, NUL-byte text files, .map source maps, secrets, public IPs, aliases & redaction', async () => {
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-hygiene-bin-'));
  try {
    execFileSync('git', ['init', '-q'], { cwd: tmpDir });
    execFileSync('git', ['config', 'user.name', 'Hygiene Test'], { cwd: tmpDir });
    execFileSync('git', ['config', 'user.email', 'hygiene@example.invalid'], { cwd: tmpDir });

    const seq = createSyntheticBannedTestSequence();
    const cleanPayload = Buffer.concat([
      Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0x00]),
      Buffer.from('IHDR_clean_metadata'),
    ]);
    const leakPayload = Buffer.concat([
      Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0x00]),
      Buffer.from([`// ${seq}_payload `, 'D:', '\\', WORKSPACE_WORD, '\\leak'].join('')),
    ]);
    const writeFile = (rel, content) => {
      const full = path.join(tmpDir, rel);
      fs.mkdirSync(path.dirname(full), { recursive: true });
      fs.writeFileSync(full, content);
    };

    writeFile('client/web/public/icon.png', cleanPayload);
    writeFile('client/web/public/leak_payload.png', leakPayload);
    writeFile(`client/web/public/bad_${seq}_icon.png`, cleanPayload);
    writeFile(`client/web/public/${WORKSPACE_WORD}_shot.png`, cleanPayload);
    writeFile(`client/web/public/nul_${seq}.dat`, leakPayload);
    writeFile(
      'client/web/public/nul-bypass.ts',
      Buffer.concat([Buffer.from('export const x = 1;\0\n'), Buffer.from([`// ${seq}_SkillList.xml D:`, '\\', WORKSPACE_WORD, '\\x\n'].join(''))]),
    );
    writeFile('client/web/public/app.js.map', JSON.stringify({ version: 3, sources: [['D:', '\\', WORKSPACE_WORD, '\\secret.ts'].join('')] }) + '\n');
    writeFile('client/web/public/app.map', JSON.stringify({ version: 3, sources: [`https://${['git', 'hub.com'].join('')}/x`] }) + '\n');
    writeFile(
      'client/web/public/escaped-content.js.map',
      [
        '{"version":3,"sources":["src/app.ts"],"sourcesContent":[',
        '"const api_secre\\u0074\\u003d\\u0022ESCAPEDSECRET\\u005fHEAD99body88\\u005fTAIL\\u0022;\\n',
        '// D\\u003A\\\\\\u0057orkSpace\\\\ESCAPEDPATH_HEAD\\\\leak\\\\ESCAPEDPATH_TAIL\\n',
        'const ep\\u003d\\u002245\\u002e77\\u002e88\\u002e99\\u0022;"',
        ']}\n',
      ].join(''),
    );
    writeFile('client/web/public/malformed.js.map', '{"version":3,"sourcesContent":["BROKENMAP_HEAD_NOT_ECHOED_TAIL"');
    execFileSync('git', ['add', '.'], { cwd: tmpDir });

    const files = await collectTextFiles(tmpDir, ['client/web/public']);
    const byPath = new Map(files.map((f) => [f.relPath, f]));
    assert.equal(byPath.get('client/web/public/icon.png')?.hasTextContent, false);
    assert.equal(byPath.get('client/web/public/nul-bypass.ts')?.hasTextContent, true);
    assert.equal(byPath.get('client/web/public/app.js.map')?.hasTextContent, true);
    assert.equal(byPath.get('client/web/public/app.map')?.hasTextContent, true);
    assert.equal(byPath.get('client/web/public/escaped-content.js.map')?.hasMalformedSourceMap, false);
    assert.equal(byPath.get('client/web/public/malformed.js.map')?.hasMalformedSourceMap, true);

    const opaqueCounts = new Array(REQUIRED_OPAQUE_ALLOWLIST.length).fill(0);
    const tokenCounts = new Map(REQUIRED_ALLOWED_TOKENS.map((t) => [t, 0]));
    const localCounts = new Array(REQUIRED_LOCAL_PATH_ALLOWLIST.length).fill(0);

    const vendorHits = files.flatMap((f) => scanFileForBannedSequence(f, opaqueCounts, tokenCounts));
    const localHits = files.flatMap((f) => scanFileForLocalPaths(f, REQUIRED_LOCAL_PATH_ALLOWLIST, localCounts, TRANSITIONAL_LOCAL_PATH_ALLOWLIST));
    const secretMapHits = files.flatMap((f) => scanFileForSecrets(f, [], []));
    const ipMapHits = files.flatMap((f) => scanFileForPublicIpv4(f, [], []));
    const malformedMapHits = files
      .filter((f) => f.hasMalformedSourceMap)
      .map((f) => `${f.relPath}:1: [malformed-source-map] ${redactToken(f.relPath)}`);
    assert.equal(vendorHits.some((v) => v.startsWith('client/web/public/icon.png:')), false);
    assert.equal(vendorHits.some((v) => v.startsWith('client/web/public/leak_payload.png:')), true);
    assert.equal(vendorHits.some((v) => v.startsWith(`client/web/public/nul_${seq}.dat:`)), true);
    assert.equal(vendorHits.some((v) => v.startsWith('client/web/public/nul-bypass.ts:2:')), true);
    assert.equal(localHits.some((v) => v.startsWith('client/web/public/leak_payload.png:')), true);
    assert.equal(localHits.some((v) => v.startsWith('client/web/public/nul-bypass.ts:2:')), true);
    assert.equal(localHits.some((v) => v.startsWith('client/web/public/app.js.map:1:')), true);
    assert.equal(secretMapHits.some((v) => v.startsWith('client/web/public/escaped-content.js.map:') && v.includes('[secret] sha256:')), true);
    assert.equal(localHits.some((v) => v.startsWith('client/web/public/escaped-content.js.map:') && v.includes('[local-path-or-handle] sha256:')), true);
    assert.equal(ipMapHits.some((v) => v.startsWith('client/web/public/escaped-content.js.map:') && v.includes('[public-ipv4] sha256:')), true);
    assert.equal(malformedMapHits.some((v) => v.startsWith('client/web/public/malformed.js.map:1: [malformed-source-map] sha256:')), true);

    const pem = ['-----BEGIN ', 'REDACTHEAD KEY REDACTTAIL PRIVATE KEY-----'].join('');
    const ghTok = ['gh', 'p_REDACTHEAD0123456789abcdefREDACTTAIL'].join('');
    const awsTok = ['AK', 'IA', 'IOSFODNN7EXAMPLE'].join('');
    const kvLine = ['const api_', 'secret = "', 'REDACTHEAD0123456789', 'REDACTTAIL";'].join('');
    const kvConfigLine = ['const api_key_', 'config = "', 'REDACTHEAD9876543210', 'TsRqPoNmLkREDACTTAIL";'].join('');
    const kvCodeLine = ['const secret_', 'code = "', 'REDACTHEAD1234567890', 'RuTyAlSkDjREDACTTAIL";'].join('');
    const secretLines = [pem, ghTok, awsTok, kvLine, kvConfigLine, kvCodeLine];
    writeFile('client/web/src/sec-lf.ts', secretLines.join('\n') + '\n');
    writeFile('client/web/src/sec-crlf.ts', secretLines.join('\r\n') + '\r\n');
    const lfFile = readScannedRepoFile('client/web/src/sec-lf.ts', path.join(tmpDir, 'client/web/src/sec-lf.ts'), true);
    const crlfFile = readScannedRepoFile('client/web/src/sec-lf.ts', path.join(tmpDir, 'client/web/src/sec-crlf.ts'), true);
    assert.equal(crlfFile.fileSha256Hex, lfFile.fileSha256Hex);
    const crlfAllowedCounts = [0];
    assert.deepEqual(
      scanFileForSecrets(crlfFile, [{ relPath: 'client/web/src/sec-lf.ts', sha256: lfFile.fileSha256Hex }], crlfAllowedCounts),
      [],
    );
    assert.equal(crlfAllowedCounts[0], 6);

    const secretHits = scanFileForSecrets({
      relPath: 'client/web/src/sec.ts',
      hasTextContent: true,
      lines: secretLines,
    });
    assert.equal(secretHits.length, 6);

    const badPublicIp = ip4(8, 8, 8, 8);
    const badCgnatIp = ip4(100, 128, 0, 1);
    const badVpsIp = ip4(45, 77, 12, 34);
    const verOk1 = ip4(4, 0, 0, 0);
    const verOk2 = ip4(6, 6, 87, 2);
    const verOk3 = ip4(2, 5, 29, 17);
    const ipHits = scanFileForPublicIpv4({
      relPath: 'client/web/src/net.ts',
      hasTextContent: true,
      lines: [
        `ok 10.0.0.1 172.16.0.1 192.168.1.1 127.0.0.1 100.64.0.1 192.0.2.1 198.51.100.1 203.0.113.1 0.0.0.0 169.254.1.1 Version=${verOk1} (Linux ${verOk2}) OID (${verOk3})`,
        `bad ${badPublicIp}`,
        `bad_cgnat ${badCgnatIp}`,
        `VPS (${badVpsIp})`,
        `Linux server connected to ${badVpsIp}`,
        `version = "1.0" connecting to ${badVpsIp}`,
      ],
    });
    assert.equal(ipHits.length, 5);
    assert.equal(ipHits.some((h) => h.startsWith('client/web/src/net.ts:4:')), true);
    assert.equal(ipHits.some((h) => h.startsWith('client/web/src/net.ts:5:')), true);
    assert.equal(ipHits.some((h) => h.startsWith('client/web/src/net.ts:6:')), true);

    const aliasHits = scanFileForLocalPaths(
      { relPath: 'client/web/src/alias.ts', hasTextContent: true, lines: [`// author ${ALT_HANDLE} (${['nguyen.', SECOND_HANDLE, '@example.invalid'].join('')})`] },
      REQUIRED_LOCAL_PATH_ALLOWLIST,
      localCounts,
      TRANSITIONAL_LOCAL_PATH_ALLOWLIST,
    );
    assert.equal(aliasHits.length, 1);

    const markedMapHits = scanWorldEditorSourceMap(JSON.stringify({
      version: 3,
      sourceRoot: `/${WORKSPACE_WORD}/REDACTHEAD_ROOT_REDACTTAIL`,
      sources: ['../../../REDACTHEAD-wt/REDACTTAIL/leak.ts'],
    }));
    const markedBannerHits = scanWorldEditorBannerLines([`// ../../../${FRESH_WT}/REDACTHEAD/leak_REDACTTAIL.ts`]);
    assert.equal(markedMapHits.length, 2);
    assert.equal(markedBannerHits.length, 1);

    let cleanOutputsErrMsg = '';
    try {
      assertCleanWorldEditorOutputs(
        `// ../../../${FRESH_WT}/REDACTHEAD/banner_REDACTTAIL.ts\n`,
        JSON.stringify({ version: 3, sources: ['src/ok.ts'] }),
      );
    } catch (e) {
      cleanOutputsErrMsg += `${e.message}\n`;
    }
    try {
      assertCleanWorldEditorOutputs(
        '// src/ok.ts\n',
        JSON.stringify({ version: 3, sources: ['../../../REDACTHEAD-wt/REDACTTAIL/leak.ts'] }),
      );
    } catch (e) {
      cleanOutputsErrMsg += `${e.message}\n`;
    }

    const allDiagnostics = [
      ...vendorHits,
      ...localHits,
      ...secretMapHits,
      ...ipMapHits,
      ...malformedMapHits,
      ...secretHits,
      ...ipHits,
      ...aliasHits,
      ...markedMapHits,
      ...markedBannerHits,
      cleanOutputsErrMsg,
    ].join('\n');
    for (const leaked of [
      'REDACTHEAD', 'REDACTTAIL', 'ESCAPEDSECRET', '99body88', 'ESCAPEDPATH',
      'BROKENMAP', 'NOT_ECHOED', '45.77', '12.34', '88.99', 'leak.ts',
      ghTok, pem, '100.1', ALT_HANDLE, SECOND_HANDLE,
    ]) {
      assert.equal(allDiagnostics.includes(leaked), false, `diagnostic leaked substring: ${leaked}`);
    }
    assert.ok(secretHits.every((h) => h.includes('[secret] sha256:')));
    assert.ok(ipHits.every((h) => h.includes('[public-ipv4] sha256:')));
    assert.ok(markedMapHits.every((h) => h.includes('[world-editor-map] sha256:')));
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});
