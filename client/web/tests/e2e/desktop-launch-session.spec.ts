import fs from 'node:fs';
import http from 'node:http';
import crypto from 'node:crypto';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { expect, test, type Page } from '@playwright/test';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const publicDir = path.resolve(__dirname, '..', '..', 'public');

const MIME_TYPES: Readonly<Record<string, string>> = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.mjs': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.svg': 'image/svg+xml',
  '.png': 'image/png',
};

interface IssuedDesktopTicket {
  loginName: string;
  serverId: string;
  season: string;
  used: boolean;
}

interface FixtureServer {
  baseUrl: string;
  desktopTicketRequests: { headers: http.IncomingHttpHeaders; body: Record<string, unknown> }[];
  reset(): void;
  redeem(payload: { loginName: string; ticket: string; serverId: string; season: string }): Promise<{ status: number; body: Record<string, unknown> }>;
  close(): Promise<void>;
}

async function readJsonBody(req: http.IncomingMessage): Promise<Record<string, unknown>> {
  const chunks: Buffer[] = [];
  for await (const chunk of req) chunks.push(Buffer.isBuffer(chunk) ? chunk : Buffer.from(chunk));
  if (chunks.length === 0) return {};
  return JSON.parse(Buffer.concat(chunks).toString('utf8')) as Record<string, unknown>;
}

function parseCookies(header: string | undefined): Record<string, string> {
  const cookies: Record<string, string> = {};
  if (!header) return cookies;
  for (const part of header.split(';')) {
    const eq = part.indexOf('=');
    if (eq > 0) cookies[part.slice(0, eq).trim()] = part.slice(eq + 1).trim();
  }
  return cookies;
}

async function startFixtureServer(): Promise<FixtureServer> {
  const sessions = new Map<string, string>();
  const tickets = new Map<string, IssuedDesktopTicket>();
  const desktopTicketRequests: { headers: http.IncomingHttpHeaders; body: Record<string, unknown> }[] = [];
  let counter = 0;

  const server = http.createServer(async (req, res) => {
    const url = new URL(req.url ?? '/', 'http://127.0.0.1');
    const pathname = url.pathname;
    const json = (status: number, body: unknown, extraHeaders?: http.OutgoingHttpHeaders) => {
      res.writeHead(status, { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store', ...extraHeaders });
      res.end(JSON.stringify(body));
    };

    if (pathname === '/game-name.json') return json(200, { name: 'HNMO Fixture' });
    if (pathname === '/website/settings') return json(200, {});
    if (pathname === '/website/event-alerts') return json(200, { off: true, categories: [] });
    if (pathname === '/portal/status') return json(200, { ready: true });
    if (pathname === '/api/website/launcher-info') {
      return json(200, {
        serverId: 'srv-fixture',
        name: 'HNMO Fixture',
        status: 'online',
        connectPort: 44406,
        seasons: [
          { id: 's6', name: 'Season 6.3', port: 44406, online: true },
          { id: 's9', name: 'Season 9', port: 44506, online: true },
        ],
      });
    }

    const sessionId = parseCookies(req.headers.cookie)['hnmo.website.session'];
    const sessionUser = sessionId ? sessions.get(sessionId) ?? null : null;

    if (pathname === '/portal/session') {
      if (req.method === 'GET') return json(200, { authenticated: sessionUser !== null });
      if (req.method === 'DELETE') {
        if (sessionId) sessions.delete(sessionId);
        return json(200, { authenticated: false }, { 'Set-Cookie': 'hnmo.website.session=; HttpOnly; SameSite=Strict; Path=/; Max-Age=0' });
      }
      if (req.method === 'POST') {
        const body = await readJsonBody(req);
        if (body.loginName !== 'ann' || body.password !== 'secret') return json(401, { error: 'login' });
        const token = crypto.randomBytes(32).toString('hex');
        sessions.set(token, 'ann');
        return json(
          200,
          { loginName: 'ann', accountOnline: false, balances: { wCoinC: 100, wCoinP: 0, goblinPoints: 0 }, vipLevel: 0, characters: [], history: [], page: 0, hasMore: false },
          { 'Set-Cookie': `hnmo.website.session=${token}; HttpOnly; SameSite=Strict; Path=/` },
        );
      }
    }

    if (pathname === '/portal/account/overview') {
      if (req.headers['x-hnmo-session'] !== '1') return json(403, { error: 'forbidden' });
      if (!sessionUser) return json(401, { error: 'login' });
      return json(200, {
        loginName: sessionUser,
        accountOnline: false,
        balances: { wCoinC: 100, wCoinP: 0, goblinPoints: 0 },
        vipLevel: 0,
        characters: [],
        history: [],
        page: 0,
        hasMore: false,
      });
    }

    if (pathname === '/portal/desktop-ticket' && req.method === 'POST') {
      const body = await readJsonBody(req);
      desktopTicketRequests.push({ headers: req.headers, body });
      if (req.headers['x-hnmo-session'] !== '1') return json(403, { error: 'session_header_required' });
      if (!sessionUser) return json(401, { error: 'login' });
      const serverId = typeof body.serverId === 'string' ? body.serverId.trim() : '';
      const season = typeof body.season === 'string' ? body.season.trim() : '';
      if (!serverId || !season) return json(400, { error: 'invalid_request' });
      const ticket = `desktop-ticket-${++counter}`;
      tickets.set(ticket, { loginName: sessionUser, serverId, season, used: false });
      return json(200, { loginName: sessionUser, serverId, season, ticket, expiresInSeconds: 60 });
    }

    if (pathname === '/portal/desktop-ticket/redeem' && req.method === 'POST') {
      const body = await readJsonBody(req);
      const ticket = typeof body.ticket === 'string' ? body.ticket : '';
      const entry = tickets.get(ticket);
      if (!entry || entry.used) return json(401, { error: 'invalid_or_reused' });
      if (body.loginName !== entry.loginName) return json(401, { error: 'wrong_account' });
      if (body.serverId !== entry.serverId) return json(401, { error: 'wrong_server' });
      if (body.season !== entry.season) return json(401, { error: 'wrong_season' });
      entry.used = true;
      return json(200, { ok: true, loginName: entry.loginName, serverId: entry.serverId, season: entry.season, gameTicket: `game-${counter}` });
    }

    if (pathname.startsWith('/portal/') || pathname.startsWith('/website/')) {
      return json(200, { enabled: false, status: 'off', off: true, characters: [], steps: [] });
    }

    const rel = pathname === '/' ? 'account.html' : pathname.replace(/^\/+/, '');
    const full = path.resolve(publicDir, rel);
    if (!full.startsWith(publicDir + path.sep) || !fs.existsSync(full) || fs.statSync(full).isDirectory()) {
      res.writeHead(404);
      res.end('Not found');
      return;
    }
    const ext = path.extname(full).toLowerCase();
    res.writeHead(200, { 'Content-Type': MIME_TYPES[ext] ?? 'application/octet-stream' });
    fs.createReadStream(full).pipe(res);
  });

  await new Promise<void>(resolve => server.listen(0, '127.0.0.1', resolve));
  const address = server.address();
  if (!address || typeof address === 'string') throw new Error('Failed to bind fixture server.');
  const baseUrl = `http://127.0.0.1:${address.port}`;

  return {
    baseUrl,
    desktopTicketRequests,
    reset() {
      sessions.clear();
      tickets.clear();
      desktopTicketRequests.length = 0;
    },
    async redeem(payload) {
      const response = await fetch(`${baseUrl}/portal/desktop-ticket/redeem`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload),
      });
      return { status: response.status, body: await response.json() as Record<string, unknown> };
    },
    close() {
      return new Promise(resolve => {
        server.closeAllConnections();
        server.close(() => resolve());
      });
    },
  };
}

