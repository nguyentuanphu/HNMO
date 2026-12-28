# Trial List — 29 Dec (1.0.9)

> Collected from `nguyentuanphu/HNMspare` issues `3–11` and `15` (editor: `AD`).
> **Status:** Complete for **AD**, **AE**, **AF**, **HVR**, and **AB** (`i455` rewrite pending); **AN** (`i362`, `i367`, `i368-storage` included; `i368-movement` pending); **AL** (`i207`, `i343`, `i344`, `i347`, `i495`) and **AS** (`i398`, `i409`, `i440`, `i485`, `i486`, `i493`) pending their posts.

---

## What Still Has to Be Tried by Hand (Sorted by Realm)

Start each realm once and run all its manual rows in one pass:

### 1. Launcher / Hub / Host Bridge (No Game Realm Needed)
- **`i501` (AE)** — Desktop Launcher: click **"Use a password instead"** and confirm the username/password form opens with visible inputs (not blank).
- **`i380` (AF)** — Hub Internet Check: test from a real public IP/tunnel (made-up local servers only test SSRF/refusal, not outside-in TCP/HTTPS reachability).
- **`i497` (AF)** — Google Link Callback: run Hub host-link flow against local HNMO bridge `:18095` and verify `GET /auth/callback` returns to Admin Panel without `404`.
- *Note:* `i366`, `i431`, `i456`, `i478`, `i489` (AF) are already proven by `hub-next` tests and can be spot-checked on the local trial Hub with made-up servers.

### 2. Admin Panel (`:18095`, Shared Across Realms)
- **`i507` (AE)** — Bots page (EN & VI): confirm helper text explicitly states **"Start new bots at level 1"** only affects newly created bots and leaves existing bots unchanged.
- **`i388` (AD)** — Spot-check UI switches in Content Activation, Gameplay Rules, and Rate Tuning.

