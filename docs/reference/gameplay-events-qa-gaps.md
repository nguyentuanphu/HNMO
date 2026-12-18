# In-Game Gameplay, Events & Playtest Readiness Audit

- **Audit Baseline:** Inspected read-only against post-`1.0.6`/`1.0.7` HEAD (`f3f0619dd`, following `974` commits after `2026-11-27`) across **Season 6.3**, **Season 9**, **Web Client**, and **Desktop C++ Client**.
- **Scope:** Verifies real end-to-end gameplay loops ("train/grind and complete every event"), distinguishing mocked/synthetic E2E packet injections from full live server-to-client execution.

---

## 1. Executive Verdict

Before `1.0.8` live playtesting, HNMO had **not yet completed** an end-to-end "character grinds + plays every event to completion" pass across S6.3, S9, Web, and Desktop C++. Three primary blind spots stood out:

1. **Stale Formal Audit Ledger After Nov 27:**
   `docs/audit/coverage.md` froze at `a108e846` (`2026-11-27`, `Release 1.0.1 #486`: `224` checked units / `624,731` lines). Over `974+` subsequent commits added or rewrote Rank 6–9 Master Skills (`#509`), Gremory Case (`F5 61–66`), Party/Guild Matching (`F5 67–69`), Store Search (`F5 6A–6B`), Muun Companion (`F5 2B–2C`), Pentagram/Errtel, Desktop & Web S9 RmlUi (`39` `[S9Documents]` in `themes/s9/theme.ini`), server-authoritative MU Rummy (`F5 6C–6D`, `#601`), `S6EventsPlugIn`, `SeasonNineEventsPlugIn`, `ArenaPlugIn`, TimedEffects persistence, and Bound Items / ItemTrace without a formal post-Nov-27 event-completion ledger.
2. **Synthetic-Packet E2E vs Live Completion:**
   Most Playwright event/progression specs (`events.spec.ts`, `events-instance.spec.ts`, `events-field.spec.ts`, `quests.spec.ts`, `quest-reward.spec.ts`, `chaos.spec.ts`, `resets.spec.ts`, `guilds.spec.ts`, `muun-window.spec.ts`, `gremory-window.spec.ts`) only opened an entry NPC dialog or injected synthetic packets via `feed(...)` / `Hnmo*` helpers, without driving a character through full event waves, boss fights, altar/Crown siege steps, `+10..+15` mixes, or 2nd/3rd-class quest completions. Desktop C++ (`client/src/`) also lacked automated UI/gameplay E2E tests.
3. **Concrete Gameplay Parity Bugs & Unplayable Stubs Identified at `f3f0619dd` Baseline:**
   - **CRITICAL (`SeasonNineEventsPlugIn.cs`):** **Acheron Guardian**, **Arca Battle**, **Chaos Castle Survival**, and **Tormented Square** spawned Wave 1 monsters/obelisks on trigger, **but had no kill-win handler, round advancement, or reward delivery** (only `LordSilvesterNumber` (`673`) and Adniel (`582`) trophy mixing resolved cleanly). Both Web and Desktop C++ also lacked `ArkaBattle*`, `OrdealSquare*`, `StrongestMatch*` UI panels and `.OZP` `NaviMap`.
   - **CRITICAL (`SwampOfCalmness.cs`):** **Medusa (`561`)** did not exist as a monster definition or spawn in `server/src/Persistence/Initialization/VersionSeasonSix/Maps/SwampOfCalmness.cs`.
   - **HIGH (`SeasonNineSystemsUpdatePlugIn.cs`):** S9 skills **`618–621`** (`SpellOfProtection`, `SpellOfRestriction`, `SpellOfPursuit`, `ShieldBurn`) had server plugins/definitions, **but no in-game scroll/orb drop or `MasterSkillTree` learn path**.
   - **MEDIUM (`npcWindows.ts`, `EventInventory`):** Web `client/web/src/ui/npcWindows.ts` stubbed `STAT_REINITIALIZER` (`0x19`), `LUCKY_ITEM` (`0x26`, NPC `579`), and Golden Archer (`236`) coin exchange UI; **Event Inventory** (32-slot bag) remained `"coming_soon"` in both `EventInventoryWindow.cpp` and `s9ExtraWindows.ts`; and `S6EventsPlugIn`, `SeasonNineEventsPlugIn`, and `BufferNpcPlugIn` defaulted `OFF`.

