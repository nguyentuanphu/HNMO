import { expect, test } from '@playwright/test';
import { execFileSync, spawn, type ChildProcessWithoutNullStreams } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const BRIDGE_DIR = path.resolve(__dirname, '../../bridge');
const PUBLIC_DIR = path.resolve(__dirname, '../../public');

async function expectControlRedirectOrRecovery(
  getResp: () => Promise<import('@playwright/test').APIResponse>,
): Promise<void> {
  const resp = await getResp();
  expect([200, 302]).toContain(resp.status());
  if (resp.status() === 302) {
    const location = resp.headers().location ?? '';
    expect(location).toMatch(/\/(create-host-account|server-control)$/);
    expect(location).not.toContain('#host=');
  } else {
    const html = await resp.text();
    expect(html).toContain('id="hnmo-dev-credit"');
    expect(html).not.toContain('id="hostSignIn"');
    expect(html).not.toContain('id="cfgMaxLogDays"');
    expect(html).not.toContain('id="websiteConnectionCard"');
    expect(html).not.toContain('id="hostAccountCard"');
  }
}

test.describe('/control removal, recovery fallback, and host-token API security', () => {
  test('serves recovery page without legacy /control DOM and enforces host token and proxy rules', async ({ request }) => {
    const tmpSave = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-control-e2e-'));
    fs.writeFileSync(path.join(tmpSave, 'hnmo-state.json'), '{"v":1,"sections":{"test":"before"}}', 'utf8');
    fs.writeFileSync(path.join(tmpSave, 'setup-complete.json'), '{"completedUtc":"2026-12-11T00:00:00Z"}', 'utf8');

    const port = 18088;
    const bridgeDll = path.join(BRIDGE_DIR, 'bin/Release/net10.0/HNMO.dll');
    if (!fs.existsSync(bridgeDll)) {
      execFileSync('dotnet', ['build', path.join(BRIDGE_DIR, 'HNMO.Web.csproj'), '-c', 'Release'], { stdio: 'inherit' });
    }

    const child: ChildProcessWithoutNullStreams = spawn(
      'dotnet',
      [
        bridgeDll,
        `--urls=http://127.0.0.1:${port}`,
        `--HNMO:WebRoot=${PUBLIC_DIR}`,
        `--Launcher:SavePath=${tmpSave}`,
        '--Launcher:Enabled=false',
        `--Launcher:WebPort=${port}`,
      ],
      {
        cwd: BRIDGE_DIR,
        env: { ...process.env, HNMO_DEVELOPER_HUB: 'off' },
      },
    );

    try {
      const base = `http://127.0.0.1:${port}`;
      for (let i = 0; i < 40; i++) {
        try {
          const res = await fetch(`${base}/health`);
          if (res.ok) break;
        } catch {
          // Wait for bridge startup.
        }
        await new Promise((r) => setTimeout(r, 250));
      }

      const tokenPath = path.join(tmpSave, 'host-setup.token');
      const hostToken = fs.readFileSync(tokenPath, 'utf8').trim();
      expect(hostToken).toMatch(/^[0-9a-f]{64}$/);

      // Security checks: no token, wrong token, and proxy headers must all get 403 even on loopback.
      for (const endpoint of ['/api/control/status', '/api/control/ports', '/api/control/update', '/api/control/maintenance-settings', '/api/control/client-update', '/api/control/tunnel/status']) {
        expect((await fetch(`${base}${endpoint}`)).status, `${endpoint} without token`).toBe(403);
        expect((await fetch(`${base}${endpoint}`, {
          headers: { 'X-HNMO-Host-Token': '0'.repeat(64) },
        })).status, `${endpoint} with wrong token`).toBe(403);
        expect((await fetch(`${base}${endpoint}`, {
          headers: { 'X-HNMO-Host-Token': hostToken, 'X-Forwarded-For': '203.0.113.5' },
        })).status, `${endpoint} through proxy`).toBe(403);
      }

      for (const endpoint of ['/api/control/maintenance-settings', '/api/control/vacuum', '/api/control/client-update/publish', '/api/control/tunnel/start', '/api/control/tunnel/stop']) {
        expect((await fetch(`${base}${endpoint}`, {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: '{}',
        })).status, `${endpoint} POST without token`).toBe(403);
      }

      for (const removedEndpoint of ['/api/control/setup', '/api/control/crash-watch/ack', '/api/control/hub-link/complete']) {
        const res = await fetch(`${base}${removedEndpoint}`, {
          method: 'POST',
          headers: { 'X-HNMO-Host-Token': hostToken, 'Content-Type': 'application/json' },
          body: '{}',
        });
        expect([404, 405], `${removedEndpoint} should remain removed`).toContain(res.status);
      }

      await expectControlRedirectOrRecovery(() => request.get(`${base}/control`, { maxRedirects: 0 }));
      await expectControlRedirectOrRecovery(() => request.get(`${base}/control/console`, { maxRedirects: 0 }));
    } finally {
      child.kill();
      await new Promise((r) => setTimeout(r, 200));
      try { fs.rmSync(tmpSave, { recursive: true, force: true }); } catch {}
    }
  });
});

