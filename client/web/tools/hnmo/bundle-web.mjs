// Bundle the scripts referenced by the packaged HTML (including inline imports) and minify root service workers.
import { mkdtemp, readdir, readFile, rename, rm, writeFile } from 'node:fs/promises';
import { join, resolve } from 'node:path';
import { pathToFileURL } from 'node:url';
import { build, transform } from 'esbuild';

/**
 * Returns true when a top-level filename under <c>wwwroot</c> is an HNMO service worker script.
 */
export function isRootServiceWorker(fileName) {
  return /^sw-[^/\\]+\.js$/i.test(fileName);
}

/**
 * Bundles HTML-referenced `/js/*.js` modules and minifies top-level `sw-*.js` workers in <c>rootArgument</c>.
 */
export async function bundleWebRoot(rootArgument) {
  if (!rootArgument) throw new Error('Pass the packaged web root.');
  const root = resolve(rootArgument);
  const source = join(root, 'js');
  const scriptPath = /(["'])\/js\/([\w./-]+\.js)\1/g;
  const pages = new Map();
  const modules = new Set();
  const serviceWorkers = [];

  for (const entry of await readdir(root, { withFileTypes: true })) {
    if (!entry.isFile()) continue;
    if (entry.name.endsWith('.html')) {
      const page = join(root, entry.name);
      const html = await readFile(page, 'utf8');
      pages.set(page, html);
      for (const [, , script] of html.matchAll(scriptPath)) modules.add(script);
    } else if (isRootServiceWorker(entry.name)) {
      serviceWorkers.push(join(root, entry.name));
    }
  }

  for (const swPath of serviceWorkers) {
    const swSource = await readFile(swPath, 'utf8');
    const result = await transform(swSource, {
      minify: true,
      target: 'es2022',
      sourcemap: false,
      legalComments: 'none',
    });
    const cleaned = result.code.replace(/\r?\n?\/\/# sourceMappingURL=[^\r\n]*/g, '');
    await writeFile(swPath, cleaned, 'utf8');
  }

  const preserveGameNames = process.env.HNMO_KEEP_JS_NAMES === '1' && modules.delete('main.js');
  if (modules.size === 0 && !preserveGameNames) {
    return;
  }

  const output = await mkdtemp(join(root, '.hnmo-bundles-'));
  const bundle = {
    outdir: output,
    outbase: source,
    entryNames: '[dir]/[name].min',
    bundle: true,
    format: 'esm',
    external: ['three'],
    logLevel: 'warning',
  };
  try {
    if (preserveGameNames) {
      await build({
        ...bundle,
        entryPoints: [join(source, 'main.js')],
        minifyWhitespace: true,
        minifySyntax: true,
      });
    }
    if (modules.size > 0) {
      await build({
        ...bundle,
        entryPoints: [...modules].map((script) => join(source, script)),
        splitting: true,
        minify: true,
      });
    }
    for (const [page, html] of pages) {
      const bundled = html.replace(scriptPath, (_, quote, script) =>
        `${quote}/js/${script.replace(/\.js$/, '.min.js')}${quote}`);
      await writeFile(page, bundled);
    }
    await rm(source, { recursive: true });
    await rename(output, source);
  } finally {
    await rm(output, { recursive: true, force: true });
  }
}

const invokedPath = process.argv[1] ? pathToFileURL(resolve(process.argv[1])).href : '';
if (import.meta.url === invokedPath) {
  const [rootArgument] = process.argv.slice(2);
  await bundleWebRoot(rootArgument);
}
