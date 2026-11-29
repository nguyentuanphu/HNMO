// Reconnect with real one-time tickets (PR 463 audit). The website session, the ticket issuer (/portal/login-ticket ->
// WebsiteLoginTicketController -> WebLoginTicketStore + the PostgreSQL shared store), the relay and the game login
// (HnmoTicketLogin, F5 24) are the product's code on the isolated stack of stack.sh. The only things done to it are
// counting packets (Observer), closing the open game sockets or refusing new ones (network loss), killing and starting
// a game server program (restart), and holding a real ticket answer for a while (TicketGate). No answer is made up.
import { test, expect, type Page } from '@playwright/test';
import {
  A, B, BASE, Observer, TicketGate, enterFromWebsite, evidence, isOnline, now, pidOf, preflight, seasonOfPort,
  signInWebsiteAs, stack, stackAsync, ticketLog, ticketLogMark, type Season, type Who,
} from './support.js';

type Win = Window & { __game: { hero?: { name: string } | null; connection?: { closed: boolean } }; __viewerReady?: boolean; __beforeDrop?: boolean };
const SEASONS: Season[] = ['s6', 's9', 'arena'];

test.beforeAll(() => { preflight(); });

interface Run { page: Page; obs: Observer; gate: TicketGate }

async function start(page: Page): Promise<Run> {
  const obs = new Observer();
  const gate = new TicketGate();
  await obs.attach(page);
  await gate.attach(page);
  return { page, obs, gate };
}

/** Website session, real ticket, the server of that season's column, the character, and the world. Returns the hero's name. */
async function enter(run: Run, who: Who, column: Season, serverIndex = 0, characterIndex = 0): Promise<string> {
  const { page } = run;
  await page.goto('about:blank'); // a new document: a hash-only navigation would not run the ticket entry again
  await enterFromWebsite(page, BASE, who.name, who.password);
  await page.waitForSelector('#servers .choice', { state: 'attached', timeout: 120_000 });
  await page.locator(`#servers .season-${column} .choice`).nth(serverIndex).click();
  await page.waitForSelector('#characters .choice', { state: 'attached', timeout: 120_000 });
  await page.locator('#characters .choice').nth(characterIndex).click();
  await page.waitForFunction(() => (window as unknown as Win).__viewerReady, null, { timeout: 240_000 });
  return page.evaluate(() => (window as unknown as Win).__game.hero?.name ?? '');
}

/** At the server choice (after Cancel's reload): picks Season 6.3's first server, which is where the ticket in the address is redeemed. */
async function pickServerAfterReload(page: Page, column: Season = 's6'): Promise<void> {
  await page.locator(`#servers .season-${column} .choice`).nth(0).click();
  await page.waitForSelector('#characters .choice', { state: 'attached', timeout: 120_000 });
}

async function dropMarker(page: Page): Promise<void> { await page.evaluate(() => { (window as unknown as Win).__beforeDrop = true; }); }

/** Back in the world after the reload: the same hero, no pending drop marker. */
async function waitBack(page: Page, hero: string, timeout = 8 * 60_000): Promise<void> {
  await page.waitForFunction((name) => {
    const w = window as unknown as Win;
    return !w.__beforeDrop && w.__viewerReady === true && w.__game.hero?.name === name;
  }, hero, { timeout });
}

async function chat(page: Page): Promise<string> {
  return page.evaluate(() => (window as unknown as { __game: { chat: { entries: { text: string }[] } } }).__game.chat.entries.map((line) => line.text).join('\n'));
}

/** Leaves nothing online: the admin API's own disconnect, for the two fixture accounts in every season's program. */
async function cleanOnline(): Promise<void> {
  const key = (await import('node:fs')).readFileSync(process.env.HNMO_RC_API_KEY_FILE ?? '/home/hnmo/rc/save/api-key.txt', 'utf8').trim();
  const ports: Record<Season, number> = { s6: 8095, s9: 8096, arena: 8097 };
  for (const season of SEASONS) for (const who of [A, B]) {
    if (await isOnline(season, who.name).catch(() => false)) {
      await fetch(`http://127.0.0.1:${ports[season]}/api/players/${who.name}/disconnect`, { method: 'POST', headers: { 'X-Api-Key': key } }).catch(() => undefined);
    }
  }
  const until = now() + 60_000;
  while (now() < until) {
    const flags = await Promise.all(SEASONS.flatMap((season) => [A, B].map((who) => isOnline(season, who.name).catch(() => false))));
    if (!flags.some(Boolean)) return;
    await new Promise((resolve) => setTimeout(resolve, 2000));
  }
}

