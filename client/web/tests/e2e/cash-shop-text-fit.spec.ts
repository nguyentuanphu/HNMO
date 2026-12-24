// The cash shop's texts stay in their boxes and in line (owner, 2026-12-22), on a desktop and a phone, in English and
// Vietnamese. The real window is opened without a game server; each text is measured as the browser drew it.
import path from 'node:path';
import { test, expect, type Page } from '@playwright/test';

interface Shop { toggle(): Promise<void>; selectZone(i: number): void; selectCategory(i: number): void; buyPackage(i: number): void; igs?: never;
  zones: unknown[]; categories: unknown[]; displayPackages: { name: string; description: string; priceCount: number; giftFlag: number }[]; closeDialog(): void }
type Win = Window & { __shop: Shop; __feed(name: string, values: Record<string, unknown>): void };
interface Fault { what: string; text: string; by: string }

const SHOP = '.rml-in_game_shop';
const SIZES = { desktop: { width: 1280, height: 720 }, phone: { width: 844, height: 390 } };

async function openShop(page: Page, language: string): Promise<void> {
  await page.route('**/topup/info*', (route) => route.fulfill({ json: { enabled: true } }));
  await page.route('**/api/website/cash-shop-banner', (route) => route.fulfill({ json: { hasCustomBanner: false, version: '', linkPath: '' } }));
  await page.goto('/index.html');
  await page.evaluate(async (language) => {
    const load = (file: string) => import(`/js/${file}` as string);
    const { CashShop } = await load('ui/cashShop.js') as { CashShop: new (options: unknown) => Shop };
    const { write } = await load('net/packets.js') as { write(group: string, name: string, values: Record<string, unknown>): Uint8Array };
    await (await load('game/items.js') as { loadItemCatalog(): Promise<void> }).loadItemCatalog().catch(() => undefined);
    await (await load('i18n.js') as { setLanguage(code: string): Promise<void> }).setLanguage(language);
    for (const element of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) element.style.display = 'none';
    const w = window as unknown as Win;
    const listeners: ((bytes: Uint8Array) => void)[] = [];
    w.__feed = (name, values) => { const bytes = write('ServerToClient', name, values); listeners.forEach((listener) => listener(bytes)); };
    w.__shop = new CashShop({ connection: { send: () => undefined, onPacket: (listener: (bytes: Uint8Array) => void) => { listeners.push(listener); return () => undefined; } },
      heroName: 'Hero', safeZone: () => true, realm: () => 's6' });
    w.__feed('CashShopScriptVersion', { SaleZone: 512, Year: 2012, YearId: 84 });
    await w.__shop.toggle();
    w.__feed('CashShopOpenStateResponse', { IsAllowed: true });
  }, language);
  await expect(page.locator(`${SHOP} #panel`)).toBeVisible();
  await page.evaluate(() => (window as unknown as Win).__feed('CashShopPointInfo', { WCoinC: 1234567, WCoinP: 850, GoblinPoints: 1200 }));
  await page.evaluate(() => document.fonts.ready);
}

