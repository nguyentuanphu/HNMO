# S9 and S6.3 suite SQL: feature gap against HNMO

Read-only audit of every table, stored procedure, function, view, trigger and SQL job in the two reference server suites' database scripts, grouped into features and checked against the HNMO code on `main` (bd7a2145e). No code was changed. Data: `docs/audit/data/s9-sql-feature-gap.csv` (one row per feature).

## Method

1. The scripts were copied to a scratch folder (two are UTF-16), and every `CREATE TABLE|PROCEDURE|PROC|FUNCTION|VIEW|TRIGGER` was listed with its line. `sp_add_job` and `msdb` were searched for SQL Agent jobs.
2. Vendor prefixes were stripped from every name (for example the Gremory table is called `GremoryCase` here). Other prefixes such as `T_`, `SP_` and `MuCastle_` are generic and kept.
3. Every procedure body of the non-core features was read for its rules: limits, keys, expiry and when rows are deleted. The suite's GM command and common config files were read where they explain a table (storage types, buy-back expiry and price).
4. Each feature was searched in `server/src`, `client/web/src` and `client/src/source` with `git grep`, and the hits were read. Evidence is file:line on this commit.
5. Every extracted object was checked by script against the objects column of the CSV: all are mapped.

Priority: P0 = a false success or data loss today; P1 = visible but does not work; P2 = missing and not visible (or partial with no misleading UI). Done and not-needed rows have `-`.

## Coverage

| Database script | Tables | Procedures | Functions | Views | Triggers | Total | Mapped |
|---|---|---|---|---|---|---|---|
| S9 main (without MD5) | 63 | 185 | 2 | 1 | 0 | 251 | 251 |
| S9 battle database | 28 | 40 | 0 | 1 | 0 | 69 | 69 |
| S9 events | 11 | 8 | 0 | 0 | 0 | 19 | 19 |
| S9 ranking | 10 | 16 | 0 | 0 | 0 | 26 | 26 |
| S9 class-unlock script | 0 | 0 | 0 | 0 | 2 | 2 | 2 |
| **S9 total** | | | | | | **367** | **367** |
| S6.3 main | 63 | 165 | 2 | 1 | 0 | 231 | 231 |
| S6.3 accounts database | 5 | 4 | 1 | 0 | 0 | 10 | 10 |
| S6.3 events | 11 | 8 | 0 | 0 | 0 | 19 | 19 |
| S6.3 ranking | 10 | 16 | 0 | 0 | 0 | 26 | 26 |
| S6.3 class-unlock script | 0 | 0 | 0 | 0 | 2 | 2 | 2 |
| **S6.3 total** | | | | | | **288** | **288** |

- SQL Agent jobs: none in either suite. Nothing in the SQL resets a daily counter or clears old rows on a schedule; the game server does that.
- The events, ranking and class-unlock scripts are the same in both suites (only a version comment differs).
- The S9 MD5 main script differs from the non-MD5 one only in the password column (`binary(16)` instead of `varchar(20)`) and a closing message.
- The S9 suite ships no accounts-database script (only a backup); its main script holds those objects (VIP, device ban, login history, online state).
- S9 main vs S6.3 main: S9 adds Gremory Case, NPC buy-back, online total and 14 battle-database procedures; S6.3 instead keeps the Chaos Castle Final ranking (2 tables, 4 procedures) in its main database. Party and guild matching, Mu Rummy, event inventory, mining, Arca Battle, pentagram, lucky items and period items/buffs are in **both** suites.
- The S6.3 character table has two more columns (a cross-server code and an id) than S9.
- 40 feature rows: 39 hold SQL objects; personal store search has none and is included because the web client shows it.

## Features by priority

| Priority | Feature | Season | HNMO | Web UI | Desktop UI |
|---|---|---|---|---|---|
| P0 | Party matching | both | missing | window, Post is a false success | texture only |
| P0 | Guild matching | both | missing | window, Post is a false success | texture only |
| P0 | Timed buffs kept across logout | both | done (12 Dec 2026, `fix/timed-buffs-relog`) | buff strip until logout | same |
| P1 | Gremory Case | S9 | partial (other paths) | Alt+K window, always empty | texture only |
| P1 | Event inventory | both | missing | window title only | texture only |
| P2 | Mu Rummy | both | done, opt-in (off by default) | /rummy buttons | texture only |
| P2 | Personal store search | S9 | missing on server | nearby stores only | texture only |
| P2 | NPC buy-back (cancel item sale) | S9 | missing | none | none |
| P2 | Time-limited items | both | missing | none | none |
| P2 | Arca Battle | both | partial | chat command | maps only |
| P2 | Chaos Castle Final ranking | both | partial | chat command | none |
| P2 | Devil Square Final ranking | S9 | partial | chat command | none |
| P2 | Battle Core (cross-server) | S9 | not needed | none | none |
| P2 | Friend chat log and bans | both | missing | none | none |
| P2 | Monster kill counter | both | missing | none | none |
| P2 | Episode quests | both | partial | quest windows | quest windows |
| P2 | BC / IT daily entry limit | both | missing (tickets) | none | none |
| P2 | Character transfer and rename | both | missing | none | none |
| P2 | Santa village gift limit | both | partial | none | none |
| P2 | GM rights with expiry | both | partial | none | none |
| P2 | Muun storage | both | partial | Muun panel over bag | none |
| - | Personal store prices | both | done (one currency per item) | yes | yes |
| - | Lucky items, Pentagram, Mining, Gens, cash shop storage, VIP, device ban and login history, PK log, event score tables, Crywolf, Castle Siege, serial codes (gift codes), lucky coin, class unlock, online total | both / S9 | done | | |
| - | Account creation with MD5, old event tables | both | not needed | | |
| - | Core, present (accounts, characters, vault, guilds, friends and mail, options, item serials, pet level, create/delete) | both | done | | |

