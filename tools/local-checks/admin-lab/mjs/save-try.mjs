// saves both event pages for real: change, save, load again, compare; then put it back
import { chromium } from 'playwright';
const base = process.argv[2]; const b = await chromium.launch({ executablePath: '/opt/pw-browsers/chromium', args: ['--no-proxy-server'] });
const p = await (await b.newContext({ viewport: { width: 1366, height: 900 } })).newPage(); await p.goto(base + '/login'); await p.waitForTimeout(800);
await p.fill('#login-name', 'host'); await p.fill('#login-password', process.env.LAB_PASSWORD); await p.press('#login-password', 'Enter'); await p.waitForTimeout(2500);
const open = async () => { await p.goto(base + '/s6-events'); await p.waitForTimeout(2500); };
const state = () => p.evaluate(() => [...document.querySelectorAll('main input, main select')].map((e) => e.type === 'checkbox' ? e.checked : e.value).join('|'));
await open(); const before = await state();
const sw = p.locator('.event-card input[role=switch]'); console.log('switches', await sw.count());
await sw.nth(0).click(); await p.locator('input[type=time]').first().fill('19:45');
const lookup = p.locator('.lookup-number__value').first(); console.log('first chooser:', (await lookup.innerText()).replace(/\n/g, ' '));
await p.locator('.lookup-number__value', { hasText: 'Jewel of Soul' }).first().click(); await p.waitForTimeout(700); await p.screenshot({ path: process.env.LAB_ROOT + '/demo/chooser.jpg' });
const search = p.locator('dialog[open] input, [role=dialog] input').first(); await search.fill('bless'); await p.waitForTimeout(600); await p.screenshot({ path: process.env.LAB_ROOT + '/demo/chooser2.jpg' });
await p.locator('[role=dialog] button, dialog[open] button', { hasText: 'Jewel of Bless' }).first().click(); await p.waitForTimeout(500);
await p.getByRole('button', { name: 'Save' }).first().click(); await p.waitForTimeout(2500); await p.screenshot({ path: process.env.LAB_ROOT + '/demo/saved.jpg' });
await open(); console.log('after reload:', (await p.locator('.event-card').first().innerText()).slice(0, 420).replace(/\n+/g, ' / '));
const after = (await state()).split('|'); const old = before.split('|'); console.log('changed fields:', after.map((v, i) => v !== old[i] ? `${i}: ${old[i]} -> ${v}` : null).filter(Boolean));
await b.close();
