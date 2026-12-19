import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const controlHtmlPath = path.resolve(__dirname, '../public/control.html');
const controlScriptPath = path.resolve(__dirname, '../public/js/controlPage.js');

test('K1: control.html hides every Control section by default until setup is done', () => {
  const html = fs.readFileSync(controlHtmlPath, 'utf8');
  const script = fs.readFileSync(controlScriptPath, 'utf8');

  const sections = [...html.matchAll(/<section[^>]*>/g)].map(([tag]) => tag);
  assert.ok(sections.length >= 9, `Expected >= 9 sections in control.html, found ${sections.length}`);
  for (const tag of sections) {
    if (/id="firstRunProgressCard"/.test(tag)) {
      assert.match(tag, /style="[^"]*display:\s*block/i);
      continue;
    }

    assert.ok(
      /style="[^"]*display:\s*none/i.test(tag),
      `Every section other than #firstRunProgressCard must default to display:none on first run: ${tag}`,
    );
  }

  assert.match(html, /<script type="module" src="\/js\/controlPage\.js"><\/script>/);
  assert.match(html, /id="clientUpdateCard"[^>]*control-main-card|control-main-card[^>]*id="clientUpdateCard"/);
  assert.match(html, /<section id="firstRunProgressCard" class="card" style="display:block">/);
  assert.match(html, /<section id="hostAccountCard" class="card" style="display:none">/);
  assert.match(html, /id="haDisclaimerBox"/);
  assert.match(script, /firstRunStarting:\s*\[\s*'Starting HNMO… \{percent\}%'\s*,\s*'Đang khởi động HNMO… \{percent\}%'/);
  assert.match(script, /if \(needsSetup && \(!d\.adminReachable \|\| !d\.databaseReady\)\)/);
  // Setup counts as done once the host account exists, also when only host-account-ready.json says so (admin panel down).
  assert.match(script, /const setupDone = Boolean\(d\.setupComplete \|\| d\.hostAccountReady \|\| \(d\.adminReachable && d\.databaseReady && !d\.needsFirstAccount\)\)/);
  assert.match(script, /setControlMainVisible\(false\)/);
});
