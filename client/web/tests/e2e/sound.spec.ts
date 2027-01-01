// Sound and music like the desktop's: the map's music plays (Lorencia's town: its main theme), and
// the sound button mutes everything.
import { test, expect } from '@playwright/test';
import { enterWorld, expectNoPageErrors } from './helpers.js';

interface AudioView { currentMusic: string | null; getSettings(): { muted: boolean } }

test('the map music plays and the sound button mutes it', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  await enterWorld(page, 'test5');
  await page.evaluate(() => (window as unknown as { __game: { online: { say(text: string): void } } }).__game.online.say('/move lorencia'));
  const music = () => page.evaluate(async () => {
    const audio = (await import('/js/audio/index.js' as string)) as { audioSystem(): AudioView };
    return audio.audioSystem().currentMusic;
  });
  await expect.poll(music, { timeout: 60_000 }).toMatch(/main_theme|pub/i);
  await page.keyboard.press('Escape');
  await page.locator('.rml-sys_menu #btn_option').click();
  await page.locator('.rml-option_window .option-tab-btn').nth(2).click();
  const muteRow = page.locator('.rml-option_window #hnmo_mute');
  await expect(muteRow).toBeVisible({ timeout: 30_000 });
  await muteRow.click();
  await expect.poll(() => page.evaluate(async () => {
    const audio = (await import('/js/audio/index.js' as string)) as { audioSystem(): AudioView };
    return audio.audioSystem().getSettings().muted;
  })).toBe(true);
  await muteRow.click();
  await expect.poll(() => page.evaluate(async () => {
    const audio = (await import('/js/audio/index.js' as string)) as { audioSystem(): AudioView };
    return audio.audioSystem().getSettings().muted;
  })).toBe(false);
  await page.locator('.rml-option_window .option-close-btn').click();
  await expectNoPageErrors(errors);
});

// Owner's report (2026-11-21): on a phone the music went on after leaving for the home screen. Out of sight (another
// tab here, as a minimised window or the home screen), the sound pauses and the game stays connected; seen again, it
// plays on.
test('the sound pauses while the game is out of sight', async ({ page, context }) => {
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  await enterWorld(page, 'test6');
  // In Lorencia's town, where its music plays (another test may have left the hero out in a field).
  await page.evaluate(() => (window as unknown as { __game: { online: { say(text: string): void } } }).__game.online.say('/move lorencia'));
  await page.mouse.click(5, 5); // a gesture lets the browser play sound
  // The module is loaded once, before the page goes out of sight: on a slow machine (software WebGL, frames of 150 ms)
  // the first evaluate after the page is seen again waited 14 s for its dynamic import, longer than the poll below.
  type AudioModule = { audioSystem(): { isMusicPlaying: boolean; isHiddenPaused: boolean } };
  await page.evaluate(async () => {
    (window as unknown as { __audioModule: unknown }).__audioModule = await import('/js/audio/index.js' as string);
  });
  const state = () => page.evaluate(() => {
    const system = (window as unknown as { __audioModule: AudioModule }).__audioModule.audioSystem();
    return { playing: system.isMusicPlaying, paused: system.isHiddenPaused, hidden: document.visibilityState };
  });
  await expect.poll(async () => (await state()).playing, { timeout: 60_000 }).toBe(true);
  const other = await context.newPage();
  await other.bringToFront();
  await page.evaluate(() => {
    // Headless Chromium keeps every tab "visible": say what a phone or a minimised window says.
    Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => 'hidden' });
    document.dispatchEvent(new Event('visibilitychange'));
  });
  await expect.poll(state, { timeout: 60_000 }).toEqual({ playing: false, paused: true, hidden: 'hidden' });
  await page.bringToFront();
  await page.evaluate(() => {
    Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => 'visible' });
    document.dispatchEvent(new Event('visibilitychange'));
  });
  await expect.poll(state, { timeout: 60_000 }).toEqual({ playing: true, paused: false, hidden: 'visible' });
  await other.close();
  await expectNoPageErrors(errors);
});