*(Note: Post-baseline `1.0.8` tracks already began addressing several of these items — e.g. S9 event wave/win handlers, Medusa `561`, skills `618–621` drops, `TestActors` `"talk"` command, and `MU Rummy` / `STAT_REINITIALIZER` wiring — while live end-to-end playtesting remains required after branch integration.)*

---

## 2. Audit Baseline & Post-Nov-27 Delta References

| Document / Ledger | Baseline Date / Commit | What Was Verified | Post-Nov-27 Delta / Remaining Gap |
|---|---|---|---|
| `docs/audit/coverage.md` | `2026-11-27` (`a108e846`) | Release `1.0.1` (`224` checked units / `624,731` L) | Post-Nov-27 features and modules excluded until refreshed with `node tools/audit/coverage.mjs`. |
| `docs/audit/playtest-2026-11-22.md` | `2026-11-22` | Early S6 playtest & Arena walk (`combatEffects.ts` respawn visibility fixed later via `DeathEffects.revived`) | Pre-S9 systems, pre-S6Events, pre-Arena GuildWar/Royale, pre-Rank 6–9 skills. |
| `docs/audit/s9c-evidence-2026-11-27.md` | `2026-11-27` | Initial S9 baseline | Superseded by Dec Muun, Pentagram, Gremory, Rank 6–9 active skill commits. |
| `docs/audit/client-s6-s9-ui-parity.md` | `2026-11-27` | C++ vs Web vs S9 GFx UI parity baseline | Still reflects missing `ArkaBattle*`, `OrdealSquare*`, `StrongestMatch*`, `.OZP` `NaviMap`. |
| `docs/audit/HNMO-509-Master-Skills-Hotbar-Audit.md` | `2026-12-05` (`#509`) | Live hotbar selection/cast for 18 Rank 6–9 active skills | Did not test multi-tier map scaling or S9 skills `618–621` learn path. |
| `docs/audit/i5-client-test-matrix-2026-12-10.md` & `c11-main-verification-2026-12-10.md` | `2026-12-10` (`3d5ca9d7e`) | Manual Desktop C++ pre-release test matrix | No automated C++ UI/gameplay regression harness in `client/src/`. |
| `docs/audit/s9-sql-feature-gap.md` | `2026-12-12` (`#573`) | `40` S6.3 & S9 SQL features parity matrix | Flags Event Inventory, `NPC buy-back`, `Monster kill counter`, and `BC/IT 6/day DB limit` as open gaps. |
| `tools/local-checks/npc-sweep/README.md` | Post-Nov-27 | Web/Server NPC dialog response sweep | Flagged `Gatekeeper 408` / `Werewolf Quarrel 407`, `478` Delgado, and Desktop-only `.rml` dialogs. |

---

## 3. Gameplay, Combat & Progression Gap Matrix

