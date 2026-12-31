// "Hide windows" on a phone (ui/windowFold.ts): the open windows go out of sight and come back with the same content;
// a window somebody waits for (shop, trade, vault, a question) is never put away.
import { test, expect, type Page } from '@playwright/test';

interface FoldWindow { __fold: {
  inventory: { openWindow: number | null };
  items: { toggle(): Promise<void>; syncVault(): Promise<void>; closeAll(): void; bag: { isOpen: boolean }; picked: { source: unknown } };
  modal: { open(): void; close(): void; body: HTMLElement };
  shop: number; vault: number; dropped: number;
} }

async function setUp(page: Page, season: string): Promise<void> {
  await page.goto(`/index.html?devlogin=1${season === 's6' ? '' : `&season=${season}`}`);
  await page.evaluate(async () => {
    const js = '/js';
    const { Chat } = await import(`${js}/game/chat.js`);
    const { MobileHud } = await import(`${js}/ui/mobileHud.js`);
    const { Inventory, NpcWindow } = await import(`${js}/game/inventory.js`);
    const { ItemWindows } = await import(`${js}/ui/itemWindows.js`);
    const { HnmoModalPanel } = await import(`${js}/ui/hnmoPanel.js`);
    const { installWindowFold } = await import(`${js}/ui/windowFold.js`);
    const login = document.getElementById('login');
    if (login) login.hidden = true;
    const noAction = () => undefined;
    const hud = new MobileHud(new Proxy({ chat: new Chat() }, { get: (target, key) => key in target ? target[key as 'chat'] : noAction }));
    hud.setMode('modern');
    hud.setInWorld(true);
    for (const id of ['touchBar', 'touchFight']) document.getElementById(id)?.classList.add('shown');
    installWindowFold(() => document.body.classList.contains('hnmo-modern-hud'));
    const inventory = new Inventory({ onPacket: () => noAction, send: noAction }, { money: 4321 });
    const fold = { inventory, shop: NpcWindow.MERCHANT, vault: NpcWindow.VAULT, dropped: 0 } as unknown as FoldWindow['__fold'];
    const items = new ItemWindows({ inventory, groundCell: () => { fold.dropped++; return null; } });
    const modal = new HnmoModalPanel('hnmoTimetable', 'Events');
    const field = document.createElement('input');
    field.id = 'foldField';
    modal.body.append(field);
    Object.assign(fold, { items, modal });
    (window as unknown as FoldWindow).__fold = fold;
  });
}

const button = (page: Page) => page.locator('#windowFold');
// The host has no size of its own; its panel is what the player sees.
const bag = (page: Page) => page.locator('.rml-my_inventory #panel');
const bagHost = (page: Page) => page.locator('.rml-my_inventory');

for (const season of ['s6', 's9', 'classic', 'arena']) {
  for (const viewport of [{ width: 844, height: 390 }, { width: 667, height: 375 }]) {
    test(`the bag is put away and comes back as it was (${season} ${viewport.width}x${viewport.height})`, async ({ browser }) => {
      const context = await browser.newContext({ viewport, hasTouch: true, isMobile: true });
      const page = await context.newPage();
      const errors: string[] = [];
      page.on('pageerror', (error) => errors.push(error.message));
      await setUp(page, season);
      await expect(button(page)).toBeHidden();
      await page.evaluate(() => (window as unknown as FoldWindow).__fold.items.toggle());
      await expect(button(page)).toBeVisible();
      await expect(page.locator('#touchFight')).toBeHidden();
      const size = (await button(page).boundingBox())!;
      expect(size.width).toBeGreaterThanOrEqual(44);
      expect(size.height).toBeGreaterThanOrEqual(44);
      expect((await button(page).textContent())?.trim()).toBe('');
      await expect(button(page)).toHaveAttribute('aria-label', /Hide windows|Thu cửa sổ/);
      await expect(button(page)).toHaveClass(/\bpointing-right\b/);
      const before = await bagHost(page).evaluate((host) => { host.dataset.same = 'yes'; return host.shadowRoot!.textContent; });

      await button(page).tap();
      await expect(bag(page)).toBeHidden();
      await expect(button(page)).toHaveAttribute('aria-label', /Show windows|Mở cửa sổ/);
      await expect(button(page)).toHaveClass(/\bpointing-left\b/);
      await expect(page.locator('#touchFight .fight')).toBeVisible();
      await page.waitForTimeout(100);
      // After folding, the arrow must NOT touch any visible HUD button once the HUD returns.
      const overlaps = await page.evaluate(() => {
        const fold = document.getElementById('windowFold');
        if (!fold) return ['missing #windowFold'];
        const r = fold.getBoundingClientRect();
        const hits: string[] = [];
        for (const el of document.querySelectorAll('#mobileHud button, #touchFight button, #touchBar button')) {
          const style = getComputedStyle(el);
          if (style.display === 'none' || style.visibility === 'hidden' || style.opacity === '0') continue;
          const b = el.getBoundingClientRect();
          if (b.width <= 0 || b.height <= 0) continue;
          if (!(r.right <= b.left || r.left >= b.right || r.bottom <= b.top || r.top >= b.bottom)) {
            hits.push(el.id || el.className || el.textContent?.trim() || 'button');
          }
        }
        return hits;
      });
      expect(overlaps).toEqual([]);
      expect(await page.evaluate(() => (window as unknown as FoldWindow).__fold.items.bag.isOpen)).toBe(true);

      await button(page).tap();
      await expect(bag(page)).toBeVisible();
      expect(await bagHost(page).evaluate((host) => [host.dataset.same, host.shadowRoot!.textContent])).toEqual(['yes', before]);
      await page.evaluate(() => (window as unknown as FoldWindow).__fold.items.closeAll());
      await expect(button(page)).toBeHidden();
      expect(errors).toEqual([]);
      await context.close();
    });
  }
}

