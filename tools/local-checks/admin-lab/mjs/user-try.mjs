import { chromium } from 'playwright';
const base = process.argv[2]; const b = await chromium.launch({ executablePath: '/opt/pw-browsers/chromium', args: ['--no-proxy-server'] });
const p = await (await b.newContext({ viewport: { width: 1366, height: 900 } })).newPage(); await p.goto(base + '/login'); await p.waitForTimeout(800);
await p.fill('#login-name', 'host'); await p.fill('#login-password', process.env.LAB_PASSWORD); await p.press('#login-password', 'Enter'); await p.waitForTimeout(2500);
await p.goto(base + '/users'); await p.waitForTimeout(2500); await p.locator('button.btn-success').first().click(); await p.waitForTimeout(1000);
const ins = p.locator('.bm-container input:visible, [role=dialog] input:visible, .modal input:visible'); const n = await ins.count();
console.log(n, await p.evaluate(() => [...document.querySelectorAll('.bm-container input, [role=dialog] input, .modal input, .bm-container select, .bm-container button')].map(e => e.outerHTML.slice(0, 200))));
for (let i = 0; i < n; i++) { const type = await ins.nth(i).getAttribute('type'); if (type === 'password') await ins.nth(i).fill(process.env.LAB_PASSWORD); else if (type !== 'checkbox') await ins.nth(i).fill('owner'); }
console.log(await p.evaluate(() => [...document.querySelectorAll('button')].filter(e => e.offsetParent).slice(-6).map(e => e.outerHTML.slice(0,160))));
await p.screenshot({ path: process.env.LAB_ROOT + '/demo/user.jpg', type: 'jpeg' }); await p.locator('button[type=submit]:has-text("Submit")').first().click(); await p.waitForTimeout(2500); await p.screenshot({ path: process.env.LAB_ROOT + '/demo/user2.jpg', type: 'jpeg' }); await b.close();
