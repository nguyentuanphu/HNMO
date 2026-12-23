// phone.cjs <base> <account> <mode frozen|stopped> <seconds> : enters the game, holds the page (or the whole browser, as iOS does) and looks at the session
const { chromium } = require('playwright'); const { execSync } = require('child_process');
const kids = (pid) => { let all = [pid]; for (const c of execSync(`ps -o pid= --ppid ${pid} || true`).toString().trim().split(/\s+/).filter(Boolean)) all = all.concat(kids(+c)); return all; };
(async () => { const [base, account, mode, secs] = process.argv.slice(2);
const srv = await chromium.launchServer({ args: ['--use-gl=angle','--use-angle=swiftshader','--enable-unsafe-swiftshader','--no-proxy-server'] }); const pid = srv.process().pid;
const b = await chromium.connect(srv.wsEndpoint()); const p = await b.newPage({ viewport: { width: 844, height: 390 } });
const t0 = Date.now(); const log = (...a) => console.log(mode, secs, ((Date.now() - t0) / 1000).toFixed(0) + 's', ...a);
p.on('websocket', (w) => { if (w.url().includes('/relay')) { log('ws open'); w.on('close', () => log('ws closed')); } });
await p.goto(base + '/index.html?devlogin=1'); await p.fill('#username', account); await p.fill('#password', account); await p.click('button.primary');
await p.waitForSelector('.season-column .choice, #servers .choice, #characters .choice', { timeout: 120000 }); await p.waitForTimeout(1500);
for (const s of ['.season-s6 .choice', '#servers .choice']) { const c = p.locator(s).first(); if (await c.isVisible().catch(() => false)) { await c.click(); break; } }
await p.locator('#characters .choice').first().click({ timeout: 120000 }); await p.waitForFunction(() => window.__viewerReady, null, { timeout: 180000 }); await p.waitForTimeout(8000);
const look = () => p.evaluate(() => ({ closed: window.__game?.connection?.closed, box: !!document.querySelector('.reconnect-dialog')?.shadowRoot?.querySelector('#panel') || !!document.querySelector('.reconnect-dialog'), ready: !!window.__viewerReady, name: window.__game?.online?.hero?.name, text: [...document.querySelectorAll('.confirm-dialog, .reconnect-dialog')].map((d) => (d.shadowRoot ?? d).textContent.replace(/\s+/g, ' ').slice(-300)).join(' | ') })).catch((e) => e.message.slice(0, 80));
if (process.argv[6]) { await p.evaluate(() => window.__game.autoPlay.requestStart()); await p.waitForTimeout(6000); }
const auto = () => p.evaluate(() => 'auto play ' + window.__game?.autoPlay?.active + ' at ' + JSON.stringify(window.__game?.hero?.cell)).catch(() => '');
log('in the world', JSON.stringify(await look()), await auto());
if (mode === 'frozen') { const c = await p.context().newCDPSession(p); await c.send('Page.setWebLifecycleState', { state: 'frozen' }); await new Promise((r) => setTimeout(r, secs * 1000)); await c.send('Page.setWebLifecycleState', { state: 'active' }); }
else { const all = kids(pid); execSync('kill -STOP ' + all.join(' ')); await new Promise((r) => setTimeout(r, secs * 1000)); execSync('kill -CONT ' + all.join(' ')); }
log('back'); for (const w of [2000, 6000, 12000, 20000, 30000]) { await p.waitForTimeout(w); log(JSON.stringify(await look()).slice(0, 90), await auto()); }
await p.screenshot({ path: 'phone-' + mode + secs + '.png' }); await b.close(); await srv.close(); })().catch((e) => { console.log('ERR', e.message); process.exit(1); });