### 3. All Realms (`s6`, `s9`, `arena`, `classic`) — Desktop & Web
- **`i508` (AE)** — Desktop client: open Merchant NPC or Inventory repair mode and click **Repair / Repair All** on damaged gear; verify durability restores and Zen deducts.
- **`i506` (AE)** — Game Server lifecycle: tick delete-and-recreate bots, stop and restart Game Server; verify `IsBot=true` accounts recreate without touching `IsBot=false`.
- **`i367` (AN)** — Live Desktop & Web client: open NPC dialog / Chaos Machine / Cash Shop / trade / party invite, then die (`heroDied`) or change map; verify dialogs/invites close cleanly and crafting items return.
- **`i362` (AN)** — Live Desktop/Web Escrow contract + coin reward flow (DB plug-in layer already proven by `EscrowPostgreSqlTests` 29/29).
- **`i368` (AN)** — Storage overflow relocation/recovery (pending `StorageOverflowPostgresTests` run; movement anti-jump check row pending AN's resend).
- **`i388` (AD)** — In-game spot-check of configured respawn wait seconds, absent-master succession, and disabled skill/quest blocking.

### 4. Season 6.3, Season 9, Arena (`s6`, `s9`, `arena`) — Web Game (`:18080`)
- **`i490` (AD)** — Talk to Senior of the Castle NPC, open **Lord's Mix** (`castle_window`), and open **Bag** (`I` / `V`) at `1280x720` / `1366x768` and `844x390`; verify the castle window does not cover the bag and all slots are clickable.

### 5. Pending Worker Rows (Not Yet Posted)
- **AL (`HNMspare#3`):** `i207`, `i343`, `i344`, `i347`, `i495`
- **AS (`HNMspare#5`):** `i398`, `i409`, `i440`, `i485`, `i486`, `i493`
- **AB (`HNMspare#8`):** `i455` (full 8-fault / 9-addition bot audit rewrite requested by Main)
- **AN (`HNMspare#4`):** `i368` (movement anti-jump check requested by Main)

---

## AB (`HNMspare#8`)

| Item | Steps (<= 4) | Expected Result | Seasons | Proved by Test |
|---|---|---|---|---|
| **i379** — Per-season logins, tables & shared coins | 1. Register/login, reset password, ban, and grant/spend coins across realms.<br>2. Start a secondary season against shared Postgres. | Shared login/coins stay synchronized across realms while realm data stays isolated; secondary seasons run with read-only schema. | `s6`, `s9`, `arena`, `classic` | Yes — `SeasonDatabaseLoginRealPostgresTests.cs`, `MultiRealmRealPostgresAndConcurrencyTests.cs`, `RuntimeSchemaReadOnlyAndOwnerCoinPostgreSqlTests.cs` |
| **i455** — Bots & `MapsForbiddenForBots` *(AB rewrite pending for full 8-fault/9-addition audit)* | 1. Inspect `MapsForbiddenForBots` config/description in Admin Panel.<br>2. Run bot map-restriction checks. | Description reflects map restrictions only and bots are blocked from forbidden maps. | `s6`, `s9`, `arena`, `classic` | Partial — `BotForbiddenMapsConfigurationTest.cs` |
| **i498** — Web rider in saddle & mounted skill effects | 1. Mount Horse/Uniria/Dinorant/Fenrir in web client.<br>2. Cast mounted skills (`Magic`, `Impale`, `HighBow`, `Rage` buffs, `Block`) and enter safe zone. | Rider stays seated in saddle (Dark Horse `0x18` parity), mounted effects stay active, and safe-zone skills behave cleanly. | `s6`, `s9`, `arena`, `classic` | Yes — `client/web/tests/rider-mounted-effects.test.mjs` |
| **i499** — Web Auto Play skill icons & S9 title/footer layout | 1. Open Season 9 Auto Play window in EN and VI with skill slots assigned. | Skill icons crop individual sprites (not full sheet), S9 title clears controls, and EN/VI footer labels fit without clipping. | `s9` | Yes — `client/web/tests/e2e/one-auto-play-window.spec.ts` |
| **i505** — Host-managed Autoplay / MU Helper tiers, defaults & enforcement | 1. Configure tiers, defaults, and switches in Admin Panel `AutoPlay.razor`.<br>2. Open/save Autoplay on a fresh hero in game. | Fresh heroes default to `pickAllItems = true`, and server policy enforces host limits across MU Helper and Autoplay. | `s6`, `s9`, `arena`, `classic` | Yes — `MuHelperHostControlsTests.cs`, `AutoPlayPageTests.cs`, `ultimate-autoplay.test.mjs`, `auto-play-ultimate.spec.ts` |

---

## AD (`HNMspare#9`)

| Item | Steps (<= 4) | Expected Result | Seasons | Proved by Test |
|---|---|---|---|---|
| **i388** — Host options from upstream | 1. In Admin Panel -> Content Activation, switch off a skill/quest (check class-quest holdback note).<br>2. In Gameplay Rules, set death respawn wait seconds (default `3`) and absent guild master days (`0` = never).<br>3. In Rate Tuning, set party XP rate and save.<br>4. Verify in-game wait, absent-master succession, and disabled skill/quest blocking. | Every option keeps default behavior until changed, then enforces configured skill/quest activation, respawn wait, absent-master succession, and party XP rate. | `s6`, `s9`, `arena`, `classic` | Partial — `PlayerRulesTest`, `AbsentGuildMasterTest`, `GuildServerTest`, `GameplayRulesPageTests`, `ContentActivationOperationsTests` (live in-game spot-check manual) |
| **i390** — Base stats above 65535 | 1. Give a character base stats (e.g. Strength `70000`) and/or level-up points above `65535`.<br>2. Enter game world and open character stats.<br>3. Add stat points or level up above `65535`. | Base stats and level-up points above `65535` display full values on extended clients instead of wrapping mod `65536`. | `s6`, `s9`, `arena`, `classic` | Yes — `HighBaseStatsRemoteViewTests`, `AttributeValueExtensionsTest`, `MapDiscriminatorRemoteViewTests` |
| **i447** — 22 faults found on 24 Dec (admin panel, worlds, mixes, sets, quests) | 1. Admin Panel: check copy-world/move-character guards (`Worlds`, `CharacterTools`, `EditAccount`, `VaultChaosRewards`).<br>2. Mixes & Sets: run Lord's Mix (only needed jewels taken from stack) and Refine Stone crafting.<br>3. Quests & Combat: complete quests, check dropped partial stacks/expiry, duel health/spectators, Soccer/Illusion Temple scoring. | All 22 faults behave cleanly without jewel/item loss, invalid world moves, or stale quest/duel/event state. | `s6`, `s9`, `arena`, `classic` (no Lord's Mix in `classic`) | Yes — `QuestCompletionFixesTest`, `RefineStoneCraftingTest`, `CraftingDialogBackupInventoryTests`, `DroppedItemExpiryTest`, `DuelHealthUpdatePlugInTests`, `SoccerBattleTests`, `IllusionTempleContextTest`, `GmCommandPermissionTests`, `WorldsPageTests`, `CharacterToolsPageTests`, `EditAccountOnlineTests`, `VaultChaosRewardsPageTests`, `ExcellentWizardryUpgradeTest`, `CrywolfGateTerrainTest` |
| **i490** — Web: castle window covers bag during Lord's Mix | 1. In web game, talk to Senior of the Castle NPC and open Lord's Mix (`castle_window`).<br>2. Open Bag (`I` / `V`).<br>3. Check layout at `1280x720`/`1366x768` and `844x390`. | Castle window and bag dock without the castle window covering the bag; all bag slots remain clickable. | `s6`, `s9`, `arena` | Partial — `docked-right-windows.test.mjs`, `docked-right-windows.spec.ts` (live `castle_window` + bag manual) |

