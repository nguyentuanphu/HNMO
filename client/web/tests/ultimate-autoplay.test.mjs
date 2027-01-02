// Unit tests for #18 Ultimate Autoplay improvements: cyan quest sparkle trail, larger sparkles, and live policy refresh.
// Run: node --test client/web/tests/ultimate-autoplay.test.mjs (after npm run build).
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const sparkleGoalMod = await import(pathToFileURL(path.resolve(__dirname, '../public/js/game/sparkleGoal.js')).href);
const sparklesSource = fs.readFileSync(path.resolve(__dirname, '../public/js/game/autoPlaySparkles.js'), 'utf8');
const uapWindowSource = fs.readFileSync(path.resolve(__dirname, '../public/js/ui/ultimateAutoPlayWindow.js'), 'utf8');

const { SPARKLE_COLORS, SPARKLE_POINT_SIZE, onboardingTargetCell, resolveSparkleGoal } = sparkleGoalMod;

test('sparkles use larger particle size with radial glow map and cyan quest color', () => {
  assert.ok(typeof SPARKLE_POINT_SIZE === 'number' && SPARKLE_POINT_SIZE >= 48, `Expected SPARKLE_POINT_SIZE >= 48, got ${SPARKLE_POINT_SIZE}`);
  assert.equal(SPARKLE_COLORS.quest, 0x38bdf8);
  assert.match(sparklesSource, /size:\s*56\b/);
  assert.match(sparklesSource, /DataTexture/);
});

test('resolveSparkleGoal returns cyan quest trail for active same-map guide objective when no autoplay/boss target is set', () => {
  const activeOnboarding = {
    status: 'active',
    current: { where: { map: 0, x: 132, y: 126 } },
  };

  assert.deepEqual(onboardingTargetCell(activeOnboarding, 0), { x: 132, y: 126 });
  assert.equal(onboardingTargetCell(activeOnboarding, 3), null, 'different map must not point to Lorencia coords');
  assert.equal(onboardingTargetCell({ ...activeOnboarding, status: 'done' }, 0), null);
  assert.equal(onboardingTargetCell({ status: 'active', current: { where: { map: 0, x: -1, y: -1 } } }, 0), null);

  assert.deepEqual(
    resolveSparkleGoal({ autoPlayTarget: null, bossCell: null, questCell: onboardingTargetCell(activeOnboarding, 0) }),
    { kind: 'quest', cell: { x: 132, y: 126 } },
  );

  assert.deepEqual(
    resolveSparkleGoal({ autoPlayTarget: { x: 140, y: 120 }, bossCell: { x: 150, y: 150 }, questCell: { x: 132, y: 126 } }),
    { kind: 'autoplay', cell: { x: 140, y: 120 } },
  );

  assert.deepEqual(
    resolveSparkleGoal({ autoPlayTarget: null, bossCell: { x: 150, y: 150 }, questCell: { x: 132, y: 126 } }),
    { kind: 'boss', cell: { x: 150, y: 150 } },
  );
});

test('UltimateAutoPlayWindow exposes unthrottled refreshPolicy for live VIP updates', () => {
  assert.match(uapWindowSource, /refreshPolicy\s*\(\)/);
});

test('PERSISTENT_HUD_DOCS includes rml-ultimate_autoplay_window so Escape still opens SysMenu', () => {
  const mainSource = fs.readFileSync(path.resolve(__dirname, '../src/main.ts'), 'utf8');
  assert.match(mainSource, /PERSISTENT_HUD_DOCS[\s\S]*?rml-ultimate_autoplay_window/);
  assert.match(uapWindowSource, /this\.doc\.host\.hidden\s*=\s*true/);
});

