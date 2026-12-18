import { execSync } from 'node:child_process';
import fs from 'node:fs';
import net from 'node:net';
import path from 'node:path';

export const TERRAIN_SIZE = 256;
export const TERRAIN_FLAG_SAFEZONE = 0x01;
export const TERRAIN_FLAG_NOMOVE = 0x04;
export const TERRAIN_FLAG_NOGROUND = 0x08;
export const DEFAULT_PARTY_INFO_RANGE = 12;
export const DEFAULT_BUCKET_SIZE = 8;

/** Fail-closed host process sampler: requires a valid host PID and never falls back to the test process. */
export function sampleHostProcessStats(hostPid) {
  const pid = Number(hostPid);
  if (!hostPid || !Number.isInteger(pid) || pid <= 0) {
    throw new Error('HNMO_HOST_PID is required to measure the host process CPU/RAM (refusing to fall back to test process).');
  }

  if (process.platform === 'win32') {
    const raw = execSync(
      `powershell -NoProfile -Command "$p = Get-Process -Id ${pid} -ErrorAction Stop; Write-Output ($p.CPU.ToString([System.Globalization.CultureInfo]::InvariantCulture) + ' ' + [math]::Round($p.WorkingSet64 / 1MB, 1))"`,
      { encoding: 'utf8' },
    ).trim();
    const [cpuStr, ramStr] = raw.split(/\s+/);
    const cpuSeconds = Number(cpuStr);
    const ramMb = Number(ramStr);
    if (!Number.isFinite(cpuSeconds) || !Number.isFinite(ramMb) || ramMb <= 0) {
      throw new Error(`Invalid Windows host process sample for PID ${pid}: "${raw}"`);
    }
    return { cpuSeconds, ramMb };
  }

  const raw = execSync(`ps -p ${pid} -o cputimes=,rss=`, { encoding: 'utf8' }).trim();
  const [cpuStr, rssKbStr] = raw.split(/\s+/);
  const cpuSeconds = Number(cpuStr);
  const ramMb = Math.round(((Number(rssKbStr) || 0) / 1024) * 10) / 10;
  if (!Number.isFinite(cpuSeconds) || !Number.isFinite(ramMb) || ramMb <= 0) {
    throw new Error(`Invalid POSIX host process sample for PID ${pid}: "${raw}"`);
  }
  return { cpuSeconds, ramMb };
}

/** Asserts that both S6.3 and S9 reached 'ready' state after enabling S9 and restarting. */
export function assertQ2BothRealmsReady(s6State, s9State) {
  if (s6State !== 'ready' || s9State !== 'ready') {
    throw new Error(`Expected both S6.3 and S9 to be ready after S9 enable + restart, got s6=${s6State}, s9=${s9State}`);
  }
}

/** Asserts that no orphan listener remains open on a disabled realm port. */
export async function assertPortClosed(host, port) {
  const open = await new Promise((resolve) => {
    const socket = net.createConnection({ host, port });
    const done = (isOpen) => {
      socket.destroy();
      resolve(isOpen);
    };
    socket.setTimeout(500);
    socket.once('connect', () => done(true));
    socket.once('timeout', () => done(false));
    socket.once('error', () => done(false));
  });
  if (open) {
    throw new Error(`Orphan listener still accepting connections on ${host}:${port} after S9 was turned off.`);
  }
}

/** Asserts that party EXP increased strictly (> 0) for a party member. */
export function assertPartyExpGain(expBefore, expAfter) {
  if (!(expAfter > expBefore)) {
    throw new Error(`Expected party EXP gain > 0, got before=${expBefore}, after=${expAfter}`);
  }
}

/** Asserts zero [Error] lines in log text from the soak window. */
export function assertNoServerErrorsInLog(logText) {
  const errors = logText
    .split(/\r?\n/)
    .filter((line) => line.includes('[Error]'));
  if (errors.length > 0) {
    throw new Error(`Found ${errors.length} server [Error] line(s), first: ${errors[0]}`);
  }
}

/** Captures initial byte-size watermarks for all .log files in a directory before a soak starts. */
export function captureLogWatermarks(logDir) {
  const watermarks = new Map();
  for (const file of fs.readdirSync(logDir).filter((name) => name.endsWith('.log')).sort()) {
    watermarks.set(file, fs.statSync(path.join(logDir, file)).size);
  }
  return watermarks;
}

/**
 * Reads only the UTF-8 log delta appended after prevByteSize (byte offset, not UTF-16 string length).
 * Returns '' when no new bytes were written, and reads from byte 0 if the log was truncated/rotated.
 */
