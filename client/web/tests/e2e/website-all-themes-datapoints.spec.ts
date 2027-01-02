import { expect, test, type Page, type Route } from '@playwright/test';
import { websiteAccountFixture } from './fixtures/websiteAccount.js';

export const WEBSITE_THEME_LIST = [
  'classic',
  'azure',
  'ember',
  'jade',
  'violet',
  'parchment',
] as const;

export type WebsiteThemeId = (typeof WEBSITE_THEME_LIST)[number];

interface ThemeExpectation {
  bg: string;
  isLight: boolean;
  colorScheme: 'dark' | 'light';
}

const THEME_EXPECTATIONS: Readonly<Record<WebsiteThemeId, ThemeExpectation>> = {
  classic: { bg: 'rgb(16, 18, 15)', isLight: false, colorScheme: 'dark' },
  azure: { bg: 'rgb(9, 22, 38)', isLight: false, colorScheme: 'dark' },
  ember: { bg: 'rgb(33, 16, 13)', isLight: false, colorScheme: 'dark' },
  jade: { bg: 'rgb(8, 29, 24)', isLight: false, colorScheme: 'dark' },
  violet: { bg: 'rgb(23, 15, 39)', isLight: false, colorScheme: 'dark' },
  parchment: { bg: 'rgb(243, 235, 216)', isLight: true, colorScheme: 'light' },
};

const VIEWPORTS = [
  { name: 'desktop', width: 1280, height: 800 },
  { name: 'mobile', width: 390, height: 844 },
] as const;

const SAMPLE_SERIAL = '9876543210abcdef9876543210abcdef';
const DEMO_LOGIN = 'ThemeHero';
const DEMO_PASS = 'demo-pass-1';

interface MockFeatureFlags {
  vipEnabled: boolean;
  combatGuideEnabled: boolean;
  trackerEnabled: boolean;
  luckyNumberEnabled: boolean;
  arenaEnabled: boolean;
  topupMilestonesEnabled: boolean;
  marketMultiSeason: boolean;
}

const ALL_ENABLED_FLAGS: MockFeatureFlags = {
  vipEnabled: true,
  combatGuideEnabled: true,
  trackerEnabled: true,
  luckyNumberEnabled: true,
  arenaEnabled: true,
  topupMilestonesEnabled: true,
  marketMultiSeason: true,
};

function fulfillJson(route: Route, body: unknown, status = 200): Promise<void> {
  return route.fulfill({ status, json: body });
}

function buildWebsiteDataSnapshot() {
  return {
    updatedAt: '2026-12-18T10:00:00Z',
    worlds: [
      {
        id: 0,
        nameEn: 'Season 6.3 World',
        nameVi: 'Thế Giới Season 6.3',
        descriptionEn: 'Primary realm',
        descriptionVi: 'Máy chủ chính',
        isOpen: true,
        openingDateSydney: '2026-12-01',
        totalPlayers: 18,
        experienceMultiplier: 15,
        dropMultiplier: 2,
        zenMultiplier: 3,
        eventPresetEn: 'Standard',
        eventPresetVi: 'Tiêu chuẩn',
        season: 's6',
        seasonBadge: 'Season 6.3',
        servers: [{ id: 0, players: 18, capacity: 250 }],
      },
    ],
    servers: [
      {
        id: 0,
        players: 18,
        capacity: 250,
        experienceRate: 15,
        masterExperienceRate: 5,
        maximumLevel: 400,
        maximumMasterLevel: 200,
        maximumCharactersPerAccount: 5,
        maximumPartySize: 5,
        worldName: 'Season 6.3 World',
        season: 's6',
        seasonBadge: 'Season 6.3',
        classes: [
          { id: 0, name: 'Dark Wizard||vi=Phù Thủy', requiredLevel: 0 },
          { id: 4, name: 'Blade Knight||vi=Chiến Binh', requiredLevel: 0 },
        ],
        maps: [
          { id: 0, name: 'Lorencia||vi=Lorencia', expMultiplier: 1.5 },
          { id: 2, name: 'Devias||vi=Devias', expMultiplier: 2.0 },
        ],
        events: [
          {
            type: 'BloodCastle',
            typeName: { en: 'Blood Castle', vi: 'Huyết Lâu' },
            name: 'Blood Castle 1',
            description: null,
            level: 1,
            minimumLevel: 15,
            maximumLevel: 80,
            durationSeconds: 900,
            capacity: 10,
            entranceFee: 10000,
          },
        ],
      },
    ],
  };
}

function buildServerGuidePayload() {
  return {
    updatedAt: '2026-12-18T10:00:00Z',
    clientRules: { en: 'Fair play enforced.', vi: 'Chơi công bằng.' },
    notForSale: { en: 'Jewels earned in game only.', vi: 'Ngọc chỉ kiếm trong game.' },
    servers: [
      {
        id: 0,
        facts: {
          maximumInventoryMoney: 2000000000,
          maximumVaultMoney: 2000000000,
          classes: [
            { id: 0, nameEn: 'Dark Wizard', nameVi: 'Phù Thủy', requiredLevel: 0, shieldConfigured: true, maximumMasterTier: 3 },
          ],
          helper: { minLevel: 1, vipMinLevel: 1, maxLevel: 400, payIntervalSeconds: 300, costPerStage: [500, 1000] },
          inventory: { maximumExtensions: 2 },
          vault: { defaultVaultCount: 2, maxVaultsPerAccount: 5, vipExtraVaults: 1, purchaseExtraVaultCost: 100, purchaseCoinType: 'WCoinC' },
          partyExperience: [{ size: 5, percent: 130, differentClassesPercent: 150 }],
          vip: [
            {
              id: 1,
              nameEn: 'Silver VIP',
              nameVi: 'VIP Bạc',
              experiencePercent: 20,
              zenPercent: 15,
              dailyCoins: 20,
              dailyCoinType: 'GoblinPoints',
              offers: [{ days: 7, price: 150, coinType: 'WCoinC' }],
            },
          ],
          catalog: {
            truncated: false,
            products: [
              {
                nameEn: 'Seal of Ascension',
                nameVi: 'Ấn Thăng Hoa',
                itemLevel: 0,
                quantity: 1,
                durationSeconds: 86400,
                price: 150,
                coinType: 'WCoinC',
                bundle: false,
              },
            ],
          },
        },
        extras: {
          systems: { antiCheatEnabled: true, activityLogEnabled: true, onlyValuableDrops: false },
          availability: { helper: true, vip: true, multiVault: true, shop: true },
          quests: [],
          questsTruncated: false,
          crafts: [
            {
              nameEn: 'Wings Tier 1',
              nameVi: 'Ép Cánh Cấp 1',
              npcEn: 'Chaos Goblin',
              npcVi: 'Yêu Tinh Hỗn Nguyên',
              itemEn: 'Satan Wings',
              itemVi: 'Cánh Ác Quỷ',
              randomMinimumLevel: 0,
              randomMaximumLevel: 4,
              upgrade: false,
              addLevel: 0,
              basePercent: 60,
              maximumPercent: 100,
              fixedZen: 1000000,
              zenPerFinalPercentage: 10000,
              excellentChance: 0,
              maximumExcellentOptions: 0,
              ingredients: [
                {
                  minimumAmount: 1,
                  maximumAmount: 1,
                  minimumItemLevel: 4,
                  maximumItemLevel: 15,
                  anyItem: false,
                  choicesTruncated: false,
                  items: [{ nameEn: 'Jewel of Chaos', nameVi: 'Ngọc Hỗn Nguyên' }],
                  options: [],
                },
              ],
              ingredientsTruncated: false,
            },
          ],
          craftsTruncated: false,
          loot: {
            gear: [
              {
                nameEn: 'Archangel Sword',
                nameVi: 'Kiếm Thiên Thần',
                slotEn: 'Right Hand',
                slotVi: 'Tay phải',
                source: 'field',
                sourceEn: 'Death Knight',
                sourceVi: 'Kỵ Sĩ Tử Thần',
                mapEn: 'Lost Tower',
                mapVi: 'Tháp Mất Tích',
                maximumLevel: 9,
              },
            ],
            gearTruncated: false,
            groups: [
              // websiteServerGuideModels.ts expects fractional drop chances in [0, 1].
              { nameEn: 'Kalima Jewels', nameVi: 'Nhóm Ngọc Kalima', minimumChance: 0.005, maximumChance: 0.025 },
            ],
            groupsTruncated: false,
          },
        },
      },
    ],
  };
}

