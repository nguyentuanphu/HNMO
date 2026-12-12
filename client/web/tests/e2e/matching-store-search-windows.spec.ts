// HNMO's Season 9 Party/Guild Matching window (F5 67-69) and Personal Store Search window (F5 6A-6B): they send the
// commands to the server and show only what the server answers. The server is replaced by packets fed into the windows.
import { test, expect, type Page } from '@playwright/test';

interface Sent { name: string; fields: Record<string, unknown> }
interface Win { handle(bytes: Uint8Array): boolean; open(): void }
type W = Window & { __sent: Sent[]; __chat: string[]; __win: Win; __nearby: { id: number; seller: string; title: string }[]; __opened: number[] };

async function feed(page: Page, name: string, payload: unknown): Promise<void> {
  await page.evaluate(async ({ packet, json }) => {
    const { write } = await import('/js/net/packets.js' as string) as { write(group: string, name: string, values: Record<string, unknown>): Uint8Array };
    (window as unknown as W).__win.handle(write('ServerToClient', packet, { Json: json }));
  }, { packet: name, json: JSON.stringify(payload) });
}

const sentJson = (page: Page) => page.evaluate(() => (window as unknown as W).__sent.map((s) => (typeof s.fields.Json === 'string' ? JSON.parse(s.fields.Json) : s.fields)));

const state = (extra: Record<string, unknown>) => ({
  kind: 'party', action: 'list', ok: true, error: null, message: null, listings: [], myListingId: null, myApplication: null, applicants: [], ...extra,
});

test('the matching window posts, joins and answers applicants through the server only', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await page.goto('/index.html');
  await page.evaluate(async () => {
    const { MatchingWindow } = await import('/js/ui/s9ExtraWindows.js' as string) as {
      MatchingWindow: new (opts: { level: () => number; send: (n: string, f: Record<string, unknown>) => void; message: (t: string) => void }) => Win;
    };
    const w = window as unknown as W;
    w.__sent = [];
    w.__chat = [];
    w.__win = new MatchingWindow({ level: () => 80, send: (n, f) => w.__sent.push({ name: n, fields: { ...f } }), message: (t) => w.__chat.push(t) });
    w.__win.open();
  });
  const panel = page.locator('#hnmo-matching-panel');
  await expect(panel).toBeVisible();
  expect((await sentJson(page))[0]).toMatchObject({ action: 'list', kind: 'party' });

  await feed(page, 'HnmoMatchingState', state({
    listings: [{ id: 3, leader: 'Leader', title: 'Kalima hunt', minLevel: 40, maxLevel: 120, members: 2, maxMembers: 7, guild: null, mine: false }],
  }));
  await expect(panel.locator('.hnmo-match-row')).toHaveCount(1);
  // The party size comes from the server's configuration, not a fixed 5.
  await expect(panel.locator('.hnmo-match-row')).toContainText('2/7');

  // Post: nothing is said until the server's state says the listing is there.
  await panel.locator('#hnmo-match-title').fill('Need an elf');
  await panel.locator('#hnmo-match-post').click();
  expect((await sentJson(page)).at(-1)).toMatchObject({ action: 'post', kind: 'party', title: 'Need an elf', minLevel: 30, maxLevel: 130 });
  expect(await page.evaluate(() => (window as unknown as W).__chat)).toEqual([]);
  await feed(page, 'HnmoMatchingState', state({ action: 'post', ok: false, error: 'notLeader', message: 'Only a party master can post.' }));
  await expect(panel.locator('#hnmo-match-status')).toHaveText('Only a party master can post.');
  await feed(page, 'HnmoMatchingState', state({
    action: 'post', myListingId: 4,
    listings: [{ id: 4, leader: 'Me', title: 'Need an elf', minLevel: 30, maxLevel: 130, members: 1, guild: null, mine: true }],
    applicants: [{ name: 'Elfie', level: 70, class: 'Muse Elf' }],
  }));
  expect(await page.evaluate(() => (window as unknown as W).__chat)).toContain('Your listing is on the board.');
  await panel.locator('.hnmo-match-applicant[data-name="Elfie"] button', { hasText: 'Accept' }).click();
  expect((await sentJson(page)).at(-1)).toMatchObject({ action: 'accept', name: 'Elfie' });

  // Join another listing.
  await feed(page, 'HnmoMatchingState', state({
    listings: [{ id: 3, leader: 'Leader', title: 'Kalima hunt', minLevel: 40, maxLevel: 120, members: 2, guild: null, mine: false }],
  }));
  await panel.locator('[data-listing-id="3"] .hnmo-match-join').click();
  expect((await sentJson(page)).at(-1)).toMatchObject({ action: 'join', id: 3 });

  // A notice is shown and the list asked for again.
  const before = (await sentJson(page)).length;
  await page.evaluate(async () => {
    const { write } = await import('/js/net/packets.js' as string) as { write(group: string, name: string, values: Record<string, unknown>): Uint8Array };
    (window as unknown as W).__win.handle(write('ServerToClient', 'HnmoMatchingNotice', { Json: JSON.stringify({ kind: 'party', event: 'accepted', name: 'Leader', message: 'Leader accepted you into the party.' }) }));
  });
  expect(await page.evaluate(() => (window as unknown as W).__chat)).toContain('Leader accepted you into the party.');
  expect((await sentJson(page)).slice(before)).toEqual([expect.objectContaining({ action: 'list' })]);
  expect(errors).toEqual([]);
});