test('A2: all 16 Autoplay character toggles/values default OFF (false / 0 / custom) and 1-page 6-section UI is wired', async () => {
  const cfgMod = await import(pathToFileURL(path.resolve(__dirname, '../public/js/game/autoPlayConfig.js')).href);
  const extrasMod = await import(pathToFileURL(path.resolve(__dirname, '../public/js/game/autoPlayExtras.js')).href);
  const initCfg = cfgMod.initialAutoPlayConfig();
  const defCfg = cfgMod.defaultAutoPlayConfig();
  const defExtras = extrasMod.defaultExtrasSettings();

  assert.equal(initCfg.returnToOriginalPosition, false);
  assert.equal(initCfg.buffDuration, false);
  assert.equal(initCfg.buffDurationParty, false);
  assert.equal(initCfg.fallbackBasicAttack, false);
  assert.equal(defCfg.fallbackBasicAttack, false);
  assert.equal(initCfg.huntingRange, 6);
  assert.equal(cfgMod.decodeAutoPlayConfig(cfgMod.encodeAutoPlayConfig({ ...defCfg, huntingRange: 4 })).huntingRange, 4);
  assert.equal(initCfg.obtainingRange, 8);
  assert.equal(initCfg.pickAllItems, true);
  assert.equal(defCfg.obtainingRange, 8);
  assert.equal(defCfg.pickAllItems, true);
  assert.equal(initCfg.maxSecondsAway, 0);

  // Saved server C2 AE settings with pickup disabled (0, false) stay preserved when decoded.
  const savedZeroPickup = cfgMod.encodeAutoPlayConfig({ ...defCfg, obtainingRange: 0, pickAllItems: false });
  const decodedZeroPickup = cfgMod.decodeAutoPlayConfig(savedZeroPickup);
  assert.equal(decodedZeroPickup.obtainingRange, 0);
  assert.equal(decodedZeroPickup.pickAllItems, false);

  assert.equal(defExtras.returnWhenBagFull, false);
  assert.equal(defExtras.returnWhenOutOfPotions, false);
  assert.equal(defExtras.sellJunk, false);
  assert.equal(defExtras.alertOnDeath, false);
  assert.equal(defExtras.alertOnBagFull, false);
  assert.equal(defExtras.preset, 'custom');
  assert.equal(defExtras.useManaPotion, false);
  assert.equal(defExtras.autoDepositJewels, false);
  assert.equal(defExtras.prioritizeRareDrops, false);
  assert.equal(defExtras.patrolEnabled, false);
  assert.equal(defExtras.patrolIdleSeconds, 0);
  assert.equal(defExtras.retreatHpPercent, 0);
  assert.equal(defExtras.showUltimateHud, false);
  assert.equal(defExtras.sparkleGuide, false);

  const onePageSrc = fs.readFileSync(path.resolve(__dirname, '../src/ui/autoPlayHnmoTabs.ts'), 'utf8');
  for (const sec of ['combat', 'buffs', 'recovery', 'loot', 'patrol', 'stats']) {
    assert.match(onePageSrc, new RegExp(`data-ap-section=["']${sec}["']`));
  }
  assert.equal((onePageSrc.match(/id="uap-go-town"/g) ?? []).length, 1);
  assert.match(onePageSrc, /patrolIdleSeconds[\s\S]*?0,\s*120/);
  assert.match(onePageSrc, /#panel\.hnmo-onepage-panel > :not\(#hnmo_autoplay_onepage\)/);
  assert.match(onePageSrc, /hnmo-theme-red/);
  assert.match(onePageSrc, /hnmo-theme-classic/);
  assert.match(onePageSrc, /hnmo-theme-blue/);
  assert.match(onePageSrc, /data-ap-tab=/);

  const winSrc = fs.readFileSync(path.resolve(__dirname, '../src/ui/autoPlayWindows.ts'), 'utf8');
  assert.match(winSrc, /detailDoc\.host\.style\.display = !this\.hnmoTabs && this\.detailVisible \? '' : 'none'/);
  const initMatch = winSrc.match(/private initConfig\(\): void \{[\s\S]*?\n  \}/);
  assert.ok(initMatch, 'expected initConfig() method');
  assert.doesNotMatch(initMatch[0], /extras\.save\(/);
  assert.doesNotMatch(initMatch[0], /onApply/);

  const hudSrc = fs.readFileSync(path.resolve(__dirname, '../src/ui/ultimateAutoPlayWindow.ts'), 'utf8');
  assert.match(hudSrc, /open_label:\s*tx\('Settings \(Alt\+Z\)',\s*'Cài đặt \(Alt\+Z\)'\)/);
  assert.match(hudSrc, /this\.model\.open_label\s*=\s*tx\('Settings \(Alt\+Z\)',\s*'Cài đặt \(Alt\+Z\)'\)/);
  assert.match(hudSrc, /this\.model\.metrics_hidden\s*=\s*this\.minimized;/);
  assert.match(hudSrc, /this\.model\.town_hidden\s*=\s*this\.minimized;/);
  const hudRml = fs.readFileSync(path.resolve(__dirname, '../../src/bin/Data/Interface/RmlUi/ultimate_autoplay_window.rml'), 'utf8');
  assert.match(hudRml, /data-class-hidden="metrics_hidden"/);
  assert.match(hudRml, /data-class-hidden="town_hidden"/);
});

test('A4: accountPage uses data-account-section="vip" for hiding and accountVip supports S6/S9/Arena/Classic realm selection', () => {
  const accountPageSrc = fs.readFileSync(path.resolve(__dirname, '../src/accountPage.ts'), 'utf8');
  const accountVipSrc = fs.readFileSync(path.resolve(__dirname, '../src/accountVip.ts'), 'utf8');
  assert.doesNotMatch(accountPageSrc, /data-account-tab="vip"/);
  assert.match(accountPageSrc, /\[data-account-section="vip"\]/);
  assert.match(accountPageSrc, /\[data-mobile-section="vip"\]/);
  assert.match(accountPageSrc, /id:\s*'s6'[\s\S]*id:\s*'s9'[\s\S]*id:\s*'arena'[\s\S]*id:\s*'classic'/);
  assert.match(accountVipSrc, /dataset\.vipRealm/);
  assert.match(accountVipSrc, /\?season=/);
});

test('A4 runtime: AccountVip switches realm query, isolates pending storage keys, and reports unbridged secondary realms', async () => {
    const prevDoc = globalThis.document;
    const prevStorage = globalThis.sessionStorage;
    const storageMap = new Map();
    const makeEl = (tag) => ({
      tagName: tag, style: {}, dataset: {}, attributes: {}, listeners: {}, children: [],
      textContent: '', hidden: false, disabled: false, type: '', className: '', id: '',
      setAttribute(k, v) { this.attributes[k] = String(v); },
      addEventListener(e, fn) { (this.listeners[e] ??= []).push(fn); },
      replaceChildren(...kids) { this.children = kids; },
      append(...kids) { this.children.push(...kids); },
    });
    const flattenText = (el) => {
      if (!el || typeof el !== 'object') return String(el ?? '');
      return [el.textContent, ...(el.children ?? []).map(flattenText)].filter(Boolean).join(' ');
    };
    const findNodes = (el, pred, out = []) => {
      if (!el || typeof el !== 'object') return out;
      if (pred(el)) out.push(el);
      for (const c of el.children ?? []) findNodes(c, pred, out);
      return out;
    };
    globalThis.document = { createElement: makeEl };
    globalThis.sessionStorage = {
      getItem: (k) => storageMap.get(k) ?? null,
      setItem: (k, v) => storageMap.set(k, v),
      removeItem: (k) => storageMap.delete(k),
    };

    try {
      storageMap.set('hnmo.vip.operation.HERO', JSON.stringify({
        operationId: '00000000-0000-0000-0000-000000000001',
        levelId: 1,
        days: 7,
        offerToken: 'a'.repeat(64),
      }));
      storageMap.set('hnmo.vip.operation.s9.HERO', JSON.stringify({
        operationId: '00000000-0000-0000-0000-000000000009',
        levelId: 2,
        days: 30,
        offerToken: 'b'.repeat(64),
      }));

      const { AccountVip } = await import(pathToFileURL(path.resolve(__dirname, '../public/js/accountVip.js')).href);
      let selectedRealm = 's6';
      const requests = [];
      const errors = [];
      const s6Offer = { levelId: 1, nameEn: 'S6 Bronze', nameVi: 'S6 Dong', days: 7, price: 100, coinType: 'WCoinC', experiencePercent: 10, zenPercent: 10, dailyCoins: 0, dailyCoinType: 'WCoinC', offerToken: 'c'.repeat(64) };
      const classicOffer = { levelId: 2, nameEn: 'Classic Silver', nameVi: 'Classic Bac', days: 14, price: 200, coinType: 'WCoinC', experiencePercent: 20, zenPercent: 20, dailyCoins: 0, dailyCoinType: 'WCoinC', offerToken: 'd'.repeat(64) };
      const vip = new AccountVip({
        language: () => 'en',
        accountKey: () => 'hero',
        request: async (reqPath, body) => {
          requests.push({ reqPath, body });
          if (reqPath.includes('season=s9')) throw new Error('404');
          if (reqPath.includes('season=arena')) throw new Error('503');
          if (reqPath.includes('season=classic')) {
            return { enabled: true, active: null, offers: [classicOffer], daily: { available: false, claimed: false }, status: reqPath.includes('purchase') ? 'Applied' : 'Ok', rule: '' };
          }
          return { enabled: true, active: null, offers: [s6Offer], daily: { available: false, claimed: false }, status: 'Ok', rule: '' };
        },
        changed: () => {},
        error: (err) => errors.push(err),
        realms: [
          { id: 's6', labelEn: 'Season 6.3', labelVi: 'Season 6.3' },
          { id: 's9', labelEn: 'Season 9', labelVi: 'Season 9' },
          { id: 'arena', labelEn: 'Arena', labelVi: 'Arena' },
          { id: 'classic', labelEn: 'Classic 0.97d', labelVi: 'Classic 0.97d' },
        ],
        selectedRealm: () => selectedRealm,
        onSelectRealm: (next) => { selectedRealm = next; void vip.open(); },
      });

      await vip.open();
      assert.deepEqual(requests[0], {
        reqPath: '/portal/account/vip/state',
        body: { operationId: '00000000-0000-0000-0000-000000000001' },
      });
      assert.equal(errors.length, 0);

      // Select an S6 offer (staged in memory) before switching realms.
      const s6ChooseBtn = findNodes(vip.root, (n) => n.tagName === 'button' && n.textContent === 'Review purchase')[0];
      assert.ok(s6ChooseBtn);
      s6ChooseBtn.listeners.click[0]();
      assert.match(flattenText(vip.root), /Confirm purchase/);

      // Switch to S9 (404 disconnected): stale S6 offer/operation cleared & ?season=s9 called.
      const s9Btn = findNodes(vip.root, (n) => n.dataset?.vipRealm === 's9')[0];
      assert.ok(s9Btn);
      s9Btn.listeners.click[0]();
      await new Promise((r) => setTimeout(r, 0));
      assert.deepEqual(requests[1], {
        reqPath: '/portal/account/vip/state?season=s9',
        body: { operationId: '00000000-0000-0000-0000-000000000009' },
      });
      assert.equal(errors.length, 0);
      assert.doesNotMatch(flattenText(vip.root), /Confirm purchase|Retry pending purchase|S6 Bronze/);
      assert.match(flattenText(vip.root), /Website VIP for Season 9 is not connected to this portal yet/);

      // Switch to Arena (503 disconnected): ?season=arena called, never bare /portal/account/vip/*.
      const arenaBtn = findNodes(vip.root, (n) => n.dataset?.vipRealm === 'arena')[0];
      assert.ok(arenaBtn);
      arenaBtn.listeners.click[0]();
      await new Promise((r) => setTimeout(r, 0));
      assert.deepEqual(requests[2], { reqPath: '/portal/account/vip/state?season=arena', body: {} });
      assert.match(flattenText(vip.root), /Website VIP for Arena is not connected to this portal yet/);

      // Switch to Classic (connected): ?season=classic state + purchase never hit S6 bare route.
      const classicBtn = findNodes(vip.root, (n) => n.dataset?.vipRealm === 'classic')[0];
      assert.ok(classicBtn);
      classicBtn.listeners.click[0]();
      await new Promise((r) => setTimeout(r, 0));
      assert.deepEqual(requests[3], { reqPath: '/portal/account/vip/state?season=classic', body: {} });
      assert.match(flattenText(vip.root), /Classic Silver/);
      const classicReview = findNodes(vip.root, (n) => n.tagName === 'button' && n.textContent === 'Review purchase')[0];
      classicReview.listeners.click[0]();
      const classicConfirm = findNodes(vip.root, (n) => n.tagName === 'button' && n.textContent === 'Confirm purchase')[0];
      classicConfirm.listeners.click[0]();
      await new Promise((r) => setTimeout(r, 0));
      assert.equal(requests[4].reqPath, '/portal/account/vip/purchase?season=classic');
      assert.equal(requests[4].body.offerToken, classicOffer.offerToken);
      assert.ok(requests.slice(1).every((r) => r.reqPath.includes('?season=')), 'non-S6 requests must always include ?season=');

      // Unknown realm (?season=s12): shows explicit unknown-realm message in EN & VI, skips network requests,
      // and recovers cleanly when switching back to a valid realm tab.
      selectedRealm = 's12';
      let currentLang = 'en';
      const unknownRequests = [];
      const vipUnknown = new AccountVip({
        language: () => currentLang,
        accountKey: () => 'hero',
        request: async (reqPath, body) => {
          unknownRequests.push({ reqPath, body });
          return { enabled: true, active: null, offers: [s6Offer], daily: { available: false, claimed: false }, status: '', rule: '' };
        },
        changed: () => {},
        error: () => {},
        realms: [
          { id: 's6', labelEn: 'Season 6.3', labelVi: 'Season 6.3' },
          { id: 's9', labelEn: 'Season 9', labelVi: 'Season 9' },
          { id: 'arena', labelEn: 'Arena', labelVi: 'Arena' },
          { id: 'classic', labelEn: 'Classic 0.97d', labelVi: 'Classic 0.97d' },
        ],
        selectedRealm: () => selectedRealm,
        onSelectRealm: (next) => { selectedRealm = next; void vipUnknown.open(); },
      });
      await vipUnknown.open();
      assert.equal(unknownRequests.length, 0, 'unknown realm must not fall back or query VIP endpoint');
      assert.match(flattenText(vipUnknown.root), /Unknown realm "s12"/);
      currentLang = 'vi';
      vipUnknown.refreshLanguage(true);
      assert.match(flattenText(vipUnknown.root), /Không rõ server "s12"/);
      const recoverS6 = findNodes(vipUnknown.root, (n) => n.dataset?.vipRealm === 's6')[0];
      assert.ok(recoverS6);
      recoverS6.listeners.click[0]();
      await new Promise((r) => setTimeout(r, 0));
      assert.equal(unknownRequests.length, 1);
      assert.match(flattenText(vipUnknown.root), /S6 Dong|S6 Bronze/);
    } finally {
      globalThis.document = prevDoc;
      globalThis.sessionStorage = prevStorage;
    }
  });

test('i505: muHelperPolicy (F5 59) gates Classic MU Helper features, Ultimate stopTimer/alerts/hudBar/autoPickSkills, and applies unsaved defaults', async () => {
  const s9Mod = await import(pathToFileURL(path.resolve(__dirname, '../public/js/game/seasonNineClient.js')).href);
  const extrasMod = await import(pathToFileURL(path.resolve(__dirname, '../public/js/game/autoPlayExtras.js')).href);
  const onePageSrc = fs.readFileSync(path.resolve(__dirname, '../src/ui/autoPlayHnmoTabs.ts'), 'utf8');
  const winSrc = fs.readFileSync(path.resolve(__dirname, '../src/ui/autoPlayWindows.ts'), 'utf8');

  const encodeF559 = (payload) => {
    const utf8 = new TextEncoder().encode(JSON.stringify(payload));
    const pkt = new Uint8Array(5 + utf8.length);
    pkt[0] = 0xc2;
    pkt[1] = (pkt.length >> 8) & 0xff;
    pkt[2] = pkt.length & 0xff;
    pkt[3] = 0xf5;
    pkt[4] = 0x59;
    pkt.set(utf8, 5);
    return pkt;
  };

  try {
    const handled = s9Mod.handleSeasonNineClientState(encodeF559({
      v: 2,
      season: 's6',
      isClassic: false,
      minimap: true,
      muHelper: true,
      muHelperPolicy: {
        v: 1,
        enabled: true,
        vipLevel: 1,
        features: {
          huntingRange: { mode: 0, allowed: false, vipRequired: false, requiredVipLevel: 0 },
          combo: { mode: 2, allowed: true, vipRequired: false, requiredVipLevel: 1 },
          autoRepair: { mode: 3, allowed: false, vipRequired: true, requiredVipLevel: 2 },
        },
      },
    }));
    assert.equal(handled, true);
    assert.equal(s9Mod.isMuHelperFeatureAllowed('huntingRange'), false);
    assert.equal(s9Mod.isMuHelperFeatureVipLocked('huntingRange'), false);
    assert.equal(s9Mod.isMuHelperFeatureAllowed('combo'), true);
    assert.equal(s9Mod.isMuHelperFeatureAllowed('autoRepair'), false);
    assert.equal(s9Mod.isMuHelperFeatureVipLocked('autoRepair'), true);
    assert.equal(s9Mod.muHelperFeatureRequiredVipLevel('autoRepair'), 2);

    // Master switch off disables every classic MU Helper feature.
    s9Mod.handleSeasonNineClientState(encodeF559({
      v: 2,
      season: 's6',
      isClassic: false,
      muHelper: true,
      muHelperPolicy: { v: 1, enabled: false, vipLevel: 2, features: { combo: { mode: 1, allowed: true, vipRequired: false } } },
    }));
    assert.equal(s9Mod.isMuHelperFeatureAllowed('combo'), false);

    // UI wiring checks for classic muhBadge + newly gated Ultimate keys + live refreshPolicy
    assert.match(onePageSrc, /private muhBadge\(key: MuHelperFeatureKey\)/);
    assert.match(onePageSrc, /this\.badge\('autoPickSkills'\)/);
    assert.match(onePageSrc, /this\.badge\('alerts'\)/);
    assert.match(onePageSrc, /this\.badge\('stopTimer'\)/);
    assert.doesNotMatch(onePageSrc, /showUltimateHud/);
    assert.match(winSrc, /onRealmFeaturesChange\([\s\S]*refreshPolicy\(\)/);

    // Extras defaults hydration preserves saved characters and applies defaults only when unsaved.
    const prevStorage = globalThis.localStorage;
    const store = new Map();
    globalThis.localStorage = {
      getItem: (k) => store.get(k) ?? null,
      setItem: (k, v) => store.set(k, v),
      removeItem: (k) => store.delete(k),
    };
    try {
      const dummyWorld = {
        active: () => false, start: () => {}, stop: () => {}, hero: () => undefined,
        mapNumber: () => 0, mapWarpName: () => 'lorencia', say: () => {}, walkTo: () => false,
        npcs: () => [], talkTo: () => {}, shopOpen: () => false, shopItems: () => new Map(),
        buy: () => {}, sell: () => false, selling: () => false, closeShop: () => {},
        bagItems: () => [], bagFull: () => false, healingPotions: () => 0,
        isHealingPotion: () => false, isKeeper: () => false, message: () => {},
      };
      const policyJson = JSON.stringify({
        v: 2,
        enabled: true,
        isVip: false,
        vipLevel: 0,
        features: {
          stopTimer: { mode: 0, allowed: false, vipRequired: false, requiredVipLevel: 0 },
          alerts: { mode: 2, allowed: false, vipRequired: true, requiredVipLevel: 1 },
          hudBar: { mode: 1, allowed: true, vipRequired: false, requiredVipLevel: 0 },
          autoPickSkills: { mode: 3, allowed: false, vipRequired: true, requiredVipLevel: 2 },
        },
        defaults: {
          stopAfterMinutes: 45,
          alertOnDeath: true,
          potionsToBuy: 20,
        },
      });

      const unsaved = new extrasMod.AutoPlayExtras('BrandNewHero', dummyWorld, 's6');
      unsaved.setPolicy(policyJson);
      assert.equal(unsaved.settings.stopAfterMinutes, 45);
      assert.equal(unsaved.settings.alertOnDeath, true);
      assert.equal(unsaved.settings.potionsToBuy, 20);
      assert.equal(unsaved.isFeatureAllowed('stopTimer'), false);
      assert.equal(unsaved.isFeatureAllowed('alerts'), false);
      assert.equal(unsaved.isFeatureAllowed('hudBar'), true);
      assert.equal(unsaved.isFeatureAllowed('autoPickSkills'), false);

      const saved = new extrasMod.AutoPlayExtras('ExistingHero', dummyWorld, 's6');
      saved.save({ ...extrasMod.defaultExtrasSettings(), stopAfterMinutes: 12, alertOnDeath: false, potionsToBuy: 5 });
      saved.setPolicy(policyJson);
      assert.equal(saved.settings.stopAfterMinutes, 12);
      assert.equal(saved.settings.alertOnDeath, false);
      assert.equal(saved.settings.potionsToBuy, 5);
    } finally {
      globalThis.localStorage = prevStorage;
    }
  } finally {
    s9Mod.resetRealmFeatures('s6');
  }
});