async function captureCustomSchemeLaunches(page: Page): Promise<void> {
  await page.addInitScript(() => {
    const win = window as unknown as {
      __capturedLaunchUrls: string[];
      navigation?: EventTarget;
    };
    win.__capturedLaunchUrls = [];
    win.navigation?.addEventListener('navigate', (event: Event) => {
      const destinationUrl = (event as Event & { destination?: { url?: string } }).destination?.url;
      if (typeof destinationUrl === 'string' && destinationUrl.startsWith('hnmo://')) {
        event.preventDefault();
        win.__capturedLaunchUrls.push(destinationUrl);
      }
    });
  });
}

let fixture: FixtureServer;

test.beforeAll(async () => {
  fixture = await startFixtureServer();
});

test.afterAll(async () => {
  await fixture.close();
});

test.beforeEach(() => {
  fixture.reset();
});

test('signed-in website session mints one-time desktop launch ticket for S6 & S9 without exposing cookie or password', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', error => errors.push(error.message));
  await captureCustomSchemeLaunches(page);

  await page.goto(`${fixture.baseUrl}/account.html`);
  await page.locator('#accountUser').fill('ann');
  await page.locator('#accountSecret').fill('secret');
  await page.locator('#accountSignInButton').click();
  await expect(page.locator('#playSignedIn')).toBeVisible();
  await expect(page.locator('#playLogin')).toBeHidden();

  // HttpOnly cookie must never appear in document.cookie.
  expect(await page.evaluate(() => document.cookie)).not.toContain('hnmo.website.session');

  // 1. S6 Play on desktop button mints ticket from HttpOnly cookie session.
  await page.locator('#playDesktopButton').click();
  await expect.poll(async () => page.evaluate(() => (window as unknown as { __capturedLaunchUrls: string[] }).__capturedLaunchUrls.length), { timeout: 5000 }).toBe(1);

  const s6Uri = await page.evaluate(() => (window as unknown as { __capturedLaunchUrls: string[] }).__capturedLaunchUrls[0]);
  const s6Url = new URL(s6Uri);
  expect(s6Url.protocol).toBe('hnmo:');
  expect(s6Url.searchParams.get('season')).toBe('s6');
  expect(s6Url.searchParams.get('port')).toBe('44406');
  expect(s6Url.searchParams.get('serverId')).toBe('srv-fixture');
  expect(s6Url.searchParams.get('user')).toBe('ann');
  const s6Ticket = s6Url.searchParams.get('ticket');
  expect(s6Ticket).toBeTruthy();
  expect(s6Url.searchParams.has('password')).toBe(false);
  expect(s6Uri).not.toContain('secret');

  expect(fixture.desktopTicketRequests).toHaveLength(1);
  expect(fixture.desktopTicketRequests[0].headers['x-hnmo-session']).toBe('1');
  expect(fixture.desktopTicketRequests[0].body).not.toHaveProperty('loginName');
  expect(fixture.desktopTicketRequests[0].body).not.toHaveProperty('password');

  // Redeem checks + negative controls.
  expect((await fixture.redeem({ loginName: 'bob', ticket: s6Ticket!, serverId: 'srv-fixture', season: 's6' })).status).toBe(401);
  expect((await fixture.redeem({ loginName: 'ann', ticket: s6Ticket!, serverId: 'wrong-srv', season: 's6' })).status).toBe(401);
  expect((await fixture.redeem({ loginName: 'ann', ticket: s6Ticket!, serverId: 'srv-fixture', season: 's9' })).status).toBe(401);
  expect((await fixture.redeem({ loginName: 'ann', ticket: s6Ticket!, serverId: 'srv-fixture', season: 's6' })).status).toBe(200);
  expect((await fixture.redeem({ loginName: 'ann', ticket: s6Ticket!, serverId: 'srv-fixture', season: 's6' })).status).toBe(401);

  // 2. Restored session on S9 launcher return URL mints S9 ticket cleanly without re-login.
  await page.goto(`${fixture.baseUrl}/account.html?from=launcher&season=s9`);
  await expect(page.locator('#backToLauncherButton')).toBeVisible();
  await page.locator('#backToLauncherButton').click();
  await expect.poll(async () => page.evaluate(() => (window as unknown as { __capturedLaunchUrls: string[] }).__capturedLaunchUrls.length)).toBe(1);

  const s9Uri = await page.evaluate(() => (window as unknown as { __capturedLaunchUrls: string[] }).__capturedLaunchUrls[0]);
  const s9Url = new URL(s9Uri);
  expect(s9Url.searchParams.get('season')).toBe('s9');
  expect(s9Url.searchParams.get('port')).toBe('44506');
  expect(s9Url.searchParams.get('user')).toBe('ann');
  const s9Ticket = s9Url.searchParams.get('ticket');
  expect(s9Ticket).toBeTruthy();
  expect(s9Ticket).not.toBe(s6Ticket);
  expect(s9Url.searchParams.has('password')).toBe(false);
  expect((await fixture.redeem({ loginName: 'ann', ticket: s9Ticket!, serverId: 'srv-fixture', season: 's6' })).status).toBe(401);
  expect((await fixture.redeem({ loginName: 'ann', ticket: s9Ticket!, serverId: 'srv-fixture', season: 's9' })).status).toBe(200);

  expect(errors).toEqual([]);
});

