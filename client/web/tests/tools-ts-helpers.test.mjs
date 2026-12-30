import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';
import { checkText, validateBuffsFile } from '../tools/check-buffs-vi.ts';
import { pruneEndpoints, pruneServerFolder } from '../tools/prune-static-endpoints.ts';
import { validateParity } from '../tools/check-v7-parity.ts';

test('check-buffs-vi.ts validates placeholders and numbers strictly', () => {
  assert.doesNotThrow(() => checkText('Increases damage by {0}% (30s)', 'Tăng sát thương {0}% (30s)', 'ok'));
  assert.throws(() => checkText('Attack +{0}', 'Tấn công', 'missing placeholder'), /placeholders changed/);
  assert.throws(() => checkText('Speed +10%', 'Tốc độ +20%', 'wrong number'), /numbers or percentages changed/);

  const summary = validateBuffsFile({
    buffs: [
      { number: 1, displayName: { en: 'Aura', vi: 'Hào quang' }, description: { vi: 'Hào quang chiến đấu' } },
    ],
  });
  assert.deepEqual(summary, { count: 1, nameOnlyDescriptions: 1 });
});

test('prune-static-endpoints.ts drops missing asset routes and updates folder manifests', () => {
  const manifest = {
    Endpoints: [
      { Route: 'app.css', AssetFile: 'app.css' },
      { Route: 'app.css.gz', AssetFile: 'app.css.gz' },
    ],
  };
  const result = pruneEndpoints(manifest, (file) => file === 'app.css');
  assert.deepEqual(result, { kept: 1, removed: 1 });
  assert.equal(manifest.Endpoints.length, 1);

  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-prune-ts-'));
  try {
    fs.mkdirSync(path.join(dir, 'wwwroot'), { recursive: true });
    fs.writeFileSync(path.join(dir, 'wwwroot', 'keep.js'), 'ok');
    fs.writeFileSync(
      path.join(dir, 'HNMO.staticwebassets.endpoints.json'),
      JSON.stringify({
        Endpoints: [
          { Route: 'keep.js', AssetFile: 'keep.js' },
          { Route: 'gone.js.br', AssetFile: 'gone.js.br' },
        ],
      }),
    );
    const lines = pruneServerFolder(dir);
    assert.deepEqual(lines, ['HNMO.staticwebassets.endpoints.json: 1 routes kept, 1 without a file removed']);
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
});

test('check-v7-parity.ts validates entries and strict mode', () => {
  const okErrors = validateParity({
    uiFiles: ['a.ts', 'b.ts', 'c.ts'],
    rmlFiles: ['a.rml'],
    manifest: {
      windows: {
        'a.ts': { kind: 'desktop', desktopRml: 'a.rml' },
        'b.ts': { kind: 'web-only', reason: 'browser helper' },
        'c.ts': { kind: 'planned', group: 2, targetRml: 'c.rml' },
      },
    },
  });
  assert.deepEqual(okErrors, []);

  const strictErrors = validateParity({
    uiFiles: ['c.ts'],
    rmlFiles: [],
    manifest: { windows: { 'c.ts': { kind: 'planned', group: 2, targetRml: 'c.rml' } } },
    strict: true,
  });
  assert.equal(strictErrors.length, 1);
  assert.match(strictErrors[0], /--strict/);
});
