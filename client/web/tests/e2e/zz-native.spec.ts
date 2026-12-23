import { test, expect, type Page } from '@playwright/test';
import fs from 'node:fs';
import { chatText, walkIntoView } from './helpers.js';
import { enterSeasonAccount, findAndAttackMonster, walkTowardCell, moveAndSettle, walkOutLorenciaEastGate } from './liveHelpers.js';
const season = process.env.HNMO_SEASON_COLUMN ?? 's6';
const file = `${process.env.OUT}/${season}.json`;
const g = <T>(p: Page, code: string): Promise<T> => p.evaluate(`(() => { const g = window.__game; ${code} })()`);
type State = { name: string; level: number; exp: number; zen: number; map: number; cell: { x: number; y: number }; items: string[] };
const state = (p: Page) => g<State>(p, `return { name: g.online.hero.name, level: g.stats.level, exp: g.stats.experience, zen: g.inventory.money, map: g.mapNumber, cell: { ...g.online.hero.cell },
  items: [...g.inventory.items.entries()].map(([s, i]) => [s, i.group, i.number, i.level, i.durability].join('/')).sort() }`);
// Accounts registered on the website have this password; the built-in test accounts have their own name.
const enter = async (p: Page, account: string) => { const pw = process.env.PLAYER_PW; if (pw && !(p as any).filled) { (p as any).filled = true; const f = p.fill.bind(p); p.fill = (sel, v, o) => f(sel, sel === '#password' ? pw : v, o); } await enterSeasonAccount(p, account); };
const logOut = async (p: Page) => { await g(p, `g.connection.send('ClientToServer', 'LogOut', { Type: 0 })`); await p.waitForTimeout(6000); };
const log = (...a: unknown[]) => console.log(`[${season}]`, ...a);

