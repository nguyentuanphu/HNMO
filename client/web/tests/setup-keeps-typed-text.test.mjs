import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..', '..');
const tsPath = path.join(repoRoot, 'server/src/Web/AdminPanel/Scripts/createHostAccount.ts');
const jsPath = path.join(repoRoot, 'server/src/Web/AdminPanel/wwwroot/js/createHostAccount.js');

for (const [label, filePath] of [['TS', tsPath], ['JS', jsPath]]) {
  test(`createHostAccount (${label}) saves and restores serverName, loginName, disclaimerChecked, and offlineOpen without passwords`, () => {
    const src = fs.readFileSync(filePath, 'utf8');
    assert.match(src, /sessionStorage\.setItem\(DRAFT_KEY/);
    assert.match(src, /sessionStorage\.getItem\(DRAFT_KEY\)/);
    assert.match(src, /sessionStorage\.removeItem\(DRAFT_KEY\)/);
    assert.match(src, /haServerName/);
    assert.match(src, /haName/);
    assert.match(src, /haDisclaimerCheck/);
    assert.match(src, /offlineOpen/);
    // Passwords must never be persisted into sessionStorage.
    const saveBlock = src.slice(src.indexOf('function saveDraft'), src.indexOf('function restoreDraft'));
    assert.doesNotMatch(saveBlock, /haPassword|haConfirm|password/i);
  });
}