| Loop | Server Implementation | Current Automated E2E Reality | Client Status | Concrete Playtest / Parity Gap |
|---|---|---|---|---|
| **Field Hunting, Drops, Orbs** | `DefaultDropGenerator.cs` across S6 & S9 maps | `combat.spec.ts`, `q1-s9-gameplay.spec.ts` (Lorencia mobs only), `jewels.spec.ts`, `q3-multi-player-soak.spec.ts` (Lorencia 600s) | Web & Desktop C++ HUD orbs + pickup (`DeathEffects.revived`) | Only Lorencia starter mobs verified live; Devias -> LostTower -> Tarkan -> Kanturu -> S9 map elemental/Zen/Jewel grind & Desktop C++ combat unverified E2E. |
| **Auto-Play / MU Helper & `/offlevel`** | `OfflinePlayerManager.cs` & auto-play handlers | `auto-play.spec.ts`, `auto-play-ultimate-live.spec.ts`, soak | Web tested; Desktop C++ manual | Verify long buff recasts, potion thresholds, repair/pickup filters, and offline reconnect across high-tier hunting spots. |
| **Party EXP & Buffs** | `Party.cs` | `party.spec.ts`, soak; S9 Matching (`F5 67–69`) added post-Nov-27 | Web tested; Desktop C++ manual | S9 `F5 67–69` live match-make -> party join -> cross-map EXP bonus + Elf/SM/DL/SUM party buff loop unverified live. |
| **1st/2nd/3rd Class Quests** | `QuestStartAction.cs`, `QuestCompletionAction.cs`, `NpcBuffRequestAction.cs` | **Mocked/Partial:** `quests.spec.ts` kills `1/10` Spiders & opens Sebina `235` without turn-in; `quest-reward.spec.ts` injects `C1 A3` | Dialog open check only | Live Sebina 2nd-class, Marlon Ring/Dark Stone, Devin / Crywolf Barracks / Dark Elf 3rd-class quest drops/turn-in & live `407`/`408` dialog transitions untested. |
| **Chaos Machine Mixes** | `SimpleItemCraftingHandler.cs`, `BaseEventTicketCrafting.cs`, `ThirdWingsCrafting.cs`, `SocketWeaponCrafting.cs` | **Potion Mix Only:** `chaos.spec.ts` only crafts Bless/Soul potion (`100%`) | Potion modal tested only | Zero E2E verification of `+10..+15`, Wings 1/2/3, Fenrir, Dark Horse/Raven, Socket Seed/Sphere, Harmony/380, Crywolf `+5%` bonus, or event ticket mixes. |
| **Pets, Pentagram, Muun** | `MuunCompanion.cs` (`F5 2B–2C`), `PentagramActions.cs` | **Mocked:** `pets.spec.ts` + synthetic `muun-window.spec.ts` | `MuunWindow.cpp` & `PentagramWindow.cpp` | Live server Muun equip/level/evo stat scaling and Pentagram/Errtel elemental combat untested E2E. |
| **Master Tree & Skills `618–621`** | Classic Master Tree + Rank 6–9 skills + `SeasonNineSystemsUpdatePlugIn.cs` | `master.spec.ts`, `skill-cast.spec.ts`, `#509` hotbar audit | Verified 18 Rank 6–9 icons/casts on Web | Skills `618–621` lacked learnable scroll/orb drops or Master Tree nodes at `f3f0619dd` baseline. |
| **Shop, Store Search, Trade, Duel, Guild** | Server handlers + `F5 6A–6B` Store Search | `personal-shop.spec.ts`, `trade.spec.ts`, `duel.spec.ts` (stops before 10-kill finish); `guilds.spec.ts` uses synthetic `feed(...)` | `battle_soccer_score.rml` Desktop-only | Live Guild creation/war/Battle Soccer, Store Search `F5 6A–6B` purchase, full Duel to 10 kills, and PK clearing need live multi-client E2E. |
| **Reset / Relife & CashShop / Gremory** | `ResetOptionsConfiguration.cs`, `CashShopActions.cs`, `GremoryCaseService.cs` (`F5 61–66`) | `q1-s9-gameplay.spec.ts` (S9 CashShop); `resets.spec.ts` & `gremory-window.spec.ts` mocked | Web & Desktop C++ (`GremoryCaseWindow.cpp`) | Live level/stat Reset execution and real event/CS Gremory delivery -> inventory claim unverified E2E. |
| **MU Rummy, Lucky Coin, Stat Reinit, Lucky Item** | `F5 6C–6D`, `/luckycoin` & `/blossom` in `S6EventsPlugIn.cs` | MU Rummy logic unit-tested | `npcWindows.ts` stubbed `0x19`, `0x26` (`579`), Archer `236`; Event Inventory `"coming_soon"` | Complete Web NPC dialogs & 32-slot `T_Event_Inventory` bag needed (Delgado `478` requires `S6EventsPlugIn` enabled). |

---

## 4. Event, Boss & Instance Parity Matrix

