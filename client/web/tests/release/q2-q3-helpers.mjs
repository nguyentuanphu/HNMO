import { execSync } from 'node:child_process';
import net from 'node:net';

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
