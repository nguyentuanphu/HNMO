// Tests for UI-ready synchronization, Alt+Z priority under background load,
// transient RML failure recovery, and reconnect during held startup RMLs.
import { test, expect, type Page, type WebSocketRoute } from '@playwright/test';
import { enterWorld, expectNoPageErrors } from './helpers.js';

interface ReadySnapshot {
  hudLayout: boolean;
  itemSlots: boolean;
  helperBar: boolean;
  buffStrip: boolean;
  systemLog: boolean;
  chatLog: boolean;
  chatInput: boolean;
}

type SyncWin = Window & {
  __viewerReady?: boolean;
  __readySnapshot?: ReadySnapshot | null;
  __beforeDrop?: boolean;
  __game?: {
    hero?: { name: string } | null;
    connection?: { closed: boolean; close(): void };
  };
};

async function installReadySnapshotScript(page: Page): Promise<void> {
  await page.addInitScript(() => {
    const win = window as unknown as SyncWin;
    let ready = false;
    win.__readySnapshot = null;
    Object.defineProperty(window, '__viewerReady', {
      configurable: true,
      get() { return ready; },
      set(value: boolean) {
        ready = value;
        if (value && win.__readySnapshot === null) {
          win.__readySnapshot = {
            hudLayout: Boolean(document.querySelector('.rml-main_frame')?.shadowRoot?.querySelector('#hud_layout')),
            itemSlots: Boolean(document.querySelector('.rml-main_frame')?.shadowRoot?.querySelector('#item_slots')),
            helperBar: Boolean(document.querySelector('.rml-mu_helper_bar')?.shadowRoot?.querySelector('#panel')),
            buffStrip: Boolean(document.querySelector('.rml-buff_strip')),
            systemLog: Boolean(document.querySelector('.rml-system_log')),
            chatLog: Boolean(document.querySelector('.rml-chat_log')),
            chatInput: Boolean(document.querySelector('.rml-chat_input')),
          };
        }
      },
    });
  });
}

function isRmlPath(pathname: string, name: string): boolean {
  if (pathname === `/data/Interface/RmlUi/${name}.rml`) return true;
  return /^\/data\/Interface\/RmlUi\/themes\/[^/]+\//.test(pathname) && pathname.endsWith(`/${name}.rml`);
}

function createGate() {
  let enteredResolve!: () => void;
  let releaseResolve!: () => void;
  const entered = new Promise<void>((r) => { enteredResolve = r; });
  const release = new Promise<void>((r) => { releaseResolve = r; });
  return {
    entered,
    release,
    enter() { enteredResolve(); },
    open() { releaseResolve(); },
  };
}

function attachErrorListeners(page: Page) {
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(`pageerror: ${error.message}`));
  void page.exposeFunction('__recordRejection', (msg: string) => errors.push(`unhandledrejection: ${msg}`));
  void page.addInitScript(() => {
    window.addEventListener('unhandledrejection', (e) => {
      const fn = (window as unknown as { __recordRejection?: (m: string) => void }).__recordRejection;
      fn?.(String(e.reason));
    });
  });
  return errors;
}

test('essential UI is mounted in the synchronous __viewerReady snapshot when RMLs are gated', async ({ page }) => {
  const errors = attachErrorListeners(page);
  await installReadySnapshotScript(page);

  const gate = createGate();
  let heldCount = 0;
  await page.route('**/data/Interface/RmlUi/**', async (route) => {
    const pathname = new URL(route.request().url()).pathname;
    if (isRmlPath(pathname, 'main_frame')) {
      const response = await route.fetch();
      if (response.status() === 200) {
        heldCount++;
        gate.enter();
        await gate.release;
      }
      await route.fulfill({ response });
      return;
    }
    await route.continue();
  });

  await page.goto('/index.html?devlogin=1');
  await page.fill('#username', 'test7');
  await page.fill('#password', 'test7');
  await page.click('button.primary');
  await page.waitForSelector('#stageServers .server-row:not(.server-row-sizer), #characters .choice', { timeout: 60_000 });
  if (await page.isVisible('#stageServers .server-row:not(.server-row-sizer) >> nth=0')) await page.click('#stageServers .server-row:not(.server-row-sizer) >> nth=0');
  await page.waitForSelector('#characters .choice', { timeout: 60_000 });
  await page.click('#characters .choice >> nth=0');

  try {
    await gate.entered;
    expect(heldCount).toBeGreaterThanOrEqual(1);
    // While the 200 response for main_frame is held, __viewerReady must still be false.
    const readyWhileHeld = await page.evaluate(() => Boolean((window as unknown as SyncWin).__viewerReady));
    expect(readyWhileHeld).toBe(false);
  } finally {
    gate.open();
  }

  await page.waitForFunction(() => Boolean((window as unknown as SyncWin).__viewerReady), null, { timeout: 180_000 });
  const snapshot = await page.evaluate(() => (window as unknown as SyncWin).__readySnapshot);
  expect(snapshot).toEqual({
    hudLayout: true,
    itemSlots: true,
    helperBar: true,
    buffStrip: true,
    systemLog: true,
    chatLog: true,
    chatInput: true,
  });

  await expect(page.locator('.rml-main_frame #hud_layout')).toBeVisible();
  await expect(page.locator('.rml-main_frame #item_slots')).toBeVisible();
  await expect(page.locator('.rml-mu_helper_bar #panel')).toBeVisible();
  await expect(page.locator('.rml-system_log #panel')).toBeVisible();
  await expect(page.locator('.rml-chat_log #panel')).toBeVisible();
  await expectNoPageErrors(errors);
});

