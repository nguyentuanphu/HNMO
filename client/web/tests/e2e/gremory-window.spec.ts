// HNMO's Season 9 Gremory Case window (Alt+K, F5 61-66): it asks for the list, sends the claim with the reward id and
// auth code, removes a row only when the server says the claim went through, and shows the server's error otherwise.
// The server is replaced by packets fed into the window.
import { test, expect, type Page } from '@playwright/test';

interface Sent { name: string; fields: Record<string, unknown> }
type Win = Window & {
  __sent: Sent[];
  __chat: string[];
  __gremory: { handle(bytes: Uint8Array): boolean; open(): void; isOpen(): boolean };
};

async function feed(page: Page, name: string, payload: unknown): Promise<void> {
  await page.evaluate(async ({ packet, json }) => {
    const { write } = await import('/js/net/packets.js' as string) as { write(group: string, name: string, values: Record<string, unknown>): Uint8Array };
    (window as unknown as Win).__gremory.handle(write('ServerToClient', packet, { Json: json }));
  }, { packet: name, json: JSON.stringify(payload) });
}

const jewel = {
  id: '00112233445566778899aabbccddeeff', auth: 123456, storage: 'character', source: 2, sourceEn: 'Blood Castle', sourceVi: 'Huyết Lâu',
  name: 'Jewel of Bless', group: 14, number: 13, level: 0, durability: 1, bound: false, receivedAtUtc: 1, expiresAtUtc: null,
};
const sword = { ...jewel, id: 'ffeeddccbbaa99887766554433221100', auth: 7, name: 'Short Sword', group: 0, number: 0, level: 9 };

test('the Gremory Case lists, claims on the server and removes a row only on its acknowledgement', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await page.goto('/index.html');
  await page.evaluate(async () => {
    const { GremoryCaseWindow } = await import('/js/ui/s9ExtraWindows.js' as string) as {
      GremoryCaseWindow: new (opts: { send: (n: string, f: Record<string, unknown>) => void; message: (t: string) => void }) => Win['__gremory'];
    };
    const w = window as unknown as Win;
    w.__sent = [];
    w.__chat = [];
    w.__gremory = new GremoryCaseWindow({ send: (n, f) => w.__sent.push({ name: n, fields: { ...f } }), message: (t) => w.__chat.push(t) });
    w.__gremory.open();
  });

  const panel = page.locator('#hnmo-gremory-panel');
  await expect(panel).toBeVisible();
  expect(await page.evaluate(() => (window as unknown as Win).__sent[0].name)).toBe('HnmoGremoryCaseRequest');

  await feed(page, 'HnmoGremoryCaseList', { ok: true, max: 50, rewards: [jewel, sword] });
  await expect(panel.locator('.hnmo-gremory-row')).toHaveCount(2);
  await expect(panel).toContainText('Short Sword +9');

  // A claim sends the id bytes and the auth code; the row stays until the answer.
  await panel.locator(`[data-reward-id="${jewel.id}"] .hnmo-gremory-claim`).click();
  const claim = await page.evaluate(() => {
    const s = (window as unknown as Win).__sent[1];
    return { name: s.name, id: Array.from(s.fields.RewardId as Uint8Array), auth: s.fields.AuthCode };
  });
  expect(claim).toEqual({ name: 'HnmoGremoryCaseClaim', id: [0x00, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88, 0x99, 0xaa, 0xbb, 0xcc, 0xdd, 0xee, 0xff], auth: 123456 });
  await expect(panel.locator('.hnmo-gremory-row')).toHaveCount(2);
  await expect(panel.locator('.hnmo-gremory-claim').first()).toBeDisabled();

  // The server refuses (full bag): the row stays and the message shows.
  await feed(page, 'HnmoGremoryCaseClaimResult', { id: jewel.id, ok: false, error: 'noSpace', message: 'Not enough space in your inventory.' });
  await expect(panel.locator('.hnmo-gremory-row')).toHaveCount(2);
  await expect(panel.locator('#hnmo-gremory-status')).toHaveText('Not enough space in your inventory.');
  expect(await page.evaluate(() => (window as unknown as Win).__chat)).toContain('Not enough space in your inventory.');

  // The server sends the fresh list right after the refusal: the refusal stays shown.
  await feed(page, 'HnmoGremoryCaseList', { ok: true, max: 50, rewards: [jewel, sword] });
  await expect(panel.locator('#hnmo-gremory-status')).toHaveText('Not enough space in your inventory.');

  // The skill cooldown snapshot shares C2 F5 62: it is not read as a failed list.
  await feed(page, 'HnmoGremoryCaseList', { c: [[1, 500, 1000]] });
  await expect(panel.locator('#hnmo-gremory-status')).toHaveText('Not enough space in your inventory.');
  await expect(panel.locator('.hnmo-gremory-row')).toHaveCount(2);

  // A refusal with no list after it, then a refresh the player asks for: the ok list clears it.
  await panel.locator(`[data-reward-id="${jewel.id}"] .hnmo-gremory-claim`).click();
  await feed(page, 'HnmoGremoryCaseClaimResult', { id: jewel.id, ok: false, error: 'noSpace', message: 'Not enough space in your inventory.' });
  await expect(panel.locator('#hnmo-gremory-status')).toHaveText('Not enough space in your inventory.');
  await page.evaluate(() => (window as unknown as Win & { __gremory: { refresh(): void } }).__gremory.refresh());
  await feed(page, 'HnmoGremoryCaseList', { ok: true, max: 50, rewards: [jewel, sword] });
  await expect(panel.locator('#hnmo-gremory-status')).toHaveText('');

  // Claimed: only now does the row go.
  await panel.locator(`[data-reward-id="${jewel.id}"] .hnmo-gremory-claim`).click();
  await feed(page, 'HnmoGremoryCaseClaimResult', { id: jewel.id, ok: true, message: 'You received Jewel of Bless.' });
  await expect(panel.locator('.hnmo-gremory-row')).toHaveCount(1);
  await expect(panel.locator(`[data-reward-id="${jewel.id}"]`)).toHaveCount(0);

  // A new reward landing asks for the list again.
  const before = await page.evaluate(() => (window as unknown as Win).__sent.length);
  await feed(page, 'HnmoGremoryCaseNotice', { storage: 'character', name: 'Jewel of Soul', message: 'Jewel of Soul was put in your Gremory Case.' });
  expect(await page.evaluate((n) => (window as unknown as Win).__sent.slice(n).map((s) => s.name), before)).toEqual(['HnmoGremoryCaseRequest']);
  expect(errors).toEqual([]);
});

