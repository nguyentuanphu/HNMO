import { chromium } from 'playwright';
export const WEB = 'http://127.0.0.1:8181';
export async function launch() { return chromium.launch({ executablePath: '/opt/pw-browsers/chromium-1243/chrome-linux64/chrome', args: ['--no-sandbox', '--use-gl=angle', '--use-angle=swiftshader'] }); }
export async function enter(browser, account, charName) {
  const ctx = await browser.newContext({ baseURL: WEB, viewport: { width: 1280, height: 720 }, serviceWorkers: 'block' });
  const page = await ctx.newPage(); const errors = []; page.on('pageerror', (e) => errors.push(e.message));
  await page.goto('/index.html?devlogin=1');
  await page.evaluate(() => { const p = document.querySelector('#port'); p.value = '44706'; p.dispatchEvent(new Event('input', { bubbles: true })); });
  await page.fill('#username', account); await page.fill('#password', account); await page.click('button.primary');
  await page.waitForSelector('#servers .choice, #characters .choice', { timeout: 60000 });
  if (await page.isVisible('#servers .choice >> nth=0')) await page.click('#servers .choice >> nth=0');
  await page.waitForSelector('#characters .choice', { timeout: 60000 });
  const names = await page.locator('#characters .choice').allInnerTexts();
  const idx = names.findIndex((t) => t.includes(charName)); await page.locator('#characters .choice').nth(idx < 0 ? 0 : idx).click();
  await page.waitForFunction(() => window.__viewerReady, null, { timeout: 180000 });
  return { ctx, page, errors };
}
export const g = (page, fn, arg) => page.evaluate(fn, arg);
export const npcState = (page) => page.evaluate(() => { const g = window.__game; const npc = [...g.online.characters.values()].find((c) => c.monsterNumber === 367); const h = g.online.hero.cell; return { map: g.mapNumber, hero: h, walking: g.online.hero.isWalking, npc: npc ? { id: npc.id, cell: npc.cell, dist: Math.hypot(npc.cell.x - h.x, npc.cell.y - h.y) } : null }; });
export const npcScreenPoint = (page) => page.evaluate(() => {
  const g = window.__game; const c = [...g.online.characters.values()].find((p) => p.monsterNumber === 367); if (!c) return null;
  const V = g.camera.position.constructor; const p = c.group.position; const w = c.group.parent.localToWorld(new V(p.x, p.y, p.z + 80)); g.camera.updateMatrixWorld(); const s = w.project(g.camera);
  const r = document.querySelector('#view').getBoundingClientRect(); return { x: r.left + (s.x + 1) / 2 * r.width, y: r.top + (1 - s.y) / 2 * r.height };
});
export const dialogText = (page) => page.evaluate(() => { const h = document.querySelector('.rml-kanturu_enter'); if (!h) return null; const root = h.shadowRoot ?? h; return { lines: [...root.querySelectorAll('.kanturu-line')].map((e) => e.textContent.trim()), enterLocked: root.querySelector('#btn_enter')?.classList.contains('locked') ?? null }; });
export const clickIn = async (page, sel) => { const pt = await page.evaluate((s) => { const h = document.querySelector('.rml-kanturu_enter'); const e = (h.shadowRoot ?? h).querySelector(s); const r = e.getBoundingClientRect(); return { x: r.left + r.width / 2, y: r.top + r.height / 2 }; }, sel); await page.mouse.move(pt.x, pt.y, { steps: 3 }); await page.mouse.click(pt.x, pt.y); };
export const chatLog = (page) => page.evaluate(() => window.__game.chat.entries.map((l) => l.text).join('\n'));
