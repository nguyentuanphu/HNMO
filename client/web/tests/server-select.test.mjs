// Unit tests of the server choice's window (src/ui/serverSelectWindow.ts): the desktop's load states (100 % full,
// 128 % overloaded), its ten-segment load bar and the button's "({vip} {pvp})".
// Run: node --test client/web/tests/*.test.mjs (after npm run build).
import fs from 'node:fs';
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const mod = await import(pathToFileURL(path.resolve(__dirname, '../public/js/ui/serverSelectWindow.js')).href);

test('load states as the desktop: open below 100, full from 100, overloaded from 128', () => {
  assert.equal(mod.loadState(0), 'open');
  assert.equal(mod.loadState(99), 'open');
  assert.equal(mod.loadState(100), 'full');
  assert.equal(mod.loadState(127), 'full');
  assert.equal(mod.loadState(128), 'overloaded');
  assert.equal(mod.loadText(50, false), '');
  assert.equal(mod.loadText(100, false), '(Full)');
  assert.equal(mod.loadText(130, false), 'Overloaded');
});

test('the load bar: ten segments of 10 %, lit by the load, all full color once full', () => {
  const bar = mod.loadBarSegments(35, '#00bd8b', '#e0483e');
  assert.equal(bar.length, 10);
  assert.deepEqual(bar.map((s) => s.lit), ['100%', '100%', '100%', '50%', '0%', '0%', '0%', '0%', '0%', '0%']);
  assert.equal(bar[0].color, '#00bd8b');
  assert.equal(bar[3].color, 'color-mix(in oklch, #00bd8b, #e0483e 30%)');
  const full = mod.loadBarSegments(100, '#00bd8b', '#e0483e');
  assert.ok(full.every((s) => s.lit === '100%' && s.color === '#e0483e'));
});

test('the button names a VIP or non-PvP server like the server list', () => {
  assert.equal(mod.serverButtonName('Server 1', false, false, false), 'Server 1');
  assert.equal(mod.serverButtonName('Server 1', true, true, false), 'Server 1 (VIP Non-PvP)');
  assert.equal(mod.serverButtonName('Server 2', false, true, false), 'Server 2 (Non-PvP)');
});

