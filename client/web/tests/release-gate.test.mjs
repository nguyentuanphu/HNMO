import assert from 'node:assert/strict';
import fs from 'node:fs';
import fsp from 'node:fs/promises';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

import {
  ADMIN_NAV_ROUTES,
  CliUsageError,
  GateFailureError,
  REALMS,
  checkCandidateLayout,
  loadAdminNavCatalog,
  parseArgs,
  runReleaseGate,
  startCandidateProcess,
  visibleRoutesForSeason,
} from '../tools/hnmo/release-gate.mjs';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const CATALOG_PATH = path.resolve(HERE, '../../../server/src/Web/AdminPanel/Services/AdminNavCatalog.cs');

/** Build a valid stored (uncompressed) PKZIP archive in memory without external tools. */
function buildStoredZip(files) {
  const crcTable = new Uint32Array(256);
  for (let i = 0; i < 256; i += 1) {
    let c = i;
    for (let k = 0; k < 8; k += 1) {
      c = (c & 1) ? (0xedb88320 ^ (c >>> 1)) : (c >>> 1);
    }
    crcTable[i] = c >>> 0;
  }
  const crc32 = (buf) => {
    let c = 0xffffffff;
    for (let i = 0; i < buf.length; i += 1) {
      c = crcTable[(c ^ buf[i]) & 0xff] ^ (c >>> 8);
    }
    return (c ^ 0xffffffff) >>> 0;
  };

  const localParts = [];
  const centralParts = [];
  let offset = 0;

  for (const [name, raw] of Object.entries(files)) {
    const nameBuf = Buffer.from(name, 'utf8');
    const dataBuf = Buffer.isBuffer(raw) ? raw : Buffer.from(raw, 'utf8');
    const crc = crc32(dataBuf);

    const local = Buffer.alloc(30);
    local.writeUInt32LE(0x04034b50, 0);
    local.writeUInt16LE(20, 4);
    local.writeUInt16LE(0, 6);
    local.writeUInt16LE(0, 8); // store
    local.writeUInt16LE(0, 10);
    local.writeUInt16LE(0, 12);
    local.writeUInt32LE(crc, 14);
    local.writeUInt32LE(dataBuf.length, 18);
    local.writeUInt32LE(dataBuf.length, 22);
    local.writeUInt16LE(nameBuf.length, 26);
    local.writeUInt16LE(0, 28);
    localParts.push(local, nameBuf, dataBuf);

    const central = Buffer.alloc(46);
    central.writeUInt32LE(0x02014b50, 0);
    central.writeUInt16LE(20, 4);
    central.writeUInt16LE(20, 6);
    central.writeUInt16LE(0, 8);
    central.writeUInt16LE(0, 10);
    central.writeUInt16LE(0, 12);
    central.writeUInt16LE(0, 14);
    central.writeUInt32LE(crc, 16);
    central.writeUInt32LE(dataBuf.length, 20);
    central.writeUInt32LE(dataBuf.length, 24);
    central.writeUInt16LE(nameBuf.length, 28);
    central.writeUInt16LE(0, 30);
    central.writeUInt16LE(0, 32);
    central.writeUInt16LE(0, 34);
    central.writeUInt16LE(0, 36);
    central.writeUInt32LE(0, 38);
    central.writeUInt32LE(offset, 42);
    centralParts.push(central, nameBuf);

    offset += local.length + nameBuf.length + dataBuf.length;
  }

  const centralSize = centralParts.reduce((acc, b) => acc + b.length, 0);
  const eocd = Buffer.alloc(22);
  eocd.writeUInt32LE(0x06054b50, 0);
  eocd.writeUInt16LE(0, 4);
  eocd.writeUInt16LE(0, 6);
  eocd.writeUInt16LE(Object.keys(files).length, 8);
  eocd.writeUInt16LE(Object.keys(files).length, 10);
  eocd.writeUInt32LE(centralSize, 12);
  eocd.writeUInt32LE(offset, 16);
  eocd.writeUInt16LE(0, 20);

  return Buffer.concat([...localParts, ...centralParts, eocd]);
}