---

## AE (`HNMspare#10`)

| Item | Steps (<= 4) | Expected Result | Seasons | Proved by Test |
|---|---|---|---|---|
| **i501** — Launcher: "Use a password instead" opens empty | 1. Open installed Desktop Launcher -> Sign-In.<br>2. Click **"Use a password instead"**.<br>3. Inspect form fields and submit/cancel. | Password sign-in panel opens with visible username, password, and submit controls (not blank). | All (Launcher) | No — `LauncherLocalizationParityTests` checks key parity only; UI open is manual |
| **i502** — Bot load indicator & new level-1 bots | 1. Enable bots with `IncludeBotsInLoadIndicators` OFF and start Game Server.<br>2. Check Server Select / Hub / Admin load indicator.<br>3. Enable "Start new bots at level 1", generate bots, check level & starter gear. | Bots do not inflate load indicators when OFF; newly generated bots start at level 1 with starter gear. | `s6`, `s9`, `arena`, `classic` | Yes — `BotFairnessAndAntiLeakWebTests`, `BotFairnessAndBugFixesTests`, `BotStartupProfileTests` |
| **i506** — Bot delete & recreate on Game Server restart | 1. In Admin Panel -> Bots, tick delete & recreate bots.<br>2. Stop Game Server and start it again.<br>3. Inspect bot accounts and logs. | Stopping/restarting Game Server deletes all `IsBot = true` accounts and recreates bots without touching real (`IsBot = false`) accounts. | `s6`, `s9`, `arena`, `classic` | Partial — `BotMoneyItemsAndSafetyTests.BotGenerator_DeleteAllBotsAsync_NeverTouchesRealAccountsWithBotLoginNameAsync` (full restart cycle manual) |
| **i507** — Bots page notes level-1 checkbox leaves existing bots unchanged | 1. Open Admin Panel -> Bots page in EN and VI.<br>2. Locate "Start new bots at level 1" checkbox and helper note.<br>3. Toggle with existing bots present and save. | Page clearly states (EN + VI) that level-1 only affects newly created bots; existing bots keep their levels. | All (Admin Panel) | No (manual trial) |
| **i508** — Installed game cannot repair items (1.0.8 fault) | 1. Launch installed desktop game with damaged gear and Zen.<br>2. Open Merchant NPC (or Inventory repair mode).<br>3. Click Repair / Repair All on a damaged item. | Item durability restores to max and Zen cost is deducted. | `s6`, `s9`, `arena`, `classic` (Desktop) | No (manual trial) |

