// The cash shop's gift, coins and refresh buttons and the host's banner (owner, i354), on the real window: the shop is
// made as the game makes it (main.ts), its packets come from the test instead of a game server, and the website's
// answers (/topup/info, the banner) from page.route. SHOTS_DIR also keeps a picture of each state.
import path from 'node:path';
import sharp from 'sharp';
import { test, expect, type Page } from '@playwright/test';
import { expectNoPageErrors } from './helpers.js';

interface Sent { name: string; fields: Record<string, unknown> }
interface Shop { isOpen: boolean; toggle(): Promise<void>; close(): void; categoryPackages: { name: string; giftFlag: number; priceCount: number }[] }
type Win = Window & { __sent: Sent[]; __shop: Shop; __feed(name: string, values: Record<string, unknown>): void };

const SHOP = '.rml-in_game_shop';
const NOTICE = '.igs-button-notice';
const BUILT_IN = '/data/InGameShopBanner/583.2011.001/20110314VG0RO1MJ5IMOVFML.OZJ';

interface Host { payments: boolean; banner: { version: string; linkPath: string } | null; delayMs?: number }

async function shot(page: Page, name: string): Promise<void> {
  const file = `${name}.png`;
  if (process.env.SHOTS_DIR) await page.waitForTimeout(1_500); // the 3D items
  await page.screenshot({ path: path.join(process.env.SHOTS_DIR ?? 'test-results', file) });
}

/** The page with a shop whose server is this test. */
async function makeShop(page: Page, host: Host, language = 'en', realm = 's6'): Promise<string[]> {
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  const wait = () => new Promise((resolve) => setTimeout(resolve, host.delayMs ?? 0));
  const jpeg = await sharp(Buffer.from(`<svg xmlns="http://www.w3.org/2000/svg" width="152" height="62"><rect width="152" height="62" fill="#5a1410"/>
    <rect x="2" y="2" width="148" height="58" fill="none" stroke="#e0b050" stroke-width="2"/><text x="76" y="38" font-size="18" fill="#ffe08a" text-anchor="middle">HOST BANNER</text></svg>`)).jpeg().toBuffer();
  await page.route('**/topup/info*', async (route) => { await wait(); await route.fulfill({ json: { enabled: host.payments } }); });
  await page.route('**/api/website/cash-shop-banner', async (route) => {
    await wait();
    await route.fulfill({ json: { hasCustomBanner: host.banner !== null, version: host.banner?.version ?? '', linkPath: host.banner?.linkPath ?? '' } });
  });
  await page.route('**/api/website/cash-shop-banner/image*', (route) => route.fulfill({ body: jpeg, contentType: 'image/jpeg' }));
  // The two pages the buttons open, without their own requests.
  await page.context().route(/\/(topup|home)\.html/, (route) => route.fulfill({ body: '<title>website</title>', contentType: 'text/html' }));
  await page.goto('/index.html');
  await page.evaluate(async ({ language, realm }) => {
    const load = (file: string) => import(`/js/${file}` as string);
    const { CashShop } = await load('ui/cashShop.js') as { CashShop: new (options: unknown) => Shop };
    const { write } = await load('net/packets.js') as { write(group: string, name: string, values: Record<string, unknown>): Uint8Array };
    await (await load('game/items.js') as { loadItemCatalog(): Promise<void> }).loadItemCatalog().catch(() => undefined);
    await (await load('i18n.js') as { setLanguage(code: string): Promise<void> }).setLanguage(language);
    // The start screen isn't part of these pictures.
    for (const element of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) element.style.display = 'none';
    document.body.style.background = '#1c2330';
    const w = window as unknown as Win;
    const listeners: ((bytes: Uint8Array) => void)[] = [];
    w.__sent = [];
    w.__feed = (name, values) => { const bytes = write('ServerToClient', name, values); listeners.forEach((listener) => listener(bytes)); };
    w.__shop = new CashShop({
      connection: { send: (_group: string, name: string, fields: Record<string, unknown>) => { w.__sent.push({ name, fields: { ...fields } }); }, onPacket: (listener: (bytes: Uint8Array) => void) => { listeners.push(listener); return () => undefined; } },
      heroName: 'Hero', safeZone: () => true, realm: () => realm,
    });
    w.__feed('CashShopScriptVersion', { SaleZone: 512, Year: 2012, YearId: 84 });
    w.__feed('CashShopBannerVersion', { SaleZone: 583, Year: 2011, YearId: 1 });
  }, { language, realm });
  return errors;
}

