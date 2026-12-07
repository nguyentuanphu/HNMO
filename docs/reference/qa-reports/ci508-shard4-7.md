# CI #508 run 47080008923, shards 4 and 7

Server logs for both shards have no InvalidPacketHeader, PROXY or disconnect lines. None of the three failures traces back to a #508 change.

## Shard 4: chaos.spec.ts:25 (failed on both attempts). The bug is in the test and was already there.
- Failing assertion: `chaos.spec.ts:36` `expect.poll(goblin).not.toBeNull()` waited 90 s on both attempts. It was test 1 of the shard on a fresh server, so no state was left over from earlier tests.
- Proven: the retry trace shows `walkTo({181,105})` returned **false**, and the hero stayed at Noria (172,116).
- Proven locally with the probe `tests-local/ci508-chaos-probe.spec.ts`: cell (181,105) has flag 5, which is NOMOVE, so the cell is blocked and `findPath` returns []. `walkTo` was false in all 6 out of 6 tries. `/move noria` puts the hero at a random cell between x 171–176 and y 108–116. The test passes only when that cell is already within view of the goblin at (180,103). CI landed at (172,116), which is too far.
- The same failure already showed up on #509 (`chaos.spec.ts:36`, marked flaky), and #509 does not have the #508 changes.
- Local run: chaos passed 1 of 1.
- Fix:
```diff
-  await page.evaluate(() => (window as unknown as Win).__game.online.walkTo({ x: 181, y: 105 }));
+  await page.evaluate(() => { const g = (window as unknown as Win & { __game: { world: { flags: Uint8Array } } }).__game;
+    const ok = [[0, 2], [1, 2], [-1, 2], [2, 1], [-2, 1], [0, -2]].some(([dx, dy]) => (g.world.flags[(103 + dy) * 256 + 180 + dx] & 0x0c) === 0 && g.online.walkTo({ x: 180 + dx, y: 103 + dy }));
+    if (!ok) throw new Error('no walkable cell next to the Chaos Goblin'); });
```

## Shard 7: pets.spec.ts:114 Fenrir (failed on both attempts, not flaky). The runner was too slow for the test.
- Attempt 1: `pets.spec.ts:156` `toContain` got action 0. The poll saw an action of 1 or more, but by the next read the 3-cell walk had already ended.
- Retry: `pets.spec.ts:154` poll never saw an action of 1 or more in 30 s, even though `walkTo(173,126)` returned true. In the trace, each `evaluate` took 3–6 s, and the page ran at 2 fps, so the short walk finished between samples.
- Proven: the timing above. Hypothesis: the runner was slower than usual; the test passed on #508's previous head and on #509.
- Local runs: 2 of 2 passed.
- Fix: record actions inside the page every animation frame while walking, then `expect(seen.some(a => a === 1 || a === 2))`. Also walk more than 3 cells.

## Shard 7: onboarding.spec.ts:187 (flaky: failed, then passed on retry). Also flaky on #508's previous head, so the same failure existed before.
- `onboarding.spec.ts:225` `#guideOnboarding.click` timed out after 360 s waiting for the button to be "visible, enabled and stable". The page ran at 4 fps.
- Hypothesis (not proven): the onboarding panel, opened with real server state, hid the `#guide` overlay after line 224's check.
- Local run: 1 of 1 passed.
- Fix: put `await expect(page.locator('#guide')).toBeVisible()` and the click inside `expect(async () => {...}).toPass()`, with `#guideButton` re-clicked inside it.

The demo server didn't appear disturbed during the local runs.