---

## AF (`HNMspare#11`)

| Item | Steps (<= 4) | Expected Result | Seasons | Proved by Test |
|---|---|---|---|---|
| **i366** — Hub: tester hosts for new release, then Release to everyone | 1. Link a host as tester (`test-release`).<br>2. Publish newer test release and check updates on tester vs non-tester.<br>3. Press **Release to everyone** (and test **Withdraw**). | Only tester hosts get the test release until **Release to everyone** promotes those exact files. | All (EN+VI, Hub+Updater) | Yes — `hub-next`: `test-release.test.mts`, `hvr-release.test.mts`; `HNMO`: `test_release_to_everyone.py` (local trial Hub enough) |
| **i380** — Internet check: Hub tests ports of host | 1. Link host in Admin Panel and open **Check from the internet**.<br>2. Run check against running realms and HTTPS website URL.<br>3. Verify EN+VI hints and that admin/DB/loopback ports are not flagged. | Hub probes only allowed public realm ports + HTTPS, reporting unreachable vs `not tested` accurately in EN+VI. | `s6`, `s9`, `arena`, `classic` (EN+VI) | Yes (unit/SSRF) — `hub-next`: `reachability.test.mts`; `HNMO`: `InternetCheckTests.cs`, `InternetCheckCardTests.cs` (**Needs public IP/tunnel**; local made-up servers only test refusals) |
| **i431** — Hub console: short cards, names instead of codes, folding boxes | 1. Open Hub Console on desktop/mobile in EN & VI.<br>2. Check fold panels start closed, lists cap at 4–5 rows with **Show more**, cards show names.<br>3. Toggle dark/light theme. | Boxes start folded, lists cap at 4–5 rows with **Show more**, and cards show host/server names instead of raw machine IDs. | All (EN+VI, Hub Console) | Yes — `hub-next`: `job4-fold-theme.test.mts`, `console-who-is-who.test.mts`, `hub-followup.test.mts` (local trial Hub enough) |
| **i456** — Hub console: disambiguate default-named servers, nearest town | 1. Seed 2+ servers with default/duplicate names and different `lastCity`/`lastCountry`.<br>2. Open Hub Console host/grant/server lists.<br>3. Verify host name, nearest town/country, and `…<4 chars>` suffix. | Default/duplicate-named servers are disambiguated with host identity, nearest town/country, and 4-char ID tail. | All (EN+VI, Hub Console) | Yes — `hub-next`: `console-who-is-who.test.mts` (local trial Hub enough) |
| **i478** — Hub: "LESS than they have now" names what is less | 1. In Hub Console **Give a licence**, select a host with an active licence.<br>2. Choose a smaller package/numbers and submit.<br>3. Read confirmation prompt. | Prompt lists every reduced dimension with old → new values (players, end date, folders, `-season`, `-feature`). | All (EN+VI, Hub Console) | Yes — `hub-next`: `console-who-is-who.test.mts` (local trial Hub enough) |
| **i489** — Sign-in pages offer Google only until mail codes can be sent | 1. Open Hub with `EMAIL_SIGN_IN` unset on `/account` and `/auth/client` (EN & VI).<br>2. Confirm Google-only (no 6-digit email code).<br>3. Optionally enable `EMAIL_SIGN_IN=on` and verify code input appears. | With `EMAIL_SIGN_IN` off/unset, sign-in pages offer Google only and never ask for email codes. | All (EN+VI, Hub Sign-In) | Yes — `hub-next`: `account-auth.test.mts` (local trial Hub enough) |
| **i497** — 404 page after host confirms Google link | 1. Start Admin Panel (`:18095`) / bridge and start Hub host-link flow.<br>2. Complete Google sign-in and follow redirect to `GET /auth/callback?...`.<br>3. Verify return to wizard/admin without 404 (including `408`/`425`/`429` retry). | Bridge handles `GET /auth/callback`, completes the link, and returns cleanly without 404. | All (EN+VI, Bridge+Admin+Hub) | Yes — `HNMO`: `HubLinkEndpointsTests.cs`, `FinishSetupWizardTests.cs`; `hub-next`: `computer-confirm.test.mts`, `host-link.test.mts` (needs local HNMO bridge + Admin Panel) |