test('the store search window asks the server and lets the player open only a store in view', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await page.goto('/index.html');
  await page.evaluate(async () => {
    const { StoreSearchWindow } = await import('/js/ui/s9ExtraWindows.js' as string) as {
      StoreSearchWindow: new (opts: { nearbyStores: () => W['__nearby']; openStore: (id: number) => void; send: (n: string, f: Record<string, unknown>) => void }) => Win;
    };
    const w = window as unknown as W;
    w.__sent = [];
    w.__opened = [];
    w.__nearby = [{ id: 21, seller: 'Near', title: 'Near shop' }];
    w.__win = new StoreSearchWindow({ nearbyStores: () => w.__nearby, openStore: (id) => w.__opened.push(id), send: (n, f) => w.__sent.push({ name: n, fields: { ...f } }) });
    w.__win.open();
  });
  const panel = page.locator('#hnmo-store-search-panel');
  await expect(panel).toBeVisible();

  await panel.locator('#hnmo-store-query').fill('b');
  await panel.locator('#hnmo-store-refresh').click();
  await expect(panel.locator('#hnmo-store-status')).toHaveText('Type at least 2 characters.');
  expect(await page.evaluate(() => (window as unknown as W).__sent)).toEqual([]);

  await panel.locator('#hnmo-store-query').fill('bless');
  await panel.locator('#hnmo-store-refresh').click();
  expect(await page.evaluate(() => (window as unknown as W).__sent)).toEqual([{ name: 'HnmoStoreSearchRequest', fields: { Query: 'bless' } }]);

  const hit = { group: 14, number: 13, level: 0, durability: 1, excellent: false, currency: 'Zen', map: 0, mapName: 'Lorencia', x: 130, y: 120, store: 'Shop', name: 'Jewel of Bless' };
  await feed(page, 'HnmoStoreSearchResult', {
    query: 'bless', ok: true, error: null, message: null, total: 2, truncated: false,
    results: [{ ...hit, seller: 'Near', sellerId: 21, price: 1000000 }, { ...hit, seller: 'Far', sellerId: 99, price: 900000, mapName: 'Devias' }],
  });
  await expect(panel.locator('.hnmo-store-hit')).toHaveCount(2);
  await expect(panel.locator('.hnmo-store-hit').nth(1)).toContainText('Walk there to buy');
  await panel.locator('.hnmo-store-hit').nth(0).locator('button', { hasText: 'Inspect' }).click();
  expect(await page.evaluate(() => (window as unknown as W).__opened)).toEqual([21]);
  expect(errors).toEqual([]);
});