| Event / Boss / Instance | Server Engine Behavior | Automated Test Status (`f3f0619dd`) | Gap / Operational Trap |
|---|---|---|---|
| **Blood Castle (1–8)** | `BloodCastleContext.cs`: guards quest item carrier & event reward / Gremory ledger | `events.spec.ts` opens NPC `233` + synthetic `0x9a`/`0x9b` | Never run live bridge -> gate -> statue -> Archangel turn-in; `BC/IT 6/day DB limit` absent. |
| **Devil Square (1–7)** | `DevilSquareContext.cs`: wave spawns + EXP/Zen reward | `events.spec.ts` opens NPC `237` + synthetic `0x91`/`0x92`/`0x93` | Never run live across wave transitions & scoreboard payout. |
| **Chaos Castle (1–7)** | `ChaosCastleContext.cs`: disallows mounts/summons/party buffs, shrinks floor | Synthetic packets only | **Solo-entry trap:** `DefaultMinimumPlayerCount = 2` silently refunds & cancels solo players; requires 2+ accounts or admin override `MinimumPlayerCount = 1`. |
| **Illusion Temple (1–6)** | `IllusionTempleContext.cs`: Team A vs B, `Interlocked` relic carrier, skills `210–213`, score `7` | `events-instance.spec.ts` enters & exits immediately | Never played live with 2 competing teams scoring Sacred Ball to `7`. |
| **Doppelganger (DG)** | `DoppelgangerContext.cs`: portal defense, IceWalker 30s chest, `FinishEvent()` | Opens Lugard `540` + synthetic packets | Untested live for wave defense, breach failure, IceWalker chest, and final chest loot. |
| **Imperial Guardian (IG)** | `ImperialGuardianContext.cs`: Mon–Sun zones `1–7`, traps, gates, fragment drops | Opens Jerint `543` + synthetic packets | Untested live across weekday zones, Sunday Gaion, and timeout cleanup. |
| **Kanturu (Maya & Nightmare)** | `KanturuContext.cs`: 3 Maya waves + Hands + Nightmare + 23h `KanturuTowerWindow` (`13:38` Moonstone) | Unit / `/startkanturu` only | Untested live end-to-end through Tower Elpis Gemstone refining. |
| **Raklion (Selupan)** | `RaklionContext.cs`: Spider Eggs -> Selupan -> `CloseDoor` -> `OpenDelay` reset | Server code audited only | Untested live boss cycle and hatchery door reset. |
| **Crywolf Fortress (Balgass)** | `CrywolfContext.cs`: Wolf Altars, Dark Elves, Balgass, `+5%` Chaos bonus | `events-field.spec.ts` synthetic `0xbd` only | Never run live with Elf altar contracting + Chaos rate bonus verification. |
| **Castle Siege (Valley of Loren)** | `CastleSiegeContext.cs` / `CastleSiegePlugIn.cs`: gates, statues, switches, Crown seal, `ForceState` | Walks to Guardsman `224` + synthetic packets | Untested live multi-guild battle, Crown ownership flip, and Senior Mix / Land of Trials access. |
| **Kalima 1–7 (Kundun)** | `Kalima7.cs`: Lost Map (`14:29`) -> Kalima 7 Kundun spawn | Synthetic `0x1f` only | Untested live Lost Map portal summon -> Kundun kill & Ancient drop. |
| **Swamp of Calmness (Medusa `561`)** | `SwampOfCalmness.cs`: spawned `441–449`, `557–559` only | Not tested | **Baseline Critical Bug:** Monster `561` (`Medusa`) missing from definitions/spawns at `f3f0619dd`. |
| **Invasions, WorldBoss & Happy Hour** | `BaseInvasionPlugIn.cs`, `WorldBossesPlugIn.cs`, `HappyHourPlugIn.cs` | `world-bosses-live.spec.ts` live kill (`huntPoints`) | Scheduled Golden/White Wizard/Skeleton King/Red Dragon sweeps & Happy Hour EXP boost untested live. |
| **Arena (Teams, Royale, Guild War)** | `ArenaPlugIn.cs` | Opt-in E2E specs (`ARENA_BATTLES=1`) pass when enabled | Not run in default CI; Desktop C++ Arena HUD needs manual pass. |
| **S6 Events (`S6EventsPlugIn.cs`)** | Disabled by default (`LorenDeep`, `LMS`, `Blue`, `Summer`, `Moss`, `Xmas`, `LuckyCoin`, `Blossom`) | Unit tests only | Clean installs keep plugin OFF; `/lms`, `/loren`, `/mine`, `/xmas`, `/blossom`, `/luckycoin` need enabled live pass. |
| **S9 Events (`SeasonNineEventsPlugIn.cs`)** | Disabled by default (`IDisabledByDefault`); `LordSilvesterNumber` (`673`) & `Adniel` (`582`) work | `SeasonNineEventsTests.cs` unit-tests helpers in isolation | **Baseline Critical Bugs:** `AttackableGotKilledAsync` missed Acheron, Arca, CCS, and Tormented Square kills (no `TormentedSquareRounds[1..14]`, no CCS shrink/survivor payout, no `DeliverRewardAsync`, no S9 client event UI/NaviMap). |

