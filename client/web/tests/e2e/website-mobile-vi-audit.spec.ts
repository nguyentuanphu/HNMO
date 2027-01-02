import { expect, test, type Page } from '@playwright/test';
import type { ServerGuideFacts, ServerGuideView } from '../../src/websiteServerGuideModels.js';

const THEMES = ['classic', 'ember', 'azure', 'jade', 'violet', 'parchment'] as const;

const guideFacts: ServerGuideFacts = {
  maximumInventoryMoney: 2000000000,
  maximumVaultMoney: 2000000000,
  classes: [
    { id: 0, nameEn: 'Dark Wizard', nameVi: 'Phù Thủy', requiredLevel: 0, shieldConfigured: true, maximumMasterTier: 8 },
    { id: 16, nameEn: 'Dark Knight', nameVi: 'Chiến Binh', requiredLevel: 0, shieldConfigured: true, maximumMasterTier: 8 },
  ],
  helper: { minLevel: 80, vipMinLevel: 10, maxLevel: 400, payIntervalSeconds: 300, costPerStage: [20, 50] },
  inventory: { maximumExtensions: 4 },
  vault: { defaultVaultCount: 2, maxVaultsPerAccount: 5, vipExtraVaults: 1, purchaseExtraVaultCost: 200, purchaseCoinType: 'WCoinC' },
  partyExperience: [
    { size: 2, percent: 160, differentClassesPercent: 180 },
    { size: 3, percent: 180, differentClassesPercent: 230 },
    { size: 5, percent: 220, differentClassesPercent: 280 },
  ],
  vip: [
    { id: 1, nameEn: 'Silver', nameVi: 'Bạc', experiencePercent: 15, zenPercent: 10, dailyCoins: 20, dailyCoinType: 'GoblinPoints', offers: [{ days: 7, price: 100, coinType: 'WCoinC' }] },
  ],
  catalog: {
    products: Array.from({ length: 8 }, (_, idx) => ({
      nameEn: `Healing Potion +${idx + 1}`,
      nameVi: `Bình Máu Lớn +${idx + 1}`,
      itemLevel: 0,
      quantity: 25,
      durationSeconds: 0,
      price: 25 + idx * 5,
      coinType: 'WCoinC',
      bundle: true,
    })),
    truncated: false,
  },
};

