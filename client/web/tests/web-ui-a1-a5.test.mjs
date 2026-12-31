import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { sanitizeCharacterNameInput, validateCharacterName } from '../public/js/net/session.js';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, '..');

test('A2: character name input strips spaces/symbols and validates 3-10 alphanumeric chars in EN and VI', () => {
  assert.equal(sanitizeCharacterNameInput('Rhoen73 as'), 'Rhoen73as');
  assert.equal(sanitizeCharacterNameInput('Ab!@#123456789'), 'Ab12345678');
  assert.equal(validateCharacterName('Rhoen73', 'en'), null);
  assert.equal(validateCharacterName('Abc', 'en'), null);
  assert.equal(validateCharacterName('Rhoen73 as', 'en'), 'Names can use only letters and numbers, 3–10 characters.');
  assert.equal(validateCharacterName('Ab', 'vi'), 'Tên nhân vật chỉ được dùng chữ cái và chữ số, 3–10 ký tự.');
  assert.equal(validateCharacterName('12345678901', 'en'), 'Names can use only letters and numbers, 3–10 characters.');
});

test('A1: enterGame reloads with new hash when already on /index.html or /', async () => {
  const prevWindow = globalThis.window;
  const prevLocation = globalThis.location;
  const prevFetch = globalThis.fetch;
  const prevBroadcastChannel = globalThis.BroadcastChannel;
  const prevTimeout = AbortSignal.timeout;
  try {
    let reloaded = 0;
    const loc = {
      origin: 'http://127.0.0.1:18081',
      href: 'http://127.0.0.1:18081/index.html',
      pathname: '/index.html',
      hash: '',
      reload() { reloaded += 1; },
    };
    globalThis.BroadcastChannel = undefined;
    AbortSignal.timeout = () => new AbortController().signal;
    globalThis.window = {
      dispatchEvent() { return true; },
      fetch: async (input) => {
        const url = String(input);
        if (url.endsWith('/portal/session')) {
          return new Response(JSON.stringify({ authenticated: true }), { status: 200 });
        }
        if (url.endsWith('/portal/login-ticket')) {
          return new Response(JSON.stringify({ ticket: 't123', loginName: 'test400' }), { status: 200 });
        }
        throw new Error(`Unexpected fetch: ${url}`);
      },
    };
    globalThis.location = loc;
    globalThis.fetch = globalThis.window.fetch;

    const { enterGame } = await import('../public/js/websiteSession.js');
    await enterGame();
    assert.equal(reloaded, 1);
    assert.match(loc.hash, /ticket=t123/);
    assert.match(loc.hash, /account=test400/);
  } finally {
    globalThis.window = prevWindow;
    globalThis.location = prevLocation;
    globalThis.fetch = prevFetch;
    globalThis.BroadcastChannel = prevBroadcastChannel;
    AbortSignal.timeout = prevTimeout;
  }
});

test('A3/A4/A5: #hudTools gear drawer removed from index.html and actions moved into SysMenu', () => {
  const html = fs.readFileSync(path.join(webRoot, 'public/index.html'), 'utf8');
  const menu = fs.readFileSync(path.join(webRoot, 'src/ui/menuWindows.ts'), 'utf8');
  assert.doesNotMatch(html, /id="hudToolsToggle"/);
  assert.doesNotMatch(html, /id="hnmoBugButton"/);
  assert.doesNotMatch(html, /id="switchCharacterButton"/);
  assert.match(menu, /btn_switch_character/);
  assert.match(menu, /btn_language/);
  assert.match(menu, /btn_report_bug/);
  assert.match(html, /--helper-bar-top/);
  assert.match(html, /--helper-bar-height/);
});

