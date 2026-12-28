import { expect, test } from '@playwright/test';
import { enterWorld } from './helpers.js';

// English is the default; the picker switches the interface to Vietnamese and back, and the
// browser remembers the choice.
test('the login screen switches between English and Vietnamese', async ({ page }) => {
  await page.goto('/index.html');
  const picker = page.locator('#loginLanguage');
  await expect(picker.locator('button[data-lang="en"]')).toHaveAttribute('aria-pressed', 'true');
  await expect(page.locator('label[for="username"]')).toHaveText('Account');
  await picker.locator('button[data-lang="vi"]').click();
  await expect(page.locator('label[for="username"]')).toHaveText('Tài khoản');
  await expect(page.locator('label[for="password"]')).toHaveText('Mật khẩu');
  await expect(page.locator('#loginForm button.primary')).toHaveText('Kết nối');
  // Remembered after a reload.
  await page.reload();
  await expect(page.locator('#loginLanguage button[data-lang="vi"]')).toHaveAttribute('aria-pressed', 'true');
  await expect(page.locator('label[for="username"]')).toHaveText('Tài khoản');
  // And back to English.
  await page.locator('#loginLanguage button[data-lang="en"]').click();
  await expect(page.locator('label[for="username"]')).toHaveText('Account');
  await expect(page.locator('#loginForm button.primary')).toHaveText('Connect');
});

test('only English and Vietnamese are offered in the language picker', async ({ page }) => {
  await page.goto('/index.html');
  const picker = page.locator('#loginLanguage');
  await expect(picker.locator('button[data-lang]')).toHaveCount(2);
  await expect(picker.locator('button[data-lang="en"]')).toBeVisible();
  await expect(picker.locator('button[data-lang="vi"]')).toBeVisible();
  await expect(picker.locator('select.language-more')).toHaveCount(0);
});

test('a browser with a removed language stored falls back to English and index.json lists only en and vi', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('hnmo.language', 'de'));
  await page.goto('/index.html');
  await expect(page.locator('#loginLanguage button[data-lang="en"]')).toHaveAttribute('aria-pressed', 'true');
  await expect(page.locator('label[for="username"]')).toHaveText('Account');
  const index = await page.evaluate(async () => (await fetch('/data/lang/index.json')).json());
  expect(index.languages.map((l: { code: string }) => l.code)).toEqual(['en', 'vi']);
});

test('game windows show Vietnamese, and players\' chat stays as typed', async ({ page }) => {
  test.setTimeout(4 * 60_000);
  await enterWorld(page, 'test3');
  // Like the character test: the hero's stats are there before the window opens.
  await page.waitForFunction(() => (window as unknown as { __game: { hero?: { name?: string } } }).__game.hero?.name);
  await page.locator('#hudToolsToggle').click();
  await page.locator('.language-picker:not(#loginLanguage) button[data-lang="vi"]').click();
  const window = page.locator('.rml-character_info');
  // The C key works once the game has set up its windows, a moment after the world shows.
  await expect(async () => {
    if (!(await window.count())) await page.keyboard.press('c');
    await expect(window).toHaveCount(1, { timeout: 5_000 });
  }).toPass({ timeout: 60_000 });
  // The character window: its stat names in Vietnamese (STR, AGI → Sức mạnh, Nhanh nhẹn).
  await expect(window.getByText('Sức mạnh').first()).toBeVisible({ timeout: 10_000 });
  await expect(window.getByText('Nhanh nhẹn').first()).toBeVisible();
  await page.screenshot({ path: 'test-results/language-vi.png' });
  // A chat line that happens to be an interface word isn't translated.
  await page.evaluate(() => (window as unknown as { __game: { chat: { add(text: string, kind: string): void } } }).__game.chat.add('STR', 'chat'));
  await page.waitForTimeout(300);
  await expect(page.locator('.rml-chat_log .chat-line').last()).toHaveText('STR');
  // Back to English: the open window's texts come back.
  await page.locator('.language-picker:not(#loginLanguage) button[data-lang="en"]').click();
  await expect(window.getByText('STR', { exact: true }).first()).toBeVisible({ timeout: 10_000 });
});
