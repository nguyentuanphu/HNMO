// The keys which open windows in the game. src/game/windowKeys.ts holds the list of the HNMO and Season 9 windows, the
// same as the desktop's (client/src/source/UI/Hnmo/HnmoShortcuts.h); the game's own windows ask for a plain letter.
// Run: node --test client/web/tests/*.test.mjs (after npm run build).
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';
import { OLD_WINDOW_KEYS, WINDOW_KEYS, installWindowKeys, isPlainKey, isTyping, windowForKey } from '../public/js/game/windowKeys.js';

const read = (path) => readFileSync(new URL(path, import.meta.url), 'utf8').replaceAll('\r\n', '\n');
const main = read('../src/main.ts');
const sources = readdirSync(new URL('../src/', import.meta.url), { recursive: true })
  .map((name) => name.replaceAll('\\', '/')).filter((name) => name.endsWith('.ts') && name !== 'game/windowKeys.ts');

/** The press of 'Shift+T' as the browser reports it. */
function press(name) {
  const [key, ...held] = name.split('+').reverse();
  const shiftKey = held.includes('Shift');
  return {
    key: key.length === 1 && !shiftKey ? key.toLowerCase() : key, code: key.length === 1 ? `Key${key}` : key,
    shiftKey, altKey: held.includes('Alt'), ctrlKey: held.includes('Ctrl'), metaKey: false,
  };
}

test('no key opens two windows, and none is a key of the game itself', () => {
  const keys = WINDOW_KEYS.map(({ key }) => key);
  assert.equal(new Set(keys).size, keys.length);
  assert.equal(new Set(WINDOW_KEYS.map(({ name }) => name)).size, keys.length);
  // Letters of the game's own windows and potions, the auto play's tabs and the switches of the settings.
  const own = ['A', 'B', 'C', 'D', 'E', 'F', 'G', 'I', 'M', 'P', 'Q', 'R', 'S', 'T', 'U', 'V', 'W', 'X', 'Z', 'Shift+Z', 'Alt+Z', 'Shift+L', 'Alt+P', 'Alt+O', 'Alt+W', 'Alt+R'];
  assert.deepEqual(keys.filter((key) => own.includes(key)), []);
  for (const old of Object.keys(OLD_WINDOW_KEYS)) assert.ok(!keys.includes(old), old);
});

