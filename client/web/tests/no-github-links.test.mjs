// K5 guard test: nothing a player or host can see or click may lead to GitHub.
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '../../..');

const GH_COM = ['github', 'com'].join('.');
const GH_IO = ['github', 'io'].join('.');
const GH_UC = ['githubusercontent', 'com'].join('.');
const REPO_SLUG = `${['nguyen', 'tuan', 'phu'].join('')}/HNMO`;

const GITHUB_PATTERN = new RegExp(
  `\\b(?:${GH_COM.replace('.', '\\.')}|${GH_IO.replace('.', '\\.')}|${GH_UC.replace('.', '\\.')})\\b`,
  'i',
);
const CANDIDATE_URL_RE = new RegExp(
  `https?://(?:<user>\\.${GH_IO.replace('.', '\\.')}(?:/HNMO/)?|(?:[\\w.-]+\\.)?(?:${GH_COM.replace('.', '\\.')}|${GH_IO.replace('.', '\\.')}|${GH_UC.replace('.', '\\.')})(?:/[^\\s<>\\)\\]"'\`]*)?)|(?:[\\w.-]+\\.)?(?:${GH_COM.replace('.', '\\.')}|${GH_IO.replace('.', '\\.')}|${GH_UC.replace('.', '\\.')})(?:/[^\\s<>\\)\\]"'\`]*)?`,
  'gi',
);
const AVALONIA_XMLNS_RE = new RegExp(`xmlns(?::[A-Za-z0-9_-]+)?\\s*=\\s*"https://${GH_COM.replace('.', '\\.')}/avaloniaui[^"]*"`, 'gi');
const JSON_SCHEMA_RE = new RegExp(`"\\$schema"\\s*:\\s*"https://raw\\.${GH_UC.replace('.', '\\.')}/[^"]+"`, 'gi');

const BINARY_EXTS = new Set([
  '.png', '.jpg', '.jpeg', '.webp', '.gif', '.ico', '.bmp', '.tga',
  '.ozj', '.ozt', '.ozb', '.ozg', '.ozd', '.bmd', '.att',
  '.obj', '.mp3', '.wav', '.ogg', '.opus', '.otf', '.ttf', '.swf',
  '.psd', '.lib', '.dll', '.exe', '.pdb', '.pak', '.hpk', '.zip',
  '.tar', '.gz', '.pdf', '.woff2', '.ktx2', '.csr', '.tsbuildinfo',
  '.wasm', '.node', '.so', '.dylib', '.a', '.o', '.class', '.jar',
  '.dex', '.apk', '.aab',
]);

const TEXT_LIKE_EXTS = new Set([
  '.cs', '.csproj', '.sln', '.slnx', '.props', '.targets', '.config', '.json', '.jsonc',
  '.js', '.mjs', '.cjs', '.ts', '.mts', '.cts', '.jsx', '.tsx', '.css', '.scss', '.html', '.htm',
  '.xml', '.xaml', '.axaml', '.resx', '.razor', '.md', '.mdx', '.txt', '.log', '.yml', '.yaml',
  '.ps1', '.psm1', '.sh', '.bash', '.cmd', '.bat', '.py', '.cpp', '.c', '.cc', '.h', '.hpp',
  '.kt', '.kts', '.java', '.gradle', '.gitignore', '.gitattributes', '.editorconfig', '.manifest',
  '.svg', '.csv', '.ini', '.toml', '.rml', '.rcss', '.cmake', '.sql', '.env',
]);

const JS_SCAN_PREFIXES = [
  'client/web/',
  'server/src/Web/',
  'server/src/ClientLauncher/',
  'server/docs-website/',
  'client/src/bin/Data/Interface/RmlUi/',
  'server/src/Startup/Data/Interface/RmlUi/',
];

