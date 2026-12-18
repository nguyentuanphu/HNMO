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
  assert.match(uapWindowSource, /this\.doc\.host\.hidden\s*=\s*!showHud/);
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
  assert.equal(initCfg.huntingRange, 0);
  assert.equal(initCfg.obtainingRange, 0);
  assert.equal(initCfg.maxSecondsAway, 0);

  assert.equal(defExtras.returnWhenBagFull, false);
  assert.equal(defExtras.returnWhenOutOfPotions, false);
  assert.equal(defExtras.sellJunk, false);
  assert.equal(defExtras.alertOnDeath, false);
  assert.equal(defExtras.alertOnBagFull, false);
  assert.equal(defExtras.preset, 'custom');
  assert.equal(defExtras.useManaPotion, false);
  assert.equal(defExtras.autoDepositJewels, false);
  assert.equal(defExtras.prioritizeRareDrops, false);
  assert.equal(defExtras.retreatHpPercent, 0);
  assert.equal(defExtras.showUltimateHud, false);
  assert.equal(defExtras.sparkleGuide, false);

  const onePageSrc = fs.readFileSync(path.resolve(__dirname, '../src/ui/autoPlayHnmoTabs.ts'), 'utf8');
  for (const sec of ['combat', 'buffs', 'recovery', 'loot', 'patrol', 'stats']) {
    assert.match(onePageSrc, new RegExp(`data-ap-section=["']\\$\\{id\\}["']|sectionHtml\\('${sec}'`));
  }
  assert.equal((onePageSrc.match(/id="uap-go-town"/g) ?? []).length, 1);
  assert.match(onePageSrc, /#panel\.hnmo-onepage-panel #tab_0/);
  assert.match(onePageSrc, /#panel\.hnmo-onepage-panel #mhc_sticky_top/);
  assert.match(onePageSrc, /#panel\.hnmo-onepage-panel #mhc_body/);
  assert.match(onePageSrc, /#panel\.hnmo-onepage-panel \.hnmo-sec\.collapsed\s*\{\s*display:\s*block !important;/);

  const winSrc = fs.readFileSync(path.resolve(__dirname, '../src/ui/autoPlayWindows.ts'), 'utf8');
  assert.match(winSrc, /detailDoc\.host\.style\.display = !this\.hnmoTabs && this\.detailVisible \? '' : 'none'/);
});

test('A4: accountPage uses data-account-section="vip" for hiding and accountVip supports S6/S9/Classic realm selection', () => {
  const accountPageSrc = fs.readFileSync(path.resolve(__dirname, '../src/accountPage.ts'), 'utf8');
  const accountVipSrc = fs.readFileSync(path.resolve(__dirname, '../src/accountVip.ts'), 'utf8');
  assert.doesNotMatch(accountPageSrc, /data-account-tab="vip"/);
  assert.match(accountPageSrc, /\[data-account-section="vip"\]/);
  assert.match(accountPageSrc, /\[data-mobile-section="vip"\]/);
  assert.match(accountPageSrc, /id:\s*'s6'[\s\S]*id:\s*'s9'[\s\S]*id:\s*'classic'/);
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
    const vip = new AccountVip({
      language: () => 'en',
      accountKey: () => 'hero',
      request: async (reqPath, body) => {
        requests.push({ reqPath, body });
        if (reqPath.includes('season=s9')) throw new Error('503');
        return { enabled: false, active: null, offers: [], daily: { available: false, claimed: false }, status: 'Ok', rule: '' };
      },
      changed: () => {},
      error: (err) => errors.push(err),
      realms: [
        { id: 's6', labelEn: 'Season 6.3', labelVi: 'Season 6.3' },
        { id: 's9', labelEn: 'Season 9', labelVi: 'Season 9' },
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

    const s9Btn = findNodes(vip.root, (n) => n.dataset?.vipRealm === 's9')[0];
    assert.ok(s9Btn);
    s9Btn.listeners.click[0]();
    await new Promise((r) => setTimeout(r, 0));

    assert.deepEqual(requests[1], {
      reqPath: '/portal/account/vip/state?season=s9',
      body: { operationId: '00000000-0000-0000-0000-000000000009' },
    });
    assert.equal(errors.length, 0);
    assert.match(flattenText(vip.root), /Website VIP for Season 9 is not connected to this portal yet/);
  } finally {
    globalThis.document = prevDoc;
    globalThis.sessionStorage = prevStorage;
  }
});
