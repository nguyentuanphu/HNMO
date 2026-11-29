# NPC sweep (on-demand probe)

Clicks every NPC on every Season 6 map in the web game and records which ones answer. It is a **probe, not a pass/fail
test**: nothing in CI runs it, and a red map is a list of findings to read, not a broken build.

What it does: for each map in `docs/audit/data/probes/mapcheck/spawns.json` (instance-only maps skipped) it logs in as
`testgm`, warps next to each NPC with the GM commands `/move` and `/teleport`, projects the NPC's model onto `#view`,
clicks it and waits for a window, dialog, chat line or system message. Per NPC it prints `OK:` or `DEAD:` (with the
packets the server sent), and also `WARP_FAIL`, `NO_CLICK_BOX(...)` and `SKIP_UNSPAWNED`. A map is red when at least
one NPC is `DEAD`, `WARP_FAIL` or `NO_CLICK_BOX`.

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

Harness notes from #328: read the system log only after the warp and the NPC check (so "Welcome to <map>." does not
count as NPC output), and wait past the server's 500 ms talk delay before asserting.