const feed = (page: Page, name: string, values: Record<string, unknown>) => page.evaluate(({ name, values }) => (window as unknown as Win).__feed(name, values), { name, values });
const count = (page: Page, name: string) => page.evaluate((n) => (window as unknown as Win).__sent.filter((s) => s.name === n).length, name);
const points = (page: Page, wCoinC: number) => feed(page, 'CashShopPointInfo', { WCoinC: wCoinC, WCoinP: 850, GoblinPoints: 1200 });

async function openShop(page: Page, wCoinC = 2500): Promise<void> {
  const before = await count(page, 'CashShopOpenState');
  await page.keyboard.press('x');
  await expect.poll(() => count(page, 'CashShopOpenState')).toBe(before + 1);
  await feed(page, 'CashShopOpenStateResponse', { IsAllowed: true });
  await expect(page.locator(`${SHOP} #panel`)).toBeVisible();
  await points(page, wCoinC);
}

async function closeShop(page: Page): Promise<void> {
  await page.locator(`${SHOP} #igs_close`).click();
  await expect(page.locator(SHOP)).toHaveCount(0);
}

const left = async (page: Page, selector: string) => (await page.locator(`${SHOP} ${selector}`).boundingBox())!.x;

test('the coins button opens the top-up page of the realm, and is gone without payments', async ({ page, context }) => {
  const host: Host = { payments: true, banner: null };
  const errors = await makeShop(page, host, 'en', 's9');
  await openShop(page);
  const coins = page.locator(`${SHOP} #igs_charge`);
  await expect(coins).toBeVisible();
  await expect(coins).toHaveAttribute('data-hint', 'Top Up Coins');
  await shot(page, 'payments-on');
  await coins.hover();
  await expect(page.locator('.rml-tooltip')).toContainText('Top Up Coins');
  await shot(page, 'coins-button-hint');
  const [opened] = await Promise.all([context.waitForEvent('page'), coins.click()]);
  expect(new URL(opened.url()).pathname + new URL(opened.url()).search).toBe('/topup.html?season=s9');
  await opened.close();
  const step = await left(page, '#igs_refresh') - await left(page, '#igs_charge');
  await closeShop(page);

  // The host switches payments off: gone at the next opening, and the gift button closes the gap.
  host.payments = false;
  await openShop(page);
  await expect(coins).toBeHidden();
  expect(Math.abs(await left(page, '#igs_refresh') - await left(page, '#igs_gift') - step)).toBeLessThan(1);
  await shot(page, 'payments-off');
  await expectNoPageErrors(errors);
});

test('refresh asks once, tells "Balance updated", and is locked for 2 seconds', async ({ page }) => {
  const errors = await makeShop(page, { payments: true, banner: null });
  await openShop(page);
  const refresh = page.locator(`${SHOP} #igs_refresh`);
  const before = await count(page, 'CashShopPointInfoRequest');
  await refresh.click();
  await refresh.click();
  await expect(refresh).toHaveClass(/\blocked\b/);
  await page.mouse.move(5, 5);
  await page.screenshot({ path: path.join(process.env.SHOTS_DIR ?? 'test-results', 'refresh-locked.png') });
  expect(await count(page, 'CashShopPointInfoRequest')).toBe(before + 1);
  await expect(page.locator(NOTICE)).toHaveCount(0); // nothing is claimed before the answer
  await points(page, 7777);
  await expect(page.locator(NOTICE)).toContainText('Balance updated.');
  await expect(page.locator(`${SHOP} .igs-wallet-value`).first()).toHaveText('7,777');
  await expect(refresh).not.toHaveClass(/\blocked\b/, { timeout: 3_500 });
  await shot(page, 'balance-updated');
  await page.locator(`${NOTICE} .confirm-ok`).click();
  await expect(page.locator(NOTICE)).toHaveCount(0);
  await expectNoPageErrors(errors);
});