test('Themes, data-points, season link preservation & A5 phone QR checks', () => {
  const themesCss = fs.readFileSync(path.join(webRoot, 'public/website-themes.css'), 'utf8');
  assert.match(themesCss, /:root\[data-website-theme="parchment"\]/);
  assert.match(themesCss, /\.world-card,\.coin,\.reset-card,\.safety-box,\.help-box/);
  assert.match(themesCss, /\.theme-sanctuary-column section h2/);
  assert.match(themesCss, /\.event-list,\.server-guide-grid/);
  assert.match(themesCss, /#fffaf0!important/);
  assert.match(themesCss, /button:not\(:where\(\.secondary,\.small-button,\.play-realm-card,/);
  assert.match(themesCss, /:is\(\.secondary,\.small-button,\.play-realm-card,button\[aria-pressed="false"\]\)\s*\{background:var\(--panel\);color:var\(--gold\)/);
  assert.match(themesCss, /#accountVipRealms button:not\(\[aria-pressed="true"\]\),#accountHistoryTabs button:not\(\[aria-pressed="true"\]\),#accountRealmSwitcher button:not\(\[aria-pressed="true"\]\):not\(\[aria-current="true"\]\)/);

  const themeLayoutSrc = fs.readFileSync(path.join(webRoot, 'src/websiteThemeLayout.ts'), 'utf8');
  assert.match(themeLayoutSrc, /\['adventure',\s*\[[^\]]*'arena'[^\]]*\]\]/);

  const homeCss = fs.readFileSync(path.join(webRoot, 'public/home.css'), 'utf8');
  assert.match(homeCss, /\.season-picker\[hidden\]\s*\{\s*display:\s*none\s*!important;/);

  const homeHtml = fs.readFileSync(path.join(webRoot, 'public/home.html'), 'utf8');
  assert.match(homeHtml, /id="phone-qr"/);

  const guideHtml = fs.readFileSync(path.join(webRoot, 'public/guide.html'), 'utf8');
  assert.doesNotMatch(guideHtml, /th:nth-child\(3\),\s*td:nth-child\(3\)\s*\{\s*display:\s*none/);

  const calcSrc = fs.readFileSync(path.join(webRoot, 'src/calculator.ts'), 'utf8');
  assert.match(calcSrc, /loadGameName/);
  assert.match(calcSrc, /hnmo\.language/);
  assert.match(calcSrc, /var\(--gold\)/);
  assert.doesNotMatch(calcSrc, /'#f1cf7a'/);

  const giftBoxSrc = fs.readFileSync(path.join(webRoot, 'src/accountGiftBox.ts'), 'utf8');
  assert.match(giftBoxSrc, /var\(--panel/);

  const escrowSrc = fs.readFileSync(path.join(webRoot, 'src/escrowAccount.ts'), 'utf8');
  assert.match(escrowSrc, /hnmo-escrow-account-section/);
  const dashboardCss = fs.readFileSync(path.join(webRoot, 'public/account-dashboard.css'), 'utf8');
  assert.match(dashboardCss, /\.hnmo-escrow-account-section[\s\S]*var\(--panel\)/);

  const sessionSrc = fs.readFileSync(path.join(webRoot, 'src/websiteSession.ts'), 'utf8');
  assert.match(sessionSrc, /readLaunchParamsFromUrl\(location\.hash \?\? '', location\.search \?\? ''\)\.season/);
  assert.match(sessionSrc, /appendSeasonToUrl\('\/account\.html\?play=1', season\)/);
  assert.match(sessionSrc, /hashParams\.set\('season',\s*(?:targetSeason|season)\)/);
});

test('on phones the season buttons of the account page stand two in a row over the whole width', () => {
  const css = fs.readFileSync(new URL('../public/account-dashboard.css', import.meta.url), 'utf8');
  const phone = css.slice(css.indexOf('@media (max-width: 600px)'));
  assert.match(phone.slice(0, phone.indexOf('\n}')), /#accountRealmSwitcher \{ display: grid; grid-template-columns: repeat\(2, minmax\(0, 1fr\)\); grid-column: 1 \/ -1;/);
  const page = fs.readFileSync(new URL('../src/accountPage.ts', import.meta.url), 'utf8');
  assert.doesNotMatch(page, /switcher\.style/, 'a style on the element would win over the style sheet');
});
