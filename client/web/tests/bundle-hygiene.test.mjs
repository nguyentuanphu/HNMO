import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const SRC_DIR = path.join(HERE, '..', 'src');

function collectTsFiles(dir, out = []) {
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) collectTsFiles(full, out);
    else if (entry.isFile() && /\.(ts|tsx|mts)$/.test(entry.name)) out.push(full);
  }
  return out;
}

const NODE_ONLY_IMPORT_RE = /(?:from\s+['"]|import\s*\(\s*['"]|require\s*\(\s*['"])(?:node:)?(?:fs|child_process|net|tls)(?:\/[^'"]*)?['"]/g;
const PROCESS_ENV_RE = /\bprocess\.env\b/;
const EVAL_RE = /\beval\s*\(|\bnew\s+Function\s*\(/;
const SLASH = String.fromCharCode(47);
const BSLASH = String.fromCharCode(92, 92);
const USR_DIR = 'Us' + 'ers';
const HOM_DIR = 'ho' + 'me';
const LOCAL_PATH_RE = new RegExp(
  [
    `${SLASH}${USR_DIR}${SLASH}[A-Za-z0-9._-]+`,
    `C:${BSLASH}${USR_DIR}${BSLASH}[A-Za-z0-9._-]+`,
    `${SLASH}${HOM_DIR}${SLASH}[A-Za-z0-9._-]+`,
  ].join('|'),
);
const PERSONAL_EMAIL_RE = /[A-Za-z0-9._%+-]+@(?:gmail|yahoo|icloud|hotmail|outlook)\.com\b/i;

function rel(file) {
  return path.relative(SRC_DIR, file).split(path.sep).join('/');
}

test('client/web/src contains zero Node-only imports or process.env secret reads', () => {
  const hits = [];
  for (const file of collectTsFiles(SRC_DIR)) {
    const text = fs.readFileSync(file, 'utf8');
    const lines = text.split(/\r?\n/);
    for (let i = 0; i < lines.length; i++) {
      const line = lines[i];
      if (line.trim().startsWith('//') || line.trim().startsWith('*')) continue;
      if (NODE_ONLY_IMPORT_RE.test(line)) hits.push(`${rel(file)}:${i + 1}: node import`);
      NODE_ONLY_IMPORT_RE.lastIndex = 0;
      if (PROCESS_ENV_RE.test(line)) hits.push(`${rel(file)}:${i + 1}: process.env`);
    }
  }
  assert.deepEqual(hits, [], `Server/Node leaks in browser src: ${hits.slice(0, 10).join(', ')}`);
});

const ALLOWED_DYNAMIC_CODE_FILES = new Set([
  'ui/rml.ts', // Pre-existing RmlUi data-binding expression evaluator (line 703).
]);

test('client/web/src contains zero eval(), new Function(), local machine paths, or personal emails', () => {
  const hits = [];
  for (const file of collectTsFiles(SRC_DIR)) {
    const relPath = rel(file);
    const text = fs.readFileSync(file, 'utf8');
    const lines = text.split(/\r?\n/);
    for (let i = 0; i < lines.length; i++) {
      const line = lines[i];
      if (line.trim().startsWith('//') || line.trim().startsWith('*')) continue;
      if (EVAL_RE.test(line) && !ALLOWED_DYNAMIC_CODE_FILES.has(relPath)) {
        hits.push(`${relPath}:${i + 1}: eval/Function`);
      }
      if (LOCAL_PATH_RE.test(line)) hits.push(`${relPath}:${i + 1}: local path`);
      if (PERSONAL_EMAIL_RE.test(line)) hits.push(`${relPath}:${i + 1}: personal email`);
    }
  }
  assert.deepEqual(hits, [], `Hygiene violations in client/web/src: ${hits.slice(0, 10).join(', ')}`);
});

test('client/web/src/ui has zero unexpected circular static imports', () => {
  const uiDir = path.join(SRC_DIR, 'ui');
  const uiFiles = collectTsFiles(uiDir);
  const fileSet = new Set(uiFiles);
  const graph = new Map();

  for (const file of uiFiles) {
    const text = fs.readFileSync(file, 'utf8');
    const deps = [];
    for (const match of text.matchAll(/^import\s+(?!type\s)[^'"]*from\s+['"](\.[^'"]+)['"]/gm)) {
      const raw = match[1].replace(/\.js$/, '.ts');
      const resolved = path.resolve(path.dirname(file), raw);
      if (fileSet.has(resolved)) deps.push(resolved);
    }
    graph.set(file, deps);
  }

  const state = new Map(); // 0=unvisited, 1=visiting, 2=done
  const cycles = [];

  function dfs(node, stack) {
    state.set(node, 1);
    stack.push(node);
    for (const dep of graph.get(node) ?? []) {
      const s = state.get(dep) ?? 0;
      if (s === 1) {
        const idx = stack.indexOf(dep);
        cycles.push(stack.slice(idx).concat(dep).map(rel).join(' -> '));
      } else if (s === 0) {
        dfs(dep, stack);
      }
    }
    stack.pop();
    state.set(node, 2);
  }

  for (const file of uiFiles) {
    if ((state.get(file) ?? 0) === 0) dfs(file, []);
  }

  assert.deepEqual(cycles, [], `Circular UI imports detected:\n${cycles.join('\n')}`);
});
