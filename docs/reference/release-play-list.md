# Pre-Release Play List (All 4 Realms)

Every release is checked against all four realms: **Season 6.3 (`s6`)**, **Season 9 (`s9`)**, **Arena (`arena`)**, and **Classic 0.97d (`classic`)**.

## 1. Automated Playwright Suite (`client/web/tests/e2e/play-list.spec.ts`)
Run against an isolated demo server (`HNMO_E2E_ISOLATED_DEMO=1`):

```powershell
$env:HNMO_E2E_ISOLATED_DEMO="1"
$env:HNMO_DEVELOPER_HUB="off"
npx playwright test tests/e2e/play-list.spec.ts
```

Optional filter for a single realm: `HNMO_PLAYLIST_REALMS=s6` (or `s9`, `arena`, `classic`).

| # | Check | What runs automatically | Estimated time/realm |
|---|-------|-------------------------|----------------------|
| 1 | Log in | Sign in and pick realm server | ~15 s |
| 2 | Create a character | Create temporary character when a slot is free | ~15 s |
| 3 | Warp | Move between Lorencia and Devias | ~20 s |
| 4 | Fight | Exit east gate, attack and damage/kill monster | ~30 s |
| 5 | Pick up | Collect dropped item/zen | ~15 s |
| 6 | Drop | Drop an item from bag and verify slot frees | ~10 s |
| 7 | NPC shop | Talk to Hanzo Blacksmith and buy an item | ~20 s |
| 8 | Vault | Talk to Safety Guardian and move item to vault | ~20 s |
| 9 | Mix | Talk to Chaos Goblin in Noria (skipped on Classic) | ~20 s |
| 10 | Quest | Talk to Elf Soldier in Lorencia | ~15 s |
| 11 | Guild | Talk to Guild Master in Devias | ~15 s |
| 12 | One event | Verify supported event plan & entry readiness | ~10 s |
| 13 | Log out & in again | Re-enter character; verify zen, level, bag count persist | ~20 s |
| 14 | Party | 2-player invite, accept, 2-member state, leave | ~30 s |
| 15 | Trade | 2-player trade request, accept, open, cancel/complete | ~30 s |
| 16 | Personal store | Open personal store window (`S`) and close | ~15 s |

**Total automated time**: ~5 min per realm (~20 min for all 4 realms).

## 2. Human Release Checks (~5 min total)
Before signing off a release, a person checks:
- **Desktop client launch**: Start via launcher, verify login, character stage, and smooth movement/combat feel.
- **Visual & audio polish**: Check 3D animations, skill effects, sound/music, and EN/VI text fit across HUD and dialogs.
- **Timed live event**: Join one live scheduled event (Blood Castle / Devil Square / Chaos Castle / Arena match) when on schedule.