test.beforeEach(async () => { await cleanOnline(); await stackAsync('start-game', 's6'); });
test.afterEach(async () => { await cleanOnline(); });

const seasonOf = (obs: Observer): Season | '?' => obs.games.at(-1)?.season ?? '?';

/** Samples the box's countdown text with the Node clock (the box is in a shadow root: locators see it). */
function sampleCountdown(page: Page): { ticks: { at: number; text: string }[]; stop: () => void } {
  const ticks: { at: number; text: string }[] = [];
  let stopped = false;
  void (async () => {
    let last = '';
    while (!stopped) {
      const text = await page.locator('.reconnect-dialog #rc_countdown').textContent({ timeout: 500 }).catch(() => null);
      if (text !== null && text !== last) { last = text; ticks.push({ at: now(), text }); }
      await new Promise((resolve) => setTimeout(resolve, 150));
    }
  })();
  return { ticks, stop: () => { stopped = true; } };
}

test('1. baseline and network loss: backoff, then a new real ticket is redeemed (F5 24) and the same hero comes back', async ({ page }) => {
  const run = await start(page);
  const { obs, gate } = run;
  const mark0 = ticketLogMark();
  const hero = await enter(run, A, 's6', 0, 0);
  const seasonBefore = seasonOf(obs);
  const entryTakes = ticketLog(mark0).filter((row) => row.op === 'take' && row.valid && row.login === A.name).length;
  evidence('1.entered', { hero, season: seasonBefore, f5_24: obs.f5_24, f1_01: obs.f1_01, entryTakes });
  expect(obs.f5_24, 'one F5 24 for the entry').toBe(1);
  expect(entryTakes, 'the server took exactly one valid ticket for the entry').toBe(1);

  // How late this page's own 1 s timers run while it draws the world (software WebGL): the countdown is 1 s timers in a row.
  const timer = await page.evaluate(async () => {
    const lengths: number[] = [];
    for (let i = 0; i < 5; i++) { const t = performance.now(); await new Promise((resolve) => setTimeout(resolve, 1000)); lengths.push(performance.now() - t); }
    return lengths;
  });
  const timerRatio = timer.reduce((a, b) => a + b, 0) / (timer.length * 1000);
  evidence('1.page_timer', { oneSecondTimerMsEach: timer.map(Math.round), ratio: +timerRatio.toFixed(2) });
  await dropMarker(page);
  const mark1 = ticketLogMark();
  const f5Before = obs.f5_24;
  obs.away = true;
  const cutAt = now();
  const cut = obs.cut();
  evidence('1.cut', { sockets: cut });
  expect(cut, 'the open game transport was cut').toBeGreaterThan(0);
  const sampler = sampleCountdown(page);
  await expect(page.locator('.reconnect-dialog #panel')).toBeVisible({ timeout: 30_000 });
  // Five tries: waits 0, 2, 4, 8, 16 seconds (probes of a refused socket end by their own 6 s timer).
  await expect.poll(() => obs.connectStarts.filter((t) => t > cutAt).length, { timeout: 10 * 60_000, intervals: [1000] }).toBeGreaterThanOrEqual(5);
  const starts = obs.connectStarts.filter((t) => t > cutAt);
  const ticksSnapshot = [...sampler.ticks];
  const issuedWhileAway = ticketLog(mark1).filter((row) => row.op === 'issue').length;
  obs.away = false;
  await waitBack(page, hero);
  sampler.stop();

  // Backoff: wait n = from the first countdown of the wait to the next try's start; the probe = from a try's start to that first countdown.
  const expected = [0, 2, 4, 8, 16];
  const rows = starts.slice(0, 5).map((start, n) => {
    const previous = n === 0 ? cutAt : starts[n - 1];
    const firstTick = ticksSnapshot.find((tick) => tick.at > previous && /Retrying in/.test(tick.text));
    return { n, expectedWaitS: expected[n], sinceCutS: +((start - cutAt) / 1000).toFixed(2), waitS: n === 0 || !firstTick ? null : +((start - firstTick.at) / 1000).toFixed(2), probeS: firstTick && n > 0 ? +((firstTick.at - previous) / 1000).toFixed(2) : null };
  });
  evidence('1.backoff', { rows });
  // Never shorter than the nominal wait; never longer than the nominal wait stretched by this page's own timer lateness (+2 s).
  for (const row of rows.slice(1)) {
    expect(row.waitS, `wait ${row.n} measured`).not.toBeNull();
    expect(row.waitS!, `wait ${row.n} is not shorter than ${row.expectedWaitS} s`).toBeGreaterThanOrEqual(row.expectedWaitS - 1);
    expect(row.waitS!, `wait ${row.n} is within ${row.expectedWaitS} s x timer lateness ${timerRatio.toFixed(2)} + 2 s`).toBeLessThanOrEqual(row.expectedWaitS * Math.max(1, timerRatio) + 2);
  }
  expect(issuedWhileAway, 'no ticket is requested while the game server is away').toBe(0);

  const log = ticketLog(mark1);
  const issues = log.filter((row) => row.op === 'issue');
  const takes = log.filter((row) => row.op === 'take' && row.valid);
  evidence('1.back', { f5_24_after: obs.f5_24 - f5Before, f1_01: obs.f1_01, issues: issues.length, validTakes: takes.length, season: seasonOf(obs), ticketCalls: gate.calls.map((c) => c.status) });
  expect(obs.f5_24 - f5Before, 'one F5 24 for the reconnect').toBe(1);
  expect(obs.f1_01, 'no password login packet ever').toBe(0);
  expect(issues.length).toBe(1);
  expect(takes.map((t) => t.login)).toEqual([A.name]);
  expect(takes[0].hash8, 'the redeemed ticket is the one issued for this reconnect').toBe(issues[0].hash8);
  expect(seasonOf(obs)).toBe(seasonBefore);
  expect(await chat(page)).toContain('Reconnected: the connection to the server was lost.');
  expect(await page.evaluate(() => location.hash)).toBe('');
  expect(await page.evaluate(() => sessionStorage.getItem('hnmo.reconnect'))).toBeNull();
  await expect(page.locator('.reconnect-dialog')).toHaveCount(0);
  expect([await isOnline('s6', A.name), await isOnline('s9', A.name), await isOnline('arena', A.name)]).toEqual([true, false, false]);
});