async function attachErrorTraps(page: Page, baseOrigin: string): Promise<string[]> {
  const errors: string[] = [];
  page.on('pageerror', (err) => {
    errors.push(`pageerror: ${err.message}`);
  });
  page.on('console', (msg) => {
    if (msg.type() !== 'error') return;
    const text = msg.text();
    errors.push(`console.error: ${text}`);
  });
  page.on('response', (res) => {
    const url = res.url();
    if (!url.startsWith(baseOrigin)) return;
    if (res.status() >= 400) {
      errors.push(`HTTP ${res.status()} ${res.request().method()} ${url}`);
    }
  });
  return errors;
}

async function assertHiddenElementsStayHidden(page: Page): Promise<void> {
  const leaking = await page.evaluate(() => {
    const bad: string[] = [];
    const nodes = document.querySelectorAll<HTMLElement>('[hidden]');
    for (const el of nodes) {
      const tag = el.tagName.toLowerCase();
      if (tag === 'script' || tag === 'style' || tag === 'template' || tag === 'link') continue;
      const cs = getComputedStyle(el);
      if (cs.display !== 'none') {
        const idPart = el.id ? `#${el.id}` : '';
        const clsPart = el.className && typeof el.className === 'string'
          ? `.${el.className.trim().split(/\s+/).join('.')}`
          : '';
        bad.push(`${tag}${idPart}${clsPart} has display:${cs.display} despite [hidden]`);
      }
    }
    return bad;
  });
  expect(leaking, `CSS overrides defeated [hidden]: ${leaking.join('; ')}`).toEqual([]);
}

async function assertNoLeakTokens(page: Page, rootSelector = 'main'): Promise<void> {
  const text = await page.locator(rootSelector).innerText();
  expect(text).not.toContain('||');
  expect(text).not.toContain('@src=');
  expect(text).not.toMatch(/\b(undefined|NaN)\b/);
  const staleCells = await page.evaluate((sel) => {
    const root = document.querySelector(sel) ?? document.body;
    const hits: string[] = [];
    for (const node of root.querySelectorAll<HTMLElement>('td, dd, span, p, strong')) {
      if (!node.offsetParent) continue;
      const val = (node.textContent ?? '').trim();
      if (val === '...' || val === '…' || val === 'null') {
        hits.push(`${node.tagName}#${node.id || node.className}="${val}"`);
      }
    }
    return hits;
  }, rootSelector);
  expect(staleCells, `Placeholder/null cells found: ${staleCells.join(', ')}`).toEqual([]);
}

