import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { runInNewContext } from 'node:vm';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, '..');
const repoRoot = path.resolve(webRoot, '../..');

const EN_CREDIT = 'Powered by HNMO, developed by HenryN';
const VI_CREDIT = 'Vận hành bởi HNMO, phát triển bởi HenryN';

const OLD_CREDIT = 'made ' + 'by HenryN';
const OLD_RESOURCE_KEY = 'PoweredByHnmo' + 'MadeBy';

function walkFiles(dir, predicate, out = []) {
  if (!fs.existsSync(dir)) return out;
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      if (entry.name === 'node_modules' || entry.name === 'bin' || entry.name === 'obj' || entry.name === 'out' || entry.name === 'js') continue;
      walkFiles(full, predicate, out);
    } else if (entry.isFile() && predicate(full)) {
      out.push(full);
    }
  }
  return out;
}

const SOURCE_ROOTS = [
  'client/web/public',
  'client/web/src',
  'client/web/bridge',
  'client/web/tray',
  'client/web/tests',
  'client/web/launcher-tests',
  'server/src',
  'server/tests',
  'client/src/Localization',
  'client/src/bin/Data/Interface/RmlUi',
  'client/src/source',
  'client/tests',
];

function findSourceOccurrences(needle) {
  const hits = [];
  for (const rootRel of SOURCE_ROOTS) {
    const root = path.join(repoRoot, rootRel);
    for (const file of walkFiles(root, (f) => /\.(html|css|ts|tsx|js|mjs|cs|razor|resx|rml|rcss|cpp|h)$/i.test(f))) {
      const rel = path.relative(repoRoot, file).replace(/\\/g, '/');
      const text = fs.readFileSync(file, 'utf8');
      if (text.includes(needle)) hits.push(rel);
    }
  }
  return hits;
}

test('no source, markup, localization, or test file outside docs/reference uses the retired attribution phrase', () => {
  const hits = findSourceOccurrences(OLD_CREDIT);
  assert.deepEqual(hits, [], `Unexpected retired attribution occurrences:\n${hits.join('\n')}`);
});

test('no source, markup, localization, or test file outside docs/reference uses the retired PoweredByHnmo made-by resource key', () => {
  const hits = findSourceOccurrences(OLD_RESOURCE_KEY);
  assert.deepEqual(hits, [], `Unexpected retired resource key occurrences:\n${hits.join('\n')}`);
});

test('all public website HTML pages render server-side protected #hnmo-dev-credit markup', () => {
  const pages = [
    'home.html',
    'index.html',
    'topup.html',
    'information.html',
    'account.html',
    'guide.html',
    'calculator.html',
    'tracker.html',
    'jewel-history.html',
    'pvp-history.html',
  ];
  for (const page of pages) {
    const html = fs.readFileSync(path.join(webRoot, 'public', page), 'utf8');
    const match = html.match(/<small[^>]*id="hnmo-dev-credit"[^>]*>([\s\S]*?)<\/small>/);
    assert.ok(match, `${page} must include server-rendered <small id="hnmo-dev-credit">`);
    assert.match(match[0], /class="[^"]*\bhnmo-dev-credit\b[^"]*"/, `${page} credit must carry .hnmo-dev-credit`);
    assert.match(match[0], /class="[^"]*\bwebsite-powered-by\b[^"]*"/, `${page} credit must carry .website-powered-by`);
    assert.match(match[0], /style="[^"]*display:\s*block[^"]*visibility:\s*visible[^"]*opacity:\s*1/i, `${page} credit must include protective inline style`);
    assert.equal(match[1].trim(), EN_CREDIT, `${page} must contain exact EN credit`);
    assert.match(html, /href="\/website-shell\.css"/, `${page} must load /website-shell.css`);
    assert.match(html, /\/js\/websiteThemeEntry\.js/, `${page} must load /js/websiteThemeEntry.js`);
  }
});

