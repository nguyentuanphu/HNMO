import { expect, test, type Page } from '@playwright/test';

// i393: the sign-up page and the welcome coins of the game server. No game server is needed: every answer is a fixture.
async function openRegistration(page: Page, language: 'en' | 'vi', startingCoins: string, cashShopEnabled = false): Promise<{ posts: unknown[]; answers: unknown[] }> {
  const state = { posts: [] as unknown[], answers: [] as unknown[] };
  let signedIn = false;
  await page.addInitScript(lang => { if (!localStorage.getItem('hnmo.language')) localStorage.setItem('hnmo.language', lang); }, language);
  await page.route('**/portal/**', route => route.fulfill({ status: 503, json: { error: 'fixture' } }));
  await page.route('**/website/**', route => route.fulfill({ status: 503 }));
  await page.route('**/website/settings', route => route.fulfill({ json: {} }));
  await page.route('**/game-name.json', route => route.fulfill({ json: { name: 'HNMO' } }));
  await page.route('**/portal/status', route => route.fulfill({ json: { ready: true, startingCoins, cashShopEnabled } }));
  await page.route('**/portal/session', route => {
    if (route.request().method() === 'POST') signedIn = true;
    return route.fulfill({ json: { authenticated: signedIn } });
  });
  await page.route('**/portal/account/overview', route => route.fulfill({ json: { loginName: 'newbie', accountOnline: false, balances: { wCoinC: 1000, wCoinP: 0, goblinPoints: 0 }, vipLevel: 0, characters: [], history: [], page: 0, hasMore: false } }));
  await page.route('**/portal/register', route => { state.posts.push(route.request().postDataJSON()); return route.fulfill({ json: state.answers.shift() }); });
  await page.goto('/account.html');
  await page.locator('#accountCreateButton').click();
  return state;
}

const failed = {
  en: 'Your account is ready. Please sign in, or click Try again to receive your welcome coins.',
  vi: 'Tài khoản đã sẵn sàng, mời bạn đăng nhập, hoặc bấm Thử lại để nhận coin chào mừng.',
};
const retryLabel = { en: 'Try again', vi: 'Thử lại' };
const submit = { en: 'Create account', vi: 'Tạo tài khoản' };
for (const language of ['en', 'vi'] as const) {
  test(`coins which can't be given: the page retries once, says so if still failing, and Try again works (${language})`, async ({ page }) => {
    const state = await openRegistration(page, language, '1000 WCoinC');
    state.answers.push(
      { created: true, coins: '', coinsFailed: true },
      { created: true, coins: '', coinsFailed: true },
      { created: true, coins: '1000 WCoinC', coinsFailed: false },
    );
    await expect(page.locator('#welcomeCoins')).toContainText('1000');
    await page.locator('#loginName').fill('newbie');
    await page.locator('#password').fill('secret1');
    await page.locator('#registerForm button[type=submit]').click();

    await expect(page.locator('#registerMessage')).toHaveText(failed[language]);
    await expect(page.locator('#registerRetryCoins')).toBeVisible();
    await expect(page.locator('#registerRetryCoins')).toHaveText(retryLabel[language]);
    await expect(page.locator('#registerForm button[type=submit]')).toHaveText(submit[language]);
    if (process.env.SHOTS_DIR) await page.screenshot({ path: `${process.env.SHOTS_DIR}/coins-failed-${language}.png` });

    await page.locator('#registerRetryCoins').click();
    await expect(page.locator('#account-overview')).toBeVisible();
    expect(state.posts).toEqual([
      { loginName: 'newbie', password: 'secret1', languageIsoCode: language },
      { loginName: 'newbie', password: 'secret1', languageIsoCode: language },
      { loginName: 'newbie', password: 'secret1', languageIsoCode: language },
    ]);
  });
}

test('the sentence about the coins follows the language', async ({ page }) => {
  await openRegistration(page, 'en', '1000 WCoinC', true);
  await expect(page.locator('#welcomeCoins')).toHaveText('New accounts receive 1000 WCoinC for the coin shop.');
  await page.evaluate(() => { document.documentElement.lang = 'vi'; });
  await expect(page.locator('#welcomeCoins')).toHaveText('Tài khoản mới nhận 1000 WCoinC để dùng trong cửa hàng coin.');
});

test('the sentence omits coin shop wording when the coin shop is off', async ({ page }) => {
  await openRegistration(page, 'en', '1000 WCoinC', false);
  await expect(page.locator('#welcomeCoins')).toHaveText('New accounts receive 1000 WCoinC.');
  await page.evaluate(() => { document.documentElement.lang = 'vi'; });
  await expect(page.locator('#welcomeCoins')).toHaveText('Tài khoản mới nhận 1000 WCoinC.');
});

test('no coins are promised when the host gives none', async ({ page }) => {
  await openRegistration(page, 'en', '');
  await expect(page.locator('#registerForm')).toBeVisible();
  await expect(page.locator('#welcomeCoins')).toBeHidden();
});
