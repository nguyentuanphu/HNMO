// Unit tests of two HUD/login fixes:
//  - The Character button blinks while a quest waits to be taken (legacy RenderCharInfoButton: the quest manager's etc
//    list), every 500 ms, held off while the character or quest progress window is open; a `blink` class apart from the
//    stat point dot (chainfo_alert). The quest log tells when its etc list changes (ReceiveQuestByEtcEPList F6 03,
//    DelQuestIndexByEtcList, ReceiveProgressQuestListReady F6 20).
//  - The server choice's world buttons widen to their longest text ("World 1 — Origin (S6.3)") instead of wrapping it
//    under the next button.
// Run: node --test client/web/tests/*.test.mjs (after npm run build).
import test, { mock } from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const web = path.resolve(__dirname, '..');

function installDom() {
  class FakeElement {
    constructor(tag) { this.tagName = tag.toUpperCase(); this.style = { setProperty() {} }; this.dataset = {}; this.children = []; }
    setAttribute() {}
    getAttribute() { return null; }
    addEventListener() {}
    append() {}
    querySelector() { return null; }
    querySelectorAll() { return []; }
    getBoundingClientRect() { return { width: 1280, height: 720, left: 0, top: 0, right: 0, bottom: 0 }; }
    closest() { return null; }
  }
  globalThis.Element ??= FakeElement;
  globalThis.localStorage ??= { getItem: () => null, setItem() {}, removeItem() {} };
  globalThis.window ??= { innerWidth: 1280, innerHeight: 720, devicePixelRatio: 1, addEventListener() {} };
  globalThis.document ??= {
    documentElement: { style: { setProperty() {} } },
    body: new FakeElement('body'),
    createElement: (tag) => new FakeElement(tag),
  };
  globalThis.requestAnimationFrame ??= () => 1;
}

async function makeHud() {
  installDom();
  const { Hud } = await import(new URL('../public/js/ui/hud.js', import.meta.url).href);
  const { CharacterStats } = await import(new URL('../public/js/game/stats.js', import.meta.url).href);
  const stats = new CharacterStats({ onPacket: () => () => {} }, 400, {
    CurrentExperience: 0, ExperienceForNextLevel: 1000, LevelUpPoints: 5,
    Strength: 100, Agility: 100, Vitality: 100, Energy: 100, Leadership: 0,
    CurrentHealth: 100, MaximumHealth: 100, CurrentMana: 50, MaximumMana: 50,
    CurrentShield: 50, MaximumShield: 50, CurrentAbility: 20, MaximumAbility: 20,
    Money: 0, AttackSpeed: 10, MagicSpeed: 10, MaximumAttackSpeed: 100, Resets: 0,
    UsedFruitPoints: 0, MaxFruitPoints: 0, UsedNegativeFruitPoints: 0, MaxNegativeFruitPoints: 0, InventoryExtensions: 0,
  });
  return new Hud(stats, { inventory: () => {} });
}

test('the Character button blinks every 500 ms while a quest waits, apart from the stat point dot', async () => {
  const hud = await makeHud();
  mock.timers.enable({ apis: ['setInterval'] });
  try {
    let suppressed = false;
    hud.questBlinkSuppressed = () => suppressed;
    assert.equal(hud.questBlinking, false);
    hud.setQuestAvailable(true);
    // Lit at once, then off and on every 500 ms.
    assert.equal(hud.questBlinking, true);
    mock.timers.tick(499);
    assert.equal(hud.questBlinking, true);
    mock.timers.tick(1);
    assert.equal(hud.questBlinking, false);
    mock.timers.tick(500);
    assert.equal(hud.questBlinking, true);
    // The stat point dot is its own flag.
    assert.equal(hud.model.chainfo_alert, false);
    hud.setAlertStates({ character: true });
    assert.equal(hud.model.chainfo_alert, true);
    assert.equal(hud.questBlinking, true);
    // The character (or quest progress) window opens: held off at once, and through the ticks.
    suppressed = true;
    hud.syncQuestBlink();
    assert.equal(hud.questBlinking, false);
    mock.timers.tick(500);
    mock.timers.tick(500);
    assert.equal(hud.questBlinking, false);
    suppressed = false;
    mock.timers.tick(500);
    mock.timers.tick(500);
    assert.ok([true, false].includes(hud.questBlinking));
    // The quest is taken: the blink stops, the timer with it.
    hud.setQuestAvailable(false);
    assert.equal(hud.questBlinking, false);
    mock.timers.tick(5000);
    assert.equal(hud.questBlinking, false);
    assert.equal(hud.model.chainfo_alert, true);
  } finally {
    mock.timers.reset();
  }
});

test('the quest log tells when its list of quests waiting to be taken changes', async () => {
  installDom();
  const { QuestLog } = await import(new URL('../public/js/game/quests.js', import.meta.url).href);
  let changes = 0;
  const events = new Proxy({ etcListChanged: () => { changes++; } }, { get: (t, k) => t[k] ?? (() => {}) });
  const sent = [];
  const log = new QuestLog({ send: (_g, name) => sent.push(name) }, { words: new Map(), dialogues: new Map(), progress: new Map() },
    { level: () => 1, money: () => 0, baseClass: 0, name: 'hero', bagItems: () => [] }, events);
  assert.equal(log.etcQuests.length, 0);
  // ReceiveQuestByEtcEPList (C1 F6 03): quest 5 of group 2, and an empty one.
  log.handle(new Uint8Array([0xc1, 12, 0xf6, 0x03, 5, 0, 2, 0, 0, 0, 0, 0]));
  assert.equal(log.etcQuests.length, 1);
  assert.equal(changes, 1);
  // DelQuestIndexByEtcList: the quest was taken (its progress window closed).
  log.removeEtc(log.etcQuests[0]);
  assert.equal(log.etcQuests.length, 0);
  assert.equal(changes, 2);
  // ReceiveProgressQuestListReady (C1 F6 20): the list starts over.
  log.handle(new Uint8Array([0xc1, 4, 0xf6, 0x20]));
  assert.equal(changes, 3);
  assert.ok(sent.includes('ActiveQuestListRequest'));
});

test('main.ts drives the blink from the quest log and holds it off for the character and quest progress windows', () => {
  const main = fs.readFileSync(path.join(web, 'src/main.ts'), 'utf8');
  assert.match(main, /hud\.questBlinkSuppressed = \(\) => characterWindow\.isOpen \|\| quests\.isProgressEtcOpen/);
  assert.match(main, /quests\.onQuestAlert = \(\) => hud\.setQuestAvailable\(quests\.questAvailable\)/);
  for (const theme of ['legacy', 'classic']) {
    const rcss = fs.readFileSync(path.join(web, `../src/bin/Data/Interface/RmlUi/themes/${theme}/main_frame.rcss`), 'utf8');
    assert.match(rcss, /#btn_chainfo\.blink \{ decorator: image\(/);
  }
});

test('world buttons widen to their longest text, all alike, only when a text does not fit', async () => {
  installDom();
  const { groupButtonWidth } = await import(new URL('../public/js/ui/serverSelectWindow.js', import.meta.url).href);
  // Every text fits the theme's 108px button: the theme's width stays.
  assert.equal(groupButtonWidth([{ width: 108, text: 80 }, { width: 108, text: 70 }], 8), null);
  // "World 1 — Origin (S6.3)" needs 150px of text and 8px each side: every button widens to 166px.
  assert.equal(groupButtonWidth([{ width: 108, text: 150 }, { width: 108, text: 130.2 }], 8), 166);
  assert.equal(groupButtonWidth([], 8), null);
});
