import { test } from '@playwright/test';
import fs from 'node:fs';
import { enterSeasonAccount } from './liveHelpers.js';
import { analyzePngFile } from '../../tools/v3-pixel-audit.mjs';
const season = process.env.HNMO_SEASON_COLUMN ?? 's6', OUT = process.env.OUT!;
type Stop = { map: number; disc: number; name: string; spawns: number; points: [number, number][] };
test('maps', async ({ page }) => {
  test.setTimeout(170 * 60_000);
  fs.mkdirSync(`${OUT}/${season}`, { recursive: true });
  const rows = `${OUT}/${season}.jsonl`;
  const done = new Set(fs.existsSync(rows) ? fs.readFileSync(rows, 'utf8').trim().split('\n').map((l) => JSON.parse(l)).map((r) => `${r.map}:${r.x}:${r.y}`) : []);
  let errors: string[] = []; page.on('pageerror', (e) => errors.push(e.message.slice(0, 200)));
  const pw = process.env.PLAYER_PW; if (pw) { const f = page.fill.bind(page); page.fill = (s, v, o) => f(s, s === '#password' ? pw : v, o); }
  await enterSeasonAccount(page, process.env.ACCOUNT ?? 'testgm');
  const stops = JSON.parse(fs.readFileSync(process.env.POINTS!, 'utf8')) as Stop[]; const only = process.env.MAPS?.split(',').map(Number);
  const read = () => page.evaluate(() => { const g = (window as any).__game, v = (window as any).__viewer; const h = g.online.hero.cell; const near = [...g.online.characters.values()];
    return { map: g.mapNumber, x: h.x, y: h.y, changing: g.online.changingMap, seen: near.length, monsters: [...new Set(near.filter((c: any) => c.kind !== 'player').map((c: any) => `${c.monsterNumber}:${c.name}`))], life: g.stats?.life,
      missing: (v?.missingAssets ?? []).filter((m: any) => m.map === null || m.map === g.mapNumber).map((m: any) => `${m.kind} ${m.file}`), chat: g.chat?.lines?.slice?.(-2) }; });
  for (const s of stops) for (const [x, y] of s.points) {
    if (only && !only.includes(s.map) || done.has(`${s.map}:${x}:${y}`)) continue;
    errors = [];
    await page.evaluate(([m, x, y]) => { const g = (window as any).__game; g.online.say(`/move ${g.online.hero.name} ${m} ${x} ${y}`); }, [s.map, x, y]);
    let r = await read(); const end = Date.now() + 60_000;
    while (Date.now() < end) { await page.waitForTimeout(1500); r = await read(); if (r.map === s.map && !r.changing && Math.hypot(r.x - x, r.y - y) < 12) break; }
    const arrived = r.map === s.map && Math.hypot(r.x - x, r.y - y) < 12;
    await page.waitForTimeout(6000); r = await read();
    const shot = `${OUT}/${season}/${String(s.map).padStart(3, '0')}-${s.disc}-${x}-${y}.png`; await page.screenshot({ path: shot });
    const a = await analyzePngFile(shot);
    const row = { map: s.map, disc: s.disc, name: s.name, x, y, arrived, at: [r.map, r.x, r.y], spawns: s.spawns, seen: r.seen, monsters: r.monsters, pixel: a.ok ? [] : a.issues, missing: [...new Set(r.missing)], errors, shot };
    fs.appendFileSync(rows, JSON.stringify(row) + '\n'); console.log(`[${season}] ${s.map} ${s.name} ${x},${y} ${arrived ? '' : 'NOT ARRIVED '}seen ${r.seen} pixel ${row.pixel.length} missing ${row.missing.length} errors ${errors.length}`);
  }
});
