import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const createHostPath = path.resolve(__dirname, '../../../server/src/Web/AdminPanel/Pages/CreateHostAccount.razor');
const createHostScriptPath = path.resolve(__dirname, '../../../server/src/Web/AdminPanel/Scripts/createHostAccount.ts');
const createHostJsPath = path.resolve(__dirname, '../../../server/src/Web/AdminPanel/wwwroot/js/createHostAccount.js');

test('A4: AdminPanel create-host-account hides the form behind host verification and DB readiness', () => {
  assert.equal(fs.existsSync(path.resolve(__dirname, '../public/control.html')), false);
  assert.equal(fs.existsSync(path.resolve(__dirname, '../src/controlPage.ts')), false);

  const razor = fs.readFileSync(createHostPath, 'utf8');
  const script = fs.readFileSync(createHostScriptPath, 'utf8');

  assert.match(razor, /id="haGoogleBtn"[^>]*disabled/);
  assert.match(razor, /action="\/auth\/google\/first-host\/start"/);
  assert.match(razor, /id="haOfflineSection"[^>]*d-none/);
  assert.match(razor, /id="haForm"/);
  assert.match(razor, /id="haSubmit"[^>]*disabled/);
  assert.match(razor, /id="haRefusedBox"[^>]*class="[^"]*d-none/);
  assert.match(razor, /id="haWaitBox"/);
  assert.match(razor, /id="haDisclaimerBox"/);
  assert.match(razor, /id="haDisclaimerCheck"/);
  assert.doesNotMatch(razor, /haOfflineDisclaimerCheck/, 'one tick for Google and offline');
  assert.ok(razor.indexOf('id="haDisclaimerCheck"') < razor.indexOf('id="haGoogleForm"'));
  assert.ok(razor.indexOf('id="haPasswordSafeNotice"') > razor.indexOf('id="haOfflineSection"'));
  assert.match(script, /\/api\/host-setup\/browser-status/);
  assert.match(script, /\/api\/host-setup\/browser-first-account/);
  assert.match(script, /\/auth\/google\/first-host\/start/);
  assert.match(script, /X-HNMO-Host-Request/);
  assert.match(script, /\/finish-setup/);
});

