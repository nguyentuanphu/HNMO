import { build } from 'esbuild';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const entry = resolve(root, '../../server/src/Web/AdminPanel/Scripts/cashShopCatalog.ts');
const outfile = resolve(root, '../../server/src/Web/AdminPanel/wwwroot/js/cash-shop-catalog.js');

await build({
  entryPoints: [entry],
  outfile,
  bundle: true,
  format: 'esm',
  platform: 'browser',
  target: 'es2022',
  sourcemap: false,
  logLevel: 'info',
});