test('launcher keeps static control files private, redirects or serves recovery on /control/*, and requires a valid host token for /api/control/*', async ({ request }) => {
  expect((await request.get('/control.html')).status()).toBe(404);
  expect((await request.get('/control-recovery.html')).status()).toBe(404);
  await expectControlRedirectOrRecovery(() => request.get('/control', { maxRedirects: 0 }));
  await expectControlRedirectOrRecovery(() => request.get('/control/console', { maxRedirects: 0 }));

  const tokenFile = path.resolve(BRIDGE_DIR, '../save/host-setup.token');
  const hostToken = (process.env.HNMO_HOST_SETUP_TOKEN ?? (fs.existsSync(tokenFile) ? fs.readFileSync(tokenFile, 'utf8') : '')).trim();
  expect(hostToken, 'running host bridge must provide host-setup.token').toMatch(/^[0-9a-f]{64}$/);

  // 1. No token, 2. wrong token, and 3. proxy headers must all get 403; valid local token gets 200.
  for (const endpoint of ['/api/control/status', '/api/control/ports', '/api/control/update']) {
    expect((await request.get(endpoint)).status(), `${endpoint} without token`).toBe(403);
    expect((await request.get(endpoint, { headers: { 'X-HNMO-Host-Token': '0'.repeat(64) } })).status(), `${endpoint} wrong token`).toBe(403);
    expect((await request.get(endpoint, {
      headers: { 'X-HNMO-Host-Token': hostToken, 'X-Forwarded-For': '192.0.2.1' },
    })).status(), `${endpoint} proxied with token`).toBe(403);
    expect((await request.get(endpoint, {
      headers: { 'X-HNMO-Host-Token': hostToken, 'X-Forwarded-Host': 'play.example.com' },
    })).status(), `${endpoint} proxied host`).toBe(403);
  }

  const status = await request.get('/api/control/status', { headers: { 'X-HNMO-Host-Token': hostToken } });
  expect(status.status()).toBe(200);
  const update = await request.get('/api/control/update', { headers: { 'X-HNMO-Host-Token': hostToken } });
  expect(update.status()).toBe(200);

  const ports = await request.get('/api/control/ports', { headers: { 'X-HNMO-Host-Token': hostToken } });
  expect(ports.status()).toBe(200);
  const services = (await ports.json() as { service: string }[]).map(row => row.service);
  // The four core host ports first, optional enabled realm connect ports, then each running Realm's effective endpoints (bridge readiness, 68642d928):
  // "<realm> <ConnectServer|GameServer|ChatServer>[ <id>][ bridge]".
  expect(services.slice(0, 4)).toEqual(['web', 'admin', 'game', 'database']);
  const realmServices = services.slice(4).filter(service => !['s6', 's9', 'arena', 'classic'].includes(service));
  for (const service of realmServices) expect(service).toMatch(/^(s6|s9|arena|classic) (ConnectServer|GameServer|ChatServer)( \d+)?( bridge)?$/);
  expect(realmServices.some(service => service.endsWith(' bridge')), 'the Realm endpoints include their bridge listeners').toBe(true);
});

test('F1: website setup is removed from account.html and legacy /control UI is gone', async ({ page, request }) => {
  await page.route('**/portal/status', route => route.fulfill({ json: { ready: false } }));
  await page.goto('/account.html', { waitUntil: 'domcontentloaded' });
  await expect(page.locator('#setupPanel')).toHaveCount(0);
  await expect(page.locator('#setupForm')).toHaveCount(0);

  await expectControlRedirectOrRecovery(() => request.get('/control', { maxRedirects: 0 }));
});
