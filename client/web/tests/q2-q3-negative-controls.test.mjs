import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import net from 'node:net';
import os from 'node:os';
import path from 'node:path';
import {
  assertIdleMemberSafe,
  assertNoNewServerErrorsInLogDir,
  assertNoServerErrorsInLog,
  assertPartyExpGain,
  assertPortClosed,
  assertQ2BothRealmsReady,
  assessIdleMemberSafety,
  captureLogWatermarks,
  findBestSoakHuntingSpot,
  isWalkableSafeZoneCell,
  isWithinPartyExpRange,
  readLogSliceSinceWatermark,
  sampleHostProcessStats,
} from './release/q2-q3-helpers.mjs';

test('Q2 negative controls: fails when S9 stays off or orphan listener remains open', async () => {
  assert.throws(() => assertQ2BothRealmsReady('ready', 'off'), /expected both S6\.3 and S9/i);
  assert.doesNotThrow(() => assertQ2BothRealmsReady('ready', 'ready'));

  // Positive control: closed port passes.
  await assertPortClosed('127.0.0.1', 59997);

  // Negative control: listening orphan socket fails.
  const server = net.createServer();
  await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
  const { port } = server.address();
  try {
    await assert.rejects(() => assertPortClosed('127.0.0.1', port), /Orphan listener/);
  } finally {
    await new Promise((resolve) => server.close(resolve));
  }
});

test('Q3 negative controls: missing host PID fails closed, zero EXP gain fails, and [Error] log line fails', () => {
  assert.throws(() => sampleHostProcessStats(undefined), /HNMO_HOST_PID is required/);
  assert.throws(() => sampleHostProcessStats(''), /HNMO_HOST_PID is required/);
  assert.throws(() => sampleHostProcessStats('0'), /HNMO_HOST_PID is required/);

  assert.throws(() => assertPartyExpGain(100, 100), /EXP gain > 0/);
  assert.doesNotThrow(() => assertPartyExpGain(100, 125));

  assert.throws(() => assertNoServerErrorsInLog('2026-12-14 [Information] ok\n2026-12-14 [Error] boom'), /server \[Error\]/);
  assert.doesNotThrow(() => assertNoServerErrorsInLog('2026-12-14 [Information] ok'));
});

test('Q3 log delta: unchanged log, UTF-8 byte offsets, truncation/rotation, and new log files are handled accurately', () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-q3-log-'));
  try {
    const logPath = path.join(dir, 'host.log');

    // 1. Equal-size unchanged log with pre-existing [Error] must produce empty delta (never re-read old content).
    fs.writeFileSync(logPath, '2026-12-17 [Error] old startup error\n', 'utf8');
    const watermarks = captureLogWatermarks(dir);
    assert.equal(readLogSliceSinceWatermark(logPath, watermarks.get('host.log')), '');
    assert.doesNotThrow(() => assertNoNewServerErrorsInLogDir(dir, watermarks));

    // 2. Multi-byte UTF-8 prefix where byte count > UTF-16 code unit length, followed by benign append.
    const utf8Prefix = `2026-12-17 [Error] ${'đ'.repeat(30)}\n`;
    fs.writeFileSync(logPath, utf8Prefix, 'utf8');
    const utf8Watermarks = captureLogWatermarks(dir);
    assert.ok(utf8Watermarks.get('host.log') > utf8Prefix.length);
    fs.appendFileSync(logPath, '2026-12-17 [Information] steady\n', 'utf8');
    assert.equal(readLogSliceSinceWatermark(logPath, utf8Watermarks.get('host.log')), '2026-12-17 [Information] steady\n');
    assert.doesNotThrow(() => assertNoNewServerErrorsInLogDir(dir, utf8Watermarks));

    // 3. Multi-byte UTF-8 prefix followed by a new [Error] right at the byte watermark must not be skipped.
    const cleanUtf8Prefix = `2026-12-17 [Information] ${'đ'.repeat(30)}\n`;
    fs.writeFileSync(logPath, cleanUtf8Prefix, 'utf8');
    const newErrWatermarks = captureLogWatermarks(dir);
    fs.appendFileSync(logPath, '2026-12-17 [Error] fresh soak failure\n', 'utf8');
    assert.equal(readLogSliceSinceWatermark(logPath, newErrWatermarks.get('host.log')), '2026-12-17 [Error] fresh soak failure\n');
    assert.throws(() => assertNoNewServerErrorsInLogDir(dir, newErrWatermarks), /fresh soak failure/);

    // 4. Truncated/rotated log smaller than watermark reads from byte 0.
    fs.writeFileSync(logPath, '2026-12-17 [Information] rotated ok\n', 'utf8');
    assert.equal(readLogSliceSinceWatermark(logPath, 500), '2026-12-17 [Information] rotated ok\n');
    fs.writeFileSync(logPath, '2026-12-17 [Error] post-rotate boom\n', 'utf8');
    assert.throws(() => assertNoNewServerErrorsInLogDir(dir, newErrWatermarks), /post-rotate boom/);

    // 5. Brand-new log file created during soak is checked from byte 0.
    fs.writeFileSync(logPath, cleanUtf8Prefix, 'utf8');
    const dirWatermarks = captureLogWatermarks(dir);
    fs.writeFileSync(path.join(dir, 'realm2.log'), '2026-12-17 [Error] s9 error\n', 'utf8');
    assert.throws(() => assertNoNewServerErrorsInLogDir(dir, dirWatermarks), /s9 error/);
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
});

