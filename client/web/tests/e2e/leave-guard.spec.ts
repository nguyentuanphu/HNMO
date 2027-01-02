import { test, expect } from '@playwright/test';

test.describe('leaveGuard beforeunload prompt (N129)', () => {
  test('does not prompt on login page, prompts on reload when armed, stay keeps page alive, disarm clears prompt', async ({ page }) => {
    const dialogs: string[] = [];
    page.on('dialog', async (dialog) => {
      dialogs.push(dialog.type());
      await dialog.dismiss();
    });

    await page.goto('/index.html');
    await page.click('body');
    await page.reload();
    expect(dialogs).toEqual([]);

    // Arm guard like entering the world does (after a user gesture).
    await page.click('body');
    await page.evaluate(async () => {
      const { setLeaveGuardActive } = await import('/js/ui/leaveGuard.js' as string);
      (window as any).__stayMarker = 'alive';
      setLeaveGuardActive(true);
    });

    // Reload triggers beforeunload; dismissing ("Stay") keeps the page alive.
    await page.reload({ timeout: 3000 }).catch(() => undefined);
    expect(dialogs).toContain('beforeunload');
    expect(await page.evaluate(() => (window as any).__stayMarker)).toBe('alive');

    // Disarming (change server / log out / disconnect) removes the prompt.
    dialogs.length = 0;
    await page.evaluate(async () => {
      const { setLeaveGuardActive } = await import('/js/ui/leaveGuard.js' as string);
      setLeaveGuardActive(false);
    });
    await page.reload();
    expect(dialogs).toEqual([]);
  });
});