test('typed text stays, the key of a put-away window shows it, and another window brings it back', async ({ browser }) => {
  const context = await browser.newContext({ viewport: { width: 844, height: 390 }, hasTouch: true, isMobile: true });
  const page = await context.newPage();
  await setUp(page, 's6');
  await page.evaluate(() => (window as unknown as FoldWindow).__fold.modal.open());
  await page.locator('#foldField').fill('half a word');
  await button(page).tap();
  await expect(page.locator('#foldField')).toBeHidden();
  await expect(page.locator('#touchFight .fight')).toBeVisible();
  await button(page).tap();
  await expect(page.locator('#foldField')).toHaveValue('half a word');
  await page.evaluate(() => (window as unknown as FoldWindow).__fold.modal.close());

  const pressBag = () => page.evaluate(() => { document.body.dispatchEvent(new KeyboardEvent('keydown', { key: 'i', bubbles: true, cancelable: true })); });
  await pressBag();
  await expect(bag(page)).toBeVisible();
  await button(page).tap();
  await expect(bag(page)).toBeHidden();
  await pressBag();
  await expect(bag(page)).toBeVisible();

  await button(page).tap();
  await expect(bag(page)).toBeHidden();
  await page.evaluate(() => (window as unknown as FoldWindow).__fold.modal.open());
  await expect(bag(page)).toBeVisible();

  // The computer's controls were chosen meanwhile: nothing stays out of sight without a button.
  await button(page).tap();
  await expect(bag(page)).toBeHidden();
  await page.evaluate(() => document.body.classList.remove('hnmo-modern-hud'));
  await expect(bag(page)).toBeVisible();
  await expect(button(page)).toBeHidden();
  await context.close();
});

test('a shop and the vault stay, and they bring a put-away bag back', async ({ browser }) => {
  const context = await browser.newContext({ viewport: { width: 844, height: 390 }, hasTouch: true, isMobile: true });
  const page = await context.newPage();
  await setUp(page, 's6');
  for (const [kind, name] of [['shop', 'npc_shop'], ['vault', 'storage']] as const) {
    await page.evaluate(() => (window as unknown as FoldWindow).__fold.items.toggle());
    await button(page).tap();
    await expect(bag(page)).toBeHidden();
    await page.evaluate((which) => {
      const fold = (window as unknown as FoldWindow).__fold;
      fold.inventory.openWindow = fold[which];
      return fold.items.syncVault();
    }, kind);
    await expect(page.locator(`.rml-${name} #panel`)).toBeVisible();
    await expect(bag(page)).toBeVisible();
    await expect(button(page)).toBeHidden();
    // Nothing is put away by the event of the button either.
    await page.evaluate(async () => (await import('/js/ui/windowFold.js' as string)).foldWindows());
    await expect(page.locator(`.rml-${name} #panel`)).toBeVisible();
    await page.evaluate(() => {
      const fold = (window as unknown as FoldWindow).__fold;
      fold.inventory.openWindow = null;
      fold.items.closeAll();
    });
    await expect(bag(page)).toHaveCount(0);
  }
  await context.close();
});

test('the button lies beside the windows and the controls, not over them', async ({ browser }) => {
  for (const viewport of [{ width: 844, height: 390 }, { width: 667, height: 375 }]) {
    const context = await browser.newContext({ viewport, hasTouch: true, isMobile: true });
    const page = await context.newPage();
    await setUp(page, 's6');
    const covered = (selector: string) => page.evaluate((parts) => {
      const own = document.getElementById('windowFold')!.getBoundingClientRect();
      const panels = [...document.querySelectorAll('.rml-document')].flatMap((host) => [...host.shadowRoot!.querySelectorAll('#panel')]);
      return [...panels, ...document.querySelectorAll(parts)].filter((part) => {
        const box = part.getBoundingClientRect();
        return box.width > 0 && own.width > 0 && own.left < box.right && own.right > box.left && own.top < box.bottom && own.bottom > box.top;
      }).map((part) => part.id || part.className);
    }, selector);
    await page.evaluate(async () => {
      const { openDocument } = await import('/js/ui/rml.js' as string);
      const model = new Proxy({}, { get: (_target, key) => (key === 'text_px' ? 12 : typeof key === 'string' && /lines|members|rows/.test(key) ? [] : '') });
      await (window as unknown as FoldWindow).__fold.items.toggle();
      await openDocument('party_info', model, { parent: document.body });
    });
    await expect(button(page)).toBeVisible();
    await expect.poll(() => covered('.hnmo-none')).toEqual([]);
    await button(page).tap();
    await expect(page.locator('#touchFight .fight')).toBeVisible();
    await expect.poll(() => covered('#mobileHud button, .mh-stick, .mh-buffs, .mh-hero, .mh-minimap, .mh-chat, #touchFight button, #touchBar button, #loading')).toEqual([]);
    await context.close();
  }
});