test('2. server restart: the game program is killed, tries go on, a new process takes a new real ticket', async ({ page }) => {
  test.setTimeout(20 * 60_000);
  const run = await start(page);
  const { obs } = run;
  const hero = await enter(run, A, 's6', 0, 0);
  const pidBefore = pidOf('s6');
  await dropMarker(page);
  const mark = ticketLogMark();
  const f5Before = obs.f5_24;
  const cutAt = now();
  await stackAsync('stop-game', 's6');
  evidence('2.stopped', { pidBefore });
  await expect(page.locator('.reconnect-dialog #panel')).toBeVisible({ timeout: 60_000 });
  await expect.poll(() => obs.connectStarts.filter((t) => t > cutAt).length, { timeout: 5 * 60_000, intervals: [1000] }).toBeGreaterThanOrEqual(3);
  const triesWhileDown = obs.connectStarts.filter((t) => t > cutAt).length;
  expect(await page.locator('.reconnect-dialog').count()).toBe(1);
  const restarted = await stackAsync('start-game', 's6');
  const pidAfter = pidOf('s6');
  evidence('2.restarted', { pidBefore, pidAfter, triesWhileDown, note: restarted.slice(0, 80) });
  expect(pidAfter, 'a new process').not.toBe(pidBefore);
  await waitBack(page, hero, 10 * 60_000);
  const log = ticketLog(mark);
  evidence('2.back', { f5_24_after: obs.f5_24 - f5Before, f1_01: obs.f1_01, issues: log.filter((r) => r.op === 'issue').length, validTakes: log.filter((r) => r.op === 'take' && r.valid).length, season: seasonOf(obs) });
  expect(obs.f5_24 - f5Before).toBeGreaterThanOrEqual(1);
  expect(obs.f1_01).toBe(0);
  const takes = log.filter((r) => r.op === 'take' && r.valid);
  expect(takes.length, 'one valid redeem for the come-back').toBe(1);
  expect(takes[0].login).toBe(A.name);
  expect(await chat(page)).toContain('Reconnected: the connection to the server was lost.');
  expect([await isOnline('s6', A.name), await isOnline('s9', A.name), await isOnline('arena', A.name)], 'one game session, in the restarted program').toEqual([true, false, false]);
});