---

## AN (`HNMspare#4`)

| Item | Steps (<= 4) | Expected Result | Seasons | Proved by Test |
|---|---|---|---|---|
| **i362** — Escrow payment/payout settlement & unpaid coin grant retry | 1. Enable Escrow in `/escrow`, create contract (seller Zen/item, buyer `WCoinC`/`WCoinP`/`GoblinPoints`/`Zen`).<br>2. Re-login buyer and seller (including after closing/freezing contract or claiming reward coins). | Payment deducts once, goods deliver once, proceeds credit once; interrupted/closed contracts refund or settle once without duplication. | `s6`, `s9`, `arena`, `classic` | Yes (DB/plug-in) — `EscrowPostgreSqlTests` (29/29 passed; end-to-end live client+web UI manual) |
| **i367** — NPC dialog, crafting grid, party request, trade & Cash Shop lifecycle | 1. Open NPC dialog / Chaos Machine / Cash Shop / trade / party invite -> die or change map.<br>2. Put item in crafting grid -> die/respawn or close & reopen NPC; let party invite sit ~1 min. | Death/map change closes open dialogs, Cash Shop, trades, and invites on Desktop & Web; crafting items return cleanly; stale invites expire. | `s6`, `s9`, `arena`, `classic` | Partial (in-memory only) — `OpenWindowsAtDeathTest`, `OutdatedInteractionsTest`, `PartyTest`, `windows-at-death.test.mjs` (live client manual) |
| **i368 (storage)** — Non-destructive storage overflow relocation & recovery *(movement check resend pending)* | 1. Load character / open Vault / trigger crafting return with unfitting overflow items (free Vault vs full Vault + expired timed item).<br>2. Check `#host-storage-overflows`, free slots, and relog/reopen Vault. | Login/Vault never blocked; overflow moves to Vault or `StorageOverflowRecoveryStore`, restores once when space frees, and clears notice. | `s6`, `s9`, `arena`, `classic` | Partial — `StorageOverflowRecoveryTests` (18 in-memory passed); `StorageOverflowPostgresTests` pending PG run |

---

## HVR (`HNMspare#15`)

| Item | Steps (<= 4) | Expected Result | Seasons | Proved by Test |
|---|---|---|---|---|
| **i413** — All admin pages: names and pictures instead of numbers, no sideways scrolling | 1. Open Admin Panel (`:18095`) -> Item / NPC / Monster / Map / Skill editors.<br>2. Search in a picker field and verify names + pictures (not raw IDs).<br>3. Resize to narrow desktop/tablet width. | All admin pages show names and pictures instead of numbers, with no horizontal scrollbar. | `s6`, `s9`, `arena`, `classic` | Yes — `LookupNumberFieldTests` (`server/tests/HNMO.Tests/Components/LookupNumberFieldTests.cs`) |
| **i500** — Account page: item buttons in one column, activity tracker box removed | 1. Open Account page (`account.html`) on web and sign in.<br>2. Check saved storage/item action buttons layout and privacy/preferences area. | Item buttons align in one single column, and the activity tracker box is completely removed. | `s6`, `s9`, `arena`, `classic` | Yes — `client/web/tests/e2e/account-dashboard.spec.ts` |

---

## AL (`HNMspare#3`) — *Pending AL's post*
- `i207`, `i343`, `i344`, `i347`, `i495`

## AS (`HNMspare#5`) — *Pending AS's post*
- `i398`, `i409`, `i440`, `i485`, `i486`, `i493`
