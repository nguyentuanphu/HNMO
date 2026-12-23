// node sweep.mjs <base> <out> <lang> [routes,comma]  : pictures and checks of admin pages, wide and phone
import fs from 'node:fs'; import { chromium } from 'playwright';
const [base, out, lang, only] = process.argv.slice(2);
fs.mkdirSync(out, { recursive: true });
const routes = only ? only.split(',') : fs.readFileSync(process.env.LAB_TOOLS + '/routes.txt', 'utf8').split('\n').filter((r) => r && !r.includes('{'));
const browser = await chromium.launch({ executablePath: '/opt/pw-browsers/chromium', args: ['--no-proxy-server'] });
const report = []; let state;
{ const c = await browser.newContext(); const p = await c.newPage(); await p.goto(base + '/login'); await p.waitForTimeout(800);
await p.fill('#login-name', 'owner'); await p.fill('#login-password', process.env.LAB_PASSWORD); await p.press('#login-password', 'Enter'); await p.waitForTimeout(2500);
  console.log('signed in:', p.url()); state = await c.storageState(); await c.close(); }
const work = [...routes];
async function worker() {
  const contexts = [];
  for (const [name, w, h] of [['wide', 1366, 900], ['phone', 390, 844]]) {
    const c = await browser.newContext({ storageState: state, viewport: { width: w, height: h }, isMobile: name === 'phone', hasTouch: name === 'phone' });
    await c.addCookies([{ name: '.AspNetCore.Culture', value: encodeURIComponent(`c=${lang}|uic=${lang}`), url: base }]);
    contexts.push([name, c]);
  }
  for (let route; (route = work.shift());) {
    for (const [name, c] of contexts) {
      const page = await c.newPage(); const errors = [];
      page.on('pageerror', (e) => errors.push(e.message)); page.on('response', (r) => { if (r.status() >= 400) errors.push(`${r.status()} ${new URL(r.url()).pathname}`); });
      try {
        await page.goto(base + route, { waitUntil: 'load', timeout: 30000 });
        await page.waitForTimeout(1800); if (/unhandled exception|An unhandled error/i.test(await page.locator('body').innerText())) errors.push('ERROR PAGE');
        const found = await page.evaluate(() => {
          const vis = (e) => { const r = e.getBoundingClientRect(); return r.width > 0 && r.height > 0 && getComputedStyle(e).visibility !== 'hidden'; };
          const main = document.querySelector('main') ?? document.body;
          const text = (e) => (e.textContent || '').trim().replace(/\s+/g, ' ').slice(0, 60);
          const scroll = [...main.querySelectorAll('*')].filter((e) => vis(e) && e.scrollWidth > e.clientWidth + 2 && /auto|scroll/.test(getComputedStyle(e).overflowX) && e.clientWidth > 40).map((e) => `${e.tagName.toLowerCase()}.${String(e.className).split(' ')[0]} ${e.scrollWidth}/${e.clientWidth}`);
          const cut = [...main.querySelectorAll('*')].filter((e) => vis(e) && e.children.length === 0 && e.scrollWidth > e.clientWidth + 1 && /hidden|clip/.test(getComputedStyle(e).overflowX) && text(e)).map(text);
          const cutInputs = [...main.querySelectorAll('input[type=text],input[type=number],input:not([type]),select')].filter((e) => vis(e) && (e.tagName === 'SELECT' ? e.clientWidth < 70 : e.value && e.scrollWidth > e.clientWidth + 1)).map((e) => `${e.tagName.toLowerCase()} "${(e.value || '').slice(0, 30)}" ${e.clientWidth}px`);
          const numbers = [...main.querySelectorAll('input[type=number]')].filter(vis).map((e) => { let l = e.labels?.[0] ?? e.closest('div,td,label')?.querySelector('label'); if (!l) { const td = e.closest('td'); if (td) l = td.closest('table')?.querySelectorAll('thead th')[td.cellIndex]; } return `${(l ? text(l) : e.getAttribute('aria-label') || e.placeholder || '?')}=${e.value}`; });
          return { url: location.pathname, page: document.documentElement.scrollWidth - innerWidth, scroll: [...new Set(scroll)].slice(0, 6), cut: [...new Set(cut)].slice(0, 12), cutCount: cut.length, cutInputs: cutInputs.slice(0, 8), numbers: [...new Set(numbers)].slice(0, 60), numberCount: numbers.length, height: main.scrollHeight };
        });
        await page.screenshot({ path: `${out}/${route.replace(/\W+/g, '_').replace(/^_/, '') || 'index'}-${name}.jpg`, type: 'jpeg', quality: 60, fullPage: true }).catch(() => page.screenshot({ path: `${out}/${route.replace(/\W+/g, '_')}-${name}.jpg`, type: 'jpeg', quality: 60 }));
        report.push({ route, name, errors, ...found });
      } catch (e) { report.push({ route, name, failed: e.message.split('\n')[0] }); }
      await page.close();
    }
  }
}
await Promise.all([worker(), worker(), worker()]);
await browser.close();
fs.writeFileSync(`${out}/report.json`, JSON.stringify(report.sort((a, b) => a.route.localeCompare(b.route) || b.name.localeCompare(a.name)), null, 1));
for (const r of report) if (r.errors?.length || r.failed || r.page > 1 || r.scroll?.length || r.cutCount || r.cutInputs?.length) console.log(r.route, r.name, r.errors?.length ? r.errors.slice(0, 4) : '', r.failed ?? `page+${r.page} scroll[${r.scroll}] cut${r.cutCount}[${r.cut.slice(0, 3).join('|')}] inputs[${r.cutInputs.slice(0, 3)}]`);
console.log(report.length, 'checked');