test('play', async ({ browser }) => {
  test.setTimeout(20 * 60_000);
  const [a, b] = await Promise.all([0, 1].map(async () => (await browser.newContext()).newPage()));
  const errors: string[] = [];
  for (const p of [a, b]) { p.on('pageerror', (e) => errors.push(e.message)); p.on('dialog', (d) => { void d.accept(); }); }
  await enter(a, 'test5'); await enter(b, 'test6');
  const s0 = await state(a); log('entered', s0.name, 'level', s0.level, 'map', s0.map, s0.cell);
  if (season !== 'arena') { await moveAndSettle(a, 'lorencia'); await moveAndSettle(b, 'lorencia'); }
  // trade
  await walkIntoView(a, b);
  const nameB = await g<string>(b, 'return g.online.hero.name');
  const idB = await g<number>(a, `return [...g.online.characters.values()].find((c) => c.name === ${JSON.stringify(nameB)}).id`);
  const bag = (p: Page) => g<{ slot: number; key: string }[]>(p, `return [...g.inventory.items.entries()].filter(([s]) => s >= 12).map(([slot, i]) => ({ slot, key: i.group + '/' + i.number }))`);
  const a0 = await bag(a), b0 = await bag(b);
  await a.evaluate((id) => (window as any).__game.trade.requestTrade(id), idB);
  if (season === 'arena') { // the Arena refuses trades by design
    await expect.poll(() => g<number>(a, `return document.body.innerText.length`).then(() => chatText(a)), { timeout: 30_000 }).toContain("can't trade in the Arena"); log('trade refused by design, both keep their items'); expect(await bag(b)).toEqual(b0);
  } else {
  await b.click('.confirm-dialog .confirm-ok', { timeout: 60_000 });
  await expect(a.locator('.rml-trade #panel')).toBeVisible({ timeout: 90_000 });
  await expect(b.locator('.rml-trade #panel')).toBeVisible({ timeout: 90_000 });
  const pick = await g<{ slot: number; key: string; w: number; h: number }>(a, `const e = [...g.inventory.items.entries()].filter(([s]) => s >= 12); const [slot, i] = e.find(([, i]) => i.width === 1 && i.height === 1) ?? e[0]; return { slot, key: i.group + '/' + i.number, w: i.width, h: i.height }`);
  const pt = await a.evaluate(({ slot, w, h }) => {
    const panel = document.querySelector('.rml-my_inventory')!.shadowRoot!.querySelector<HTMLElement>('#panel')!; const grid = panel.querySelector<HTMLElement>('#item_grid')!;
    const r = panel.getBoundingClientRect(), k = r.width / panel.offsetWidth, i = slot - 12;
    return { x: r.left + (grid.offsetLeft + ((i % 8) + w / 2) * 20) * k, y: r.top + (grid.offsetTop + (Math.floor(i / 8) + h / 2) * 20) * k };
  }, pick);
  await a.mouse.move(pt.x, pt.y, { steps: 4 }); await a.mouse.click(pt.x, pt.y, { button: 'right' });
  await expect.poll(() => g(b, 'return g.trade.view.partner.size'), { timeout: 30_000 }).toBe(1);
  await a.waitForTimeout(3000);
  const ok = async (p: Page) => { const c = await p.evaluate(() => { const r = document.querySelector('.rml-trade')!.shadowRoot!.querySelector('#my_confirm')!.getBoundingClientRect(); return { x: r.x + r.width / 2, y: r.y + r.height / 2 }; }); await p.mouse.move(c.x, c.y, { steps: 4 }); await p.mouse.click(c.x, c.y); };
  // The button is locked for a while after an item was put in: press again until the mark is set.
  const press = (p: Page, done: () => Promise<boolean>) => expect(async () => { if (!await done()) { await ok(p); await p.waitForTimeout(2500); } expect(await done()).toBe(true); }).toPass({ timeout: 90_000 });
  await press(b, () => g(a, 'return g.trade.view.partnerConfirmed || !g.trade.isOpen'));
  await press(a, () => g(b, 'return !g.trade.isOpen'));
  await a.waitForTimeout(3000);
  const a1 = await bag(a), b1 = await bag(b);
  const n = (l: { key: string }[]) => l.filter((i) => i.key === pick.key).length;
  log('traded', pick.key, 'giver', n(a0), '->', n(a1), 'receiver', n(b0), '->', n(b1));
  expect(n(b1) + n(a1)).toBe(n(a0) + n(b0)); expect(n(b1)).toBe(n(b0) + 1);
  }
  // move and fight
  const from = (await state(a)).cell;
  if (season !== 'arena') await walkOutLorenciaEastGate(a);
  else for (const [dx, dy] of [[5, 0], [0, 5], [-5, 0], [0, -5], [4, 4], [-4, -4]]) {
    await a.evaluate(([dx, dy]) => { const o = (window as any).__game.online, h = o.hero.cell; const t = { x: h.x + dx, y: h.y + dy }; if (!o.walkTo(t)) { const n = o.cellNextTo(t); if (n) o.walkTo(n); } }, [dx, dy]);
    await a.waitForTimeout(6000); const c = (await state(a)).cell; if (c.x !== from.x || c.y !== from.y) break;
  }
  const moved = (await state(a)).cell; log('moved', from, '->', moved); expect(moved).not.toEqual(from);
  const f = await findAndAttackMonster(a, { excludeMonsterNumbers: [43, 78], killTimeoutMs: 120_000, waypoints: season === 'arena' ? [{ x: 97, y: 107 }, { x: 101, y: 114 }] : undefined });
  log('fought', f); expect(f.sawHpDrop).toBe(true);
  await a.screenshot({ path: `${process.env.OUT}/${season}-fight.png` });
  await a.waitForTimeout(4000);
  const [sa, sb] = [await state(a), await state(b)];
  await logOut(a); await logOut(b);
  fs.writeFileSync(file, JSON.stringify({ a: sa, b: sb }, null, 1));
  log('logged out', sa.level, sa.exp, sa.zen, sa.items.length, 'items; page errors:', errors.length, errors.slice(0, 3));
  expect(errors).toEqual([]);
});

test('again', async ({ page }) => {
  test.setTimeout(10 * 60_000);
  const old = JSON.parse(fs.readFileSync(file, 'utf8')) as { a: State; b: State };
  for (const [account, was] of [['test5', old.a], ['test6', old.b]] as const) {
    await expect(async () => { await page.goto('about:blank'); await enter(page, account); }).toPass({ timeout: 240_000 });
    await expect.poll(async () => (await state(page)).items.length, { timeout: 30_000 }).toBe(was.items.length).catch(() => undefined);
    const now = await state(page);
    log(account, 'level', was.level, now.level, 'exp', was.exp, now.exp, 'zen', was.zen, now.zen, 'map', was.map, now.map, was.cell, now.cell, 'items differ:', was.items.filter((i) => !now.items.includes(i)), now.items.filter((i) => !was.items.includes(i)));
    const same = (s: State) => ({ ...s, cell: 0, map: 0, ...(season === 'arena' ? { exp: 0, level: 0, items: s.items.map((i) => i.replace(/\/\d+$/, '')) } : {}) }); // the Arena resets level, experience and durability to the template at each login
    expect(same(now)).toEqual(same(was));
    await logOut(page);
  }
});