test('the host\'s banner shows with its link, and the built-in one is back when the host removes it', async ({ page, context }) => {
  const host: Host = { payments: true, banner: { version: 'a1', linkPath: '/home.html#news' } };
  const errors = await makeShop(page, host);
  await openShop(page);
  const banner = page.locator(`${SHOP} #igs_banner`);
  await expect(banner).toHaveAttribute('src', '/api/website/cash-shop-banner/image?v=a1');
  await expect.poll(() => banner.evaluate((e) => (e as HTMLImageElement).naturalWidth)).toBe(152);
  await shot(page, 'host-banner');
  const [opened] = await Promise.all([context.waitForEvent('page'), banner.click()]);
  expect(opened.url()).toContain('/home.html?season=s6#news');
  expect(new URL(opened.url()).origin).toBe(new URL(page.url()).origin);
  await opened.close();
  await closeShop(page);

  host.banner = { version: 'b2', linkPath: 'https://example.com/elsewhere' };
  await openShop(page);
  await expect(banner).toHaveAttribute('src', '/api/website/cash-shop-banner/image?v=b2');
  await expect(banner).not.toHaveClass(/\blinked\b/);
  await closeShop(page);

  host.banner = null;
  await openShop(page);
  await expect(banner).toHaveAttribute('src', BUILT_IN);
  await expect(banner).not.toHaveClass(/\blinked\b/);
  await expect.poll(() => banner.evaluate((e) => (e as HTMLImageElement).naturalWidth)).toBeGreaterThan(100);
  await shot(page, 'no-host-banner');
  await expectNoPageErrors(errors);
});

test('the shop opens at once on a slow website, and only once', async ({ page }) => {
  const errors = await makeShop(page, { payments: true, banner: null, delayMs: 4_000 });
  await page.keyboard.press('x');
  await page.keyboard.press('x');
  await expect.poll(() => count(page, 'CashShopOpenState')).toBe(1);
  await feed(page, 'CashShopOpenStateResponse', { IsAllowed: true });
  await feed(page, 'CashShopOpenStateResponse', { IsAllowed: true });
  await expect(page.locator(`${SHOP} #panel`)).toBeVisible({ timeout: 3_000 });
  await expect(page.locator(SHOP)).toHaveCount(1);
  await expect(page.locator(`${SHOP} #igs_charge`)).toBeHidden();
  await expect(page.locator(`${SHOP} #igs_charge`)).toBeVisible({ timeout: 10_000 }); // it follows
  await expectNoPageErrors(errors);
});

for (const language of ['en', 'vi']) {
  test(`the gift button: the player chooses the package to give (${language})`, async ({ page }) => {
    const vi = language === 'vi';
    const errors = await makeShop(page, { payments: true, banner: null }, language);
    await openShop(page);
    if (vi) await shot(page, 'vi-shop');
    const gift = page.locator(`${SHOP} #igs_gift`);
    const buy = page.locator(`${SHOP} .igs-buy`);
    await gift.click();
    await expect(page.locator(NOTICE)).toContainText(vi ? 'Hãy chọn gói bạn muốn tặng.' : 'Choose the package you want to give.');
    await expect(gift).toHaveClass(/\bactive\b/);
    await shot(page, `${language}-gift-mode-message`);
    await page.locator(`${NOTICE} .confirm-ok`).click();

    // A package that can't be given (the W Coin (C) zone has none that can): said, and the mode stays.
    await buy.first().click();
    await expect(page.locator(NOTICE)).toContainText(vi ? 'Không thể tặng quà vật phẩm' : 'This item cannot be sent as a gift.');
    await shot(page, `${language}-gift-mode-refused`);
    await expect(page.locator('.rml-igs_send_gift, .rml-igs_buy_package, .rml-igs_buy_select')).toHaveCount(0);

    // Another zone and category: still on. Several prices: the option first, and it can only be given.
    await page.locator(`${SHOP} .igs-zone`).nth(1).click();
    await page.locator(`${SHOP} .igs-category`).nth(3).click();
    await expect(gift).toHaveClass(/\bactive\b/);
    await buy.first().click();
    const select = page.locator('.rml-igs_buy_select');
    await expect(select.locator('#panel')).toBeVisible();
    await expect(page.locator(NOTICE)).toHaveCount(0);
    await shot(page, `${language}-gift-mode-options`);
    await expect(select.locator('.igs-btn').first()).toHaveClass(/\bdisabled\b/);
    await select.locator('.igs-btn').nth(2).click(); // Cancel: nothing chosen yet
    await expect(gift).toHaveClass(/\bactive\b/);
    await buy.first().click();
    await select.locator('.igs-btn').nth(1).click();
    await expect(page.locator('.rml-igs_send_gift #panel')).toBeVisible();
    await expect(gift).not.toHaveClass(/\bactive\b/);
    await shot(page, `${language}-gift-window`);
    await page.locator('.rml-igs_send_gift #igs_gift_id').fill('Friend');
    await page.locator('.rml-igs_send_gift .igs-btn').first().click();
    await page.locator('.igs-confirm .confirm-ok').click();
    await expect.poll(() => count(page, 'CashShopItemGiftRequest')).toBe(1);
    expect(await count(page, 'CashShopItemBuyRequest')).toBe(0);

    // The mode is over: the same button buys again. Pressed twice, the gift button changes nothing.
    await gift.click();
    await gift.click();
    await expect(gift).not.toHaveClass(/\bactive\b/);
    await expect(page.locator(NOTICE)).toHaveCount(0);
    await buy.first().click();
    await expect(select.locator('.igs-btn').first()).not.toHaveClass(/\bdisabled\b/);
    await expectNoPageErrors(errors);
  });
}

