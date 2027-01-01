import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const js = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../public/js');
const load = (file) => import(pathToFileURL(path.join(js, file)).href);

const { REALM_KEYS, RealmDiscovery, parseSeasons } = await load('net/realmDiscovery.js');
const { RealmServers } = await load('net/realmServers.js');
const { write } = await load('net/packets.js');
const { formatMyRankSummaryHtml } = await load('ui/rankingWindow.js');
const { NO_VIP_CLASS, syncVipBodyClass, websiteSettingsUrlForSeason } = await load('ui/vipWindow.js');
const dataRoot = await load('dataRoot.js');
const seasonNineClient = await load('game/seasonNineClient.js');
const sessionRequest = await load('websiteSessionRequest.js');

test('realmDiscovery parses optional classic port while keeping legacy s6/s9/arena compatibility', () => {
  assert.deepEqual(REALM_KEYS, ['s9', 'arena', 'classic']);

  const legacy = parseSeasons({ connect: { s6: 44406, s9: 44506, arena: false } });
  assert.equal('classic' in legacy, false);
  assert.deepEqual(legacy.s9, { kind: 'active', port: 44506 });
  assert.deepEqual(legacy.arena, { kind: 'disabled' });

  const withClassic = parseSeasons({ connect: { s6: 44406, s9: false, arena: false, classic: 44706 } });
  assert.deepEqual(withClassic.classic, { kind: 'active', port: 44706 });

  const disabledClassic = parseSeasons({ connect: { s6: 44406, s9: false, arena: false, classic: false } });
  assert.deepEqual(disabledClassic.classic, { kind: 'disabled' });

  const duplicatePort = parseSeasons({ connect: { s6: 44406, s9: false, arena: false, classic: 44406 } });
  assert.deepEqual(duplicatePort.classic, { kind: 'unknown', reason: { kind: 'duplicate-port' } });
});

test('seasonNineClient requests and applies Classic 0.97d feature flags via F5 59', () => {
  dataRoot.setSeason('classic');
  seasonNineClient.resetRealmFeatures('classic');
  assert.deepEqual(seasonNineClient.realmFeatures(), {
    season: 'classic',
    isClassic: true,
    minimap: true,
    cashShop: false,
    muHelper: false,
    masterLevel: false,
    sdShield: false,
    gens: false,
    sockets: false,
    eventsTableReminders: false,
    inspectEquipment: false,
    windowsOff: [],
  });

  const sent = [];
  seasonNineClient.requestSeasonNineClientState((name) => sent.push(name));
  assert.deepEqual(sent, ['HnmoSeasonNineClientRequest']);

  const packet = write('ServerToClient', 'HnmoSeasonNineClientState', {
    Json: '{"v":2,"season":"classic","isClassic":true,"minimap":false,"cashShop":false,"muHelper":true,"masterLevel":false,"sdShield":false,"gens":false,"sockets":false}',
  });
  assert.equal(seasonNineClient.handleSeasonNineClientState(packet), true);
  assert.deepEqual(seasonNineClient.realmFeatures(), {
    season: 'classic',
    isClassic: true,
    minimap: false,
    cashShop: false,
    muHelper: true,
    masterLevel: false,
    sdShield: false,
    gens: false,
    sockets: false,
    eventsTableReminders: false,
    inspectEquipment: false,
    windowsOff: [],
  });

  dataRoot.setSeason('s6');
  seasonNineClient.resetRealmFeatures('s6');
  assert.equal(seasonNineClient.realmFeatures().isClassic, false);
  assert.equal(seasonNineClient.realmFeatures().sdShield, true);
});

test('websiteSessionRequest marks per-season /portal routes for ?season=classic propagation', () => {
  const origin = 'https://play.example.com';
  assert.equal(sessionRequest.isPerSeasonPortalRequest(new URL('/portal/account/overview', origin), origin), true);
  assert.equal(sessionRequest.isPerSeasonPortalRequest(new URL('/portal/resets/characters', origin), origin), true);
  assert.equal(sessionRequest.isPerSeasonPortalRequest(new URL('/portal/login-ticket', origin), origin), false);
});

