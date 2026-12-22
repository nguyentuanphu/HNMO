import net from 'node:net';

export const FOUR_REALMS = Object.freeze(['s6', 's9', 'arena', 'classic']);

/** Parses comma-separated HNMO_REALMS strictly, rejecting unknown or typo tokens. */
export function parseExpectedRealms(raw) {
  if (!raw || !String(raw).trim()) {
    return [];
  }

  const parsed = String(raw)
    .split(',')
    .map((s) => s.trim().toLowerCase())
    .filter((s) => s.length > 0);

  const invalid = parsed.filter((s) => !FOUR_REALMS.includes(s));
  if (invalid.length > 0) {
    throw new Error(`Invalid HNMO_REALMS value(s): ${invalid.join(', ')}. Allowed: ${FOUR_REALMS.join(', ')}.`);
  }

  return [...new Set(parsed)];
}

/** Asserts that a target HTTP/HTTPS URL points to a loopback host so tests never target production. */
export function assertLoopbackHttpUrl(rawUrl, label = 'URL') {
  let parsed;
  try {
    parsed = new URL(rawUrl);
  } catch {
    throw new Error(`Invalid ${label}: ${rawUrl}`);
  }
  if (parsed.protocol !== 'http:' && parsed.protocol !== 'https:') {
    throw new Error(`Unsupported ${label} protocol (${parsed.protocol}): ${rawUrl}`);
  }
  const host = parsed.hostname.toLowerCase();
  if (host !== '127.0.0.1' && host !== 'localhost' && host !== '::1' && host !== '[::1]') {
    throw new Error(`Refusing non-loopback ${label} (${parsed.hostname}): ${rawUrl}`);
  }
  return parsed.toString();
}

/** The developer hub a release test may use: an inherited loopback address (a local black hole), otherwise "off". */
export function loopbackHubOrOff(inherited) {
  try {
    return assertLoopbackHttpUrl(inherited ?? '', 'HNMO_DEVELOPER_HUB');
  } catch {
    return 'off';
  }
}