## Details

### P0. Party matching (both)

Objects: `PartyMatching`, `WaitPartyMatching`; `InsertPartyMatchingList`, `InsertWaitPartyMatching`, `GetPartyMatchingList`, `GetPartyMatchingListCount`, `GetPartyMatchingListJoinAble`, `GetPartyMatchingListJoinAbleTotalCount`, `GetPartyMatchingListKeyword`, `GetPartyMatchingPassWordInfo`, `GetPartyMatchingRandom`, `GetPartyMatchingWaitList`, `GetPartyMatchingWaitListForLeader`, `UpdatePartyMatchingMemberCount`, `DeletePartyMatchingList`, `DeleteWaitPartyMatchingList`, `DeleteAllPartyMatchingList`.

- One listing per leader; posting again deletes the old one first. Fields: title (40), min and max level (max 0 = no cap), wanted-class bitmask and 7 detail flags, accept type, password (4 chars) and its flag, leader channel, gens, leader level and class, current member count.
- Joinable list and random join: level within range, class bit set or wanted class 0, fewer than 5 members, no password, same gens. Random join orders by a random id and takes one.
- An applicant can wait on one listing only (a second insert returns -1). The leader reads at most 80 applicants.
- Lists page newest first; the keyword search removes spaces from the title and the keyword.
- `DeleteAllPartyMatchingList` takes no argument and empties both tables: listings and applicants do not survive a server restart.
- HNMO: no server code (`git grep PartyMatching` finds nothing in `server/src`). The web S9 window (`client/web/src/ui/s9ExtraWindows.ts:205-282`, opened from `settingsWindow.ts:676`) builds a listing in browser memory on Post and prints "Posted matching listing." (`s9ExtraWindows.ts:244-258`). Nobody else sees it: a false success. Desktop: only the window texture is imported (`client/src/source/GameLogic/SeasonNine/S9InterfaceImporter.cpp:505`).

### P0. Guild matching (both)

Objects: `GuildMatching`, `WaitGuildMatching`; `InsertGuildMatchingList`, `InsertGuildMatchingWaitList`, `GetGuildMatchingList`, `GetGuildMatchingListCount`, `GetGuildMatchingListKeyword`, `GetGuildMatchingRegCheck`, `GetGuildMatchingWaitState`, `GetGuildMatchingWaitStateList`, `GetGuildMatchingAcceptNRejectInfo`, `GetWaitGuildMatching`, `IsApplicantListGuildMatching`, `SetGuildMatchingWaitState`, `DelGuildMatchingWaitState`, `DeleteGuildMatchingData`, `UpdateGuildMatchingMemberCount`.

- One post per guild (posting again replaces it): memo (40), interest type, level range, class type, gens, master level and class, member count.
- An applicant has one application at a time; a new one replaces it. State 0 = waiting, 1 and 2 = answered. The master reads at most 80 applicants of one state.
- Setting the state of a character that no longer exists deletes its application and returns -1. Deleting a guild's post returns -3 when there is none.
- HNMO: no server code. Same web window, Guild tab, same false "Posted" message. Desktop texture only (`S9InterfaceImporter.cpp:506`).

### P0. Timed buffs kept across logout (both)

Objects: `PeriodBuffInfo`; `PeriodBuffInsert`, `PeriodBuffSelect`, `PeriodBuffDelete`, `PeriodBuffDeleteGuild`.