export function readLogSliceSinceWatermark(filePath, prevByteSize = 0) {
  const prev = Number.isFinite(prevByteSize) && prevByteSize > 0 ? Math.floor(prevByteSize) : 0;
  const fd = fs.openSync(filePath, 'r');
  try {
    const { size } = fs.fstatSync(fd);
    if (size === 0 || size === prev) {
      return '';
    }

    const offset = prev > size ? 0 : prev;
    const chunks = [];
    const buf = Buffer.allocUnsafe(64 * 1024);
    let pos = offset;
    while (true) {
      const bytesRead = fs.readSync(fd, buf, 0, buf.length, pos);
      if (bytesRead <= 0) break;
      chunks.push(Buffer.from(buf.subarray(0, bytesRead)));
      pos += bytesRead;
    }
    return Buffer.concat(chunks).toString('utf8');
  } finally {
    fs.closeSync(fd);
  }
}

/** Asserts zero [Error] lines were appended to any .log file in logDir since watermarks were captured. */
export function assertNoNewServerErrorsInLogDir(logDir, logWatermarkByFile) {
  for (const file of fs.readdirSync(logDir).filter((name) => name.endsWith('.log')).sort()) {
    const fullPath = path.join(logDir, file);
    const prevSize = logWatermarkByFile?.get(file) ?? 0;
    const slice = readLogSliceSinceWatermark(fullPath, prevSize);
    assertNoServerErrorsInLog(slice);
  }
}

function isValidCell(cell, mapSize) {
  return Boolean(
    cell
    && Number.isInteger(cell.x)
    && Number.isInteger(cell.y)
    && cell.x >= 0
    && cell.y >= 0
    && cell.x < mapSize
    && cell.y < mapSize,
  );
}

/** Returns true if a terrain cell is within bounds and walkable (neither NOMOVE nor NOGROUND). */
export function isWalkableCell(flags, cell, mapSize = TERRAIN_SIZE) {
  if (!flags || !isValidCell(cell, mapSize)) return false;
  const flag = flags[cell.y * mapSize + cell.x] ?? 0;
  return (flag & (TERRAIN_FLAG_NOMOVE | TERRAIN_FLAG_NOGROUND)) === 0;
}

/** Returns true if a terrain cell is both walkable and marked SAFEZONE (0x01). */
export function isWalkableSafeZoneCell(flags, cell, mapSize = TERRAIN_SIZE) {
  if (!isWalkableCell(flags, cell, mapSize)) return false;
  const flag = flags[cell.y * mapSize + cell.x] ?? 0;
  return (flag & TERRAIN_FLAG_SAFEZONE) !== 0;
}

/** Mirrors server BucketMap.GetBucketsInRange(hunterCell, infoRange) to check party EXP observer range. */
export function isWithinPartyExpRange(
  hunterCell,
  memberCell,
  infoRange = DEFAULT_PARTY_INFO_RANGE,
  bucketSize = DEFAULT_BUCKET_SIZE,
  mapSize = TERRAIN_SIZE,
) {
  if (!isValidCell(hunterCell, mapSize) || !isValidCell(memberCell, mapSize)) {
    return false;
  }
  const maxBucketCoord = mapSize - bucketSize;
  const minBx = Math.floor(Math.max(hunterCell.x - infoRange, 0) / bucketSize);
  const maxBx = Math.floor(Math.min(hunterCell.x + infoRange, maxBucketCoord) / bucketSize);
  const minBy = Math.floor(Math.max(hunterCell.y - infoRange, 0) / bucketSize);
  const maxBy = Math.floor(Math.min(hunterCell.y + infoRange, maxBucketCoord) / bucketSize);
  const memberBx = Math.floor(memberCell.x / bucketSize);
  const memberBy = Math.floor(memberCell.y / bucketSize);
  return memberBx >= minBx && memberBx <= maxBx && memberBy >= minBy && memberBy <= maxBy;
}

/** Finds the closest walkable SAFEZONE cell to referenceCell within maxRadius. */
export function findNearestWalkableSafeZoneCell(
  flags,
  referenceCell,
  { mapSize = TERRAIN_SIZE, maxRadius = mapSize } = {},
) {
  if (!flags || !isValidCell(referenceCell, mapSize)) return null;
  const minX = Math.max(0, referenceCell.x - maxRadius);
  const maxX = Math.min(mapSize - 1, referenceCell.x + maxRadius);
  const minY = Math.max(0, referenceCell.y - maxRadius);
  const maxY = Math.min(mapSize - 1, referenceCell.y + maxRadius);
  let best = null;
  let bestDist = Infinity;
  for (let y = minY; y <= maxY; y++) {
    for (let x = minX; x <= maxX; x++) {
      const candidate = { x, y };
      if (!isWalkableSafeZoneCell(flags, candidate, mapSize)) continue;
      const dist = Math.hypot(x - referenceCell.x, y - referenceCell.y);
      if (dist < bestDist) {
        bestDist = dist;
        best = candidate;
      }
    }
  }
  return best;
}

