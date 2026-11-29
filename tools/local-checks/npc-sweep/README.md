# NPC sweep (on-demand probe)

Clicks every NPC on every Season 6 map in the web game and records which ones answer. It is a **probe, not a pass/fail
test**: nothing in CI runs it, and a red map is a list of findings to read, not a broken build.

What it does: for each map in `docs/audit/data/probes/mapcheck/spawns.json` it logs in as `testgm`. The packet observer
(every frame of the game connection, numbered, per connection) is installed before the first page loads, so it sees the
warp too. Per NPC: warp next to it with `/move` / `/teleport`; once map, hero cell, loaded world and NPC agree and no old window
is open, take the **baseline** (the observer's sequence number; only frames after it, of the same connection, count). Pick the
NPC by season, map, spawn key, type and runtime object id, click it on `#view`, read back **what the game picked**
(`__game.debug.lastPick`), then wait in three phases with their own limits (path 20 s, response 5 s, which covers the
merchant's 500 ms delay, render 5 s). `response-evidence.ts` decides the class from the baseline, the pick, the decoded request
(C3 30 `TalkToNpcRequest` with the right NpcId), the reply (C1 01 `ObjectMessage` with `ObjectId & 0x7fff`, or C3 30
`NpcWindowResponse`) and the presentation (balloon over the right speaker with the right text in `speechBubbles()` and, when the NPC
is in view, in the page; or a new window of the kind's UI, see `WINDOW_UI`). Unit tests, no browser:
`node --test tools/local-checks/npc-sweep/response-evidence.test.mjs`.

Classes: `PASS`, `HITBOX` (the click picked something else), `PATHFINDING` (never in reach), `PACKET_SEND` (no request, or for
another id), `NO_CORRELATED_REPLY`, `RENDERING` (right packet, missing or wrong balloon / window), `UNIMPLEMENTED`,
`EXPECTED_REFUSAL`, `DEFERRED_INSTANCE` (instance-only maps: listed, not probed) and `PROBE_ERROR` (no trustworthy baseline, a
reconnect, a reply that can't be attributed, an old window open: the result says nothing about the NPC). A map is red when any NPC
is not `PASS`, `EXPECTED_REFUSAL` or `DEFERRED_INSTANCE`. Noise (Welcome text, events, background chat, warps, other NPCs' lines,
windows open before) is printed next to the verdict, never counted as a reply. Each map also writes
`npc-sweep-map.json` into Playwright's output folder.

Not picked up by CI or by `npx playwright test`: the default config (`client/web/playwright.config.ts`) has
`testDir: tests/e2e`, and this folder has its own `playwright.npc-sweep.config.ts`. `tsconfig.tests.json` includes
only `client/web/tests`, so `npm run typecheck` does not cover these two files either.

## Run

Needs the demo server (data in memory) and the web client, as in `client/web/tests/e2e/README.md`:

```bash
export HNMO_DEVELOPER_HUB=off
dotnet run --project server/src/Startup -c Release -- -demo -autostart -resolveIP:loopback   # terminal 1
cd client/web && npm ci && npm start                                                         # terminal 2 (port 8081)
# terminal 3, from client/web (the script finds the repo root from there; NODE_PATH lets it find Playwright):
cd client/web
NODE_PATH="$PWD/node_modules" npx playwright test --config ../../tools/local-checks/npc-sweep/playwright.npc-sweep.config.ts
# one map only:   ... -g "map 79 "
# another URL:    BASE_URL=http://127.0.0.1:8080 ...
```

The whole set (16 maps, 109 NPCs) took about 22 minutes on the owner's PC (29 Nov run: 9 maps green, 7 red).

## Known results (not bugs of the probe)

From the first sweep (PR #328, 23 Nov; some may be fixed since, so re-run before trusting this list):

- `ObjectMessage` (`C1 01`) dialog not handled: 371 Leo the Helper, 235 Sebina the Priest, 406 Apostle Devin,
  241 Royal Guard Captain Lorence, 229 Marlon.
- `NpcWindowResponse` (`C3 30`) kinds not handled: 226 Trainer (07), 256 Lahap / 546 Raul (09), 452 Seed Master (17),
  453 Seed Researcher (18), 547 Julia (25), 579 David (26).
- 236 Golden Archer answers with nothing.
- 478 Delgado (Lucky Coins): the server answers "not implemented yet".

Check on 29 Nov (map 79 only, demo): 546 Raul and 547 Julia now answer (OK), so the `C3 30` list above is partly
fixed. 545 Christine counts as OK only because of the "Welcome to ..." line (the harness note below).

False reports (the probe says DEAD or fails but the NPC works): the owner's two cases are not recorded in the
repository; add them here.

Harness notes: the baseline comes after the warp, so "Welcome to <map>." is never NPC output; the response limit is past the
server's 500 ms talk delay. Windows of a kind that `WINDOW_UI` doesn't list are `UNIMPLEMENTED` until the kind's UI is added there.
