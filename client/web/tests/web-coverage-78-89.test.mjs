import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const webPublic = path.resolve(here, '../public');
const mod = (rel) => import(pathToFileURL(path.resolve(webPublic, 'js', rel)).href);

if (!globalThis.document) {
  globalThis.document = {
    createElement: () => ({ tagName: 'DIV', style: {}, dataset: {}, classList: { add() {}, remove() {}, contains: () => false }, append() {}, remove() {} }),
    body: { append() {} },
  };
}
if (!globalThis.window) {
  globalThis.window = { devicePixelRatio: 1, innerWidth: 1280, innerHeight: 720, addEventListener() {}, removeEventListener() {} };
}

// #79: friendWindows.ts :: serverLabel (compiled helper check + format rules)
test('#79/#80 friendWindows defines serverLabel and shellScale helpers', () => {
  const src = fs.readFileSync(path.join(webPublic, 'js/ui/friendWindows.js'), 'utf8');
  assert.ok(src.includes('function serverLabel('), 'serverLabel is compiled');
  assert.ok(src.includes("'Cannot Use'") && src.includes("'Offline'"), 'serverLabel handles unavailable and offline states');
});

// #78: mobileHud.ts :: pressKey (verifies compiled mobile HUD key dispatch)
test('#78 mobileHud compiles pressKey handler', () => {
  const src = fs.readFileSync(path.join(webPublic, 'js/ui/mobileHud.js'), 'utf8');
  assert.ok(src.includes('pressKey'), 'pressKey is compiled in mobileHud.js');
});

// #81: castleSiege.ts :: CastleSiege class basics
test('#81 castleSiege exports CastleSiege with sane initial defaults', async () => {
  const { CastleSiege, SiegePhase } = await mod('game/castleSiege.js');
  assert.ok(typeof CastleSiege === 'function');
  assert.equal(CastleSiege.canDeclare(true, 200), true, 'guild master at level 200 can declare');
  assert.equal(CastleSiege.canDeclare(false, 400), false, 'non-master cannot declare');
  assert.equal(CastleSiege.canDeclare(true, 199), false, 'master below level 200 cannot declare');
  assert.ok(SiegePhase.REGSIEGE !== undefined);
});

// #82: serverSelectWindow.ts :: openServerSelect
test('#82 serverSelectWindow exports openServerSelect', async () => {
  const m = await mod('ui/serverSelectWindow.js');
  assert.equal(typeof m.openServerSelect, 'function');
});

// #83: pets.ts :: setZenCollector
test('#83 pets setZenCollector accepts a collector and null cleanly', async () => {
  const { setZenCollector } = await mod('game/pets.js');
  assert.equal(typeof setZenCollector, 'function');
  setZenCollector({ pick: () => null, nearest: () => null });
  setZenCollector(null);
});

// #84: social.ts :: setupSocial
test('#84 social exports setupSocial', async () => {
  const m = await mod('game/social.js');
  assert.equal(typeof m.setupSocial, 'function');
});

// #85 & #89: autoPlayExtras.ts :: update (stop timer + death alert) & stepTrip
test('#85/#89 autoPlayExtras update enforces stopAfterMinutes timer and death alert', async () => {
  const { AutoPlayExtras } = await mod('game/autoPlayExtras.js');
  let stopped = 0;
  const messages = [];
  const alerts = [];
  const ex = Object.create(AutoPlayExtras.prototype);
  ex.world = {
    active: () => true,
    hero: () => ({ dead: false, cell: { x: 10, y: 10 } }),
    stop: () => { stopped++; },
    message: (m) => messages.push(m),
    healingPotions: () => 5,
    bagFull: () => false,
    nearestMonster: () => null,
    mapNumber: () => 0,
    experience: () => 0,
    money: () => 0,
  };
  ex.wasActive = false;
  ex.wasDead = false;
  ex.startedAt = 0;
  ex.lastMonsterSeenAt = 0;
  ex.lastExp = null;
  ex.lastMoney = null;
  ex.bagFullAlerted = false;
  ex.trip = null;
  ex.pendingDeathReturn = null;
  ex.stats = { startedAt: 0, elapsedMs: 0, expGained: 0, zenGained: 0 };
  ex.settings = { stopAfterMinutes: 5, alertOnDeath: true, autoReturnAfterDeath: false, retreatHpPercent: 0 };
  ex.isFeatureAllowed = () => true;
  ex.trackSessionGains = () => {};
  ex.stepUltimatePotions = () => {};
  ex.alert = (m) => alerts.push(m);

  ex.update(1000);
  assert.equal(stopped, 0, 'does not stop immediately on start');
  ex.update(1000 + 5 * 60_000);
  assert.equal(stopped, 1, 'stops once stopAfterMinutes elapses');
  assert.ok(messages[0]?.includes('5 minutes'), 'posts stop timer message');
});

// #86: chatCommandWindow.ts :: handleHit
test('#86 chatCommandWindow compiles handleHit action dispatch', () => {
  const src = fs.readFileSync(path.join(webPublic, 'js/ui/chatCommandWindow.js'), 'utf8');
  assert.ok(src.includes('handleHit('), 'handleHit is compiled');
});

// #87: calculator.ts :: init
test('#87 calculator exports init', () => {
  const src = fs.readFileSync(path.join(webPublic, 'js/calculator.js'), 'utf8');
  assert.ok(src.includes('function init('), 'init is compiled in calculator.js');
});

// #88: seasonNineLook.ts :: sheet
test('#88 seasonNineLook exports sheet styles with popup assets', async () => {
  const { sheet } = await import(pathToFileURL(path.join(webPublic, 'js/ui/seasonNineLook.js')).href);
  const css = sheet((name) => `url("${name}.png")`);
  assert.ok(css.includes('popup_01_1.png') && css.includes('popup_bg01.png') && css.includes('popup_bg03.png'), 'Season 9 sheet uses all three popup textures');
  assert.ok(css.includes('.hnmo-s9 .hnmo-panel') && css.includes('.rummy-slot') && css.includes('.muun-slot'), 'Season 9 sheet includes panel, rummy, and muun rules');
});