async function stubWebsiteHome(page: Page, theme: string): Promise<void> {
  await page.addInitScript(() => localStorage.setItem('hnmo.language', 'vi'));
  await page.route('**/website/**', route => route.fulfill({ status: 503 }));
  await page.route('**/game-name.json', route => route.fulfill({ json: { name: 'HenryN Mu Online' } }));
  await page.route('**/website/settings', route => route.fulfill({ json: { theme, googleClientId: '' } }));
  await page.route('**/website/data', route => route.fulfill({
    json: {
      updatedAt: '2026-12-26T10:00:00Z',
      worlds: [
        {
          worldId: 's6',
          season: 's6',
          seasonBadge: 'S6.3',
          nameEn: 'Lục Địa Lorencia',
          nameVi: 'Lục Địa Lorencia',
          isRunning: true,
          isOpen: true,
          openingDateUtc: null,
          openingDateSydney: '',
          experienceMultiplier: 10,
          dropMultiplier: 2,
          zenMultiplier: 1,
          eventPresetEn: 'Standard',
          eventPresetVi: 'Tiêu chuẩn',
          totalPlayers: 42,
          totalCapacity: 200,
          servers: [{ id: 1, players: 42, capacity: 200, isRunning: true }],
        },
      ],
      servers: [
        {
          id: 1,
          players: 42,
          capacity: 200,
          experienceRate: 10,
          masterExperienceRate: 5,
          maximumLevel: 400,
          maximumMasterLevel: 200,
          maximumPartySize: 5,
          maximumCharactersPerAccount: 5,
          classes: [{ id: 0, name: 'Dark Wizard', nameVi: 'Phù Thủy', count: 14 }],
          maps: Array.from({ length: 8 }, (_, idx) => ({
            id: idx,
            name: `Map ${idx + 1}`,
            nameVi: `Bản đồ ${idx + 1}`,
            players: 10 + idx,
            monsters: 90,
            expMultiplier: 1 + idx * 0.1,
          })),
          events: [
            ...Array.from({ length: 7 }, (_, idx) => ({
              type: 'ChaosCastle',
              typeName: { en: 'Chaos Castle', vi: 'Hỗn Nguyên Lâu' },
              level: idx + 1,
              minimumLevel: 15 + idx * 50,
              maximumLevel: 49 + idx * 50,
              durationSeconds: 600,
              capacity: 70,
              entranceFee: 25000 * (idx + 1),
              mapName: `Chaos Castle ${idx + 1}`,
              mapNameVi: `Hỗn Nguyên Lâu ${idx + 1}`,
            })),
            {
              type: 'IllusionTemple',
              typeName: { en: 'Illusion Temple', vi: 'Đền Ảo Ảnh' },
              level: 1,
              minimumLevel: 220,
              maximumLevel: 270,
              durationSeconds: 900,
              capacity: 10,
              entranceFee: 300000,
              mapName: 'Illusion Temple 1',
              mapNameVi: 'Đền Ảo Ảnh 1',
            },
          ],
        },
      ],
    },
  }));
  await page.route('**/website/details', route => route.fulfill({
    json: {
      updatedAt: '2026-12-26T10:00:00Z',
      characters: Array.from({ length: 8 }, (_, idx) => ({
        rank: idx + 1,
        name: `ChiếnThần${idx + 1}`,
        className: 'Dark Knight',
        classNameVi: 'Chiến Binh',
        level: 400 - idx * 5,
        masterLevel: 120 - idx * 10,
        resets: 15 - idx,
        guild: 'ĐạiViệt',
      })),
      eventRankings: [],
      drops: Array.from({ length: 8 }, (_, idx) => ({
        name: `Ngọc Quý ${idx + 1}`,
        monster: 'Rồng Đỏ',
        minimumMonsterLevel: 50,
        maximumMonsterLevel: 100,
        itemCount: 3 + idx,
        chancePercent: 2.5,
      })),
      upcoming: [{ serverId: 1, events: [{ name: 'Blood Castle', nameVi: 'Huyết Lâu', startsAt: '2026-12-26T11:00:00Z' }] }],
    },
  }));
  const view: ServerGuideView = {
    updatedAt: '2026-12-26T10:00:00Z',
    clientRules: { en: '', vi: '' },
    notForSale: { en: '', vi: '' },
    servers: [{
      id: 1,
      facts: guideFacts,
      realmRules: { guildCreationMinimumLevel: 150, bloodCastle: { minimumSeconds: 540, maximumSeconds: 720 } },
      extras: {
        systems: { antiCheatEnabled: true, activityLogEnabled: true, onlyValuableDrops: true },
        quests: [{ nameEn: 'Hero', nameVi: 'Anh Hùng', npcEn: 'Marlon', npcVi: 'Marlon', minimumLevel: 150, maximumLevel: 400, requiredStartMoney: 1000000, classEn: '', classVi: '' }],
        questsTruncated: false,
        crafts: [],
        craftsTruncated: false,
      },
    }],
  };
  await page.route('**/website/server-guide', route => route.fulfill({ json: view }));
  await page.route('**/website/lucky-number', route => route.fulfill({
    json: {
      enabled: true,
      roundKey: '2026-12-26',
      nextDrawAt: Date.now() + 3600000,
      timeZone: 'Australia/Sydney',
      minNumber: 0,
      maxNumber: 99,
      odds: { exactPercent: 1 },
      prizes: { exact: { coins: 100, coinType: 'WCoinC', jewelCount: 1, jewelName: 'Ngọc Ước Nguyện' } },
      recentDraws: [{ dateKey: '2026-12-25', winningNumber: 42, winners: [{ name: 'ChiếnThầnVN', number: 42 }] }],
    },
  }));
  await page.route('**/website/marriage', route => route.fulfill({
    json: {
      enabled: true,
      rules: { minLevel: 150, partyExpBonusPercent: 15, partyDefenseBonus: 30, ceremonyZenCost: 1000000 },
      couples: [{ partnerA: 'HùngVương', partnerB: 'MỵNương', title: 'Song Kiếm', marriedAt: Date.now() - 86400000, days: 1 }],
    },
  }));
  await page.route('**/website/season-plan', route => route.fulfill({
    json: {
      enabled: true,
      stages: [{
        id: 'stage-1',
        nameEn: 'Open',
        nameVi: 'Khai Mở',
        descriptionEn: 'First milestone',
        descriptionVi: 'Chặng đầu tiên',
        unlocked: false,
        unlockAt: Date.now() + 86400000,
        requiredBossId: '',
        currentBossKills: 0,
        requiredBossKills: 0,
        requiredPlayerLevel: 350,
        requiredPlayersCount: 10,
        currentPlayers: 3,
      }],
    },
  }));
  await page.route('**/website/leftovers', route => route.fulfill({
    json: {
      enabled: true,
      exchangeNpcNumber: 240,
      effectiveMaxBoxLevel: 5,
      recipes: [{ id: 'r1', nameEn: 'Box +1', nameVi: 'Hộp +1', enabled: true, successRatePercent: 75, zenCost: 50000, inputs: [{ nameEn: 'Token', nameVi: 'Mảnh ghép', count: 3 }] }],
      offers: [{ id: 'o1', nameEn: 'Swap', nameVi: 'Đổi Xu', enabled: true, inputCount: 5, rewardCoins: 20, rewardZen: 0, rewardItemCount: 0 }],
    },
  }));
}

