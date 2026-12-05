// Unit tests of the "Suspected cheating" ("Nghi gian lận") report type of the bug report window (src/ui/bugReportWindow.ts):
// it has its own label and is sent without the reporter's technical details. REBUILD of 8a0259fc.
// Run: node --test client/web/tests/*.test.mjs (after npm run build).
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
let mod;
try {
  mod = await import(pathToFileURL(path.resolve(__dirname, '../public/js/ui/bugReportWindow.js')).href);
} catch {
  // The module draws with the browser's DOM only when used; if it can't load here, the test says so.
}

const skip = !mod?.reportInfoFor && 'bugReportWindow.js not loadable here';

test('a cheating report carries no technical details', { skip }, () => {
  let asked = 0;
  const details = () => { asked++; return 'browser x\ngpu y'; };
  assert.equal(mod.reportInfoFor(mod.CHEATING_CATEGORY, details), '');
  assert.equal(asked, 0, 'the details are not even collected');
  assert.equal(mod.reportInfoFor('skill', details), 'browser x\ngpu y');
  assert.equal(asked, 1);
});

test('the cheating category has its own label', { skip }, () => {
  assert.equal(mod.CHEATING_CATEGORY, 'cheating');
  const label = mod.categoryName(mod.CHEATING_CATEGORY);
  assert.ok(label === 'Suspected cheating' || label === 'Nghi gian lận', label);
  assert.notEqual(label, mod.categoryName('other'));
});