test('signed-out click after logout skips /portal/desktop-ticket cleanly without leaking previous credentials', async ({ page }) => {
  await captureCustomSchemeLaunches(page);
  await page.goto(`${fixture.baseUrl}/account.html`);
  await page.locator('#accountUser').fill('ann');
  await page.locator('#accountSecret').fill('secret');
  await page.locator('#accountSignInButton').click();
  await expect(page.locator('#accountLogout')).toBeVisible();

  await page.locator('#accountLogout').click();
  await expect(page.locator('#accountLoginPanel')).toBeVisible();

  // Trigger launchDesktopAsync directly while signed out (simulating stale tab / direct click).
  await page.evaluate(() => {
    for (const id of ['accountDashboard', 'accountPanels', 'account-overview', 'play']) {
      const el = document.getElementById(id);
      if (el) el.hidden = false;
    }
  });
  await page.locator('#playDesktopButton').click();
  await expect.poll(async () => page.evaluate(() => (window as unknown as { __capturedLaunchUrls: string[] }).__capturedLaunchUrls.length), { timeout: 5000 }).toBe(1);

  const uri = await page.evaluate(() => (window as unknown as { __capturedLaunchUrls: string[] }).__capturedLaunchUrls[0]);
  const parsed = new URL(uri);
  expect(parsed.searchParams.has('user')).toBe(false);
  expect(parsed.searchParams.has('ticket')).toBe(false);
  expect(fixture.desktopTicketRequests).toHaveLength(0);
});
