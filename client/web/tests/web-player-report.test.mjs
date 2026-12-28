// Unit tests for tools/local-checks/web-player.mjs CLI parsing, repeatability, sanitization, and #1295 report shape.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {
  SELECTORS,
  buildHubReport,
  buildReport,
  createRng,
  parseArgs,
  resolveClasses,
  sanitizeMessage,
  shuffleWithRng,
  writeReportFiles,
} from '../../../tools/local-checks/web-player.mjs';

test('parseArgs parses realm, class, minutes, seed, url, out, and headed flags', () => {
  const opts = parseArgs(['--realm', 's9', '--class', 'all', '--minutes', '15', '--seed', '42', '--url', 'http://127.0.0.1:8081/', '--headed']);
  assert.equal(opts.realm, 's9');
  assert.equal(opts.classArg, 'all');
  assert.equal(opts.minutes, 15);
  assert.equal(opts.seed, 42);
  assert.equal(opts.url, 'http://127.0.0.1:8081');
  assert.equal(opts.headed, true);
  assert.throws(() => parseArgs(['--realm', 'invalid']));
});

test('resolveClasses returns 4 classes for classic and 7 for s6/s9/arena', () => {
  assert.equal(resolveClasses('classic', 'all').length, 4);
  assert.equal(resolveClasses('s6', 'all').length, 7);
  assert.deepEqual(resolveClasses('s9', 'dk').map((c) => c.name), ['DarkKnight']);
  assert.throws(() => resolveClasses('classic', 'dl'));
});

test('createRng and shuffleWithRng are deterministic for a fixed seed', () => {
  const items = ['warp-walk', 'fight-level', 'shop-drop-vault', 'mix', 'quest', 'guild'];
  const orderA = shuffleWithRng(items, createRng(777));
  const orderB = shuffleWithRng(items, createRng(777));
  assert.deepEqual(orderA, orderB);
});

test('sanitizeMessage redacts URLs, IPs, secrets, player names, and caps length at 200', () => {
  const msg = sanitizeMessage('Player TestChar hit http://127.0.0.1:8081/secret?token=abc on 192.168.1.5:7000', ['TestChar']);
  assert.equal(msg.includes('TestChar'), false);
  assert.equal(msg.includes('127.0.0.1'), false);
  assert.equal(msg.includes('192.168.1.5'), false);
  assert.equal(msg.includes('http://'), false);
  const long = sanitizeMessage('x'.repeat(300));
  assert.equal(long.length, 200);
});

test('buildReport and writeReportFiles emit #1295-compatible JSON and EN/VI summary.txt', () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-web-player-'));
  try {
    const report = buildReport({
      runId: 'web-s6-20261228T030000Z-seed42',
      realm: 's6',
      characterClass: 'DarkKnight',
      levelReached: 150,
      durationSeconds: 120,
      endedAtUtc: '2026-12-28T03:02:00Z',
      seed: 42,
      findings: [
        {
          message: 'step:mix: item missing after http://10.0.0.1/fail',
          count: 1,
          firstAt: '2026-12-28T03:01:00Z',
          lastAt: '2026-12-28T03:01:00Z',
          screenshot: 'screenshots/fault-001-mix.png',
          consoleErrors: ['TypeError: failed'],
        },
      ],
      classes: [{
        className: 'DarkKnight',
        levelReached: 150,
        passed: 8,
        failed: 1,
        skipped: 1,
        steps: [
          ...Array(8).fill({ step: 'x', status: 'passed' }),
          { step: 'mix', status: 'failed', reason: 'item missing' },
          { step: 'guild', status: 'skipped', reason: 'Level < 150' },
        ],
      }],
    });

    const { jsonPath, txtPath } = writeReportFiles(dir, report);
    const parsed = JSON.parse(fs.readFileSync(jsonPath, 'utf8'));
    assert.equal(parsed.runId, 'web-s6-20261228T030000Z-seed42');
    assert.ok(parsed.version);
    assert.ok(parsed.commit);
    assert.equal(parsed.season, 's6');
    assert.equal(parsed.mode, 'web-player');
    assert.equal(parsed.levelReached, 150);
    assert.equal(parsed.findings.length, 1);
    assert.equal(parsed.findings[0].message.includes('http://'), false);
    assert.match(parsed.summary.en, /1 skipped/);
    assert.match(parsed.summary.vi, /bỏ qua 1/);

    const hub = buildHubReport(parsed);
    assert.equal('screenshot' in hub.findings[0], false);
    assert.equal('consoleErrors' in hub.findings[0], false);
    assert.equal('classes' in hub, false);

    const txt = fs.readFileSync(txtPath, 'utf8');
    assert.match(txt, /\[EN\]/);
    assert.match(txt, /\[VI\]/);
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
});

test('all SELECTORS used by web-player exist in each window RML across all 4 season themes', () => {
  const rmlRoot = path.resolve(path.dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')), '../../../client/src/bin/Data/Interface/RmlUi');
  const themes = ['classic', 'legacy', 'modern', 's9'];

  for (const [docName, sels] of Object.entries(SELECTORS)) {
    for (const theme of themes) {
      const themedPath = path.join(rmlRoot, 'themes', theme, `${docName}.rml`);
      const legacyPath = path.join(rmlRoot, 'themes', 'legacy', `${docName}.rml`);
      const basePath = path.join(rmlRoot, `${docName}.rml`);
      const rmlPath = fs.existsSync(themedPath) ? themedPath : fs.existsSync(legacyPath) ? legacyPath : basePath;
      assert.ok(fs.existsSync(rmlPath), `Missing RML for ${docName} (theme ${theme})`);
      const rml = fs.readFileSync(rmlPath, 'utf8');

      for (const [key, sel] of Object.entries(sels)) {
        if (sel.startsWith('#')) {
          assert.ok(rml.includes(`id="${sel.slice(1)}"`), `Missing ${sel} (${key}) in ${docName}.rml [${theme}]`);
        } else if (sel.startsWith('[data-event-click')) {
          const m = sel.match(/="([^"]+)"/);
          assert.ok(m && rml.includes(`data-event-click="${m[1]}`), `Missing ${sel} (${key}) in ${docName}.rml [${theme}]`);
        } else {
          for (const cls of sel.split(/\s+/).filter((s) => s.startsWith('.'))) {
            assert.ok(rml.includes(cls.slice(1)), `Missing class ${cls} (${key}) in ${docName}.rml [${theme}]`);
          }
        }
      }
    }
  }
});
