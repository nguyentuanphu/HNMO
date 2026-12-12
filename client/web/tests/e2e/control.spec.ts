import { expect, test } from '@playwright/test';
import { execFileSync, spawn, type ChildProcessWithoutNullStreams } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import zlib from 'node:zlib';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const BRIDGE_DIR = path.resolve(__dirname, '../../bridge');
const PUBLIC_DIR = path.resolve(__dirname, '../../public');

test.describe('/control page logs, retention, backups, and disk usage', () => {
  test('renders disk usage, searches active + gzipped logs, saves settings, backs up and restores in EN + VI', async ({ page }) => {
    const tmpSave = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-control-e2e-'));
    const logsDir = path.join(tmpSave, 'logs');
    fs.mkdirSync(logsDir, { recursive: true });
    fs.writeFileSync(path.join(logsDir, 'server.log'), 'live-line: Server ready on port 55901\n', 'utf8');
    fs.writeFileSync(path.join(logsDir, 'database.log'), 'db-line: PostgreSQL checkpoint complete\n', 'utf8');
    fs.writeFileSync(
      path.join(logsDir, 'server.2026-11-15.1.log.gz'),
      zlib.gzipSync(Buffer.from('archived-line: Player Alice traded item\n', 'utf8')),
    );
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
      { cwd: BRIDGE_DIR },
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
      for (const endpoint of ['/api/control/status', '/api/control/ports', '/api/control/update']) {
        expect((await fetch(`${base}${endpoint}`)).status, `${endpoint} without token`).toBe(403);
        expect((await fetch(`${base}${endpoint}`, {
          headers: { 'X-HNMO-Host-Token': '0'.repeat(64) },
        })).status, `${endpoint} with wrong token`).toBe(403);
        expect((await fetch(`${base}${endpoint}`, {
          headers: { 'X-HNMO-Host-Token': hostToken, 'X-Forwarded-For': '203.0.113.5' },
        })).status, `${endpoint} through proxy`).toBe(403);
      }

      page.on('dialog', (dialog) => { void dialog.accept(); });
      await page.route('**/api/control/host-account', route => route.fulfill({
        json: { adminReachable: false, needsFirstAccount: false, databaseReady: true, setupComplete: true },
      }));

      // Opening /control without the #host secret fails closed and shows the host sign-in notice.
      await page.goto(`${base}/control`, { waitUntil: 'domcontentloaded' });
      await expect(page.locator('#hostSignIn')).toBeVisible();

      // Navigate away first so #host=<secret> triggers a fresh document load rather than an in-page hash jump.
      await page.goto('about:blank');
      await page.goto(`${base}/control#host=${hostToken}`, { waitUntil: 'domcontentloaded' });
      await expect(page.locator('#diskSummary')).toContainText('Drive (');
      await expect(page.locator('#hostSignIn')).toHaveCount(0);
      expect(new URL(page.url()).hash).toBe('');

      // Help toggle and EN/VI language switch
      await page.click('#helpBtn');
      await expect(page.locator('#helpBox')).toBeVisible();
      await page.click('#langVi');
      await expect(page.locator('[data-i18n="title"]')).toHaveText('Bảng điều khiển HNMO');
      await page.click('#langEn');

      // Log search across both active and gzipped logs
      await page.fill('#logSearch', 'archived-line');
      await page.click('#btnLogSearch');
      await expect(page.locator('#logOutput')).toContainText('Player Alice traded item');

      // Save retention settings and verify persisted to host-settings.json
      await page.fill('#cfgMaxLogDays', '30');
      await page.click('#btnSaveMaint');
      await expect(page.locator('#statusMsg')).toContainText('Retention settings saved');
      const savedSettings = JSON.parse(fs.readFileSync(path.join(tmpSave, 'host-settings.json'), 'utf8'));
      expect(savedSettings.Maintenance.MaxLogDays).toBe(30);

      // Backup now, mutate state file, then restore via UI button (a backup of this folder: no identity question)
      fs.writeFileSync(path.join(tmpSave, 'install-id'), '0123456789abcdef0123456789abcdef', 'utf8');
      await expect(page.getByText('Keep backup files private')).toBeVisible();
      await page.click('#btnBackup');
      await expect(page.locator('#backupRows tr')).toHaveCount(1);
      fs.writeFileSync(path.join(tmpSave, 'hnmo-state.json'), '{"corrupted":true}', 'utf8');
      await page.locator('#backupRows button[data-restore]').first().click();
      await expect(page.locator('#statusMsg')).toContainText('restored');
      expect(fs.readFileSync(path.join(tmpSave, 'hnmo-state.json'), 'utf8')).toContain('"before"');
      await expect(page.locator('#restoreIdDialog')).not.toBeVisible();

      // The same backup seen from another folder (another install id): the host picks the identity, nothing pre-selected.
      fs.writeFileSync(path.join(tmpSave, 'install-id'), 'fedcba9876543210fedcba9876543210', 'utf8');
      fs.writeFileSync(path.join(tmpSave, 'hnmo-state.json'), '{"corrupted":true}', 'utf8');
      await page.locator('#backupRows button[data-restore]').first().click();
      const idDialog = page.locator('#restoreIdDialog');
      await expect(idDialog).toBeVisible();
      await expect(idDialog.locator('input[name="installId"]:checked')).toHaveCount(0);
      await expect(page.locator('#restoreIdConfirm')).toBeDisabled();
      await idDialog.locator('input[value="keepThisFolder"]').check();
      await expect(page.locator('#restoreIdConfirm')).toBeEnabled();
      await page.locator('#restoreIdConfirm').click();
      await expect(idDialog).not.toBeVisible();
      const restoreLog = path.join(tmpSave, 'logs', 'restore.log');
      await expect.poll(() => (fs.existsSync(restoreLog) ? fs.readFileSync(restoreLog, 'utf8') : '')).toContain("keep this folder's install id");
      await expect(page.locator('#statusMsg')).toContainText('restored');
      expect(fs.readFileSync(path.join(tmpSave, 'hnmo-state.json'), 'utf8')).toContain('"before"');
      expect(fs.readFileSync(path.join(tmpSave, 'install-id'), 'utf8')).toBe('fedcba9876543210fedcba9876543210');
    } finally {
      child.kill();
      await new Promise((r) => setTimeout(r, 200));
      try { fs.rmSync(tmpSave, { recursive: true, force: true }); } catch {}
    }
  });
});