test('Alt+Z opens mu_helper_config and all 3 docs before a held background RML completes', async ({ page }) => {
  const errors = attachErrorListeners(page);
  const bgGate = createGate();
  let bgEntered = false;

  await page.route('**/data/Interface/RmlUi/**', async (route) => {
    const pathname = new URL(route.request().url()).pathname;
    if (isRmlPath(pathname, 'crywolf')) {
      bgEntered = true;
      bgGate.enter();
      await bgGate.release;
    }
    await route.continue();
  });

  try {
    await enterWorld(page, 'test5');
    // Wait until the background prewarm for crywolf has actually entered the gate and is pending.
    await bgGate.entered;
    expect(bgEntered).toBe(true);
    await expect(page.locator('.rml-mu_helper_config')).toHaveCount(0);

    await page.keyboard.press('Alt+z');
    const cfg = page.locator('.rml-mu_helper_config');
    await expect(cfg.locator('#panel')).toBeVisible({ timeout: 30_000 });
    await expect(cfg.locator('#hnmo_autoplay_onepage')).toBeVisible();
    await expect(cfg.locator('[data-ap-section="recovery"]')).not.toHaveClass(/\bcollapsed\b/);
    await expect(cfg.locator('[data-ap-section="stats"]')).not.toHaveClass(/\bcollapsed\b/);
    await expect(page.locator('.rml-mu_helper_detail')).toBeHidden();
    await expect(page.locator('.rml-mu_helper_skill_picker')).toHaveCount(1);
  } finally {
    bgGate.open();
  }
  await expectNoPageErrors(errors);
});

test('transient 5xx on essential RML hides loading screen, shows error, and retry succeeds', async ({ page }) => {
  const errors = attachErrorListeners(page);
  await installReadySnapshotScript(page);

  let failMainFrame = true;
  await page.route('**/data/Interface/RmlUi/**', async (route) => {
    const pathname = new URL(route.request().url()).pathname;
    if (failMainFrame && isRmlPath(pathname, 'main_frame')) {
      await route.fulfill({ status: 503, body: 'Service Unavailable' });
      return;
    }
    await route.continue();
  });

  await page.goto('/index.html?devlogin=1');
  await page.fill('#username', 'test7');
  await page.fill('#password', 'test7');
  await page.click('button.primary');
  await page.waitForSelector('#stageServers .server-row:not(.server-row-sizer), #characters .choice', { timeout: 60_000 });
  if (await page.isVisible('#stageServers .server-row:not(.server-row-sizer) >> nth=0')) await page.click('#stageServers .server-row:not(.server-row-sizer) >> nth=0');
  await page.waitForSelector('#characters .choice', { timeout: 60_000 });
  await page.click('#characters .choice >> nth=0');

  // Loading screen must not hang; login error is shown and form is re-enabled.
  await expect(page.locator('#loginError')).toBeVisible({ timeout: 60_000 });
  await expect(page.locator('.rml-loading')).toHaveCount(0);
  await expect(page.locator('#loginForm fieldset')).toBeEnabled();
  expect(await page.evaluate(() => Boolean((window as unknown as SyncWin).__viewerReady))).toBe(false);

  // Clear fault and retry login -> succeeds cleanly.
  failMainFrame = false;
  await page.click('button.primary');
  await page.waitForSelector('#stageServers .server-row:not(.server-row-sizer), #characters .choice', { timeout: 60_000 });
  if (await page.isVisible('#stageServers .server-row:not(.server-row-sizer) >> nth=0')) await page.click('#stageServers .server-row:not(.server-row-sizer) >> nth=0');
  await page.waitForSelector('#characters .choice', { timeout: 60_000 });
  await page.click('#characters .choice >> nth=0');
  await page.waitForFunction(() => Boolean((window as unknown as SyncWin).__viewerReady), null, { timeout: 180_000 });

  await expect(page.locator('.rml-main_frame #hud_layout')).toBeVisible();
  await expectNoPageErrors(errors);
});