- Per character: buff index, two effect types, duration and an absolute expire time. The server loads the rows at login, so the remaining time survives logout. A guild buff is deleted for every character by its index. Rows are deleted with the character.
- HNMO: active effects exist only in memory (`server/src/GameLogic/MagicEffectsList.cs:22`), and all of them are cleared when the player leaves the world (`server/src/GameLogic/Player.cs:1484`). Buff items last 30 minutes (seals, scrolls, auras) or 10 days (elixirs) (`server/src/Persistence/Initialization/VersionSeasonSix/Items/BuffItems.cs:69-75`). A player who logs out or switches character loses the rest of a consumed item's time.
- P0 as data loss. Found by reading code, not in a running game.
- **Checked 12 Dec 2026 (real game logic on PostgreSQL):** confirmed. `TimedBuffRelogPostgreSqlTests` uses an Elixir of Strength and a Seal of Ascension through `ItemConsumeAction`, leaves through `Player.RemoveFromGameAsync` and enters again: on main (167ff9dcf) both were gone after the login and after a restart; a Greater Defense skill buff was dropped too, which is right.
- **Correction:** in the suites the seals, scrolls and elixirs are period *items* of type 1 (`PeriodItemInfo`: one active per effect category, expiry = insert time + duration, so the time runs while offline), not `PeriodBuffInfo` rows. `PeriodBuffInfo` holds the `<Period>` buffs of `BuffEffectManager`: the five elemental tower buffs (7 days) and the resurrection penalty (90 s). Skill buffs (the `<General>` buffs) aren't stored and end at the logout.
- **Fixed** in `fix/timed-buffs-relog`: table `data."CharacterTimedEffect"` (effect number, end in UTC, value) per character, written with every save, given back at login with the rest of the time; an effect which ended while offline is dropped.

### P1. Gremory Case (S9)

Objects: `GremoryCase`; `GremoryCase_AddItem`, `GremoryCase_GetItemList`, `GremoryCase_CheckUseItem`, `GremoryCase_DeleteItem`.