async function stubAccountAuth(page: Page, theme: string): Promise<void> {
  await page.addInitScript(() => localStorage.setItem('hnmo.language', 'vi'));
  await page.route('**/website/**', route => route.fulfill({ status: 503 }));
  await page.route('**/game-name.json', route => route.fulfill({ json: { name: 'HenryN Mu Online' } }));
  await page.route('**/website/settings', route => route.fulfill({ json: { theme, googleClientId: '' } }));
  await page.route('**/portal/status', route => route.fulfill({ json: { ready: true } }));
  await page.route('**/portal/session', route => route.fulfill({ json: { authenticated: true } }));
  await page.route('**/portal/afk-companion/**', route => route.fulfill({ json: { enabled: false } }));
  await page.route('**/portal/lucky-number/**', route => route.fulfill({ status: 404, json: { enabled: false } }));
  await page.route('**/portal/market/**', route => route.fulfill({ status: 404, json: { state: { enabled: false } } }));
  await page.route('**/portal/account/**', async route => {
    const url = route.request().url();
    if (url.endsWith('/overview')) {
      return route.fulfill({
        json: {
          loginName: 'nguoichoi1',
          accountOnline: false,
          balances: { wCoinC: 1250, wCoinP: 50, goblinPoints: 300 },
          vipLevel: 1,
          characters: Array.from({ length: 7 }, (_, idx) => ({
            name: `ChiếnThần${idx + 1}`,
            className: 'Dark Knight',
            classNameVi: 'Chiến Binh',
            level: 400 - idx,
            resets: 15 - idx,
            map: 0,
            mapName: 'Lorencia',
            mapNameVi: 'Lorencia',
            guildName: 'ĐạiViệt',
            lastActiveUtc: '2026-12-26T09:00:00Z',
          })),
          history: [{ at: '2026-12-26T09:00:00Z', kind: 'login', summaryEn: 'Signed in', summaryVi: 'Đã đăng nhập' }],
          page: 0,
          hasMore: false,
        },
      });
    }
    return route.fulfill({ json: { enabled: false } });
  });
}

