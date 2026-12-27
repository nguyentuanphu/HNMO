import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { completeLater, retryQuickFailures } from '../public/js/ui/pictureRetry.js';
import { syncImages } from '../public/js/ui/fieldEventDocs.js';
import { pictureOf } from '../public/js/ui/miniMap.js';
import { syncTouchSkillIcon } from '../public/js/ui/mobileHud.js';
import { applyDecorator, prepareDocument, syncGameImage } from '../public/js/ui/rml.js';

function clock() {
  let time = 0;
  const waited = [];
  return { waited, pass: (ms) => { time += ms; }, now: () => time, sleep: async (ms) => { waited.push(ms); time += ms; } };
}

test('a picture that fails once is asked for again', async () => {
  const c = clock();
  let asked = 0;
  const value = await retryQuickFailures(async () => { if (++asked === 1) throw new Error('dropped'); return 'picture'; }, c);
  assert.equal(value, 'picture');
  assert.deepEqual(c.waited, [250]);
});

test('a missing file is an answer, not a failure', async () => {
  let asked = 0;
  assert.equal(await retryQuickFailures(async () => { asked++; return null; }, clock()), null);
  assert.equal(asked, 1);
});

test('three quick failures in a row are reported', async () => {
  const c = clock();
  let asked = 0;
  await assert.rejects(retryQuickFailures(async () => { asked++; throw new Error('busy'); }, c), /busy/);
  assert.equal(asked, 3);
});

test('a request that ran into its time limit is not repeated', async () => {
  const c = clock();
  let asked = 0;
  await assert.rejects(retryQuickFailures(async () => { asked++; c.pass(30_000); throw new Error('timed out'); }, c), /timed out/);
  assert.equal(asked, 1);
});

// ---------- the renderer (ui/rml.ts) with a faked server, page and clock ----------

const ROOT = '/data/Interface/RmlUi/themes/legacy';

/** `answer(path)` is a picture's HTTP status, or a promise of it; `texts` are the documents and stylesheets. */
function fakePage(t, answer, texts = {}) {
  let time = 1_000_000;
  const asked = [];
  t.mock.method(performance, 'now', () => time);
  t.mock.method(console, 'warn', () => {});
  t.mock.timers.enable({ apis: ['setTimeout'] });
  const before = { fetch: globalThis.fetch, document: globalThis.document, createImageBitmap: globalThis.createImageBitmap, DOMParser: globalThis.DOMParser };
  t.after(() => { Object.assign(globalThis, before); });
  globalThis.fetch = async (url) => {
    if (/\.(rml|rcss|ini)$/.test(url)) return new Response(texts[url] ?? '', { status: url in texts ? 200 : 404 });
    asked.push(url);
    const status = await answer(url);
    return new Response(status === 200 ? new Uint8Array([0xff, 0xd8, 0, 0]) : '', { status });
  };
  globalThis.createImageBitmap = async () => ({ width: 8, height: 8 });
  globalThis.document = {
    createElement: () => ({ width: 0, height: 0, getContext: () => ({ drawImage() {} }), toBlob: (done) => done(new Blob(['png'])), toDataURL: () => 'data:image/png;base64,' }),
  };
  globalThis.DOMParser = class {
    parseFromString(text) {
      const links = [...text.matchAll(/href="([^"]+)"/g)].map((m) => ({ getAttribute: () => m[1] }));
      return { body: { getAttribute: () => null }, querySelectorAll: (selector) => (selector.startsWith('link') ? links : []) };
    }
  };
  const settle = async () => { for (let i = 0; i < 5; i++) await new Promise((resolve) => { setImmediate(resolve); }); };
  return {
    asked,
    now: () => time,
    settle,
    /** Lets `ms` pass in frames of 50 ms, with `frame` called on each. */
    async pass(ms, frame = () => {}) {
      for (let left = ms; left > 0; left -= 50) { time += 50; t.mock.timers.tick(50); frame(); await settle(); }
    },
  };
}

function image(src) {
  const attributes = new Map();
  return {
    dataset: { rmlSrc: src }, attributes,
    setAttribute: (name, value) => attributes.set(name, value), removeAttribute: (name) => attributes.delete(name),
  };
}

function windowOf(name, pictures) {
  const texts = { [`${ROOT}/${name}.rml`]: pictures.map((_, i) => `<link href="${name}${i}.rcss">`).join('') };
  pictures.forEach((picture, i) => { texts[`${ROOT}/${name}${i}.rcss`] = `#p${i} { decorator: image(${picture}); }`; });
  return texts;
}