test('website-shell.css defines non-overridable !important rules for #hnmo-dev-credit', () => {
  const css = fs.readFileSync(path.join(webRoot, 'public', 'website-shell.css'), 'utf8');
  const ruleMatch = css.match(/#hnmo-dev-credit\s*,\s*\.hnmo-dev-credit\s*\{([^}]*)\}/);
  assert.ok(ruleMatch, 'website-shell.css must define #hnmo-dev-credit, .hnmo-dev-credit rule');
  const body = ruleMatch[1];
  for (const prop of ['display:', 'visibility:', 'opacity:', 'color:', 'background:', 'min-height:', 'font:']) {
    assert.ok(body.includes(prop), `website-shell.css rule missing ${prop}`);
    const propMatch = body.match(new RegExp(`${prop.replace(':', '')}\\s*:[^;]*!important`, 'i'));
    assert.ok(propMatch, `website-shell.css rule must mark ${prop} !important`);
  }
});

test('starting.html renders EN/VI credit footer and startingPage.ts updates it on language toggle without innerHTML', () => {
  const html = fs.readFileSync(path.join(webRoot, 'public', 'starting.html'), 'utf8');
  const script = fs.readFileSync(path.join(webRoot, 'src', 'startingPage.ts'), 'utf8');
  assert.match(html, /<footer[^>]*id="hnmo-dev-credit"[^>]*class="[^"]*\bhnmo-dev-credit\b[^"]*"[^>]*>/);
  assert.ok(html.includes(EN_CREDIT), 'starting.html missing EN credit');
  assert.ok(script.includes(EN_CREDIT), 'startingPage.ts missing EN credit');
  assert.ok(script.includes(VI_CREDIT), 'startingPage.ts missing VI credit');
  assert.match(script, /credit:\s*['"]Powered by HNMO, developed by HenryN/);
  assert.match(script, /credit:\s*['"]Vận hành bởi HNMO, phát triển bởi HenryN/);
  assert.doesNotMatch(html, /innerHTML/);
  assert.doesNotMatch(script, /innerHTML/);
});

test('CreateHostAccount (LoginLayout) and control-recovery.html render EN/VI credit with "developed by HenryN"', () => {
  assert.equal(fs.existsSync(path.join(webRoot, 'public', 'control.html')), false);
  assert.equal(fs.existsSync(path.join(webRoot, 'src', 'controlPage.ts')), false);

  const createHost = fs.readFileSync(path.join(repoRoot, 'server/src/Web/AdminPanel/Pages/CreateHostAccount.razor'), 'utf8');
  const createHostScript = fs.readFileSync(path.join(repoRoot, 'server/src/Web/AdminPanel/Scripts/createHostAccount.ts'), 'utf8');
  const loginLayout = fs.readFileSync(path.join(repoRoot, 'server/src/Web/AdminPanel/Components/Layout/LoginLayout.razor'), 'utf8');
  assert.match(createHost, /@layout\s+HNMO\.Web\.AdminPanel\.Components\.Layout\.LoginLayout/);
  assert.match(loginLayout, /id="hnmo-dev-credit"/);
  assert.ok(createHostScript.includes(EN_CREDIT), 'createHostAccount.ts missing EN credit');
  assert.ok(createHostScript.includes(VI_CREDIT), 'createHostAccount.ts missing VI credit');

  const recovery = fs.readFileSync(path.join(webRoot, 'public', 'control-recovery.html'), 'utf8');
  const recoveryScript = fs.readFileSync(path.join(webRoot, 'src', 'controlRecoveryPage.ts'), 'utf8');
  assert.match(recovery, /<footer[^>]*id="hnmo-dev-credit"[^>]*>/);
  assert.ok(recovery.includes(EN_CREDIT), 'control-recovery.html missing EN credit');
  assert.ok(recoveryScript.includes(EN_CREDIT), 'controlRecoveryPage.ts missing EN credit');
  assert.ok(recoveryScript.includes(VI_CREDIT), 'controlRecoveryPage.ts missing VI credit');
});

test('calculator.ts updates documentElement.lang and serverSelectWindow.ts binds EN/VI developer_credit', () => {
  const calcSrc = fs.readFileSync(path.join(webRoot, 'src', 'calculator.ts'), 'utf8');
  assert.match(calcSrc, /document\.documentElement\.lang\s*=\s*lang/);

  const srvSrc = fs.readFileSync(path.join(webRoot, 'src', 'ui', 'serverSelectWindow.ts'), 'utf8');
  assert.ok(srvSrc.includes(EN_CREDIT), 'serverSelectWindow.ts must include EN credit');
  assert.ok(srvSrc.includes(VI_CREDIT), 'serverSelectWindow.ts must include VI credit');
  assert.match(srvSrc, /developer_credit\s*:/);
});

test('RmlUi login and server_select markup and theme RCSS define #developer_credit', () => {
  const rmlUiRoot = path.join(repoRoot, 'client/src/bin/Data/Interface/RmlUi');
  for (const rel of ['login.rml', 'server_select.rml', 'themes/modern/login.rml', 'themes/classic/login.rml']) {
    const content = fs.readFileSync(path.join(rmlUiRoot, rel), 'utf8');
    assert.match(content, /id="developer_credit"[\s\S]*\{\{developer_credit\}\}/, `${rel} missing #developer_credit`);
  }
  for (const theme of ['legacy', 'modern', 'classic']) {
    const loginCss = fs.readFileSync(path.join(rmlUiRoot, 'themes', theme, 'login.rcss'), 'utf8');
    const serverCss = fs.readFileSync(path.join(rmlUiRoot, 'themes', theme, 'server_select.rcss'), 'utf8');
    assert.match(loginCss, /developer-credit/, `${theme}/login.rcss missing developer-credit style`);
    assert.match(serverCss, /#developer_credit/, `${theme}/server_select.rcss missing #developer_credit style`);
  }
});

test('websiteThemeEntry adopts existing #hnmo-dev-credit without duplicating and switches EN/VI live', async () => {
  const mod = await import(pathToFileURL(path.join(webRoot, 'public/js/websiteThemeEntry.js')).href);
  assert.equal(typeof mod.mountWebsiteCredit, 'function');

  const observers = [];
  const makeEl = (tagName) => ({
    tagName: tagName.toUpperCase(),
    id: '',
    className: '',
    textContent: '',
    dataset: {},
    children: [],
    style: {
      cssText: '',
      setProperty(k, v) { this[k] = v; },
    },
    append(...nodes) {
      for (const n of nodes) {
        if (!this.children.includes(n)) this.children.push(n);
      }
    },
    querySelector(sel) {
      if (sel === '#hnmo-dev-credit') return this.children.find((c) => c.id === 'hnmo-dev-credit') ?? null;
      return null;
    },
  });

  const existing = makeEl('small');
  existing.id = 'hnmo-dev-credit';
  existing.className = 'hnmo-dev-credit website-powered-by';
  const footer = makeEl('footer');
  footer.append(existing);

  const prevDoc = globalThis.document;
  const prevObserver = globalThis.MutationObserver;
  globalThis.MutationObserver = class {
    constructor(cb) { this.cb = cb; observers.push(this); }
    observe() {}
  };
  globalThis.document = {
    documentElement: { lang: 'en' },
    body: { dataset: { websitePage: 'home' }, append() {} },
    createElement: makeEl,
    getElementById: (id) => (id === 'hnmo-dev-credit' ? existing : null),
    querySelector: (sel) => (sel === 'body > footer' ? footer : null),
  };

  try {
    mod.mountWebsiteCredit();
    assert.equal(footer.children.length, 1, 'must reuse existing #hnmo-dev-credit instead of duplicating');
    assert.equal(existing.textContent, EN_CREDIT);

    globalThis.document.documentElement.lang = 'vi';
    for (const obs of observers) obs.cb();
    assert.equal(existing.textContent, VI_CREDIT);
  } finally {
    globalThis.document = prevDoc;
    globalThis.MutationObserver = prevObserver;
  }
});
