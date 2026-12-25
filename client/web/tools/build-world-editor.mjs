import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { dirname, posix, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const entry = resolve(root, 'src/worldEditor.ts');
const defaultOutfile = resolve(root, '../../server/src/Web/AdminPanel/wwwroot/js/world-editor.js');

const WORKSPACE_DIR = ['Work', 'Space'].join('');

const LEAKY_PATH_CHECKS = [
  /(?:^|[\\/])\.\.(?:[\\/]|$)/,
  /(?<![\p{L}\p{N}_:\\.%])[A-Za-z]:(?:\\\\|\\|\/)/u,
  new RegExp(`/(?:${['Us', 'ers'].join('')}|${['ho', 'me'].join('')})/[A-Za-z0-9._-]+`),
  new RegExp(`(?:^|[\\\\/])(?:${WORKSPACE_DIR}|(?:HNMO|hnmo)-[A-Za-z0-9_.-]+)(?:[\\\\/]|$)`),
];

const MODULE_BANNER_PATH_RE = new RegExp(
  `^// ((?:(?:\\.\\.[\\\\/])+|[A-Za-z]:[\\\\/]|/(?:${['Us', 'ers'].join('')}|${['ho', 'me'].join('')})/|(?:(?:HNMO|hnmo)-[^\\s/\\\\]+[\\\\/])+|${WORKSPACE_DIR}[\\\\/]|client[\\\\/]web[\\\\/]|node_modules[\\\\/]|src[\\\\/])[^\\r\\n]*?\\.(?:[cm]?[jt]sx?|json))$`,
  'i',
);

/**
 * Normalizes a bundled source path so generated JS banners and source maps
 * never retain ancestor traversal (`../`), drive letters, home dirs, or worktree folders.
 */
export function normalizeBundleSourcePath(rawPath) {
  let normalized = String(rawPath).replace(/\\/g, '/').trim();
  if (!normalized) {
    return normalized;
  }

  // Strip Windows drive letters and Unix user home directories first.
  normalized = normalized.replace(/^[A-Za-z]:\//, '').replace(/^\/(?:Users|home)\/[^/]+\//, '');

  const webRootMatch = normalized.match(/(?:^|\/)client\/web\/(.+)$/i);
  if (webRootMatch) {
    normalized = webRootMatch[1];
  } else {
    normalized = normalized.replace(/^\/+/, '').replace(/^(?:\.\.\/)+/, '');
    // Strip leading workstation/worktree directory segments if present without client/web/.
    const worktreeSegmentRe = new RegExp(`^(?:${WORKSPACE_DIR}|(?:HNMO|hnmo)-[A-Za-z0-9_.-]+)/`, 'i');
    let prev;
    do {
      prev = normalized;
      normalized = normalized.replace(worktreeSegmentRe, '');
    } while (normalized !== prev);
  }

  normalized = posix.normalize(normalized).replace(/^\/+/, '');
  while (normalized.startsWith('../')) {
    normalized = normalized.slice(3);
  }
  return normalized === '.' ? '' : normalized;
}

/**
 * Rewrites esbuild module banner comments (`// <path>`) in the world-editor bundle
 * through `normalizeBundleSourcePath`.
 */
export function sanitizeWorldEditorBundle(jsText, inputPaths = []) {
  const knownInputs = new Set(inputPaths.map((p) => p.replace(/\\/g, '/')));
  const lines = jsText.replace(/\r\n/g, '\n').split('\n');
  for (let i = 0; i < lines.length; i++) {
    const line = lines[i];
    if (!line.startsWith('// ') || line.startsWith('//# ')) {
      continue;
    }
    const candidate = line.slice(3).trim();
    const candidateSlash = candidate.replace(/\\/g, '/');
    if (knownInputs.has(candidateSlash) || MODULE_BANNER_PATH_RE.test(line)) {
      lines[i] = `// ${normalizeBundleSourcePath(candidate)}`;
    }
  }
  return lines.join('\n');
}

/**
 * Rewrites `sources` in the world-editor source map through `normalizeBundleSourcePath`
 * and drops any `sourceRoot` so no traversal or worktree paths remain.
 */
export function sanitizeWorldEditorSourceMap(mapText) {
  const parsed = JSON.parse(mapText);
  if ('sourceRoot' in parsed) {
    delete parsed.sourceRoot;
  }
  if (Array.isArray(parsed.sources)) {
    parsed.sources = parsed.sources.map((src) => normalizeBundleSourcePath(src));
  }
  return `${JSON.stringify(parsed)}\n`;
}

function fingerprintValue(value) {
  const hex = createHash('sha256')
    .update(`hnmo-hygiene-v1:${String(value ?? '')}`, 'utf8')
    .digest('hex')
    .slice(0, 12);
  return `sha256:${hex}`;
}

/**
 * Verifies that sanitized JS banner comments, optional source map entries, and default output
 * contain no ancestor traversal, local filesystem paths, worktree folder names, or stale map links.
 */
export function assertCleanWorldEditorOutputs(jsText, mapText = null) {
  const lines = jsText.replace(/\r\n/g, '\n').split('\n');
  for (let i = 0; i < lines.length; i++) {
    const line = lines[i];
    if (!line.startsWith('// ') || line.startsWith('//# ')) {
      continue;
    }
    const commentBody = line.slice(3);
    if (LEAKY_PATH_CHECKS.some((re) => re.test(commentBody))) {
      throw new Error(`Sanitized world-editor.js banner at line ${i + 1} still leaks path info (${fingerprintValue(line)})`);
    }
  }

  if (mapText === null || mapText === undefined) {
    if (/^[ \t]*\/\/# sourceMappingURL=/m.test(jsText)) {
      throw new Error('world-editor.js must not emit sourceMappingURL when sourcemap is disabled');
    }
    return;
  }

  const parsedMap = JSON.parse(mapText);
  if (parsedMap.sourceRoot) {
    throw new Error(`Sanitized world-editor.js.map must not set sourceRoot (${fingerprintValue(parsedMap.sourceRoot)})`);
  }
  for (const [idx, src] of (parsedMap.sources ?? []).entries()) {
    if (LEAKY_PATH_CHECKS.some((re) => re.test(src))) {
      throw new Error(`Sanitized world-editor.js.map source entry ${idx} still leaks path info (${fingerprintValue(src)})`);
    }
  }
}

export async function renderWorldEditorBundle(outfile = defaultOutfile, options = {}) {
  const sourcemap = Boolean(options.sourcemap);
  const minify = options.minify ?? true;
  const { build } = await import('esbuild');
  const result = await build({
    entryPoints: [entry],
    outfile,
    absWorkingDir: root,
    preserveSymlinks: true,
    bundle: true,
    format: 'esm',
    platform: 'browser',
    target: 'es2022',
    minify,
    sourcemap,
    metafile: true,
    write: false,
    logLevel: options.logLevel ?? 'info',
  });

  const jsFile = result.outputFiles.find((f) => f.path.endsWith('.js'));
  const mapFile = result.outputFiles.find((f) => f.path.endsWith('.js.map'));
  if (!jsFile) {
    throw new Error('esbuild did not produce world-editor.js');
  }
  if (sourcemap && !mapFile) {
    throw new Error('esbuild did not produce world-editor.js.map');
  }

  const inputKeys = Object.keys(result.metafile?.inputs ?? {});
  let sanitizedJs = sanitizeWorldEditorBundle(jsFile.text, inputKeys).replace(/[ \t]+$/gm, '');
  if (!sourcemap) {
    sanitizedJs = sanitizedJs.replace(/\r?\n?\/\/# sourceMappingURL=[^\r\n]*/g, '');
  }
  const sanitizedMap = sourcemap ? sanitizeWorldEditorSourceMap(mapFile.text) : null;
  assertCleanWorldEditorOutputs(sanitizedJs, sanitizedMap);

  return { sanitizedJs, sanitizedMap };
}

export async function buildWorldEditor(outfile = defaultOutfile, options = {}) {
  const sourcemap = Boolean(options.sourcemap);
  const { sanitizedJs, sanitizedMap } = await renderWorldEditorBundle(outfile, options);

  mkdirSync(dirname(outfile), { recursive: true });
  writeFileSync(outfile, sanitizedJs, 'utf8');
  if (sourcemap && sanitizedMap !== null) {
    writeFileSync(`${outfile}.map`, sanitizedMap, 'utf8');
  } else {
    rmSync(`${outfile}.map`, { force: true });
  }
}

/**
 * Verifies offline (without CI) that the committed `world-editor.js` matches its TypeScript source build
 * and has no stale companion `.map` file on disk.
 */
export async function checkWorldEditorMatchesSource(outfile = defaultOutfile, options = {}) {
  if (!existsSync(outfile)) {
    return { ok: false, reason: `Missing built bundle: ${outfile}` };
  }
  if (existsSync(`${outfile}.map`)) {
    return { ok: false, reason: `Unexpected source map on disk: ${outfile}.map` };
  }

  const { sanitizedJs } = await renderWorldEditorBundle(outfile, {
    sourcemap: false,
    minify: true,
    logLevel: 'silent',
    ...options,
  });
  const committedNormalized = readFileSync(outfile, 'utf8').replace(/\r\n/g, '\n');
  const expectedNormalized = sanitizedJs.replace(/\r\n/g, '\n');
  if (committedNormalized !== expectedNormalized) {
    return {
      ok: false,
      reason: `world-editor.js differs from source build (${fingerprintValue(committedNormalized)} != ${fingerprintValue(expectedNormalized)})`,
    };
  }
  return { ok: true, fingerprint: fingerprintValue(expectedNormalized) };
}

const invokedPath = process.argv[1] ? pathToFileURL(resolve(process.argv[1])).href : '';
if (import.meta.url === invokedPath) {
  const sourcemap = process.argv.includes('--sourcemap');
  if (process.argv.includes('--check')) {
    const check = await checkWorldEditorMatchesSource(defaultOutfile);
    if (!check.ok) {
      console.error(`FAIL world-editor.js check: ${check.reason}. Run 'npm run build' in client/web.`);
      process.exitCode = 1;
    } else {
      console.log(`PASS world-editor.js matches source build (${check.fingerprint}).`);
    }
  } else {
    await buildWorldEditor(defaultOutfile, { sourcemap });
  }
}
