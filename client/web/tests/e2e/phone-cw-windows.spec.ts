// Phone sheet for Arena, Bug report, Event alerts, and Catch-up (made-up data across phone & desktop viewports, EN & VI, and all 4 seasons).
import { expect, test, type Locator, type Page } from '@playwright/test';
import path from 'node:path';
import { buildContactSheet } from '../../tools/v3-pixel-audit.mjs';

const PICTURES = process.env.PICTURES === '1';
const PICTURES_DIR = process.env.PICTURES_DIR || 'test-results';

const VIEWPORTS = [
  { name: 'phone-sideways', width: 667, height: 375, touch: true },
  { name: 'phone-modern', width: 844, height: 390, touch: true },
  { name: 'phone-upright', width: 390, height: 844, touch: true },
  { name: 'desktop', width: 1280, height: 720, touch: false },
] as const;

type WindowHandles = {
  __cwSheet?: {
    openArenaHome(): Promise<void>;
    openArenaActive(): Promise<void>;
    openBugReport(): Promise<void>;
    openEventAlerts(): Promise<void>;
    openCatchup(): Promise<void>;
    openRanking(): Promise<void>;
    openEscrow(): Promise<void>;
    closeAll(): void;
  };
};

async function waitForGamePictures(page: Page, requirePanel = true): Promise<void> {
  if (!PICTURES) return;
  await page.waitForFunction((needPanel) => {
    const styles = [...document.head.querySelectorAll('style')].map((s) => s.textContent ?? '');
    const hasTouch = styles.some((t) => t.includes('.touch-icon') && t.includes('url('));
    if (!needPanel) return hasTouch;
    return hasTouch && styles.some((t) => t.includes('hnmo-panel') && t.includes('url('));
  }, requirePanel, { timeout: 10_000 }).catch(() => undefined);
}

async function collectLayoutFaults(panel: Locator, vp: (typeof VIEWPORTS)[number]): Promise<string[]> {
  return panel.evaluate((el, opt) => {
    const out: string[] = [];
    const r = el.getBoundingClientRect();
    if (r.width <= 0 || r.height <= 0) return ['panel invisible'];
    if (r.left < -1 || r.top < -1 || r.right > opt.width + 1 || r.bottom > opt.height + 1) {
      out.push(`panel outside viewport (${Math.round(r.left)},${Math.round(r.top)},${Math.round(r.right)},${Math.round(r.bottom)} in ${opt.width}x${opt.height})`);
    }
    const body = el.querySelector<HTMLElement>('.hnmo-panel-body');
    if (!body) return [...out, 'missing .hnmo-panel-body'];
    const br = body.getBoundingClientRect();
    if (body.scrollWidth > body.clientWidth + 1) {
      out.push(`horizontal overflow in body (${body.scrollWidth} > ${body.clientWidth})`);
    }
    for (const child of body.querySelectorAll<HTMLElement>('button, input, select, textarea, li, p')) {
      if (child.matches('input[type="file"]')) {
        const cr = child.getBoundingClientRect();
        if (cr.width > 0 && cr.height > 0) {
          out.push('visible native <input type="file"> shows unlocalized browser text');
        }
        continue;
      }
      const cr = child.getBoundingClientRect();
      if (cr.width <= 0 || cr.height <= 0) continue;
      if (cr.left < br.left - 1.5 || cr.right > br.right + 1.5) {
        out.push(`clipped horizontally: <${child.tagName.toLowerCase()}> "${(child.textContent ?? '').trim().slice(0, 40)}" (${Math.round(cr.right)} > ${Math.round(br.right)})`);
      }
      if (opt.touch && child.matches('button.hnmo-btn, button.hnmo-tab') && cr.height < 35.5) {
        out.push(`touch target < 36px: "${(child.textContent ?? '').trim().slice(0, 30)}" (${cr.height.toFixed(1)}px)`);
      }
    }
    const scoreboard = document.getElementById('arena-scoreboard');
    if (scoreboard && scoreboard.checkVisibility?.() !== false) {
      const sr = scoreboard.getBoundingClientRect();
      if (sr.left < -1 || sr.right > opt.width + 1) {
        out.push(`#arena-scoreboard outside viewport (${Math.round(sr.left)}..${Math.round(sr.right)} in 0..${opt.width})`);
      }
    }
    return out;
  }, { width: vp.width, height: vp.height, touch: vp.touch });
}

