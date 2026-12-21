// Guards against raw HTTP error codes leaking into user-facing web pages and scripts.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '../../..');

const RAW_HTTP_PATTERNS = [
  /\bHTTP\s+[45]\d{2}\b/i,
  /\bHTTP\s*\$\{/,
  /['"]HTTP\s*['"]\s*\+/,
  /\bError\s*\(\s*\$\{[^}]*status/i,
  /Lỗi\s*\(\s*\$\{[^}]*status/i,
];

const INTERNAL_ALLOWLIST = new Map([
  [
    'client/web/src/ui/rml.ts',
    new Set([
      'if (!response.ok) throw new Error(`HTTP ${response.status} fetching ${url}`);',
    ]),
  ],
]);

function walkFiles(dir, predicate, out = []) {
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      walkFiles(full, predicate, out);
    } else if (entry.isFile() && predicate(entry.name)) {
      out.push(full);
    }
  }
  return out;
}

function stripComments(source, ext) {
  if (ext === '.html') {
    return source.replace(/<!--[\s\S]*?-->/g, (m) => m.replace(/[^\n]/g, ' '));
  }
  return source
    .replace(/\/\*[\s\S]*?\*\//g, (m) => m.replace(/[^\n]/g, ' '))
    .replace(/(^|[^:\\])\/\/.*$/gm, '$1');
}

function scanFiles() {
  const publicDir = path.join(repoRoot, 'client/web/public');
  const targets = [
    ...fs.readdirSync(publicDir, { withFileTypes: true })
      .filter((entry) => entry.isFile() && entry.name.endsWith('.html'))
      .map((entry) => path.join(publicDir, entry.name)),
    ...walkFiles(path.join(repoRoot, 'client/web/src'), (name) => name.endsWith('.ts')),
    ...walkFiles(path.join(repoRoot, 'server/src/Web/AdminPanel/Scripts'), (name) => name.endsWith('.ts')),
  ];
  const violations = [];
  for (const full of targets) {
    const rel = path.relative(repoRoot, full).replace(/\\/g, '/');
    const ext = path.extname(full).toLowerCase();
    const cleaned = stripComments(fs.readFileSync(full, 'utf8'), ext);
    const allowedLines = INTERNAL_ALLOWLIST.get(rel);
    const lines = cleaned.split(/\r?\n/);
    for (let i = 0; i < lines.length; i++) {
      const line = lines[i];
      const trimmed = line.trim();
      if (!trimmed) continue;
      if (allowedLines && allowedLines.has(trimmed)) continue;
      for (const re of RAW_HTTP_PATTERNS) {
        if (re.test(line)) {
          violations.push(`${rel}:${i + 1}: ${trimmed}`);
          break;
        }
      }
    }
  }
  return violations;
}

test('no user-facing raw HTTP status strings exist in web HTML or TS sources', () => {
  const violations = scanFiles();
  assert.deepEqual(
    violations,
    [],
    `Unexpected raw HTTP status formatting found:\n${violations.join('\n')}`,
  );
});

test('control-recovery.html shows untrusted card without startup progress UI', () => {
  const html = fs.readFileSync(path.join(repoRoot, 'client/web/public/control-recovery.html'), 'utf8');
  assert.match(html, /id="untrustedCard"[^>]*\bhidden\b/);
  assert.match(html, /id="hnmo-dev-credit"/);
  assert.doesNotMatch(html, /<progress\b|progress-bar|progressCard|readyBar|id="ready"/i);
  assert.doesNotMatch(html, /99%/);
  assert.doesNotMatch(html, /Starting HNMO/i);
});

test('controlRecoveryPage.ts handles 401/403 with EN/VI tray-icon guidance and sanitizes raw HTTP errors', () => {
  const ts = fs.readFileSync(path.join(repoRoot, 'client/web/src/controlRecoveryPage.ts'), 'utf8');
  assert.match(ts, /status\s*===\s*401\s*\|\|\s*status\s*===\s*403/);
  assert.ok(ts.includes('Open HNMO from the HNMO icon next to the clock → Open admin panel.'));
  assert.ok(ts.includes('Mở HNMO từ biểu tượng HNMO cạnh đồng hồ → Mở trang quản trị.'));
  assert.match(ts, /untrustedCard\.hidden\s*=\s*false/);
  assert.match(ts, /statusEl\.hidden\s*=\s*true/);
  assert.match(ts, /reason\.hidden\s*=\s*true/);
  assert.match(ts, /restart\.hidden\s*=\s*true/);
  assert.match(ts, /showLog\.hidden\s*=\s*true/);
  assert.match(ts, /downloadLog\.hidden\s*=\s*true/);
  assert.match(ts, /admin\.hidden\s*=\s*true/);
  assert.match(ts, /logView\.hidden\s*=\s*true/);
  assert.match(ts, /RAW_HTTP_STATUS_RE/);
  assert.match(ts, /sanitizeErrorText/);
});

test('startingPage.ts throws internal progress_unavailable instead of raw HTTP status', () => {
  const ts = fs.readFileSync(path.join(repoRoot, 'client/web/src/startingPage.ts'), 'utf8');
  assert.match(ts, /throw new Error\('progress_unavailable'\)/);
  assert.doesNotMatch(ts, /HTTP\s*\$\{/);
});
