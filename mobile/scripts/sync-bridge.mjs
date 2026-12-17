import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const mobileRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const canonicalPath = path.resolve(mobileRoot, '..', 'client', 'web', 'src', 'mobileBridge.ts');
const mirrorPath = path.join(mobileRoot, 'src', 'mobileBridge.ts');
const checkOnly = process.argv.includes('--check');

if (!fs.existsSync(canonicalPath)) {
  if (checkOnly && fs.existsSync(mirrorPath)) {
    console.log('mobile/src/mobileBridge.ts OK (standalone mode)');
    process.exit(0);
  }
  console.error(`Missing canonical bridge at ${canonicalPath}`);
  process.exit(1);
}

const canonical = fs.readFileSync(canonicalPath, 'utf8');
const current = fs.existsSync(mirrorPath) ? fs.readFileSync(mirrorPath, 'utf8') : null;

if (checkOnly) {
  if (current !== canonical) {
    console.error('mobile/src/mobileBridge.ts is out of sync with client/web/src/mobileBridge.ts. Run: node scripts/sync-bridge.mjs');
    process.exit(1);
  }
  console.log('mobileBridge.ts is byte-identical across client/web and mobile.');
  process.exit(0);
}

if (current !== canonical) {
  fs.writeFileSync(mirrorPath, canonical, 'utf8');
  console.log('Synced mobile/src/mobileBridge.ts from client/web/src/mobileBridge.ts.');
}