test('L3 UX: one tick for both ways waits until the agreement was opened, buttons remain clickable, unchecked submit prompts inline EN/VI and focuses, and VI switches PageHelp', async () => {
  const makeClassList = (initial = []) => {
    const set = new Set(initial);
    return {
      contains: (c) => set.has(c),
      toggle: (c, force) => {
        if (force === undefined) {
          if (set.has(c)) { set.delete(c); return false; }
          set.add(c); return true;
        }
        if (force) set.add(c); else set.delete(c);
        return force;
      },
      toString: () => [...set].join(' '),
    };
  };

  const makeEl = (id, initialClasses = []) => {
    const listeners = new Map();
    const attrs = new Map();
    const el = {
      id,
      checked: false,
      disabled: false,
      value: '',
      textContent: '',
      dataset: {},
      focused: false,
      scrolled: false,
      classList: makeClassList(initialClasses),
      get className() { return el.classList.toString(); },
      set className(val) { el.classList = makeClassList(String(val).split(/\s+/).filter(Boolean)); },
      setAttribute: (k, v) => attrs.set(k, String(v)),
      getAttribute: (k) => attrs.get(k) ?? null,
      removeAttribute: (k) => attrs.delete(k),
      addEventListener: (ev, fn) => {
        const list = listeners.get(ev) ?? [];
        list.push(fn);
        listeners.set(ev, list);
      },
      dispatch: (ev) => {
        const event = { preventDefault() {} };
        for (const fn of listeners.get(ev) ?? []) fn(event);
      },
      focus: () => { el.focused = true; },
      scrollIntoView: () => { el.scrolled = true; },
      querySelector: () => null,
    };
    return el;
  };

  const pageHelpSummary = makeEl('ph-summary');
  const pageHelpLabel = makeEl('ph-label');
  const pageHelpLine = makeEl('ph-line');
  const pageHelpText = makeEl('ph-text');
  const pageHelp = makeEl('page-help');
  pageHelp.querySelector = (sel) => {
    if (sel === '.page-help__summary') return pageHelpSummary;
    if (sel === '.page-help__label') return pageHelpLabel;
    if (sel === '.page-help__line') return pageHelpLine;
    if (sel === '.page-help__text') return pageHelpText;
    return null;
  };

  const els = {
    hostAccountCard: makeEl('hostAccountCard'),
    haStatusMsg: makeEl('haStatusMsg', ['d-none']),
    haRefusedBox: makeEl('haRefusedBox', ['d-none']),
    haWaitBox: makeEl('haWaitBox'),
    haGoogleSection: makeEl('haGoogleSection'),
    haOfflineSection: makeEl('haOfflineSection', ['d-none']),
    haOfflineToggle: makeEl('haOfflineToggle'),
    haDisclaimerCheck: makeEl('haDisclaimerCheck'),
    haAgreementHint: makeEl('haAgreementHint'),
    haGoogleForm: makeEl('haGoogleForm'),
    haGoogleBtn: makeEl('haGoogleBtn'),
    haForm: makeEl('haForm'),
    haSubmit: makeEl('haSubmit'),
    'page-help': pageHelp,
  };
  const summary = makeEl('agreement-title');
  const details = makeEl('agreement-text');
  details.open = true;
  details.querySelector = (sel) => (sel === 'summary' ? summary : null);
  els.haGoogleBtn.disabled = true;
  els.haSubmit.disabled = true;

  const prevGlobals = {
    document: globalThis.document,
    window: globalThis.window,
    location: globalThis.location,
    localStorage: globalThis.localStorage,
    fetch: globalThis.fetch,
  };

  try {
    const store = new Map();
    globalThis.document = {
      documentElement: { lang: 'en' },
      title: '',
      getElementById: (id) => els[id] ?? null,
      querySelector: (sel) => (sel === '#haDisclaimerBox details' ? details : null),
      querySelectorAll: () => [],
    };
    globalThis.window = {
      setTimeout: () => 1,
      clearTimeout: () => {},
    };
    globalThis.location = {
      search: '',
      origin: 'http://127.0.0.1:8095',
      replace: () => {},
      assign: () => {},
    };
    globalThis.localStorage = {
      getItem: (k) => store.get(k) ?? null,
      setItem: (k, v) => store.set(k, v),
    };
    globalThis.fetch = async (url) => {
      assert.equal(url, '/api/host-setup/browser-status');
      return {
        status: 200,
        ok: true,
        json: async () => ({ databaseReady: true, needsFirstAccount: true, hostAccountReady: false }),
      };
    };

    const mod = await import(`${pathToFileURL(createHostJsPath).href}?t=${Date.now()}`);
    mod.initCreateHostAccount();
    await new Promise((r) => setTimeout(r, 20));

    // Buttons become clickable even while the box is unchecked.
    assert.equal(els.haGoogleBtn.disabled, false);
    assert.equal(els.haSubmit.disabled, false);

    // The text folds up, and the tick can't be set before it was opened once.
    assert.equal(details.open, false);
    assert.equal(els.haDisclaimerCheck.disabled, true);
    details.dispatch('toggle'); // the browser's late event for the page's own folding
    assert.equal(els.haDisclaimerCheck.disabled, true);
    els.haDisclaimerCheck.checked = true;
    els.haGoogleForm.dispatch('submit');
    assert.equal(els.haStatusMsg.textContent, 'Click the title of the agreement to open and read it first; then you can tick this box.');
    assert.equal(summary.focused, true);
    els.haDisclaimerCheck.checked = false;

    // Opened, then folded up again: the tick stays possible, the hint and the message are gone.
    details.open = true;
    details.dispatch('toggle');
    details.open = false;
    details.dispatch('toggle');
    assert.equal(els.haDisclaimerCheck.disabled, false);
    assert.equal(els.haAgreementHint.classList.contains('d-none'), true);
    assert.equal(els.haStatusMsg.classList.contains('d-none'), true);

    // EN Google click while unchecked -> inline red prompt, focused, scrolled.
    els.haGoogleForm.dispatch('submit');
    assert.equal(els.haStatusMsg.textContent, 'Read the agreement and tick the box below it first.');
    assert.equal(els.haDisclaimerCheck.focused, true);
    assert.equal(els.haDisclaimerCheck.scrolled, true);

    // The shared switch reloads the page in Vietnamese -> an old choice of the browser doesn't override it.
    store.set('hnmo_lang', 'en');
    globalThis.document.documentElement.lang = 'vi';
    const viMod = await import(`${pathToFileURL(createHostJsPath).href}?t=vi${Date.now()}`);
    viMod.initCreateHostAccount();
    await new Promise((r) => setTimeout(r, 20));
    details.open = true;
    details.dispatch('toggle');
    els.haGoogleForm.dispatch('submit');
    assert.equal(els.haStatusMsg.textContent, 'Hãy đọc bản cam kết và tích vào ô bên dưới trước.');
    assert.equal(pageHelpLabel.textContent, 'Trợ giúp');
    assert.match(pageHelpText.textContent, /Tạo tài khoản quản trị viên đầu tiên/);

    // VI Offline submit while unchecked -> the same box above is asked for.
    els.haDisclaimerCheck.focused = false;
    els.haForm.dispatch('submit');
    assert.equal(els.haStatusMsg.textContent, 'Hãy đọc bản cam kết và tích vào ô bên dưới trước.');
    assert.equal(els.haDisclaimerCheck.focused, true);

    // The tick clears the message and both ways send it with "opened".
    els.haDisclaimerCheck.checked = true;
    els.haDisclaimerCheck.dispatch('change');
    assert.equal(els.haStatusMsg.classList.contains('d-none'), true);
    els.haServerName = Object.assign(makeEl('haServerName'), { value: 'Saigon MU' });
    els.haName = Object.assign(makeEl('haName'), { value: 'admin' });
    els.haServerName = Object.assign(makeEl('haServerName'), { value: 'MyTestServer' });
    els.haPassword = Object.assign(makeEl('haPassword'), { value: 'twelve-letters' });
    els.haConfirm = Object.assign(makeEl('haConfirm'), { value: 'twelve-letters' });
    els.hostAccountCard.dataset = { disclaimerVersion: 'v', disclaimerLanguage: 'vi' };
    const sent = [];
    globalThis.fetch = async (url, init) => {
      sent.push([url, JSON.parse(init.body)]);
      return { status: 400, ok: false, json: async () => ({ status: 'InvalidName' }) };
    };
    for (const form of [els.haGoogleForm, els.haForm]) {
      form.dispatch('submit');
      await new Promise((r) => setTimeout(r, 20));
    }
    // Both languages' copies of the script listen to the same fake forms.
    assert.deepEqual([...new Set(sent.map(([url]) => url))], ['/auth/google/first-host/start', '/api/host-setup/browser-first-account']);
    for (const [, body] of sent) {
      assert.deepEqual([body.disclaimerAccepted, body.disclaimerVersion, body.language, body.opened], [true, 'v', 'vi', true]);
    }
    assert.match(els.haStatusMsg.textContent, /không có dấu cách/);
  } finally {
    globalThis.document = prevGlobals.document;
    globalThis.window = prevGlobals.window;
    globalThis.location = prevGlobals.location;
    globalThis.localStorage = prevGlobals.localStorage;
    globalThis.fetch = prevGlobals.fetch;
  }
});
