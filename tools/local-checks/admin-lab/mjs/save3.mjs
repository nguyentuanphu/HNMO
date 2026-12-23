// Saves the three pages for real, opens them again and compares every field.
import { chromium } from 'playwright';
const base = process.argv[2]; const b = await chromium.launch({ executablePath: '/opt/pw-browsers/chromium', args: ['--no-proxy-server'] });
const p = await (await b.newContext({ viewport: { width: 1366, height: 1000 } })).newPage(); await p.goto(base + '/login'); await p.waitForTimeout(800);
await p.fill('#login-name', 'owner'); await p.fill('#login-password', process.env.LAB_PASSWORD); await p.press('#login-password', 'Enter'); await p.waitForTimeout(2500);
const jobs = [['/resets-relife', '#resets-relife-resets', '#resets-save'], ['/top-races', process.argv[3], process.argv[4]], ['/topup-milestones', process.argv[5], process.argv[6]]];
const read = () => p.evaluate(() => [...document.querySelectorAll('main input, main select, main textarea')].filter(e => e.type !== 'search').map(e => (e.id || e.className) + '=' + (e.type === 'checkbox' ? e.checked : e.value)));
const openAll = async () => { const s = p.locator('main details.edit-row:not([open]) > summary'); while (await s.count()) { await s.first().click(); await p.waitForTimeout(250); } await p.waitForTimeout(800); };
for (const [route, field, save] of jobs) {
  await p.goto(base + route); await p.waitForTimeout(2500); await openAll(); const before = await read();
  const f = p.locator(field).first(); const old = await f.inputValue(); const next = String(+old + 1); await f.fill(next); await f.press('Tab'); await p.waitForTimeout(500);
  const t = Date.now(); await p.locator(save).first().click(); await p.waitForTimeout(4000); const toast = await p.evaluate(() => [...document.querySelectorAll('.toast,[role=alert],[role=status]')].map(e => e.textContent.trim().replace(/\s+/g, ' ')).join(' | ').slice(0, 200));
  await p.goto(base + route); await p.waitForTimeout(2500); await openAll(); const after = await read(); const now = await p.locator(field).first().inputValue();
  const norm = a => a.map(x => x.replace(/tier-[0-9a-f]{32}|[0-9a-f]{32}/g, 'ID')); const A = norm(before), B = norm(after); const diff = A.map((x, i) => x === B[i] ? null : `${x} -> ${B[i]}`).filter(Boolean);
  console.log(route, `${old}->${now}`, now === next ? 'saved' : 'NOT SAVED', `fields ${A.length}/${B.length}`, 'changed:', diff.join('; ').slice(0, 400), '|', toast);
}
await b.close();
