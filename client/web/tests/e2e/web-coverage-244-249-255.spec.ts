import { expect, test } from '@playwright/test';

test('244: mobileHud.wireMiniMapGestures handles pinch zoom and tap-to-walk', async ({ page }) => {
  await page.goto('/index.html');
  const result = await page.evaluate(async () => {
    const modulePath = '/js/ui/mobileHud.js';
    const { MobileHud } = await import(modulePath);
    const walked: Array<{ x: number; y: number }> = [];
    const actions = new Proxy({}, {
      get(_target, prop) {
        if (prop === 'walkToCell') return (cell: { x: number; y: number }) => walked.push(cell);
        if (prop === 'chat') return { getMessages: () => [], onChange: () => () => {} };
        return () => {};
      },
    });
    const hud = new MobileHud(actions as never);
    (hud as unknown as { latest: { cell: { x: number; y: number }; mapNumber: number } }).latest = {
      cell: { x: 100, y: 100 },
      mapNumber: 0,
    };
    const canvas = (hud as unknown as { mapCanvas: HTMLCanvasElement }).mapCanvas;
    canvas.getBoundingClientRect = () => ({ left: 0, top: 0, width: 100, height: 100, right: 100, bottom: 100, x: 0, y: 0, toJSON: () => ({}) });

    const beforeZoom = (hud as unknown as { mapZoom: number }).mapZoom;
    canvas.dispatchEvent(new PointerEvent('pointerdown', { pointerId: 1, clientX: 40, clientY: 50 }));
    canvas.dispatchEvent(new PointerEvent('pointerdown', { pointerId: 2, clientX: 60, clientY: 50 }));
    canvas.dispatchEvent(new PointerEvent('pointermove', { pointerId: 2, clientX: 80, clientY: 50 }));
    const afterPinchZoom = (hud as unknown as { mapZoom: number }).mapZoom;
    canvas.dispatchEvent(new PointerEvent('pointerup', { pointerId: 2, clientX: 80, clientY: 50 }));
    canvas.dispatchEvent(new PointerEvent('pointerup', { pointerId: 1, clientX: 40, clientY: 50 }));

    // Single tap at offset (66, 50) from center (50, 50) -> walks to calculated cell
    canvas.dispatchEvent(new PointerEvent('pointerdown', { pointerId: 3, clientX: 66, clientY: 50 }));
    canvas.dispatchEvent(new PointerEvent('pointerup', { pointerId: 3, clientX: 66, clientY: 50 }));

    return { beforeZoom, afterPinchZoom, walked };
  });

  expect(result.beforeZoom).toBe(1);
  expect(result.afterPinchZoom).toBeGreaterThan(1);
  expect(result.walked.length).toBe(1);
  expect(result.walked[0].x).toBeGreaterThan(100);
});

test('249: accountPlay.renderRealmCards renders active, stopped, and selected realm cards', async ({ page }) => {
  await page.route('**/portal/session', (route) => route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ authenticated: true, account: { loginName: 'testuser' } }) }));
  await page.route('**/portal/account/overview', (route) => route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ account: { loginName: 'testuser' }, characters: [], ledger: [], storage: [] }) }));
  await page.route('**/api/website/launcher-info', (route) => route.fulfill({
    status: 200,
    contentType: 'application/json',
    body: JSON.stringify({
      classicEnabled: true,
      seasons: [
        { id: 's6', name: 'Season 6.3', badge: 'S6.3', descriptionEn: 'Main realm', online: true, enabled: true },
        { id: 'classic', name: 'Classic 0.97d', badge: '0.97d', descriptionEn: 'Old school', online: false, enabled: true },
      ],
    }),
  }));

  await page.goto('/account.html?play=1');
  await expect(page.locator('#playRealmBox')).toBeAttached();
  await expect(page.locator('#playRealmBox')).not.toHaveAttribute('hidden', '');
  await expect(page.locator('#play-realm-s6')).toBeEnabled();
  await expect(page.locator('#play-realm-s6')).toContainText('Season 6.3');
  await expect(page.locator('#play-realm-classic')).toBeDisabled();
  await expect(page.locator('#play-realm-classic .play-realm-desc')).not.toHaveText('');
});

test('255: website.renderTopRaces renders running, upcoming, and history race sections', async ({ page }) => {
  const now = Date.now();
  await page.route('**/website/top-races*', (route) => route.fulfill({
    status: 200,
    contentType: 'application/json',
    body: JSON.stringify({
      enabled: true,
      now,
      races: [
        {
          race: {
            id: 'race-lvl',
            titleEn: 'Level Race',
            titleVi: 'Đua Cấp',
            aboutEn: 'First to 400',
            aboutVi: 'Lên 400',
            kind: 'Level',
            scope: 'All',
            minimum: 10,
            prizes: [{ from: 1, to: 1, zen: 100000, coins: 50, coinType: 'WCoinC', items: [] }],
          },
          end: now + 3600_000,
          tables: [{ cls: -1, lines: [{ name: 'KnightOne', cls: 16, value: 350, resets: 2 }] }],
        },
      ],
      upcoming: [
        { race: { id: 'race-up', titleEn: 'Next Race', aboutEn: 'Starts soon' }, start: now + 7200_000 },
      ],
      history: [
        { id: 'race-old', titleEn: 'Past Race', kind: 'Level', end: now - 3600_000, tables: [{ cls: -1, lines: [{ name: 'ChampOld', value: 400 }] }] },
      ],
    }),
  }));

  await page.goto('/home.html');
  await expect(page.locator('#races-running .race-card')).toHaveCount(1);
  await expect(page.locator('#races-running')).toContainText('Level Race');
  await expect(page.locator('#races-running')).toContainText('KnightOne');
  await expect(page.locator('#races-upcoming')).toContainText('Next Race');
  await expect(page.locator('#races-history')).toContainText('Past Race');
  await expect(page.locator('#races-history')).toContainText('ChampOld');
});
