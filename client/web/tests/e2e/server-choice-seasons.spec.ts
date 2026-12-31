// The server choice over world 74 with two seasons (S6.3 and Season 9): each world's button says its season ("World 1 —
// Origin (S6.3)"), and that longer text wraps onto a second line. Every button's text stays inside its button, no button
// covers another, and the window fits the page, on a 1600x900 page and on a 390-wide phone.
// Needs a server with both realms (BASE_URL of a bridge with an S6.3 and a Season 9 realm, e.g. a QA package); skipped
// when the choice shows one season.
import { test, expect, type Page } from '@playwright/test';

const shots = process.env.HNMO_SHOTS ?? 'test-results';
const account = process.env.HNMO_SEASONS_ACCOUNT ?? 'testgm';

interface Box { x: number; y: number; width: number; height: number }
interface ButtonLayout { text: string; button: Box; label: Box }

/** Every group button with its own box and its text's box (the text's lines, as laid out). */
async function groupLayout(page: Page): Promise<ButtonLayout[]> {
  return page.locator('#stageServers .server-group-btn').evaluateAll((buttons) => buttons.map((button) => {
    const label = button.querySelector('.button-label') ?? button;
    const range = document.createRange();
    range.selectNodeContents(label);
    const r = range.getBoundingClientRect();
    const b = button.getBoundingClientRect();
    return { text: (label.textContent ?? '').trim(), button: { x: b.x, y: b.y, width: b.width, height: b.height }, label: { x: r.x, y: r.y, width: r.width, height: r.height } };
  }));
}

function expectReadable(layout: ButtonLayout[], width: number, height: number): void {
  expect(layout.length).toBeGreaterThan(1);
  for (const { text, button, label } of layout) {
    // The text inside its own button (a pixel of rounding allowed).
    expect(label.y, `"${text}" starts inside its button`).toBeGreaterThanOrEqual(button.y - 1);
    expect(label.y + label.height, `"${text}" ends inside its button`).toBeLessThanOrEqual(button.y + button.height + 1);
    expect(label.x, `"${text}" starts inside its button`).toBeGreaterThanOrEqual(button.x - 1);
    expect(label.x + label.width, `"${text}" ends inside its button`).toBeLessThanOrEqual(button.x + button.width + 1);
    // On the page.
    expect(button.x).toBeGreaterThanOrEqual(0);
    expect(button.y).toBeGreaterThanOrEqual(0);
    expect(button.x + button.width).toBeLessThanOrEqual(width);
    expect(button.y + button.height).toBeLessThanOrEqual(height);
  }
  // No button covers another.
  for (let i = 0; i < layout.length; i++) {
    for (let j = i + 1; j < layout.length; j++) {
      const a = layout[i].button, b = layout[j].button;
      const overlap = a.x < b.x + b.width - 0.5 && b.x < a.x + a.width - 0.5 && a.y < b.y + b.height - 0.5 && b.y < a.y + a.height - 0.5;
      expect(overlap, `"${layout[i].text}" and "${layout[j].text}" do not overlap`).toBe(false);
    }
  }
}

/** The open world's server rows: inside their column, and above the text under the window. */
async function expectRowsClear(page: Page): Promise<void> {
  const boxes = await page.locator('#stageServers').evaluate((host) => {
    const root = host.shadowRoot ?? host;
    const rect = (e: Element | null) => { const r = e?.getBoundingClientRect(); return r ? { top: r.top, bottom: r.bottom } : null; };
    return {
      column: rect(root.querySelector('#server_col')),
      desc: rect(root.querySelector('#desc_panel')),
      rows: [...root.querySelectorAll('.server-row:not(.server-row-sizer)')].map(rect),
    };
  });
  expect(boxes.rows.length).toBeGreaterThan(0);
  for (const row of boxes.rows) {
    expect(row!.top).toBeGreaterThanOrEqual(boxes.column!.top - 1);
    // A long list scrolls inside the column; a short one is shown whole.
    if (boxes.rows.length <= 3) expect(row!.bottom).toBeLessThanOrEqual(boxes.column!.bottom + 1);
  }
  expect(boxes.column!.bottom).toBeLessThanOrEqual(boxes.desc!.top + 1);
}

test('two seasons: every world button and its season label are readable, nothing overlaps, on desktop and phone', async ({ page }) => {
  test.setTimeout(5 * 60_000);
  await page.setViewportSize({ width: 1600, height: 900 });
  // One season only (the CI demo runs no Season 9 program): skipped from the bridge's own answer. The poll for both
  // seasons' buttons below can't tell "Season 9 hasn't answered yet" from "there is no Season 9", and failed after 60 s.
  const seasons = await (await page.request.get('/data/seasons.json')).json() as { realms?: { s9?: { state?: string } } };
  test.skip(seasons.realms?.s9?.state === 'off', 'Season 9 is off on this server: one season, no season labels');
  await page.goto('/index.html?devlogin=1');
  await page.fill('#username', account);
  await page.fill('#password', account);
  await page.click('button.primary');
  await page.waitForSelector('#stageServers .server-row:not(.server-row-sizer), #characters .choice', { timeout: 60_000 });
  test.skip(!(await page.isVisible('#stageServers .server-row:not(.server-row-sizer) >> nth=0')), 'the server lists one game server: no choice to make');
  await expect(page.locator('body.stage-world')).toHaveCount(1, { timeout: 120_000 });
  const groups = page.locator('#stageServers .server-group-btn');
  await expect(groups.first()).toBeVisible({ timeout: 30_000 });
  // Both realms answered: a button for each season.
  await expect.poll(async () => (await groups.allTextContents()).join(' | '), { timeout: 60_000 })
    .toMatch(/\(S6\.3\).*\(S9\)|\(S9\).*\(S6\.3\)/);
  const texts = await groups.allTextContents();
  test.skip(!texts.some((t) => t.includes('(S6.3)')) || !texts.some((t) => t.includes('(S9)')), 'one season only');
  await page.waitForTimeout(1500);

  expectReadable(await groupLayout(page), 1600, 900);
  await page.screenshot({ path: `${shots}/server-choice-seasons-1600.png` });
  // A world opened: the server column beside it does not move the buttons onto each other.
  await groups.first().click();
  await expect(page.locator('#stageServers #server_col')).toBeVisible();
  await page.waitForTimeout(500);
  expectReadable(await groupLayout(page), 1600, 900);
  await expectRowsClear(page);
  await page.screenshot({ path: `${shots}/server-choice-seasons-1600-open.png` });

  // A phone held upright: the stacked layout.
  await page.setViewportSize({ width: 390, height: 844 });
  await page.waitForTimeout(1000);
  expectReadable(await groupLayout(page), 390, 844);
  await expectRowsClear(page);
  const panel = await page.locator('#stageServers #panel').boundingBox();
  expect(panel).not.toBeNull();
  expect(panel!.x).toBeGreaterThanOrEqual(0);
  expect(panel!.x + panel!.width).toBeLessThanOrEqual(390);
  await page.screenshot({ path: `${shots}/server-choice-seasons-390.png` });
});
