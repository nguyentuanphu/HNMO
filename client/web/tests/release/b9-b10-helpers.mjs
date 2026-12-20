import net from 'node:net';

export const FOUR_REALMS = ['s6', 's9', 'arena', 'classic'];

/** Drives rapid TCP connect/close churn and bounded idle slowloris sockets against a local -demo port. */
export async function runTcpChurnAndSlowlorisFlood({
  host = '127.0.0.1',
  port,
  churnCount = 200,
  slowlorisCount = 24,
  slowlorisHoldMs = 450,
  bridgeProxyIp = null,
  targetGamePort = null,
}) {
  if (!Number.isInteger(port) || port <= 0) {
    throw new Error(`Invalid target TCP port: ${port}`);
  }

  let churnAccepted = 0;
  let churnRejectedOrReset = 0;

  for (let i = 0; i < churnCount; i++) {
    const outcome = await new Promise((resolve) => {
      const sock = net.createConnection({ host, port });
      let settled = false;
      const finish = (ok) => {
        if (settled) return;
        settled = true;
        sock.destroy();
        resolve(ok);
      };
      sock.setTimeout(500);
      sock.once('connect', () => {
        if (bridgeProxyIp) {
          const dstPort = targetGamePort ?? port;
          sock.write(`PROXY TCP4 ${bridgeProxyIp} 127.0.0.1 ${32000 + (i % 10000)} ${dstPort}\r\n`);
        }
        finish(true);
      });
      sock.once('timeout', () => finish(false));
      sock.once('error', () => finish(false));
    });

    if (outcome) {
      churnAccepted++;
    } else {
      churnRejectedOrReset++;
    }
  }

  const slowSockets = [];
  let slowOpened = 0;
  for (let i = 0; i < slowlorisCount; i++) {
    const opened = await new Promise((resolve) => {
      const sock = net.createConnection({ host, port });
      sock.setTimeout(600);
      sock.once('connect', () => {
        if (bridgeProxyIp) {
          sock.write(`PROXY TCP4 ${bridgeProxyIp} `);
        }
        slowSockets.push(sock);
        resolve(true);
      });
      sock.once('timeout', () => {
        sock.destroy();
        resolve(false);
      });
      sock.once('error', () => {
        sock.destroy();
        resolve(false);
      });
    });
    if (opened) {
      slowOpened++;
    }
  }

  await new Promise((r) => setTimeout(r, slowlorisHoldMs));
  for (const sock of slowSockets) {
    sock.destroy();
  }

  return {
    port,
    churnCount,
    churnAccepted,
    churnRejectedOrReset,
    slowlorisCount,
    slowOpened,
  };
}

/** Sends an HTTP burst and verifies all status codes are bounded (200/401/403/429, zero 5xx). */
export async function runHttpEdgeBurst({
  url,
  burstCount = 80,
  concurrency = 16,
  headers = {},
}) {
  const counts = { ok2xx: 0, auth401or403: 0, limited429: 0, server5xx: 0, transportErr: 0 };
  let cursor = 0;

  async function worker() {
    while (true) {
      const idx = cursor++;
      if (idx >= burstCount) return;
      try {
        const res = await fetch(url, { headers });
        if (res.status >= 500) {
          counts.server5xx++;
        } else if (res.status === 429) {
          counts.limited429++;
        } else if (res.status === 401 || res.status === 403) {
          counts.auth401or403++;
        } else if (res.status >= 200 && res.status < 300) {
          counts.ok2xx++;
        }
      } catch {
        counts.transportErr++;
      }
    }
  }

  await Promise.all(Array.from({ length: Math.max(1, concurrency) }, () => worker()));
  return counts;
}

/** Evaluates host RAM growth bound (< 25% above baseline or < 128 MB) across a short flood drill. */
export function assertBoundedRamGrowth(baselineRamMb, afterRamMb, { maxGrowthPercent = 25, floorMb = 128 } = {}) {
  const deltaMb = afterRamMb - baselineRamMb;
  const maxAllowedMb = Math.max(floorMb, (baselineRamMb * maxGrowthPercent) / 100);
  if (deltaMb > maxAllowedMb) {
    throw new Error(
      `Host RAM grew by ${deltaMb.toFixed(1)} MB (${baselineRamMb} -> ${afterRamMb} MB), exceeding limit ${maxAllowedMb.toFixed(1)} MB.`,
    );
  }
}

/** Asserts that enabled realms from /api/control/host-window/summary remain alive during B9/B10. */
export function assertEnabledRealmsRunning(summary, expectedRealms = []) {
  const seasons = Array.isArray(summary?.seasons) ? summary.seasons : [];
  const enabledKeys = seasons.filter((s) => s?.enabled).map((s) => String(s.key ?? s.realm ?? '').toLowerCase());
  const required = expectedRealms.length > 0 ? expectedRealms : enabledKeys;

  if (required.length === 0) {
    throw new Error('Expected at least one enabled realm in host-window summary.');
  }

  for (const key of required) {
    const row = seasons.find((s) => String(s?.key ?? s?.realm ?? '').toLowerCase() === key);
    if (!row || !row.enabled || !row.running) {
      throw new Error(`Realm ${key} is not enabled+running in host-window summary: ${JSON.stringify(row)}`);
    }
  }

  return required;
}
