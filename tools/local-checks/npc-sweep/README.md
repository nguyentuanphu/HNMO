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

## How to read the results

One line per NPC: `CLASS map=.. npc=.. (name) :: reason [phases] noise=[..]`. First decide if the line is the game's or the tool's:

- **Tool says something about the game** (real findings): `UNIMPLEMENTED` (the web opens nothing or says "not yet supported", or the
  server says "not implemented yet"), `NO_CORRELATED_REPLY` (a request went out, nothing came back that belongs to this NPC; check
  the server side before blaming the web), `RENDERING` (right packet, wrong or missing window / balloon), `PACKET_SEND`.
- **Tool's own trouble** (look at the probe first): `PROBE_ERROR` (no trustworthy baseline: warp not confirmed, NPC not in view,
  an old window open), `HITBOX` (the click landed on a monster standing in front of the NPC; move the camera or the cell, not a bug
  until shown otherwise), `PATHFINDING`.
- **Green on purpose**: `PASS`, `EXPECTED_REFUSAL`, `DEFERRED_INSTANCE`, `WANDERING_ABSENT` (a wandering merchant, spawned by the server
  on a timer, was not in the world: Marlon 229, Zyro 568, the merchants 248 and 250).

Window kinds (byte 3 of C3 30) and the UI the web shows are in `WINDOW_UI` (read from `ui/itemWindows.ts`, `ui/mixWindow.ts`,
`ui/npcWindows.ts`, the event windows): shops 0/1 open `rml-npc_shop` beside the bag (`purchase_shop` is a player's store), vault 2
`rml-storage`, mixes 3/7/17-19/21/22 `rml-mix_inventory`, 9/23/24/18/37 first a menu or a question (`rml-generic_menu_dialog`,
`rml-generic_confirm_dialog`). `WINDOW_NOT_SUPPORTED` lists kinds the web answers with "not yet supported" (25 Stat Re-Initializer, 38
Lucky Item). `CLIENT_DIALOG_NPCS` lists NPCs the server leaves silent because the desktop opens its own dialog (Quarrel 407, Gatekeeper
408). Add a kind to the table only after reading what the web opens for it.

Tool errors fixed on 30 Nov (they made good NPCs look red):
- The render wait ended at the first new window; a shop opens the bag first and the shop 1-2 s later (Christine 545 "RENDERING").
- The table said `purchase_shop` for shops and had no entries for kinds 7, 9, 17-19, 22-24; Julia 37 opens a confirm dialog.
- A warp to an NPC standing on a blocked tile (Gatekeeper 408, 119,168) is undone by the server after about 0.5 s (it puts the hero
  at the safezone); the old poll saw "arrived" once. The probe now checks the hero is still there 1.5 s later and otherwise
  teleports to the nearest walkable tile. "Warp never confirmed" and `/move` over 15 s were this, not slow loading (a `/move` took
  about 0.5 s here).

## Results of 30 Nov (maps 0, 2, 3, 34, 41, 79; demo server, this branch)

Map 79: 3/3 PASS. Map 41: Gatekeeper 408 UNIMPLEMENTED, a real gap: the desktop opens a confirm dialog on click and sends
`EnterOnGatekeeperRequest`, the web has no dialog (PARITY.md lists the Balgass quest dialogs as not done). Quarrel 407 on map 34 is
the same case but was not reached (HITBOX). Still red and not yet analysed one by one (check the server first): NO_CORRELATED_REPLY
for 257 Shadow Phantom Soldier, 543/544 Gens stewards, 566 Tercia, 568 Zyro, 236 Golden Archer; UNIMPLEMENTED "not implemented yet" from
the server for 247, 249, 224, 478 and the Crywolf altars 205-209; HITBOX for 230, 247, 250; PROBE_ERROR for 204 on map 34.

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