test('3. account change: the website session becomes B while A plays; after a drop B never resumes A\'s plan; Cancel goes to the server choice for B', async ({ page }) => {
  test.setTimeout(15 * 60_000);
  const run = await start(page);
  const { obs } = run;
  const hero = await enter(run, A, 's6', 0, 0);
  await signInWebsiteAs(page, B);
  const mark = ticketLogMark();
  const f5Before = obs.f5_24;
  await dropMarker(page);
  obs.cut();
  await expect(page.locator('.reconnect-dialog #panel')).toBeVisible({ timeout: 30_000 });
  // The server is up: each try probes, asks for a ticket, gets B's, refuses it (not A's) and goes on.
  try {
    await expect.poll(() => ticketLog(mark).filter((r) => r.op === 'issue').length, { timeout: 4 * 60_000, intervals: [1000] }).toBeGreaterThanOrEqual(2);
  } catch (error) {
    evidence('3.diagnostic', { connectStarts: obs.connectStarts.length, gameSockets: obs.games.length, ticketCalls: run.gate.calls.map((c) => c.status), countdown: await page.locator('.reconnect-dialog #rc_countdown').textContent().catch(() => null), step: await page.locator('.reconnect-dialog #rc_step').textContent().catch(() => null) });
    throw error;
  }
  const mid = ticketLog(mark);
  evidence('3.while_trying', { issues: mid.filter((r) => r.op === 'issue').map((r) => r.login), takes: mid.filter((r) => r.op === 'take').length, f5_24_extra: obs.f5_24 - f5Before, f1_01: obs.f1_01 });
  expect(mid.filter((r) => r.op === 'issue').every((r) => r.login === B.name), 'tickets were issued for B only').toBe(true);
  expect(obs.f5_24 - f5Before, 'no F5 24 while only B\'s tickets are at hand').toBe(0);
  expect(await page.locator('.reconnect-dialog').count()).toBe(1);
  expect(await page.evaluate(() => (window as unknown as Win).__game.hero?.name ?? null), 'still A\'s page, not resumed').toBe(hero);
  const planWhileTrying = await page.evaluate(() => sessionStorage.getItem('hnmo.reconnect') !== null);
  evidence('3.plan_storage', { planInSessionStorageWhileTrying: planWhileTrying });

  await Promise.all([page.waitForEvent('load', { timeout: 60_000 }), page.locator('.reconnect-dialog #cancel').click()]);
  await page.waitForSelector('#servers .choice', { state: 'attached', timeout: 120_000 });
  const f5AtChoice = obs.f5_24 - f5Before;
  await pickServerAfterReload(page);
  const log = ticketLog(mark);
  const valid = log.filter((r) => r.op === 'take' && r.valid);
  evidence('3.cancelled', { f5_24_at_server_choice: f5AtChoice });
  evidence('3.cancelled_after_pick', { f5_24_extra: obs.f5_24 - f5Before, f1_01: obs.f1_01, validTakes: valid.map((r) => r.login), plan: await page.evaluate(() => sessionStorage.getItem('hnmo.reconnect')) });
  expect(valid.map((r) => r.login), 'the only redeem is B\'s server-choice login').toEqual([B.name]);
  expect(obs.f5_24 - f5Before).toBe(1);
  expect(await page.evaluate(() => sessionStorage.getItem('hnmo.reconnect')), 'A\'s plan is cleared').toBeNull();
  expect(await page.evaluate(() => (window as unknown as Win).__viewerReady ?? false)).toBe(false);
  expect(obs.f1_01).toBe(0);
  expect(await isOnline('s6', A.name), 'A is not resumed').toBe(false);
  expect(f5AtChoice, 'the ticket in the address is redeemed when the server is picked, not before').toBe(0);
  expect(await isOnline('s6', B.name), 'B is logged in at the character list').toBe(true);
});

