// Confirm boxes asked while one is open wait in a queue (gameDialogs.ts, as on the desktop). The next box reuses the
// open document: opening another one left a second box in the page for good, on top of the one in use, where it caught
// the clicks meant for its OK button (the trade question and the vault zen box of trade.spec.ts and
// small-ui-feedback.spec.ts waited behind such a pair).
import { test, expect } from '@playwright/test';

interface Late { __answers: unknown[]; __dialogs: { showConfirm(config: object): Promise<{ button: string }>; dismissConfirm(tag: string): void; showMenu(config: object): Promise<number | null> } }

type Dialogs = { showConfirm(config: { lines: string[]; tag?: string; showCancel?: boolean }): Promise<{ button: string }> };

test('queued confirm boxes share one document and each OK button takes its click', async ({ page }) => {
  test.setTimeout(2 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  await page.goto('/index.html');

  await page.evaluate(async () => {
    const dialogs = await import('/js/ui/gameDialogs.js' as string) as Dialogs;
    const w = window as unknown as { __answers: string[] };
    w.__answers = [];
    for (const tag of ['first-box', 'second-box', 'third-box']) {
      void dialogs.showConfirm({ lines: [tag], tag, showCancel: true }).then((a) => w.__answers.push(`${tag}:${a.button}`));
    }
  });

  const boxes = page.locator('.rml-generic_confirm_dialog');
  await expect(page.locator('.first-box')).toBeVisible({ timeout: 30_000 });
  await page.locator('.first-box .confirm-ok').click();
  await expect(page.locator('.second-box')).toBeVisible({ timeout: 30_000 });
  expect(await boxes.count(), 'one box document while the queue goes on').toBe(1);
  await page.locator('.second-box .confirm-ok').click({ timeout: 10_000 });
  await expect(page.locator('.third-box')).toBeVisible({ timeout: 30_000 });
  expect(await boxes.count()).toBe(1);
  await page.locator('.third-box .confirm-cancel').click({ timeout: 10_000 });
  await expect(boxes).toHaveCount(0);

  expect(await page.evaluate(() => (window as unknown as { __answers: string[] }).__answers))
    .toEqual(['first-box:primary', 'second-box:primary', 'third-box:cancel']);
  expect(errors).toEqual([]);
});

// A box dismissed while its document still loaded left the document in the page, over the game, for good.
for (const kind of ['confirm', 'menu'] as const) {
  test(`a ${kind} box dismissed while its document loads leaves nothing, and the next one still opens`, async ({ page }) => {
    const errors: string[] = [];
    page.on('pageerror', (error) => errors.push(error.message));
    const name = `generic_${kind}_dialog`;
    let release = (): void => undefined;
    const gate = new Promise<void>((resolve) => { release = resolve; });
    await page.route(new RegExp(`/${name}\\.rml`), async (route) => { await gate; await route.continue(); });
    await page.goto('/index.html');
    const asked = page.waitForRequest(new RegExp(`/${name}\\.rml`));
    // Two boxes, both gone before the document comes; then one asked for after them, which gets it.
    const show = (tag: string, dismiss: boolean) => page.evaluate(async ({ kind, tag, dismiss }) => {
      const w = window as unknown as Late;
      w.__answers ??= [];
      w.__dialogs ??= await import('/js/ui/gameDialogs.js' as string) as Late['__dialogs'];
      const answer = kind === 'confirm' ? w.__dialogs.showConfirm({ lines: [tag], tag, showCancel: true }).then((a) => a.button)
        : w.__dialogs.showMenu({ title: tag, buttons: [{ label: 'One' }], tag });
      void answer.then((a) => w.__answers.push(a));
      if (dismiss) {
        if (kind === 'confirm') w.__dialogs.dismissConfirm(tag);
        else window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
      }
    }, { kind, tag, dismiss });
    await show('gone-1', true);
    await show('gone-2', true);
    await asked;
    const boxes = page.locator(`.rml-${name}`);
    release();
    // Until it is loaded with its styles, as openDocument waits for it, and drawn.
    await page.evaluate(async (name) => {
      await (await import('/js/ui/rml.js' as string) as { prepareDocument(name: string): Promise<unknown> }).prepareDocument(name);
      await new Promise((resolve) => requestAnimationFrame(() => requestAnimationFrame(resolve)));
    }, name);
    await expect(boxes).toHaveCount(0);
    const none = kind === 'confirm' ? 'cancel' : null;
    expect(await page.evaluate(() => (window as unknown as Late).__answers)).toEqual([none, none]);

    // Asked for right behind a dismissed one: one box, and it answers.
    await show('gone-3', true);
    await show('stays', false);
    await expect(page.locator('.stays')).toBeVisible();
    await expect(boxes).toHaveCount(1);
    await page.locator(kind === 'confirm' ? '.stays .confirm-ok' : '.stays .choose-option-0').click();
    await expect(boxes).toHaveCount(0);
    expect(await page.evaluate(() => (window as unknown as Late).__answers)).toEqual([none, none, none, kind === 'confirm' ? 'primary' : 0]);
    expect(errors).toEqual([]);
  });
}