const BOX = '.rml-generic_confirm_dialog';
/** Every window and box; the hint under the mouse stays loaded, hidden and out of the pointer's way. */
const WINDOWS = '.rml-document:not(.rml-tooltip)';
const DIALOGS = '.rml-igs_send_gift, .rml-igs_buy_package, .rml-igs_buy_select';

/** Holds a document back until the returned function is called; `asked` once the game has asked for it. */
async function holdBack(page: Page, ...names: string[]): Promise<{ asked: Promise<unknown>; release(): Promise<void> }> {
  const name = `(${names.join('|')})`;
  let open = (): void => undefined;
  const gate = new Promise<void>((resolve) => { open = resolve; });
  await page.route(new RegExp(`/${name}\\.rml`), async (route) => { await gate; await route.continue(); });
  return {
    asked: page.waitForRequest(new RegExp(`/${name}\\.rml`)),
    // Resolves once it is loaded with its styles, as openDocument waits for it, and drawn.
    release: async () => {
      open();
      await page.evaluate(async (names) => {
        const { prepareDocument } = await import('/js/ui/rml.js' as string) as { prepareDocument(name: string): Promise<unknown> };
        await Promise.all(names.map((n) => prepareDocument(n)));
        await new Promise((resolve) => requestAnimationFrame(() => requestAnimationFrame(resolve)));
      }, names);
    },
  };
}

test('a message dismissed while its box still loads leaves nothing in the page', async ({ page }) => {
  const errors = await makeShop(page, { payments: true, banner: null });
  const box = await holdBack(page, 'generic_confirm_dialog');
  await openShop(page);
  await page.locator(`${SHOP} #igs_gift`).dblclick(); // on and off again
  await box.asked;
  await box.release();
  await expect(page.locator(BOX)).toHaveCount(0);
  await closeShop(page);
  await expect(page.locator(WINDOWS)).toHaveCount(0);
  await expect(page.locator('body')).not.toHaveAttribute('data-panel-open', /.*/);
  // The next message still opens its box, once.
  await openShop(page);
  await page.locator(`${SHOP} #igs_gift`).click();
  await expect(page.locator(NOTICE)).toBeVisible();
  await expect(page.locator(BOX)).toHaveCount(1);
  await expectNoPageErrors(errors);
});

test('closing the shop takes its message, its dialogs and its questions along', async ({ page }) => {
  const errors = await makeShop(page, { payments: true, banner: null });
  await openShop(page);
  await page.locator(`${SHOP} #igs_gift`).click();
  await expect(page.locator(NOTICE)).toBeVisible();
  await closeShop(page);
  await expect(page.locator(BOX)).toHaveCount(0);

  // A dialog that comes after the shop closed.
  await openShop(page);
  const late = await holdBack(page, 'igs_buy_package', 'igs_buy_select');
  await page.locator(`${SHOP} .igs-buy`).first().click();
  await late.asked;
  await closeShop(page);
  await late.release();
  await expect(page.locator(WINDOWS)).toHaveCount(0);

  // The question before a purchase: closed by the key, and by the host turning the shop off.
  for (const end of ['key', 'host']) {
    await openShop(page);
    await page.locator(`${SHOP} .igs-buy`).first().click();
    await page.locator(DIALOGS).locator('.igs-btn').first().click();
    await expect(page.locator('.igs-confirm')).toBeVisible();
    if (end === 'key') await page.keyboard.press('x');
    else await page.evaluate(async () => (await import('/js/game/seasonNineClient.js' as string) as { resetRealmFeatures(season: string): void }).resetRealmFeatures('classic'));
    await expect(page.locator(SHOP)).toHaveCount(0);
    await expect(page.locator(BOX)).toHaveCount(0);
    await page.keyboard.press('Enter');
    expect(await count(page, 'CashShopItemBuyRequest'), end).toBe(0);
  }
  await expectNoPageErrors(errors);
});

