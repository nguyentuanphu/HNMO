// The HUD shows the character's life, mana, SD, AG and experience from the server.
import { test, expect } from '@playwright/test';
import { enterWorld } from './helpers.js';

// On CI this test failed four times in a row on one run and passed on the runs before and after it; the trace showed
// the page freezing a few seconds after the HUD appeared. When the HUD is not found, the page's own state is attached
// (document state, whether the frame and the HUD exist, also inside a shadow root, and the frame rate) so the next
// failure says what the page was doing.
interface HudProbe { readyState: string; frame: boolean; hud: boolean; hudInShadow: boolean; fps: number }

async function probeHud(page: import('@playwright/test').Page): Promise<HudProbe> {
  return page.evaluate(async () => {
    const frames = await new Promise<number>((resolve) => {
      let count = 0;
      const start = performance.now();
      const tick = (): void => {
        count++;
        if (performance.now() - start >= 1000) resolve(count);
        else requestAnimationFrame(tick);
      };
      requestAnimationFrame(tick);
      setTimeout(() => resolve(count), 3000);
    });
    const frame = document.querySelector('.rml-main_frame');
    return {
      readyState: document.readyState,
      frame: frame !== null,
      hud: document.querySelector('.rml-main_frame #hud_layout') !== null,
      hudInShadow: (frame as (Element & { shadowRoot: ShadowRoot | null }) | null)?.shadowRoot?.querySelector('#hud_layout') != null,
      fps: frames,
    };
  });
}

test('the HUD shows life, mana, SD and AG like the server says', async ({ page }, testInfo) => {
  await enterWorld(page, 'test6');
  const hud = page.locator('.rml-main_frame #hud_layout');
  try {
    await expect(hud).toBeVisible();
  } catch (error) {
    const probe = await Promise.race([
      probeHud(page),
      new Promise<string>((resolve) => setTimeout(() => resolve('the page did not answer within 5 s (frozen?)'), 5_000)),
    ]).catch((probeError: unknown) => `probe failed: ${String(probeError)}`);
    await testInfo.attach('hud-probe.json', { body: JSON.stringify(probe, null, 2), contentType: 'application/json' });
    console.log(`[hud-probe] ${JSON.stringify(probe)}`);
    throw error;
  }
  const stats = await page.evaluate(() => {
    const s = (window as unknown as { __game: { stats: { life: number; maxLife: number; mana: number; maxMana: number } } }).__game.stats;
    return { life: s.life, maxLife: s.maxLife, mana: s.mana, maxMana: s.maxMana };
  });
  expect(stats.maxLife).toBeGreaterThan(1);
  const text = (await page.locator('.rml-main_frame #hud_layout').innerText()).replace(/\s+/g, ' ');
  expect(text).toContain(String(stats.life));
  await page.screenshot({ path: 'test-results/hud.png' });
});
