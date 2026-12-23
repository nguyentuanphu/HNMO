// RCSS rem lengths become the document's rem (--rml-rem), negative ones too (ui/rcssUnits.ts, used by rml.ts rcssToCss).
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { decoratorList, onPaintArea, remToDocumentRem, screenLessDocument, tiledHorizontalCss } from '../public/js/ui/rcssUnits.js';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const RMLUI = path.resolve(__dirname, '../../src/bin/Data/Interface/RmlUi');
const rem = (v) => `calc(${v} * var(--rml-rem, 12px))`;

test('a positive rem is the document rem', () => {
  assert.equal(remToDocumentRem('width: 189rem;'), `width: ${rem(189)};`);
  assert.equal(remToDocumentRem('font-size: .5rem;'), `font-size: ${rem('.5')};`);
  assert.equal(remToDocumentRem('right: 0rem;'), `right: ${rem(0)};`);
});

test('a negative rem is the document rem, not the page rem', () => {
  assert.equal(remToDocumentRem('margin-top: -6rem;'), `margin-top: ${rem(-6)};`);
  assert.equal(remToDocumentRem('bottom: -3rem;'), `bottom: ${rem(-3)};`);
  assert.equal(remToDocumentRem('left: -105rem; top: -59rem;'), `left: ${rem(-105)}; top: ${rem(-59)};`);
  assert.equal(remToDocumentRem('margin:-1.5rem'), `margin:${rem(-1.5)}`);
  assert.equal(remToDocumentRem('top: -.25rem;'), `top: ${rem('-.25')};`);
});

test('an explicit plus sign is dropped', () => {
  assert.equal(remToDocumentRem('top: +2rem;'), `top: ${rem(2)};`);
});

test('shorthands and lists convert every value', () => {
  assert.equal(remToDocumentRem('margin: -6rem 0 4rem -2rem;'), `margin: ${rem(-6)} 0 ${rem(4)} ${rem(-2)};`);
  assert.equal(remToDocumentRem('padding: 0 -6rem;'), `padding: 0 ${rem(-6)};`);
  assert.equal(remToDocumentRem('box-shadow: -1rem -2rem 0 #000, 1rem 2rem 0 #fff;'),
    `box-shadow: ${rem(-1)} ${rem(-2)} 0 #000, ${rem(1)} ${rem(2)} 0 #fff;`);
});

test('calc() and transforms convert signed values and leave the operator alone', () => {
  assert.equal(remToDocumentRem('width: calc(100% - 6rem);'), `width: calc(100% - ${rem(6)});`);
  assert.equal(remToDocumentRem('top: calc(-6rem + 50%);'), `top: calc(${rem(-6)} + 50%);`);
  assert.equal(remToDocumentRem('transform: translate(-3rem, -4rem);'), `transform: translate(${rem(-3)}, ${rem(-4)});`);
  assert.equal(remToDocumentRem('transform: translateY(-3rem) rotate(5deg);'), `transform: translateY(${rem(-3)}) rotate(5deg);`);
});

test('a rem inside a longer word or number is left alone', () => {
  for (const text of ['.w-6rem { }', 'x6rem', '1.5.6rem', '--rml-rem', '.cc-remove-mark { }', 'var(--rml-rem, 12px)', '6remx']) {
    assert.equal(remToDocumentRem(text), text);
  }
});

test('converting twice changes nothing more', () => {
  const once = remToDocumentRem('margin-top: -6rem; width: 10rem;');
  assert.equal(remToDocumentRem(once), once);
});

test('every theme RCSS has no rem left in page units, negative ones included', () => {
  const files = [];
  const walk = (dir) => { for (const e of fs.readdirSync(dir, { withFileTypes: true })) { const p = path.join(dir, e.name); if (e.isDirectory()) walk(p); else if (p.endsWith('.rcss')) files.push(p); } };
  walk(RMLUI);
  assert.ok(files.length > 10);
  let negatives = 0;
  for (const file of files) {
    const rcss = fs.readFileSync(file, 'utf8').replace(/\/\*[\s\S]*?\*\//g, '');
    negatives += (rcss.match(/(?<![\w.-])-\d*\.?\d+rem\b/g) ?? []).length;
    const left = remToDocumentRem(rcss).match(/\d\s*rem\b/g);
    assert.equal(left, null, `${path.relative(RMLUI, file)} keeps ${left}`);
  }
  // server_select (-6rem), char_sel_main (-3rem), login_main (-105rem, -59rem).
  assert.ok(negatives >= 4, `negative rem lengths found: ${negatives}`);
});

test('a tiled-horizontal frame stretches its middle between its ends, never under them', () => {
  const css = tiledHorizontalCss(['l', 'm', 'r'], 26, 20);
  assert.ok(css.includes('url("l") left top / 26px 100% no-repeat'));
  assert.ok(css.includes('url("r") right top / 20px 100% no-repeat'));
  assert.ok(css.includes('url("m") 26px top / calc(100% - 46px) 100% no-repeat'));
});

test('the screen less some of the document\'s own units is measured in the document\'s units', () => {
  // The panel is drawn scaled up (setScale): the screen's height must come down by the same scale, or a long list
  // makes the window higher than the screen.
  assert.equal(screenLessDocument('max-height: calc(100vh - 210px);'), 'max-height: calc(100vh / var(--root-scale, 1) - 210px);');
  assert.equal(screenLessDocument('max-width: calc(100vw - 38px);'), 'max-width: calc(100vw / var(--root-scale, 1) - 38px);');
  assert.equal(screenLessDocument('--px: calc(100vh / 480);'), '--px: calc(100vh / 480);');
});

test('a list of decorators, each on its own paint area, becomes one background', () => {
  assert.deepEqual(decoratorList('tiled-box(a, b, c) padding-box, image(back cover left top) content-box'), [
    { kind: 'tiled-box', args: 'a, b, c', area: 'padding-box' }, { kind: 'image', args: 'back cover left top', area: 'content-box' }]);
  assert.deepEqual(decoratorList('image(line)'), [{ kind: 'image', args: 'line', area: '' }]);
  assert.equal(onPaintArea('background: url("a") left top no-repeat, url("b") 0 0 / calc(100% - 4px) 100% no-repeat;', 'content-box'),
    'url("a") left top no-repeat content-box, url("b") 0 0 / calc(100% - 4px) 100% no-repeat content-box');
});