async function assertThemePolarityAndContrast(
  page: Page,
  theme: WebsiteThemeId,
  selectors: readonly string[],
  minRatio = 4.5,
): Promise<void> {
  const expected = THEME_EXPECTATIONS[theme];
  await expect(page.locator('html')).toHaveAttribute('data-website-theme', theme);
  await expect(page.locator('body')).toHaveCSS('background-color', expected.bg);

  const report = await page.evaluate(({ exp, sels, ratioFloor }) => {
    const parseColor = (css: string): [number, number, number, number] => {
      const m = css.match(/rgba?\(\s*([\d.]+)\s*[,\s]\s*([\d.]+)\s*[,\s]\s*([\d.]+)(?:\s*[,/]\s*([\d.]+))?/i);
      if (!m) return [0, 0, 0, 1];
      return [Number(m[1]), Number(m[2]), Number(m[3]), m[4] !== undefined ? Number(m[4]) : 1];
    };
    const relLum = (rgba: [number, number, number, number]): number => {
      const channels = [rgba[0], rgba[1], rgba[2]].map((c) => {
        const s = c / 255;
        return s <= 0.03928 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4;
      });
      return 0.2126 * channels[0]! + 0.7152 * channels[1]! + 0.0722 * channels[2]!;
    };
    const effectiveBg = (el: Element): [number, number, number, number] => {
      let cur: Element | null = el;
      while (cur) {
        const bg = parseColor(getComputedStyle(cur).backgroundColor);
        if (bg[3] > 0.1) return bg;
        cur = cur.parentElement;
      }
      return parseColor(getComputedStyle(document.body).backgroundColor);
    };

    const rootScheme = getComputedStyle(document.documentElement).colorScheme;
    const bodyBgLum = relLum(parseColor(getComputedStyle(document.body).backgroundColor));
    const bodyTextLum = relLum(parseColor(getComputedStyle(document.body).color));
    const failures: string[] = [];

    if (exp.isLight) {
      if (rootScheme !== 'light') failures.push(`color-scheme expected light, got ${rootScheme}`);
      if (bodyBgLum <= bodyTextLum) failures.push(`light theme bgLum=${bodyBgLum.toFixed(2)} <= textLum=${bodyTextLum.toFixed(2)}`);
    } else if (bodyBgLum >= bodyTextLum) {
      failures.push(`dark theme bgLum=${bodyBgLum.toFixed(2)} >= textLum=${bodyTextLum.toFixed(2)}`);
    }

    for (const sel of sels) {
      for (const el of document.querySelectorAll<HTMLElement>(sel)) {
        if (!el.offsetParent && getComputedStyle(el).position !== 'fixed') continue;
        const text = (el.textContent ?? '').trim();
        if (!text) continue;
        const fg = parseColor(getComputedStyle(el).color);
        const bg = effectiveBg(el);
        const l1 = relLum(fg);
        const l2 = relLum(bg);
        const ratio = (Math.max(l1, l2) + 0.05) / (Math.min(l1, l2) + 0.05);
        if (ratio < ratioFloor) {
          failures.push(`${sel} (${el.tagName}#${el.id || el.className}) ratio=${ratio.toFixed(2)} < ${ratioFloor}`);
        }
      }
    }
    return failures;
  }, { exp: expected, sels: selectors, ratioFloor: minRatio });

  expect(report, `Theme ${theme} contrast/polarity failures: ${report.join(' | ')}`).toEqual([]);
}

async function installAllWebsiteMocks(
  page: Page,
  theme: WebsiteThemeId,
  flags: MockFeatureFlags = ALL_ENABLED_FLAGS,
): Promise<void> {
  const now = Date.parse('2026-12-18T12:00:00Z');

  await websiteAccountFixture(page, DEMO_LOGIN, DEMO_PASS);
  await page.route('**/portal/session', async (route) => {
    const method = route.request().method();
    if (method === 'GET') {
      return fulfillJson(route, { authenticated: true });
    }
    if (method === 'POST') {
      return fulfillJson(route, { authenticated: true });
    }
    return fulfillJson(route, { authenticated: false });
  });

  await page.route('**/portal/account/overview', (route) =>
    fulfillJson(route, {
      loginName: DEMO_LOGIN,
      accountOnline: false,
      balances: { wCoinC: 4500, wCoinP: 320, goblinPoints: 980 },
      vipLevel: flags.vipEnabled ? 1 : 0,
      vipEnabled: flags.vipEnabled,
      vipNameEn: 'Silver VIP',
      vipNameVi: 'VIP Bạc',
      storedItems: {
        truncated: false,
        inventory: {
          truncated: false,
          items: [
            { character: 'BladeHero', slot: 12, level: 13, name: 'Archangel Sword', nameVi: 'Kiếm Thiên Thần', serial: SAMPLE_SERIAL },
          ],
        },
        vault: { truncated: false, items: [] },
      },
      characters: [
        { name: 'BladeHero', className: 'Blade Master', classNameVi: 'Thiên Kiếm', level: 400, resets: 8, map: 0, online: true },
      ],
      history: [
        { id: 'tx-1', coinType: 'WCoinC', amount: 500, reason: 'Confirmed top-up reward', createdAt: '2026-12-18T09:00:00Z', pending: false },
      ],
      page: 0,
      hasMore: false,
    }));

  await page.route('**/portal/account/vip/state', (route) =>
    fulfillJson(route, flags.vipEnabled
      ? {
          enabled: true,
          active: {
            levelId: 1,
            nameEn: 'Silver VIP',
            nameVi: 'VIP Bạc',
            untilUtc: '2026-12-25T12:00:00Z',
            experiencePercent: 20,
            zenPercent: 15,
            dailyCoins: 20,
            dailyCoinType: 'GoblinPoints',
          },
          offers: [
            {
              levelId: 1,
              nameEn: 'Silver VIP',
              nameVi: 'VIP Bạc',
              days: 7,
              price: 150,
              coinType: 'WCoinC',
              offerToken: 'a'.repeat(64),
              experiencePercent: 20,
              zenPercent: 15,
              dailyCoins: 20,
              dailyCoinType: 'GoblinPoints',
            },
          ],
          pending: null,
          daily: { available: true, claimed: false },
        }
      : { enabled: false, active: null, offers: [], pending: null, daily: { available: false, claimed: false } }));

  await page.route('**/portal/escrow/account', (route) =>
    fulfillJson(route, {
      v: 1,
      enabled: true,
      reputation: { score: 100, completed: 4, cancelled: 0 },
      contracts: [
        {
          contractId: 'escrow-c1',
          mode: 'ItemForCoins',
          sellerCharacter: 'BladeHero',
          buyerCharacter: 'AllyBuyer',
          isSeller: true,
          status: 'Funded',
          priceCurrency: 'WCoinC',
          priceAmount: 500,
          feeAmount: 25,
          createdAtSydney: '18/12/2026 10:00',
          expiresAtSydney: '19/12/2026 10:00',
          frozenByAdmin: false,
        },
      ],
      owedDeliveries: [],
    }));

  await page.route('**/portal/safety/account', (route) =>
    fulfillJson(route, {
      result: 'ok',
      hasPin: true,
      itemLock: true,
      options: {
        vault: true,
        trade: true,
        store: true,
        valuable: true,
        valuableLevel: 9,
        maxTries: 5,
        lockoutMinutes: 15,
        pinChange: true,
        itemLock: true,
        waitHours: 24,
      },
      items: [
        { id: 'safe-1', name: 'Archangel Sword +13', character: 'BladeHero', place: 'inventory', locked: true, unlockAt: null },
      ],
      logins: [
        { at: '2026-12-18T10:00:00Z', address: '198.51.100.24', source: 'game', success: true },
      ],
      trades: [
        {
          at: '2026-12-18T11:15:00Z',
          kind: 'trade',
          character: 'BladeHero',
          partner: 'AllyBuyer',
          gave: ['Wing of Dragon +9'],
          got: [],
          zenGave: 0,
          zenGot: 1000000,
        },
      ],
    }));

  await page.route('**/portal/market/account', (route) =>
    fulfillJson(route, {
      v: 1,
      enabled: true,
      state: {
        enabled: true,
        listings: [
          {
            id: 'lst-1',
            sellerName: 'BladeHero',
            isMine: true,
            currency: 'WCoinC',
            price: 300,
            expiresAt: now + 86400000,
            item: { NameEn: 'Divine Staff', NameVi: 'Gậy Thần Thánh', Level: 11 },
          },
        ],
        deliveries: [],
        pendingZen: 250000,
      },
    }));

  await page.route('**/portal/jewel-bank/account', (route) =>
    fulfillJson(route, {
      v: 1,
      enabled: true,
      state: {
        enabled: true,
        allowWebsite: true,
        jewels: [
          { key: 'bless', nameEn: 'Jewel of Bless', nameVi: 'Ngọc Ước Nguyện', balance: 14, boundBalance: 0, enabled: true },
        ],
        pending: [],
      },
    }));

  await page.route('**/portal/gift-box/state', (route) =>
    fulfillJson(route, {
      accountKey: 'THEMEHERO',
      offset: 0,
      hasMore: false,
      letters: [
        {
          id: 'gift-1',
          title: 'Season Launch Gift',
          sentAtUtc: '2026-12-18T08:00:00Z',
          expiresAtUtc: '2026-12-25T08:00:00Z',
          collected: false,
          expired: false,
          pieces: 0,
          coins: 50,
          zen: 5000,
          coinType: 'WCoinC',
        },
      ],
      detail: {
        id: 'gift-1',
        title: 'Season Launch Gift',
        sentAtUtc: '2026-12-18T08:00:00Z',
        expiresAtUtc: '2026-12-25T08:00:00Z',
        collected: false,
        expired: false,
        pieces: 0,
        coins: 50,
        zen: 5000,
        coinType: 'WCoinC',
        message: 'Welcome reward for testing themes.',
        collectedBy: null,
        items: [],
      },
      characters: [{ id: 'char-1', name: 'BladeHero' }],
      status: null,
    }));

  await page.route('**/portal/account/missions/state', (route) =>
    fulfillJson(route, {
      status: 'ok',
      characterOnline: true,
      boardJson: JSON.stringify({
        v: 1,
        now,
        day: '2026-12-18',
        week: '2026-12-14',
        nextDaily: now + 36000000,
        nextWeekly: now + 86400000,
        missions: [
          {
            id: 'm1',
            period: 'daily',
            kind: 'KillMonster',
            titleEn: 'Defeat Field Monsters',
            titleVi: 'Tiêu diệt quái ngoài bãi',
            value: 5,
            target: 10,
            claimed: false,
            reward: { zen: 5000, coins: 10, coinType: 'GoblinPoints', items: [] },
          },
        ],
        streak: { days: 2, todayCounted: true, required: 3, bonusDay: 3, bonusClaimable: false, bonus: { zen: 10000, coins: 25, coinType: 'WCoinC', items: [] } },
        calendar: { enabled: true, month: '2026-12', claimedDays: 2, claimedToday: true, daysInMonth: 30, coinType: 'GoblinPoints', rewards: Array.from({ length: 30 }, () => 5) },
        earned: { today: 40, cap: 300, owed: 0 },
        online: { enabled: true, coinsToday: 20, cap: 300, minutesToday: 60, coinsPerHour: 10, coinType: 'GoblinPoints', autoPlayHalf: true },
        milestones: { enabled: true, coinType: 'GoblinPoints', levels: [{ level: 300, coins: 50 }], coinsPerReset: 10 },
        invite: { enabled: true, code: 'HERO2026', rewarded: false, requiredLevel: 150, inviterCoins: 30, invitedCoins: 20, coinType: 'WCoinC', invitedCount: 1, qualifiedCount: 1 },
      }),
    }));

  await page.route('**/portal/account/email/state', (route) =>
    fulfillJson(route, { enabled: true, email: 'hero@example.test' }));
  await page.route('**/portal/account/tracker/privacy', (route) =>
    fulfillJson(route, { optedOut: false }));
  await page.route('**/portal/topup-milestones/account', (route) =>
    fulfillJson(route, {
      enabled: flags.topupMilestonesEnabled,
      totalVnd: 100000,
      nextThresholdVnd: 200000,
      steps: flags.topupMilestonesEnabled
        ? [{ id: 'ms-1', thresholdVnd: 100000, titleEn: 'First Milestone', titleVi: 'Mốc đầu tiên', coinType: 'WCoinC', coins: 100, zen: 0, items: [], reached: true, claimed: false, claimable: true }]
        : [],
    }));
  await page.route('**/portal/resets/account', (route) =>
    fulfillJson(route, { enabled: true, characters: [{ name: 'BladeHero', className: 'Blade Master', level: 400, resets: 8, relifes: 1, today: 1, month: 8, freePoints: 120, zen: 5000000, vip: true }] }));
  await page.route('**/portal/gift-codes/characters', (route) =>
    fulfillJson(route, { enabled: true, characters: [{ name: 'BladeHero', level: 400, resets: 8 }] }));

  await page.route('**/website/settings', (route) =>
    fulfillJson(route, { theme, googleClientId: '', hostTimeZoneId: 'Australia/Sydney', connectServerPort: 44406, requireWebsiteLogin: false }));
  await page.route('**/game-name.json', (route) =>
    fulfillJson(route, {
      name: 'Crimson Legend QA',
      links: { discord: 'https://discord.example.test/hnmo', zalo: 'https://zalo.example.test/hnmo' },
    }));
  await page.route('**/data/seasons.json', (route) =>
    fulfillJson(route, {
      connect: flags.marketMultiSeason ? { s6: 44406, s9: 44407, classic: 44408, arena: 44409 } : { s6: 44406 },
      seasons: flags.marketMultiSeason ? ['s6', 's9', 'classic', 'arena'] : ['s6'],
    }));
  await page.route(/\/website\/data(?:\/(?:s6|s9|arena|classic))?(?:\?.*)?$/, (route) => fulfillJson(route, buildWebsiteDataSnapshot()));
  await page.route('**/website/tracker/status', (route) => fulfillJson(route, { enabled: flags.trackerEnabled }));
  await page.route('**/website/details', (route) =>
    fulfillJson(route, {
      updatedAt: '2026-12-18T10:00:00Z',
      characters: [{ rank: 1, name: 'BladeHero', className: 'Blade Master', level: 400, masterLevel: 55, resets: 8 }],
      eventRankings: [{ type: 'BloodCastle', entries: [{ rank: 1, name: 'BladeHero', className: 'Blade Master', score: 1250, games: 6 }] }],
      bannedCharacters: ['RuleBreaker'],
      upcoming: [{ serverId: 0, events: [{ name: 'Blood Castle', nameVi: 'Huyết Lâu', startsAt: '2030-01-01T13:00:00Z' }] }],
      drops: [{ name: 'Jewel of Bless||vi=Ngọc Ước Nguyện', chancePercent: 0.75, minimumMonsterLevel: 20, maximumMonsterLevel: 120, monster: 'Bull Fighter||vi=Quái Bò', itemCount: 1 }],
    }));
  await page.route('**/website/server-guide', (route) => fulfillJson(route, buildServerGuidePayload()));
  await page.route('**/website/news', (route) =>
    fulfillJson(route, {
      enabled: true,
      allowWebsite: true,
      posts: [
        {
          id: 'post-1',
          titleEn: 'Winter Season Update',
          titleVi: 'Cập nhật Mùa Đông',
          bodyEn: 'All realms active with scheduled events.',
          bodyVi: 'Các máy chủ hoạt động với đầy đủ sự kiện.',
          publishAtUtc: now - 3600000,
          publishSydney: '18/12/2026 22:00',
          pinned: true,
          author: 'Admin',
        },
      ],
    }));
  await page.route('**/website/missions', (route) =>
    fulfillJson(route, {
      nextDaily: now + 36000000,
      earnedDailyCap: 300,
      streak: { bonusDay: 7, bonus: { zen: 50000, coins: 30, coinType: 'WCoinC', items: [] } },
      missions: [
        { id: 'dm-1', period: 'daily', kind: 'KillMonster', titleEn: 'Hunt 50 Monsters', titleVi: 'Săn 50 Quái Vật', target: 50, reward: { zen: 10000, coins: 15, coinType: 'GoblinPoints', items: [] } },
        { id: 'wm-1', period: 'weekly', kind: 'EventWin', titleEn: 'Clear Blood Castle', titleVi: 'Hoàn thành Huyết Lâu', target: 3, reward: { zen: 100000, coins: 40, coinType: 'WCoinC', items: [] } },
      ],
    }));
  await page.route('**/website/onboarding', (route) =>
    fulfillJson(route, {
      enabled: true,
      guideEnabled: true,
      newCharacterMaxLevel: 50,
      kit: {
        perAccount: false,
        zen: 15000,
        coins: 20,
        coinType: 'GoblinPoints',
        points: 100,
        buffMinutes: 30,
        buffName: 'Elf Helper||vi=Tiên Nữ Hỗ Trợ',
        items: [{ group: 0, number: 0, level: 3, count: 1, durability: 25, skill: true, luck: true, optionLevel: 1, excellent: 0, classNumber: 4, className: 'Blade Knight||vi=Chiến Binh', name: 'Kris||vi=Dao Găm Kris' }],
      },
      steps: [
        { id: 's1', kind: 'Kill', titleEn: 'First Hunt', titleVi: 'Chuyến săn đầu', hintEn: 'Defeat 5 spiders.', hintVi: 'Hạ 5 nhện.', target: 5, optional: false, reward: { zen: 5000, coins: 5, coinType: 'GoblinPoints', items: [] } },
      ],
      final: { zen: 25000, coins: 20, coinType: 'WCoinC', items: [] },
    }));
  await page.route('**/website/world-bosses', (route) =>
    fulfillJson(route, {
      off: false,
      now,
      bosses: [
        {
          id: 'kundun',
          nameEn: 'Kundun Lord',
          nameVi: 'Chúa Tể Kundun',
          map: 0,
          mapName: 'Kalima 7',
          nextSpawn: now + 7200000,
          alive: null,
          schedule: 'every',
          everyHours: 6,
          times: '02:00',
          days: [],
          rewards: {
            participationMinimumPercent: 2,
            top1: { zen: 5000000, coins: 100, coinType: 'WCoinC', items: [] },
            top2: { zen: 0, coins: 0, coinType: 'WCoinC', items: [] },
            top3: { zen: 0, coins: 0, coinType: 'WCoinC', items: [] },
            top10: { zen: 0, coins: 0, coinType: 'WCoinC', items: [] },
            participation: { zen: 0, coins: 20, coinType: 'GoblinPoints', items: [] },
            lastHit: { zen: 0, coins: 30, coinType: 'GoblinPoints', items: [] },
          },
          lastKill: null,
        },
      ],
      announcements: [{ at: now - 1800000, textEn: 'Kundun defeated!', textVi: 'Đã hạ gục Kundun!' }],
      week: { ends: now + 86400000, rankings: { damage: [{ name: 'BossSlayer', points: 450 }] } },
      lastWeek: { winners: { damage: [{ name: 'BossSlayer', points: 420, coins: 50, coinType: 'GoblinPoints' }] } },
      prizes: { damage: { enabled: true, coinType: 'GoblinPoints', ranks: [{ rank: 1, coins: 50 }] } },
      castleSiege: { enabled: true, coinsPerMember: 100 },
    }));
  await page.route('**/website/guilds', (route) =>
    fulfillJson(route, {
      enabled: true,
      now,
      weekEnds: now + 172800000,
      dailyCap: 500,
      buffsEnabled: true,
      ladderOn: true,
      ladder: [{ rank: 1, name: 'Phoenix', xp: 9400, level: 5, members: 18 }],
      lastWeek: { week: '2026-W50', lines: [{ rank: 1, name: 'Phoenix', xp: 8100, coins: 200, coinType: 'WCoinC', paid: 18 }] },
      guilds: [{ name: 'Phoenix', level: 5, xp: 9400, members: 18 }],
      sieges: [{ at: now - 86400000, name: 'Phoenix' }],
      levels: [{ level: 5, xp: 5000, exp: 10, zen: 10, defense: 15 }],
      sources: [{ source: 'MonsterKill', xp: 5 }],
    }));
  await page.route('**/website/community', (route) =>
    fulfillJson(route, {
      enabled: true,
      now,
      discord: { on: true, coins: 50, coinType: 'WCoinC' },
      zalo: { on: true, coins: 50, coinType: 'GoblinPoints' },
      events: [{ id: 'ce-1', titleEn: 'Screenshot Contest', titleVi: 'Cuộc thi Ảnh Đẹp', descriptionEn: 'Share boss drops.', descriptionVi: 'Chia sẻ chiến lợi phẩm.', start: now - 3600000, end: now + 86400000, phase: 'Open', hasCode: false, winners: [], reward: { zen: 0, coins: 100, coinType: 'WCoinC', items: [] } }],
      highlights: [{ at: now - 300000, kind: 'Drop', textEn: 'BladeHero found Jewel of Bless', textVi: 'BladeHero nhặt Ngọc Ước Nguyện' }],
    }));
  await page.route('**/website/top-races', (route) =>
    fulfillJson(route, {
      enabled: true,
      now,
      races: [
        {
          race: {
            id: 'race-1',
            titleEn: 'December Reset Sprint',
            titleVi: 'Đua Top Reset Tháng 12',
            kind: 'ResetsGained',
            event: 'Any',
            period: 'Monthly',
            scope: 'AllClasses',
            cls: -1,
            minimum: 1,
            prizes: [{ from: 1, to: 1, zen: 1000000, coins: 500, coinType: 'WCoinC', items: [] }],
          },
          start: now - 86400000,
          end: now + 86400000,
          tables: [{ cls: -1, lines: [{ rank: 1, name: 'SprintLeader', value: 19, cls: 4 }] }],
        },
      ],
      upcoming: [],
      history: [],
    }));
  await page.route('**/website/gift-codes', (route) =>
    fulfillJson(route, {
      enabled: true,
      website: true,
      codes: [
        {
          code: 'WELCOME2026',
          note: 'Starter bundle',
          reward: { zen: 50000, coins: 100, coinType: 'WCoinC', items: [] },
          usesLeft: 42,
          rules: { limit: 'OncePerAccount', minLevel: 1, maxLevel: 400, minResets: 0, maxResets: 0, classes: [] },
        },
      ],
    }));
  await page.route('**/website/resets', (route) =>
    fulfillJson(route, {
      enabled: true,
      month: '2026-12',
      previousMonth: '2026-11',
      monthly: [{ rank: 1, name: 'ResetAce', cls: 4, value: 14, resets: 14, relifes: 1 }],
      previous: [{ rank: 1, name: 'ResetAce', cls: 4, value: 10, resets: 10, relifes: 0 }],
      relifes: [{ rank: 1, name: 'ResetAce', cls: 4, value: 1, resets: 14, relifes: 1 }],
      rules: {
        tiers: [{ from: 0, to: 9, level: 350, zen: 500000, zenTimesReset: false, coins: 0, coinType: 'WCoinC', points: 400, mode: 'Keep', dailyLimit: 5 }],
      },
    }));
  await page.route('**/website/topup-milestones', (route) =>
    fulfillJson(route, {
      enabled: flags.topupMilestonesEnabled,
      steps: flags.topupMilestonesEnabled
        ? [{ id: 'ms-1', thresholdVnd: 100000, titleEn: 'First Milestone', titleVi: 'Mốc Đầu Tiên', coinType: 'WCoinC', coins: 100, zen: 0, items: [] }]
        : [],
    }));
  await page.route('**/website/timetable', (route) =>
    fulfillJson(route, {
      off: false,
      timeZone: 'Australia/Sydney',
      entries: [
        { category: 'event', nameEn: 'Blood Castle', nameVi: 'Huyết Lâu', nextStart: now + 3600000, active: false, mapsEn: 'Devias', mapsVi: 'Devias', dropsEn: 'Jewel of Chaos', dropsVi: 'Ngọc Hỗn Nguyên', schedule: '01:00, 13:00' },
      ],
      findGmWinners: [{ name: 'TrackerGM', map: 'Noria' }],
    }));
  await page.route('**/portal/lucky-number/account', (route) =>
    fulfillJson(route, flags.luckyNumberEnabled
      ? {
          enabled: true,
          allowWebsite: true,
          roundKey: '2026-12-18',
          minNumber: 0,
          maxNumber: 99,
          entryCostZen: 50000,
          maxPicksPerDay: 2,
          myPicks: [],
          event: null,
        }
      : { enabled: false, allowWebsite: false, roundKey: '', minNumber: 0, maxNumber: 99, entryCostZen: 0, maxPicksPerDay: 0, myPicks: [], event: null }));
  await page.route('**/website/lucky-number', (route) =>
    fulfillJson(route, flags.luckyNumberEnabled
      ? {
          enabled: true,
          roundKey: '2026-12-18',
          nextDrawAt: now + 18000000,
          timeZone: 'Australia/Sydney',
          minNumber: 0,
          maxNumber: 99,
          odds: { exactPercent: 1, lastDigitPercent: 10 },
          prizes: {
            exact: { coins: 500, coinType: 'WCoinC', jewelCount: 2, jewelName: 'Jewel of Bless' },
            lastDigit: { enabled: true, coins: 50, coinType: 'GoblinPoints', jewelCount: 0, jewelName: '' },
          },
          recentDraws: [{ dateKey: '2026-12-17', winningNumber: 42, winners: [{ name: 'LuckyWinner', number: 42, tier: 'Exact' }] }],
        }
      : { enabled: false, roundKey: '', nextDrawAt: 0, timeZone: 'Australia/Sydney', minNumber: 0, maxNumber: 99, odds: { exactPercent: 1, lastDigitPercent: 10 }, prizes: { exact: { coins: 0, coinType: 'WCoinC', jewelCount: 0, jewelName: '' }, lastDigit: { enabled: false, coins: 0, coinType: 'GoblinPoints', jewelCount: 0, jewelName: '' } }, recentDraws: [] }));
  await page.route('**/website/marriage', (route) =>
    fulfillJson(route, {
      enabled: true,
      rules: { minLevel: 150, partyExpBonusPercent: 10, partyDefenseBonus: 15, ceremonyZenCost: 1000000 },
      couples: [{ partnerA: 'RomeoMu', partnerB: 'JulietElf', title: 'Eternal Oath', marriedAt: now - 864000000, days: 10 }],
    }));
  await page.route('**/website/market', (route) =>
    fulfillJson(route, {
      enabled: true,
      rules: { accessFee: 1000, buyerAccessFee: 200, accessCoin: 'WCoinC', feePercent: 5 },
      listings: [{ id: 'mkt-s6', sellerName: 'MerchantS6', currency: 'WCoinC', price: 250, expiresAt: now + 86400000, item: { NameEn: 'Divine Staff S6', NameVi: 'Gậy Thần Thánh S6', Level: 11 } }],
    }));
  await page.route('**/website/market/s9', (route) =>
    fulfillJson(route, {
      enabled: true,
      rules: { accessFee: 1000, buyerAccessFee: 200, accessCoin: 'WCoinC', feePercent: 5 },
      listings: [{ id: 'mkt-s9', sellerName: 'MerchantS9', currency: 'WCoinC', price: 390, expiresAt: now + 86400000, item: { NameEn: 'Bloodangel Sword S9', NameVi: 'Kiếm Thiên Thần S9', Level: 13 } }],
    }));
  await page.route('**/website/arena', (route) =>
    fulfillJson(route, flags.arenaEnabled
      ? {
          enabled: true,
          week: '2026-W51',
          thisWeek: [{ name: 'DuelKing', className: 'Blade Master', rating: 1480, wins: 22, losses: 3, weekWins: 8, weekLosses: 1 }],
          allTime: [{ name: 'DuelKing', className: 'Blade Master', rating: 1480, wins: 22, losses: 3, weekWins: 8, weekLosses: 1 }],
          guildChampion: 'Phoenix',
          guildWeek: [{ name: 'Phoenix', wins: 6, losses: 0 }],
        }
      : { enabled: false }));
  await page.route('**/website/jewel-bank', (route) =>
    fulfillJson(route, {
      v: 1,
      enabled: true,
      jewels: [{ key: 'bless', nameEn: 'Jewel of Bless', nameVi: 'Ngọc Ước Nguyện', enabled: true, maxCapacity: 9999 }],
    }));
  await page.route('**/website/catchup', (route) =>
    fulfillJson(route, {
      enabled: true,
      nextDayAt: now + 36000000,
      levelCap: { enabled: true, todayCap: 320, hardMax: 400, triggered: true, firstPlayer: 'BladeHero', perDay: 20, initialCap: 200 },
      resetCap: { enabled: true, todayDailyLimit: 5 },
    }));
  await page.route('**/website/season-plan', (route) =>
    fulfillJson(route, {
      v: 1,
      enabled: true,
      stages: [
        {
          id: 'stage-1',
          nameEn: 'Opening Cap +9',
          nameVi: 'Giai đoạn Mở +9',
          descriptionEn: 'Early server gear ceiling unlocked.',
          descriptionVi: 'Mở giới hạn trang bị đầu mùa.',
          unlocked: true,
          unlockAt: now - 86400000,
          requiredBossId: '',
          requiredBossKills: 0,
          currentBossKills: 0,
          requiredPlayerLevel: 0,
          requiredPlayersCount: 0,
          currentPlayers: 0,
        },
      ],
    }));
  await page.route('**/website/leftovers', (route) =>
    fulfillJson(route, {
      enabled: true,
      exchangeNpcNumber: 548,
      effectiveMaxBoxLevel: 5,
      recipes: [{ id: 'rec-1', nameEn: 'Box Upgrade +2', nameVi: 'Nâng cấp Hộp +2', enabled: true, successRatePercent: 85, zenCost: 100000, inputs: [{ nameEn: 'Box +1', nameVi: 'Hộp +1', count: 3 }] }],
      offers: [{ id: 'off-1', nameEn: 'Surplus Trade', nameVi: 'Đổi vật phẩm dư', enabled: true, inputCount: 5, rewardCoins: 20, rewardZen: 50000, rewardItemCount: 0 }],
    }));
  await page.route('**/website/mounts', (route) =>
    fulfillJson(route, {
      enabled: true,
      goldenDropChancePercent: 75,
      shardsPerGoldenBoss: 3,
      totalCollectors: 12,
      tiers: [{ id: 'horn', nameEn: 'Golden Fenrir', nameVi: 'Sói Hoàng Kim', shardsRequired: 10, previousTierId: '', previousMountsRequired: 0, zenCost: 1000000, pveDefenseBonus: 25, bonusExpPercent: 10, bonusZenPercent: 15, collectorsCount: 12 }],
    }));
  await page.route('**/website/party-spots', (route) =>
    fulfillJson(route, {
      enabled: true,
      huntingSpots: ['Lost Tower 7', 'Atlans 3'],
      ads: [{ leaderName: 'PartyBoss', mapName: 'Atlans', spotName: 'Valkyrie Corner', hasPassword: false, memberCount: 3, maxSize: 5 }],
    }));
  await page.route('**/website/content', (route) =>
    fulfillJson(route, {
      roadmap: { en: 'Quarter 1 seasonal milestones.', vi: 'Cột mốc mùa giải Quý 1.' },
      about: { en: 'Official seasonal realm.', vi: 'Máy chủ mùa giải chính thức.' },
      terms: { en: 'Standard fair-play terms.', vi: 'Điều khoản chơi công bằng.' },
      privacy: { en: 'Credentials protected.', vi: 'Bảo vệ thông tin tài khoản.' },
    }));
  await page.route('**/topup/info', (route) =>
    fulfillJson(route, {
      enabled: true,
      accountName: '',
      banks: [{ code: 'VCB', name: 'Vietcombank', bin: '970436', account: '1234567890', holder: 'HNMO HOST' }],
      vndPerCoin: 1000,
      minimumVnd: 10000,
      coinType: 'WCoinC',
      prefix: 'HNMO',
    }));
  await page.route('**/website/test-topup', (route) => fulfillJson(route, { enabled: false }));
  await page.route('**/website/event-alerts', (route) =>
    fulfillJson(route, { off: true, categories: [], leadTimeMinutes: 5, vapidPublicKey: '' }));
  await page.route('**/website/build-calculator', (route) => {
    if (route.request().method() === 'POST') {
      return fulfillJson(route, {
        className: 'Blade Knight',
        classNameVi: 'Hiệp Sĩ',
        totalStrength: 500,
        totalAgility: 300,
        totalVitality: 150,
        totalEnergy: 100,
        totalLeadership: 0,
        minPhysDmg: 310,
        maxPhysDmg: 465,
        minWizDmg: 0,
        maxWizDmg: 0,
        minCurseDmg: 0,
        maxCurseDmg: 0,
        defenseBase: 140,
        defensePvm: 240,
        defensePvp: 215,
        defenseRatePvm: 190,
        defenseRatePvp: 160,
        attackRatePvm: 820,
        attackRatePvp: 610,
        attackSpeed: 48,
        magicSpeed: 20,
        maximumHealth: 1850,
        maximumMana: 420,
        maximumShield: 980,
        maximumAbility: 260,
        criticalDamageChancePct: 12,
        excellentDamageChancePct: 8,
      });
    }
    return fulfillJson(route, {
      v: 1,
      classes: [{ number: 4, nameEn: 'Blade Knight', nameVi: 'Hiệp Sĩ', canCreate: true, isMaster: false, defaults: { str: 28, agi: 20, vit: 25, ene: 10, cmd: 0 } }],
      items: [{ group: 0, number: 0, nameEn: 'Kris', nameVi: 'Dao Găm Kris', maxLevel: 15, hasSkill: false, slots: [0], slotGroupName: 'Right Hand', classes: [] }],
    });
  });
  await page.route('**/website/combat-guide**', (route) =>
    fulfillJson(route, flags.combatGuideEnabled
      ? {
          enabled: true,
          hit: {
            multiplier: 0.72,
            emptyShare: 0.5,
            duelFactor: 0.6,
            penalties: [{ levelGap: 20, penalty: 0.05 }],
            example: { attackRate: 600, defenseRate: 400, attackerLevel: 250, defenderLevel: 250, chance: 0.43 },
          },
          servers: [
            {
              id: 0,
              name: 'Season 6.3',
              loot: { splitExpByDamage: true, dropToTopDamageDealer: true, example: { firstDamage: 700, finishingDamage: 300, firstShare: 0.7, finishingShare: 0.3 } },
              limits: { damageCap: 65000, pvpReduction: 15, siegeMapReduction: 20 },
              bosses: [
                {
                  name: { en: 'Kundun', vi: 'Kundun' },
                  partyRank: true,
                  topAlsoGetParticipation: true,
                  participationMinimumPercent: 2,
                  participationMinimumDamage: 0,
                  hasParticipation: true,
                  hasLastHit: true,
                  topRanks: [1, 2, 3],
                },
              ],
              moreBosses: false,
            },
          ],
        }
      : { enabled: false }));
  await page.route('**/website/class-guide**', (route) =>
    fulfillJson(route, {
      enabled: true,
      serverId: 0,
      servers: [{ id: 0, name: 'Season 6.3' }],
      classes: [{ id: 4, name: { en: 'Dark Knight', vi: 'Chiến Binh' }, canGetCreated: true, isMasterClass: false }],
      details: {
        id: 4,
        home: { en: 'Lorencia', vi: 'Lorencia' },
        nextClass: null,
        stats: [{ attribute: 'Base Strength', value: 28, increasableByPlayer: true }],
        constants: [{ attribute: 'Maximum Health', value: 110, aggregate: 'AddRaw' }],
        formulas: [{ target: 'Maximum Health', input: 'Total Vitality', operand: null, coefficient: 3, operation: 'Multiply', aggregate: 'AddFinal' }],
        skills: [],
        truncated: false,
      },
    }));
  await page.route('**/website/event-guide**', (route) =>
    fulfillJson(route, {
      enabled: true,
      serverId: 0,
      servers: [{ id: 0, name: 'Season 6.3' }],
      guide: {
        events: [
          {
            id: 'bc-guide',
            category: 'event',
            name: { en: 'Blood Castle', vi: 'Huyết Lâu' },
            nextStartUtc: '2026-12-19T01:30:00Z',
            endsAtUtc: null,
            isActive: false,
            invasion: null,
            boss: null,
            winner: null,
            tiers: [],
          },
        ],
        eventsTruncated: false,
        quests: [],
        questsTruncated: false,
      },
    }));
  await page.route('**/website/item-guide**', (route) =>
    fulfillJson(route, {
      enabled: true,
      serverId: 0,
      servers: [{ id: 0, name: 'Season 6.3' }],
      guide: {
        groups: [0],
        group: 0,
        itemPage: 1,
        itemPages: 1,
        items: [{ number: 0, name: { en: 'Kris', vi: 'Dao Găm Kris' } }],
        item: {
          number: 0,
          name: { en: 'Kris', vi: 'Dao Găm Kris' },
          slot: { en: 'Right Hand', vi: 'Tay phải' },
          maximumItemLevel: 15,
          dropsFromMonsters: true,
          minimumMonsterLevel: 1,
          maximumDropLevel: 25,
          classes: [{ en: 'Dark Knight', vi: 'Chiến Binh' }],
          requirements: [{ attribute: 'Total Strength', value: 40, minimumItemLevel: 0 }],
          sources: [],
          sourcesTruncated: false,
          worldPools: [],
          foundInBoxes: [],
          contents: [],
        },
        mixes: [],
        mixPage: 1,
        mixPages: 1,
        mix: null,
      },
    }));
  await page.route('**/website/monster-guide**', (route) =>
    fulfillJson(route, { enabled: true, guide: { page: 1, pages: 1, monsters: [], monster: null } }));
  await page.route('**/website/map-guide**', (route) =>
    fulfillJson(route, { enabled: true, guide: { page: 1, pages: 1, maps: [], map: null } }));
  await page.route('**/website/public/item-trail**', (route) =>
    fulfillJson(route, flags.trackerEnabled
      ? { enabled: true, maskedNames: false, items: [] }
      : { enabled: false }));
  await page.route('**/website/tracker/item**', (route) =>
    fulfillJson(route, flags.trackerEnabled
      ? {
          enabled: true,
          retentionDays: 30,
          events: [
            {
              kind: 'upgrade',
              time: '2026-12-18T08:00:00+11:00',
              character: null,
              partner: null,
              before: { group: 3, number: 14, level: 8, quantity: 1, sockets: 0, durability: 10, hasSkill: false },
              after: { group: 3, number: 14, level: 9, quantity: 1, sockets: 0, durability: 10, hasSkill: false },
            },
          ],
        }
      : { enabled: false }));
  await page.route('**/website/tracker/jewels', (route) =>
    fulfillJson(route, flags.trackerEnabled
      ? {
          enabled: true,
          available: true,
          dateSydney: '2026-12-18',
          capturedAt: '2026-12-18T08:00:00+11:00',
          inventoryAndVaultPieces: 25,
          bankPieces: 11,
          logWindowCapped: false,
          showHunters: true,
          hunterWindowAvailable: true,
          hunters: [{ character: 'JewelHunter', pieces: 20 }],
        }
      : { enabled: false }));
  await page.route('**/website/tracker/pvp', (route) =>
    fulfillJson(route, flags.trackerEnabled
      ? {
          enabled: true,
          retentionDays: 30,
          groups: [
            { mode: 'field', events: [{ time: '2026-12-18T08:00:00+11:00', winner: 'FieldChamp', defeated: null, serverId: 0, mapNumber: 7 }] },
            { mode: 'duel', events: [{ time: '2026-12-18T08:05:00+11:00', winner: 'DuelWinner', defeated: 'DuelLoser', serverId: 0, mapNumber: 8 }] },
            { mode: 'arena', events: [] },
            { mode: 'siege', events: [] },
          ],
        }
      : { enabled: false }));
}

async function openAccountSection(page: Page, sectionId: string, viewportWidth: number): Promise<void> {
  if (viewportWidth <= 600) {
    if (sectionId === 'overview' || sectionId === 'items' || sectionId === 'coins') {
      await page.locator(`#accountMobileNav [data-mobile-section="${sectionId}"]`).click();
    } else {
      await page.locator('#accountMoreButton').click();
      await page.locator(`#accountMoreSections [data-account-section="${sectionId}"]`).click();
    }
  } else {
    await page.locator(`#accountNav [data-account-section="${sectionId}"]`).click();
  }
  await expect(page.locator(`#account-${sectionId}`)).toBeVisible();
}

test.describe('Website all 6 themes & data-point bindings sweep', () => {
  for (const theme of WEBSITE_THEME_LIST) {
    for (const vp of VIEWPORTS) {
      test(`${theme} theme (${vp.name} ${vp.width}px) binds all public, account, topup, calculator, guide & tracker data in EN/VI`, async ({ page }, testInfo) => {
        const baseOrigin = new URL(testInfo.project.use.baseURL ?? 'http://127.0.0.1:8081').origin;
        const errors = await attachErrorTraps(page, baseOrigin);
        await page.setViewportSize({ width: vp.width, height: vp.height });
        await page.addInitScript(() => {
          localStorage.setItem('hnmo.language', 'en');
          localStorage.setItem('website-language', 'en');
        });
        await installAllWebsiteMocks(page, theme, ALL_ENABLED_FLAGS);

        // 1. home.html: theme structure, all data-point sections, S9 market toggle, contrast & EN->VI switch.
        await page.goto('/home.html');
        await expect(page.locator('body')).toHaveAttribute('data-website-layout', theme);
        await expect(page.locator('.brand [data-game-name]')).toHaveText('Crimson Legend QA');
        await expect(page.locator('#worlds-group')).toContainText('18/250');
        await expect(page.locator('#stats')).toContainText('18 / 250');
        await expect(page.locator('#news-list')).toContainText('Winter Season Update');
        await expect(page.locator('#newplayers-kit')).toContainText('Kris');
        await expect(page.locator('#missions-daily')).toContainText('Hunt 50 Monsters');
        await expect(page.locator('#server-guide')).toContainText('Seal of Ascension');
        await expect(page.locator('#server-guide')).toContainText('150');
        await expect(page.locator('#server-guide')).toContainText('Archangel Sword');
        await expect(page.locator('#ranking')).toContainText('BladeHero');
        await expect(page.locator('#event-table')).toContainText('1250');
        await expect(page.locator('#guilds-ladder')).toContainText('Phoenix');
        await expect(page.locator('#resets-monthly')).toContainText('ResetAce');
        await expect(page.locator('#races-running')).toContainText('December Reset Sprint');
        await expect(page.locator('#gift-codes')).toContainText('WELCOME2026');
        await expect(page.locator('#social-events')).toContainText('Screenshot Contest');
        await expect(page.locator('#marriage-couples')).toContainText('RomeoMu');
        await expect(page.locator('#jb-table')).toContainText('Jewel of Bless');
        await expect(page.locator('#catchup-cards')).toContainText('320');
        await expect(page.locator('#sp-timeline')).toContainText('Opening Cap +9');
        await expect(page.locator('#leftovers-recipes')).toContainText('Box Upgrade +2');
        await expect(page.locator('#mounts-table')).toContainText('Golden Fenrir');
        await expect(page.locator('#party-spots-table')).toContainText('PartyBoss');
        await expect(page.locator('#bosses-list')).toContainText('Kundun Lord');
        await expect(page.locator('#arena-week-table')).toContainText('DuelKing');
        await expect(page.locator('#arena-guild-table')).toContainText('Phoenix');
        await expect(page.locator('#timetable-table')).toContainText('Blood Castle');
        await expect(page.locator('#market-table')).toContainText('MerchantS6');
        await expect(page.locator('#lucky-draws')).toContainText('LuckyWinner');
        await expect(page.locator('#home-item-history')).toBeVisible();
        await expect(page.locator('#topup-milestones-section')).toBeVisible();
        await expect(page.locator('#market-seasons button[data-season="s9"]')).toBeVisible();
        await page.locator('#market-seasons button[data-season="s9"]').click();
        await expect(page.locator('#market-table')).toContainText('MerchantS9');
        await assertThemePolarityAndContrast(page, theme, ['.primary', '.secondary', 'nav a', '.stats strong'], 3.5);
        await assertHiddenElementsStayHidden(page);
        await assertNoLeakTokens(page, 'main');
        expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);

        // Live VI toggle on home.html
        await page.locator('#vi').click();
        await expect(page.locator('#vi')).toHaveAttribute('aria-pressed', 'true');
        await expect(page.locator('#server-guide')).toContainText('Ấn Thăng Hoa');
        await expect(page.locator('#classes')).toContainText('Phù Thủy');
        await expect(page.locator('#drop-table')).toContainText('Ngọc Ước Nguyện');
        await assertNoLeakTokens(page, 'main');
        await page.locator('#en').click();

        // 2. account.html: profile, VIP, escrow, safety (logins/trades/items), txHistory (market + jewels), coins, EN/VI
        await page.goto('/account.html');
        await expect(page.locator('#accountDashboard')).toBeVisible();
        await expect(page.locator('#account-overview')).toContainText('BladeHero');
        await expect(page.locator('#account-overview')).toContainText('4500');
        await openAccountSection(page, 'vip', vp.width);
        await expect(page.locator('#accountVip')).toContainText('Silver VIP');
        await openAccountSection(page, 'escrow', vp.width);
        await expect(page.locator('#account-escrow')).toContainText('AllyBuyer');
        await expect(page.locator('#account-escrow')).toContainText('500');
        await openAccountSection(page, 'security', vp.width);
        await expect(page.locator('#safetyItems')).toContainText('Archangel Sword +13');
        await expect(page.locator('#safetyLogins')).toContainText('198.51.100.24');
        await expect(page.locator('#safetyTrades')).toContainText('AllyBuyer');
        await openAccountSection(page, 'history', vp.width);
        await expect(page.locator('#accountTransactionHistory')).toContainText('Divine Staff');
        await page.locator('[data-history-tab="jewels"]').click();
        await expect(page.locator('#accountTransactionHistory')).toContainText('Jewel of Bless');
        await openAccountSection(page, 'rewards', vp.width);
        await expect(page.locator('#account-rewards')).toContainText('Season Launch Gift');
        await expect(page.locator('#account-rewards')).toContainText('Defeat Field Monsters');
        await openAccountSection(page, 'coins', vp.width);
        await expect(page.locator('#account-coins')).toContainText('First Milestone');
        await assertThemePolarityAndContrast(
          page,
          theme,
          ['#accountNav button', '#accountMobileNav button', '#playNowButton', '.coin', '.reset-card', '.safety-box', '.account-balances dd'],
          3.0,
        );
        await assertHiddenElementsStayHidden(page);
        await assertNoLeakTokens(page, 'main');
        expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);

        // Live VI toggle on account.html
        await page.locator('header [data-account-language="vi"]').click();
        await expect(page.locator('#accountTransactionHistory')).toContainText('Ngọc Ước Nguyện');
        await page.locator('header [data-account-language="en"]').click();

        // 3. topup.html
        await page.goto('/topup.html');
        await expect(page.locator('#topup')).toBeVisible();
        await page.locator('#account').fill(DEMO_LOGIN);
        await page.locator('#presets button[data-amount="50000"]').click();
        await expect(page.locator('#coins')).toHaveText('50');
        await expect(page.locator('#qr')).toHaveAttribute('src', /^data:image\/svg/);
        await expect(page.locator('#milestonesList')).toContainText('First Milestone');
        await assertThemePolarityAndContrast(page, theme, ['#presets button', '#banks button', '.primary', '#coins'], 3.0);
        await assertHiddenElementsStayHidden(page);
        await assertNoLeakTokens(page, 'main');
        await page.locator('.lang button[data-lang="vi"]').click();
        await expect(page.locator('[data-t="youGet"]')).toHaveText('Bạn nhận được');
        expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);

        // 4. calculator.html
        await page.goto('/calculator.html');
        await expect(page.locator('#calc-class')).toContainText('Blade Knight');
        await page.locator('#calc-run').click();
        await expect(page.locator('#calc-stats-grid')).toContainText('310 ~ 465');
        await expect(page.locator('#calc-stats-grid')).toContainText('240 / 215');
        await assertThemePolarityAndContrast(page, theme, ['#calc-run', '#calc-share', '.stat-val'], 3.0);
        await assertHiddenElementsStayHidden(page);
        await assertNoLeakTokens(page, 'main');
        await page.locator('#calc-lang-vi').click();
        await expect(page.locator('#calc-h-out')).toHaveText('Chỉ số tính bởi server');
        expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);

        // 5. guide.html
        await page.goto('/guide.html');
        await expect(page.locator('#combat-guide')).toBeVisible();
        await expect(page.locator('#combat-guide')).toContainText('Kundun');
        await expect(page.locator('#classGuide')).toContainText('Dark Knight');
        await expect(page.locator('#eventGuide')).toContainText('Blood Castle');
        await expect(page.locator('#itemGuide')).toContainText('Kris');
        await assertThemePolarityAndContrast(page, theme, ['h1', 'h2', 'kbd', '.tag.soon', 'nav a'], 3.0);
        await assertHiddenElementsStayHidden(page);
        await assertNoLeakTokens(page, 'main');
        await page.locator('[data-site-language="vi"]').click();
        await expect(page.locator('#combat-guide')).toContainText('Quy tắc PvP và chiến lợi phẩm');
        expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);

        // 6. tracker.html
        await page.goto('/tracker.html');
        await page.locator('#item-serial').fill(SAMPLE_SERIAL);
        await page.locator('#item-search-button').click();
        await expect(page.locator('#item-history-results')).toContainText('+8');
        await expect(page.locator('#item-history-results')).toContainText('+9');
        await assertThemePolarityAndContrast(page, theme, ['#item-search-button', '#item-history-results li'], 3.0);
        await assertHiddenElementsStayHidden(page);
        expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);

        // 7. jewel-history.html & pvp-history.html & information.html
        await page.goto('/jewel-history.html');
        await expect(page.locator('#jewel-total')).toContainText('25');
        await expect(page.locator('#jewel-bank-total')).toContainText('11');
        await expect(page.locator('#item-history-results')).toContainText('JewelHunter');
        await assertHiddenElementsStayHidden(page);
        expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);

        await page.goto('/pvp-history.html');
        await expect(page.locator('#pvp-results')).toContainText('FieldChamp');
        await page.locator('#pvp-mode-duel').click();
        await expect(page.locator('#pvp-results')).toContainText('DuelWinner defeated DuelLoser');
        await assertHiddenElementsStayHidden(page);
        expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);

        await page.goto('/information.html?page=roadmap');
        await expect(page.locator('#information-body')).toContainText('Quarter 1 seasonal milestones.');
        await assertHiddenElementsStayHidden(page);
        expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);

        expect(errors, `Runtime/network errors under theme=${theme} (${vp.name}): ${errors.join('; ')}`).toEqual([]);
      });
    }

    test(`${theme}: disabled optional features hide both section and navigation entry cleanly`, async ({ page }, testInfo) => {
      const baseOrigin = new URL(testInfo.project.use.baseURL ?? 'http://127.0.0.1:8081').origin;
      const errors = await attachErrorTraps(page, baseOrigin);
      await page.setViewportSize({ width: 1280, height: 800 });
      await installAllWebsiteMocks(page, theme, {
        vipEnabled: false,
        combatGuideEnabled: false,
        trackerEnabled: false,
        luckyNumberEnabled: false,
        arenaEnabled: false,
        topupMilestonesEnabled: false,
        marketMultiSeason: false,
      });

      // Home optional toggles
      await page.goto('/home.html');
      await expect(page.locator('html')).toHaveAttribute('data-website-theme', theme);
      await expect(page.locator('#home-item-history')).toBeHidden();
      await expect(page.locator('#arena')).toBeHidden();
      await expect(page.locator('#arena-nav')).toBeHidden();
      await expect(page.locator('#topup-milestones-section')).toBeHidden();
      await expect(page.locator('#market-seasons')).toBeHidden();
      await expect(page.locator('#lucky-notice')).toContainText('Daily lucky number is currently turned off or unavailable.');
      await expect(page.locator('#lucky-draws')).toBeEmpty();
      await assertHiddenElementsStayHidden(page);

      // Guide optional toggle (combatGuide disabled hides both section + nav link)
      await page.goto('/guide.html');
      await expect(page.locator('#combat-guide')).toBeHidden();
      await expect(page.locator('[data-combat-guide-link]')).toBeHidden();
      await assertHiddenElementsStayHidden(page);

      // Trackers disabled hide summaries / mode pickers cleanly
      await page.goto('/jewel-history.html');
      await expect(page.locator('#jewel-summary')).toBeHidden();
      await page.goto('/pvp-history.html');
      await expect(page.locator('#pvp-modes')).toBeHidden();
      await assertHiddenElementsStayHidden(page);

      // Account vipEnabled: false hides the VIP navigation entry and section cleanly (#706)
      await page.goto('/account.html');
      await expect(page.locator('#accountDashboard')).toBeVisible();
      await expect(page.locator('#accountNav [data-account-section="vip"]')).toBeHidden();
      await expect(page.locator('#account-vip')).toBeHidden();
      await assertHiddenElementsStayHidden(page);

      expect(errors).toEqual([]);
    });
  }
});
