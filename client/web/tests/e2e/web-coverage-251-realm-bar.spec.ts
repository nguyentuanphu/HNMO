// Functional test for web coverage item 251 (realmStatusBar.ts :: mountRealmBar).
import { test, expect } from '@playwright/test';

test('251: mountRealmBar shows unreachable realms, triggers retry, hides when open, and cleans up', async ({ page }) => {
  await page.goto('/index.html');
  const res = await page.evaluate(async () => {
    const load = (file: string) => import(`/js/${file}.js` as string);
    const { mountRealmBar } = await load('ui/realmStatusBar');
    let retried = 0;
    const listeners = new Set<() => void>();
    let s9State: 'unknown' | 'active' = 'unknown';

    const source = {
      realm: (key: string) => ({
        state: key === 's9' ? s9State : 'active',
        reason: key === 's9' && s9State === 'unknown' ? 'unreachable' : null,
        stale: false,
      }),
      subscribe: (fn: () => void) => { listeners.add(fn); return () => listeners.delete(fn); },
      retry: () => { retried++; },
    };

    const stop = mountRealmBar(source as never, false);
    const bar = document.getElementById('realmStatus')!;
    const retryBtn = document.getElementById('realmRetry') as HTMLButtonElement;
    const initiallyVisible = !bar.hidden && !retryBtn.hidden;
    retryBtn.click();

    s9State = 'active';
    for (const fn of listeners) fn();
    const hiddenWhenOpen = bar.hidden && retryBtn.hidden;

    stop();
    const removedAfterStop = document.getElementById('realmStatus') === null;
    return { initiallyVisible, retried, hiddenWhenOpen, removedAfterStop };
  });

  expect(res.initiallyVisible).toBe(true);
  expect(res.retried).toBe(1);
  expect(res.hiddenWhenOpen).toBe(true);
  expect(res.removedAfterStop).toBe(true);
});