for (const viewport of [
  { width: 390, height: 844 },
  { width: 1366, height: 768 },
] as const) {
  for (const theme of THEMES) {
    test(`home.html passes Vietnamese layout & containment audit (${theme}, ${viewport.width}x${viewport.height})`, async ({ page }) => {
      await page.setViewportSize(viewport);
      await stubWebsiteHome(page, theme);
      await page.goto('/home.html');
      await expect(page.locator('#vi')).toHaveAttribute('aria-pressed', 'true');
      await expect(page.locator('#vi')).toHaveText('VI');
      await expect(page.locator('a.secondary[data-t="explore"]')).toHaveText('Khám phá server');
      await expect(page.locator('[data-t="live"]')).toHaveText('SERVER ĐANG CHẠY');
      await expect(page.locator('#server-guide')).toContainText('EXP tổ đội');
      await expect(page.locator('#events')).toContainText('Hỗn Nguyên Lâu');

      // 1. No horizontal page overflow
      const overflow = await page.evaluate(() => ({
        scrollWidth: document.documentElement.scrollWidth,
        innerWidth: window.innerWidth,
      }));
      expect(overflow.scrollWidth).toBeLessThanOrEqual(overflow.innerWidth);

      // 2. .website-back-home must NOT render on home.html
      await expect(page.locator('.website-back-home')).toHaveCount(0);

      // 3. "Bắt đầu chơi" stays in nav, "Bắt đầu" (#start) is gone
      await expect(page.locator('nav a[href="#newplayers"]')).toHaveText('Bắt đầu chơi');
      await expect(page.locator('nav a[href="#start"]')).toHaveCount(0);

      // 4. .hero-footer must never overlap .hero-content
      const heroCheck = await page.evaluate(() => {
        const content = document.querySelector('.hero-content')?.getBoundingClientRect();
        const footer = document.querySelector('.hero-footer')?.getBoundingClientRect();
        if (!content || !footer) return null;
        return { contentBottom: content.bottom, footerTop: footer.top };
      });
      expect(heroCheck).not.toBeNull();
      expect(heroCheck!.footerTop).toBeGreaterThanOrEqual(heroCheck!.contentBottom - 1);

      // 5. Lists show at most 5 rows initially, with "Xem thêm" expanding them (persisting across redraws)
      const visibleRanks = await page.locator('#ranking tr:not(:has(th)):visible').count();
      expect(visibleRanks).toBe(5);
      await expect(page.locator('#drops-more')).toHaveText('Xem thêm');
      expect(await page.locator('#drop-table tr:not(:has(th)):visible').count()).toBe(5);
      expect(await page.locator('#maps .map-row:visible').count()).toBe(5);

      const rankingMore = page.locator('#ranking').locator('..').locator('button.table-more');
      await expect(rankingMore).toHaveText('Xem thêm');
      await rankingMore.click();
      expect(await page.locator('#ranking tr:not(:has(th)):visible').count()).toBe(8);
      await expect(rankingMore).toHaveText('Thu gọn');
      await rankingMore.click();
      expect(await page.locator('#ranking tr:not(:has(th)):visible').count()).toBe(5);

      const raceMore = page.locator('#races-running button.table-more').first();
      if (await raceMore.count()) {
        await expect(raceMore).toHaveText('Xem thêm');
        await raceMore.click();
        await expect(raceMore).toHaveText('Thu gọn');
        await page.locator('#refresh').click();
        await expect(page.locator('#races-running button.table-more').first()).toHaveText('Thu gọn');
        await page.locator('#races-running button.table-more').first().click();
        await expect(page.locator('#races-running button.table-more').first()).toHaveText('Xem thêm');
      }

      // 6. All visible tables are contained (and zero sideways table scroll on 390px, stacked cards with data-label)
      const tableCheck = await page.evaluate((width) => {
        const issues: string[] = [];
        for (const table of document.querySelectorAll('table')) {
          const style = getComputedStyle(table);
          if (style.display === 'none' || table.closest('[hidden]')) continue;
          const wrap = table.closest('.table-wrap, .website-table-scroll, .server-guide-scroll');
          if (!wrap) {
            issues.push(`unwrapped:${table.id || table.className}`);
            continue;
          }
          const card = wrap.parentElement;
          if (card) {
            const wrapRect = wrap.getBoundingClientRect();
            const cardRect = card.getBoundingClientRect();
            if (wrapRect.right > cardRect.right + 2) {
              issues.push(`overflow-card:${table.id || card.className}`);
            }
          }
          if (width <= 640) {
            if (wrap.scrollWidth > wrap.clientWidth + 1) {
              issues.push(`side-scroll:${table.id || wrap.className}:${wrap.scrollWidth}>${wrap.clientWidth}`);
            }
            const missingLabels = [...table.querySelectorAll<HTMLTableCellElement>('tr:not([hidden]) td:not(.muted)')]
              .filter(td => !td.dataset.label)
              .length;
            if (missingLabels > 0) {
              issues.push(`missing-data-label:${table.id || table.className}:${missingLabels}`);
            }
          }
        }
        return issues;
      }, viewport.width);
      expect(tableCheck).toEqual([]);

      // 7. Vietnamese localization disambiguation & zero English leftovers in checked sections
      await expect(page.locator('#lucky-summary')).not.toContainText('exact');
      await expect(page.locator('#lucky-summary')).toContainText('đúng số');
      await expect(page.locator('#marriage-rules')).toContainText('Cấp 150+');
      await expect(page.locator('#marriage-rules')).toContainText('Phòng thủ');
      await expect(page.locator('#leftovers-offers')).toContainText('20 Xu');
      await expect(page.locator('#season-plan')).toContainText('Cấp 350');

      // 8. Touch targets >= 44px on mobile ONLY; keep compact wide-screen controls on 1366px
      if (viewport.width <= 390) {
        const smallTargets = await page.evaluate(() => {
          const bad: string[] = [];
          const sels = ['#en', '#vi', '#refresh', 'select#server', '.world-card button', '.steps a', '.hero-footer button', 'button.table-more'];
          for (const sel of sels) {
            for (const el of document.querySelectorAll<HTMLElement>(sel)) {
              const rect = el.getBoundingClientRect();
              if (rect.width === 0 && rect.height === 0) continue;
              if (rect.height < 44 || rect.width < 44) {
                bad.push(`${sel}:${Math.round(rect.width)}x${Math.round(rect.height)}`);
              }
            }
          }
          return bad;
        });
        expect(smallTargets).toEqual([]);
      } else {
        const worldBtnHeight = await page.locator('.world-card button').first().evaluate(el => el.getBoundingClientRect().height);
        expect(worldBtnHeight).toBeLessThan(40);
      }
    });
  }
}