async function openWindow(page: Page, claimTimeoutMs: number): Promise<void> {
  await page.goto('/index.html');
  await page.evaluate(async (timeout) => {
    const { GremoryCaseWindow } = await import('/js/ui/s9ExtraWindows.js' as string) as {
      GremoryCaseWindow: new (opts: { send: (n: string, f: Record<string, unknown>) => void; message: (t: string) => void; claimTimeoutMs?: number }) => Win['__gremory'];
    };
    const w = window as unknown as Win;
    w.__sent = [];
    w.__chat = [];
    w.__gremory = new GremoryCaseWindow({ send: (n, f) => w.__sent.push({ name: n, fields: { ...f } }), message: (t) => w.__chat.push(t), claimTimeoutMs: timeout });
    w.__gremory.open();
  }, claimTimeoutMs);
  await feed(page, 'HnmoGremoryCaseList', { ok: true, max: 50, rewards: [jewel, sword] });
}

test('an unanswered claim frees the buttons after the timeout', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await openWindow(page, 300);
  const panel = page.locator('#hnmo-gremory-panel');

  // No answer: after the timeout the window says so, asks for the list again, and the buttons come back.
  await panel.locator(`[data-reward-id="${jewel.id}"] .hnmo-gremory-claim`).click();
  await expect(panel.locator('.hnmo-gremory-claim').first()).toBeDisabled();
  await expect.poll(() => page.evaluate(() => (window as unknown as Win).__sent.map((s) => s.name))).toEqual(['HnmoGremoryCaseRequest', 'HnmoGremoryCaseClaim', 'HnmoGremoryCaseRequest']);
  expect(await page.evaluate(() => (window as unknown as Win).__chat)).toContain('No answer from the server. Check the list and try again.');
  await feed(page, 'HnmoGremoryCaseList', { ok: true, max: 50, rewards: [jewel, sword] });
  await expect(panel.locator('.hnmo-gremory-claim').first()).toBeEnabled();
  expect(errors).toEqual([]);
});

test('a fresh list frees the buttons of a claim still waiting', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await openWindow(page, 600_000);
  const panel = page.locator('#hnmo-gremory-panel');

  await panel.locator(`[data-reward-id="${sword.id}"] .hnmo-gremory-claim`).click();
  await expect(panel.locator('.hnmo-gremory-claim').first()).toBeDisabled();
  await page.evaluate(() => (window as unknown as Win & { __gremory: { refresh(): void } }).__gremory.refresh());
  await feed(page, 'HnmoGremoryCaseList', { ok: true, max: 50, rewards: [jewel, sword] });
  await expect(panel.locator('.hnmo-gremory-claim').first()).toBeEnabled();
  expect(errors).toEqual([]);
});
