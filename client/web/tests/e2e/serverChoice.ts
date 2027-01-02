// The server choice of the 3D stage (the game's server_select window over World 74, ui/serverSelectWindow.ts): the
// worlds on the left, the picked world's servers on the right. With one world its servers are there at once; with
// several, none is open until a world is clicked. The window lives in an open shadow root, which Playwright looks into.
import type { Locator, Page } from '@playwright/test';

export type StageSeason = 's6' | 's9' | 'classic' | 'arena';

export const STAGE_GROUPS = '#stageServers .server-group-btn';
export const STAGE_ROWS = '#stageServers .server-row:not(.server-row-sizer)';

/** How a world's button says its season: the badge behind its name, or the season's own name without a named world. */
const SEASON_TEXT: Record<StageSeason, RegExp> = {
  s6: /^\s*Season 6\.3\s*$|\(S6\.3\)\s*$/,
  s9: /^\s*Season 9\s*$|\(S9\)\s*$/,
  classic: /^\s*Classic 0\.97d\s*$|\(Classic 0\.97d\)\s*$/,
  arena: /^\s*(Arena|Đấu trường)\s*$|\(Arena\)\s*$/,
};

/** The buttons of a season's worlds. Only with more than one season on the window do they say their season. */
export function stageGroups(page: Page, season: StageSeason): Locator {
  return page.locator(STAGE_GROUPS, { hasText: SEASON_TEXT[season] });
}

/** Opens a world (of `season`, or the first one) unless its servers are on screen already, and returns the server rows. */
export async function openStageWorld(page: Page, season?: string, timeout = 60_000): Promise<Locator> {
  const rows = page.locator(STAGE_ROWS);
  if (season && season !== 's6') {
    await stageGroups(page, season as StageSeason).first().click({ timeout });
  } else {
    await page.locator(STAGE_GROUPS).first().waitFor({ timeout });
    const named = stageGroups(page, 's6').first();
    if (await named.isVisible()) await named.click();
    else if (!(await rows.first().isVisible())) await page.locator(STAGE_GROUPS).first().click();
  }
  await rows.first().waitFor({ timeout });
  return rows;
}

/**
 * Waits for the server choice or, where one server leaves nothing to choose, for the characters. Picks a server of
 * `season` (default: Season 6.3, or the only season there is). False when there was nothing to choose.
 */
export async function pickServerInStage(page: Page, options: { season?: string; serverIndex?: number; timeout?: number } = {}): Promise<boolean> {
  const timeout = options.timeout ?? 120_000;
  await page.locator(`${STAGE_GROUPS}, #characters .choice`).filter({ visible: true }).first().waitFor({ state: 'visible', timeout });
  if (!(await page.locator(STAGE_GROUPS).first().isVisible())) return false;
  const rows = await openStageWorld(page, options.season, timeout);
  await rows.nth(options.serverIndex ?? 0).click();
  return true;
}
