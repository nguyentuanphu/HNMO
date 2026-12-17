// K5 guard test: nothing a player or host can see or click may lead to GitHub.
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '../../..');

const GH_COM = ['github', 'com'].join('.');
const GH_IO = ['github', 'io'].join('.');
const GH_UC = ['githubusercontent', 'com'].join('.');
const REPO_SLUG = `${['nguyen', 'tuanphu'].join('')}/HNMO`;

const GITHUB_PATTERN = new RegExp(
  `\\b(?:${GH_COM.replace('.', '\\.')}|${GH_IO.replace('.', '\\.')}|${GH_UC.replace('.', '\\.')})\\b`,
  'i',
);
const AVALONIA_XMLNS_RE = new RegExp(`xmlns(?::[A-Za-z0-9_-]+)?\\s*=\\s*"https://${GH_COM.replace('.', '\\.')}/avaloniaui[^"]*"`, 'gi');
const JSON_SCHEMA_RE = new RegExp(`"\\$schema"\\s*:\\s*"https://raw\\.${GH_UC.replace('.', '\\.')}/[^"]+"`, 'gi');

const BINARY_EXTS = new Set([
  '.png', '.jpg', '.jpeg', '.webp', '.gif', '.ico', '.bmp', '.tga',
  '.ozj', '.ozt', '.ozb', '.ozg', '.ozd', '.bmd', '.map', '.att',
  '.obj', '.mp3', '.wav', '.ogg', '.opus', '.otf', '.ttf', '.swf',
  '.psd', '.lib', '.dll', '.exe', '.pdb', '.pak', '.hpk', '.zip',
  '.tar', '.gz', '.pdf', '.woff2', '.ktx2', '.csr', '.tsbuildinfo',
  '.wasm', '.node', '.so', '.dylib', '.a', '.o', '.class', '.jar',
  '.dex', '.apk', '.aab',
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
  { relPath: 'server/src/Web/AdminPanel/HNMO.Web.AdminPanel.csproj', substring: `https://${GH_COM}/dotnet/sdk/issues/52089` },
  { relPath: 'server/docs-website/README.md', substring: `https://<user>.${GH_IO}` },
  { relPath: 'server/docs-website/README.md', substring: `https://${GH_COM}/advisories/GHSA-` },
];

// Optional transitional entries cleaned by sibling docs/108-k5-strip-github-links & feat/108-data-dedup-zstd.
const TRANSITIONAL_ALLOWLIST = [
  { relPath: 'server/docs-website/README.md', substring: `https://${GH_COM}/${REPO_SLUG}` },
  { relPath: 'server/docs-website/docs/admin-panel/game-configuration.md', substring: `https://${GH_COM}/Khdoop/mu-online-history` },
  { relPath: 'server/docs-website/docs/admin-panel/logs-and-monitoring.md', substring: `https://${GH_COM}/serilog/serilog-settings-configuration` },
  { relPath: 'server/docs-website/docs/admin-panel/logs-and-monitoring.md', substring: `https://${GH_COM}/${REPO_SLUG}/issues` },
  { relPath: 'server/docs-website/docs/admin-panel/plugins.md', substring: `https://${GH_COM}/${REPO_SLUG}/blob/master/src/PlugIns/Readme.md` },
  { relPath: 'server/docs-website/docs/deployment/all-in-one-traefik.md', substring: `https://${GH_COM}/git-guides/install-git` },
  { relPath: 'server/docs-website/docs/deployment/all-in-one-traefik.md', substring: `https://${GH_COM}/${REPO_SLUG}.git` },
  { relPath: 'server/docs-website/docs/deployment/all-in-one.md', substring: `https://${GH_COM}/git-guides/install-git` },
  { relPath: 'server/docs-website/docs/deployment/all-in-one.md', substring: `https://${GH_COM}/${REPO_SLUG}.git` },
  { relPath: 'server/docs-website/docs/deployment/all-in-one.md', substring: `https://${GH_COM}/grafana/docker-otel-lgtm` },
  { relPath: 'server/docs-website/docs/deployment/distributed.md', substring: `https://${GH_COM}/${REPO_SLUG}/issues?q=is%3Aissue%20state%3Aopen%20label%3Adistributed-deployment` },
  { relPath: 'server/docs-website/docs/deployment/distributed.md', substring: `https://${GH_COM}/${REPO_SLUG}.git` },
  { relPath: 'server/docs-website/docs/deployment/distributed.md', substring: `https://${GH_COM}/grafana/docker-otel-lgtm` },
  { relPath: 'server/docs-website/docs/deployment/kubernetes.md', substring: `https://${GH_COM}/${REPO_SLUG}/tree/master/deploy/kubernetes/hnmo` },
  { relPath: 'server/docs-website/docs/deployment/kubernetes.md', substring: `https://dapr.${GH_IO}/helm-charts` },
  { relPath: 'server/docs-website/docs/deployment/kubernetes.md', substring: `https://${GH_COM}/${REPO_SLUG}/blob/master/deploy/kubernetes/hnmo/values.yaml` },
  { relPath: 'server/docs-website/docs/deployment/overview.md', substring: `https://${GH_COM}/${REPO_SLUG}/issues?q=is%3Aissue%20state%3Aopen%20label%3Adistributed-deployment` },
  { relPath: 'server/docs-website/docs/deployment/startup-parameters.md', substring: `https://${GH_COM}/serilog/serilog-settings-configuration` },
  { relPath: 'server/docs-website/docs/development/architecture.md', substring: `https://${GH_COM}/${REPO_SLUG}/` },
  { relPath: 'server/docs-website/docs/development/architecture.md', substring: `https://${GH_COM}/dotnet/efcore` },
  { relPath: 'server/docs-website/docs/development/contributing.md', substring: `https://${GH_COM}/${REPO_SLUG}` },
  { relPath: 'server/docs-website/docs/development/solution-structure.md', substring: `https://${GH_COM}/${REPO_SLUG}/blob/master/` },
  { relPath: 'server/docs-website/docs/getting-started/docker.md', substring: `https://${GH_COM}/git-guides/install-git` },
  { relPath: 'server/docs-website/docs/getting-started/docker.md', substring: `https://${GH_COM}/${REPO_SLUG}.git` },
  { relPath: 'server/docs-website/docs/getting-started/from-source.md', substring: `https://${GH_COM}/${REPO_SLUG}/blob/master/AGENTS.md` },
  { relPath: 'server/docs-website/docs/getting-started/game-client.md', substring: `https://${GH_COM}/${REPO_SLUG}/releases/download/` },
  { relPath: 'server/docs-website/docs/getting-started/requirements.md', substring: `https://${GH_COM}/${REPO_SLUG}/releases/download/` },
  { relPath: 'server/docs-website/docs/intro.md', substring: `https://${GH_COM}/dotnet/efcore` },
  { relPath: 'server/docs-website/docs/intro.md', substring: `https://${GH_COM}/${REPO_SLUG}` },
  { relPath: 'server/docs-website/docs/reference/packets.md', substring: `https://${GH_COM}/${REPO_SLUG}/` },
  { relPath: 'server/docs-website/docs/server-features/discord.md', substring: `https://${GH_COM}/${REPO_SLUG}` },
  { relPath: 'server/docs-website/docs/server-features/player-shop-currencies.md', substring: `https://${GH_COM}/${REPO_SLUG}` },
];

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
      if (BINARY_EXTS.has(path.extname(rel).toLowerCase())) continue;
      const full = path.join(rootDir, rel);
      if (!fs.existsSync(full) || !fs.statSync(full).isFile()) continue;
      const buf = fs.readFileSync(full);
      if (buf.includes(0)) continue;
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
          if (BINARY_EXTS.has(path.extname(rel).toLowerCase())) continue;
          const buf = fs.readFileSync(full);
          if (buf.includes(0)) continue;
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

function findGitHubLinks(files) {
  const hits = [];
  for (const { relPath, fullPath } of files) {
    if (isStructuralSkipPath(relPath)) continue;
    const lines = fs.readFileSync(fullPath, 'utf8').split(/\r?\n/);
    for (let i = 0; i < lines.length; i++) {
      const raw = lines[i];
      if (!GITHUB_PATTERN.test(raw)) continue;
      const stripped = stripStructuralUris(raw);
      if (!GITHUB_PATTERN.test(stripped)) continue;
      if (/^\s*(\/\/|\/\*|\*)/.test(raw) && /(three\.js|bootstrap|Stats\.js|BlazorInputFile)/i.test(raw)) continue;
      const allowed = NARROW_ALLOWLIST.some((e) => e.relPath === relPath && raw.toLowerCase().includes(e.substring.toLowerCase()))
        || TRANSITIONAL_ALLOWLIST.some((e) => e.relPath === relPath && raw.toLowerCase().includes(e.substring.toLowerCase()));
      if (!allowed) {
        hits.push(`${relPath}:${i + 1}: ${raw.trim()}`);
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

test('K5: control detects docs-website, ClientLauncher, .mjs, .mdx, .svg, .yml and ignores untracked files & structural xmlns', () => {
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-k5-'));
  try {
    execFileSync('git', ['init', '-q'], { cwd: tmpDir });
    execFileSync('git', ['config', 'user.name', 'K5 Test'], { cwd: tmpDir });
    execFileSync('git', ['config', 'user.email', 'k5@example.invalid'], { cwd: tmpDir });

    const writeRel = (rel, content) => {
      const full = path.join(tmpDir, rel);
      fs.mkdirSync(path.dirname(full), { recursive: true });
      fs.writeFileSync(full, content, 'utf8');
    };

    writeRel('client/web/public/page.html', `<a href="https://${GH_COM}/example/repo">Repo</a>\n`);
    writeRel('client/web/src/mod.mjs', `export const u = "https://${GH_COM}/example/mjs";\n`);
    writeRel('client/web/public/icon.svg', `<svg><a href="https://${GH_COM}/example/svg">x</a></svg>\n`);
    writeRel('server/docs-website/docs/page.mdx', `See https://${GH_COM}/example/mdx\n`);
    writeRel('server/docs-website/cfg.yml', `url: https://${GH_COM}/example/yml\n`);
    writeRel('server/src/ClientLauncher/View.cs', `const string U = "https://${GH_COM}/example/launcher";\n`);
    writeRel('client/web/src/clean.axaml', `<Application xmlns="https://${GH_COM}/avaloniaui" />\n`);
    execFileSync('git', ['add', '.'], { cwd: tmpDir });

    writeRel('server/docs-website/untracked.mdx', `https://${GH_COM}/example/untracked\n`);

    const files = collectSurfaceFiles(tmpDir);
    assert.equal(files.some((f) => f.relPath === 'server/docs-website/untracked.mdx'), false);
    const hits = findGitHubLinks(files);
    assert.equal(hits.length, 6);
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});
