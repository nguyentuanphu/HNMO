// open-try.mjs <base> <route> <out.jpg> <width> <selector to open,...>
import { chromium } from 'playwright';
const [base, route, out, width, ...sel] = process.argv.slice(2); const b = await chromium.launch({ executablePath: '/opt/pw-browsers/chromium', args: ['--no-proxy-server'] });
const p = await (await b.newContext({ viewport: { width: +width, height: 1000 } })).newPage(); await p.goto(base + '/login'); await p.waitForTimeout(800);
await p.fill('#login-name', 'owner'); await p.fill('#login-password', process.env.LAB_PASSWORD); await p.press('#login-password', 'Enter'); await p.waitForTimeout(2500);
await p.goto(base + route); await p.waitForTimeout(2500); for (const s of sel) await p.locator(s).first().click(); await p.waitForTimeout(700);
const h = await p.evaluate(() => document.querySelector('main').scrollHeight); await p.setViewportSize({ width: +width, height: Math.min(h + 200, 9000) }); await p.waitForTimeout(400); await p.screenshot({ path: out, type: 'jpeg', quality: 65 }); await b.close();
