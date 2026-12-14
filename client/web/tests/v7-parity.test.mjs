import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { validateParity } from '../tools/check-v7-parity.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(here, '..', '..', '..');

test('V7 parity manifest covers every web UI module cleanly', () => {
  const uiFiles = fs.readdirSync(path.join(repoRoot, 'client', 'web', 'src', 'ui')).filter(f => f.endsWith('.ts')).sort();
  const rmlFiles = fs.readdirSync(path.join(repoRoot, 'client', 'src', 'bin', 'Data', 'Interface', 'RmlUi')).filter(f => f.endsWith('.rml')).sort();
  const manifest = JSON.parse(fs.readFileSync(path.join(repoRoot, 'client', 'web', 'tools', 'v7-parity-manifest.json'), 'utf8'));
  assert.deepEqual(validateParity({ uiFiles, rmlFiles, manifest }), []);
});

test('V7 parity check rejects missing UI entry, web-only without reason, and missing desktop RML', () => {
  const errors = validateParity({
    uiFiles: ['newWindow.ts', 'pwa.ts', 'char.ts'],
    rmlFiles: ['existing.rml'],
    manifest: {
      windows: {
        'pwa.ts': { kind: 'web-only', reason: '' },
        'char.ts': { kind: 'desktop', desktopRml: 'does_not_exist.rml' },
      },
    },
  });
  assert.equal(errors.length, 3);
});