const DEFAULT_GATE_HUNTER_CANDIDATES = [
  { x: 179, y: 127 },
  { x: 135, y: 84 },
  { x: 135, y: 171 },
  { x: 70, y: 150 },
];

/**
 * Selects hunter + idle party member coordinates so the idle member stays inside a walkable
 * safe zone while remaining within server InfoRange (observer buckets) for party EXP sharing.
 */
export function findBestSoakHuntingSpot({
  flags,
  monsterCells = [],
  gateHunterCandidates = DEFAULT_GATE_HUNTER_CANDIDATES,
  infoRange = DEFAULT_PARTY_INFO_RANGE,
  bucketSize = DEFAULT_BUCKET_SIZE,
  mapSize = TERRAIN_SIZE,
} = {}) {
  let bestMobMatch = null;
  let bestMobDist = Infinity;
  for (const mob of monsterCells) {
    if (!isWalkableCell(flags, mob, mapSize) || isWalkableSafeZoneCell(flags, mob, mapSize)) continue;
    const safeCell = findNearestWalkableSafeZoneCell(flags, mob, { mapSize, maxRadius: infoRange });
    if (!safeCell) continue;
    if (!isWithinPartyExpRange(mob, safeCell, infoRange, bucketSize, mapSize)) continue;
    const dist = Math.hypot(mob.x - safeCell.x, mob.y - safeCell.y);
    if (dist <= infoRange && dist < bestMobDist) {
      bestMobDist = dist;
      bestMobMatch = {
        mode: 'safe-zone-anchor',
        hunterCell: { x: mob.x, y: mob.y },
        memberSafeCell: safeCell,
        hasLivingMobInSafeRange: true,
      };
    }
  }
  if (bestMobMatch) return bestMobMatch;

  for (const candidate of gateHunterCandidates) {
    if (!isWalkableCell(flags, candidate, mapSize) || isWalkableSafeZoneCell(flags, candidate, mapSize)) continue;
    const safeCell = findNearestWalkableSafeZoneCell(flags, candidate, { mapSize, maxRadius: infoRange });
    if (!safeCell) continue;
    if (isWithinPartyExpRange(candidate, safeCell, infoRange, bucketSize, mapSize)) {
      return {
        mode: 'safe-zone-anchor',
        hunterCell: { x: candidate.x, y: candidate.y },
        memberSafeCell: safeCell,
        hasLivingMobInSafeRange: false,
      };
    }
  }

  const fallbackMob = monsterCells.find((mob) => isWalkableCell(flags, mob, mapSize) && !isWalkableSafeZoneCell(flags, mob, mapSize))
    ?? gateHunterCandidates[0];
  const fallbackSafe = findNearestWalkableSafeZoneCell(flags, fallbackMob, { mapSize })
    ?? findNearestWalkableSafeZoneCell(flags, { x: 135, y: 127 }, { mapSize });
  return {
    mode: 'protected-field-fallback',
    hunterCell: { x: fallbackMob.x, y: fallbackMob.y },
    memberSafeCell: fallbackSafe ?? { x: 135, y: 127 },
    hasLivingMobInSafeRange: false,
  };
}

/** Evaluates whether a party member is protected against monster death & EXP loss during soak. */
export function assessIdleMemberSafety({
  inSafeZone,
  dead,
  hp = 1,
  maxHp = 1,
  autoPlayActive = false,
  useHealPotion = false,
  potionThreshold = 0,
}) {
  if (dead) {
    return { safe: false, reason: 'Party member is dead and loses EXP on death.' };
  }
  if (inSafeZone) {
    return { safe: true, reason: 'safe-zone' };
  }
  const hpHealthy = maxHp > 0 && hp / maxHp >= 0.5;
  if (autoPlayActive && useHealPotion && potionThreshold >= 50 && hpHealthy) {
    return { safe: true, reason: 'protected-autoplay' };
  }
  return {
    safe: false,
    reason: 'Idle party member is outside safe zone without active healing protection and can die and lose EXP.',
  };
}

/** Fail-closed assertion that the party EXP recipient cannot die idle outside a safe zone. */
export function assertIdleMemberSafe(state) {
  const result = assessIdleMemberSafety(state);
  if (!result.safe) {
    throw new Error(result.reason);
  }
}