test('RealmServers.waitForRealm waits for async classic list after settled discovery', async () => {
  const discovery = new RealmDiscovery({
    events: null,
    isOnline: () => true,
    fetchFn: async () => new Response(JSON.stringify({
      connect: { s6: 44406, s9: false, arena: false, classic: 44706 },
    }), { status: 200 }),
  });
  await discovery.refresh({ force: true });
  assert.equal(discovery.settled, true);

  const source = new RealmServers({
    discovery,
    seasonSix: { host: '127.0.0.1', port: 44406 },
    base: [{ id: 0, connect: { host: '127.0.0.1', port: 44406 }, season: 's6' }],
    loadRealm: async (key) => {
      await new Promise((r) => setTimeout(r, 25));
      return key === 'classic' ? [{ id: 10, connect: { host: '127.0.0.1', port: 44706 }, season: 'classic' }] : [];
    },
  });

  try {
    assert.equal(source.realm('classic').state, 'loading');
    assert.equal(source.servers().length, 1);

    await source.waitForRealm('arena', 2_000);
    assert.equal(source.realm('arena').state, 'disabled');

    await source.waitForRealm('classic', 2_000);
    assert.equal(source.realm('classic').state, 'active');
    assert.deepEqual(source.servers().filter((s) => s.season === 'classic').map((s) => s.id), [10]);
  } finally {
    source.dispose();
  }
});

