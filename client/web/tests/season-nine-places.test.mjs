// The Season 9 windows of the web stand where the desktop client puts them. Both read the same frames of the game with a
// reader of their own; client/tests/data/s9_window_places.tsv holds the places, and the desktop's test
// (client/tests/ui/test_s9_window_parts.cpp) compares its reader with the same table.
// After a change of themes/s9/theme.ini: node client/web/tests/season-nine-places.test.mjs --write
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const client = path.resolve(here, '../..');
const js = (file) => import(pathToFileURL(path.resolve(here, '../public/js', file)).href);
const { SeasonNineFrame, anchorPath } = await js('ui/seasonNineFrame.js');
const { decryptModulusPayload } = await js('modulusCipher.js');
const layout = await js('ui/seasonNineLayout.js');

const TABLE = path.join(client, 'tests/data/s9_window_places.tsv');
const theme = layout.parseThemeIni(readFileSync(path.join(client, 'src/bin/Data/Interface/RmlUi/themes/s9/theme.ini'), 'utf8'));
const frames = new Map();
function frameOf(name) {
  if (!frames.has(name)) {
    const file = readFileSync(path.join(client, 'src/bin/Data_S9/Interface/GFx', `${name}.ozg`));
    frames.set(name, new SeasonNineFrame(decryptModulusPayload(new Uint8Array(file))));
  }
  return frames.get(name);
}

const number = (value) => String(Number(value.toFixed(2)) + 0);
function places() {
  const rows = [];
  for (const document of theme.get('S9Documents').keys()) {
    const name = document.replace(/\.rml$/, '');
    const { frame: file, root } = layout.documentFrame(theme, name);
    const frame = frameOf(file);
    const row = (key, spec) => {
      const rect = frame.findAnchor(root, spec);
      assert.ok(rect, `${name}: ${key}=${spec} is not in ${file}`);
      const text = spec ? frame.textStyle(anchorPath(root, spec.split('+')[0])) : null;
      rows.push([name, file, root, key, spec, ...(rect.hasSize ? [rect.x, rect.y, rect.width, rect.height] : [rect.x, rect.y, 0, 0]).map(number),
        text ? number(text.fontHeight) : '-', text ? text.align : '-'].join('\t'));
    };
    row('', '');
    for (const [key, value] of theme.get(`S9Anchors ${document}`) ?? []) row(key, value.split('#')[0]);
  }
  return rows;
}

const HEAD = ['# document', 'frame', 'root', 'element', 'part', 'x', 'y', 'width', 'height', 'font', 'align'].join('\t');
if (process.argv.includes('--write')) writeFileSync(TABLE, `${[HEAD, ...places()].join('\n')}\n`);

test('every element of the Season 9 windows stands where the table for both clients says', () => {
  const kept = readFileSync(TABLE, 'utf8').split(/\r?\n/).filter((line) => line && !line.startsWith('#'));
  assert.deepEqual(places(), kept);
});

test('the bag is laid out whole: its 64 cells, its twelve slots and its buttons lie inside its frame', () => {
  const { rect, anchors, missing } = layout.documentPlaces(theme, 'my_inventory', frameOf('InventoryFrame'));
  assert.deepEqual(missing, []);
  assert.deepEqual([rect.width, rect.height].map(Math.round), [327, 639]);
  const at = new Map(anchors.map((anchor) => [anchor.key, anchor.rect]));
  const grid = at.get('item_grid');
  assert.deepEqual([grid.width, grid.height].map((v) => Math.round(v / 26)), [8, 8]);
  for (const [key, box] of at) {
    assert.ok(box.x >= rect.x - 1 && box.y >= rect.y - 1 && box.x + box.width <= rect.x + rect.width + 1 && box.y + box.height <= rect.y + rect.height + 1, key);
  }
});

test('a line of a text field with several gets its share of the field, and an unknown part is reported', () => {
  const field = { fontHeight: 20, align: 2, leftMargin: 0, rightMargin: 0, leading: 3, multiline: true, box: { x: 10, y: 20, width: 100, height: 44, hasSize: true } };
  const frame = { find: () => ({ x: 0, y: 0, width: 200, height: 200, hasSize: true }), findAnchor: (_, spec) => (spec === 'gone' ? null : field.box), textStyle: () => field };
  const sections = layout.parseThemeIni('; a remark\n[S9Documents]\nw.rml=Frame:root panel\n[S9Anchors w.rml]\nsecond=tf#1/2\nlost=gone\n');
  const { anchors, missing } = layout.documentPlaces(sections, 'w', frame);
  assert.deepEqual(missing, ['lost']);
  assert.deepEqual(anchors[0].rect, { x: 10, y: 40, width: 100, height: 24, hasSize: true });
  assert.equal(anchors[0].text.fontHeight, 16);
  assert.equal(anchors[0].text.multiline, false);
});

test('captions take the first line of the hint, without its hotkey, and break near their middle', () => {
  assert.equal(layout.captionFromHint('Close (I, V)\nmore'), 'Close');
  assert.equal(layout.captionFromHint('Open Personal Store (S)'), 'Personal Store');
  assert.equal(layout.captionFromHint('Mở cửa hàng cá nhân (S)'), 'Cửa hàng cá nhân');
  assert.equal(layout.captionFromHint('Repair all (Shift+L)'), 'Repair all');
  assert.equal(layout.captionFromHint('(X)'), '(X)');
  assert.deepEqual(layout.captionLines('Thùng đồ mở rộng'), ['Thùng đồ', 'mở rộng']);
  assert.equal(layout.captionLines('Repair'), null);
});

test('only the rules a window can use are taken from the theme sheets', () => {
  const sheet = '/* x */ .s9w-a .p, .s9w-b .p { left: 1px; } .s9-art { top: 0; } .s9-canvas-text .q { left: 2px; }';
  assert.equal(layout.rulesFor(sheet, 'a', false).replace(/\s+/g, ' ').trim(), '.s9w-a .p{ left: 1px; } .s9-art { top: 0; }');
  assert.match(layout.rulesFor(sheet, 'b', true), /\.s9w-b \.p.*\.s9-canvas-text \.q/s);
});

test('s9 trade #my_confirm keeps .confirm-glyph visible and centered inside btnTrade', () => {
  const framesCss = readFileSync(path.join(client, 'src/bin/Data/Interface/RmlUi/themes/s9/s9_frames.rcss'), 'utf8');
  const tradeCss = layout.rulesFor(framesCss, 'trade', false);
  const myConfirmGlyphRules = [...tradeCss.matchAll(/\.s9-frame\s+#my_confirm\s+\.confirm-glyph\s*\{([^}]*)\}/g)].map((m) => m[1]);
  assert.ok(myConfirmGlyphRules.length > 0, 'expected #my_confirm .confirm-glyph rules in s9_frames.rcss');
  assert.ok(myConfirmGlyphRules.every((body) => !/display\s*:\s*none\b/i.test(body)), 'hiding #my_confirm .confirm-glyph collapses [data-s9-fit] text rect to (0,0)');
  assert.match(tradeCss, /\.s9-frame\s+#my_confirm\s*\{[^}]*text-align\s*:\s*center/s);
  assert.match(tradeCss, /\.s9-frame\s+#my_confirm\.checked\s+\.confirm-glyph\s*\{[^}]*color\s*:/s);
});