for (const vp of VIEWPORTS) {
  for (const lang of ['en', 'vi'] as const) {
    test(`phone sheet fits cleanly (${vp.name}, ${lang}): Arena, Bug report, Event alerts, Catch-up`, async ({ browser }) => {
      const context = await browser.newContext({
        viewport: { width: vp.width, height: vp.height },
        hasTouch: vp.touch,
        isMobile: vp.touch,
      });
      const page = await context.newPage();
      const errors: string[] = [];
      page.on('pageerror', (e) => errors.push(e.message));

      await page.route('**/website/event-alerts', (route) => route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({
          off: false,
          leadTimeMinutes: 5,
          categories: ['blood_castle', 'devil_square', 'chaos_castle', 'world_boss', 'invasion', 'arena'],
          vapidPublicKey: 'BElDemoPublicKeyForUiCheck0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ',
        }),
      }));

      await page.goto('/index.html');
      await page.evaluate(async ({ targetLang, isTouch }) => {
        const js = '/js';
        const { setLanguage } = await import(`${js}/i18n.js`);
        const { write } = await import(`${js}/net/packets.js`);
        const { ArenaWindow } = await import(`${js}/ui/arenaWindow.js`);
        const { BugReportWindow } = await import(`${js}/ui/bugReportWindow.js`);
        const { EventAlertsWindow } = await import(`${js}/ui/eventAlertsWidget.js`);
        const { CatchupBanner } = await import(`${js}/ui/catchupBanner.js`);
        const { RankingWindow } = await import(`${js}/ui/rankingWindow.js`);
        const { EscrowWindow } = await import(`${js}/ui/escrowWindow.js`);

        await setLanguage(targetLang);
        const login = document.getElementById('login');
        if (login) login.hidden = true;
        const rotate = document.getElementById('touchRotate');
        if (rotate) rotate.remove();
        document.body.classList.toggle('hnmo-modern-hud', isTouch);

        const arena = new ArenaWindow({
          send: () => undefined,
          message: () => undefined,
          realm: {
            view: () => ({ state: 'active', stale: false }),
            subscribe: () => () => undefined,
            watch: () => () => undefined,
            retry: () => undefined,
            confirm: async () => 'open',
          },
          home: () => ({ name: 'Season 6', host: '127.0.0.1', port: 44406 }),
          travel: () => undefined,
        });
        const bug = new BugReportWindow({
          send: () => undefined,
          message: () => undefined,
          details: () => ({ fps: 60 }),
        });
        const alerts = new EventAlertsWindow();
        const catchup = new CatchupBanner(() => undefined);
        const ranking = new RankingWindow(() => undefined);
        const escrow = new EscrowWindow({ send: () => undefined, message: () => undefined });

        const handles: WindowHandles['__cwSheet'] = {
          async openArenaHome() {
            arena.open();
            arena.handle(write('ServerToClient', 'HnmoArenaTravelState', {
              Json: JSON.stringify({
                inArena: false,
                account: 'demo',
                ticket: '',
                shop: {
                  points: 85,
                  items: [
                    { index: 0, Category: 'jewels', NameEn: 'Jewel of Soul Bundle (10x)', NameVi: 'Gói Ngọc Tâm Linh (x10)', Price: 25 },
                    { index: 1, Category: 'consumables', NameEn: 'Scroll of Quick Recovery in Arena', NameVi: 'Bùa Hồi Phục Nhanh Trong Đấu Trường', Price: 120 },
                  ],
                },
              }),
            }));
          },
          async openArenaActive() {
            arena.open();
            arena.handle(write('ServerToClient', 'HnmoArenaTravelState', {
              Json: JSON.stringify({
                inArena: true,
                account: 'demo',
                ticket: '',
                guildWar: {
                  days: 'Saturday',
                  times: '20:00',
                  nextSydney: '20:00',
                  secondsToStart: 120,
                  signupOpen: true,
                  signedUp: true,
                  myGuild: 'CrimsonDragonsLegion',
                  minMembers: 3,
                  captureSeconds: 10,
                  waiting: 0,
                  guilds: [{ name: 'CrimsonDragonsLegion', count: 5 }, { name: 'BluePhoenix', count: 4 }],
                  running: true,
                  side: 1,
                  guildA: 'CrimsonDragons',
                  guildB: 'BluePhoenix',
                  scoreA: 14,
                  scoreB: 11,
                  secondsLeft: 295,
                  flags: [
                    { x: 120, y: 85, owner: 1, taking: 2, seconds: 6 },
                    { x: 145, y: 110, owner: 2, taking: 0, seconds: 0 },
                  ],
                  ended: false,
                  winner: 0,
                },
                royale: {
                  times: '21:00',
                  nextSydney: '21:00',
                  secondsToStart: 185,
                  signupOpen: false,
                  signedUp: false,
                  signups: 9,
                  minPlayers: 6,
                  running: false,
                  fighter: false,
                  alive: false,
                  kills: 0,
                  left: 0,
                  total: 0,
                  secondsLeft: 0,
                  zoneX: 0,
                  zoneY: 0,
                  zoneRadius: 0,
                  finalX: 0,
                  finalY: 0,
                  ended: false,
                  place: 0,
                },
                team: {
                  queued: true,
                  waiting: 7,
                  size: 5,
                  minSize: 3,
                  killsToWin: 30,
                  minutes: 10,
                  running: false,
                  side: 0,
                  scoreA: 0,
                  scoreB: 0,
                  secondsLeft: 0,
                },
                ranked: {
                  rating: 1480,
                  wins: 12,
                  losses: 5,
                  weekWins: 4,
                  weekLosses: 1,
                  queued: false,
                  inDuel: false,
                  waiting: 3,
                  week: [{ name: 'TopBladeMaster', className: 'Blade Knight', rating: 1620, wins: 22, losses: 4, weekWins: 9, weekLosses: 1 }],
                  top: [{ name: 'TopBladeMaster', className: 'Blade Knight', rating: 1620, wins: 22, losses: 4, weekWins: 9, weekLosses: 1 }],
                },
              }),
            }));
          },
          async openBugReport() {
            bug.open();
            bug.handle(write('ServerToClient', 'HnmoBugReportState', {
              Json: JSON.stringify({
                state: {
                  left: 3,
                  maxLength: 500,
                  categories: ['display', 'skill', 'item', 'quest', 'connection', 'cheating', 'other'],
                  reward: '100 WCoins',
                  mine: [
                    {
                      id: 'BR-101',
                      category: 'connection',
                      text: 'Lag burst at https://example.com/map/devias_super_long_path_without_any_spaces_for_wrapping_check',
                      status: 'Fixed',
                      reply: 'Adjusted packet flush batching.',
                      sent: '2026-12-26',
                      reward: 100,
                    },
                  ],
                },
              }),
            }));
          },
          async openEventAlerts() {
            alerts.open();
          },
          async openCatchup() {
            catchup.open();
            catchup.handle(write('ServerToClient', 'HnmoCatchupCapState', {
              Json: JSON.stringify({
                v: 1,
                enabled: true,
                now: Date.now(),
                nextDayAt: Date.now() + 5 * 3600_000,
                levelCap: { enabled: true, todayCap: 340, initialCap: 300, hardMax: 400, perDay: 10, triggered: true, firstPlayer: 'KnightZero' },
                resetCap: { enabled: true, todayDailyLimit: 6, initialDailyLimit: 3, perDay: 1, hardMax: 20, triggerResets: 5, triggered: true, firstPlayer: 'WizardMax' },
              }),
            }));
          },
          async openRanking() {
            ranking.open();
            ranking.handle(write('ServerToClient', 'HnmoRankingState', {
              Json: JSON.stringify({
                enableRankings: true,
                enableBulkAddStats: true,
                showByClass: true,
                showDefeated: true,
                showPlayTime: true,
                showOnline: true,
                showGuilds: true,
                showEvents: true,
                topCount: 20,
                updatedAtUtc: '2026-12-26T10:00:00Z',
                myRank: { name: 'HeroPhone', rank: 2, level: 400, masterLevel: 50, resets: 8, levelUpPoints: 120, defeatedPlayers: 27, playMinutes: 195 },
                characters: [
                  { rank: 1, name: 'KingKnight', className: 'Blade Knight', level: 400, masterLevel: 90, resets: 12, online: true },
                  { rank: 2, name: 'HeroPhone', className: 'Dark Knight', level: 400, masterLevel: 50, resets: 8, online: true },
                ],
                byClass: [
                  { className: 'Dark Knight', entries: [{ rank: 1, name: 'KingKnight', className: 'Blade Knight', level: 400, masterLevel: 90, resets: 12, online: true }] },
                  { className: 'Dark Wizard', entries: [{ rank: 1, name: 'ArchMage', className: 'Grand Master', level: 390, masterLevel: 40, resets: 7, online: false }] },
                ],
                defeated: [
                  { rank: 1, name: 'SlayerPK', className: 'Blade Knight', level: 400, masterLevel: 80, resets: 10, defeatedPlayers: 88, online: true },
                  { rank: 2, name: 'HeroPhone', className: 'Dark Knight', level: 400, masterLevel: 50, resets: 8, defeatedPlayers: 27, online: true },
                ],
                playTime: [
                  { rank: 1, name: 'Grinder247', className: 'Fairy Elf', level: 395, masterLevel: 60, resets: 9, playMinutes: 4320, online: true },
                  { rank: 2, name: 'HeroPhone', className: 'Dark Knight', level: 400, masterLevel: 50, resets: 8, playMinutes: 195, online: true },
                ],
                online: [],
                guilds: [],
                events: [],
              }),
            }));
          },
          async openEscrow() {
            escrow.open('open');
            escrow.handlePacket(write('ServerToClient', 'HnmoEscrowState', {
              Json: JSON.stringify({
                enabled: true,
                accountLogin: 'demo',
                characterName: 'HeroPhone',
                prefillTarget: '',
                requiresPin: false,
                minAccountAgeDays: 0,
                feePercent: 2.5,
                minFee: 1,
                maxFee: 0,
                feePayer: 'Split',
                allowedCurrencies: ['Zen', 'WCoinC', 'TradeCredit'],
                highValueCoins: 1000,
                highValueZen: 100000000,
                highValueJewels: 50,
                cooldownHours: 24,
                directVndEnabled: true,
                directVndFeePercent: 1.0,
                directVndServiceFeeCoins: 10,
                directVndFeePayer: 'Split',
                directVndMaxSellerBondCoins: 5000,
                hostVndEnabled: true,
                hostVndFeePercent: 5.0,
                hostVndMinFeeVnd: 5000,
                hostVndMaxFeeVnd: 0,
                hostVndPayoutDays: 3,
                tradeCreditEnabled: true,
                tradeCreditVndPerUnit: 1000,
                tradeCreditToCoinRate: 1,
                tradeCreditAccount: {
                  spendableUnits: 450,
                  generalUnits: 50,
                  eligibleCashOutUnits: 450,
                  lockedCashOutUnits: 0,
                  bankLocked: true,
                  verifiedBankName: 'Vietcombank',
                  verifiedBankAccountNumber: '0123456789',
                  verifiedBankAccountName: 'NGUYEN VAN A',
                },
                reputation: { loginName: 'demo', completed: 7, cancelled: 0, disputesLost: 0, score: 100 },
                bagItems: [],
                jewelBalances: {},
                openContracts: [
                  {
                    contractId: 'DV-PHONE-1',
                    mode: 'DirectVnd',
                    createdAtSydney: '2026-12-26 10:00 Sydney',
                    expiresAtSydney: '2026-12-27 12:00 Sydney',
                    sellerLogin: 'seller1',
                    sellerCharacter: 'KnightPro',
                    targetBuyer: '',
                    acceptedByLogin: 'demo',
                    acceptedByCharacter: 'HeroPhone',
                    status: 5,
                    escrowedZen: 0,
                    items: [{ group: 0, number: 19, level: 11, durability: 255, skill: true, luck: true, optionLevel: 4, excellentOptions: 8, nameEn: 'Divine Sword of Archangel', nameVi: 'Kiếm Thiên Sứ', originSummary: 'Crafted by KnightPro' }],
                    escrowedJewels: [],
                    priceCurrency: 'WCoinC',
                    priceAmount: 500000,
                    feePayer: 'Split',
                    feeAmount: 10,
                    buyerTotalDebit: 5,
                    netSellerProceeds: 500000,
                    frozenByAdmin: false,
                    adminReason: '',
                    directVnd: {
                      bankBin: '970436',
                      bankName: 'Vietcombank',
                      bankAccountNumber: '0123456789',
                      bankAccountName: 'NGUYEN VAN A',
                      paymentReference: 'HNMO-PHONEDV1',
                      sellerBondCoins: 200,
                      serviceFeeCoins: 10,
                      paymentDeadlineSydney: '2026-12-27 12:00 Sydney',
                    },
                  },
                  {
                    contractId: 'HV-PHONE-2',
                    mode: 'HostVnd',
                    createdAtSydney: '2026-12-26 11:00 Sydney',
                    expiresAtSydney: '2026-12-27 13:00 Sydney',
                    sellerLogin: 'seller2',
                    sellerCharacter: 'ElfQueen',
                    targetBuyer: '',
                    status: 0,
                    escrowedZen: 50000000,
                    items: [],
                    escrowedJewels: [{ jewelKey: 'bless', quantity: 10 }],
                    priceCurrency: 'Zen',
                    priceAmount: 250000,
                    feePayer: 'Seller',
                    feeAmount: 12500,
                    buyerTotalDebit: 250000,
                    netSellerProceeds: 237500,
                    frozenByAdmin: false,
                    adminReason: '',
                    hostVnd: {
                      hostBankBin: '970407',
                      hostBankName: 'Techcombank',
                      hostBankAccountNumber: '1900123456',
                      hostBankAccountName: 'CHU SERVER',
                      paymentReference: '',
                      payoutStatus: 'None',
                      hostFeeVnd: 12500,
                      netSellerPayoutVnd: 237500,
                    },
                  },
                ],
                lapsedReservations: [
                  {
                    contractId: 'DV-LAPSE-3',
                    sellerCharacter: 'MageKing',
                    priceAmount: 100000,
                    paymentReference: 'HNMO-LATE99',
                    disputeUntilSydney: '2026-12-27 14:00 Sydney',
                    isNoted: false,
                  },
                ],
                historyContracts: [],
                owedDeliveries: [],
              }),
            }));
          },
          closeAll() {
            for (const btn of document.querySelectorAll<HTMLButtonElement>('.hnmo-panel-close')) btn.click();
            document.getElementById('arena-scoreboard')?.remove();
          },
        };
        (window as unknown as WindowHandles).__cwSheet = handles;
      }, { targetLang: lang, isTouch: vp.touch });

      const tiles: { path: string; label: string }[] = [];
      const steps: Array<{
        key: string;
        open: string;
        panelSelector: string;
        expectText: RegExp;
      }> = [
        { key: 'arena-home', open: 'openArenaHome', panelSelector: '#hnmo-arena-panel', expectText: lang === 'vi' ? /Cửa hàng điểm Đấu trường/ : /Arena points shop/ },
        { key: 'arena-active', open: 'openArenaActive', panelSelector: '#hnmo-arena-panel', expectText: lang === 'vi' ? /Bang chiến/ : /Guild war/ },
        { key: 'bug-report', open: 'openBugReport', panelSelector: '#hnmo-bug-panel', expectText: lang === 'vi' ? /Báo lỗi của bạn/ : /Your reports/ },
        { key: 'event-alerts', open: 'openEventAlerts', panelSelector: '#hnmo-event-alerts-panel', expectText: lang === 'vi' ? /Bật Thông Báo Trình Duyệt/ : /Enable Browser Alerts/ },
        { key: 'catchup', open: 'openCatchup', panelSelector: '#hnmo-catchup-panel', expectText: /340 \/ 400/ },
        { key: 'ranking', open: 'openRanking', panelSelector: '#hnmo-ranking-panel', expectText: lang === 'vi' ? /Hạ Người Chơi/ : /Defeated/ },
        { key: 'escrow', open: 'openEscrow', panelSelector: '#hnmo-escrow-panel', expectText: /500,000 VND|500,000 VNĐ/ },
      ];

      for (const step of steps) {
        await page.evaluate((fn) => {
          const w = window as unknown as Record<string, Record<string, () => Promise<void> | void>>;
          w.__cwSheet.closeAll();
          return w.__cwSheet[fn]();
        }, step.open);
        const panel = page.locator(step.panelSelector);
        await expect(panel).toBeVisible();
        await expect(panel).toContainText(step.expectText);
        if (step.key === 'arena-home') {
          await expect(panel).toContainText(lang === 'vi' ? /Vật phẩm tiêu hao/ : /Consumables/);
          if (lang === 'vi') {
            await expect(panel).toContainText(/server nhà/);
            await expect(panel).not.toContainText(/máy chủ nhà/);
            await expect(panel).not.toContainText(/\bconsumables\b/i);
          }
        } else if (step.key === 'arena-active' && lang === 'vi') {
          await expect(panel).toContainText(/Thứ Bảy/);
          await expect(panel).not.toContainText(/\bSaturday\b/);
        } else if (step.key === 'escrow') {
          await expect(panel.locator('input[type="file"]')).toBeHidden();
          await expect(panel).toContainText(lang === 'vi' ? /Chọn ảnh biên lai/ : /Attach Receipt/);
        }
        if (step.key === 'ranking') {
          for (const tabText of lang === 'vi'
            ? ['Theo Chủng Tộc', 'Hạ Người Chơi', 'Thời Gian Chơi']
            : ['By Class', 'Defeated', 'Play Time']) {
            await panel.locator('.hnmo-tab', { hasText: tabText }).click();
            const tabFaults = await collectLayoutFaults(panel, vp);
            expect(tabFaults, `ranking tab "${tabText}" on ${vp.name} (${lang})`).toEqual([]);
          }
        } else {
          const faults = await collectLayoutFaults(panel, vp);
          expect(faults, `${step.key} on ${vp.name} (${lang})`).toEqual([]);
        }
        if (PICTURES) {
          await waitForGamePictures(page);
          const shotPath = path.join(PICTURES_DIR, 'phone-cw', `${vp.name}-${lang}-${step.key}.png`);
          await page.screenshot({ path: shotPath });
          tiles.push({ path: shotPath, label: step.key });
        }
      }

      if (PICTURES && tiles.length > 0) {
        await buildContactSheet(tiles, path.join(PICTURES_DIR, `phone-cw-sheet-${vp.name}-${lang}.png`), {
          cols: 2,
          thumbWidth: 520,
          thumbHeight: 360,
        });
      }

      expect(errors).toEqual([]);
      await context.close();
    });
  }
}