test('shared server/channel naming matches desktop FormatSharedChannelLabel across all fixture cases', () => {
  assert.equal(mod.DEFAULT_SERVER_GROUP_NAME, 'World 1');
  // Negative control: neither client may leave old mismatched defaults ("Valhalla" or "Season 6.3").
  assert.notEqual(mod.DEFAULT_SERVER_GROUP_NAME, 'Valhalla');
  assert.notEqual(mod.DEFAULT_SERVER_GROUP_NAME, 'Season 6.3');

  const casesPath = path.resolve(__dirname, '../../tests/shared-server-names-cases.json');
  const cases = JSON.parse(fs.readFileSync(casesPath, 'utf8'));
  assert.ok(cases.length >= 14);
  const realms = new Set();
  const langs = new Set();
  let hasHostOverride = false;
  let hasUnsetFallback = false;
  for (const c of cases) {
    const actual = mod.formatSharedChannelLabel({
      groupName: c.groupName,
      channel: c.channel,
      description: c.description,
      vip: c.vip,
      pvp: c.pvp,
      load: c.load,
    });
    assert.equal(actual, c.expected, `case ${c.id} mismatch`);
    assert.ok(!actual.includes('Valhalla'), `case ${c.id} leaked Valhalla`);
    if (c.realm) realms.add(c.realm);
    if (c.lang) langs.add(c.lang);
    if (c.groupName) hasHostOverride = true;
    else if (c.expected.startsWith('World 1')) hasUnsetFallback = true;
  }
  assert.deepEqual([...realms].sort(), ['arena', 'classic', 's6', 's9']);
  assert.deepEqual([...langs].sort(), ['en', 'vi']);
  assert.ok(hasHostOverride);
  assert.ok(hasUnsetFallback);
  assert.ok(cases.some((c) => c.lang === 'vi' && c.groupName.length > 32), 'must exercise >32-char Vietnamese world name');

  // Negative controls: web main.ts uses formatSharedChannelLabel, DEFAULT_SERVER_GROUP_NAME,
  // uniform /website/data/{s9,arena,classic}, and never forces Arena world names blank to "World 1".
  const mainSrc = fs.readFileSync(path.resolve(__dirname, '../src/main.ts'), 'utf8');
  assert.match(mainSrc, /formatSharedChannelLabel\(/);
  assert.match(mainSrc, /DEFAULT_SERVER_GROUP_NAME/);
  assert.match(mainSrc, /websiteDataUrlForRealm/);
  assert.doesNotMatch(mainSrc, /key === 'arena' \? '' :/);
  assert.match(mainSrc, /season: 'classic', worldSeason: 'classic'/);
  assert.match(mainSrc, /serverName: activeServerName/);

  assert.equal(mod.formatCharacterServerTitle({ groupName: 'Dragon MU', channel: 1, vip: true, pvp: false }), '[Dragon MU-1 (VIP Non-PvP)]');
  assert.equal(mod.formatCharacterServerTitle({ groupName: '', channel: 2, pvp: true }), '[World 1-2 (PvP)]');
  assert.equal(mod.formatCharacterServerTitle({ groupName: 'Dragon MU', channel: 1, description: 'Event Channel', pvp: true }), '[Event Channel (PvP)]');
  assert.equal(mod.formatCharacterServerTitle({ groupName: 'Dragon MU', channel: 1, description: 'Server 0', pvp: true }), '[Dragon MU-1 (PvP)]');
  assert.equal(mod.formatCharacterServerTitle({ groupName: '', channel: 2, pvp: false }, true), '[Thế giới 1-2 (không PvP)]');
  assert.equal(mod.formatSharedChannelLabel({ groupName: 'Titan MU', channel: 1, description: 'Server 0', pvp: true, load: 20 }), 'Titan MU-1 (PvP) 20%');
  assert.equal(mod.formatSharedChannelLabel({ groupName: 'Titan MU', channel: 1, description: 'VIP Non-PvP', pvp: false, load: 10 }), 'VIP Non-PvP (Non-PvP) 10%');
  assert.equal(mod.formatSharedChannelLabel({ groupName: '', channel: 1, vip: true, pvp: false, load: 100 }, true), 'Thế giới 1-1 (VIP không PvP) (Đầy)');
  assert.equal(mod.formatSharedChannelLabel({ groupName: '', channel: 1, pvp: true, load: 128 }, true), 'Thế giới 1-1 (PvP) Quá tải');
  assert.match(mainSrc, /formatCharacterServerTitle\(\{[\s\S]*?description:\s*server\.meta\?\.description/);

  const accountPlaySrc = fs.readFileSync(path.resolve(__dirname, '../src/accountPlay.ts'), 'utf8');
  assert.doesNotMatch(accountPlaySrc, /'HNMO Server'/);
  assert.match(accountPlaySrc, /!document\.title\.includes\('\{game\}'\)/);
  assert.match(accountPlaySrc, /DEFAULT_GAME_NAME/);

  const calcHtml = fs.readFileSync(path.resolve(__dirname, '../public/calculator.html'), 'utf8');
  assert.match(calcHtml, /<title>\{game\} · Stats &amp; Build Calculator<\/title>/);
  assert.match(calcHtml, /<span data-game-name><\/span>/);
});

test('all 4 desktop server_select.rcss themes fit 4 realm tabs on a single row', () => {
  const themesDir = path.resolve(__dirname, '../../src/bin/Data/Interface/RmlUi/themes');
  const parseNumeric = (block, prop) => {
    const match = block.match(new RegExp(`${prop}\\s*:\\s*(?:calc\\()?([0-9.]+)`));
    assert.ok(match, `missing ${prop} in ${block}`);
    return Number(match[1]);
  };
  for (const theme of ['classic', 'legacy', 's9', 'modern']) {
    const css = fs.readFileSync(path.join(themesDir, theme, 'server_select.rcss'), 'utf8');
    const panelBlock = css.match(/#panel\s*\{([^}]*)\}/)?.[1];
    const tabsBlock = css.match(/#realm_tabs\s*\{([^}]*)\}/)?.[1];
    const btnBlock = css.match(/\.realm-tab-btn\s*\{([^}]*)\}/)?.[1];
    assert.ok(panelBlock && tabsBlock && btnBlock, `missing realm tab selectors in ${theme}`);
    const gap = parseNumeric(tabsBlock, 'gap');
    const tabWidth = parseNumeric(btnBlock, 'width');
    const totalRowWidth = 4 * tabWidth + 3 * gap;
    if (theme === 'classic') {
      assert.match(panelBlock, /width\s*:\s*100%/);
      assert.ok(totalRowWidth <= 640, `${theme}: 4 tabs (${totalRowWidth}) exceed 640px virtual width`);
    } else {
      const panelWidth = parseNumeric(panelBlock, 'width');
      const paddingMatch = panelBlock.match(/padding\s*:\s*([0-9.]+)/);
      const padding = paddingMatch ? Number(paddingMatch[1]) : 0;
      const innerWidth = panelWidth - 2 * padding;
      assert.ok(totalRowWidth <= innerWidth, `${theme}: 4 tabs (${totalRowWidth}) exceed panel inner width (${innerWidth})`);
    }
  }
});
