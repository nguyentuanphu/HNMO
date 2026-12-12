// K5 guard test: nothing a player or host can see or click may lead to GitHub.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '../../..');

const GITHUB_PATTERN = /\b(?:github\.com|github\.io|githubusercontent\.com)\b/i;

function isAllowlistedPath(relPath) {
  const norm = relPath.replace(/\\/g, '/');
  const base = path.basename(norm);
  if (/^licenses\//i.test(norm) || /\/licenses\//i.test(norm)) return true;
  if (/-LICENSE$/i.test(base) || /-NOTICE$/i.test(base) || base === 'THIRD-PARTY-NOTICES.txt') return true;
  // Vendored libraries (three.js, bootstrap, Stats.js, BlazorInputFile)
  if (/\/(three|bootstrap|Stats\.js|BlazorInputFile)\b/i.test(norm) || /\/wwwroot\/lib\//i.test(norm)) return true;
  return false;
}

function collectFiles(dir, predicate, out = []) {
  if (!fs.existsSync(dir)) return out;
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      collectFiles(full, predicate, out);
    } else if (entry.isFile() && predicate(full)) {
      out.push(full);
    }
  }
  return out;
}

function findGitHubLinks(files, rootDir) {
  const hits = [];
  for (const file of files) {
    const rel = path.relative(rootDir, file).replace(/\\/g, '/');
    if (isAllowlistedPath(rel)) continue;
    const lines = fs.readFileSync(file, 'utf8').split(/\r?\n/);
    for (let i = 0; i < lines.length; i++) {
      if (GITHUB_PATTERN.test(lines[i])) {
        // Allow code comments inside vendored libraries even if placed in custom paths.
        if (/^\s*(\/\/|\/\*|\*)/.test(lines[i]) && /(three\.js|bootstrap|Stats\.js|BlazorInputFile)/i.test(lines[i])) continue;
        hits.push(`${rel}:${i + 1}: ${lines[i].trim()}`);
      }
    }
  }
  return hits;
}

test('K5: no user-facing file contains a GitHub link', () => {
  const targets = [
    ...collectFiles(path.join(repoRoot, 'client/web/public'), (f) => /\.(html|js|css|json)$/i.test(f)),
    ...collectFiles(path.join(repoRoot, 'client/web/src'), () => true),
    ...collectFiles(path.join(repoRoot, 'server/src/Web/AdminPanel'), (f) => /\.(razor|resx)$/i.test(f)),
    ...collectFiles(path.join(repoRoot, 'client/web/tools/hnmo'), (f) => /\.(sh|ps1|cmd|bat)$/i.test(f) || path.basename(f) === 'README.txt'),
    ...collectFiles(path.join(repoRoot, 'client/src/bin/Data/Interface/RmlUi'), (f) => /\.rml$/i.test(f)),
    ...collectFiles(path.join(repoRoot, 'server/src/Startup/Data/Interface/RmlUi'), (f) => /\.rml$/i.test(f)),
    path.join(repoRoot, 'server/docs-website/docusaurus.config.js'),
  ].filter((f) => fs.existsSync(f));

  assert.ok(targets.length > 20, 'expected user-facing targets to be scanned');
  const hits = findGitHubLinks(targets, repoRoot);
  assert.deepEqual(hits, [], `Found user-facing GitHub links:\n${hits.join('\n')}`);
});

test('K5: negative control detects a GitHub link in a temp file', () => {
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-k5-'));
  try {
    const badFile = path.join(tmpDir, 'page.html');
    fs.writeFileSync(badFile, '<a href="https://github.com/example/repo">Repo</a>\n', 'utf8');
    const hits = findGitHubLinks([badFile], tmpDir);
    assert.equal(hits.length, 1);
    assert.match(hits[0], /page\.html:1:/);
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});
