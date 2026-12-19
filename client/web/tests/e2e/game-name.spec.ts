import { expect, test } from '@playwright/test';

// The game's name players see comes from the admin panel (the "Game name" plug-in) through
// /game-name.json.
test('the page shows the game name from the server', async ({ page, request }) => {
  const served = await request.get('/game-name.json');
  expect(served.ok()).toBe(true);
  const { name } = await served.json() as { name: string };
  expect(name.length).toBeGreaterThan(0);
  // "/" is the website; the game is at /index.html.
  await page.goto('/index.html');
  await expect(page.locator('#login h1, h1[data-game-name]').first()).toHaveText(name);
  await expect(page).toHaveTitle(name);
});

test('a name changed in the admin panel replaces the default everywhere', async ({ page }) => {
  await page.route('**/game-name.json', (route) => route.fulfill({ json: { name: 'Test Realm' } }));
  await page.goto('/index.html');
  await expect(page.locator('h1[data-game-name]').first()).toHaveText('Test Realm');
  await expect(page).toHaveTitle('Test Realm');
  await expect(page.locator('#guideButton')).toHaveAttribute('aria-label', 'Open the Test Realm guide');
  await page.goto('/guide.html');
  await expect(page.locator('h1')).toHaveText('Test Realm Guide');
  await expect(page).toHaveTitle('Test Realm · Guide');
  await page.goto('/account.html');
  await expect(page.locator('h1')).toHaveText('Test Realm');
  await page.goto('/index.html');
  await expect(page.locator('#login h1')).toHaveText('Test Realm');
  const credit = page.locator('#hnmo-dev-credit');
  await expect(credit).toBeVisible();
  await expect(credit).toHaveText('Powered by HNMO, developed by HenryN');
  await expect(credit).toHaveClass(/\bwebsite-powered-by\b/);
  const creditText = await credit.innerText();
  await expect.poll(async () => (await page.locator('body').innerText()).replace(creditText, '')).not.toContain('HNMO');
});

test('developer credit appears in server-rendered HTML, survives hostile theme CSS, and translates EN/VI', async ({ page, request }) => {
  for (const path of ['/home.html', '/index.html', '/topup.html', '/information.html']) {
    const html = await (await request.get(path)).text();
    expect(html, `${path} server-rendered HTML`).toContain('id="hnmo-dev-credit"');
    expect(html, `${path} server-rendered HTML`).toContain('Powered by HNMO, developed by HenryN');
  }

  await page.goto('/home.html');
  const credit = page.locator('#hnmo-dev-credit');
  await expect(credit).toBeVisible();
  await expect(credit).toHaveText('Powered by HNMO, developed by HenryN');

  await page.addStyleTag({
    content: '.website-powered-by, #hnmo-dev-credit { display: none; visibility: hidden; opacity: 0; color: transparent; font-size: 0; }',
  });
  await expect(credit).toBeVisible();
  const styles = await credit.evaluate((el) => {
    const cs = getComputedStyle(el);
    const r = el.getBoundingClientRect();
    return { display: cs.display, visibility: cs.visibility, opacity: cs.opacity, width: r.width, height: r.height };
  });
  expect(styles.display).not.toBe('none');
  expect(styles.visibility).toBe('visible');
  expect(styles.opacity).toBe('1');
  expect(styles.width).toBeGreaterThan(20);
  expect(styles.height).toBeGreaterThan(10);

  await page.locator('#vi').click();
  await expect(credit).toHaveText('Vận hành bởi HNMO, phát triển bởi HenryN');
  await page.locator('#en').click();
  await expect(credit).toHaveText('Powered by HNMO, developed by HenryN');
});