test('4. Cancel while the ticket answer is held: the attempt is dropped, no F5 24 for it; latency on release and on the 15 s timeout', async ({ page }) => {
  test.setTimeout(15 * 60_000);
  const run = await start(page);
  const { obs, gate } = run;
  const hero = await enter(run, A, 's6', 0, 0);
  void hero;
  // (a) answer held, Cancel pressed, then the real answer released.
  const mark = ticketLogMark();
  const f5Before = obs.f5_24;
  gate.arm();
  await dropMarker(page);
  obs.cut();
  await expect.poll(() => gate.holding, { timeout: 90_000, intervals: [200] }).toBe(true);
  const heldIssue = ticketLog(mark).filter((r) => r.op === 'issue');
  expect(heldIssue.length, 'the held ticket is already issued by the server').toBe(1);
  const clickAt = now();
  await page.locator('.reconnect-dialog #cancel').click();
  await page.waitForTimeout(3000);
  const boxStillThere = await page.locator('.reconnect-dialog').count();
  const releaseAt = now();
  gate.freeNow();
  await page.waitForEvent('load', { timeout: 60_000 });
  const loadAt = now();
  await page.waitForSelector('#servers .choice', { state: 'attached', timeout: 120_000 });
  const f5AtChoice = obs.f5_24 - f5Before;
  await pickServerAfterReload(page);
  const takes = ticketLog(mark).filter((r) => r.op === 'take');
  evidence('4a.held_then_released', { f5_24_at_server_choice: f5AtChoice, });
  evidence('4a.after_pick', { clickToReleaseS: +((releaseAt - clickAt) / 1000).toFixed(2), releaseToLoadS: +((loadAt - releaseAt) / 1000).toFixed(2), boxStillThereWhileHeld: boxStillThere, f5_24_extra: obs.f5_24 - f5Before, takes: takes.length, heldTicketTaken: takes.some((t) => t.hash8 === heldIssue[0].hash8), calls: gate.calls.map((c) => ({ status: c.status, heldMs: Math.round(c.heldMs) })) });
  expect(takes.some((t) => t.hash8 === heldIssue[0].hash8), 'the cancelled attempt\'s ticket was never redeemed').toBe(false);
  expect(f5AtChoice, 'no F5 24 for the cancelled attempt').toBe(0);
  expect(obs.f5_24 - f5Before, 'one F5 24: the server-choice login after Cancel').toBe(1);
  expect(await page.evaluate(() => (window as unknown as Win).__viewerReady ?? false), 'not back in the world').toBe(false);
  expect(await page.evaluate(() => sessionStorage.getItem('hnmo.reconnect'))).toBeNull();
});

test('4b. Cancel while the ticket answer is held past the 15 s request timeout', async ({ page }) => {
  test.setTimeout(15 * 60_000);
  const run = await start(page);
  const { obs, gate } = run;
  await enter(run, A, 's6', 0, 0);
  const mark = ticketLogMark();
  const f5Before = obs.f5_24;
  gate.arm();
  await dropMarker(page);
  obs.cut();
  await expect.poll(() => gate.holding, { timeout: 90_000, intervals: [200] }).toBe(true);
  const heldIssue = ticketLog(mark).filter((r) => r.op === 'issue');
  const clickAt = now();
  await page.locator('.reconnect-dialog #cancel').click();
  // Never released: the page's own 15 s limit ends the request.
  await page.waitForEvent('load', { timeout: 90_000 });
  const latencyS = +((now() - clickAt) / 1000).toFixed(2);
  gate.freeNow();
  await page.waitForSelector('#servers .choice', { state: 'attached', timeout: 120_000 });
  const f5AtChoice = obs.f5_24 - f5Before;
  await pickServerAfterReload(page);
  const takes = ticketLog(mark).filter((r) => r.op === 'take');
  evidence('4b.timeout', { clickToServerChoiceS: latencyS, f5_24_at_server_choice: f5AtChoice, f5_24_extra: obs.f5_24 - f5Before, heldTicketTaken: takes.some((t) => t.hash8 === heldIssue[0]?.hash8) });
  expect(f5AtChoice).toBe(0);
  expect(takes.some((t) => t.hash8 === heldIssue[0]?.hash8)).toBe(false);
  expect(obs.f5_24 - f5Before).toBe(1);
});

