// Support for the real-ticket reconnect audit (reconnect-real-ticket.spec.ts). Everything here runs against the isolated
// stack of stack.sh: the website session, the ticket issuer, the relay and the game login are the product's real code.
// The observer only counts packets and closes sockets; nothing is rewritten and no endpoint is answered by a fixture.
import type { Page, WebSocketRoute } from '@playwright/test';
import { execFile, execFileSync, spawnSync } from 'node:child_process';
import { appendFileSync, existsSync, mkdirSync, readFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { performance } from 'node:perf_hooks';

export const ROOT = process.env.HNMO_RC_ROOT ?? '/home/hnmo/rc';
export const BASE = process.env.BASE_URL ?? 'http://127.0.0.1:8081';
export const HERE = dirname(fileURLToPath(import.meta.url));
export const REPO = resolve(HERE, '../../../..');
export const EVIDENCE = process.env.HNMO_RC_EVIDENCE ?? join(HERE, '..', '..', 'test-results', 'reconnect-real', 'evidence.jsonl');

export interface Who { name: string; password: string }
export const A: Who = { name: process.env.HNMO_E2E_ACCOUNT_A ?? 'test300', password: process.env.HNMO_E2E_PASSWORD_A ?? 'test300' };
export const B: Who = { name: process.env.HNMO_E2E_ACCOUNT_B ?? 'test400', password: process.env.HNMO_E2E_PASSWORD_B ?? 'test400' };

export type Season = 's6' | 's9' | 'arena';
export const now = (): number => performance.now();

/** Fails unless the whole configuration is inside the isolated loopback stack. */
export function preflight(): void {
  const fail = (why: string): never => { throw new Error(`preflight: ${why}`); };
  const url = new URL(BASE);
  if (url.hostname !== '127.0.0.1') fail('BASE_URL host must be 127.0.0.1');
  if (process.env.HNMO_DEVELOPER_HUB !== 'off') fail('HNMO_DEVELOPER_HUB must be off');
  for (const who of [A, B]) if (!/^test\d{1,3}$/.test(who.name) || who.password !== who.name) fail('accounts must be the seeded test accounts (password = name)');
  if (A.name === B.name) fail('accounts A and B must differ');
  if ((process.env.HNMO_RC_DB_PORT ?? '55633') === '55432') fail("the HNMO folder's database port is not the test stack's");
  if (!new URL(process.env.HNMO_RC_API_BASE ?? 'http://127.0.0.1:8095').hostname.startsWith('127.')) fail('Portal:ApiBaseUrl must be loopback');
  const settingsFile = join(ROOT, 'save', 'hnmo-settings.json');
  if (!existsSync(settingsFile)) fail('the stack is not booted (no settings file)');
  const settings = JSON.parse(readFileSync(settingsFile, 'utf8')) as Record<string, unknown>;
  if (settings.DatabaseHost !== '127.0.0.1' || String(settings.DatabasePort) !== (process.env.HNMO_RC_DB_PORT ?? '55633')) fail('database settings are outside the test stack');
  if (!Array.isArray(settings.RelayAllowedHosts) || settings.RelayAllowedHosts.some((host) => host !== '127.0.0.1')) fail('the relay may reach hosts outside loopback');
  if (resolve(ROOT).startsWith(REPO)) fail('the stack folder is inside the repository');
  const health = spawnSync(join(HERE, 'stack.sh'), ['health'], { encoding: 'utf8' });
  if (health.status !== 0) fail(`stack health failed:\n${health.stdout}`);
}

/** Appends a scrubbed evidence line (no cookie, password, key, ticket, URL fragment or payload). */
export function evidence(event: string, data: Record<string, unknown> = {}): void {
  const scrub = (value: unknown): unknown => typeof value === 'string'
    ? value.replace(/(ticket|password|key|cookie|token)([=:"\s]+)[^&\s",]+/gi, '$1$2<removed>').replace(/#\S*/g, '#<removed>')
    : value;
  const clean = Object.fromEntries(Object.entries(data).map(([k, v]) => [k, scrub(v)]));
  mkdirSync(dirname(EVIDENCE), { recursive: true });
  appendFileSync(EVIDENCE, `${JSON.stringify({ sydney: new Date().toLocaleString('sv-SE', { timeZone: 'Australia/Sydney' }), event, ...clean })}\n`);
}

// ---------- the stack ----------
/** Runs stack.sh without blocking the test process (the relay observer lives in it). */
export function stackAsync(...args: string[]): Promise<string> {
  return new Promise((resolveRun, reject) => {
    execFile(join(HERE, 'stack.sh'), args, { encoding: 'utf8', timeout: 12 * 60_000 }, (error, stdout, stderr) => {
      if (error) reject(new Error(`stack.sh ${args[0]} failed: ${(stdout + stderr).slice(-300)}`)); else resolveRun(stdout.trim());
    });
  });
}

export function stack(...args: string[]): string {
  const run = spawnSync(join(HERE, 'stack.sh'), args, { encoding: 'utf8', timeout: 8 * 60_000 });
  if (run.status !== 0) throw new Error(`stack.sh ${args[0]} failed (${run.status}): ${(run.stdout + run.stderr).slice(-300)}`);
  return run.stdout.trim();
}

function psql(sql: string, database = 'hnmo'): string {
  const password = readFileSync(join(ROOT, 'save', 'db-password.txt'), 'utf8').trim();
  return execFileSync('psql', ['-h', '127.0.0.1', '-p', process.env.HNMO_RC_DB_PORT ?? '55633', '-U', 'postgres', '-d', database, '-qAtF', '|', '-c', sql],
    { encoding: 'utf8', env: { ...process.env, PGPASSWORD: password } }).trim();
}

export interface TicketRow { id: number; op: 'issue' | 'take'; hash8: string; login: string; valid: boolean }
/** The shared ticket store's own audit trigger: ticket issued (insert) and ticket taken (delete; valid = not expired). */
export function ticketLog(afterId = 0): TicketRow[] {
  const out = psql(`select id,op,hash8,login_name,valid from public.hnmo_rc_ticket_log where id>${afterId} order by id`);
  return out ? out.split('\n').map((line) => {
    const [id, op, hash8, login, valid] = line.split('|');
    return { id: Number(id), op: op as 'issue' | 'take', hash8, login, valid: valid === 't' };
  }) : [];
}
export function ticketLogMark(): number { return Number(psql('select coalesce(max(id),0) from public.hnmo_rc_ticket_log')); }

export function pidOf(season: Season): number { return Number(readFileSync(join(ROOT, 'pids', `${season}.pid`), 'utf8').trim()); }
const ADMIN_PORT: Record<Season, number> = { s6: 8095, s9: 8096, arena: 8097 };
/** Whether the account is online in that season's program (admin API, with the test key). */
export async function isOnline(season: Season, account: string): Promise<boolean> {
  const key = readFileSync(process.env.HNMO_RC_API_KEY_FILE ?? join(ROOT, 'save', 'api-key.txt'), 'utf8').trim();
  const response = await fetch(`http://127.0.0.1:${ADMIN_PORT[season]}/api/is-online/${account}`, { headers: { 'X-Api-Key': key } });
  if (!response.ok) throw new Error(`is-online ${season} answered ${response.status}`);
  return await response.json() as boolean;
}

// ---------- entering from the website (the spec's helper, as given) ----------
export async function enterFromWebsite(page: Page, baseUrl: string, loginName: string, password: string): Promise<void> {
  const origin = new URL(baseUrl).origin;
  if (new URL(origin).hostname !== '127.0.0.1' || process.env.HNMO_DEVELOPER_HUB !== 'off') {
    throw new Error('Expected isolated loopback stack');
  }
  const headers = { Origin: origin, 'X-HNMO-Session': '1' };
  const session = await page.request.post(origin + '/portal/session', {
    headers, data: { loginName, password }, maxRedirects: 0,
  });
  if (session.status() !== 200) throw new Error('Website session setup failed');
  const cookie = (await page.context().cookies(origin)).find(c => c.name === 'hnmo.website.session');
  if (!cookie?.httpOnly) throw new Error('Expected HttpOnly website session');
  const reply = await page.request.post(origin + '/portal/login-ticket', {
    headers, data: { deviceId: 'hnmo-reconnect-e2e' }, maxRedirects: 0,
  });
  if (reply.status() !== 200) throw new Error('Ticket issuance failed');
  const entry = await reply.json() as { loginName: string; ticket: string; expiresInSeconds: number };
  if (!entry.ticket || entry.loginName?.toLowerCase() !== loginName.toLowerCase() || entry.expiresInSeconds !== 60) {
    throw new Error('Unexpected issuer response');
  }
  const target = new URL('/index.html', origin);
  target.hash = new URLSearchParams({ account: entry.loginName, ticket: entry.ticket }).toString();
  try {
    await page.goto(target.href);
  } catch {
    throw new Error('Game entry navigation failed');
  }
}

/** Another website sign-in in the same browser context (same cookie jar): the website session now belongs to `who`. */
export async function signInWebsiteAs(page: Page, who: Who): Promise<void> {
  const origin = new URL(BASE).origin;
  const response = await page.request.post(origin + '/portal/session', { headers: { Origin: origin, 'X-HNMO-Session': '1' }, data: { loginName: who.name, password: who.password }, maxRedirects: 0 });
  if (response.status() !== 200) throw new Error('Website sign-in failed');
}

// ---------- the observer ----------
export interface SocketRecord { kind: 'game' | 'connect'; port: number; season: Season | '?'; openedAt: number; closedAt?: number; closedBy?: 'test' | 'peer' | 'page'; f5_24: number; f1_01: number }

/** Game server port to season: Season 6.3 listens from 45901, Season 9 100 higher, the Arena 200 higher. */
export function seasonOfPort(port: number): Season | '?' {
  if (port >= 45901 && port < 46001) return 's6';
  if (port >= 46001 && port < 46101) return 's9';
  if (port >= 46101 && port < 46201) return 'arena';
  return '?';
}

/** Passive relay observer: forwards every message unchanged and counts login packets; can cut or block the game transport. */
export class Observer {
  readonly sockets: SocketRecord[] = [];
  /** While true new game connections are closed at once (the network is away); the connect server still answers. */
  away = false;
  refused = 0;
  private readonly live: { rec: SocketRecord; page: WebSocketRoute; server: WebSocketRoute }[] = [];

  async attach(page: Page): Promise<void> {
    await page.routeWebSocket(/\/relay/, (ws) => {
      const url = new URL(ws.url());
      const encrypted = url.searchParams.get('encrypted') === '1';
      const port = Number(url.searchParams.get('port'));
      if (encrypted && this.away) { this.refused++; ws.close(); return; }
      const rec: SocketRecord = { kind: encrypted ? 'game' : 'connect', port, season: encrypted ? seasonOfPort(port) : '?', openedAt: now(), f5_24: 0, f1_01: 0 };
      this.sockets.push(rec);
      const server = ws.connectToServer();
      this.live.push({ rec, page: ws, server });
      ws.onMessage((message) => {
        if (typeof message !== 'string') {
          const bytes = Buffer.from(message);
          if (bytes[0] === 0xc1 && bytes[2] === 0xf5 && bytes[3] === 0x24) rec.f5_24++;
          if ((bytes[0] === 0xc1 || bytes[0] === 0xc3) && bytes[2] === 0xf1 && bytes[3] === 0x01) rec.f1_01++;
        }
        server.send(message);
      });
      server.onMessage((message) => ws.send(message));
      server.onClose(() => { rec.closedAt ??= now(); rec.closedBy ??= 'peer'; ws.close(); });
      ws.onClose(() => { rec.closedAt ??= now(); rec.closedBy ??= 'page'; server.close(); });
    });
  }

  get f5_24(): number { return this.sockets.reduce((n, s) => n + s.f5_24, 0); }
  get f1_01(): number { return this.sockets.reduce((n, s) => n + s.f1_01, 0); }
  get connectStarts(): number[] { return this.sockets.filter((s) => s.kind === 'connect').map((s) => s.openedAt); }
  get games(): SocketRecord[] { return this.sockets.filter((s) => s.kind === 'game'); }
  get liveGames(): SocketRecord[] { return this.live.filter((l) => l.rec.kind === 'game' && l.rec.closedAt === undefined).map((l) => l.rec); }

  /** Cuts the open game transport (both ends) and writes down when. */
  cut(): number {
    const open = this.live.filter((l) => l.rec.kind === 'game' && l.rec.closedAt === undefined);
    for (const l of open) { l.rec.closedAt = now(); l.rec.closedBy = 'test'; void l.server.close(); void l.page.close(); }
    return open.length;
  }
}

// ---------- the ticket request gate ----------
export interface TicketCall { at: number; status: number; heldMs: number }
/** Observes /portal/login-ticket (the real answer is fetched and handed back with its own status and body) and can hold one answer. */
export class TicketGate {
  readonly calls: TicketCall[] = [];
  /** When each request reached the browser's route (before the real answer), so a request that never completes is seen too. */
  readonly starts: number[] = [];
  /** The same moments on the wall clock (Date.now), comparable with a timestamp taken in the page. */
  readonly startsWall: number[] = [];
  heldAt: number | null = null;
  private release: (() => void) | null = null;
  private armed = false;

  async attach(page: Page): Promise<void> {
    await page.route('**/portal/login-ticket', async (route) => {
      const started = now();
      this.starts.push(started);
      this.startsWall.push(Date.now());
      const real = await route.fetch();
      let heldMs = 0;
      if (this.armed) {
        this.armed = false;
        this.heldAt = now();
        await new Promise<void>((resolveHold) => { this.release = resolveHold; });
        heldMs = now() - this.heldAt;
      }
      this.calls.push({ at: started, status: real.status(), heldMs });
      await route.fulfill({ response: real }).catch(() => undefined);
    });
  }
  /** The next answer is held after the server gave it, until release(). */
  arm(): void { this.armed = true; this.heldAt = null; }
  get holding(): boolean { return this.heldAt !== null && this.release !== null; }
  freeNow(): void { const r = this.release; this.release = null; r?.(); }
}