for (const [language, disk, log, backup, error] of [
  ['de', 'Laufwerk', 'Alle Protokolle', 'Sicherung erstellt: fictional.zip', 'Das Startprogramm ist deaktiviert.'],
  ['zh-CN', '磁盘', '所有日志', '已创建备份：fictional.zip', '启动器已禁用。'],
]) {
  test(`control runtime messages stay localized in ${language}`, async ({ page }) => {
    await page.route('**/api/control/host-account', route => route.fulfill({
      json: { adminReachable: false, needsFirstAccount: false, databaseReady: true, setupComplete: true },
    }));
    await page.route('**/api/control/status', route => route.fulfill({ json: {
      disk: { driveRoot: '/', isLowDisk: true, lowDiskWarningMb: 64 },
      backups: [],
      crashWatch: {
        unacknowledgedCount: 1,
        incidents: [{ occurredAtSydney: '2026-11-24 22:01', exitCode: 17, autoRestarted: true, delaySeconds: 12 }],
      },
    } }));
    await page.route('**/api/control/logs?*', route => route.fulfill({ json: { files: [], lines: [] } }));
    await page.route('**/api/control/backup', route => route.fulfill({ json: { fileName: 'fictional.zip' } }));
    await page.route('**/api/control/start', route => route.fulfill({
      status: 400, json: { message: 'Launcher is disabled.', messageKey: 'launcherDisabled' },
    }));

    await page.goto(`/control?lang=${language}`);
    await expect(page.locator('html')).toHaveAttribute('lang', language);
    await expect(page.locator('#diskSummary')).toContainText(disk);
    await expect(page.locator('#crashBannerDetail')).toContainText(/17.*12/);
    await expect(page.locator('#logFileSelect option').first()).toHaveText(log);
    await page.locator('#btnBackup').click();
    await expect(page.locator('#statusMsg')).toHaveText(backup);
    await page.locator('#btnStart').click();
    await expect(page.locator('#statusMsg')).toContainText(error);
  });
}

