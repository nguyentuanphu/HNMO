import { launch, enter, npcState, npcScreenPoint, dialogText, clickIn, chatLog } from './clib.mjs';
const scen = process.argv[2]; // closed | nopendant | full
const rec = (id, r, d) => console.log(`${r.padEnd(5)} ${id} :: ${d}`);
const b = await launch();
let gm = null;
if (scen !== 'closed') { gm = await enter(b, 'testgm', 'testgmDk'); await gm.page.waitForFunction(() => window.__game?.chat?.input !== undefined, null, { timeout: 120000 }).catch(() => {}); await gm.page.evaluate(() => window.__game.online.say('/startkanturu')); await gm.page.waitForTimeout(3000); console.log('GM chat:', (await chatLog(gm.page)).split('\n').slice(-3).join(' | ')); }
const { page, errors } = await enter(b, 'test400', 'test400Dk');
let s = await npcState(page); console.log('start', JSON.stringify(s));
if (s.map === 38 && s.hero.x > 100) { await page.evaluate(() => window.__game.online.say('/move lorencia')); for (let i = 0; i < 40; i++) { await page.waitForTimeout(1500); s = await npcState(page); if (s.map === 0) break; } await page.waitForTimeout(3000); }
if (s.map !== 38) { await page.evaluate(() => window.__game.online.say('/move KanturuRelics')); for (let i = 0; i < 40; i++) { await page.waitForTimeout(1500); s = await npcState(page); if (s.map === 38) break; } await page.waitForTimeout(3000); s = await npcState(page); console.log('after /move', JSON.stringify(s)); console.log((await chatLog(page)).split('\n').slice(-3).join(' | ')); }
await page.evaluate(() => { window.__sent = {}; const o = window.__game.online; const snd = o.connection.send.bind(o.connection); o.connection.send = (a, n, v) => { window.__sent[n] = (window.__sent[n] ?? 0) + 1; return snd(a, n, v); }; window.__d1 = []; window.__game.online.connection.onPacket((bytes) => { if (bytes[2] === 0xd1) window.__d1.push([...bytes.slice(0, 12)]); }); });
let deaths = 0;
const t0 = Date.now();
for (let attempt = 0; attempt < 8 && s.map === 38 && Math.hypot(s.hero.x - 141, s.hero.y - 181) >= 3 && Date.now() - t0 < 420000; attempt++) {
  await page.evaluate(() => window.__game.online.walkTo({ x: 141, y: 181 }));
  const t1 = Date.now(); const chat0 = (await chatLog(page)).split('You died.').length;
  for (;;) { await page.waitForTimeout(2000); s = await npcState(page); if (!s.walking && Math.hypot(s.hero.x - 141, s.hero.y - 181) < 2) break; const died = (await chatLog(page)).split('You died.').length > chat0; if (died) { deaths++; await page.waitForTimeout(4000); s = await npcState(page); console.log('  died on the way; respawned at', JSON.stringify(s.hero)); break; } if (Date.now() - t1 > 120000) break; }
}
rec('R1 walked the whole route from the spawn gate (156-step path) to the machine area', s.map === 38 && Math.hypot(s.hero.x - 141, s.hero.y - 181) < 3 ? 'PASS' : 'FAIL', `hero ${JSON.stringify(s.hero)} after ${Math.round((Date.now() - t0) / 1000)} s, deaths on the way (monsters; the walk is retried like a player would) ${deaths}; machine ${JSON.stringify(s.npc)}`);
// forged talk from outside 5.5 cells
const got = await page.evaluate(async () => { const g = window.__game; const npc = [...g.online.characters.values()].find((c) => c.monsterNumber === 367); if (!npc) return { err: 'machine not in view' }; const n0 = window.__d1.length; g.online.connection.send('ClientToServer', 'TalkToNpcRequest', { NpcId: npc.id }); await new Promise((r) => setTimeout(r, 3000)); return { d1: window.__d1.length - n0, dialog: document.querySelectorAll('.rml-kanturu_enter').length, dist: Math.hypot(npc.cell.x - g.online.hero.cell.x, npc.cell.y - g.online.hero.cell.y) }; });
rec('R2 forged TalkToNpcRequest from outside 5.5 cells: no D1 00, no dialog', got.d1 === 0 && got.dialog === 0 && got.dist > 5.5 ? 'PASS' : 'FAIL', JSON.stringify(got));
// real click on the machine
const pt = await npcScreenPoint(page); console.log('npc screen point', JSON.stringify(pt));
const n1 = (await page.evaluate(() => window.__d1.length));
await page.mouse.move(pt.x, pt.y, { steps: 4 }); await page.mouse.click(pt.x, pt.y);
await page.waitForSelector('.rml-kanturu_enter', { timeout: 60000, state: 'attached' }).catch(() => {});
await page.waitForTimeout(1500);
s = await npcState(page); const dlg = await dialogText(page); const pk = await page.evaluate(() => window.__d1);
rec('R3 click on the machine: walks into range, talks, D1 00 answer, dialog opens', dlg && s.npc.dist <= 5.5 && pk.length > n1 ? 'PASS' : 'FAIL', `hero ${JSON.stringify(s.hero)} dist ${s.npc?.dist?.toFixed(2)}; sent ${JSON.stringify(await page.evaluate(() => window.__sent))}; D1 ${JSON.stringify(pk.slice(0, 1))}; dialog ${JSON.stringify(dlg)}`);
await page.screenshot({ path: `/tmp/k2/${scen}-dialog.png` });
if (dlg && scen !== 'closed') {
  const before = pk.length; const talks = await page.evaluate(() => ({ ...window.__sent }));
  await clickIn(page, '#btn_enter'); await page.waitForTimeout(6000);
  for (let i = 0; i < 20; i++) { const m = await page.evaluate(() => window.__game.mapNumber); if (m !== 38) break; await page.waitForTimeout(1500); }
  const after = await page.evaluate((before) => { const g = window.__game; return { map: g.mapNumber, hero: g.online.hero.cell, d1: window.__d1.slice(before) }; }, before);
  rec('R4 Enter pressed: D1 01 sent, result and map', 'INFO', JSON.stringify({ ...after, sent: await page.evaluate(() => ({ ...window.__sent })) }));
  await page.screenshot({ path: `/tmp/k2/${scen}-after.png` });
}
if (scen === 'closed' && dlg) { await clickIn(page, '#btn_enter'); await page.waitForTimeout(3000); const a = await page.evaluate(() => ({ map: window.__game.mapNumber, d1: window.__d1.length })); const sent = await page.evaluate(() => ({ ...window.__sent })); rec('R4 event closed: Enter locked, no KanturuEnterRequest sent, still map 38', a.map === 38 && !sent.KanturuEnterRequest ? 'PASS' : 'FAIL', JSON.stringify({ ...a, sent })); }
console.log('chat tail:\n' + (await chatLog(page)).split('\n').slice(-6).join('\n'));
console.log('errors', errors.slice(0, 3)); await b.close();
