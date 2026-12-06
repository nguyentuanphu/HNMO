# PR #509 trade e2e failure: audit (run 47077418867, job 144152174788, shard 10)

Evidence: artifact `web-e2e-report-10` (server.log, web.log, error-context x2, retry trace.zip) and the job log. Copies are in
`C:\Users\nguye\AppData\Local\Temp\claude\5533083a9bf48040\b1315bef-9c1d-4014-b4e2-523969908afa\scratchpad\trade509\`.
The timing script is `D:\WorkSpace\HNMO-c508\client\web\tests-local\trade_timing.py`.

## What is ruled out (both attempts)
- **PROXY bug (abed99163):** ruled out. server.log (09:39:43 to 10:09:34) has no exception, no `InvalidPacketHeader`/`50 52 4F`, and no disconnect lines. The retry snapshot shows no "server closed the connection".
- **Page errors:** none. The retry console has only 404s (393 and 396), THREE warnings, and 3 "Model missing" lines. The local runs show the same kinds of messages, in larger numbers.
- **Server trade logging:** none exists. TradeRequestHandlerPlugIn.cs:36-39 (TradePartnerNotFound) and TradeRequestAction.cs:22-80 refuse without logging, apart from the template-player check. So server.log cannot show the request.

## Attempt 1: fails at trade.spec.ts:71 (B's confirm box never appears in 60 s)
- Job log: the attempt starts at 09:50:28.7, the retry at 09:52:17.5. That leaves about 45 s before the 60 s click wait, so lines 57-70 ran quickly. That rules out a fixture or pathfinding stall. idOfB was not null, so A saw B and requestTrade ran.
- The call log shows only "waiting for locator" for the whole 60 s. No `.confirm-dialog` was ever attached in B.
- This attempt has no trace (trace is on-first-retry) and no page snapshot (the test uses the `browser` fixture). It is **UNVERIFIED** which hop broke:
  - the client level gate (tradeWindow.ts:151-154)
  - a silent server refusal (state, account safety, `/requests off`, or the partner not observed)
  - the C3 0x36 not reaching B
  - the gameDialogs.ts:166 openDocument not resolving
- In the same shard, trade-vault-session.spec passed this exact step with the same accounts 4 minutes earlier, so the server configuration allows the trade.
- Classification: **unknown; consistent with a slow runner, but not proven.**

## Retry: fails at trade.spec.ts:66-67 (toPass 120 s)
- **Visibility worked.** B walked to (144,120), next to A at (145,119); the trace snapshot at 883228 shows it. A's character list already contained B: the inner `not toBeNull` passed at 879055 and again at 896676, but its evaluate came back after the 30 s poll and the 120 s toPass had expired.
- **Slow runner, proven for this window.**
  - The same traced calls take 0.1-8 s locally but took 9.3 s (line 64), 49.9 s (line 65), 54.7 s and 27.4 s (line 62) on CI.
  - Page side, call@69 (idOfB): the before-snapshot took 14 s, the evaluate finished 0.2 s later, and the after-snapshot took 40.5 s.
  - call@67 (B walks): the after-snapshot took 35 s.
  - So the time went into the trace capture on a starved runner, not into game code.
  - The fps on the HUD is **not** the discriminator: CI showed 2 fps, local showed 2-8 fps on the same machine that passes.
- Classification: **slow runner, amplified by retry tracing.** It is not fixture, gameplay, server, or PROXY.

## walk-resume.spec.ts:26 (flaky)
- In the #509 version, lines 97-98 walk with one evaluate and wait in a second one, for `goal && x <= 172`.
- "134,129" is TOWN: the whole walk finished before the loop saw it, and the 30 s guard then threw.
- This is a test race on a slow page. #508 fixes it: one evaluate, and a break when `!goal`. Note that the case is then not exercised.

## Local runs (#508 tree, :8081, trace on, retries 0)
- trade.spec x5: **5/5 passed** (11.3 min).
  - Line 67 toPass: 6.3 / 14.9 / 11.8 / 13.9 / 11.4 s.
  - Line 71 click: 15.0 / 10.9 / 11.1 / 11.9 / 9.1 s. The dialog was attached about 10 s after requestTrade in run 1.
- walk-resume x1: **passed** (56.4 s).
- The #508 diff (4bf0e256e..HEAD, 14 files) relevant here:
  - PacketPipeReaderBase PROXY skip
  - online.ts monster re-add smoothing (monsters only, remove():257)
  - the walk-resume and touch test fixes
  - None of it touches the trade path.

## Smallest fix and the missing instrumentation (not applied)
```diff
--- client/web/tests/e2e/trade.spec.ts
@@ -66 +66 @@
-    await expect.poll(idOfB, { timeout: 30_000 }).not.toBeNull();
+    await a.waitForFunction((name) => [...(window as unknown as Win).__game.online.characters.values()].some((c) => c.name === name), nameB, { timeout: 30_000, polling: 500 });
@@ -71 +71,6 @@
-  await b.click('.confirm-dialog .confirm-ok', { timeout: 60_000 }); // the in-game question
+  await b.click('.confirm-dialog .confirm-ok', { timeout: 60_000 }).catch(async (error: Error) => {
+    const state = (page: Page) => page.evaluate(() => { const g = (window as any).__game; return { cell: g.online.hero.cell, players: [...g.online.characters.values()].filter((c: any) => c.kind === 'player').map((c: any) => `${c.id}:${c.name}`), open: g.trade.isOpen, requestPending: g.trade.requestPending, dialog: document.querySelector('.confirm-dialog')?.className ?? null }; });
+    await test.info().attach('trade-request', { contentType: 'application/json', body: JSON.stringify({ a: await state(a), b: await state(b), aScreen: await a.locator('body').ariaSnapshot(), bScreen: await b.locator('body').ariaSnapshot() }) });
+    throw error;
+  });
--- server/src/GameServer/MessageHandler/Trade/TradeRequestHandlerPlugIn.cs
         if (partner is null)
         {
+            player.Logger.LogInformation("Trade request from {Player} to id {Id}: not in view.", player.Name, message.PlayerId);
--- server/src/GameLogic/PlayerActions/Trade/TradeRequestAction.cs (each `return false`, e.g. line 71)
         if (!await partner.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false))
         {
+            player.Logger.LogInformation("Trade request to {Partner} refused: state {State}.", partner.Name, partner.PlayerState.CurrentState);
             return false;
```
- The waitForFunction change replaces one traced evaluate per poll with a single in-page wait, which removes the snapshot cost seen in the retry.
- With the attachment, the next attempt-1 failure would show:
  - `requestPending` true and `dialog` null: the dialog mount is stuck.
  - `requestPending` false: the packet never reached B. A's chat would name the server's reason.

## UNVERIFIED
- The hop that failed in attempt 1.
- Why trace snapshots took 14-40 s on CI. The trace stores every response body (39 MB, 951 files), but that is not shown to be the cause.
- Whether `waitForFunction` alone makes the retry pass on that runner.
