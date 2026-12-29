import { test } from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { consolidateLicenses } from '../../client/web/tools/hnmo/consolidate-licenses.mjs';
import { analyzePackDuplicates } from './pack-dedup-audit.mjs';

test('PACK-DEDUP-110 consolidateLicenses merges 9+ loose license files into 1 THIRD-PARTY-LICENSES.txt preserving all copyright notices', (t) => {
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-lic-'));
  t.after(() => fs.rmSync(tmp, { recursive: true, force: true }));

  const licDir = path.join(tmp, 'licenses');
  const notices = [
    ['DejaVu/LICENSE.txt', 'Copyright (c) 2003 by Bitstream, Inc. All Rights Reserved.'],
    ['Liberation/LICENSE.txt', 'Copyright (c) 2012 Red Hat, Inc. SIL Open Font License 1.1'],
    ['NotoSerif/OFL.txt', 'Copyright 2015 The Noto Project Authors.'],
    ['BeVietnamPro/OFL.txt', 'Copyright 2019 The Be Vietnam Pro Project Authors.'],
    ['ThreeJS/LICENSE', 'Copyright © 2010-2026 three.js authors MIT License'],
    ['LibJpeg/LibJpeg.NET-LICENSE.txt', 'Copyright (C) 2008-2022, Bit Miracle BSD-3-Clause'],
    ['Inter/OFL.txt', 'Copyright 2020 The Inter Project Authors.'],
    ['JetBrainsMono/OFL.txt', 'Copyright 2020 The JetBrains Mono Project Authors.'],
    ['FontAwesome/LICENSE.txt', 'Font Awesome Free License CC BY 4.0 / MIT'],
  ];

  for (const [rel, text] of notices) {
    const dest = path.join(licDir, rel);
    fs.mkdirSync(path.dirname(dest), { recursive: true });
    fs.writeFileSync(dest, text + '\n', 'utf8');
  }

  const outFile = path.join(licDir, 'THIRD-PARTY-LICENSES.txt');
  const res1 = consolidateLicenses({ inDirs: [licDir], outFile, prune: false });
  assert.equal(res1.sourceCount, 9);
  assert.equal(res1.uniqueNoticeCount, 9);
  const firstContent = fs.readFileSync(outFile, 'utf8');
  for (const [, text] of notices) {
    assert.ok(firstContent.includes(text), `Missing copyright notice: ${text}`);
  }

  // Prune mode leaves exactly 1 file (THIRD-PARTY-LICENSES.txt) and stays byte-identical
  const res2 = consolidateLicenses({ inDirs: [licDir], outFile, prune: true });
  assert.equal(res2.prunedCount, 9);
  assert.deepEqual(fs.readdirSync(licDir), ['THIRD-PARTY-LICENSES.txt']);
  assert.equal(fs.readFileSync(outFile, 'utf8'), firstContent);
});

test('PACK-DEDUP-110 analyzePackDuplicates deterministically detects byte-identical DLLs, fonts, and assets across server & client', (t) => {
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-dedup-'));
  t.after(() => fs.rmSync(tmp, { recursive: true, force: true }));

  const serverDir = path.join(tmp, 'server');
  const clientDir = path.join(tmp, 'client');
  fs.mkdirSync(path.join(serverDir, 'fonts'), { recursive: true });
  fs.mkdirSync(path.join(clientDir, 'fonts'), { recursive: true });

  const dllBytes = Buffer.alloc(1024 * 1024, 0x41); // 1 MB DLL
  const fontBytes = Buffer.alloc(512 * 1024, 0x42); // 0.5 MB font
  const uniqueBytes = Buffer.alloc(256 * 1024, 0x43); // 0.25 MB unique

  fs.writeFileSync(path.join(serverDir, 'System.Private.CoreLib.dll'), dllBytes);
  fs.writeFileSync(path.join(clientDir, 'System.Private.CoreLib.dll'), dllBytes);
  fs.writeFileSync(path.join(serverDir, 'fonts', 'NotoSerif.ttf'), fontBytes);
  fs.writeFileSync(path.join(clientDir, 'fonts', 'NotoSerif.ttf'), fontBytes);
  fs.writeFileSync(path.join(serverDir, 'unique.bin'), uniqueBytes);

  const run1 = analyzePackDuplicates([
    { label: 'server', dir: serverDir },
    { label: 'client', dir: clientDir },
  ]);
  const run2 = analyzePackDuplicates([
    { label: 'client', dir: clientDir },
    { label: 'server', dir: serverDir },
  ]);

  assert.deepEqual(run1, run2);
  assert.equal(run1.scannedFiles, 5);
  assert.equal(run1.uniqueFiles, 3);
  assert.equal(run1.duplicateFileCopies, 2);
  assert.equal(run1.reclaimableBytes, 1024 * 1024 + 512 * 1024);
  assert.equal(run1.reclaimableMB, 1.5);
  assert.equal(run1.categoryReclaimableMB['dotnet-runtime'], 1);
  assert.equal(run1.categoryReclaimableMB['assets-fonts'], 0.5);
});