---

## 5. Concrete "Train + Every Event" Live Playtest Runner Blueprint

Designed to run against an **isolated throwaway server + PostgreSQL DB** (`HNMO_DEVELOPER_HUB=off`, dedicated non-conflicting ports, `HNMO_ACTOR_PORT` enabled for `ActorControlService.cs`, and `S6EventsConfiguration.Enabled = true` + `SeasonNineEventsConfiguration.Enabled = true`):

### Architecture
- **`.NET` `TestActors` TCP Client (`ActorProtocolHandler.cs`):** Spawns background party allies (Elf/SM), Chaos Castle opponents, Illusion Temple Team B, Crywolf Elf altar helpers, Castle Siege defenders, and Duel rivals (`spawn`, `walk`, `attack`, `skill`, `pickup`, `warp`, `say`, `events`, `state`, `nearby`, `bots`, plus `"talk"` NPC command).
- **GM Trigger Commands & Admin Hooks:** `/startbc`, `/startcc`, `/startds`, `/startit`, `/startkanturu`, `/skipwait`, `/crywolf`, `/startroyale`, `/startguildwar`, `/lms`, `/loren`, `/mine`, `/xmas`, `/rummy`, `/blossom`, `/luckycoin`, `/acheron`, `/arcabattle`, `/ccs`, `/tsquare`, `WorldBossesPlugIn.SpawnNowAsync`, `CastleSiegePlugIn.ForceState`.
- **Playwright Live Suites (Run Against Both S6.3 and S9 Realms):** Zero synthetic `feed(...)` calls for event progression; record console errors, failed WebSocket frames, packet state, and milestone screenshots.

### Verification Stages
1. **Stage A — Live Grinding, Progression & Economy:**
   - **A1:** Multi-map walk + MU Helper grind (`Lorencia -> Devias -> LostTower -> Kanturu`), real EXP, Zen/Jewel/Exc pickup, HP/MP/SD orb drain/recovery, respawn visibility (`DeathEffects.revived`).
   - **A2:** `TestActors` party invite + S9 `F5 67–69` matching + Elf buff + shared EXP.
   - **A3:** Live Sebina (`235`), Marlon, Devin / Barracks 1st–3rd class transitions + live `Gatekeeper 408` / `Werewolf Quarrel 407`.
   - **A4:** Chaos Machine live mixes (`+10..+15`, Wings 1/2/3, 380/Socket, event tickets, Crywolf `+5%` boost).
   - **A5:** Master Rank 1–9 points & active skills, live CashShop buy, character Reset, Gremory `F5 61–66` delivery -> claim.
   - **A6:** Personal Shop + Store Search (`F5 6A–6B`) buy, Trade, **full Duel to 10 kills**, Guild War / Battle Soccer.
   - **A7 (S9):** Muun equip/level (`F5 2B–2C`), Pentagram + Errtel elemental damage, live MU Rummy (`F5 6C–6D`), Adniel (`582`) trophy mix, and skills `618–621` learnability check.
2. **Stage B — Live End-to-End Events, Bosses & Instances:** Play each of `BC`, `DS`, `CC` (2+ players), `IT` (2 teams to score 7), `DG` (win + breach negative test), `IG` (weekday/Sunday zones), `Kanturu` (Maya -> Hands -> Nightmare -> Elpis refining), `Raklion` (Eggs -> Selupan -> Hatchery reset), `Crywolf` (Elf altars -> Balgass -> `+5%` verify), `Castle Siege` (2 guilds -> switches -> Crown seal), `Kalima 7` (Lost Map -> Kundun), Invasions/WorldBoss/HappyHour, Arena/S6 events, and S9 events (`Lord Silvester`, `Acheron`, `Arca Battle`, `CCS`, `Tormented Square`) through win/reward completion.
3. **Stage C — Desktop C++ (`client/src/`) Smoke & Walkthrough:** Launch release `HNMO-game.exe` against isolated S6.3 and S9 ports alongside Playwright/`TestActors` scenarios and walk through the `docs/audit/i5-client-test-matrix-2026-12-10.md` checklist (including `39` `[S9Documents]` RmlUi windows in `themes/s9/theme.ini`).