test('community links set in the admin panel show on the login screen and in the guide', async ({ page }) => {
  await page.route('**/game-name.json', (route) => route.fulfill({ json: { name: 'Test Realm', links: { zalo: 'https://zalo.me/g/test', discord: 'javascript:alert(1)' } } }));
  await page.goto('/index.html');
  const links = page.locator('#communityLinks');
  await expect(links).toBeVisible();
  await expect(links.locator('a.community-zalo')).toHaveAttribute('href', 'https://zalo.me/g/test');
  // Anything but https is left out.
  await expect(links.locator('a')).toHaveCount(1);
  await page.goto('/guide.html');
  await expect(page.locator('[data-community-links] a')).toHaveText('Zalo');
});

test('without links nothing is shown', async ({ page }) => {
  await page.route('**/game-name.json', (route) => route.fulfill({ json: { name: 'Test Realm', links: {} } }));
  await page.goto('/index.html');
  await expect(page.locator('#login h1')).toHaveText('Test Realm');
  await expect(page.locator('#communityLinks')).toBeHidden();
});

test('U4: index and topup pages use the host name without flashing HenryN Mu Online while loading', async ({ page }) => {
  for (const routePath of ['/index.html', '/topup.html']) {
    let releaseGameName!: () => void;
    const gate = new Promise<void>((resolve) => {
      releaseGameName = resolve;
    });
    await page.unroute('**/game-name.json').catch(() => undefined);
    await page.route('**/game-name.json', async (route) => {
      await gate;
      await route.fulfill({ json: { name: 'Asteria MU' } });
    });
    await page.route('**/topup/info', (route) => route.fulfill({ json: { enabled: false } }));
    await page.route('**/website/topup-milestones', (route) => route.fulfill({ json: { enabled: false } }));

    await page.goto(routePath, { waitUntil: 'domcontentloaded' });
    const pendingSnapshot = await page.evaluate(() => ({
      title: document.title,
      bodyText: document.body.innerText,
      gameHeading: document.querySelector('h1[data-game-name], h1 [data-game-name]')?.textContent ?? '',
    }));
    expect(pendingSnapshot.title).not.toContain('HenryN Mu Online');
    expect(pendingSnapshot.gameHeading).not.toContain('HenryN Mu Online');
    expect(pendingSnapshot.bodyText).not.toContain('HenryN Mu Online');

    releaseGameName();
    await expect.poll(() => page.title()).toContain('Asteria MU');
    await expect(page.locator('h1[data-game-name], h1 [data-game-name]').first()).toHaveText('Asteria MU');
    await expect(page.locator('.website-powered-by')).toContainText(/Powered by HNMO|Vận hành bởi HNMO/);
  }
});

test('U4: developer credit and disclaimer stay on website, web game login, and /control', async ({ page }) => {
  await page.route('**/game-name.json', (route) => route.fulfill({ json: { name: 'Asteria MU' } }));
  await page.route('**/website/**', (route) => route.fulfill({ status: 200, json: {} }));
  await page.route('**/topup/info', (route) => route.fulfill({ json: { enabled: false } }));

  for (const urlPath of ['/home.html', '/topup.html', '/index.html']) {
    await page.goto(urlPath);
    const credit = page.locator('.website-powered-by');
    await expect(credit).toBeVisible();
    await expect(credit).toContainText(/Powered by HNMO, developed by HenryN|Vận hành bởi HNMO, phát triển bởi HenryN/);
  }

  await page.route('**/api/control/**', (route) => route.fulfill({ json: {} }));
  await page.route('**/api/control/host-account', (route) => route.fulfill({
    json: { adminReachable: true, needsFirstAccount: true, databaseReady: true },
  }));
  await page.goto('/control');
  await expect(page.locator('#hnmo-dev-credit')).toContainText('Powered by HNMO, developed by HenryN');
  await expect(page.locator('#controlFooterCredit')).toHaveText('Powered by HNMO, developed by HenryN');
  await expect(page.locator('#haDisclaimerBox')).toBeVisible();
  await expect(page.locator('#haDisclaimerBox')).toContainText(/HNMO Developments only develops the HNMO software|HNMO Developments chỉ phát triển phần mềm HNMO/);
});