test('formatMyRankSummaryHtml omits master level in Classic mode while keeping it for non-Classic', () => {
  const sample = { name: 'DarkHero', rank: 2, level: 350, masterLevel: 0, resets: 4, levelUpPoints: 0 };
  const classicHtml = formatMyRankSummaryHtml(sample, true);
  assert.match(classicHtml, /<strong>DarkHero<\/strong>/);
  assert.match(classicHtml, /#2/);
  assert.match(classicHtml, /RS 4 · Lv 350$/);
  assert.doesNotMatch(classicHtml, /\+ML/);

  const nonClassicHtml = formatMyRankSummaryHtml({ ...sample, masterLevel: 25 }, false);
  assert.match(nonClassicHtml, /RS 4 · Lv 350 \(\+ML 25\)$/);
});

test('vipWindow helpers build season-scoped settings URL and toggle hnmo-no-vip body class', () => {
  assert.equal(websiteSettingsUrlForSeason('s6'), '/website/settings');
  assert.equal(websiteSettingsUrlForSeason(null), '/website/settings');
  assert.equal(websiteSettingsUrlForSeason('classic'), '/website/settings?season=classic');
  assert.equal(websiteSettingsUrlForSeason('s9'), '/website/settings?season=s9');

  const classes = new Set();
  const prevDocument = globalThis.document;
  globalThis.document = {
    body: {
      classList: {
        toggle(name, force) {
          if (force) classes.add(name);
          else classes.delete(name);
          return force;
        },
      },
    },
  };
  try {
    syncVipBodyClass(false);
    assert.equal(classes.has(NO_VIP_CLASS), true);
    syncVipBodyClass(true);
    assert.equal(classes.has(NO_VIP_CLASS), false);
  } finally {
    globalThis.document = prevDocument;
  }
});

test('Classic 4-surface checks: #season=classic without ticket, touchControls jewel-bank guard, and calculator Classic support', () => {
  const srcRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../src');
  const pubRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../public');
  const mainTs = fs.readFileSync(path.join(srcRoot, 'main.ts'), 'utf8');
  const touchTs = fs.readFileSync(path.join(srcRoot, 'ui/touchControls.ts'), 'utf8');
  const calcTs = fs.readFileSync(path.join(srcRoot, 'calculator.ts'), 'utf8');
  const calcHtml = fs.readFileSync(path.join(pubRoot, 'calculator.html'), 'utf8');

  assert.match(mainTs, /readLaunchParamsFromUrl\(location\.hash,\s*location\.search\)\.season/, 'main.ts must resolve #season=classic even without login ticket');
  assert.match(touchTs, /hnmo-classic-realm #touchMore button\[data-event="hnmo-jewel-bank-open"\]/);
  assert.match(calcHtml, /calc-season/);
  assert.match(calcTs, /\?season=/);
  assert.match(calcTs, /var\(--gold\)/);
  assert.doesNotMatch(calcTs, /#f1cf7a/);
});

test('C4: Hud hides #btn_cshop and #btn_cshop_top completely whenever Cash Shop is OFF (Classic and non-Classic)', async () => {
  const hudSrc = fs.readFileSync(path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../src/ui/hud.ts'), 'utf8');
  assert.doesNotMatch(hudSrc, /!document\.body\.classList\.contains\('hnmo-classic-realm'\)/,
    'Cash shop button hiding must apply whenever Cash Shop is OFF, not only when hnmo-classic-realm is set.');

  const classes = new Set();
  const prevDoc = globalThis.document;
  const prevWin = globalThis.window;
  const prevEl = globalThis.Element;
  const prevLs = globalThis.localStorage;
  const prevRaf = globalThis.requestAnimationFrame;

  class FakeEl {
    constructor(tag = 'div') {
      this.tagName = tag.toUpperCase();
      this.style = { display: '', setProperty() {} };
      this.dataset = {};
      this.attrs = new Map();
      this.children = [];
      this.title = '';
      this.innerHTML = '';
      this.classList = {
        add: (c) => classes.add(c),
        remove: (c) => classes.delete(c),
        contains: (c) => classes.has(c),
        toggle: (c, f) => (f ? classes.add(c) : classes.delete(c)),
      };
    }
    setAttribute(k, v) { this.attrs.set(k, String(v)); }
    getAttribute(k) { return this.attrs.get(k) ?? null; }
    addEventListener() {}
    append(...nodes) { this.children.push(...nodes); }
    replaceWith() {}
    closest() { return null; }
  }

  globalThis.Element = FakeEl;
  globalThis.localStorage = { getItem: () => null, setItem() {}, removeItem() {} };
  globalThis.window = { innerWidth: 1280, innerHeight: 720, devicePixelRatio: 1, addEventListener() {} };
  globalThis.document = {
    documentElement: { style: { setProperty() {} } },
    body: new FakeEl('body'),
    createElement: (tag) => new FakeEl(tag),
  };
  globalThis.requestAnimationFrame = () => 1;

  try {
    const { Hud } = await load('ui/hud.js');
    const { CharacterStats } = await load('game/stats.js');
    const stats = new CharacterStats({ onPacket: () => () => {} }, 400, {
      CurrentExperience: 0, ExperienceForNextLevel: 1000, LevelUpPoints: 0,
      Strength: 20, Agility: 20, Vitality: 20, Energy: 20, Leadership: 0,
      CurrentHealth: 100, MaximumHealth: 100, CurrentMana: 50, MaximumMana: 50,
      CurrentShield: 0, MaximumShield: 0, CurrentAbility: 10, MaximumAbility: 10,
      Money: 0, AttackSpeed: 10, MagicSpeed: 10, MaximumAttackSpeed: 100, Resets: 0,
      UsedFruitPoints: 0, MaxFruitPoints: 0, UsedNegativeFruitPoints: 0, MaxNegativeFruitPoints: 0, InventoryExtensions: 0,
    });
    const hud = new Hud(stats, { inventory: () => {} });
    const btnCshop = new FakeEl('button');
    const btnCshopTop = new FakeEl('button');
    const barSd = new FakeEl('div');
    hud.doc = {
      $: (sel) => ({ '#btn_cshop': btnCshop, '#btn_cshop_top': btnCshopTop, '#bar_sd': barSd }[sel] ?? null),
      update() {},
    };

    // Even WITHOUT hnmo-classic-realm on document.body, cashShop=false MUST hide the shop buttons completely.
    classes.clear();
    hud.setClassicGating({ cashShop: false, sdShield: true });
    assert.equal(btnCshop.style.display, 'none');
    assert.equal(btnCshopTop.style.display, 'none');

    // Toggling on/off via setCashShopShown must also sync live button display immediately.
    hud.setCashShopShown(true);
    assert.equal(btnCshop.style.display, '');
    assert.equal(btnCshopTop.style.display, '');
    hud.setCashShopShown(false);
    assert.equal(btnCshop.style.display, 'none');
    assert.equal(btnCshopTop.style.display, 'none');
  } finally {
    globalThis.document = prevDoc;
    globalThis.window = prevWin;
    globalThis.Element = prevEl;
    globalThis.localStorage = prevLs;
    globalThis.requestAnimationFrame = prevRaf;
  }
});

test('C5: Web and Desktop C++ hide DL/SUM/RF/ML/SD/Gens/CashShop identically in Classic 0.97d mode', () => {
  const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../..');
  const mainTs = fs.readFileSync(path.join(repoRoot, 'client/web/src/main.ts'), 'utf8');
  const charMakeCpp = fs.readFileSync(path.join(repoRoot, 'client/src/source/Character/CharMakeWin.cpp'), 'utf8');
  const clientStateCpp = fs.readFileSync(path.join(repoRoot, 'client/src/source/GameLogic/SeasonNine/SeasonNineClientState.cpp'), 'utf8');
  const mainFrameCpp = fs.readFileSync(path.join(repoRoot, 'client/src/source/UI/HUD/MainFrameWindow.cpp'), 'utf8');
  const charInfoCpp = fs.readFileSync(path.join(repoRoot, 'client/src/source/UI/Character/CharacterInfoWindow.cpp'), 'utf8');
  const windowMenuCpp = fs.readFileSync(path.join(repoRoot, 'client/src/source/UI/Dialogs/WindowMenu.cpp'), 'utf8');

  // Web hides DL(4), SUM(5), RF(6) in askNewCharacter + disables ML/SD/Gens/CashShop via seasonNineClient defaults & syncClassicRealmUi.
  assert.match(mainTs, /const classIndices = isClassicRealm \? \[0, 1, 2, 3\] : CLASSES\.map/);
  assert.match(mainTs, /hnmo-no-master-level/);
  assert.match(mainTs, /hnmo-no-sd-shield/);
  assert.match(mainTs, /hnmo-no-gens/);

  // Desktop C++ hides CLASS_DARK_LORD..MAX_CLASS (DL/SUM/RF) + disables ML/SD/Gens/CashShop in Classic.
  assert.match(charMakeCpp, /IsClassicRealm\(\)[\s\S]*?CLASS_DARK_LORD/);
  assert.match(clientStateCpp, /m_hasServerFeatures \? m_cashShopEnabled : !IsClassicRealm\(\)/);
  assert.match(clientStateCpp, /m_hasServerFeatures \? m_masterLevelEnabled : !IsClassicRealm\(\)/);
  assert.match(clientStateCpp, /m_hasServerFeatures \? m_sdShieldEnabled : !IsClassicRealm\(\)/);
  assert.match(clientStateCpp, /m_hasServerFeatures \? m_gensEnabled : !IsClassicRealm\(\)/);
  assert.match(mainFrameCpp, /SdShieldEnabled\(\)/);
  assert.match(mainFrameCpp, /CashShopEnabled\(\)/);
  assert.match(charInfoCpp, /MasterLevelEnabled\(\)/);
  assert.match(windowMenuCpp, /GensEnabled\(\)/);
});

test('C5-web: per-season portal paths, sub-page ?season= forwarding, Hero Play href, and Classic item overrides', async () => {
  const origin = 'https://play.example.com';
  for (const route of [
    '/portal/account/password',
    '/portal/account/test-topup/orders',
    '/portal/account/email/state',
    '/portal/account/tracker/privacy',
    '/portal/safety/account',
  ]) {
    assert.equal(sessionRequest.isPerSeasonPortalRequest(new URL(route, origin), origin), true, `Expected per-season portal route: ${route}`);
  }

  const { appendRequestedSeason } = await load('launchSeason.js');
  assert.equal(appendRequestedSeason('/website/server-guide', '?season=classic'), '/website/server-guide?season=classic');
  assert.equal(appendRequestedSeason('/website/tracker/item?serial=123', '?season=classic'), '/website/tracker/item?serial=123&season=classic');
  assert.equal(appendRequestedSeason('/website/combat-guide', '?season=invalid'), '/website/combat-guide');

  const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../..');
  const websiteTs = fs.readFileSync(path.join(repoRoot, 'client/web/src/website.ts'), 'utf8');
  assert.match(websiteTs, /function renderHeroSeason[\s\S]*?a\[data-enter-game\][\s\S]*?appendSeasonToUrl\(["']\/account\.html\?play=1["'],\s*targetSeason\)/);
  assert.match(websiteTs, /seasonUrl\(["']\/website\/community["']\)/);
  assert.match(websiteTs, /seasonUrl\(["']\/website\/news["']\)/);

  for (const relPath of [
    'client/web/src/websiteServerGuide.ts',
    'client/web/src/websiteClassGuide.ts',
    'client/web/src/websiteEventGuide.ts',
    'client/web/src/websiteItemGuide.ts',
    'client/web/src/websiteCombatGuide.ts',
    'client/web/src/websiteItemHistory.ts',
    'client/web/src/websiteJewelHistory.ts',
    'client/web/src/websitePvpHistory.ts',
    'client/web/src/topupPage.ts',
    'client/web/src/topupTestPackages.ts',
  ]) {
    const src = fs.readFileSync(path.join(repoRoot, relPath), 'utf8');
    assert.match(src, /appendRequestedSeason|parseLaunchSeason/, `Expected ?season= forwarding helper in ${relPath}`);
  }

  const prevFetch = globalThis.fetch;
  const seenUrls = [];
  globalThis.fetch = async (url) => {
    seenUrls.push(String(url));
    if (String(url).endsWith('SharedModels.json')) return { ok: true, status: 200, json: async () => ({ models: [] }) };
    if (String(url).endsWith('PartModels.json')) return { ok: true, status: 200, json: async () => ({ partModels: [] }) };
    if (/\/data\/Items\/(Models\/)?Group\d\d_/.test(String(url))) {
      const m = /Group(\d\d)_/.exec(String(url));
      return { ok: true, status: 200, json: async () => (String(url).includes('/Models/') ? { group: Number(m[1]), models: [] } : { group: Number(m[1]), items: [] }) };
    }
    if (String(url) === '/website/items?season=classic') {
      return { ok: true, status: 200, json: async () => ({ items: [{ group: 0, number: 0, name: { en: 'Classic Kris' } }] }) };
    }
    return { ok: false, status: 404, json: async () => null };
  };
  try {
    const itemsMod = await load('game/items.js');
    dataRoot.setSeason('s6');
    dataRoot.setSeason('classic');
    const classicCatalog = await itemsMod.loadItemCatalog();
    assert.equal(seenUrls.includes('/website/items?season=classic'), true, 'Classic item catalog must fetch /website/items?season=classic');
    assert.equal(classicCatalog.definitions.get('0:0')?.name?.en, 'Classic Kris');
    dataRoot.setSeason('s6');
  } finally {
    globalThis.fetch = prevFetch;
  }
});

test('C5-mobile: mobileHud and touchControls hide identical Classic-excluded entries (incl. escrow & market)', async () => {
  const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../..');
  const touchSrc = fs.readFileSync(path.join(repoRoot, 'client/web/src/ui/touchControls.ts'), 'utf8');
  const hudSrc = fs.readFileSync(path.join(repoRoot, 'client/web/src/ui/mobileHud.ts'), 'utf8');

  const touchMatches = [...touchSrc.matchAll(/body\.hnmo-classic-realm\s+#touchMore\s+button\[data-event="([^"]+)"\]/g)]
    .map((m) => m[1])
    .sort();
  assert.deepEqual(touchMatches, [
    'hnmo-escrow-open',
    'hnmo-jewel-bank-open',
    'hnmo-leftovers-open',
    'hnmo-market-open',
    'hnmo-marriage-open',
    'hnmo-mount-chain-open',
    'hnmo-season-plan-open',
  ]);

  const classicBlockMatch = /if\s*\(cls\.contains\('hnmo-classic-realm'\)\s*&&\s*(?:\(([^)]+)\)|isClassicExcludedMenuEvent\(([^)]+)\))\s*\)\s*continue;/.exec(hudSrc);
  assert.ok(classicBlockMatch, 'Expected cls.contains("hnmo-classic-realm") menu filter in mobileHud.ts');

  for (const ev of touchMatches) {
    assert.equal(hudSrc.includes(ev) && /isClassicExcludedMenuEvent|cls\.contains\('hnmo-classic-realm'\)/.test(hudSrc), true);
  }

  const blockStart = hudSrc.indexOf("cls.contains('hnmo-classic-realm')");
  const classicSetMatch = /CLASSIC_EXCLUDED_MENU_EVENTS\s*=\s*new\s+Set\(\[([^\]]+)\]\)/.exec(hudSrc);
  const gatedText = classicSetMatch ? classicSetMatch[1] : hudSrc.slice(blockStart, hudSrc.indexOf('continue;', blockStart) + 9);
  const hudEvents = [...gatedText.matchAll(/'(hnmo-[^']+)'/g)].map((m) => m[1]).sort();
  assert.deepEqual(hudEvents, touchMatches, 'mobileHud Classic-realm filter must hide the exact same events as touchControls.ts');

  const mobileHudMod = await load('ui/mobileHud.js');
  if (typeof mobileHudMod.isClassicExcludedMenuEvent === 'function') {
    for (const ev of touchMatches) {
      assert.equal(mobileHudMod.isClassicExcludedMenuEvent(ev), true, `Expected isClassicExcludedMenuEvent(${ev}) === true`);
    }
    assert.equal(mobileHudMod.isClassicExcludedMenuEvent('hnmo-vip-open'), false);
    assert.equal(mobileHudMod.isClassicExcludedMenuEvent('hnmo-giftbox-open'), false);
  }
});

test('C5-mobile-visibility: mobileHud sets data-menu-event and touchControls hides market/escrow/arena when disabled', () => {
  const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../..');
  const touchSrc = fs.readFileSync(path.join(repoRoot, 'client/web/src/ui/touchControls.ts'), 'utf8');
  const hudSrc = fs.readFileSync(path.join(repoRoot, 'client/web/src/ui/mobileHud.ts'), 'utf8');

  assert.match(
    hudSrc,
    /if\s*\(\s*entry\.event\s*\)\s*b\.dataset\.menuEvent\s*=\s*entry\.event\s*;/,
    'Expected mobileHud.ts to set b.dataset.menuEvent = entry.event for store-mode hiding',
  );

  for (const [bodyClass, ev] of [
    ['hnmo-no-market', 'hnmo-market-open'],
    ['hnmo-no-escrow', 'hnmo-escrow-open'],
    ['hnmo-no-arena', 'hnmo-arena-open'],
  ]) {
    assert.match(
      touchSrc,
      new RegExp(`body\\.${bodyClass}\\s+#touchMore\\s+button\\[data-event="${ev}"\\]`),
      `Expected touchControls.ts CSS rule hiding ${ev} under body.${bodyClass}`,
    );
  }
});

test('e2e(3): syncClassicRealmUi requires both f.cashShop and state.cashShop.available, and calculatorEndpoint omits ?season=s6', () => {
  const repoRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../..');
  const mainSrc = fs.readFileSync(path.join(repoRoot, 'client/web/src/main.ts'), 'utf8');
  const calcSrc = fs.readFileSync(path.join(repoRoot, 'client/web/src/calculator.ts'), 'utf8');

  const syncMatch = mainSrc.match(/const\s+syncClassicRealmUi\s*=\s*\([^)]*\)\s*=>\s*\{[\s\S]*?\r?\n  \};/);
  assert.ok(syncMatch, 'Expected syncClassicRealmUi() in client/web/src/main.ts');
  const syncBody = syncMatch[0];
  assert.match(
    syncBody,
    /const\s+cashShopEnabled\s*=\s*f\.cashShop\s*&&\s*\(state\.cashShop\?\.available\s*\?\?\s*false\);/,
    'Expected syncClassicRealmUi to require both f.cashShop and state.cashShop?.available',
  );
  assert.match(
    syncBody,
    /document\.body\.classList\.toggle\(NO_CASH_SHOP_CLASS,\s*!cashShopEnabled\);/,
    'Expected NO_CASH_SHOP_CLASS to toggle off !cashShopEnabled',
  );
  assert.match(
    syncBody,
    /hud\.setClassicGating\(\{\s*sdShield:\s*f\.sdShield,\s*cashShop:\s*cashShopEnabled\s*\}\);/,
    'Expected hud.setClassicGating to pass cashShop: cashShopEnabled',
  );
  assert.doesNotMatch(
    syncBody,
    /!f\.cashShop\s*&&|f\.cashShop\s*\|\|/,
    'syncClassicRealmUi must not use inverted !f.cashShop && or f.cashShop || logic',
  );

  const calcMatch = calcSrc.match(/function\s+calculatorEndpoint\s*\([^)]*\)\s*:\s*string\s*\{[\s\S]*?\r?\n\}/);
  assert.ok(calcMatch, 'Expected calculatorEndpoint() in client/web/src/calculator.ts');
  const calcBody = calcMatch[0];
  assert.match(
    calcBody,
    /season\s*===\s*'s6'\s*\?\s*'\/website\/build-calculator'/,
    'Expected calculatorEndpoint() to omit ?season=s6 for default s6 route compatibility',
  );
});
