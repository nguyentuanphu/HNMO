import fs from 'node:fs';
import path from 'node:path';
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const candidates = [
  path.join(root, 'node_modules', 'typescript', 'bin', 'tsc'),
  path.resolve(root, '..', 'client', 'web', 'node_modules', 'typescript', 'bin', 'tsc'),
];
const tscBin = candidates.find((p) => fs.existsSync(p));
const args = process.argv.slice(2);

if (tscBin) {
  execFileSync(process.execPath, [tscBin, ...args], { cwd: root, stdio: 'inherit' });
} else {
  execFileSync('npx', ['tsc', ...args], { cwd: root, stdio: 'inherit', shell: process.platform === 'win32' });
}