/** Opens a window and reports how long it took on the faked clock. */
async function open(page, name) {
  const start = page.now();
  let result;
  void prepareDocument(name, true).then((prepared) => { result = { prepared, ms: page.now() - start }; });
  for (let i = 0; i < 1000 && !result; i++) await page.pass(50);
  assert.ok(result, 'the window opened');
  return result;
}

test('a window with failing pictures in several stylesheets opens at most about 1.5 s late', async (t) => {
  let status = 503;
  const page = fakePage(t, () => status, windowOf('busy', ['b0.tga', 'b1.tga', 'b2.tga', 'b3.tga']));
  const first = await open(page, 'busy');
  assert.ok(first.ms <= 1600, `opened after ${first.ms} ms`);
  assert.equal(first.prepared.complete, false);
  await page.pass(5000);
  status = 200;
  page.asked.length = 0;
  const second = await open(page, 'busy');
  assert.equal(page.asked.length, 4, 'the missing pictures are asked for again');
  assert.equal(second.prepared.complete, true);
  assert.equal(second.prepared.css.match(/url\("blob:/g).length, 4);
});

test('a second request that hangs does not hold the window up', async (t) => {
  let asked = 0;
  const page = fakePage(t, () => (++asked === 1 ? 503 : new Promise(() => {})), windowOf('hang', ['h0.tga']));
  const { prepared, ms } = await open(page, 'hang');
  assert.ok(ms <= 1600, `opened after ${ms} ms`);
  assert.equal(prepared.complete, false);
});

test('a picture that is only slow is still waited for', async (t) => {
  const page = fakePage(t, () => new Promise((resolve) => { setTimeout(() => resolve(200), 6000); }), windowOf('slow', ['s0.tga']));
  const { prepared, ms } = await open(page, 'slow');
  assert.ok(ms >= 6000);
  assert.equal(prepared.complete, true);
});

const skillButton = () => ({ classList: { toggle() {} }, icon: { dataset: {}, style: {} } });
const eventImage = (src) => ({ dataset: {}, style: {}, src, getAttribute(name) { return name === 'src' ? this.src : null; } });
const syncEventImage = (e) => syncImages({ root: { querySelectorAll: () => [e] } });
const SKILL = 214, OTHER_SKILL = 215;

for (const [kind, element, sync, shown] of [
  ['image', () => image('../../hud1.tga'), syncGameImage, (e) => e.attributes.has('src')],
  ['touch skill icon', skillButton, (e) => syncTouchSkillIcon(e, e.icon, SKILL, true), (e) => /blob:/.test(e.icon.style.background)],
  ['event window image', () => eventImage('../../event1.tga'), syncEventImage, (e) => /data:/.test(e.style.content)],
  ['decorator', () => ({ dataset: {}, style: {} }), (e) => applyDecorator(e, 'image(hud2.tga)'), (e) => /blob:/.test(e.style.background)],
]) {
  test(`a bound ${kind} that failed comes back in a window that stays open, without a request storm`, async (t) => {
    let status = 503;
    const page = fakePage(t, () => status);
    const elements = [element(), element()];
    const frame = () => { for (const e of elements) sync(e); };
    frame();
    await page.pass(60_000, frame);
    // Rounds of three requests, 2, 4, 8, 16... s apart.
    assert.equal(page.asked.length % 3, 0);
    assert.ok(page.asked.length >= 9 && page.asked.length <= 18, `${page.asked.length} requests in a minute`);
    assert.ok(!elements.some(shown));
    status = 200;
    await page.pass(61_000, frame);
    assert.ok(elements.every(shown));
    const asked = page.asked.length;
    await page.pass(5000, frame);
    assert.equal(page.asked.length, asked, 'a picture that is shown is not asked for again');
  });
}

test('a missing file is not asked for again on each frame', async (t) => {
  const page = fakePage(t, () => 404);
  const img = image('../../none.tga');
  await page.pass(10_000, () => syncGameImage(img));
  assert.equal(page.asked.length, 1);
});

test('a late failure leaves the newer picture alone', async (t) => {
  const page = fakePage(t, (url) => (url.includes('old') ? 503 : 200));
  const img = image('../../old1.tga');
  const box = { dataset: {}, style: {} };
  syncGameImage(img);
  applyDecorator(box, 'image(old2.tga)');
  await page.settle();
  img.dataset.rmlSrc = '../../new1.tga';
  syncGameImage(img);
  applyDecorator(box, 'image(new2.tga)');
  await page.pass(3000);
  assert.equal(img.dataset.rmlShown, '../../new1.tga#');
  assert.ok(img.attributes.has('src'));
  assert.equal(box.dataset.decorator, 'image(new2.tga)');
  assert.match(box.style.background, /blob:/);
});

test('a value whose picture has to wait does not keep the picture shown before', async (t) => {
  const page = fakePage(t, (url) => (url.includes('bad') ? 503 : 200));
  const failed = image('../../bad.tga');
  syncGameImage(failed);
  await page.pass(1500);
  const img = image('../../good.tga');
  syncGameImage(img);
  await page.settle();
  assert.ok(img.attributes.has('src'));
  const asked = page.asked.length;
  img.dataset.rmlSrc = '../../bad.tga';
  syncGameImage(img);
  assert.ok(!img.attributes.has('src'));
  assert.equal(page.asked.length, asked);
});

test('a late failure leaves a newer touch skill icon and event window image alone', async (t) => {
  const page = fakePage(t, (url) => (/late1|grey-0-3/.test(url) ? 503 : 200));
  const button = skillButton();
  const img = eventImage('../../late1.tga');
  syncTouchSkillIcon(button, button.icon, SKILL, false);
  syncEventImage(img);
  await page.settle();
  syncTouchSkillIcon(button, button.icon, OTHER_SKILL, false);
  img.src = '../../late2.tga';
  syncEventImage(img);
  await page.pass(5000);
  const [icon, art] = [button.icon.style.background, img.dataset.art];
  assert.match(icon, /blob:/);
  assert.equal(page.asked.length, 8, 'both older pictures failed three times');
  assert.match(img.style.content, /data:/);
  assert.equal(art, '../../late2.tga#');
  assert.ok(button.icon.dataset.decorator);
  syncTouchSkillIcon(button, button.icon, null, false);
  assert.equal(button.icon.style.background, '');
});

test('a mini map picture that failed is asked for again the next time, a missing one is not', async (t) => {
  let status = 503;
  const page = fakePage(t, () => status);
  const ask = async (url) => { let answer; void pictureOf(url).then((value) => { answer = value; }); await page.pass(2000); return answer; };
  assert.equal(await ask('/data/map1.tga'), null);
  status = 200;
  assert.match(await ask('/data/map1.tga'), /^blob:/);
  status = 404;
  assert.equal(await ask('/data/map2.tga'), null);
  const before = page.asked.length;
  assert.equal(await ask('/data/map2.tga'), null);
  assert.equal(page.asked.length, before);
});

test('an open window is prepared again until all its pictures are there', async () => {
  const c = clock();
  const answers = [{ complete: false, css: 'a' }, new Error('no connection'), { complete: true, css: 'b' }];
  const shown = [];
  await completeLater(async () => { const next = answers.shift(); if (next instanceof Error) throw next; return next; },
    () => true, (result) => shown.push(result.css), c);
  assert.deepEqual(shown, ['a', 'b']);
  assert.deepEqual(c.waited, [3000, 6000, 12000]);
});

test('a closed window is not prepared again', async () => {
  let asked = 0;
  await completeLater(async () => { asked++; return { complete: false }; }, () => false, () => assert.fail('shown'), clock());
  assert.equal(asked, 0);

  let open = true;
  await completeLater(async () => { open = false; return { complete: true }; }, () => open, () => assert.fail('shown'), clock());
});

test('the wait between two attempts stays within its limit', async () => {
  const c = clock();
  let left = 7;
  await completeLater(async () => ({ complete: --left === 0 }), () => true, () => undefined, c);
  assert.equal(Math.max(...c.waited), 60_000);
});

test('a frame picture that is missing is left out of the frame, not asked for as "null"', async () => {
  const { cssUrl } = await import('../public/js/ui/rcssUnits.js');
  assert.equal(cssUrl('blob:a'), 'url("blob:a")');
  assert.equal(cssUrl(null), 'none');
  const frames = readFileSync(new URL('../src/ui/rml.ts', import.meta.url), 'utf8').match(/async function ninepatchCss[\s\S]*?async function replaceAsync/)[0];
  assert.doesNotMatch(frames, /url\("\$\{/);
});

test('syncImages leaves blob: and data: image addresses alone without fetching them as paths', async (t) => {
  const page = fakePage(t, () => 404);
  const blobImg = eventImage('blob:http://127.0.0.1:8081/11111111-2222-3333-4444-555555555555');
  const dataImg = eventImage('data:image/png;base64,iVBORw0KGgo=');
  blobImg.style.content = 'existing-blob';
  dataImg.style.content = 'existing-data';

  syncEventImage(blobImg);
  syncEventImage(dataImg);
  await page.settle();

  assert.deepEqual(page.asked, []);
  assert.equal(blobImg.style.content, 'existing-blob');
  assert.equal(dataImg.style.content, 'existing-data');
  assert.equal(blobImg.dataset.art, undefined);
  assert.equal(dataImg.dataset.art, undefined);
});
