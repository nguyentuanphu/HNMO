import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const createHostPath = path.resolve(__dirname, '../../../server/src/Web/AdminPanel/Pages/CreateHostAccount.razor');
const createHostScriptPath = path.resolve(__dirname, '../../../server/src/Web/AdminPanel/Scripts/createHostAccount.ts');

test('A4: AdminPanel create-host-account hides the form behind host verification and DB readiness', () => {
  assert.equal(fs.existsSync(path.resolve(__dirname, '../public/control.html')), false);
  assert.equal(fs.existsSync(path.resolve(__dirname, '../src/controlPage.ts')), false);

  const razor = fs.readFileSync(createHostPath, 'utf8');
  const script = fs.readFileSync(createHostScriptPath, 'utf8');

  assert.match(razor, /id="haForm"[^>]*class="d-none"/);
  assert.match(razor, /id="haRefusedBox"[^>]*class="[^"]*d-none/);
  assert.match(razor, /id="haWaitBox"/);
  assert.match(razor, /id="haDisclaimerBox"/);
  assert.match(script, /\/api\/host-setup\/browser-status/);
  assert.match(script, /\/api\/host-setup\/browser-first-account/);
  assert.match(script, /X-HNMO-Host-Request/);
  assert.match(script, /\/finish-setup/);
});