/** Drives rapid TCP connect/close churn and concurrent idle slowloris sockets against a local -demo port. */
export async function runTcpChurnAndSlowlorisFlood({
  host = '127.0.0.1',
  port,
  churnCount = 200,
  slowlorisCount = 24,
  slowlorisHoldMs = 450,
  bridgeProxyIp = null,
  churnProxyIp = null,
  slowlorisProxyIp = null,
  targetGamePort = null,
}) {
  if (!Number.isInteger(port) || port <= 0 || port > 65535) {
    throw new Error(`Invalid target TCP port: ${port}`);
  }

  const effectiveChurnIp = churnProxyIp ?? bridgeProxyIp;
  const effectiveSlowIp = slowlorisProxyIp ?? bridgeProxyIp;
  let churnAccepted = 0;
  let churnRejectedOrReset = 0;
  const openChurnSockets = new Set();

  for (let i = 0; i < churnCount; i++) {
    const outcome = await new Promise((resolve) => {
      const sock = net.createConnection({ host, port });
      let settled = false;
      const finish = (ok, destroyNow) => {
        if (settled) return;
        settled = true;
        if (destroyNow) {
          sock.destroy();
        } else {
          openChurnSockets.add(sock);
          sock.once('close', () => openChurnSockets.delete(sock));
        }
        resolve(ok);
      };
      sock.setTimeout(500);
      sock.once('connect', () => {
        if (effectiveChurnIp) {
          const dstPort = targetGamePort ?? port;
          const line = `PROXY TCP4 ${effectiveChurnIp} 127.0.0.1 ${32000 + (i % 10000)} ${dstPort}\r\n`;
          sock.write(line, (err) => {
            if (err) {
              finish(false, true);
              return;
            }
            sock.end();
            finish(true, false);
          });
          return;
        }
        sock.end();
        finish(true, false);
      });
      sock.once('timeout', () => finish(false, true));
      sock.on('error', () => {
        openChurnSockets.delete(sock);
        finish(false, true);
      });
    });

    if (outcome) {
      churnAccepted++;
    } else {
      churnRejectedOrReset++;
    }
  }

  if (openChurnSockets.size > 0) {
    await new Promise((r) => setTimeout(r, 50));
    for (const sock of openChurnSockets) {
      sock.destroy();
    }
    openChurnSockets.clear();
  }

  const slowTimeoutMs = Math.max(1000, slowlorisHoldMs + 600);
  const slowSockets = [];
  const slowResults = await Promise.all(
    Array.from({ length: slowlorisCount }, () => new Promise((resolve) => {
      const sock = net.createConnection({ host, port });
      let settled = false;
      const finish = (ok) => {
        if (settled) return;
        settled = true;
        if (!ok) {
          sock.destroy();
        }
        resolve(ok);
      };
      sock.setTimeout(slowTimeoutMs);
      sock.once('connect', () => {
        if (effectiveSlowIp) {
          sock.write(`PROXY TCP4 ${effectiveSlowIp} `, (err) => {
            if (err) {
              finish(false);
              return;
            }
            slowSockets.push(sock);
            finish(true);
          });
          return;
        }
        slowSockets.push(sock);
        finish(true);
      });
      sock.once('timeout', () => finish(false));
      sock.on('error', () => finish(false));
    })),
  );
  const slowOpened = slowResults.filter(Boolean).length;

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

/** Connects cleanly as an unaffected client IP and reads up to 4 ConnectServer hello bytes. */
export function probeConnectServerHello({
  host = '127.0.0.1',
  port,
  bridgeProxyIp = null,
  targetGamePort = null,
  timeoutMs = 3000,
}) {
  if (!Number.isInteger(port) || port <= 0 || port > 65535) {
    return Promise.reject(new Error(`Invalid target TCP port: ${port}`));
  }
  return new Promise((resolve, reject) => {
    const sock = net.createConnection({ host, port });
    const chunks = [];
    let total = 0;
    let settled = false;
    const finish = (err, buf) => {
      if (settled) return;
      settled = true;
      sock.destroy();
      if (err) reject(err);
      else resolve(buf);
    };
    sock.setTimeout(timeoutMs);
    sock.once('connect', () => {
      if (bridgeProxyIp) {
        const dstPort = targetGamePort ?? port;
        sock.write(`PROXY TCP4 ${bridgeProxyIp} 127.0.0.1 49001 ${dstPort}\r\n`);
      }
    });
    sock.on('data', (chunk) => {
      chunks.push(chunk);
      total += chunk.length;
      if (total >= 4) {
        finish(null, Buffer.concat(chunks).subarray(0, 4));
      }
    });
    sock.once('end', () => finish(null, Buffer.concat(chunks).subarray(0, 4)));
    sock.once('timeout', () => finish(new Error(`Timed out waiting for ConnectServer hello on ${host}:${port}.`)));
    sock.on('error', (err) => finish(err));
  });
}

/** Sends an HTTP burst and classifies every status code explicitly without silently dropping bodies or statuses. */
export async function runHttpEdgeBurst({
  url,
  burstCount = 80,
  concurrency = 16,
  headers = {},
  timeoutMs = 5000,
}) {
  const counts = { ok2xx: 0, auth401or403: 0, limited429: 0, server5xx: 0, otherStatus: 0, transportErr: 0 };
  let cursor = 0;

  async function worker() {
    while (true) {
      const idx = cursor++;
      if (idx >= burstCount) return;
      try {
        const res = await fetch(url, { headers, signal: AbortSignal.timeout(timeoutMs) });
        try {
          if (res.status >= 500) {
            counts.server5xx++;
          } else if (res.status === 429) {
            counts.limited429++;
          } else if (res.status === 401 || res.status === 403) {
            counts.auth401or403++;
          } else if (res.status >= 200 && res.status < 300) {
            counts.ok2xx++;
          } else {
            counts.otherStatus++;
          }
        } finally {
          await res.body?.cancel().catch(() => {});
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

/** Asserts that enabled realms from /api/control/host-window/summary (realmStatuses[].season) remain alive. */
export function assertEnabledRealmsRunning(summary, expectedRealms = []) {
  const realmStatuses = Array.isArray(summary?.realmStatuses) ? summary.realmStatuses : [];
  const invalidExpected = expectedRealms.filter((r) => !FOUR_REALMS.includes(String(r ?? '').toLowerCase()));
  if (invalidExpected.length > 0) {
    throw new Error(`Invalid expected realm(s): ${invalidExpected.join(', ')}. Allowed: ${FOUR_REALMS.join(', ')}.`);
  }

  const enabledKeys = realmStatuses
    .filter((s) => s?.enabled)
    .map((s) => String(s.season ?? '').toLowerCase());
  const required = expectedRealms.length > 0
    ? expectedRealms.map((r) => String(r).toLowerCase())
    : enabledKeys;

  if (required.length === 0) {
    throw new Error('Expected at least one enabled realm in host-window summary realmStatuses.');
  }

  for (const season of required) {
    const row = realmStatuses.find((s) => String(s?.season ?? '').toLowerCase() === season);
    if (!row || !row.enabled || !row.running) {
      throw new Error(`Realm ${season} is not enabled+running in host-window summary realmStatuses: ${JSON.stringify(row)}`);
    }
  }

  return required;
}
