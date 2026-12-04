// The Character button (#btn_chainfo) blinks while a quest waits to be taken (legacy RenderCharInfoButton: the quest
// manager's etc list not empty, g_Time.GetTimeCheck(5, 500)), held off while the character window is open; the stat
// point dot (.alert-dot, chainfo_alert) is a separate flag. The etc list comes from the server's
// ReceiveQuestByEtcEPList (C1 F6 03); the test hands the client that packet itself (as the server would send it) and
// then the quest's removal, so it does not depend on the account's quest state.
import { test, expect, type Page } from '@playwright/test';
import { dismissOnboarding, enterWorld, expectNoPageErrors } from './helpers.js';

const shots = process.env.HNMO_SHOTS ?? 'test-results';

interface QuestView { questAvailable: boolean; handle(bytes: Uint8Array): void; log: { etcQuests: readonly number[]; removeEtc(index: number): void } | null }
type Win = Window & { __game: { quests?: QuestView } };

const blinkClass = (page: Page) => page.locator('.rml-main_frame #btn_chainfo').evaluate((e) => e.classList.contains('blink'));

/** The blink class's changes over `ms` (ms since the start), watched in the page; and whether it was on at the start. */
function watch(page: Page, ms: number): Promise<{ start: boolean; changes: number[] }> {
  return page.evaluate((ms) => new Promise<{ start: boolean; changes: number[] }>((resolve) => {
    const button = document.querySelector('.rml-main_frame')!.shadowRoot!.querySelector('#btn_chainfo')!;
    const t0 = performance.now();
    const start = button.classList.contains('blink');
    let last = start;
    const changes: number[] = [];
    const observer = new MutationObserver(() => {
      const on = button.classList.contains('blink');
      if (on !== last) { last = on; changes.push(Math.round(performance.now() - t0)); }
    });
    observer.observe(button, { attributes: true, attributeFilter: ['class'] });
    setTimeout(() => { observer.disconnect(); resolve({ start, changes }); }, ms);
  }), ms);
}

/** A screenshot taken while the button is in the phase asked for (checked before and after: the page's timer is slow). */
async function shotIn(page: Page, on: boolean, path: string): Promise<void> {
  for (let i = 0; i < 20; i++) {
    await expect.poll(() => blinkClass(page), { timeout: 10_000, intervals: [20] }).toBe(on);
    await page.screenshot({ path });
    if (await blinkClass(page) === on) return;
  }
  throw new Error(`no screenshot in the ${on ? 'lit' : 'plain'} phase`);
}

/** Whether the button is lit at any time over `ms`. */
async function litDuring(page: Page, ms: number): Promise<boolean> {
  const { start, changes } = await watch(page, ms);
  return start || changes.length > 0;
}

test('the Character button blinks every 500 ms while a quest waits to be taken, and not while the character window is open', async ({ page }) => {
  test.setTimeout(5 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  await enterWorld(page, 'test400');
  await dismissOnboarding(page);
  await expect(page.locator('.rml-main_frame #btn_chainfo')).toBeVisible({ timeout: 90_000 });
  await page.waitForFunction(() => !!(window as unknown as Win).__game.quests?.log, null, { timeout: 60_000 });
  // What the server sent at login (reported, not asserted: it depends on the server's quest data).
  const atLogin = await page.evaluate(() => [...((window as unknown as Win).__game.quests?.log?.etcQuests ?? [])]);
  console.log(`etc quests at login: ${JSON.stringify(atLogin.map((i) => `${i >>> 16}:${i & 0xffff}`))}`);
  // Start from no quest waiting.
  await page.evaluate(() => {
    const quests = (window as unknown as Win).__game.quests!;
    for (const index of [...(quests.log?.etcQuests ?? [])]) quests.log?.removeEtc(index);
    quests.handle(new Uint8Array([0xc1, 12, 0xf6, 0x03, 0, 0, 0, 0, 0, 0, 0, 0]));
  });
  expect(await page.evaluate(() => (window as unknown as Win).__game.quests!.questAvailable)).toBe(false);
  expect(await litDuring(page, 1200)).toBe(false);

  // A quest waits (quest 3 of group 7): the button flips every 500 ms.
  await page.evaluate(() => (window as unknown as Win).__game.quests!.handle(new Uint8Array([0xc1, 12, 0xf6, 0x03, 3, 0, 7, 0, 0, 0, 0, 0])));
  expect(await page.evaluate(() => (window as unknown as Win).__game.quests!.questAvailable)).toBe(true);
  // It flips on a 500 ms timer, not every frame: about 500 ms apart on average (the software-rendered test page delays
  // timers, and an interval then catches up with a shorter gap).
  const { changes } = await watch(page, 4000);
  console.log(`blink flips at ms: ${JSON.stringify(changes)}`);
  expect(changes.length).toBeGreaterThanOrEqual(2);
  expect((changes[changes.length - 1] - changes[0]) / (changes.length - 1)).toBeGreaterThan(300);
  for (let i = 1; i < changes.length; i++) expect(changes[i] - changes[i - 1]).toBeGreaterThan(100);
  await shotIn(page, true, `${shots}/character-quest-blink-on.png`);
  await shotIn(page, false, `${shots}/character-quest-blink-off.png`);

  // The character window open: no blink.
  await page.keyboard.press('c');
  await expect(page.locator('.rml-character_info #panel')).toBeVisible({ timeout: 90_000 });
  expect(await litDuring(page, 1200)).toBe(false);
  await page.keyboard.press('c');
  await expect(page.locator('.rml-character_info')).toHaveCount(0);
  await expect.poll(() => blinkClass(page), { timeout: 10_000, intervals: [50] }).toBe(true);

  // The quest is taken (DelQuestIndexByEtcList with a step of its group): the blink stops.
  await page.evaluate(() => (window as unknown as Win).__game.quests!.log!.removeEtc((7 << 16) | 4));
  expect(await litDuring(page, 1200)).toBe(false);
  await expectNoPageErrors(errors);
});
