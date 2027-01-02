import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const read = (rel) => fs.readFileSync(path.join(root, rel), 'utf8');

test('slideHelpLine opens slide_notice (without .rml) and logs errors instead of swallowing them', () => {
  const src = read('src/ui/slideHelpLine.ts');
  assert.match(src, /openDocument\('slide_notice',/);
  assert.doesNotMatch(src, /openDocument\('slide_notice\.rml'/);
  assert.match(src, /console\.warn\('\[slideHelpLine\]/);
  assert.match(src, /SLIDE_HELP_SPEED_PX_PER_SEC\s*=\s*2\.5\s*\*\s*25/);
  assert.match(src, /SLIDE_HELP_CREATE_DELAY_MS\s*=\s*60_000/);
  assert.match(src, /hnmo-slide-notice/);
  assert.match(src, /hnmo-slide-help-changed/);
});

test('slideHelpLine template slide_notice.rml exists in desktop RmlUi folder', () => {
  const rmlPath = path.resolve(root, '..', 'src', 'bin', 'Data', 'Interface', 'RmlUi', 'slide_notice.rml');
  assert.equal(fs.existsSync(rmlPath), true, `Missing ${rmlPath}`);
  const rml = fs.readFileSync(rmlPath, 'utf8');
  assert.match(rml, /data-model="slide_notice"/);
});

test('settingsWindow defines, persists, and dispatches slideHelp toggle', () => {
  const src = read('src/ui/settingsWindow.ts');
  assert.match(src, /slideHelp:\s*boolean/);
  assert.match(src, /export function slideHelpOn\(\)/);
  assert.match(src, /id\s*=\s*'hnmo_slide_help'/);
  assert.match(src, /hnmo-slide-help-changed/);
});

test('main.ts starts the scrolling help line using slideHelpOn()', () => {
  const src = read('src/main.ts');
  assert.match(src, /startSlideHelpLine/);
});

test('all 12 EN and VI help tips match identically between web slideHelpLine.ts and desktop Game.{en,vi}.resx', () => {
  const webSrc = read('src/ui/slideHelpLine.ts');
  const enResx = fs.readFileSync(path.resolve(root, '..', 'src', 'Localization', 'Game.en.resx'), 'utf8');
  const viResx = fs.readFileSync(path.resolve(root, '..', 'src', 'Localization', 'Game.vi.resx'), 'utf8');

  const extractWeb = () => {
    const out = [];
    const re = /\{\s*maxLevel:\s*\d+,\s*en:\s*(["'])(.*?)\1,\s*vi:\s*(["'])(.*?)\3\s*\}/g;
    for (const m of webSrc.matchAll(re)) out.push({ en: m[2], vi: m[4] });
    return out;
  };
  const extractResx = (xml) => {
    const out = [];
    const re = /<data name="SlideHelpTip(\d+)"[^>]*>\s*<value>(.*?)<\/value>\s*<\/data>/g;
    for (const m of xml.matchAll(re)) out.push({ idx: Number(m[1]), value: m[2] });
    return out.sort((a, b) => a.idx - b.idx).map((x) => x.value);
  };

  const web = extractWeb();
  const desktopEn = extractResx(enResx);
  const desktopVi = extractResx(viResx);

  assert.equal(web.length, 12);
  assert.deepEqual(desktopEn, web.map((t) => t.en));
  assert.deepEqual(desktopVi, web.map((t) => t.vi));

  // Verify the installed game's SlideTicker.cpp reads all 12 localized keys.
  const ticker = fs.readFileSync(path.resolve(root, '..', 'src', 'source', 'UI', 'HUD', 'SlideTicker.cpp'), 'utf8');
  for (let i = 1; i <= 12; i++) {
    const key = `SlideHelpTip${String(i).padStart(2, '0')}`;
    assert.match(ticker, new RegExp(`I18N::Game::${key}\\b`), `SlideTicker.cpp missing ${key}`);
  }
});