test('launcher serves the full console only inside its primary local admin origin', async ({ page, request }) => {
  const consolePage = '/control/console';
  expect((await request.get(consolePage)).status()).toBe(403);
  expect((await request.get('/control.html')).status()).toBe(404);
  expect((await request.get('/control-recovery.html')).status()).toBe(404);

  const frame = { 'Sec-Fetch-Dest': 'iframe', Referer: 'http://127.0.0.1:8095/' };
  const accepted = await request.get(consolePage, { headers: frame });
  expect(accepted.status()).toBe(200);
  expect(accepted.headers()['content-security-policy']).toContain('frame-ancestors http://127.0.0.1:8095');
  expect(await accepted.text()).toContain('btnCheckPorts');
  expect((await request.get(consolePage, {
    headers: { ...frame, Referer: 'http://127.0.0.1:8096/' },
  })).status()).toBe(403);
  expect((await request.get(consolePage, {
    headers: { ...frame, 'X-Forwarded-For': '192.0.2.1' },
  })).status()).toBe(403);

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
  // The five host ports first, then each running Realm's effective endpoints (bridge readiness, 68642d928):
  // "<realm> <ConnectServer|GameServer|ChatServer>[ <id>][ bridge]".
  expect(services.slice(0, 5)).toEqual(['web', 'admin', 'game', 'classic', 'database']);
  for (const service of services.slice(5)) expect(service).toMatch(/^(s6|s9|arena) (ConnectServer|GameServer|ChatServer)( \d+)?( bridge)?$/);
  expect(services.slice(5).some(service => service.endsWith(' bridge')), 'the Realm endpoints include their bridge listeners').toBe(true);

  // Real browser console holding the secret via #host claims its cookie and drives status/update/ports.
  await page.route('**/api/control/host-account', route => route.fulfill({
    json: { adminReachable: false, needsFirstAccount: false, databaseReady: true, setupComplete: true },
  }));
  await page.goto(`/control#host=${hostToken}`, { waitUntil: 'domcontentloaded' });
  await page.click('#btnCheckPorts');
  await expect(page.locator('#portInfo')).toContainText('44406');
  await expect(page.locator('#hostSignIn')).toHaveCount(0);
});