test('the desktop has the same windows on the same keys', () => {
  const desktop = [...read('../../src/source/UI/Hnmo/HnmoShortcuts.h').matchAll(/\{"(\w+)", "([^"]+)"\}/g)].map((found) => `${found[1]}: ${found[2]}`);
  const web = WINDOW_KEYS.filter(({ only }) => only !== 'web').map(({ name, key }) => `${name}: ${key}`);
  assert.deepEqual(desktop, web); // in the same order, too
  const group = ({ key }) => ['', 'Shift', 'Alt', 'Ctrl'].indexOf(key.includes('+') ? key.split('+')[0] : '');
  const groups = WINDOW_KEYS.map(group);
  assert.deepEqual(groups, [...groups].sort());
});

test('a window has the same names and seasons as in the desktop menu', () => {
  const rows = [...read('../../src/source/UI/Hnmo/HnmoWindowList.cpp').matchAll(/Entry<\w+>\("(\w+)", "\w+", "([^"]+)", "([^"]+)", (true|false)/g)];
  assert.ok(rows.length > 20);
  for (const [, name, en, vi, classic] of rows) {
    if (name === 'guide') continue; // F1 on the web, no key of its own on the desktop
    const entry = WINDOW_KEYS.find((window) => window.name === name);
    assert.ok(entry, `${name} has no key`);
    assert.deepEqual([entry.en, entry.vi, String(entry.classic)], [en, vi, classic], name);
  }
});

test('each press finds its window only, and a letter with Shift is no plain letter', () => {
  for (const { name, key, only } of WINDOW_KEYS) {
    assert.equal(windowForKey(press(key))?.entry.name, only === 'desktop' ? undefined : name, key);
    if (key.includes('+')) assert.ok(!isPlainKey(press(key), key.at(-1)), key);
  }
  assert.ok(isPlainKey(press('T'), 'T'));
  assert.equal(windowForKey({ ...press('Alt+G'), ctrlKey: true }), undefined); // AltGr
  assert.equal(windowForKey({ ...press('H'), metaKey: true }), undefined);
});

test('the old keys of the web game name the new one and open nothing', () => {
  const heard = [];
  const listeners = [];
  globalThis.window = { addEventListener: (_type, listener) => listeners.push(listener) };
  globalThis.Element = class {};
  const said = [];
  let vietnamese = true;
  installWindowKeys({
    toggle: Object.fromEntries(WINDOW_KEYS.map(({ name }) => [name, () => heard.push(name)])),
    offered: ({ name }) => name !== 'vip', bagOpen: () => bag, message: (text) => said.push(text), vietnamese: () => vietnamese,
  });
  let bag = false;
  const send = (key, extra = {}) => listeners[0]({ ...press(key), defaultPrevented: false, repeat: false, composedPath: () => [], target: null, preventDefault() {}, ...extra });
  send('F6');
  vietnamese = false;
  send('F6');
  send('Shift+R'); // the potion of R, also with Shift
  assert.deepEqual(said, ['Chợ: bấm Shift+T', 'Market: press Shift+T']);
  assert.deepEqual(heard, []);
  send('Shift+T');
  send('Shift+T', { repeat: true });
  send('Alt+U'); // not offered here
  send('K');
  bag = true;
  send('K'); // the bag's extension
  assert.deepEqual(heard, ['market', 'community']);
  // In a text field, also inside a window of the game, no key works.
  const field = new globalThis.Element();
  field.closest = (selector) => (selector.includes('input') ? field : null);
  send('Shift+T', { composedPath: () => [field] });
  assert.ok(isTyping({ composedPath: () => [field], target: null }));
  assert.deepEqual(heard, ['market', 'community']);
  delete globalThis.window;
  delete globalThis.Element;
});

test('the game opens every window of the list, and no other file listens to one of these keys', () => {
  const block = main.slice(main.indexOf('installWindowKeys({'), main.indexOf('offered: ({ name'));
  const elsewhere = { settings: '../src/ui/settingsWindow.ts' };
  for (const { name, key, only } of WINDOW_KEYS) {
    if (only === 'desktop') continue;
    if (elsewhere[name]) assert.ok(read(elsewhere[name]).includes(`isPlainKey(event, '${key}')`), name);
    else assert.match(block, new RegExp(`\\n +${name}: \\(\\) => `), name);
  }
  for (const name of sources) assert.ok(!/event\.key === 'F(?:6|7|8|9|10)'/.test(read(`../src/${name}`)), name);
});

test('no plain letter reacts with Shift held', () => {
  const loose = [];
  for (const name of sources) {
    if (!/^(?:main|game\/|ui\/)/.test(name)) continue;
    read(`../src/${name}`).split('\n').forEach((line, index) => {
      if (/event\.key\.toLowerCase\(\) [!=]== '[a-y]'/.test(line)) loose.push(`${name}:${index + 1}`);
    });
  }
  assert.deepEqual(loose, []);
  assert.match(read('../src/game/social.ts'), /event\.altKey \|\| event\.metaKey \|\| event\.shiftKey \|\| event\.repeat\) return;/);
});

test('the potions of Q, W, E and R work with and without Shift, and no window takes these presses', () => {
  assert.match(main, /if \(slot < 0 \|\| event\.altKey \|\| event\.metaKey\) return;/);
  for (const letter of ['Q', 'W', 'E', 'R']) {
    assert.equal(windowForKey(press(letter)), undefined);
    assert.equal(windowForKey(press(`Shift+${letter}`)), undefined);
  }
});

test('texts name the keys of the list', () => {
  const old = /\((?:Shift\+F6|F6|F7|F8|F9|F10|Shift\+R)\b|Shift\+F6|Shift\+R\b/;
  for (const name of sources) {
    read(`../src/${name}`).split('\n').forEach((line, index) => {
      if (/^\s*(?:\/\/|\*|\/\*)/.test(line)) return;
      assert.ok(!old.test(line), `${name}:${index + 1}: ${line.trim()}`);
    });
  }
  // The server's chat lines, the admin panel and the website's answers.
  const told = /\(F(?:6|7|8|9|10)\)|Shift\+F6|Shift\+R\b|(?:press|presses|with|bấm|nhấn|phím|bằng) F(?:6|7|8|9|10)\b/i;
  for (const folder of ['GameLogic/PlugIns', 'Web/AdminPanel']) {
    const root = new URL(`../../../server/src/${folder}/`, import.meta.url);
    for (const name of readdirSync(root, { recursive: true })) {
      if (/(?:^|[\\/])(?:bin|obj|wwwroot|node_modules)[\\/]/.test(name) || !/\.(?:cs|razor|resx)$/.test(name)) continue;
      assert.doesNotMatch(readFileSync(new URL(name.replaceAll('\\', '/'), root), 'utf8'), told, name);
    }
  }
  const muHelper = read('../../src/source/UI/MuHelper/MuHelperConfigWindow.cpp');
  assert.doesNotMatch(muHelper, told);
  const guide = read('../public/guide.html');
  assert.doesNotMatch(guide, /\bF(?:6|7|8|9|10)\b|Shift\+R\b/);
  assert.match(guide, /id="window-keys"/);
  assert.ok(!read('../src/giftBoxTexts.ts').includes('Alt+M'));
});

test('Classic opens no window it does not have, by key or by menu event', () => {
  assert.match(main, /return \(classic \|\| !realmFeatures\(\)\.isClassic\) && \(!season9 \|\| currentSeason\(\) === 's9'\);/);
  const lines = main.split('\n');
  for (const name of ['market', 'escrow', 'jewelBank', 'marriage', 'seasonPlan', 'leftovers', 'mountChain']) {
    assert.equal(WINDOW_KEYS.find((entry) => entry.name === name).classic, false);
    const uses = lines.flatMap((line, index) => line.includes(`${name}.open()`) ? [index] : []);
    assert.ok(uses.length >= 1, `${name}: no opener found`);
    for (const index of uses) {
      assert.ok(lines.slice(index - 5, index + 1).some((line) => line.includes('realmFeatures().isClassic')), `main.ts:${index + 1} opens ${name} without asking for Classic`);
    }
  }
});

test('closeGroupA closes NPC entry windows with server notice only for player-opened windows', () => {
  assert.match(main, /closeExternal:\s*\(fromPlayer\)\s*=>\s*state\.fieldEvents\?\.senior\.window\.close\(fromPlayer\)/);
  assert.match(main, /state\.fieldEvents\?\.guard\.window\.close\(fromPlayer\)/);
  assert.match(main, /state\.instanceEvents\?\.templeEntry\.close\(fromPlayer\)/);
  assert.match(main, /state\.instanceEvents\?\.doppelgangerEntry\.close\(fromPlayer\)/);
  assert.match(main, /state\.instanceEvents\?\.imperialEntry\.close\(fromPlayer\)/);
  assert.match(main, /close:\s*\(fromPlayer\s*=\s*false\)\s*=>\s*kanturuGateway\.close\(fromPlayer\)/);
  assert.match(main, /if\s*\(fromPlayer\)\s*state\.duelAndGens\?\.watchList\.close\(\);\s*\n\s*else\s*state\.duelAndGens\?\.watchList\.hide\(\);/);
  assert.match(main, /close:\s*\(\)\s*=>\s*state\.events\?\.close\(false\)/);
  assert.match(main, /itemWindows\.onWillOpen\s*=\s*\(kind\)\s*=>\s*\{\s*\n\s*coordinator\.willOpen\(kind === 'bag' \? 'inventory' : kind === 'extension' \? 'inventory_extension' : 'inventory_secondary',\s*kind === 'bag'\);\s*\n\s*\};/);
  assert.match(main, /closeGroupA\('cashShop',\s*true\)/);
  for (const id of ['pet', 'character', 'mu_helper', 'party', 'command', 'command_list', 'master_level']) {
    assert.match(main, new RegExp(`coordinator\\.willOpen\\('${id}',\\s*true\\)`), `${id} should pass fromPlayer=true`);
  }
  assert.match(main, /closeDocked:\s*\(opening\)\s*=>\s*coordinator\.willOpen\(opening === 'guildMake' \? 'guild_make' : 'guild_info',\s*opening !== 'guildMake'\)/);
  assert.match(main, /beforeOpen:\s*\(\)\s*=>\s*dockCoordinator\?\.willOpen\('inventory_secondary',\s*false\)/);
  assert.match(main, /closeOthers:\s*\(\)\s*=>\s*coordinator\.willOpen\('blood_castle_enter',\s*false\)/);
  assert.match(main, /closeOthers:\s*\(opening\)\s*=>\s*coordinator\.willOpen\(opening === 'doppelganger' \? 'doppelganger_enter' : opening === 'imperialGuardian' \? 'empire_guardian_enter' : 'cursed_temple_entry',\s*false\)/);
  assert.match(main, /closeOthers:\s*\(\)\s*=>\s*coordinator\.willOpen\('kanturu_enter',\s*false\)/);
  assert.match(main, /closeOthers:\s*\(\)\s*=>\s*coordinator\.closeGroupA\(\['guard', 'gatekeeper', 'gate_switch', 'catapult'\],\s*false\)/);
});
