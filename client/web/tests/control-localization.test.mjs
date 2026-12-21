import assert from 'node:assert/strict';
import { existsSync, readFileSync } from 'node:fs';
import { test } from 'node:test';

const razor = readFileSync(new URL('../../../server/src/Web/AdminPanel/Pages/CreateHostAccount.razor', import.meta.url), 'utf8');
const script = readFileSync(new URL('../../../server/src/Web/AdminPanel/Scripts/createHostAccount.ts', import.meta.url), 'utf8');

test('create-host-account page exposes English and Vietnamese translations only and legacy /control UI is gone', () => {
  assert.equal(existsSync(new URL('../public/control.html', import.meta.url)), false);
  assert.equal(existsSync(new URL('../src/controlPage.ts', import.meta.url)), false);
  assert.match(razor, /\bid="langEn"/);
  assert.match(razor, /\bid="langVi"/);
  assert.doesNotMatch(razor, /\bid="lang(?:De|Zh)"/);

  const copyBlock = script.slice(script.indexOf('const COPY'), script.indexOf('interface HostClaimWindow'));
  const definedKeys = new Set([...copyBlock.matchAll(/^\s*([a-zA-Z0-9_]+):\s*\[/gm)].map(m => m[1]));
  const usedKeys = [...(razor + '\n' + script).matchAll(/(?:data-copy="|\btext\(')([\w]+)/g)].map(m => m[1]);
  for (const key of usedKeys) {
    assert.ok(definedKeys.has(key), `missing EN/VI copy key ${key}`);
  }
  assert.ok(copyBlock.includes('HNMO Developments only develops the HNMO software'));
  assert.ok(copyBlock.includes('HNMO Developments chỉ phát triển phần mềm HNMO'));
});