test('Q3 party safety: idle member outside safe zone fails closed, safe-zone anchor stays within party EXP InfoRange', () => {
  // Vulnerable idle member outside safe zone (the 86790c770 soak defect) must be rejected.
  const vulnerable = {
    inSafeZone: false,
    dead: false,
    hp: 100,
    maxHp: 100,
    autoPlayActive: false,
    useHealPotion: false,
    potionThreshold: 0,
  };
  assert.equal(assessIdleMemberSafety(vulnerable).safe, false);
  assert.throws(() => assertIdleMemberSafe(vulnerable), /outside safe zone/i);

  // Dead member always fails even if respawned in safe zone.
  assert.throws(
    () => assertIdleMemberSafe({ ...vulnerable, inSafeZone: true, dead: true, hp: 0 }),
    /dead/i,
  );

  // Idle member inside safe zone and alive is safe.
  assert.doesNotThrow(() => assertIdleMemberSafe({ ...vulnerable, inSafeZone: true }));

  // Protected field fallback (active auto-play with healing potion & healthy HP) is safe.
  assert.doesNotThrow(() => assertIdleMemberSafe({
    inSafeZone: false,
    dead: false,
    hp: 90,
    maxHp: 100,
    autoPlayActive: true,
    useHealPotion: true,
    potionThreshold: 70,
  }));

  // Synthetic 256x256 Lorencia-like grid: safe zone x=130..172, y=89..166 (0x01),
  // with blocked wall (0x05 = SAFEZONE | NOMOVE) on y=125 and y=130, and open east gate y=126..129.
  const SIZE = 256;
  const flags = new Uint8Array(SIZE * SIZE);
  for (let y = 89; y <= 166; y++) {
    for (let x = 130; x <= 172; x++) {
      flags[y * SIZE + x] = 0x01;
    }
  }
  for (let x = 145; x <= 172; x++) {
    flags[125 * SIZE + x] = 0x05; // SAFEZONE | NOMOVE (must not be picked)
    flags[130 * SIZE + x] = 0x05;
  }
  // Classic 0.97d style bit 0x02 + SAFEZONE on (172, 128) is still walkable safe zone.
  flags[128 * SIZE + 172] = 0x03;

  assert.equal(isWalkableSafeZoneCell(flags, { x: 172, y: 125 }), false);
  assert.equal(isWalkableSafeZoneCell(flags, { x: 172, y: 127 }), true);
  assert.equal(isWalkableSafeZoneCell(flags, { x: 172, y: 128 }), true);
  assert.equal(isWalkableSafeZoneCell(flags, { x: 185, y: 125 }), false);

  const planWithMob = findBestSoakHuntingSpot({
    flags,
    monsterCells: [{ x: 181, y: 127 }, { x: 220, y: 200 }],
  });
  assert.equal(planWithMob.mode, 'safe-zone-anchor');
  assert.equal(isWalkableSafeZoneCell(flags, planWithMob.memberSafeCell), true);
  assert.equal(isWalkableSafeZoneCell(flags, planWithMob.hunterCell), false);
  assert.equal(isWithinPartyExpRange(planWithMob.hunterCell, planWithMob.memberSafeCell), true);

  // Even when no monsters are visible yet, gate anchor still keeps member in walkable safe zone within InfoRange.
  const planNoMobs = findBestSoakHuntingSpot({ flags, monsterCells: [] });
  assert.equal(planNoMobs.mode, 'safe-zone-anchor');
  assert.equal(isWalkableSafeZoneCell(flags, planNoMobs.memberSafeCell), true);
  assert.equal(isWithinPartyExpRange(planNoMobs.hunterCell, planNoMobs.memberSafeCell), true);
});
