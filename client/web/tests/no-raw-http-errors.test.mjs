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

test('startingPage.ts is removed (i349 launcher-only first run)', () => {
  assert.equal(fs.existsSync(path.join(repoRoot, 'client/web/src/startingPage.ts')), false);
});