/** The texts which leave their box, by how much (screen pixels). `room`: [selector, box in the panel's units]. */
const faults = (page: Page) => page.evaluate((shop) => {
  const root = document.querySelector(shop)!.shadowRoot!;
  const panel = root.querySelector('#panel')!.getBoundingClientRect();
  const scale = panel.width / 640;
  const found: { what: string; text: string; by: string }[] = [];
  const drawn = (element: Element): DOMRect => { const range = document.createRange(); range.selectNodeContents(element); return range.getBoundingClientRect(); };
  const check = (selector: string, side: number, band?: [number, number]): void => {
    for (const element of root.querySelectorAll(selector)) {
      const text = element.textContent ?? '';
      if (!text || element.getClientRects().length === 0) continue;
      const t = drawn(element), box = element.parentElement!.getBoundingClientRect();
      const over = Math.max(box.left + side * scale - t.left, t.right - (box.right - side * scale));
      if (over > 0.6) found.push({ what: `${selector} leaves its box`, text, by: over.toFixed(1) });
      const off = Math.abs((t.left + t.right) / 2 - (box.left + box.right) / 2);
      if (off > 2 * scale) found.push({ what: `${selector} isn't centred`, text, by: off.toFixed(1) });
      if (band) { // the art's lines, as units from the top of the 121-unit cell or of the panel
        const top = element.closest('.igs-package')?.getBoundingClientRect().top ?? panel.top;
        const off = Math.abs((t.top + t.bottom) / 2 - (top + (band[0] + band[1]) / 2 * scale));
        if (off > 1.2 * scale) found.push({ what: `${selector} isn't in the middle of its band`, text, by: off.toFixed(1) });
      }
    }
  };
  check('.igs-zone-label', 7.5);
  check('.igs-category-label', 7);
  check('.igs-package-name .sharp-text', 3, [34, 51]);
  check('.igs-package-price .sharp-text', 3, [108, 122]);
  check('.igs-storage-tab-label', 3);
  check('.igs-storage-header .sharp-text', 0, [230, 244]);
  check('.igs-btn-label', 3);
  for (const row of root.querySelectorAll('.igs-wallet-row')) {
    const label = row.querySelector('.igs-wallet-label')!, value = row.querySelector('.igs-wallet-value')!;
    const over = drawn(label).right + 2 - drawn(value).left;
    if (over > 0) found.push({ what: 'a balance runs into its label', text: `${label.textContent} ${value.textContent}`, by: over.toFixed(1) });
  }
  return found;
}, SHOP) as Promise<Fault[]>;

/** The shop's own words, which are never cut. */
const words = (page: Page) => page.locator(SHOP).evaluate((host) => [...host.shadowRoot!.querySelectorAll(
  '.igs-zone-label, .igs-category-label, .igs-storage-tab-label, .igs-storage-header .sharp-text, .igs-wallet-label, .igs-wallet-value, .igs-btn-label')]
  .filter((e) => e.getClientRects().length > 0).map((e) => (e.textContent ?? '').trim()));