test('5. Cancel checks the website session on its own: ended -> website login button; unreachable -> Retry', async ({ page }) => {
  test.setTimeout(15 * 60_000);
  const run = await start(page);
  const { obs } = run;
  await enter(run, A, 's6', 0, 0);
  // Session ended for real: the website session is revoked server-side.
  await page.request.delete(new URL('/portal/session', BASE).href, { headers: { Origin: new URL(BASE).origin, 'X-HNMO-Session': '1' } });
  obs.away = true;
  obs.cut();
  await expect(page.locator('.reconnect-dialog #panel')).toBeVisible({ timeout: 30_000 });
  const f5Before = obs.f5_24;
  await Promise.all([page.waitForEvent('load', { timeout: 60_000 }), page.locator('.reconnect-dialog #cancel').click()]);
  await expect(page.locator('#websiteLoginButton')).toBeVisible({ timeout: 60_000 });
  await expect(page.locator('#loginError')).toContainText('Your website session has ended');
  expect(obs.f5_24 - f5Before, 'no game login without a session').toBe(0);
  evidence('5a.session_ended', { websiteLoginButton: true, f5_24_extra: obs.f5_24 - f5Before });

  // Website unreachable: the ticket request fails at the network (aborted request; no answer is made up).
  await signInWebsiteAs(page, A);
  obs.away = false;
  await page.goto('about:blank');
  await enterFromWebsite(page, BASE, A.name, A.password);
  await page.waitForSelector('#servers .choice', { state: 'attached', timeout: 120_000 });
  await page.locator('#servers .season-s6 .choice').nth(0).click();
  await page.waitForSelector('#characters .choice', { state: 'attached', timeout: 120_000 });
  await page.locator('#characters .choice').nth(0).click();
  await page.waitForFunction(() => (window as unknown as Win).__viewerReady, null, { timeout: 240_000 });
  await page.unroute('**/portal/login-ticket');
  let reachable = false;
  await page.route('**/portal/login-ticket', (route) => (reachable ? route.continue() : route.abort('failed')));
  obs.away = true;
  obs.cut();
  await expect(page.locator('.reconnect-dialog #panel')).toBeVisible({ timeout: 30_000 });
  await page.locator('.reconnect-dialog #cancel').click();
  const unreachable = page.locator('.confirm-dialog.reconnect-unreachable');
  await expect(unreachable.locator('#gcd_btn_primary')).toBeVisible({ timeout: 60_000 });
  await expect(unreachable).toContainText("Can't reach the server.");
  await expect(unreachable).not.toContainText('session');
  reachable = true;
  await Promise.all([page.waitForEvent('load', { timeout: 60_000 }), unreachable.locator('#gcd_btn_primary').click()]);
  await page.waitForSelector('#servers .choice', { state: 'attached', timeout: 120_000 });
  evidence('5b.unreachable_then_retry', { ok: true });
});

test('6. Season 6.3 and Season 9 with the same server id: each reconnect returns to its own season, also after an active switch', async ({ page }) => {
  test.setTimeout(30 * 60_000);
  const run = await start(page);
  const { obs } = run;
  for (const column of ['s9', 's6', 's9'] as const) {
    const mark = ticketLogMark();
    const f5Before = obs.f5_24;
    const hero = await enter(run, A, column, 0, 0);
    expect(seasonOf(obs), `entered ${column}`).toBe(column);
    await dropMarker(page);
    obs.cut();
    await waitBack(page, hero);
    const log = ticketLog(mark);
    const online = [await isOnline('s6', A.name), await isOnline('s9', A.name), await isOnline('arena', A.name)];
    evidence('6.season_round', { column, hero, season: seasonOf(obs), f5_24: obs.f5_24 - f5Before, f1_01: obs.f1_01, validTakes: log.filter((r) => r.op === 'take' && r.valid).length, online });
    expect(seasonOf(obs), `the reconnect returned to ${column}`).toBe(column);
    expect(online).toEqual(SEASONS.map((s) => s === column));
    expect(obs.f1_01).toBe(0);
    expect(obs.f5_24 - f5Before, 'entry + reconnect').toBe(2);
    await cleanOnline();
  }
});