async function startMockCandidateHost(pkgRoot, opts = {}) {
  const hostToken = 'gate-host-tok';
  let hostConfigured = false;
  let ticketSeq = 0;

  const readBody = (req) =>
    new Promise((resolve) => {
      const chunks = [];
      req.on('data', (c) => chunks.push(c));
      req.on('end', () => resolve(Buffer.concat(chunks).toString('utf8')));
    });

  const server = http.createServer(async (req, res) => {
    const reqUrl = new URL(req.url, 'http://127.0.0.1');
    const jsonReply = (code, payload, extraHeaders = {}) => {
      res.writeHead(code, { 'Content-Type': 'application/json', ...extraHeaders });
      res.end(JSON.stringify(payload));
    };

    if (reqUrl.pathname === '/api/control/host-window/summary') {
      return jsonReply(200, { startup: { stage: 'ready', percent: 100, phase: 'ready' } });
    }
    if (reqUrl.pathname === '/api/control/status') {
      return jsonReply(200, {
        hubLinked: true,
        realmStatuses: {
          s6: { state: 'running', adminPort: 8095 },
          s9: { state: 'stopped', adminPort: 8096 },
          arena: { state: 'running', adminPort: 8097 },
          classic: { state: 'stopped', adminPort: 8098 },
        },
      });
    }
    if (reqUrl.pathname === '/data/seasons.json') {
      const addr = server.address();
      const base = `http://127.0.0.1:${addr.port}`;
      return jsonReply(200, {
        seasons: REALMS.map((id) => ({ id, adminUrl: `${base}/admin/${id}` })),
      });
    }
    if (reqUrl.pathname === '/api/control/host-account' && req.method === 'GET') {
      if (req.headers['x-hnmo-host-token'] !== hostToken) return jsonReply(403, { error: 'forbidden' });
      return jsonReply(200, { status: hostConfigured ? 'Done' : 'Pending', configured: hostConfigured });
    }
    if (reqUrl.pathname === '/api/control/host-account' && req.method === 'POST') {
      if (req.headers['x-hnmo-host-token'] !== hostToken) return jsonReply(403, { error: 'forbidden' });
      await readBody(req);
      hostConfigured = true;
      await fsp.mkdir(path.join(pkgRoot, 'save'), { recursive: true });
      await fsp.writeFile(path.join(pkgRoot, 'save', 'api-key.txt'), 'mock-site-key');
      await fsp.writeFile(path.join(pkgRoot, 'save', 'host-account-ready.json'), '{"status":"Done"}');
      return jsonReply(200, { status: 'Done', signInToken: 'gate-signin-tok', websiteConnection: 'ok' });
    }
    if (reqUrl.pathname === '/portal/register' && req.method === 'POST') {
      return jsonReply(200, { ok: true }, { 'Set-Cookie': 'hnmo_session=mock-cookie; Path=/' });
    }
    if (reqUrl.pathname === '/portal/session' && req.method === 'POST') {
      return jsonReply(200, { ok: true }, { 'Set-Cookie': 'hnmo_session=mock-cookie; Path=/' });
    }
    if (reqUrl.pathname === '/portal/session' && req.method === 'GET') {
      return jsonReply(200, { authenticated: true });
    }
    if (reqUrl.pathname === '/portal/login-ticket' && req.method === 'POST') {
      ticketSeq += 1;
      return jsonReply(200, { ticket: `tkt-${ticketSeq}` });
    }
    if (reqUrl.pathname === '/api/website/launcher-info') {
      return jsonReply(200, { realms: REALMS });
    }
    if (reqUrl.pathname.startsWith('/website/data/')) {
      return jsonReply(200, { items: [], maps: [] });
    }
    if (reqUrl.pathname.startsWith('/api/control/realms/') && reqUrl.pathname.endsWith('/start')) {
      return jsonReply(200, { started: true });
    }
    if (reqUrl.pathname === '/api/control/shutdown' && req.method === 'POST') {
      const clean = opts.cleanShutdown ?? true;
      return jsonReply(200, {
        ok: clean,
        realmsSaved: clean,
        allRealmsExited: clean,
        databaseStopped: clean,
        forceKilledRealms: clean ? [] : ['classic'],
      });
    }
    return jsonReply(404, { error: 'not found' });
  });

  await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
  const addr = server.address();
  await fsp.mkdir(path.join(pkgRoot, 'save', 'database'), { recursive: true });
  await fsp.mkdir(path.join(pkgRoot, 'save', 'logs'), { recursive: true });
  await fsp.writeFile(path.join(pkgRoot, 'save', 'host-setup.token'), hostToken);
  await fsp.writeFile(path.join(pkgRoot, 'save', 'database', 'PG_VERSION'), '16\n');
  for (const logFile of opts.logFiles || ['launcher.log', 'server.log', 'server-s9.log', 'server-arena.log', 'server-classic.log']) {
    const line = opts.errorInLog === logFile
      ? '[Error] Simulated fatal realm fault\n'
      : '[Information] Clean boot and shutdown\n';
    await fsp.writeFile(path.join(pkgRoot, 'save', 'logs', logFile), line);
  }

  return {
    baseUrl: `http://127.0.0.1:${addr.port}`,
    close: () => new Promise((resolve) => server.close(resolve)),
  };
}