test('guide.html, calculator.html, topup.html, tracker, and information pass 390x844 & 1366x768 audit', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('hnmo.language', 'vi'));
  await page.route('**/website/**', route => route.fulfill({ status: 503 }));
  await page.route('**/game-name.json', route => route.fulfill({ json: { name: 'HenryN Mu Online' } }));
  await page.route('**/website/settings', route => route.fulfill({ json: { theme: 'classic', googleClientId: '' } }));

  // Phone 390x844
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto('/guide.html');
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
  const guideMobile = await page.evaluate(() => {
    const labeled = document.querySelectorAll('table[data-guide-lang="vi"] td[data-label]').length;
    const wrapsScrolling = [...document.querySelectorAll<HTMLElement>('.website-table-scroll')].filter(w => w.scrollWidth > w.clientWidth + 1).length;
    const navBad = [...document.querySelectorAll<HTMLElement>('nav a:not([hidden]), button:not([hidden])')]
      .filter(el => el.offsetParent !== null)
      .filter(el => {
        const r = el.getBoundingClientRect();
        return r.height < 44 || r.width < 44;
      }).length;
    const emptyShown = [...document.querySelectorAll<HTMLElement>('table[data-guide-lang="vi"] td[data-empty="1"]')]
      .filter(el => getComputedStyle(el).display !== 'none').length;
    const langBg = getComputedStyle(document.querySelector<HTMLElement>('button[data-site-language="vi"]')!).backgroundColor;
    return { labeled, wrapsScrolling, navBad, emptyShown, langBg };
  });
  expect(guideMobile.labeled).toBeGreaterThan(10);
  expect(guideMobile.wrapsScrolling).toBe(0);
  expect(guideMobile.navBad).toBe(0);
  expect(guideMobile.emptyShown).toBe(0);
  expect(guideMobile.langBg).not.toBe('rgb(255, 255, 255)');

  // Wide-screen 1366x768 preserves original non-44px heights on compact controls
  await page.setViewportSize({ width: 1366, height: 768 });
  await page.goto('/guide.html');
  const guideNavHeight = await page.locator('nav a:visible').first().evaluate(el => el.getBoundingClientRect().height);
  expect(guideNavHeight).toBeLessThanOrEqual(42);

  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto('/calculator.html');
  await expect(page.locator('#calc-lang-vi')).toHaveText('VI');
  await expect(page.locator('#lbl-season')).toHaveText('Season');
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
  const calcFlagsOk = await page.evaluate(() => {
    const labels = [...document.querySelectorAll<HTMLElement>('.item-flags label')];
    return labels.length > 0 && labels.every(el => {
      const r = el.getBoundingClientRect();
      return r.height >= 44 && el.scrollWidth <= el.clientWidth + 1;
    });
  });
  expect(calcFlagsOk).toBe(true);

  await page.goto('/topup.html');
  await expect(page.locator('button[data-lang="vi"]')).toHaveText('VI');
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
  const topupBad = await page.evaluate(() =>
    [...document.querySelectorAll<HTMLElement>('.lang button, .lang a')].filter(el => {
      const r = el.getBoundingClientRect();
      return r.height < 44 || r.width < 44;
    }).length,
  );
  expect(topupBad).toBe(0);

  for (const path of ['/tracker.html', '/jewel-history.html', '/pvp-history.html', '/information.html']) {
    await page.goto(path);
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
  }
});

