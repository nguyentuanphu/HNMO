// A player who loses the connection to the server is told so in plain words and has a way back, wherever it happens
// (server choice, character choice, world) and whatever the reason (the server gone, full or refusing, a silent
// network, a kick by the host), in every realm. The realms are the test's own (fakeRealms.ts); reconnect.spec.ts and
// reconnect-real/ come back to a real server.
import { test, expect, type Page } from '@playwright/test';
import { enterFakeWorld, enterRealm, fakeRealms, HERO, LOGIN_ALREADY, LOGIN_BLOCKED, LOGIN_FULL, LOGIN_OK, REALMS } from './fakeRealms.js';
import { STAGE_GROUPS } from './serverChoice.js';

const shots = process.env.HNMO_SHOTS ?? 'test-results';
const LANGUAGES = ['en', 'vi'] as const;
type Lang = typeof LANGUAGES[number];
const PHONE = { width: 390, height: 844 };
const DESKTOP = { width: 1280, height: 720 };
const LAST_TRY = 19; // reconnect.ts MAX_TRIES - 1

const speak = (page: Page, language: Lang) => page.addInitScript((value) => localStorage.setItem('hnmo.language', value), language);
const reconnectBox = (page: Page) => page.locator('.reconnect-dialog');
const question = (page: Page) => page.locator('.confirm-dialog.connection-lost');

/** Pictures of what the player sees, on a desktop and on a phone; the box and its buttons are on the page. */
async function picture(page: Page, name: string, parts: string[]): Promise<void> {
  for (const [size, viewport] of [['desktop', DESKTOP], ['phone', PHONE]] as const) {
    await page.setViewportSize(viewport);
    await page.waitForFunction(({ w, h }) => window.innerWidth === w && window.innerHeight === h, { w: viewport.width, h: viewport.height }, { timeout: 10_000 });
    await page.evaluate(() => document.fonts?.ready);
    await expect(async () => {
      for (const part of parts) {
        const box = await page.locator(part).first().boundingBox();
        expect(box, `${part} (${size})`).not.toBeNull();
        expect(box!.x).toBeGreaterThanOrEqual(0);
        expect(box!.y).toBeGreaterThanOrEqual(0);
        expect(box!.x + box!.width).toBeLessThanOrEqual(viewport.width + 1);
        expect(box!.y + box!.height).toBeLessThanOrEqual(viewport.height + 1);
      }
      // A label stays inside its button.
      const spilled = await page.locator('.connection-lost').evaluateAll((dialogs) => dialogs
        .flatMap((dialog) => [...(dialog.shadowRoot ?? dialog).querySelectorAll('#gcd_btn_primary, #gcd_btn_secondary')])
        .filter((button) => {
          const range = document.createRange();
          range.selectNodeContents(button);
          const text = range.getBoundingClientRect(), box = button.getBoundingClientRect();
          return box.width > 0 && (text.bottom > box.bottom + 1 || text.right > box.right + 1 || text.left < box.left - 1);
        }).map((button) => button.textContent));
      expect(spilled, size).toEqual([]);
    }).toPass({ timeout: 10_000 });
    await page.screenshot({ path: `${shots}/lost-${name}-${size}.png` });
  }
  await page.setViewportSize(DESKTOP);
}

/** The page as it is after a reload on the way back, at the given try. */
async function comeBack(page: Page, attempt: number, column = 's9', port = 44506): Promise<void> {
  await page.goto('/index.html');
  await page.evaluate(({ attempt, column, port, hero }) => {
    sessionStorage.setItem('hnmo.reconnect', JSON.stringify({
      account: 'test2', relay: `ws://${location.host}/relay`, connect: { host: '127.0.0.1', port }, column, serverId: 0,
      character: hero, attempt, lostAt: Date.now(), savedAt: Date.now(),
    }));
    location.hash = '#ticket=fixture-0&account=test2&resume=1';
    location.reload();
  }, { attempt, column, port, hero: HERO });
}

for (const realm of REALMS) {
  test(`${realm}: lost at the character choice, the page comes back to the characters of the same realm`, async ({ page }) => {
    const realms = await fakeRealms(page);
    await enterRealm(page, realm);
    realms.away.add(realm);
    realms.drop();
    await expect(reconnectBox(page).locator('#rc_title')).toHaveText('Connection lost', { timeout: 15_000 });
    await expect(page.locator('#characters')).toBeHidden();
    realms.away.clear();
    await expect.poll(() => realms.logins, { timeout: 60_000 }).toEqual([realm, realm]);
    await page.waitForSelector('#characters .choice[data-slot]', { state: 'attached', timeout: 60_000 });
    await expect(reconnectBox(page)).toHaveCount(0);
  });
}

