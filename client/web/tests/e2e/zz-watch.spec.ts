import { test } from '@playwright/test';
import { enterSeasonAccount } from './liveHelpers.js';
// A real page in Arena: comes in again and again, stays 6 minutes and notes every closed game connection.
test('watch', async ({ browser }) => {
  const rounds = Number(process.env.ROUNDS ?? 6), stay = Number(process.env.STAY ?? 360); test.setTimeout((rounds * (stay + 240)) * 1000);
  const now = () => new Date().toLocaleTimeString('en-AU', { timeZone: 'Australia/Sydney', hour12: false });
  for (let i = 1; i <= rounds; i++) {
    const p = await (await browser.newContext()).newPage(); let t0 = 0, inside = false, lost = 0;
    p.on('dialog', (d) => void d.accept()); p.on('pageerror', (e) => console.log(now(), 'page error', e.message.slice(0, 150)));
    p.on('websocket', (ws) => ws.on('close', () => { if (inside) { lost++; console.log(now(), `round ${i}: a connection closed ${Math.round((Date.now() - t0) / 1000)} s after coming in`); } }));
    const pw = process.env.PLAYER_PW; if (pw) { const f = p.fill.bind(p); p.fill = (s, v, o) => f(s, s === '#password' ? pw : v, o); }
    await enterSeasonAccount(p, process.env.ACCOUNT ?? 'test5');
    await p.waitForTimeout(3000); t0 = Date.now(); inside = true;
    console.log(now(), `round ${i}: in, level`, await p.evaluate(() => (window as any).__game.stats.level), 'map', await p.evaluate(() => (window as any).__game.mapNumber));
    await p.waitForTimeout(stay * 1000);
    const text = await p.evaluate(() => { const g = (window as any).__game; return `hero ${g?.online?.hero?.name ? 'there' : 'missing'}, level ${g?.stats?.level}`; }).catch((e) => String(e).slice(0, 100));
    inside = false; console.log(now(), `round ${i}: end, ${lost} closed, ${text}`);
    await p.context().close(); await new Promise((r) => setTimeout(r, i % 2 ? 5000 : 45000));
  }
});