test('F1: website setup is removed from account.html and lives on /control with EN + VI and rotate', async ({ page }) => {
  await page.route('**/portal/status', route => route.fulfill({ json: { ready: false } }));
  await page.goto('/account.html', { waitUntil: 'domcontentloaded' });
  await expect(page.locator('#setupPanel')).toHaveCount(0);
  await expect(page.locator('#setupForm')).toHaveCount(0);

  const tokenFile = path.resolve(BRIDGE_DIR, '../save/host-setup.token');
  const hostToken = (process.env.HNMO_HOST_SETUP_TOKEN ?? (fs.existsSync(tokenFile) ? fs.readFileSync(tokenFile, 'utf8') : '')).trim();
  expect(hostToken).toMatch(/^[0-9a-f]{64}$/);

  let ready = false;
  const setupRequests: { apiKey?: string; rotate?: string }[] = [];
  await page.unroute('**/portal/status');
  await page.route('**/portal/status', route => route.fulfill({ json: { ready } }));
  await page.route('**/portal/setup', async route => {
    const body = route.request().postDataJSON() as { apiKey?: string; rotate?: string };
    setupRequests.push(body);
    if (body.apiKey === 'bad-key') {
      await route.fulfill({ status: 400, json: { error: 'The game server refused this key (Unauthorized).' } });
      return;
    }
    ready = true;
    await route.fulfill({ json: { saved: true } });
  });
  await page.route('**/api/control/host-account', route => route.fulfill({
    json: { adminReachable: false, needsFirstAccount: false, databaseReady: true, setupComplete: true },
  }));

  await page.goto('about:blank');
  await page.goto(`/control#host=${hostToken}`, { waitUntil: 'domcontentloaded' });
  await page.click('#langEn');
  await expect(page.locator('#websiteConnectionCard')).toBeVisible();
  await expect(page.locator('#wcStatusText')).toHaveText('Not connected');
  await page.locator('#websiteConnectionCard').screenshot({ path: 'test-results/f1-control-not-connected-en.png' });

  await page.fill('#wcApiKey', 'bad-key');
  await page.click('#wcSubmit');
  await expect(page.locator('#wcMessage')).toContainText('The game server refused this key');

  await page.fill('#wcApiKey', 'valid-key-123');
  await page.click('#wcSubmit');
  await expect(page.locator('#wcMessage')).toContainText('Saved. Registration is ready.');
  await expect(page.locator('#wcStatusText')).toHaveText('Connected');
  await expect(page.locator('#btnWcReplace')).toBeVisible();

  await page.click('#btnWcReplace');
  await expect(page.locator('#wcSetupBox')).toBeVisible();
  await page.fill('#wcApiKey', 'rotated-key-456');
  await page.click('#wcSubmit');
  expect(setupRequests.at(-1)).toEqual({ apiKey: 'rotated-key-456', rotate: 'true' });

  await page.click('#langVi');
  await expect(page.locator('#wcStatusText')).toHaveText('Đã kết nối');
  await expect(page.locator('#btnWcReplace')).toHaveText('Thay khóa');
  await page.locator('#websiteConnectionCard').screenshot({ path: 'test-results/f1-control-connected-vi.png' });
});

test('F2: host account setup requires reading and accepting the developer disclaimer in EN + VI', async ({ page }) => {
  const tokenFile = path.resolve(BRIDGE_DIR, '../save/host-setup.token');
  const hostToken = (process.env.HNMO_HOST_SETUP_TOKEN ?? (fs.existsSync(tokenFile) ? fs.readFileSync(tokenFile, 'utf8') : '')).trim();
  expect(hostToken).toMatch(/^[0-9a-f]{64}$/);

  let postedBody: Record<string, unknown> | null = null;
  await page.route('**/api/control/host-account', async route => {
    if (route.request().method() === 'POST') {
      postedBody = route.request().postDataJSON() as Record<string, unknown>;
      await route.fulfill({ status: 400, json: { status: 'InvalidName' } });
      return;
    }
    await route.fulfill({ json: { adminReachable: true, needsFirstAccount: true, databaseReady: true } });
  });

  await page.goto('about:blank');
  await page.goto(`/control#host=${hostToken}`, { waitUntil: 'domcontentloaded' });
  await page.click('#langEn');
  await expect(page.locator('#hostAccountCard')).toBeVisible();
  await expect(page.locator('#haDisclaimerBox')).toContainText('HNMO Developments only develops the HNMO software.');
  await expect(page.locator('#haSubmit')).toBeDisabled();
  await page.locator('#hostAccountCard').screenshot({ path: 'test-results/f2-host-account-en.png' });

  await page.click('#langVi');
  await expect(page.locator('#haDisclaimerBox')).toContainText('HNMO Developments chỉ phát triển phần mềm HNMO.');
  await expect(page.locator('#haSubmit')).toBeDisabled();
  await page.locator('#hostAccountCard').screenshot({ path: 'test-results/f2-host-account-vi.png' });

  await page.fill('#haEmail', 'host@example.com');
  await page.fill('#haPassword', 'very-strong-host-pass');
  await page.fill('#haConfirm', 'very-strong-host-pass');
  await page.check('#haDisclaimerCheck');
  await expect(page.locator('#haSubmit')).toBeEnabled();
  await page.click('#haSubmit');

  await expect.poll(() => postedBody).not.toBeNull();
  expect(postedBody).toMatchObject({ disclaimerAccepted: true, disclaimerVersion: '2026-12-10' });
});
