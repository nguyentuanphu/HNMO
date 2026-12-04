# #509 speech balloon: port from #508 + in-page expiry timing (S6.3, S9)

Date: 04/12/2026 (Sydney). Worktree `D:\WorkSpace\HNMO-509balloon`, branch `claude/509-balloon`. Local commits only: nothing was pushed or merged, and the PR was not touched.

## Bases

| | SHA |
|---|---|
| Audit base in the brief (#509 at audit) | `d731cf663df2779d81e496c44ed834e80d697f44` |
| Actual base (#509 head) | `7fc450d23651ad9e54e32ff580782ddc778c4547` |
| Final tested head | `33c2103d817cd2f62767e9e7aa33c03e367e33bb` |

- Between d731cf663 and 7fc450d23, `object-message.spec.ts` did not change. The only `client/web` changes there are S9 leak-guard tooling. So no hunk was already present, and all were ported.
- The #508 objects were not in this repo. I fetched them from `D:\WorkSpace\HNMO-c508` (head 87f83641a).
- `git log --ancestry-path 31270d30d^..47974ae8b -- spec` returns only those two commits.
- `git apply --check` of 31270d30d against the actual base: OK.

## Commits (all test-only, one file)

1. `7fcf094eb`: port of **31270d30d**, the whole patch.
2. `1824dd347`: the **two lines** hunk of **47974ae8b**, plus the **:54 hunk of ebb50a22c** (one balloon, read in the page). The real-click hunk was left out.
3. `8ebc46be5`: the timing regression. `observeBalloon()` runs as one `page.evaluate`:
   - builds the packet first;
   - starts a MutationObserver, a requestAnimationFrame loop and a 10 ms timer;
   - takes `t0` right before the synchronous dispatch;
   - takes a state snapshot at once.

   TTL is computed independently as `(160 + 2·len(trim)) × 40`. The bounds are:
   - state and label present at TTL − 250 ms;
   - state gone by TTL + 250 ms;
   - label visible within 750 ms;
   - nothing comes back afterwards;
   - at most one label;
   - the label sits under the speaker's name box.

   A sample gap that straddles a bound is reported as INCONCLUSIVE, and so is a fixture that moved (map, speaker range or on-screen, `visibilityState`, other speech). The one-balloon case uses the same observation.
4. `5c61185ce`: the map-change case dispatches, sees the label and sends `/move` in one page call. It uses an 11.2 s line, and a new map arriving after TTL − 250 ms counts as INCONCLUSIVE. Reason: S6 failed it 2/5 because a dispatch round trip took 23.5 s, as seen in the trace.
5. `59870bc37`: two lines moved to the observer, because the ported `waitForFunction` timed out 1/5 on S6. The map case takes the nearest NPC in range.
6. `6afab8c27`: if no NPC is on screen, the hero walks near one. S9's fresh character starts with none in view.
7. `ab3fe2178`: waits for steady frames before `t0` (no gap over 400 ms for 2 s, at most 30 s). A page stall across the 750 ms bound counts as INCONCLUSIVE. Reason: S9 stalled for 2.5 s after the dispatch.
8. `33c2103d8`, three fixture fixes found on S9:
   - The label's upper bound is now TTL + 250 ms + the run's median frame gap (`domUpper`). One S9 run removed the label 290 ms after TTL, with dense samples and no stall. That is the next game frame on software WebGL, where the median frame gap is about 175 ms.
   - An NPC is chosen only if its label fits on screen. One S9 run picked an NPC whose label was above the top edge.
   - The chat check now asserts that no *added* line carries the balloon text or the speaker's name. A Kanturu server announcement had changed the chat during a run.

`git diff --check 7fc450d23 33c2103d8`: clean.

`git diff --name-status 7fc450d23 33c2103d8`: `M client/web/tests/e2e/object-message.spec.ts` only (+351 −47).

**The desktop i129/i135 code is untouched.** No runtime bug was proven, so there is no web fix.

## Checks without a browser

| Check | Result |
|---|---|
| `npm run typecheck` | pass |
| `npm run build` | pass (it rewrites the tracked `world-editor.js`; I reverted that) |
| `node --test tests/speech-balloons.test.mjs` | 3/3 pass |

## Stacks and verified realm

| Realm | Web build | Game server | Evidence the realm was entered |
|---|---|---|---|
| **S6.3** | #509 worktree bridge on `:8282` (`Relay__SendClientAddress=false`, `HNMO__DataPath=HNMO-c508\client\src\bin\Data`) | c508 demo, connect 44406 | `seasons.json` lists s9=null. In-page `currentSeason()`=`s6`. The bridge connects to 45902, which is owned by the c508 `HNMO.Startup.exe -demo` |
| **S9** | #509 bridge on `:8283` (ConnectServerPort 44416, SeasonNine on → 44516, S9 data `qa-i129-pkg\Data_S9`, admin 18095/18096) | `qa-i129-pkg`. It was not running, so I started it and later stopped it via `/api/control/shutdown` | `currentSeason()`=`s9` in every run. The bridge connects to 48002, which `server-s9.log` lists as its listener (pid 26444). testgm/testgmDk appear in `server-s9.log` |

Evidence: `D:\WorkSpace\qa-i135\balloon-509\realm-evidence.txt`.

Side finding (not balloon-related): with `HNMO__DataPath` set to the package's packed `Data`, the stage fails on World75 (404s) and the S9 column stays stuck on "Checking…", even though the server list loads. The package's own web at 18081 showed the same stuck column. Pointing the S6 data at `HNMO-c508\client\src\bin\Data` fixed it for my bridge.

## Commands (on 33c2103d8)

```
cd client/web; HNMO_DEVELOPER_HUB=off
BASE_URL=http://127.0.0.1:8283 HNMO_SEASON_COLUMN=s9 npx playwright test tests/e2e/object-message.spec.ts --grep 'ObjectMessage shows|two lines|balloon expires|leaving the map' --workers=1 --retries=0 --repeat-each=5 --trace=on --reporter=line --output D:/WorkSpace/qa-i135/balloon-509/s9-results
BASE_URL=http://127.0.0.1:8282 HNMO_SEASON_COLUMN=s6 (same) --output D:/WorkSpace/qa-i135/balloon-509/s6-results
```

Fixture: headless Chromium with software WebGL, as in the Playwright config. The median frame gap was about 158 ms on S6 and about 175 ms on S9. After the warm-up, the maximum sample gap was 17–43 ms.

## Results

| Realm | SHA | Runs | Result |
|---|---|---|---|
| **S6.3** | 33c2103d8 | 20/20 (4 cases × 5, retries 0) | **PASS** |
| **S9** | 33c2103d8 | 20/20 (4 cases × 5, retries 0) | **PASS** |

Logs: `D:\WorkSpace\qa-i135\balloon-509\s6-run.log` and `s9-run.log`. Traces: `s6-results\*\trace.zip` and `s9-results\*\trace.zip`. Earlier passes, kept with their failures: `D:\WorkSpace\qa-i135\balloon-509\superseded\`.

### Timing (expiry case; ms after t0; TTL expected 8400 for every run)

State bound = TTL + 250 = 8650. Label bound = TTL + 250 + median frame (≈8808 on S6, ≈8825 on S9).

| realm | SHA | TTL expected | first DOM visible | state last present / first absent | DOM last present / first absent | max sampling gap | result |
|---|---|---|---|---|---|---|---|
| S6.3 | 33c2103d8 | 8400 | 186.5 | 8392.0 / 8400.9 | 8471.5 / 8482.0 | 43.0 | PASS |
| S6.3 | 33c2103d8 | 8400 | 343.8 | 8391.4 / 8401.4 | 8511.5 / 8520.3 | 21.7 | PASS |
| S6.3 | 33c2103d8 | 8400 | 205.6 | 8391.6 / 8402.6 | 8421.0 / 8427.7 | 27.1 | PASS |
| S6.3 | 33c2103d8 | 8400 | 165.9 | 8391.2 / 8400.7 | 8590.9 / 8597.0 | 39.6 | PASS |
| S6.3 | 33c2103d8 | 8400 | 338.0 | 8391.2 / 8401.1 | 8491.3 / 8496.9 | 31.8 | PASS |
| S9 | 33c2103d8 | 8400 | 367.4 | 8391.6 / 8401.8 | 8411.2 / 8417.7 | 30.5 | PASS |
| S9 | 33c2103d8 | 8400 | 17.3 | 8392.8 / 8402.8 | 8462.9 / 8469.7 | 33.8 | PASS |
| S9 | 33c2103d8 | 8400 | 371.8 | 8391.6 / 8404.8 | 8391.6 / 8404.8 | 36.0 | PASS |
| S9 | 33c2103d8 | 8400 | 189.7 | 8391.3 / 8401.1 | 8541.2 / 8550.9 | 29.8 | PASS |
| S9 | 33c2103d8 | 8400 | 188.6 | 8391.0 / 8400.3 | 8571.7 / 8584.6 | 17.3 | PASS |

In every run of both realms:
- the state snapshot `remainingMs` was about 8399.8 (recorded only, not used as the expectation);
- there was at most one label, nothing came back, and the map, speaker and page visibility were stable.

Map change, all 10 runs: the state was cleared 8–20 ms after the `/move` was sent, the label 1.6–2.9 s later, and the new map arrived 3.1–4.7 s in. All of this is well before TTL − 250 = 10950, and nothing came back.

Two lines: 10/10, showing `First…\nSecond…` with exactly one visible label. Chat: no balloon line in 20/20 runs.

## Negative controls

Run on S6.3 with the real lifecycle and the same fixture and assertions. Each control was one run of `--grep 'balloon expires'` with its temporary patch applied and built. Afterwards I reverted the patch and rebuilt, the tree was clean, and a baseline run after all three passed (1/1).

Logs and traces: `D:\WorkSpace\qa-i135\balloon-509\controls\`. Patches: `control-{A,B,C}.patch` in my scratchpad.

| Control | Temporary mutation | Observed | Assertion that caught it |
|---|---|---|---|
| A: state expires early | `main.ts` `updateLabels`: 500 ms after the label is first drawn, `expiresAt = now` (snapshot still 8399.8) | state 521.1 / 532.9, DOM 553.0 / 558.1 | `state still present at TTL - 250 = 8150 ms` and `DOM label still present at TTL - 250 = 8150 ms` |
| B: deadline +2 s after snapshot | `speechBalloons.show`: `setTimeout(() => expiresAt += 2000, 0)` (snapshot 8399.8) | state and DOM still present at 9901.9 (end of watch) | `state gone by 8650 ms (last present 9901.9…)` and `DOM label gone by 8813.2 ms`. The old `lifetime + 30 000` poll would pass this |
| C: DOM outlives state | `main.ts` cleanup loop keeps label elements that hold a `.label-speech` | state 8392.4 / 8402.0 (passes), DOM 9901.9 / never | only `DOM label gone by 8810 ms` |

## Cleanup

- Stopped my bridges on 8282 and 8283.
- Stopped the `qa-i129-pkg` package, which I had started, gracefully via the shutdown API.
- Never touched the 8081 demo or the 8181 bench.
- The worktree is clean at 33c2103d8.
