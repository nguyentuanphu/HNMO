# Pre-Release Play List (All 4 Realms)

Every release is checked against all four realms: **Season 6.3 (`s6`)**, **Season 9 (`s9`)**, **Arena (`arena`)**, and **Classic 0.97d (`classic`)**.

## 1. Automated Playwright Suite (`client/web/tests/e2e/play-list.spec.ts`)
Run against an isolated demo server (`HNMO_E2E_ISOLATED_DEMO=1`). By default all 4 realms run; filter with `HNMO_PLAYLIST_REALMS=s6` (or `s9`, `arena`, `classic`):

```powershell
$env:HNMO_E2E_ISOLATED_DEMO="1"
$env:HNMO_DEVELOPER_HUB="off"
npx playwright test tests/e2e/play-list.spec.ts
```

| # | Check | What the test actually verifies | Estimated time/realm |
|---|---|---|---|
| 1 | Log in | Sign in and pick realm server | ~15 s |
| 2 | Create a character | Requires a free slot on `test6`, creates a temporary character, and verifies it in `#characters` | ~15 s |
| 3 | Warp | Move between Lorencia and Devias | ~20 s |
| 4 | Fight | Exit east gate, attack and damage/kill monster | ~30 s |
| 5 | Pick up | Collect dropped item/zen | ~15 s |
| 6 | NPC shop | Talk to Hanzo Blacksmith (`.rml-npc_shop #panel`), buy an item, and verify bag count increases | ~20 s |
| 7 | Drop | Drop an item from bag and verify bag count decreases by 1 | ~10 s |
| 8 | Vault | Talk to Safety Guardian (`.rml-storage #panel`), move 1 item to vault, verify bag `-1` and vault `+1` | ~20 s |
| 9 | Mix | Talk to Chaos Goblin in Noria and verify `.rml-mix_inventory #panel` opens (skipped on Classic; does not execute a full mix) | ~20 s |
| 10 | Quest | Talk to Elf Soldier in Lorencia and verify `.rml-npc_dialogue #panel` opens | ~15 s |
| 11 | Guild | Talk to Guild Master in Devias and verify `.rml-guild_info #panel` / dialogue opens | ~15 s |
| 12 | One event | Checks `evaluateEventCompatibility` and `resolveLiveEventPlan` readiness (does not enter a timed live event) | ~10 s |
| 13 | Log out & in again | Re-enter character; verify zen, level, and exact `bagSnapshot` items persist | ~20 s |
| 14 | Party | 2-player invite, accept, 2-member state, leave | ~30 s |
| 15 | Trade | 2-player trade request, accept, open check, and cancel (does not complete an item transfer) | ~30 s |
| 16 | Personal store | Requires level >= 6; press `S`, verify `.rml-my_shop #panel` opens, and close | ~15 s |

**Total automated time**: ~5 min per realm (~20 min for all 4 realms).

## 2. Human Release Checks (~5 min total)
Before signing off a release, a person checks:
- **Desktop client launch**: Start via launcher, verify login, character stage, and smooth movement/combat feel.
- **Visual & audio polish**: Check 3D animations, skill effects, sound/music, and EN/VI text fit across HUD and dialogs.
- **Timed live event**: Join one live scheduled event (Blood Castle / Devil Square / Chaos Castle / Arena match) when on schedule.
- **Full mix & trade transfer**: Complete one Chaos Goblin mix and one 2-player trade transfer if not covered by dedicated specs.

## 3. Desktop Client Control Command Coverage (`MU_CONTROL_SOCKET`)
`client/web/tests/e2e/play-list-desktop.spec.ts` runs the first three control-command steps (**1. Log in**, **3. Warp**, **4. Fight**) when `MU_CONTROL_SOCKET` is set. Mapping of all 16 steps against `ControlDispatcher.cpp`:

| # | Step | Desktop Control Support | Commands Used / Gap |
|---|---|---|---|
| 1 | Log in | Yes | `login`, `select-char`, `state` |
| 2 | Create a character | No | No `create-char` control command (UI-only via `click-ui`/`type`) |
| 3 | Warp | Yes | `warp`, `state` |
| 4 | Fight | Yes | `nearby`, `attack` / `skill`, `state` |
| 5 | Pick up | Yes | `pickup`, `state` |
| 6 | NPC shop | Partial | `move` + `click-ui` / `ui npc_shop` (no dedicated `buy` command) |
| 7 | Drop | Partial | `drag-ui` / `click-ui` (no dedicated `drop` command) |
| 8 | Vault | Partial | `ui storage` + `drag-ui` / `click-ui` (no dedicated `vault` command) |
| 9 | Mix | Partial | `ui mix` + `drag-ui` / `click-ui` (no dedicated `mix` command) |
| 10 | Quest | Partial | `move` + `click-ui` |
| 11 | Guild | Partial | `move` + `click-ui` |
| 12 | One event | No | Timed live event |
| 13 | Log out & in again | Yes | `logout`, `select-char`, `state` |
| 14 | Party | Yes | `party` (2-client control sockets) |
| 15 | Trade | Yes | `trade` (2-client control sockets) |
| 16 | Personal store | Partial | `ui my_shop` / `hotkey` `S` + `click-ui` |
