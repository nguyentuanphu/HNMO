import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';
import {
  computeStaticFingerprint,
  minifyServerFolder,
  shouldMinifyServerJs,
  updateStaticAssetEndpoints,
} from '../tools/minify-server-js.ts';
import { assembleSeasonData, readSameList } from '../tools/build-s9-pack-from-repo.ts';

test('minify-server-js.ts filters vendor/min assets and updates endpoint metadata', async () => {
  assert.equal(shouldMinifyServerJs('js/app.js'), true);
  assert.equal(shouldMinifyServerJs('_content/HNMO.Web.Shared/site.js'), true);
  assert.equal(shouldMinifyServerJs('js/app.min.js'), false);
  assert.equal(shouldMinifyServerJs('js/Stats.js'), false);
  assert.equal(shouldMinifyServerJs('vendor/lib.js'), false);

  const fp = computeStaticFingerprint(Buffer.from('console.log(1);'));
  assert.equal(fp.length, 10);

  const manifest = {
    Endpoints: [
      {
        Route: 'js/app.oldfp12345.js',
        AssetFile: 'js/app.js',
        ResponseHeaders: [
          { Name: 'Content-Length', Value: '100' },
          { Name: 'ETag', Value: '"old"' },
          { Name: 'Last-Modified', Value: 'old' },
        ],
        EndpointProperties: [
          { Name: 'fingerprint', Value: 'oldfp12345' },
          { Name: 'integrity', Value: 'sha256-old' },
        ],
      },
    ],
  };

  const touched = updateStaticAssetEndpoints(manifest, new Map([
    ['js/app.js', {
      relPath: 'js/app.js',
      before: 100,
      after: 15,
      sha256Base64: 'NEWBASE64',
      fingerprint: fp,
      lastModified: 'Tue, 29 Dec 2026 10:00:00 GMT',
    }],
  ]));
  assert.equal(touched, 1);
  assert.equal(manifest.Endpoints[0].Route, `js/app.${fp}.js`);
  assert.equal(manifest.Endpoints[0].EndpointProperties[1].Value, 'sha256-NEWBASE64');

  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-min-ts-'));
  try {
    fs.mkdirSync(path.join(dir, 'wwwroot', 'js'), { recursive: true });
    fs.writeFileSync(path.join(dir, 'wwwroot', 'js', 'app.js'), 'const alpha = 1;  // comment\n');
    const result = await minifyServerFolder(dir, {
      transform: async () => ({ code: 'const a=1;' }),
    });
    assert.equal(result.minified.length, 1);
    assert.equal(fs.readFileSync(path.join(dir, 'wwwroot', 'js', 'app.js'), 'utf8'), 'const a=1;');
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
});

test('build-s9-pack-from-repo.ts reads same-list, copies case-insensitively, and rejects missing files', () => {
  assert.deepEqual(readSameList('# comment\n\nWorld1/a.att\r\n  Object1/b.bmd  \n'), [
    'World1/a.att',
    'Object1/b.bmd',
  ]);

  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-s9-ts-'));
  try {
    const base = path.join(root, 'base');
    const delta = path.join(root, 'delta');
    const full = path.join(root, 'full');
    fs.mkdirSync(path.join(base, 'world1'), { recursive: true });
    fs.mkdirSync(path.join(delta, 'world1'), { recursive: true });
    fs.writeFileSync(path.join(base, 'world1', 'a.att'), 'base-a');
    fs.writeFileSync(path.join(delta, 'world1', 'b.att'), 'delta-b');

    const res = assembleSeasonData({ base, delta, sameList: ['World1/A.ATT'], full });
    assert.deepEqual(res, { fromBase: 1, fromDelta: 1 });
    assert.equal(fs.readFileSync(path.join(full, 'World1', 'A.ATT'), 'utf8'), 'base-a');
    assert.equal(fs.readFileSync(path.join(full, 'world1', 'b.att'), 'utf8'), 'delta-b');

    assert.throws(
      () => assembleSeasonData({ base, delta, sameList: ['Missing/file.bmd'], full }),
      /not in the base game Data/,
    );
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
});