- One row per reward: account, character (null = account-wide), storage type (1 = account-wide, 2 = character; the GM command's help calls 1 "server"), reward source, item id, level, durability, three option bytes, excellent, set, socket count, main attribute, Muun evolution type and index, received date and expire date (both numbers).
- A reward is identified by item id + a per-storage GUID + a random auth code. The GUID is the lowest free number among the rows that character can see. The auth code is a random number from 1 to 1,999,999,999 that is unique in the whole table.
- A character sees its own rows plus the account rows, account rows first.
- At 50 rewards in that view, the oldest (lowest received date) is deleted before the new one is added. Rows with the same oldest date go together.
- The claim checks item id + GUID + auth code, then deletes the row. The SQL never checks the expire date; the game server must.
- Deleting a character deletes its rows. A GM command adds a reward with storage type, item fields and days to expire.
- HNMO server: no such storage. Two other paths cover part of it: event rewards wait in a database ledger and are given at login when they fit (`server/src/GameLogic/PlugIns/EventRewards/EventRewardLedger.cs:13-20`), and admin Gift Box letters, with optional expiry, are claimed from the account portal (`server/src/GameLogic/PlugIns/GiftBox/GiftBoxDispatch.cs:45`, `GiftBoxCollection.cs:134`). Neither has character storage, a 50 cap, or an in-game list.
- Web: the Alt+K window (`client/web/src/ui/s9ExtraWindows.ts:67-134`, `client/web/src/main.ts:3073-3087`) is never given items (`setItems` has no caller), so it always says there is nothing to claim. Its Claim would only remove the row locally and print "Claimed", but it cannot be reached today. Desktop: texture only (`S9InterfaceImporter.cpp:499`).

### P1. Event inventory (both)

Objects: `T_Event_Inventory`; `GetLoadEventInventory`, `SetSaveEventInventory`.

- One 1024-byte item blob per character (the SQL comment says 32 x 32). Loading creates an empty blob (all 0xFF) when none exists, and deletes a row that another account left under the same character name.
- HNMO: no event inventory; event items such as Mu Rummy card pieces go to the main bag (`server/src/GameLogic/PlugIns/S6Events/S6EventsPlugIn.cs:503`). The web S9 window is titled "Event Inventory & MU Rummy" (`s9ExtraWindows.ts:136-160`) but shows no inventory. Desktop texture only.

### P2 and partial features

- **Mu Rummy (both).** Tables `T_MuRummy` (cards: number, color, position, status, sequence), `T_MuRummyInfo` (total score), `T_MuRummyLog` (dated scores); procedures `SetInsertMuRummy`, `SetSelectMuRummy`, `SetUpdateMuRummy`, `SetSaveMuRummyInfo`, `SetSaveMuRummyLog`, `SetDeleteMuRummy` (clears cards and score at game end). HNMO has it in the S6 events plug-in (`/rummy`, `S6EventsPlugIn.cs:476`), with state in a JSON save file. The plug-in is off by default (`S6EventsConfiguration.cs:17`), so on a default server the web window's buttons (`s9ExtraWindows.ts:173-176`) get "Mu Rummy is disabled". First reward score 250, the S9 suite uses 100 (already in `diff-suite-rules.txt`).
- **Personal store search (S9, no SQL).** No server search. The web window filters only the stores this client already sees (`s9ExtraWindows.ts:284-341`, `personalShop.ts:750`).
- **NPC buy-back (S9).** `CancelItemSale` + 5 procedures. Up to 5 slots per character; an identical item sold again stacks (count + 1, prices added); over 5 the oldest is evicted; rows outside the sell-to-expiry window are cleared. Config: kept 24 h, rebuy at 110 %. Two SQL bugs: eviction compares against the oldest date of the whole table, and one option comparison is always true. HNMO: nothing.
- **Time-limited items (both).** `PeriodItemInfo` + 4 procedures. Type 1 effect items (one active per effect category; a new one deactivates the old), type 2 real items by serial. Expired type-2 items are flagged twice so the server removes them once. HNMO: not supported; such cash-shop products are not for sale (`CashShopInitializer.cs:19-25`).
- **Arca Battle (both).** 5 tables, 23 procedures: guild groups (full at 6), 30 members per guild, mark registration with a rank (refused at 250), top 6 by marks, winner per obelisk. HNMO: `/arcabattle` in the S9 events plug-in (`ArcaBattleChatCommandPlugIn.cs:21`, `SeasonNineEventsConfiguration.cs:63-108`), without mark ranking or group caps. `docs/audit/data/s9/diff-events-all.txt` still says Arca Battle and Chaos Castle Survival are missing; that is out of date.
- **Chaos Castle Final ranking (both; S6.3 main database, S9 battle database).** Scores add up; renew rebuilds the ranking; round type 1 needs rank 20 or better, type 2 rank 10 or better; top 50 shown. HNMO picks the stage by calendar day and keeps no score or rank gate (`SeasonNineEventsEngine.cs:157-179`).
- **Devil Square Final ranking (S9).** Pairs of two; type 2 needs pair rank 40 or better, type 3 rank 10 or better; ties broken by lower combined level; rewards claimable once in a day window of the month. HNMO has the day windows (`SeasonNineEventsEngine.cs:186`) but no stored pair score.
- **Battle Core (S9).** Copies a character to a shared battle server under a random number; at most 2 per account; rejoin blocked for 180 s after a cancel; rewards won there are collected at home. Not needed: one HNMO server per realm.
- **Friend chat log and bans, monster kill counter, BC/IT daily entry limit (6 per day, never reset by the SQL), character transfer and rename:** missing, no UI.
- **Episode quests:** partial (247 of 456, see `docs/audit/data/s9/diff-quests.txt:3`). **Santa gift limit** (more than 2 visits refused): no cap found. **GM rights expiry:** HNMO GM manager has none. **Muun storage:** Muuns stay in the bag (known, `docs/audit/client-s6-s9-muun.md`).

### Done or not needed (short)

Personal store prices (HNMO: one currency per item instead of zen plus three jewel counts, `Item.cs:64-76`); lucky items; pentagram (position 0 = character, any other position = account-wide); mining (opt-in; the stage in progress is not stored across relog); Gens (join refused while in a family or inside the leave wait, a guild master cannot leave, leaving wipes points and abuse rows); cash shop storage, coins and gifts; VIP (adding days extends an active VIP and only raises the type); device ban and login history; PK log; event score tables; Crywolf; Castle Siege; serial codes (as gift codes); lucky coin; class unlock (by level 150 / 200 or from level 1); online total. Not needed: MD5 account creation and old event promotions. Core tables and procedures are present.

## Open points

- The timed-buff P0 comes from reading the code; confirm it in a game (use a seal, relog, check the buff) before fixing.
- That the server calls the no-argument party-matching wipe at start is from the reviewer's brief; the SQL only shows the wipe.
- The Gremory claim false success cannot be reached today because the window is never filled; it becomes P0 the moment someone wires `setItems` without a server claim.

## Update 12 Dec 2026 (PR #573, branch feat/s9-server-gremory)

The rows above are the audit as written. PR #573 builds four of them on the server; the CSV keeps the audit status.

- Party matching and Guild matching: server board in the game server's memory (C1 F5 67, C2 F5 68, C2 F5 69), as the suite's wipe at start implies. The web Post now waits for the server's state, so the false success is gone. A guild join or accept needs level 6.
- Gremory Case: rewards stored in the Realm's game database, a server-checked claim given once (C1 F5 61/63, C2 F5 62/64/66). Season 9 mini game item rewards that don't fit the bag go there. The web window removes a row only on the server's acknowledgement, which closes the false-success point under "Open points".
- Personal store search: a server-wide search of open personal stores (C1 F5 6A, C2 F5 6B), never showing bound items.
- Details and owner decisions: `docs/reference/NOTES.md`, sections of 12 Dec 2026 (Season 9 Gremory Case, matching and store search).