test('the short line of text lies below the bar of the target, with the row open and folded', async ({ browser }) => {
  const context = await browser.newContext({ viewport: { width: 844, height: 390 }, hasTouch: true, isMobile: true });
  const page = await context.newPage();
  await setUp(page, 's6');
  for (const folded of [true, false]) {
    const gap = await page.evaluate((row) => {
      document.getElementById('mobileHud')!.classList.toggle('mh-row-folded', row);
      const bar = document.querySelector<HTMLElement>('.mh-targetbar')!;
      bar.hidden = false;
      return document.getElementById('loading')!.getBoundingClientRect().top - bar.getBoundingClientRect().bottom;
    }, folded);
    expect(gap).toBeGreaterThanOrEqual(2);
  }
  await context.close();
});

test('windows somebody waits for are not in the list; on a computer there is no button', async ({ page }) => {
  await setUp(page, 's6');
  const kept = await page.evaluate(async () => {
    const { canFold } = await import('/js/ui/windowFold.js' as string);
    const element = (id: string, name: string) => { const e = document.createElement('div'); if (id) e.id = id; e.className = name; return e; };
    const stay = [
      ...['trade', 'storage', 'npc_shop', 'my_shop', 'purchase_shop', 'mix_inventory', 'in_game_shop', 'generic_confirm_dialog', 'generic_menu_dialog',
        'message_box_view', 'npc_quest', 'npc_dialogue', 'guild_make', 'blood_castle_enter', 'devil_square_enter', 'kanturu_enter', 'reconnect_dialog', 'sys_menu', 'window_menu']
        .map((name) => element('', `rml-document rml-${name}`)),
      ...['hnmo-market-panel', 'hnmo-escrow-panel', 'hnmo-jewel-bank-panel', 'hnmo-leftovers-panel', 'hnmo-store-search-panel', 'hnmo-rummy-panel', 'hnmo-gremory-panel', 'hnmo-teleport-npc-panel']
        .map((id) => element(id, 'hnmo-panel-backdrop')),
      element('mobileHudSheet', ''), element('someNewWindow', 'hnmo-modal'),
    ];
    const own = element('', 'rml-document rml-my_inventory');
    return { none: canFold([]), own: canFold([own]), wrong: stay.filter((e) => canFold([e]) || canFold([own, e])).map((e) => e.id || e.className) };
  });
  expect(kept).toEqual({ none: false, own: true, wrong: [] });
  await page.evaluate(async () => {
    document.body.classList.remove('hnmo-modern-hud');
    await (window as unknown as FoldWindow).__fold.items.toggle();
  });
  await expect(bag(page)).toBeVisible();
  await expect(button(page)).toBeHidden();
});

test('the button does not show over a window which just opened', async ({ browser }) => {
  const context = await browser.newContext({ viewport: { width: 1024, height: 768 }, hasTouch: true, isMobile: true });
  const page = await context.newPage();
  await setUp(page, 's6');
  const seen = await page.evaluate(async () => {
    const js = '/js';
    const { MoveWindow } = await import(`${js}/ui/moveWindow.js`);
    const move = new MoveWindow({ check: () => ({ level: 400, classIndex: 0, money: 1e9, outlaw: false }), warp: () => undefined });
    const fold = document.getElementById('windowFold')!;
    const bar = () => document.querySelector('.rml-move_command')!.shadowRoot!.querySelector('#close_bar')!.getBoundingClientRect();
    const covers = () => {
      const { left, top, right, bottom } = fold.getBoundingClientRect();
      const box = bar();
      return fold.checkVisibility({ visibilityProperty: true }) && left < box.right && right > box.left && top < box.bottom && bottom > box.top;
    };
    await move.open();
    const { left, top } = bar();
    move.close();
    // Where the button stood for the window before.
    Object.assign(fold.style, { left: `${left + 40}px`, top: `${top - 10}px` });
    fold.dataset.placed = 'true';
    const covered: boolean[] = [];
    await move.open();
    for (let frame = 0; frame < 20; frame++) {
      covered.push(covers());
      await new Promise(requestAnimationFrame);
    }
    return covered;
  });
  expect(seen).not.toContain(true);
  await expect(button(page)).toBeVisible();
  await context.close();
});