for (const language of LANGUAGES) {
  test(`the server stays away (${language}): the tries end and the player tries again or chooses a server`, async ({ page }) => {
    await speak(page, language);
    const realms = await fakeRealms(page);
    realms.away.add('s9');
    await comeBack(page, LAST_TRY - 1);
    await expect(reconnectBox(page).locator('#rc_countdown')).toHaveText(language === 'vi' ? /(?:Đang thử lại|Thử lại) sau \d+ giây/ : /Retrying in \d+ seconds/, { timeout: 60_000 });
    await picture(page, `waiting-${language}`, ['.reconnect-dialog #panel', '.reconnect-dialog #cancel']);
    await expect(question(page)).toContainText(language === 'vi' ? 'Server hiện không trả lời.' : 'The server does not answer right now.', { timeout: 60_000 });
    await expect(question(page).locator('#gcd_btn_primary')).toContainText(language === 'vi' ? 'Thử lại' : 'Try again');
    await expect(question(page).locator('#gcd_btn_secondary')).toContainText(language === 'vi' ? 'Server' : 'Servers');
    await expect(reconnectBox(page)).toHaveCount(0);
    await picture(page, `gave-up-${language}`, ['.connection-lost #gcd_btn_primary', '.connection-lost #gcd_btn_secondary']);
    // Try again: the same realm and character, once the server is back.
    realms.away.clear();
    await question(page).locator('#gcd_btn_primary').click();
    await expect.poll(() => realms.entered, { timeout: 60_000 }).toEqual([HERO]);
    expect(realms.logins).toEqual(['s9']);
  });

  test(`the server is full on the way back (${language}): the box says so and goes on trying`, async ({ page }) => {
    await speak(page, language);
    const realms = await fakeRealms(page);
    realms.loginAnswer = LOGIN_FULL;
    await comeBack(page, 3);
    await expect(reconnectBox(page).locator('#rc_step')).toHaveText(language === 'vi' ? 'Server đã đầy.' : 'The server is full.', { timeout: 60_000 });
    await picture(page, `full-${language}`, ['.reconnect-dialog #panel']);
    realms.loginAnswer = LOGIN_OK;
    await expect.poll(() => realms.entered, { timeout: 90_000 }).toEqual([HERO]);
  });
}

test('the account stays signed in elsewhere: the tries end and the question says why; Servers leads to the choice', async ({ page }) => {
  const realms = await fakeRealms(page);
  realms.loginAnswer = LOGIN_ALREADY;
  await comeBack(page, LAST_TRY);
  await expect(question(page)).toContainText('This account is still signed in.', { timeout: 90_000 });
  await expect(question(page)).toContainText('Is the game open on another device?');
  await picture(page, 'signed-in-elsewhere', ['.connection-lost #gcd_btn_primary']);
  await question(page).locator('#gcd_btn_secondary').click();
  await page.waitForSelector(STAGE_GROUPS, { timeout: 120_000 });
  await expect(question(page)).toHaveCount(0);
});

test('a refusal that will not pass ends the tries at once', async ({ page }) => {
  const realms = await fakeRealms(page);
  realms.loginAnswer = LOGIN_BLOCKED;
  await comeBack(page, 0);
  await expect(question(page)).toContainText('This account is blocked.', { timeout: 60_000 });
  await expect(question(page).locator('#gcd_btn_primary')).toContainText('Servers');
  await page.waitForTimeout(3000);
  expect(realms.logins).toEqual(['s9']);
});

test('the server cannot be reached on the way in: plain words, and back to the server choice', async ({ page }) => {
  const realms = await fakeRealms(page);
  realms.away.add('s9');
  await page.goto('/index.html#ticket=fixture-0&account=test2&season=s9');
  await expect(question(page)).toContainText('The server cannot be reached right now.', { timeout: 90_000 });
  await expect(page.locator('#loginError')).not.toContainText('relay');
  await picture(page, 'way-in', ['.connection-lost #gcd_btn_primary']);
  await question(page).locator('#gcd_btn_primary').click();
  await page.waitForSelector(STAGE_GROUPS, { timeout: 120_000 });
});

for (const language of LANGUAGES) {
  test(`in the world (${language}): a silent network and a kick are both said, over the world`, async ({ page }) => {
    test.setTimeout(10 * 60_000);
    await speak(page, language);
    const realms = await fakeRealms(page);
    await enterRealm(page, 's6');
    await enterFakeWorld(page);
    // The host's kick: the game's own box, no tries by themselves.
    realms.send('HnmoKickNotice', { Json: JSON.stringify({ reasonEn: '', reasonVi: '' }) });
    realms.drop();
    await expect(question(page)).toContainText(language === 'vi' ? 'Bạn đã bị chủ server ngắt kết nối.' : 'You were disconnected by the host.', { timeout: 30_000 });
    await expect(reconnectBox(page)).toHaveCount(0);
    await picture(page, `kick-${language}`, ['.connection-lost #gcd_btn_primary', '.connection-lost #gcd_btn_secondary']);
    // Try again: in the world once more. Then the link falls silent without closing.
    await question(page).locator('#gcd_btn_primary').click();
    await expect.poll(() => realms.entered.length, { timeout: 120_000 }).toBe(2);
    await page.waitForFunction(() => (window as unknown as { __viewerReady?: boolean }).__viewerReady, null, { timeout: 240_000 });
    await expect(reconnectBox(page)).toHaveCount(0);
    realms.away.add('s6');
    realms.beat();
    await expect(reconnectBox(page).locator('#rc_title')).toHaveText(language === 'vi' ? 'Mất kết nối' : 'Connection lost', { timeout: 90_000 });
    await picture(page, `silent-${language}`, ['.reconnect-dialog #panel']);
  });
}