for (const theme of THEMES) {
  test(`authenticated account.html passes 390x844 Vietnamese mobile audit (${theme})`, async ({ page }) => {
    await page.setViewportSize({ width: 390, height: 844 });
    await stubAccountAuth(page, theme);
    await page.goto('/account.html');
    await expect(page.locator('#accountDashboard')).toHaveClass(/authenticated/);
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);

    // Overview character table has 5 rows initially + "Xem thêm" button, stacked card data-label, and zero sideways scroll
    await expect(page.locator('#account-overview tbody tr:visible')).toHaveCount(5);
    const moreBtn = page.locator('#account-overview button.table-more');
    await expect(moreBtn).toHaveText('Xem thêm');
    await moreBtn.click();
    await expect(moreBtn).toHaveText('Thu gọn');
    expect(await page.locator('#account-overview tbody tr:visible').count()).toBe(7);

    const scrollCheck = await page.evaluate(() =>
      [...document.querySelectorAll<HTMLElement>('.account-scroll')].filter(w => w.scrollWidth > w.clientWidth + 1).length,
    );
    expect(scrollCheck).toBe(0);

    const badTargets = await page.evaluate(() => {
      const bad: string[] = [];
      for (const el of document.querySelectorAll<HTMLElement>('header a[data-enter-game], #accountToolbar button:not([hidden])')) {
        if (el.offsetParent === null) continue;
        const r = el.getBoundingClientRect();
        if (r.height < 44 || r.width < 44) bad.push(`${el.tagName}:${Math.round(r.width)}x${Math.round(r.height)}`);
      }
      return bad;
    });
    expect(badTargets).toEqual([]);
  });
}