test('7. Arena: travel with the official window does not start a reconnect; a drop in the Arena returns to the Arena, a drop at home to home', async ({ page }) => {
  test.setTimeout(30 * 60_000);
  const run = await start(page);
  const { obs } = run;
  const homeHero = await enter(run, A, 's6', 0, 0);
  await page.keyboard.press('Alt+a');
  await page.locator('#arena-go').click({ timeout: 60_000 });
  await page.waitForEvent('load', { timeout: 60_000 });
  // The Arena has characters of its own: the travel ticket logs in, the player picks one.
  await page.waitForSelector('#characters .choice', { state: 'attached', timeout: 120_000 });
  await page.locator('#characters .choice').nth(0).click();
  await page.waitForFunction(() => (window as unknown as Win).__viewerReady, null, { timeout: 240_000 });
  expect(await page.locator('.reconnect-dialog').count(), 'travel is not a lost connection').toBe(0);
  expect(seasonOf(obs)).toBe('arena');
  const arenaHero = await page.evaluate(() => (window as unknown as Win).__game.hero?.name ?? '');
  evidence('7.in_arena', { arenaHeroDiffers: arenaHero !== homeHero, f5_24: obs.f5_24, f1_01: obs.f1_01 });
  await dropMarker(page);
  obs.cut();
  await waitBack(page, arenaHero);
  expect(seasonOf(obs), 'back in the Arena').toBe('arena');
  expect(await isOnline('arena', A.name)).toBe(true);
  expect(await isOnline('s6', A.name)).toBe(false);
  // Home again with the official button, then a drop at home.
  await page.keyboard.press('Alt+a');
  await page.locator('#arena-leave').click({ timeout: 60_000 });
  await page.waitForEvent('load', { timeout: 60_000 });
  await page.waitForSelector('#characters .choice', { state: 'attached', timeout: 120_000 });
  await page.locator('#characters .choice').nth(0).click();
  await page.waitForFunction(() => (window as unknown as Win).__viewerReady, null, { timeout: 240_000 });
  expect(await page.locator('.reconnect-dialog').count()).toBe(0);
  expect(seasonOf(obs)).toBe('s6');
  const back = await page.evaluate(() => (window as unknown as Win).__game.hero?.name ?? '');
  await dropMarker(page);
  obs.cut();
  await waitBack(page, back);
  evidence('7.home_again', { season: seasonOf(obs), hero: back === homeHero, f1_01: obs.f1_01 });
  expect(seasonOf(obs)).toBe('s6');
  expect(obs.f1_01).toBe(0);
  expect(await isOnline('s6', A.name)).toBe(true);
  expect(await isOnline('arena', A.name)).toBe(false);
});

test('8. a ticket left unused at the server choice for more than 60 s is refused when the server is picked', async ({ page }) => {
  test.setTimeout(10 * 60_000);
  const run = await start(page);
  const { obs } = run;
  const mark = ticketLogMark();
  await enterFromWebsite(page, BASE, A.name, A.password);
  await page.waitForSelector('#servers .choice', { state: 'attached', timeout: 120_000 });
  await page.waitForTimeout(65_000);
  await page.locator('#servers .season-s6 .choice').nth(0).click();
  await page.waitForTimeout(15_000);
  const log = ticketLog(mark);
  const issued = log.filter((r) => r.op === 'issue' && r.login === A.name).at(-1);
  const mine = log.filter((r) => r.op === 'take' && r.hash8 === issued?.hash8);
  const charactersShown = await page.locator('#characters .choice').count();
  evidence('8.late_server_pick', { f5_24: obs.f5_24, takesOfThisTicket: mine.map((r) => ({ valid: r.valid })), charactersShown, loginError: ((await page.locator('#loginError').textContent().catch(() => '')) ?? '').slice(0, 80) });
  expect(obs.f5_24).toBe(1);
  expect(mine.map((r) => r.valid), 'the late redeem finds the row, past its expiry').toEqual([false]);
  expect(charactersShown).toBe(0);
});

// seasonOfPort is exported for the unit check below: the season map must follow the stack's real ports.
test('0. the season map follows the stack\'s real game server ports', () => {
  expect(seasonOfPort(45901)).toBe('s6');
  expect(seasonOfPort(46001)).toBe('s9');
  expect(seasonOfPort(46101)).toBe('arena');
});