function createFakeCandidateZipBuffer() {
  return buildStoredZip({
    'HNMO/Start HNMO.bat': '@echo off\r\n',
    'HNMO/web/HNMO.dll': 'dll-placeholder',
    'HNMO/server/HNMO.Startup.dll': 'startup-placeholder',
    'HNMO/Data/placeholder.txt': 'data',
  });
}

test('AdminNavCatalog routes stay in sync with C# catalog', () => {
  const catalog = loadAdminNavCatalog(CATALOG_PATH);
  const missingInScript = catalog.routes.filter((r) => !ADMIN_NAV_ROUTES.includes(r));
  const extraInScript = ADMIN_NAV_ROUTES.filter((r) => !catalog.routes.includes(r));
  assert.deepEqual(
    { missingInScript, extraInScript },
    { missingInScript: [], extraInScript: [] },
    `ADMIN_NAV_ROUTES in release-gate.mjs is out of sync with AdminNavCatalog.cs: missing=${JSON.stringify(missingInScript)} extra=${JSON.stringify(extraInScript)}`,
  );
  assert.deepEqual(ADMIN_NAV_ROUTES, catalog.routes);
  assert.ok(catalog.routes.length > 100, 'the whole catalog was read');

  const s6Routes = visibleRoutesForSeason(catalog.routes, 's6', { seasonOnly: catalog.seasonOnly });
  assert.ok(!s6Routes.includes('arena'), 'arena-only route hidden on s6');
  assert.ok(!s6Routes.includes('s9-systems'), 's9-systems hidden on s6');
  assert.ok(s6Routes.includes('mounts'), 'mounts visible on s6');

  const classicRoutes = visibleRoutesForSeason(catalog.routes, 'classic', { seasonOnly: catalog.seasonOnly });
  assert.ok(!classicRoutes.includes('mounts'), 'mounts hidden on classic');

  const arenaRoutes = visibleRoutesForSeason(catalog.routes, 'arena', { seasonOnly: catalog.seasonOnly });
  assert.ok(arenaRoutes.includes('arena'), 'arena route visible on arena realm');

  const s9Routes = visibleRoutesForSeason(catalog.routes, 's9', { seasonOnly: catalog.seasonOnly });
  assert.ok(s9Routes.includes('s9-systems'), 's9-systems visible on s9 realm');
});

test('parseArgs validates flags and fails cleanly with CliUsageError', () => {
  assert.throws(() => parseArgs([]), CliUsageError);
  assert.throws(() => parseArgs(['--zip', 'a.zip', '--dir', 'b']), CliUsageError);
  assert.throws(() => parseArgs(['--zip', 'a.zip', '--realms', 'unknown']), CliUsageError);

  const ok = parseArgs(['--zip', 'cand.zip', '--out-json', 'out.json', '--sequential']);
  assert.equal(ok.zipPath, 'cand.zip');
  assert.equal(ok.sequential, true);
  assert.deepEqual(ok.realms, [...REALMS]);
});

test('runReleaseGate passes full 4-realm flow on candidate zip', async () => {
  const workDir = await fsp.mkdtemp(path.join(os.tmpdir(), 'hnmo-rg-test-'));
  const zipPath = path.join(workDir, 'HNMO-win-x64.zip');
  const outJson = path.join(workDir, 'report.json');
  await fsp.writeFile(zipPath, createFakeCandidateZipBuffer());

  let mockHost = null;
  try {
    const report = await runReleaseGate(
      ['--zip', zipPath, '--out-json', outJson],
      {
        startCandidateProcess: async (pkgRoot) => {
          mockHost = await startMockCandidateHost(pkgRoot);
          return { child: null, baseUrl: mockHost.baseUrl, getOutputTail: () => ({ stdout: [], stderr: [] }) };
        },
        createBrowserRunner: async () => ({
          async verifyWorldEntry({ season }) {
            return { season, viewerReady: true };
          },
          async verifyAdminRoutes({ routes }) {
            return routes.map((r) => ({ route: `/${r}`, status: 200 }));
          },
          async close() {},
        }),
      },
    );

    assert.equal(report.ok, true);
    assert.equal(report.realmsTested.length, 4);
    assert.deepEqual(report.realmsTested.map((r) => r.season), ['s6', 's9', 'arena', 'classic']);
    assert.equal(report.routesCovered.length, ADMIN_NAV_ROUTES.length);
    assert.equal(report.steps.logs.filesChecked, 5);
    assert.ok(fs.existsSync(outJson));
  } finally {
    if (mockHost) await mockHost.close();
    await fsp.rm(workDir, { recursive: true, force: true });
  }
});