for (const season of ['s6', 's9', 'classic', 'arena'] as const) {
  for (const lang of ['en', 'vi'] as const) {
    test(`mobile menu & windowFold wire Arena, Bug report, Event alerts, Catch-up (${season}, ${lang})`, async ({ browser }) => {
      const context = await browser.newContext({ viewport: { width: 844, height: 390 }, hasTouch: true, isMobile: true });
      const page = await context.newPage();
      const errors: string[] = [];
      page.on('pageerror', (e) => errors.push(e.message));

      await page.route('**/website/event-alerts', (route) => route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({ off: false, leadTimeMinutes: 5, categories: ['blood_castle', 'world_boss'], vapidPublicKey: 'BElDemoPublicKey0123456789' }),
      }));

      await page.goto(`/index.html?devlogin=1${season === 's6' ? '' : `&season=${season}`}`);
      await page.evaluate(async (targetLang) => {
        const js = '/js';
        const { setLanguage } = await import(`${js}/i18n.js`);
        const { Chat } = await import(`${js}/game/chat.js`);
        const { MobileHud } = await import(`${js}/ui/mobileHud.js`);
        const { installWindowFold } = await import(`${js}/ui/windowFold.js`);
        const { EventAlertsWindow } = await import(`${js}/ui/eventAlertsWidget.js`);
        const { CatchupBanner } = await import(`${js}/ui/catchupBanner.js`);

        await setLanguage(targetLang);
        const login = document.getElementById('login');
        if (login) login.hidden = true;
        document.getElementById('touchRotate')?.remove();
        document.body.classList.remove('hnmo-offline');
        const noAction = () => undefined;
        const hud = new MobileHud(new Proxy({ chat: new Chat() }, { get: (target, key) => (key in target ? target[key as 'chat'] : noAction) }));
        hud.setMode('modern');
        hud.setInWorld(true);
        installWindowFold(() => document.body.classList.contains('hnmo-modern-hud'));

        const alerts = new EventAlertsWindow();
        const catchup = new CatchupBanner(noAction);
        window.addEventListener('hnmo-event-alerts-open', () => alerts.open());
        window.addEventListener('hnmo-catchup-open', () => catchup.open());
      }, lang);

      // Unfold top-right controls if collapsed on phone, open the mobile HUD menu sheet, and inspect Activities & Help.
      if (await page.locator('#mobileHud.mh-row-folded').count() > 0) {
        await page.locator('#mobileRowFold').click({ timeout: 15_000 });
      }
      const menuOpener = (await page.locator('#touchBar.shown button.more').count()) > 0
        ? page.locator('#touchBar.shown button.more')
        : page.locator('#mobileMenuBtn');
      await menuOpener.click({ timeout: 15_000 });
      const activitiesTab = page.locator('#mobileHudSheet button[data-group="activities"]');
      await activitiesTab.click({ timeout: 15_000 });
      const catchupBtn = page.locator('#mobileHudSheet [data-menu-event="hnmo-catchup-open"]');
      const alertsBtn = page.locator('#mobileHudSheet [data-menu-event="hnmo-event-alerts-open"]');
      const arenaBtn = page.locator('#mobileHudSheet [data-menu-event="hnmo-arena-open"]');
      await expect(catchupBtn).toBeVisible();
      await expect(catchupBtn.locator('.touch-icon[data-icon="reset"]')).toHaveCount(1);
      await expect(catchupBtn).toContainText(lang === 'vi' ? 'Giới hạn đuổi kịp' : 'Catch-up cap');
      await expect(alertsBtn).toBeVisible();
      await expect(alertsBtn.locator('.touch-icon[data-icon="missions"]')).toHaveCount(1);
      await expect(alertsBtn).toContainText(lang === 'vi' ? 'Thông báo sự kiện' : 'Event alerts');
      await expect(arenaBtn).toBeVisible();
      await expect(arenaBtn.locator('.touch-icon[data-icon="boss"]')).toHaveCount(1);
      await expect(arenaBtn).toContainText(lang === 'vi' ? 'Đấu trường' : 'Arena');
      const menuTiles: { path: string; label: string }[] = [];
      if (PICTURES && season === 's6') {
        await waitForGamePictures(page, false);
        const p = path.join(PICTURES_DIR, 'phone-cw', `menu-${season}-${lang}-activities.png`);
        await page.screenshot({ path: p });
        menuTiles.push({ path: p, label: `activities-${lang}` });
      }

      await page.locator('#mobileHudSheet button[data-group="help"]').click();
      const bugBtn = page.locator('#mobileHudSheet [data-menu-event="hnmo-bug-report-open"]');
      await expect(bugBtn).toBeVisible();
      await expect(bugBtn.locator('.touch-icon[data-icon="guide"]')).toHaveCount(1);
      await expect(bugBtn).toContainText(lang === 'vi' ? 'Báo lỗi' : 'Report a bug');
      if (PICTURES && season === 's6') {
        await waitForGamePictures(page, false);
        const p = path.join(PICTURES_DIR, 'phone-cw', `menu-${season}-${lang}-help.png`);
        await page.screenshot({ path: p });
        menuTiles.push({ path: p, label: `help-${lang}` });
        await buildContactSheet(menuTiles, path.join(PICTURES_DIR, `phone-cw-menu-${lang}.png`), {
          cols: 2,
          thumbWidth: 520,
          thumbHeight: 280,
        });
      }

      // Open Event alerts via Activities group and verify #windowFold can fold it cleanly.
      await activitiesTab.click();
      await page.locator('#mobileHudSheet [data-menu-event="hnmo-event-alerts-open"]').click();
      await expect(page.locator('#hnmo-event-alerts-panel')).toBeVisible();
      await expect(page.locator('#windowFold')).toBeVisible();
      await page.locator('#windowFold').tap();
      await expect(page.locator('#hnmo-event-alerts-panel')).toBeHidden();
      await page.locator('#windowFold').tap();
      await expect(page.locator('#hnmo-event-alerts-panel')).toBeVisible();

      expect(errors).toEqual([]);
      await context.close();
    });
  }
}