for (const [size, viewport] of Object.entries(SIZES)) {
  // A phone draws three pixels for one: at one for one its small letters would be rounded to wider whole pixels.
  test.describe(size, () => {
  test.use({ viewport, deviceScaleFactor: size === 'phone' ? 3 : 1 });
  for (const language of ['en', 'vi']) {
    test(`${size}, ${language}: every text is in its box, in line and whole`, async ({ page }) => {
      await openShop(page, language);
      const shot = async (name: string): Promise<void> => {
        if (!process.env.SHOTS_DIR) return;
        await page.waitForTimeout(1_500);
        await page.screenshot({ path: path.join(process.env.SHOTS_DIR, `fit-${size}-${language}-${name}.png`) });
      };
      await page.waitForTimeout(300);
      await shot('shop');
      const all: Fault[] = [];
      const zones = await page.evaluate(() => (window as unknown as Win).__shop.zones.length);
      for (let zone = 0; zone < zones; zone++) {
        await page.evaluate((i) => (window as unknown as Win).__shop.selectZone(i), zone);
        const categories = await page.evaluate(() => (window as unknown as Win).__shop.categories.length);
        for (let category = 0; category < categories; category++) {
          await page.evaluate((i) => (window as unknown as Win).__shop.selectCategory(i), category);
          await page.evaluate(() => new Promise((resolve) => requestAnimationFrame(() => requestAnimationFrame(resolve))));
          all.push(...await faults(page));
        }
      }
      expect(all).toEqual([]);
      const shown = await words(page);
      expect(shown.filter((word) => word.endsWith('..'))).toEqual([]);
      await expect(page.locator(`${SHOP} #igs_character`)).toHaveText('Hero'); // a name is never translated
      if (language === 'vi') {
        for (const english of ['Accessory', 'Equipment', 'Ticket', 'Goblin Point', 'Goblin Points :', 'Gift Inventory', 'Duration', 'Storage']) expect(shown).not.toContain(english);
        // Back to English while the shop is open: nothing stays Vietnamese.
        await page.evaluate(async () => { await (await import('/js/i18n.js' as string) as { setLanguage(code: string): Promise<void> }).setLanguage('en'); });
        await expect.poll(async () => (await words(page)).join('|')).toContain('Storage|');
        expect(await faults(page)).toEqual([]);
      }
    });

    test(`${size}, ${language}: the storage's names and durations stay in their columns`, async ({ page }) => {
      await openShop(page, language);
      const rows = await page.evaluate(async (shop) => {
        interface Product { name: string; seq: number }
        const w = (window as unknown as { __shop: { script: { products: Map<number, Product[]> }; storagePageCount: number; selectedStorageIndex: number; addStorageItem(entry: unknown): void } }).__shop;
        const names = ['Scroll of Wrath-P', 'Chaos Card  Mini_3', 'Scroll of Expansion of Wizardry_P', '[[Gold Channel Ticket_30 Day]]', 'Damage Reflection Parchment_P', '105 Goblin Point'];
        const products = [...w.script.products.values()].flat();
        w.storagePageCount = names.length;
        w.selectedStorageIndex = 1;
        for (const name of names) w.addStorageItem({ type: 'P', productSeq: products.find((p) => p.name.trim() === name)!.seq, priceSeq: 0, storageSeq: 1, storageItemSeq: 1, groupCode: 0, cashPoint: 0, sender: '', message: '' });
        await new Promise((resolve) => requestAnimationFrame(() => requestAnimationFrame(resolve)));
        const drawn = (element: Element): DOMRect => { const range = document.createRange(); range.selectNodeContents(element); return range.getBoundingClientRect(); };
        return [...document.querySelector(shop)!.shadowRoot!.querySelectorAll('.igs-row')].map((row) => {
          const box = row.getBoundingClientRect(), name = row.querySelector('.igs-cell-name')!, period = row.querySelector('.igs-cell-period')!;
          return { name: name.textContent!, period: period.textContent!, gap: drawn(period).left - drawn(name).right, over: Math.max(drawn(period).right - box.right, box.left - drawn(name).left),
            off: Math.max(...[name, period].map((cell) => Math.abs((drawn(cell).top + drawn(cell).bottom - box.top - box.bottom) / 2))) };
        });
      }, SHOP);
      if (process.env.SHOTS_DIR) await page.screenshot({ path: path.join(process.env.SHOTS_DIR, `fit-${size}-${language}-storage.png`) });
      expect(rows).toHaveLength(6);
      expect(rows.filter((row) => row.gap < 0 || row.over > 0.6 || row.off > 1 || row.period.endsWith('..'))).toEqual([]);
      expect(rows[3].period).toBe(language === 'vi' ? '30 Ngày' : '30 Day');
    });

    test(`${size}, ${language}: the option window's description ends above the options`, async ({ page }) => {
      await openShop(page, language);
      await page.evaluate(() => {
        const shop = (window as unknown as Win).__shop;
        shop.selectZone(1); shop.selectCategory(3);
        shop.buyPackage(shop.displayPackages.findIndex((p) => p.priceCount > 1));
      });
      const dialog = page.locator('.rml-igs_buy_select');
      await expect(dialog.locator('.igs-option').first()).toBeVisible();
      await page.waitForTimeout(300);
      if (process.env.SHOTS_DIR) { await page.waitForTimeout(1_500); await page.screenshot({ path: path.join(process.env.SHOTS_DIR, `fit-${size}-${language}-options.png`) }); }
      const [bottom, top, details] = await dialog.evaluate((host) => {
        const root = host.shadowRoot!;
        const range = document.createRange();
        const lines = [...root.querySelectorAll('.igs-description-line .sharp-text')].filter((e) => e.textContent);
        range.selectNodeContents(lines[lines.length - 1]);
        const area = root.querySelector('#igs_description')!;
        return [area.scrollHeight > area.clientHeight + 1 ? Infinity : range.getBoundingClientRect().bottom, root.querySelector('#igs_option_list')!.getBoundingClientRect().top,
          [...root.querySelectorAll('.igs-option-detail')].map((e) => e.textContent)] as const;
      });
      expect(bottom).toBeLessThanOrEqual(top);
      const cut = await dialog.evaluate((host) => {
        const root = host.shadowRoot!;
        const out = [...root.querySelectorAll('.sharp-text')].filter((e) => e.getClientRects().length > 0 && e.textContent!.endsWith('..')).map((e) => e.textContent);
        for (const button of root.querySelectorAll('.igs-btn')) {
          const text = button.querySelector('.igs-btn-label')!; const range = document.createRange(); range.selectNodeContents(text);
          const t = range.getBoundingClientRect(), b = button.getBoundingClientRect();
          if (t.left < b.left + 2 || t.right > b.right - 2) out.push(`${text.textContent} leaves its button`);
        }
        return out;
      });
      expect(cut).toEqual([]);
      expect(details[0]).toBe(language === 'vi' ? 'Thời gian: 1 Ngày' : 'Duration: 1 Day');
    });

    test(`${size}, ${language}: the one-price window of every package holds its texts`, async ({ page }) => {
      test.setTimeout(120_000);
      await openShop(page, language);
      const { seen, found } = await page.evaluate(async () => {
        const shop = (window as unknown as Win).__shop;
        const wait = (ms: number) => new Promise((resolve) => setTimeout(resolve, ms));
        const drawn = (element: Element): DOMRect => { const range = document.createRange(); range.selectNodeContents(element); return range.getBoundingClientRect(); };
        const seen = new Set<string>(), found: string[] = [];
        for (let zone = 0; zone < shop.zones.length; zone++) {
          shop.selectZone(zone);
          for (let category = 0; category < shop.categories.length; category++) {
            shop.selectCategory(category);
            for (const [i, pack] of shop.displayPackages.entries()) {
              if (pack.priceCount > 1 || seen.has(pack.name + pack.description)) continue;
              seen.add(pack.name + pack.description);
              shop.buyPackage(i);
              let root: ShadowRoot | null = null;
              for (let tries = 0; tries < 80 && !root?.querySelector('#igs_price'); tries++) { await wait(25); root = document.querySelector('.rml-igs_buy_package')?.shadowRoot ?? null; }
              if (!root) { found.push(`${pack.name}: no window`); continue; }
              await wait(30);
              const area = root.querySelector('#igs_package_info')!, box = area.getBoundingClientRect(), panel = root.querySelector('#panel')!.getBoundingClientRect();
              for (const line of root.querySelectorAll('.igs-line')) if (line.textContent && drawn(line).right > box.right) found.push(`${pack.name}: "${line.textContent}" leaves its box`);
              area.scrollTop = area.scrollHeight; // what doesn't fit can be scrolled to
              const last = [...root.querySelectorAll('.igs-line')].pop();
              if (last && drawn(last).bottom > box.bottom + 2) found.push(`${pack.name}: the last line stays hidden`);
              const long = root.querySelector('.igs-long-name');
              if (long && (drawn(long).bottom > box.top + 1 || drawn(long).top < root.querySelector('#igs_item_box')!.getBoundingClientRect().bottom - 1)) found.push(`${pack.name}: the name's two lines need more room`);
              for (const id of [long ? '.igs-long-name' : '#igs_name .sharp-text', '#igs_price']) {
                const text = root.querySelector(id)!, rect = drawn(text);
                if (text.textContent!.endsWith('..')) found.push(`${pack.name}: ${id} is cut: ${text.textContent}`);
                if (rect.left < panel.left + 4 || rect.right > panel.right - 4) found.push(`${pack.name}: ${id} leaves the window`);
              }
              const price = drawn(root.querySelector('#igs_price')!), unit = panel.height / 291;
              if (Math.abs((price.top + price.bottom) / 2 - (panel.top + 231.5 * unit)) > 1.5 * unit) found.push(`${pack.name}: the price isn't in the middle of its band`);
              shop.closeDialog();
            }
          }
        }
        return { seen: seen.size, found };
      });
      expect(found).toEqual([]);
      expect(seen).toBeGreaterThan(50);
    });
  }
  });
}