const NARROW_ALLOWLIST = [
  { relPath: 'server/docs-website/README.md', url: `https://<user>.${GH_IO}` },
  { relPath: 'server/docs-website/README.md', url: `https://<user>.${GH_IO}/HNMO/` },
  { relPath: 'server/docs-website/README.md', url: `https://${GH_COM}/advisories/GHSA-5c6j-r48x-rmvq` },
  { relPath: 'server/docs-website/README.md', url: `https://${GH_COM}/advisories/GHSA-qj8w-gfj5-8c6v` },
  { relPath: 'server/docs-website/README.md', url: `https://${GH_COM}/advisories/GHSA-w5hq-g745-h8pq` },
  { relPath: 'server/docs-website/README.md', url: `https://${GH_COM}/advisories/GHSA-w3rx-r6r6-pgpr` },
  { relPath: 'server/docs-website/README.md', url: `https://${GH_COM}/advisories/GHSA-5p2g-fcmc-qvqq` },
];

// Stripped on origin/main (d2162855c); transitional matching is exact-URL only (no prefix matching).
const TRANSITIONAL_ALLOWLIST = [];

function isStructuralSkipPath(relPath) {
  const norm = relPath.replace(/\\/g, '/');
  const base = path.basename(norm);
  if (norm.endsWith('.d.ts')) return true;
  if (base === 'package-lock.json' || base === '.gitignore' || base === '.gitmodules') return true;
  if (/^licenses\//i.test(norm) || /\/licenses\//i.test(norm)) return true;
  if (/-LICENSE$/i.test(base) || /-NOTICE$/i.test(base) || base === 'THIRD-PARTY-NOTICES.txt') return true;
  if (/\/(three|bootstrap|Stats\.js|BlazorInputFile)\b/i.test(norm) || /\/wwwroot\/lib\//i.test(norm)) return true;
  return false;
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

function extractPrintableBinaryRuns(buf) {
  const runs = [];
  let start = -1;
  for (let i = 0; i <= buf.length; i++) {
    const b = i < buf.length ? buf[i] : 0;
    if ((b >= 0x20 && b <= 0x7e) || b === 0x09) {
      if (start < 0) start = i;
    } else if (start >= 0) {
      const len = i - start;
      if (len >= 9) {
        const slice = buf.subarray(start, i);
        if (slice.includes(0x2e) && (slice.includes(0x67) || slice.includes(0x47))) {
          runs.push(slice.toString('ascii'));
        }
      }
      start = -1;
    }
  }
  return runs;
}

function collectSourceMapStrings(node, out) {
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
      if (sec && typeof sec === 'object' && sec.map) collectSourceMapStrings(sec.map, out);
    }
  }
}

function readSurfaceLines(relPath, fullPath) {
  const buf = fs.readFileSync(fullPath);
  const ext = path.extname(relPath).toLowerCase();
  if (BINARY_EXTS.has(ext)) {
    return extractPrintableBinaryRuns(buf);
  }
  if (buf.length >= 2 && buf[0] === 0xff && buf[1] === 0xfe) {
    return buf.subarray(2).toString('utf16le').replace(/\0/g, ' ').split(/\r?\n/);
  }
  if (buf.length >= 2 && buf[0] === 0xfe && buf[1] === 0xff) {
    const swapped = Buffer.allocUnsafe(buf.length - 2);
    for (let i = 2; i + 1 < buf.length; i += 2) {
      swapped[i - 2] = buf[i + 1];
      swapped[i - 1] = buf[i];
    }
    return swapped.toString('utf16le').replace(/\0/g, ' ').split(/\r?\n/);
  }
  if (!buf.includes(0) || TEXT_LIKE_EXTS.has(ext) || isTextLikeMap(relPath, buf)) {
    const rawText = buf.toString('utf8');
    const lines = rawText.replace(/\0/g, ' ').split(/\r?\n/);
    if (relPath.toLowerCase().endsWith('.map')) {
      try {
        const parsed = JSON.parse(rawText.replace(/^\uFEFF/, ''));
        collectSourceMapStrings(parsed, lines);
      } catch {
        // Fallback raw text lines are already included above; RepoHygiene reports malformed source maps.
      }
    }
    return lines;
  }
  return extractPrintableBinaryRuns(buf);
}

function redactToken(token) {
  const hex = crypto.createHash('sha256').update(`hnmo-hygiene-v1:${String(token ?? '')}`, 'utf8').digest('hex').slice(0, 12);
  return `sha256:${hex}`;
}

function collectSurfaceFiles(rootDir) {
  if (fs.existsSync(path.join(rootDir, '.git'))) {
    const raw = execFileSync('git', ['-C', rootDir, 'ls-files', '-z'], {
      maxBuffer: 50 * 1024 * 1024,
    });
    const out = [];
    for (const rawPath of raw.toString('utf8').split('\0')) {
      if (!rawPath) continue;
      const rel = rawPath.replace(/\\/g, '/');
      if (!JS_SCAN_PREFIXES.some((p) => rel.startsWith(p))) continue;
      if (isStructuralSkipPath(rel)) continue;
      const full = path.join(rootDir, rel);
      if (!fs.existsSync(full) || !fs.statSync(full).isFile()) continue;
      out.push({ relPath: rel, fullPath: full });
    }
    return out;
  }

  const out = [];
  for (const prefix of JS_SCAN_PREFIXES) {
    const dir = path.join(rootDir, prefix);
    if (!fs.existsSync(dir)) continue;
    const stack = [dir];
    while (stack.length > 0) {
      const cur = stack.pop();
      for (const entry of fs.readdirSync(cur, { withFileTypes: true })) {
        const full = path.join(cur, entry.name);
        if (entry.isDirectory()) {
          if (['.git', 'node_modules', 'bin', 'obj'].includes(entry.name)) continue;
          stack.push(full);
        } else if (entry.isFile()) {
          const rel = path.relative(rootDir, full).replace(/\\/g, '/');
          if (isStructuralSkipPath(rel)) continue;
          out.push({ relPath: rel, fullPath: full });
        }
      }
    }
  }
  return out;
}

function stripStructuralUris(line) {
  return line.replace(AVALONIA_XMLNS_RE, '').replace(JSON_SCHEMA_RE, '');
}

function extractCandidateUrls(line) {
  const results = [];
  CANDIDATE_URL_RE.lastIndex = 0;
  let m;
  while ((m = CANDIDATE_URL_RE.exec(line)) !== null) {
    const clean = m[0].replace(/[.,;:!?)'"`]+$/, '');
    if (clean && GITHUB_PATTERN.test(clean)) results.push(clean);
  }
  return results;
}

function findGitHubLinks(files, transitionalAllowlist = TRANSITIONAL_ALLOWLIST) {
  const hits = [];
  for (const { relPath, fullPath } of files) {
    if (isStructuralSkipPath(relPath)) continue;
    const lines = readSurfaceLines(relPath, fullPath);
    for (let i = 0; i < lines.length; i++) {
      const raw = lines[i];
      if (!GITHUB_PATTERN.test(raw)) continue;
      const stripped = stripStructuralUris(raw);
      if (!GITHUB_PATTERN.test(stripped)) continue;
      const candidates = extractCandidateUrls(stripped);
      if (candidates.length === 0) {
        hits.push(`${relPath}:${i + 1}: [github-link] ${redactToken('github')}`);
        continue;
      }
      for (const candidate of candidates) {
        const lc = candidate.toLowerCase();
        const allowed = NARROW_ALLOWLIST.some((e) => e.relPath === relPath && lc === e.url.toLowerCase())
          || transitionalAllowlist.some((e) => e.relPath === relPath && lc === e.url.toLowerCase());
        if (!allowed) {
          hits.push(`${relPath}:${i + 1}: [github-link] ${redactToken(candidate)}`);
        }
      }
    }
  }
  return hits;
}

test('K5: no user-facing file contains a GitHub link (git ls-files coverage)', () => {
  const targets = collectSurfaceFiles(repoRoot);
  assert.ok(targets.length > 50, 'expected user-facing targets to be scanned');
  const hits = findGitHubLinks(targets);
  assert.deepEqual(hits, [], `Found user-facing GitHub links:\n${hits.join('\n')}`);
});

test('K5: control detects docs-website, ClientLauncher, .mjs, .mdx, .svg, .yml, .map, NUL text, binary runs, exact-URL allowlist & redaction', () => {
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-k5-'));
  try {
    execFileSync('git', ['init', '-q'], { cwd: tmpDir });
    execFileSync('git', ['config', 'user.name', 'K5 Test'], { cwd: tmpDir });
    execFileSync('git', ['config', 'user.email', 'k5@example.invalid'], { cwd: tmpDir });

    const writeRel = (rel, content) => {
      const full = path.join(tmpDir, rel);
      fs.mkdirSync(path.dirname(full), { recursive: true });
      fs.writeFileSync(full, content);
    };

    writeRel('client/web/public/page.html', `<a href="https://${GH_COM}/example/repo">Repo</a>\n`);
    writeRel('client/web/src/mod.mjs', `export const u = "https://${GH_COM}/example/mjs";\n`);
    writeRel('client/web/public/icon.svg', `<svg><a href="https://${GH_COM}/example/svg">x</a></svg>\n`);
    writeRel('server/docs-website/docs/page.mdx', `See https://${GH_COM}/example/mdx\n`);
    writeRel('server/docs-website/cfg.yml', `url: https://${GH_COM}/example/yml\n`);
    writeRel('server/src/ClientLauncher/View.cs', `const string U = "https://${GH_COM}/example/launcher";\n`);
    writeRel('client/web/src/clean.axaml', `<Application xmlns="https://${GH_COM}/avaloniaui" />\n`);
    writeRel('client/web/src/nul-bypass.ts', Buffer.concat([Buffer.from('const a = 1;\0\n// '), Buffer.from(`https://${GH_COM}/example/nul-bypass\n`)]));
    writeRel('client/web/public/app.js.map', `{"version":3,"sources":["https://${GH_COM}/example/map-js"],"sourcesContent":["const u = \\"https:\\u002f\\u002fgit\\u0068ub.com\\u002fK5ESCAPED_HEAD\\u002fK5ESCAPED_TAIL\\";"]}\n`);
    writeRel('client/web/public/app.map', `{"version":3,"sources":["https://${GH_COM}/example/map-json"]}\n`);
    writeRel('client/web/public/blob.bin', Buffer.concat([Buffer.from([0x89, 0x50, 0x00, 0x01]), Buffer.from(`https://${GH_COM}/example/bin-leak\x00`)]));
    execFileSync('git', ['add', '.'], { cwd: tmpDir });

    writeRel('server/docs-website/untracked.mdx', `https://${GH_COM}/example/untracked\n`);

    const files = collectSurfaceFiles(tmpDir);
    assert.equal(files.some((f) => f.relPath === 'server/docs-website/untracked.mdx'), false);
    const hits = findGitHubLinks(files);
    assert.equal(hits.length, 13);
    assert.equal(hits.some((h) => h.startsWith('client/web/public/app.js.map:4:')), true);
    assert.ok(hits.every((h) => h.includes('[github-link] sha256:') && !h.includes('example/') && !h.includes('const u =') && !h.includes('K5ESCAPED_HEAD') && !h.includes('K5ESCAPED_TAIL') && !h.includes(GH_COM)));

    const exactUrl = `https://${GH_COM}/example-org/exact`;
    writeRel('client/web/src/exact.ts', [
      `const ok = "${exactUrl}";`,
      `const extra = "${exactUrl}/extra";`,
      `const sib = "${exactUrl}-sib";`,
      `const both = "${exactUrl} https://${GH_COM}/example-org/second";`,
    ].join('\n') + '\n');
    const exactHits = findGitHubLinks(
      [{ relPath: 'client/web/src/exact.ts', fullPath: path.join(tmpDir, 'client/web/src/exact.ts') }],
      [{ relPath: 'client/web/src/exact.ts', url: exactUrl }],
    );
    assert.equal(exactHits.length, 3);
    assert.ok(exactHits.every((h) => h.includes('sha256:') && !h.includes('example-org') && !h.includes(GH_COM)));
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});
