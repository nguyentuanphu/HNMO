import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';

const root = path.resolve(import.meta.dirname, '..');
const accountHtml = fs.readFileSync(path.join(root, 'public/account.html'), 'utf8');
const accountPageTs = fs.readFileSync(path.join(root, 'src/accountPage.ts'), 'utf8');

test('gift section has no second inner language toggle and listens to hnmo:account-language', () => {
  assert.doesNotMatch(accountHtml, /data-gift-lang/);
  assert.match(accountHtml, /window\.addEventListener\('hnmo:account-language'/);
  assert.match(accountPageTs, /new CustomEvent\('hnmo:account-language',\s*\{\s*detail:\s*language\s*\}\)/);
});

test('account safety player text replaces CELL jargon with slot', () => {
  assert.doesNotMatch(accountHtml, /\/lockitem CELL|\/unlockitem CELL/);
  assert.match(accountHtml, /\/lockitem <slot>, \/unlockitem <slot> PIN\./);
});

test('escrow section stays filtered out of desktop and mobile menus when escrowShown is false', () => {
  assert.match(accountPageTs, /if \(id === 'escrow' && snapshot\?\.escrowShown === false\) return true;/);
  assert.match(accountPageTs, /function visibleAccountSections\(\)\s*\{\s*return accountSections\(\)\.filter\(s => !sectionIsHidden\(s\.id\)\);\s*\}/);
  assert.match(accountPageTs, /mobileNavigation\.update\(visibleSections,\s*active,\s*snapshot !== null\);/);
});