test('the gift button ends a purchase or a gift that was on its way', async ({ page }) => {
  const errors = await makeShop(page, { payments: true, banner: null });
  await openShop(page);
  const gift = page.locator(`${SHOP} #igs_gift`);
  const buy = page.locator(`${SHOP} .igs-buy`);
  const late = await holdBack(page, 'igs_buy_select');
  await page.locator(`${SHOP} .igs-zone`).nth(1).click();
  await page.locator(`${SHOP} .igs-category`).nth(3).click();
  // Buy, then gift mode on, before the dialog came: no buy dialog. Then a gift, and the mode off: no gift dialog.
  await buy.first().click();
  await late.asked;
  await gift.click();
  await late.release();
  await expect(gift).toHaveClass(/\bactive\b/);
  await expect(page.locator(DIALOGS)).toHaveCount(0);
  await expect(page.locator(NOTICE)).toBeVisible();
  await page.evaluate(() => {
    const at = (selector: string, i: number) => document.querySelector('.rml-in_game_shop')!.shadowRoot!.querySelectorAll<HTMLElement>(selector)[i];
    at('.igs-buy', 0).click();
    at('#igs_gift', 0).click();
  });
  await page.waitForTimeout(500); // loaded already
  await expect(gift).not.toHaveClass(/\bactive\b/);
  await expect(page.locator(WINDOWS)).toHaveCount(1); // the shop alone

  // The question of a purchase ends too.
  await buy.first().click();
  await page.locator('.rml-igs_buy_select .igs-btn').first().click();
  await expect(page.locator('.igs-confirm')).toBeVisible();
  await gift.click();
  await expect(page.locator('.igs-confirm')).toHaveCount(0);
  await expect(page.locator(NOTICE)).toContainText('Choose the package');
  expect(await count(page, 'CashShopItemBuyRequest')).toBe(0);
  await expectNoPageErrors(errors);
});

test('a host banner whose picture is missing gives way to the built-in one', async ({ page }) => {
  const errors = await makeShop(page, { payments: true, banner: { version: 'a1', linkPath: '/home.html' } });
  await page.route('**/api/website/cash-shop-banner/image*', (route) => route.fulfill({ status: 404 }));
  await openShop(page);
  const banner = page.locator(`${SHOP} #igs_banner`);
  await expect(banner).toHaveAttribute('src', BUILT_IN);
  await expect(banner).not.toHaveClass(/\blinked\b/);
  await expect.poll(() => banner.evaluate((e) => (e as HTMLImageElement).naturalWidth)).toBe(152);
  await shot(page, 'host-banner-missing');
  await expectNoPageErrors(errors);
});

test.describe('on a phone', () => {
  test.use({ viewport: { width: 844, height: 390 }, hasTouch: true, isMobile: true });
  test('a tap reaches each button and opens the top-up page', async ({ page, context }) => {
    const errors = await makeShop(page, { payments: true, banner: { version: 'a1', linkPath: '/home.html' } }, 'vi');
    await openShop(page);
    await expect(page.locator(`${SHOP} #igs_charge`)).toBeVisible();
    await shot(page, 'phone-vi');
    const [opened] = await Promise.all([context.waitForEvent('page'), page.locator(`${SHOP} #igs_charge`).tap()]);
    expect(opened.url()).toContain('/topup.html?season=s6');
    await opened.close();
    await page.locator(`${SHOP} #igs_refresh`).tap();
    await points(page, 3);
    await expect(page.locator(NOTICE)).toContainText('Đã cập nhật số dư.');
    await shot(page, 'phone-vi-balance-updated');
    await page.locator(`${NOTICE} .confirm-ok`).tap();
    await page.locator(`${SHOP} #igs_gift`).tap();
    await expect(page.locator(`${SHOP} #igs_gift`)).toHaveClass(/\bactive\b/);
    await expect(page.locator('.rml-tooltip')).toHaveCount(0);
    await expectNoPageErrors(errors);
  });
});