test('runReleaseGate fails closed on log [Error], failed AdminNav route, or dirty shutdown', async () => {
  const workDir = await fsp.mkdtemp(path.join(os.tmpdir(), 'hnmo-rg-fail-'));
  const zipPath = path.join(workDir, 'HNMO-win-x64.zip');
  await fsp.writeFile(zipPath, createFakeCandidateZipBuffer());

  // Case 1: [Error] in server-classic.log
  let mockHost = null;
  try {
    await assert.rejects(
      () =>
        runReleaseGate(['--zip', zipPath], {
          startCandidateProcess: async (pkgRoot) => {
            mockHost = await startMockCandidateHost(pkgRoot, { errorInLog: 'server-classic.log' });
            return { child: null, baseUrl: mockHost.baseUrl, getOutputTail: () => ({ stdout: [], stderr: [] }) };
          },
          createBrowserRunner: async () => ({
            verifyWorldEntry: async ({ season }) => ({ season, viewerReady: true }),
            verifyAdminRoutes: async ({ routes }) => routes.map((r) => ({ route: `/${r}`, status: 200 })),
            close: async () => {},
          }),
        }),
      (err) => err instanceof GateFailureError && err.step === 'logs',
    );
  } finally {
    if (mockHost) await mockHost.close();
    mockHost = null;
  }

  // Case 2: 404 on AdminNav route
  try {
    await assert.rejects(
      () =>
        runReleaseGate(['--zip', zipPath], {
          startCandidateProcess: async (pkgRoot) => {
            mockHost = await startMockCandidateHost(pkgRoot);
            return { child: null, baseUrl: mockHost.baseUrl, getOutputTail: () => ({ stdout: [], stderr: [] }) };
          },
          createBrowserRunner: async () => ({
            verifyWorldEntry: async ({ season }) => ({ season, viewerReady: true }),
            verifyAdminRoutes: async ({ season }) => {
              throw new GateFailureError(`admin-routes:${season}`, 'Route /worlds returned HTTP 404');
            },
            close: async () => {},
          }),
        }),
      (err) => err instanceof GateFailureError && err.step === 'admin-routes:s6',
    );
  } finally {
    if (mockHost) await mockHost.close();
    mockHost = null;
  }

  // Case 3: dirty /api/control/shutdown
  try {
    await assert.rejects(
      () =>
        runReleaseGate(['--zip', zipPath], {
          startCandidateProcess: async (pkgRoot) => {
            mockHost = await startMockCandidateHost(pkgRoot, { cleanShutdown: false });
            return { child: null, baseUrl: mockHost.baseUrl, getOutputTail: () => ({ stdout: [], stderr: [] }) };
          },
          createBrowserRunner: async () => ({
            verifyWorldEntry: async ({ season }) => ({ season, viewerReady: true }),
            verifyAdminRoutes: async ({ routes }) => routes.map((r) => ({ route: `/${r}`, status: 200 })),
            close: async () => {},
          }),
        }),
      (err) => err instanceof GateFailureError && err.step === 'shutdown',
    );
  } finally {
    if (mockHost) await mockHost.close();
    await fsp.rm(workDir, { recursive: true, force: true });
  }
});

test('checkCandidateLayout flags missing required folder entries', async () => {
  const dir = await fsp.mkdtemp(path.join(os.tmpdir(), 'hnmo-rg-layout-'));
  try {
    const bad = checkCandidateLayout(dir);
    assert.equal(bad.ok, false);
    assert.ok(bad.missing.includes('web/'));
    assert.ok(bad.missing.includes('Data/'));
  } finally {
    await fsp.rm(dir, { recursive: true, force: true });
  }
});

test('startCandidateProcess sets HNMO_NO_BROWSER=1 and passes --no-browser', async () => {
  const pkgRoot = await fsp.mkdtemp(path.join(os.tmpdir(), 'hnmo-rg-env-'));
  try {
    const scriptPath = path.join(pkgRoot, 'probe.mjs');
    await fsp.writeFile(
      scriptPath,
      'console.log(JSON.stringify({ noBrowser: process.env.HNMO_NO_BROWSER, hasFlag: process.argv.includes("--no-browser") }));\n',
    );
    const { child, getOutputTail } = startCandidateProcess(
      pkgRoot,
      { command: process.execPath, args: [scriptPath] },
      18080,
    );
    const code = await new Promise((resolve, reject) => {
      child.on('error', reject);
      child.on('close', resolve);
    });
    assert.equal(code, 0);
    const lines = getOutputTail().stdout;
    assert.deepEqual(JSON.parse(lines[lines.length - 1]), { noBrowser: '1', hasFlag: true });
  } finally {
    await fsp.rm(pkgRoot, { recursive: true, force: true });
  }
});