function passwordLogin(account: string): Buffer {
  const bytes = Buffer.alloc(60);
  bytes.set([0xc3, 60, 0xf1, 0x01]);
  const keys = [0xfc, 0xcf, 0xab];
  const field = (text: string, at: number, length: number) => {
    const raw = Buffer.alloc(length);
    raw.write(text, 'latin1');
    for (let i = 0; i < length; i++) bytes[at + i] = raw[i] ^ keys[i % 3];
  };
  field(account, 4, 10);
  field(account, 14, 20);
  bytes.write('20404', 38, 'latin1');
  bytes.write('k1Pk2jcET48mxL3b', 43, 'latin1');
  return bytes;
}

async function routeRelay(page: Page) {
  const relay = {
    games: [] as { page: WebSocketRoute; server: WebSocketRoute }[],
    drop() {
      const last = relay.games.at(-1);
      last?.server.close();
      last?.page.close();
    },
  };
  await page.routeWebSocket(/\/relay/, (ws) => {
    const server = ws.connectToServer();
    if (/encrypted=1/.test(ws.url())) relay.games.push({ page: ws, server });
    ws.onMessage((message) => {
      if (typeof message === 'string') { server.send(message); return; }
      const bytes = Buffer.from(message);
      if (bytes[0] === 0xc1 && bytes[2] === 0xf5 && bytes[3] === 0x24) {
        server.send(passwordLogin(bytes.subarray(4, 14).toString('latin1').replace(/\0+$/, '')));
        return;
      }
      server.send(bytes);
    });
    server.onMessage((message) => ws.send(message));
    server.onClose(() => ws.close());
    ws.onClose(() => server.close());
  });
  return relay;
}

test('dropping game socket while essential RML is held on entry and resume recovers via reconnect', async ({ page }) => {
  test.setTimeout(6 * 60_000);
  const errors = attachErrorListeners(page);
  const relay = await routeRelay(page);
  await page.route('**/portal/login-ticket', (route) =>
    route.fulfill({ json: { loginName: 'test2', ticket: 'ui-sync-reconnect-ticket', expiresInSeconds: 60 } }));

  let holdMainFrame = true;
  let gate = createGate();
  await page.route('**/data/Interface/RmlUi/**', async (route) => {
    const pathname = new URL(route.request().url()).pathname;
    if (holdMainFrame && isRmlPath(pathname, 'main_frame')) {
      const response = await route.fetch();
      if (response.status() === 200) {
        gate.enter();
        await gate.release;
      }
      await route.fulfill({ response });
      return;
    }
    await route.continue();
  });

  await page.goto('/index.html?devlogin=1');
  await page.fill('#username', 'test2');
  await page.fill('#password', 'test2');
  await page.click('button.primary');
  await page.waitForSelector('#stageServers .server-row:not(.server-row-sizer), #characters .choice', { timeout: 60_000 });
  if (await page.isVisible('#stageServers .server-row:not(.server-row-sizer) >> nth=0')) await page.click('#stageServers .server-row:not(.server-row-sizer) >> nth=0');
  await page.waitForSelector('#characters .choice', { timeout: 60_000 });
  await page.click('#characters .choice >> nth=0');

  // Drop game socket while main_frame.rml is held on first entry.
  try {
    await gate.entered;
    await page.evaluate(() => { (window as unknown as SyncWin).__beforeDrop = true; });
    relay.drop();
    await expect(page.locator('.reconnect-dialog #panel')).toBeVisible({ timeout: 15_000 });
    await expect(page.locator('.rml-loading')).toHaveCount(0);
    expect(await page.evaluate(() => Boolean((window as unknown as SyncWin).__viewerReady))).toBe(false);
  } finally {
    // Prepare a fresh gate for the resumed reload, then release the first gate.
    const prevGate = gate;
    gate = createGate();
    prevGate.open();
  }

  // On resume after reload, main_frame.rml is held again; release it and confirm world + HUD recover.
  try {
    await gate.entered;
    expect(await page.evaluate(() => Boolean((window as unknown as SyncWin).__viewerReady))).toBe(false);
  } finally {
    holdMainFrame = false;
    gate.open();
  }

  await page.waitForFunction(() => {
    const w = window as unknown as SyncWin;
    return !w.__beforeDrop && w.__viewerReady === true;
  }, null, { timeout: 4 * 60_000 });
  await expect(page.locator('.rml-main_frame #hud_layout')).toBeVisible();

  // Deliberate close after ready shows the game's box without pageerrors or unhandledrejections.
  await page.evaluate(() => (window as unknown as SyncWin).__game?.connection?.close());
  await expect(page.locator('.confirm-dialog.connection-lost #gcd_btn_primary')).toBeVisible({ timeout: 15_000 });
  await expectNoPageErrors(errors);
});
