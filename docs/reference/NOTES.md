# HNMO local reference (owner's PC, outside every repo)

What local Claude checked in the desktop client data and in the server, so it isn't read again.
Times are Sydney. The owner approved this folder for the repo on 4 Dec 2026 (docs/reference); still never name the client packs' vendor in anything pushed.

## Client data (owner's Season 9 desktop pack, its `Data` folder)

**Decoding.** `.bmd` files use a 3-byte XOR `{0xFC,0xCF,0xAB}`, with the key restarting at each record. Usually a plain u32 count comes first and a u32 checksum last.
- The decoder is `s9-client-decode/decode_s9.py`; run it with `python -I decode_s9.py <Data folder>`.
- Its dumps are in `s9-client-decode/dumps/`.

**Layouts (27 Nov):**

| File | Records | Fields |
|---|---|---|
| `Local/MuunInfo.bmd` | 76 records of 56 bytes (14 x i32) | index, item, type/rank, option index, add-option type and value, add-option start Y/M/D and end Y/M/D, evolution item, delay |
| `Local/Eng/MuunOption_eng.bmd` | 37 records of 560 bytes | values at @264 (evolved, Lv1..5); condition type @288; condition values @548 and @552 |
| `Local/Eng/PentagramJewelOptionValue_eng.bmd` | 60 records of 372 bytes | rank @12, option @13, rate @16, Lv0..10 values @24, per-level rates @68 (x100), % flag @368 |
| `Local/Eng/PentagramOption_eng.bmd` | 15 items of 48 bytes + 7 set options of 268 bytes | |
| `Local/PentagramMixNeedSource.bmd` | 30 records of 92 bytes (23 x i32) | type, index, rate x100, 4 items (type/group/number/count), zen |
| `Local/Mix.bmd` | 14 u32 counts (XOR'ed), then 159 recipes of 660 bytes | sources @336, source count @656 |
| `Local/Eng/Item_eng.bmd` | 1252 records of 628 bytes | name @528, level u16 @562, durability @582, attack min @596 and max @590, probably elemental defense @576 |

`Local/Mix.bmd`: 14 u32 counts (XOR'ed), then 660-byte recipes. The web client's `mixRecipes.ts` assumes 656.

**Not in the client:**
- Muun: level-up cost, evolution cost and rate, energy converter points, drop rates.
- Monster elements.
- Errtel extraction.
- All drop rates.

Full value tables: `reports/muun-427-client-values.md` and `reports/pentagram-428-client-values.md`, both posted on #427 and #428 on 27 Nov.

**Antigravity** owns the client data audit from 27 Nov ("client S6/S9 audit"). Hand it this folder instead of redoing the work.

## Server and real game (package from `integration/s9`, real PostgreSQL, 27 Nov)

**Packaging a branch:**
```
POSTGRES_DIR=<old package>/postgres HNMO_S9_DATA_DIR=<old package>/Data_S9 bash client/web/tools/package-hnmo.sh "$PWD/server" win-x64 <out>
```
- In a fresh worktree, first build `server/src/Persistence/SourceGenerator`.
- Put a `python3` shim on PATH (Windows has only `python`).
- Copy `save/hnmo-settings.json` from the old package.
- Script: `s9-client-decode/pkgs9.sh`.

**Running the package:**
- Seasons run as separate server processes (`HNMO_SEASON=s9`, `arena`), each with its own database: `hnmo`, `hnmo_s9`, `hnmo_arena`.
- Ports:

| What | S6 | S9 | Arena |
|---|---|---|---|
| Connect | 44406 | 44506 | 44606 |
| Admin | 8095 | 8096 | 8097 |

- Web is on 8080 and PostgreSQL on 55432 (user postgres, password admin, local only).
- Test accounts: test0..9, test300, test400 and testgm are created in every fresh database; the password is the name.
- Stop the package with `POST /api/control/shutdown`, never by killing it.

**Switching season in the web client:**
- The system menu's Select Server does a page reload, then pick `#servers .season-s9|s6 .choice`.
- The current season is in `dataRoot.currentSeason()`, which is not on `window.__game`.

**Reading the UI:**
- RML documents render in a shadow root: read `el.shadowRoot.querySelector('#tooltip_panel')`.
- The move window rows are `.mc-row`; `can-move` is the class of a row the player can use.

**Warp costs:**

| Destination | Base | Outlaw |
|---|---|---|
| Vulcanus (index 42, map 63, the default gens battle zone) | 15,000 | 50x before the fix; 2x after `fix/outlaw-move-gens-zone` (owner, 26 Nov) |
| Lorencia | 2,000 | 50x |

- Entering Vulcanus needs gens membership: table `data."GensMember"`, with `Gens` 1 = Duprian.

**GM `/pk <name> <level> <count>`:**
- It sets the state at the lowest points of that stage, so one tick later it falls a stage. `/pk 2` ends at PlayerKillWarning (4).
- Use `/pk <name> 3 3` to get PlayerKiller1stStage (5).
- `/pkclear <name>` resets.

**HeroState (server):** New 0, Hero 1, LightHero 2, Normal 3, PlayerKillWarning 4, PlayerKiller1stStage 5, PlayerKiller2ndStage 6.

**State files (checked 27 Nov on #423's package):** a package has three `hnmo-state.json` files.

| File | Who writes it |
|---|---|
| `save/hnmo-state.json` | onboarding, worldBosses, giftCodes, topRaces, guilds (they use `../save/...`) |
| `server/hnmo-state.json` | stateRetention, duplicateItems, and the **Jewel Bank** (default `FileName` `hnmo-state.json`, relative to the server's working directory) |
| `server/save/hnmo-state.json` | gmManager |

For Season 9 and Arena, each one moves into an `s9/` or `arena/` subfolder.

**Turning a plug-in on by SQL:** `update config."PlugInConfiguration" set "IsActive"=true where "TypeId"='<guid>'`, then restart. The Jewel Bank's guid is b918e2f4-40a9-4d17-9f1c-8a0e5b4c2391.
- The Jewel Bank tables are `data."JewelBankBalance"` (AccountId, JewelKey, Count) and `data."AssetOperation"` (the receipts).
- The F7 window is `#hnmo-jewel-bank-panel`; the buttons are `#jb-deposit-all` and `[data-jb-withdraw=<key>]`.

**Launcher control:**
- `POST /api/control/stop` stops the game server and keeps the launcher.
- `POST /api/control/start` starts it again.
- `POST /api/control/shutdown` stops everything.

**An existing install on a new build:** the mandatory updates are applied at start without a prompt, and old characters and zen stay. Turning `SeasonNineEnabled` on later updates the existing `hnmo_s9` the same way.

**Desktop `[data]` ctest on `integration/s9` (27 Nov):** 148 of 734 fail.
- The C++ item loader is fatal on weaponKind claw, sceptre and stick, on slot pentagram, and on defense above 255.
- 289 S9 items point to `Data/s9/Item/*.bmd`, which are only in the pack.

## Desktop C++ client tests (Windows build tree `D:\WorkSpace\HNMO-win`, preset windows-x64)

- `ctest -R "\[data\]"` runs about 734 data tests.
- `MU_TOOLTIP_SNAPSHOT_UPDATE=1` re-records `item_tooltip_snapshot.txt`.
- The `[buffs]` writer check needs `Buffs.json` in `WriteBuffsJson` order: `description` comes after `displayName`.
- Item descriptions need every UI locale. Vietnamese texts of shared lines live in `Data/Items/Tooltips/Tooltip.json` (keys such as `reinforcementJewel`).

## S9 interface extract (2 Dec 2026)
`s9-interface-extract/`: the tools that turn the 981 Season 9 interface textures into PNG (made locally, not committed) and the 96 Scaleform window files decrypted. The `.ozd`/`.ozg` files use the same ModulusCipher as S9 `.bmd`/`.map`/`.att` (`client/web/src/modulusCipher.ts`); `.ozd` -> DDS (DXT3), `.ozg` -> `GFX`. See its README.

## Facts checked 4 Dec 2026 (read before re-checking any of these)

**Item sizes:** `tables/item-sizes-hnmo.csv` (S6.3 realm, 856 items) and `tables/item-sizes-hnmo_s9.csv` (S9 realm, 1119 items).
- Columns: group, number, width, height, storable, tradable, durability, English name.
- Exported read-only from the QA package databases (`D:\WorkSpace\qa-i129-pkg`, PostgreSQL 55442; that package is an older server build). Re-export after big item changes.
- Example: Devil's Invitation (14,19) is 1x1. Its model is drawn taller than a cell in every theme; the s9 theme now fits models into their cells (`5d878662e`).

**Season 9 data in the repo:**
- `client/src/bin/Data_S9` holds 8,563 delta files (455 MB). `Data_S9.same-as-Data.txt` lists the 10,384 files identical to Data.
- The source is `D:\MuOnline\HNMO\HNMO x9 Full Client\Season 9\Data`.
- In the shared asset folders, only these differ from S6.3: `Player/player.bmd`, `Player/skin_warrior_01`, `Item/strengscroll.bmd`, 28 sounds and 6 music files. Everything else there is identical or new S9-only.

**S9 maps:**
- 91 Acheron, 92 Acheron (Arca War), 95 Debenter, 96 Debenter (Arca War), 97 CC Survival, 98 and 99 IT League, 100 Uruk Mountain, 101 Uruk Mountain (Arca War), 102 Tormented Square.
- Folders are World/Object N+1: 92, 96, 98–103.
- Folders 94 and 95 are the S9 character-select and login scenes; no server map loads them.
- Spawn/warp cells: Acheron 55,193 / 113,163 / 153,199; Debenter 20,105 / 124,22 (94,26 bounces you back); Uruk Mountain 40,94 / 108,225 / 212,31; Tormented Square 128,128; CC Survival 33,91.

**GM commands:**
- `/move <char> <map> <x> <y>` works by map number. Without coordinates it needs a warp-list name.
- `/teleport x y` moves you inside the current map.
- IT League (98/99) refuses a GM warp because it is an event map.

**S9 effect markers:** plain 50×50×50 cubes. Per-map type lists are in `client/web/src/world.ts` `HIDDEN_OBJECTS` and `client/web/src/game/markerEffects.ts`.

**QA package (`qa-i129-pkg`):**
- Ports: S6.3 connect 44416, game 47901–47906; S9 connect 44516, game 48001–48006; web 18081, admin 18095, database 55442.
- Accounts: testgm/testgm with S9 characters testgmDk/Dw/Elf/Dl/Mg (level 400; the DK is on a mount). test5/test5 has S6 characters.
- Its old web client stays on "Checking…" for the S9 column. Use a newer bridge with `HNMO_SETTINGS_FILE=<copy of its hnmo-settings.json>`, `HNMO_BRIDGE_PORT_OFFSET=0`, and the args `--Launcher:Enabled false --urls http://127.0.0.1:<port> --HNMO:WebRoot ../public --HNMO:DataPath ../../src/bin/Data --HNMO:VendorPath ../node_modules`.

**Server facts:**
- The S9 maps update originally added maps to the configuration but not to `GameServerConfiguration.Maps`, so `/move` said "Map 91 not found". Fixed in `1534ee223`.
- `QuestEventResponsePlugIn` F6 03 placeholder: group 1, number 0, twice. It is now sent to new characters only (`cc14f7791`).
- Gens battle zone maps are set in `GensConfiguration.BattleZoneMapNumbers`, default {63} (Vulcanus).
- PK level 2 means HeroState 5 or higher (see `docs/audit/references/pk-rules-s6-s9.md`).
- Master tree:
  - The suites' GrM "Nova Cast Strengthener" (495) is Earth Prison.
  - Spirit Lord (539) is a passive.
  - The full difference list is `D:\WorkSpace\qa-i135\master-tree-diff.md`.

**Desktop build on this PC:**
- If the vcpkg registry cache `C:\Users\nguye\AppData\Local\vcpkg\registries\git\.git\config` gets zeroed, rename the folder; it was renamed to `git.corrupt-20261204` and re-cloned.
- The build needs `C:\Program Files (x86)\Microsoft Visual Studio\Installer` on PATH (for vswhere).
- Script: scratchpad `build-509e2e.cmd`.
- `deferred_tcp_pipe` and `login_wire` fail sometimes under `ctest -j`; rerun them alone.

## Facts checked 5 Dec 2026 (Season 9 monsters, desktop and web)

**Shared monster files:** `client/src/bin/Data/Monsters/Monsters.json` and `Models.json` are the base game (Season 6.3) for both clients. The web game reads them as its base. `client/web/tests/season9-monsters.test.mjs` fails if a Season 9 number or slot is in them.

**Season 9 monsters on the web:** `client/web/public/data/Monsters/Season9.json` holds them:
- 82 numbers and 56 models.
- Files are named `Data/s9/Monster|NPC/...`.
- NPC slots are `MODEL_S9_*`.
- Names are English only.

**Season 9 monsters on the desktop:** `client/src/bin/Data/Monsters/Season9/Monsters.json` and `Models.json`, in the desktop's own formats.
- Same 82 numbers and 56 models.
- All slots are `MONSTER_MODEL_S9_*`, monster model types 217–272, NPCs included.
- Files are named `Data/Monster|NPC/...` and resolved to `Data_S9` in a Season 9 Realm.
- Names in en/de/vi/zh-CN, from the server's `SeasonNineMonsterNames*.resx`.
- The desktop loads them apart from the base lists and finds them only in a Season 9 Realm (`MonsterDatabase::SetSeasonEntriesActive`).

**Paths differ by client:** the web serves Season 9 files under `/data/s9/`, the desktop resolves `Data/...` through `Data_S9`. So one file cannot serve both clients as is.

**Monster numbers on the Season 9 maps (server `SeasonNineMapsCatalog.cs` spawns):**
- 0: 584
- 2: 584
- 3: 580, 584
- 51: 682
- 79: 643, 651, 669
- 91: 240, 581, 582, 586–596
- 95: 608–615
- 100: 670–673, 689

240 and 689 are Season 6.3 numbers. Jin 583 is not in these spawns.

**Season 9 model files:**
- 4 of the 56 are byte-identical in Data: `NPC/Elf01.bmd`, `obj_donkey.bmd`, `c_mon.bmd`, `Refinery_Recovery.bmd`.
- The rest are only in `Data_S9`, e.g. `Monster/Monster218.bmd` for the Devil Fairy (586).

**Season 9 pack-only items:** some pack-only item models (`Data/s9/Item/*.bmd`) have their textures in `Data_S9/Item/Texture/`, which their item model data does not name. Example: `rewardbox02.OZJ`.

**Desktop with no audio device:** the client logs "No playback device found", but music paths are still resolved and logged.

**`deferred_tcp_pipe` on this PC (late 4 Dec 2026):** it failed three times in a row, also run alone, with SocketException 10054 in `ServerCloseEndsInput`. It also logs "this computer loses the FIN of a half-closed loopback connection … (a network filter)". Earlier the same day it passed when run alone. No branch had changed `client/ClientLibrary` or `client/tests/network`, so treat it as this machine's network stack (VPN or filter), not as a code failure.

**Web unit tests on a Windows checkout:** `launchers.test.mjs` fails because "macOS .command file must use LF line endings". The cause is the checkout's line endings (core.autocrlf), not the code.

**K4 item trace tables (12 Dec 2026, PR #568):** the startup shared-schema step (`PostgresBootstrap.EnsureSharedSchemaAsync`, under the bootstrap advisory lock) creates `hnmo.item_origin` (one row per serial, first origin wins), `hnmo.item_trace_event` (moves of valuable items) and `hnmo.item_trace_meta` (key `baseline_utc`: when tracking started on this database). The baseline is written once by the trace scan service, under its own advisory lock (`ComputeAdvisoryLockKey(conn, "k4-baseline")`, not the bootstrap lock), in one transaction: first every stored item without a serial gets one (same filter as the startup serial step: items in no storage and merchant store templates are skipped), then every item with a serial gets one `PreK4` origin, so the daily scan doesn't report it. K3 gift items from before K4 get their admin, gift id and reason from `data."GiftItemTag"`, so they still load as admin-made.

**EF item and owner tables (checked on a fresh PostgreSQL with all migrations):** `data."Item"` has `"Id"`, `"Serial"` (uuid, nullable), `"Level"`, `"ItemStorageId"`, `"DefinitionId"`; `config."ItemDefinition"` has `"Group"`, `"Number"`, `"Name"`; `data."Character"` has `"InventoryId"`, `"Name"`, `"AccountId"`; `data."Account"` has `"LoginName"`, `"VaultId"`. PostgreSQL has no `max(uuid)`, so paging by item id uses keyset (`WHERE "Id" > @after ORDER BY "Id"`).

**`data."GiftItemTag"` is created lazily (12 Dec 2026):** the K3 gift store (`PostgresGiftItemStore`) creates the table on its first use, not at startup, so code that reads it must check `to_regclass('data."GiftItemTag"')` first. Columns used by K4: `"Serial"`, `"GiftId"`, `"Source"`, `"GrantedBy"`, `"Reason"`.

**Admin audit results of a value tuple are `{}` (12 Dec 2026):** `AdminOperationExecutor` writes `ResultJson` with System.Text.Json, which skips value tuple fields, so an operation returning `(Status, Amount)` logged `{}`. `cashshop_set_balance` now returns a record (`CashShopSetBalanceOutcome`), so its result has `status` and `amount` (the change; negative for a lower balance). Rows written before that have no `amount`.

**Weekly gift summary counts claims (owner decision 12 Dec 2026):** a gift code counts what players got: each delivered claim (goods or coins) writes one `gift_code_claim` audit row in the name of the admin who saved the code (frontend `GameClaim`). `gift_code_save` rows are not summed any more, and `cashshop_set_balance` counts only an increase.

**Multi-vault pages don't move items (12 Dec 2026):** switching a vault page swaps the whole `ItemStorage` the account points at (`account.Vault`); items stay in their own storage, so there is no K4 move to record. Only an older JSON page snapshot, restored once when its page is first opened, creates new items; those get an `Import` origin.

**Legacy server import, item call site (12 Dec 2026):** player items come only from `PopulateStorageFromBlob` (inventory and vault blobs); they get an `Import` origin naming the source version and the owner. The importer's other item creations are merchant store templates, which have no serial and are not traced.

**Market keeps the real item:** a market listing holds the real item (`HeldItems`), so the item's serial survives listing, cancel and sale. The K4 market moves use that serial.

**Origins that wait for a save (K4 round 4, 12 Dec 2026):**
- `ICharacterCreatedPlugIn` runs before `CreateCharacterAction` saves the new character; a taken name fails only at that save (`IX_Character_Name` / 23505). The starting-item plug-ins give the item its serial at once and keep its origin until the save went through (`ItemTraceHelper.RecordOriginAfterSave`, then `CommitPendingOrigins`). `Player.OnPlayerEnteredWorldAsync` also runs these plug-ins for an older character with no inventory; those origins are written by the next successful progress save.
- A Gremory Case claim is real only when `AssetOperationCommitter.CommitAsync` answers `Committed`; the K4 origin is written there (gift: the K3 tag's admin, gift id and reason; otherwise kind `GremoryCase` with the reward id and source, e.g. a Season 9 mini game reward that didn't fit in the bag). Before round 4 a non-gift claim got a serial only when the activity log was on; now every claimed item gets one before it is saved.
- The legacy server import queues its origins after `SaveChangesAsync`, through `ItemTraceRegistry.RecordOriginsAsync`: 5,000 at a time, each chunk waiting until the 20,000-record queue has room. The queue's pending count goes down only when a record is written (or dropped after the retries), so the wait always ends.

**Event floor drops (K4 round 4):** the Crywolf reward, the Imperial Guardian fragments and the MuRummy card pieces are `TemporaryItem`s put on the map as `DroppedItem`; they use `ItemTraceHelper.RecordFloorDrop` like monster drops (a low-value item gets its origin at pickup). `PickupItemAction` passes the dropped `TemporaryItem` to `OnPickedUp`, and `TemporaryItem.MakePersistent` copies the serial (`Item.AssignValues`), so the origin names the saved item.

**Test fact:** `PlugInManager.RegisterPlugInAtPlugInPoint` refuses a plug-in class without a `[Guid]` attribute (ArgumentException), test plug-ins included.

## Facts checked 12 Dec 2026 (Season 9 Gremory Case on the server)

- HNMO's own packets (not the reference client's codes): C1 F5 61 asks for the list, C2 F5 62 answers (JSON, at most
  50 per view), C1 F5 63 claims (16 bytes of the reward id in the order of its 32 hex digits, then a 32-bit
  little-endian auth code), C2 F5 64 answers the claim, C2 F5 66 says a reward landed. F5 65 is kept free.
- Storage numbers follow the reference model: account = 1, character = 2. A character sees the account storage and
  its own character storage; at most 50 per view, the 51st reward removes the oldest of that view.
- Rewards live in the Realm's own game database (asset operation rows of kind `gremory-case`), so the Season 6.3
  and Season 9 Realms never see each other's rewards; each row also names its Realm and a row of another Realm is
  "not found" (in-memory and PostgreSQL tests).
- A claim takes the reward and saves the bag in one database transaction, under a fixed claim id: a double click,
  two sessions at once, a reconnect and a restart give the item once (PostgreSQL tests, 12 Dec). A full bag, a busy
  player (dead, NPC window, own store open) and a failed save leave the reward waiting.
- Claim errors: notLoaded, notFound, gone, noSpace, busy (the reference's five) and saveFailed (HNMO's own).
- Season 9 only: a mini game item reward (Blood Castle, Devil Square, Chaos Castle, Illusion Temple, other mini games)
  which doesn't fit the bag goes to the character's case instead of being dropped on the ground. Item drop rewards
  and the other owed-reward queues are unchanged.
- Owner decisions 12 Dec 2026, built and tested the same day:
  - The days an event reward waits are a host setting (`GremoryEventRewardDays`, 1-365, default 7), set on the admin
    panel's Gremory Case page by the host or a gift delegate, audited as `gremory_case_settings_save`.
  - Over 50 in a view: the oldest goes (as in the reference), but only after the new reward was written; the player
    gets an F5 66 notice (`event: removed`) naming what went, and the admin give review names it first.
  - Deleting a character removes its character-storage rewards (as in the reference); account rewards stay.
- A reward's payload hash covers its id, storage, character, item, bound choice and source: the same id with another
  payload is a conflict, never a second "added". An add whose answer is lost reads its receipt; if the database can't
  tell, it is "uncertain", the mini game reward is not dropped as well, and the log tells the host.
- A claim whose outcome nobody can read takes the item out of the bag in memory without deleting it, so no later save
  writes it; the reward is claimable once again only if the claim did not go through.
- A PostgreSQL cluster made by `initdb` on Windows without `-E UTF8` uses WIN1252; the Version 0.75 data then fails
  with 22P05 on Vietnamese text. Test databases are made with `ENCODING 'UTF8' ... TEMPLATE template0`.

## Facts checked 12 Dec 2026 (Season 9 matching and store search on the server)

- Party/Guild matching: C1 F5 67 carries a JSON command (at most 250 bytes UTF-8: action list, post, remove, join,
  cancel, applicants, accept, reject; kind party or guild; q, title (40 characters), minLevel, maxLevel, id, name).
  The server answers with C2 F5 68 (the board for this player: listings (at most 50), own listing, own request,
  applicants) and tells the other player with C2 F5 69 (event applied, accepted, rejected, removed).
- The listings live only in the game server's memory: one per player and kind, gone at logout, character selection
  and restart. Party: the poster is the party master or has no party; an accept makes the party (or adds to it) with
  the same checks as a party request (Gens rule, events without parties, full party). Guild: only a guild master
  posts; an accept adds the member through the guild server.
- Personal Store search: C1 F5 6A (text, 2-40 characters) → C2 F5 6B (at most 50 results, total, truncated). It
  searches the English and Vietnamese item names of every open personal store on the game server at that moment;
  items without a price and bound (K3) items never appear. Buying still means walking to the store; the web window
  offers "Inspect" only for a store in view.
- Load limits (review of 12 Dec): the name is checked before the bound tag (which may ask the database); one search
  looks at no more than 5000 store items (the answer says `partial`); a player searches once per 2 seconds. Matching
  posts and joins: once per 3 seconds per player. A guild join or accept needs level 6, as a guild request by hand.
  A party listing shows the configured party size (`maxMembers`), not a fixed 5.

## Facts checked 12 Dec 2026 (suite SQL scripts, S9 and S6.3)

Full audit: `docs/audit/s9-sql-feature-gap.md` and `docs/audit/data/s9-sql-feature-gap.csv`. Names below have the vendor prefix stripped.

**Object counts:** S9 367 (main 251, battle database 69, events 19, ranking 26, class-unlock triggers 2); S6.3 288 (main 231, accounts database 10, events 19, ranking 26, triggers 2). No SQL Agent jobs in either suite. The events, ranking and trigger scripts are the same in both.

**Gremory Case (`GremoryCase` table; `GremoryCase_AddItem`, `_GetItemList`, `_CheckUseItem`, `_DeleteItem`):**
- One row per reward: account, character (null = account-wide), storage type (1 = account-wide, 2 = character), reward source, item fields (id, level, durability, 3 option bytes, excellent, set, socket count, main attribute, Muun evolution type and index), received date and expire date.
- A reward is identified by item id + a per-storage GUID (the lowest free number in that character's view) + a random 31-bit auth code (1..1,999,999,999, unique in the table).
- The claim checks those three, then deletes the row. The SQL never checks expiry.
- A character sees its own rows plus the account rows.
- 50 rewards per view; adding one more first deletes the oldest by received date.
- HNMO has no such storage. The web Alt+K window is never filled (`setItems` has no caller).

**Party and guild matching:** in both suites, not only S9. Party-matching listings (and applicants) are deleted when the server starts (a no-argument procedure empties both tables). One listing per leader, one post per guild; an applicant waits on one listing or one guild at a time; joinable = level fits, class fits, fewer than 5 members, no password, same gens. HNMO has no server side; the web window's Post only makes a local listing and says "Posted" (a false success).

**Timed buffs:** the suites keep buff expiry per character, so seals and elixirs survive logout (see the correction below: it's `PeriodItemInfo`, not `PeriodBuffInfo`). HNMO kept active effects only in memory and cleared them when the player left the world (`Player.cs:1484`); elixirs last 10 days. Confirmed on PostgreSQL on 12 Dec 2026 and fixed in `fix/timed-buffs-relog`.

**Other facts:**
- Event inventory: a 1024-byte blob per character; HNMO has none (event items go to the bag).
- NPC buy-back (S9 only): 5 slots per character, kept 24 h, rebuy at 110 %.
- Chaos Castle Final gates: round type 1 needs rank 20 or better, type 2 rank 10 or better. Devil Square Final (pairs): type 2 rank 40 or better, type 3 rank 10 or better.
- Blood Castle and Illusion Temple: 6 entries per character per day in the ranking database; the SQL never resets the count.
- Battle Core (S9): at most 2 registered characters per account, rejoin blocked 180 s after a cancel.
- Pentagram rows: position 0 = character, any other position = account-wide.
- Arca Battle and Chaos Castle Survival now exist in HNMO (S9 events plug-in); `docs/audit/data/s9/diff-events-all.txt` still lists them as missing.

## Facts checked 12 Dec 2026 (starter kit weapons, K2)

Checked with `StarterKitWeapons.Check` on the S6.3 and S9 data (both give the same results). Stats of a new character (level 1): Dark Wizard 18/18/15/30, Dark Knight 28/20/25/10, Fairy Elf 22/25/20/15, Magic Gladiator 26/26/26/26, Dark Lord 26/20/20/15 + 25 command, Summoner 21/21/18/23, Rage Fighter 32/27/25/20 (strength/agility/vitality/energy).
- Short Sword (0:1) with Luck: a new Dark Knight, Magic Gladiator and Dark Lord can equip it at +0 only; the Rage Fighter at +0 and +1. The Short Sword has no skill, so a row with Skill on is refused as "InvalidOptions".
- Short Bow (4:0) with Luck and its skill: a new Fairy Elf can equip it at +0 only (+1 needs more).
- Skull Staff (5:0) needs 27 strength at +0 and 30 at +1. A new Dark Wizard has 18, so no level fits.
- **No weapon fits a new Dark Wizard.** The closest is the Small Axe (1:0) +0, which needs 21 strength (3 short), then the Short Sword +0 (25, 7 short), then the Small Axe +1 (26, 8 short) and the Skull Staff +0 (27, 9 short). A new Summoner can equip the Small Axe +0 only.
- The default kit (owner decisions, 12 Dec 2026): every class gets a weapon with Luck. Short Sword +0 without a skill for the Dark Knight, Magic Gladiator, Dark Lord and Rage Fighter; Short Bow +0 with its skill and arrows for the Fairy Elf; Small Axe +0 for the Summoner. All of these fit a new character on the S6.3 and S9 data. The Dark Wizard gets the Skull Staff +0 as an approved exception (`StarterKitItem.StatsFirst`): it needs 9 more strength, about level 2. The admin panel reports this as information, not as a conflict.
- Existing installs: the data update `StarterKitWeaponsDefaultsUpdatePlugIn` replaces only the weapon rows that still exactly equal the earlier +3 defaults, and adds the other classes' weapons only when the whole kit was still the earlier default kit.

## Facts checked 12 Dec 2026 (timed buffs across logout)

**Suites (S6.3 and S9 alike):**
- Seals, scrolls and elixirs are period *items* of type 1: `PeriodItemInfo` (`PeriodItemInsertEx`). One effect per `EffectCategory` is active (a new one sets `UsedInfo = 0` on the old row); the expiry is the insert time + the duration, so the time runs on while the character is offline.
- `PeriodBuffInfo` holds only the `<Period>` buffs of `BuffEffectManager.xml`: the elemental tower buffs 179-183 (604,800 s) and the resurrection penalty 184 (90 s).
- Skill buffs are `<General>` buffs and aren't stored: they end at the logout.
- `Items/ItemOptionManager.xml` (S9) gives the item effect times: elixirs 864,000 s (10 days); Jack O'Lantern and Cherry Blossom items, Seal of Healing/Divinity, Master seals, Scroll of Battle/Strength/Healing and the talismans 1,800 s; Seal of Ascension/Wealth/Sustenance/Mobility and Scroll of Quickness..Mana `Time="0"` (the time of the cash item).

**HNMO:**
- Before the fix (main 167ff9dcf), `TimedBuffRelogPostgreSqlTests` on PostgreSQL: an Elixir of Strength used through `ItemConsumeAction` was gone after `RemoveFromGameAsync` and a login, a Seal of Ascension was gone after a restart.
- After the fix, effects marked `MagicEffect.KeepsAcrossLogout` (set by `ApplyMagicEffectConsumeHandlerPlugIn` and the onboarding buff) are saved in `data."CharacterTimedEffect"` (effect number, `ExpiresAtUtc`, value; migration `AddCharacterTimedEffects`) by every progress save and at the logout, and given back at login by `TimedEffectPersistence.RestoreAsync`.
- A character loaded from PostgreSQL has its `DateTime` values as **local time** (`DateTimeKind.Local`): the account is read as JSON, with the offset of the database session's time zone. Convert with `ToUniversalTime()` before comparing with `DateTime.UtcNow`; without it the elixir came back 11 hours too long. This is safe in the repeated hour when the clocks go back: a local `DateTime` made from an instant keeps which occurrence it is, and `ToUniversalTime()` uses that. Tested with an end in that hour: `TimedBuffRelogPostgreSqlTests.AnEndInTheRepeatedHourOfTheFallBackIsReadExactlyAsync` (when the local zone has no DST, as on CI, it sets Sydney as the local zone for the test: see the next section) and `TimedEffectTimeZoneTests` (no database, runs everywhere). `TimeZoneInfo.ConvertTimeToUtc` of the same time with Kind Unspecified would be one hour off.
- A `System.Threading.Timer` period is at most `int.MaxValue` ms (about 24.8 days). `MagicEffect` re-arms its timer for longer effects (since `fix/timed-buffs-relog`); before that, a longer duration was cut to `int.MaxValue` ms by the cast (in .NET 9 and later a double-to-int cast saturates), so the effect ended after 24.8 days while `TimeLeft` still showed more.
- Running `dotnet ef` without the global tool, from `server/src/Persistence/EntityFramework`, after building `EntityFramework.DesignTime` without `-p:ci=true` (that switch skips the model generators): `dotnet exec --depsfile <DesignTime bin>/HNMO.Persistence.EntityFramework.DesignTime.deps.json --runtimeconfig <DesignTime bin>/HNMO.Persistence.EntityFramework.DesignTime.runtimeconfig.json --additionalprobingpath <NuGet packages folder> <NuGet packages folder>/microsoft.entityframeworkcore.tools/10.0.2/tools/net8.0/any/ef.dll migrations add <Name> --assembly <DesignTime bin>/HNMO.Persistence.EntityFramework.dll --startup-assembly <DesignTime bin>/HNMO.Persistence.EntityFramework.DesignTime.dll --project-dir . --root-namespace HNMO.Persistence.EntityFramework --context EntityDataContext --output-dir Migrations`. `dbcontext optimize` runs the same way. The NuGet packages folder is the user's global packages folder (`dotnet nuget locals global-packages --list`).
- A throwaway PostgreSQL cluster for tests must be made with `initdb -E UTF8 --locale=C`: the Windows default encoding (WIN1252) fails the data initialization with "character ... has no equivalent".

## Facts checked 12 Dec 2026 (CI gaps before 1.0.6)

**Test database connections (PostgreSQL):**
- PostgreSQL's default `max_connections` is 100, and Npgsql's default `Maximum Pool Size` is also 100 per connection string. `EscrowPostgreSqlTests.HundredConcurrentClaimsDeliverExactlyOnceAsync` opened 100 connections to its database plus one pooled, idle connection to `postgres` (the maintenance connection that made the database): 101, so `53300 too many clients`. Measured with `pg_stat_activity` on a cluster with 400 allowed. It failed the same way before #574 (2 of 3 runs on main, 4 of 5 on the commit before #574). CI passes because `server-tests.yml` starts its PostgreSQL with `max_connections=400`.
- Fix (test only): the test database's pool is at most 50 and the maintenance connection is not pooled. 10 of 10 runs of the escrow fixture passed at `max_connections=100`.
- The packaged launcher starts PostgreSQL without `max_connections`, so 100. The game server's connection strings (one per database user in `ConnectionSettings.xml`) each have the Npgsql default pool of 100. Not changed; a risk only with about 100 database operations at once.

**Local time zone in tests (.NET):**
- `TimeZoneInfo.Local` is cached in `TimeZoneInfo.s_cachedData._localTimeZone` (private). The tests' `LocalTimeZoneScope` sets it by reflection and puts it back with `TimeZoneInfo.ClearCachedData()`. Sydney is `Australia/Sydney` (IANA, also found on Windows with ICU) or `AUS Eastern Standard Time`.
- A `DateTime` of Kind Local keeps a hidden bit for the second occurrence of a repeated hour; `ToUniversalTime()` uses it. `System.Text.Json` reading a time with an offset gives Kind Local with that bit set right.

**Illusion Temple, an ordinary player (S6 data, `IllusionTempleOrdinaryPlayerEntryTest`):**
- A level 300 Dark Lord (not a GM) is in Illusion Temple 2 (levels 271 to 320, map 46, fee 4,000,000 zen).
- No ticket: `MiniGameTicketRequired` ("You need a ticket to enter this event."), result `Failed`, no map change, bag and zen unchanged. A Scroll of Blood (13:51) of another level: the same, the scroll stays. The web client shows `Failed` (packet result 3) as "The admission and scroll levels do not match."
- The right scroll while the entry is open: the scroll is used, the fee is paid, the player goes to map 46. Outside the entry time: "Illusion Temple 2 is not open right now." (`MiniGameNotOpenFormat`), result `NotOpen`.

**Web end-to-end fixtures:**
- `test5`'s first character is a level 51 Dark Knight with base stats, 250 unspent points, a Small Axe +0 and not always full life (110 of 212 at the start of one run). North of Lorencia (cells x 135-240, y 20-88) stand 45 Bull Fighters and 20 Budge Dragons.
- `quest3`'s first character is a level 400 Dark Knight with an excellent Kris +13 and Tomahawk +13 (`TestAccounts/Quest400.cs`), in Devias; no other web spec uses `quest3`.
- After `/move lorencia` from Devias, walks sent right after the client had landed (`moveAndLand`: the client's `mapChanged` done, `ClientReadyAfterMapChange` sent) were sometimes still handled by the server as "requested to walk ... while changing maps", and about a second later the server put the hero back in town ("walked while changing maps; putting the client back"). Seen in 1 of 4 instrumented runs (that run still passed). Two other runs of the quest3 version had failed with no monster in view after the walk; their server logs have no such line, so their cause isn't known. `missions-live.spec.ts` now walks again until a monster is in view. Cause found and fixed in `fix/db-pool-and-move-rubberband`: see "Facts checked 13 Dec 2026" below.
- The character-stage delete test's lost click (CI: slot 4 never "selected") did not happen locally: 15 of 15 runs, and 10 of 10 with the CPU slowed down 10 times (CDP `Emulation.setCPUThrottlingRate`); in every run the point clicked was over the canvas and `slotAt` found slot 4.

## Facts checked 12 Dec 2026 (admin panel English/Vietnamese coverage, 1.0.6)

- The admin panel texts come from `server/src/Web/AdminPanel/Properties/Resources.resx` (+ `.vi.resx`); the `Resources.Designer.cs` beside it is kept by hand (`dotnet build` doesn't regenerate it): a new key needs its property there too. The Map (`server/src/Web/Map/Properties`) and Shared (`server/src/Web/Shared/Properties`) designers are the same.
- Many pages also use a page-local bilingual helper (`L(en, vi)`, `T(en, vi)`, `L4`/`Text` with de and zh-CN), which reads `CultureInfo.CurrentUICulture`; that is accepted as translated.
- Counting `<data ` lines overstates a resx: the English `Resources.resx` files carry 4 example `<data` lines in their schema comment. Before this change the Map resources had 30 strings in English and 30 in Vietnamese (34 vs 30 `<data ` lines); the Map component still had 3 hardcoded labels (ID, Position, Level), now `MapObjectId`, `MapObjectPosition`, `MapObjectLevel`.
- `HostSettingsValidator` (Interfaces) messages are shown on `/host-settings`; they now follow the UI culture (Vietnamese for `vi`), keeping the setting names (`WebPort`, `DatabaseHost`...) which tests look for.
- Guard: `HNMO.Web.Tests/Localization/AdminPanelHardcodedTextGuardTests` scans every `.razor` under AdminPanel, Map/Components and Shared/Components (text between tags; `title`, `placeholder`, `aria-label`, `alt`, `label` and component caption parameters; string literals given to toasts or to status/error/notice/message fields in `@code` and `.razor.cs`, plus AdminPanel/Services). Technical words and sample values are allowed in `HardcodedUiTextScanner.AllowedWords` / `AllowedTexts`. `VietnameseResourcesTests` checks every non-empty English entry of the AdminPanel, Map and Shared assemblies has a Vietnamese one.
- The website's Vietnamese credit line is "Vận hành bởi HNMO, phát triển bởi HenryN" (`client/web/src/websiteThemeEntry.ts`); the admin panel footer (`PoweredByHnmoMadeBy`) now uses the same words.
- `HostSettingsValidator` messages go to the admin panel. In Vietnamese they show the Vietnamese label plus the setting key, e.g. "Cổng web (WebPort) phải từ 1 đến 65535."; the English text keeps the bare key.
- GmManager's default policy reason "Security policy update" is stored in the audit log, so it stays English on purpose.
## Facts checked 12 Dec 2026 (I7: per-OS packages and the updater)

- The 1.0.5 updater (`client/web/bridge/Updater.cs` at the 1.0.5 release commit) refuses any signed release whose `packageTarget` differs from the installed one ("the signed release is for X, this folder is portable"). A 1.0.5 portable folder can therefore not move to a per-OS package directly: it must first update to a portable 1.0.6 (whose updater allows portable -> this computer's own target), then move to a per-OS package of 1.0.7 or later. The main `manifest.json` of 1.0.6 must stay portable.
- From I7 the updater allows only these target changes: none, or `portable` -> the target of this computer (`win-x64`, `macos`, `linux-x64`, `linux-arm64`). A per-OS folder refuses portable and every other target. The move removes the other systems' files (backed up like every other change; `PutBack` restores them) and then deletes the folders it left empty (`PruneEmptyFolders`: never the root, never `save`, never links).
- The `macos` package has `buildMetadata.platform = macos`, `architecture = multi` (both osx runtimes); `UpdateTrust.FitsThisComputer` accepts it on any Mac. `package-signing.py` checks the same required files for `macos` as for `portable` (`server/HNMO.Startup.dll`, `web/HNMO.dll`).
- The hub (`update-check`) does not read the `target` field the launcher sends: it always serves `releases/<tag>/manifest.json`. `update-file` checks the path against that main manifest only and answers with a 302 to the storage; the launcher's download client does not follow redirects (`AllowAutoRedirect = false`, any 3xx is refused). Seen in code only, not tested against the live hub.
- The download page and `/download?os=` give Windows the portable `HNMO.zip`, macOS `HNMO-macos.zip` and Linux `HNMO-linux.deb`; there are no per-OS download links yet.
- `upload-release.sh` reads per-OS packages from `<downloads>/per-os/<target>/HNMO` and stores `releases/<v>/manifest-<target>.json(.sig)` before `manifest.json`; `HNMO_REQUIRE_PER_OS=1` fails before any write if one of the four is missing.
- The installer (`save/updates/runner`, started with `--apply-update`) of a portable folder ran on `runtime/<rid>/dotnet` of that folder. In the local test (1.0.6 portable -> 1.0.7 win-x64, TEST key) the move took that runtime away and the installer stopped with `FileNotFoundException` (System.Net.Security) right after installing: no start check, no rollback. Since this fix the installer runs on its own copy of a runtime that lies inside the HNMO folder (`save/updates/runner/dotnet`).
- Since main's account safety change, the first start of a newer build removes the seeded test accounts that still have the default password ("Admin audit: removed default-password test account ..." in server.log). A copied QA database therefore loses those accounts on the update; that is not the updater.

## Facts checked 13 Dec 2026 (I7 round 2: updater safety and the per-OS release)

- **Rollback after the installer stopped (SF1, round 3):** an installer (update or way back) holds `save/updates/runner/.in-use` (FileShare.None) for its whole life; the system lets go of it however the process ends, so a held lock means a live installer (S1; a lock that can't be checked counts as held). The installer writes `save/updates/<version>/verify.json` (format `Version` 1: the versions, whether HNMO was started and when, `Confirmed`, `RollBackAttempts`, `FilesBack`, `SaveBack`; the process id is information only) through a temporary file and a move, and keeps the journal.
  - Seen running: the marker is first rewritten as `Confirmed`, then the journal goes, then the marker (never the marker before the journal). A confirmed marker is never undone, by the installer path or `RecoverInterrupted`; a later start only finishes the deletes (S2).
  - A start takes `save/updates/.start.lock` (S3), then: no installer and a marker not confirmed with its journal → it counts a try in the marker, starts a `--roll-back` copy of itself, waits until that copy holds its lock, and exits 0. An installer walking back that hasn't put the files back yet → the start exits 0 ("starts again by itself"). Two tries already counted → the start stops with exit code 75 and a message in `update.log`, `launcher.log` and `last.json` (what to do: set `RollBackAttempts` to 0 in that `verify.json` for one more try, or a fresh folder plus the save without `save/updates`; deleting the marker is not advised: the in-process undo can't replace the running launcher's own files); the tray shows its own message for 75 and opens `update.log` (M2).
  - The way back puts the journal back (with retries for files still held), writes `FilesBack`, starts the old version, restores the save backup when the new version had been started, writes the result, and settles the marker last (M1). Any failure is logged and written to `last.json` as `failed`. For an end-to-end test of that, `HNMO_TEST_ROLLBACK_FAILS=1` makes the way back fail, in a Debug build only: the Release launcher (every package) never reads it (`AReleaseLauncherIgnoresTheTestSwitchThatMakesTheWayBackFail`).
  - Before it starts HNMO, an installer waits (Windows, at most a minute) until the tray of that folder has ended: a tray still there takes the new start for a second one (S4).
- **Round 4 (S-E, S-A, S-B, S-C, S-D, N1-N6):**
  - A good update is never undone for lack of its installer (S-E): the new version, started by an installer that then died, confirms the update itself once no installer holds `.in-use` and its web `/health` and admin port both answer (checked 5 s after the start, then every 15 s); a start that would go back first checks whether that version already runs and answers, and confirms it instead. Until confirmed, the running version writes `save/updates/<version>/heartbeat` (UTC ticks), superseded in round 5 below.
  - (Superseded in round 5: the save always comes back.) A way back after a dead installer restored the pre-update save only if the new version couldn't have been played: the marker's `StartedUtcTicks` plus 10 minutes is compared with the heartbeat and with the newest file time under `save/database`. The decision is made before the old files go back (the old version writes its database as soon as it starts) and kept in the marker (`NewVersionRan`); when it ran, the files go back, the save stays, the log says so and names the backup zip (`save/backups`). `SaveBack` in the marker means the save was restored: never twice (N3).
  - A `verify.json` that can't be read, over a journal (S-A): a new marker is made from `plan.json` (as started, the try counted normally) and the start goes back; with no readable plan the start stops (exit 75). A marker of a newer `Version` is never rewritten or undone by an older launcher: the start stops (N5). The marker's temporary file is flushed to the disk (`Flush(true)`) before the move.
  - The gave-up advice says to copy `save` into a fresh folder **without** `save/updates` (that state belongs to the broken folder; copied, the fresh folder would try to undo it).
  - Two tries counted but the old files already back (only the save step failed): the start settles the marker, writes `rolled-back` with "restore it on the control page if you want it", and starts (S-D).
  - Locks (S-C): the check (`IsRunnerInUse`) opens `.in-use` shared (Windows: FileShare.ReadWrite; Linux/macOS .NET takes a shared `flock` for it), so two checks never collide; the installer takes its exclusive lock with retries for 5 s. An `--apply-update` installer that can't take it installs nothing, logs it, starts the old HNMO again and writes `failed`.
  - On a filesystem without `flock` support (some network shares: ENOTSUP), .NET opens the file without a lock: `.in-use` then never looks held, so a start can't see a live installer. HNMO folders belong on a local disk.
  - A start ends (exit 0, "starts again by itself") while an installer swaps files (marker not started, N6) or walks back; after 5 such starts in a row under one lock the lock counted as stuck (N4; replaced by the lock's age in round 5). A start that can't get `.start.lock` within 30 s ends instead of looking too (N1). A way-back installer that starts slowly is waited for up to 3 minutes while its process lives; only one that ended without its lock counts as failed (N2).
  - Exit code 75 outside Windows (S-B): `start-hnmo.sh` (background mode, only when `save/updates` exists) watches the start for 10 s (`HNMO_START_WATCH_SECONDS`) and prints the message and the launcher's reason, exit 75; `Start HNMO.command` and the `.app` show an `osascript` alert naming `save/logs/update.log` (tests: `test-release-scripts.sh`, with `HNMO_OSASCRIPT` pointing at a stand-in).
- **Round 5 (M1, S1, S2, N-a to N-e), replacing the round-4 keep-save rule:**
  - Only a healthy check tells a good version: the heartbeat is written only after web `/health` and the admin port both answered, and counts only when it is at or after the marker's `StartedUtcTicks`. Database file times, how long the version ran and the clock are never used. A start that finds such a heartbeat (marker started, files not back, installed `version.json` = the new version) confirms the update instead of going back. A version that never answered goes back however long it ran (its database writes, from a migration or checkpoints, don't count).
  - A way back always brings back the save from before the update with the files (old programs never run on the new version's database). The old version starts with its game server held while a marker says files back, save not (`UpdateApplier.IsSaveRestorePending`: `GameLauncher.StartAsync` skips the launch, and `StartGameAsync` refuses outside an installer). The installer then waits for the web `/health` only, posts `/api/control/restore` (which stops the game, extracts the zip and restores the database) and then `/api/control/start`, and writes `SaveBack`. The keep-save rule and `NewVersionRan` are gone.
  - Two failed tries with the files already back (only the save step failed): the start goes on with the game server held and says to restore the backup from before the update on the control page (`RestoreNeeded`, exit 0, message in update.log and `last.json`). A host restore there (database restored, no installer running) settles the update (`SaveRestoredByHost`); then Start runs the game server.
  - A start never goes back under a version still running (S1): the plan's web port accepting a connection, or any process whose program is in the folder (except this one and programs under `launcher/`, `save/` (the installer copy) and `postgres/`, a database left behind alone), ends the start (`NewVersionRunning`, exit 0, nothing written, no try counted). If that version answers on both ports, the start confirms it instead.
  - Stuck installer (S2): the installer writes `save/updates/runner/.in-use.since` (UTC ticks) when it takes its lock (fallback: the lock file's time). A start under a lock younger than 30 minutes plus the start timeout (`HNMO_UPDATE_START_MINUTES`, default 10) ends and writes nothing; an older lock counts as one that can't be checked (exit 75, "restart the computer"). `ended-starts` is gone.
  - The self-confirm holds `.start.lock` (2 s wait) while it writes the heartbeat and confirms (N-a); a confirm that throws is logged ("tried again later") and the loop goes on (N-b); nothing is written after the confirm (N-c).
  - `start-hnmo.sh` watches only while a `save/updates/*/verify.json` exists, and stops watching when it goes (N-d). A non-numeric `HNMO_START_WATCH_SECONDS` falls back to 10; the `.command` and `.app` alerts have `giving up after 60`, and an `osascript` failure doesn't change the exit code (N-e).
  - Tests: `SignedUpdateTests` (`OnlyAHealthyHeartbeat…`, `AWayBackAlwaysRestores…`, `TheOldGameServerWaits…`, `AStartNeverGoesBack…` (port and process), `AStartEndsUnderAWorkingInstaller…`, `TheSelfConfirmWaits…`) and `test-release-scripts.sh`.
  - CI `per-os-start (win-x64)` failed from round 2 on: initdb couldn't read `save/db-password.tmp` ("Permission denied"). Cause: the job unpacked the per-OS tar with Python's `tarfile`, which makes each folder with `os.mkdir(path, 0o700)`; on Windows (checked with Python 3.12.10) that folder gets an ACL of its own (SYSTEM, Administrators, OWNER RIGHTS, not inherited). initdb drops to a restricted token (Administrators deny-only) and can't read the file. `windows-start` (Expand-Archive: inherited ACLs) passed the same first start, and moving the folder to `C:` alone didn't help. With `os.makedirs` (inherited, checked with `icacls`) but under `RUNNER_TEMP` (D:), initdb then couldn't change the permissions of the `save/database` folder it made. The job now does both, as `windows-start`: inherited folders, under `C:\hnmo per-os (1)`.
- **Windows on ARM64 (SF2):** the `win-x64` package fits (x64 emulation); `CurrentHostTarget` names `win-x64` on every Windows. On Linux and macOS no emulation is assumed.
- **Clean-up (SF5):** a confirmed update keeps one rollback set, its own `save/updates/<version>/backup`, and takes away the `backup` folders of the other updates. The installer's runtime copy (`save/updates/runner/dotnet`) goes only while no installer holds its lock and no update is in flight: at the next start, or, in the version an installer started, once that installer has ended (M1: deleting it under a running way back made the installer crash before it restored the save). The installer's environment has no `DOTNET_ROOT`, `DOTNET_ROOT_X64`, `DOTNET_ROOT_ARM64` or `DOTNET_ROOT_X86`.
- **Per-OS packages are optional for 1.0.6 (SF4):** `sign` signs only the portable folder; `sign-per-os` (a push to main) signs the four per-OS packages. The release job includes them only when `sign-per-os` and `per-os-start` both succeeded; otherwise it releases the portable folder alone, with a warning. `upload-release.sh` is called with `HNMO_REQUIRE_PER_OS` from the repository variable of that name (unset means 0; `1`, `true` and `yes` count as set; with it set, the Decide step reports an error instead of the warning). Set the variable to `1` from 1.0.7 on: a release without all four per-OS packages then stops before any write.
- **Per-OS start test (SF3):** `per-os-start` starts the `win-x64` package (`smoke-windows-folder.ps1`, the same checks as `windows-start`, which now calls that script too) and the `linux-x64` package (`smoke-unix-package.sh` with an unpacked folder: started with its own `start-hnmo.sh`, the same readiness and bundled-database checks as the .deb). The game data comes from the portable artifact. Round 3: `linux-arm64` (ubuntu-22.04-arm) and `macos` (macos-15) are started too; the folder mode is the explicit `smoke-unix-package.sh --folder <HNMO folder>`.

## Facts checked 13 Dec 2026 (database connection limits; the /move put-back)

**Database connections (release 1.0.6):**
- The launcher starts the folder's PostgreSQL with `-c max_connections=300` (`DatabaseConnectionLimits.ServerStartSettings`,
  given to `pg_ctl start -o`). A setting on the command line wins over `postgresql.conf`, also over a value a host put
  there themselves: a new save folder and one made by an earlier version get it at every start, and nothing in the save
  folder is written. A database still running from an earlier start keeps its limit until it is restarted.
- If that start fails, the launcher reads the lines PostgreSQL wrote to `save/logs/database.log` during it. Only a
  shared memory or semaphore failure ("could not create semaphores", "could not create shared memory segment", Linux's
  "could not map anonymous shared memory", or "No space left on device" with `semget`/`shmget`, e.g. macOS's small
  System V limits) is tried again, with 200, then 150,
  then PostgreSQL's default (100). Any other failure (port in use, lock file, permissions...) is thrown at once, with
  those log lines in the message (`GameLauncher.StartWithConnectionLimitAsync`). Lines from earlier starts in the same
  log don't count: only what was written after this start began.
- The launcher passes the limit the database runs with (the one it started, or `SHOW max_connections` of a database
  still running) to every server program as `HNMO_DB_MAX_CONNECTIONS`. Below 300 the pools are smaller in proportion
  (`DatabaseConnectionLimits.ScaledPoolSize`: size x (limit - 3) / 297, at least 2, or the shipped size if smaller).
  All programs together: 235 of 297 at 300, 147 of 197 at 200, 103 of 147 at 150, 76 of 97 at 100.
- Without the variable (a host's own PostgreSQL, or a still-running database whose limit the launcher couldn't read),
  the server runs `SHOW max_connections` once at its start, before anything connects, without a pool, in its own
  database or in `postgres` while that doesn't exist yet (`ConnectionConfigurator.DetectServerConnectionsAsync`), and
  scales the pools to it. If that fails, it warns and uses the pools for 300. The launcher's value wins when given.
- Checked with the launcher itself and PostgreSQL 16.9 binaries on Windows (`DatabaseConnectionLimitTests`, set
  `HNMO_TEST_POSTGRES_BIN`): a new save folder shows `SHOW max_connections` = 300; a save folder made and started the old
  way shows 100, and 300 after the launcher's next start, with `postgresql.conf` unchanged; a database still running the
  old way is used as it is and its 100 is passed on. The fallback order and the log check are unit tests with made-up
  pg_ctl failures; a real semaphore failure was not reproduced (not run on Linux or macOS).
- Pool sizes per server program (`DatabaseConnectionLimits`, applied by `ConnectionConfigurator.Effective` to every
  context's connection string): the owner role's pool (game data, admin panel, typed contexts, the SQL stores: item
  trace, gifts, GM log, player feature state, item serials) 30; the account role (accounts, characters, trades) 20;
  config, friend and guild 5 each; the shared database (login tickets, Arena points, shared accounts and coins, set in
  `Program.UseSharedAccounts`) 10. Season 6.3: 75. Season 9 and the Arena keep the admin panel's users in the Season 6.3
  database (`ConfigFileDatabaseConnectionStringProvider.ApplySeason` skips `AdminPanelContext`), a pool of its own,
  capped at 5: 80 each. All three: 235, which leaves 62 of the 297 PostgreSQL gives non-superusers (300 minus 3 reserved).
- A full pool waits for a free connection up to 60 s (Npgsql `Timeout`, set by `Effective` and for the shared database
  by `ConnectionConfigurator.SharedDatabaseConnectionString`; Npgsql's default is 15 s).
  Checked: 300 saves at once (each a 1.2 s transaction) through the account pool of 20 all complete (about 18 s); with
  the 15 s default, 40 of 300 failed with the pool exhausted (`DatabasePoolLimitPostgreSqlTests`).
- A pool size or `Timeout` in the host's connection string wins (`Maximum Pool Size` or `MaxPoolSize`, any case; also
  for the shared database when it is set on the owner's connection string). Npgsql refuses `Max Pool Size` ("Couldn't
  set max pool size"). `Command Timeout` is a different setting.
- `DatabasePoolLimitPostgreSqlTests`: 470 operations at once (150 per program, plus 10 admin panel ones in each of the
  Season 9 and Arena programs, each holding its connection 0.4 s) with the shipped pools against a role limited to 297
  connections: none refused, at most 235 connections at once. The same operations with the earlier defaults (no pool
  size, so Npgsql's 100, and a limit of 97): 125 to 298 refused with 53300 in each run, plus a few connects turned away
  by the socket on Windows. A role's `CONNECTION LIMIT` gives the same 53300 as `max_connections` and doesn't apply to
  superusers; a `GRANT CONNECT` to the role keeps `DROP ROLE` from working (2BP01) until it is revoked.
- Deploy files which start PostgreSQL without `max_connections` (so its 100) and don't pass `HNMO_DB_MAX_CONNECTIONS`
  (left as they are for the owner to decide): `server/deploy/all-in-one/docker-compose.yml`,
  `server/deploy/all-in-one-traefik/docker-compose.yml` (and its `docker-compose.prod.yml`),
  `server/deploy/distributed/docker-compose.yml`, `server/deploy/kubernetes/hnmo/values.yaml` (postgres:17). The
  `tests/reconnect-real/stack.sh` web test already starts it with 300.

**The put-back after `/move` (rubber-band):**
- Cause: the landing point of a warp was picked at random in the gate's rectangle without looking at the terrain.
  Season 6.3's `/move lorencia` gate (warp 2, gate 17, x 133-150, y 118-134) has 52 blocked cells among its 306 landing
  points (17 %); Devias (warp 4) 9 of 315; every other warp of the S6.3 warp list none. A blocked landing was found only
  when the client's ready packet (F3 12) came, and the server then warped the player again, to the safezone
  (`RecoverFromBlockedSpawnAsync`). The client's first walk, sent right after its ready, arrived while the player was
  between the two maps: dropped ("requested to walk ... while changing maps"), and the hero put back when the client
  was ready the second time, about a second later ("walked while changing maps; putting the client back").
- The web client sends nothing out of order: `mapChanged` holds walks while it loads (`changingMap`) and sends
  `ClientReadyAfterMapChange` before any walk; the server handles one connection's packets one after the other.
- Fix: every placement at a gate picks a random walkable cell of it (`ExitGateExtensions.GetRandomWalkablePoint`; any
  cell when it has none or the terrain is unknown): warps (`PlayerMapTransitions.PlaceAtGateAsync`, the running map's
  terrain), new characters (`CharacterInitialization`), moves off inactive and mini game maps (`Player`), the Arena home
  (`ArenaPlugIn`), both reset paths (`ResetCharacterAction`, `ResetOptionsPlugIn`), summons (`PlayerSummon`) and the
  test accounts' characters (`Version075` and `VersionSeasonSix` `TestAccounts/AccountInitializerBase`). The
  cells are `GetRandomPoint`'s landing points (differing upper bounds exclusive): the bots' gate choice
  (`BotNavigator`) checks exactly these, and an inclusive version let a warp land on a cell it hadn't checked
  (`BotLeaderFollowMapIdentityTest.SameMapGateSelectionDoesNotPathfindPerLandingPointAsync` failed). So the two reset
  paths (`Rand.NextInt(X1, X2)`) already had this domain; the moves off inactive and mini game maps and the Arena home
  (`X2 + 1`) now no longer reach the upper row and column. Terrains read from map definitions are built once per
  terrain data (cached), not per placement. `GameMapTerrain.GetWalkableCoordinate` is not used because it gives the gate's first walkable cell, which
  would put everyone on the same cell.
- Tests (each fails without the change): `ClientReadyAfterMapChangeTests.AWalkRightAfterTheReadyIsAppliedAfterAWarpToAPartlyBlockedGateAsync`
  (before: the player is warped again at once); `NewCharacterSpawnTest` (Season 6.3 data: 500 new Lorencia characters,
  none on a blocked cell; before: character 6 started at 140,126, blocked); `ResetCharacterActionTest.MoveHomePutsTheCharacterOnAWalkableCellOfTheSpawnGateAsync`
  (before: a blocked cell); `ExitGateExtensionsTest` for the helper's cells, fallback and cache.
- `missions-live.spec.ts` without its walk retry, against a fresh `-demo` server for each run (Windows, CI's setup with
  spare ports): 10 of 10 passed on the first try; the server logs of all 10 have no "while changing maps" line.

## Facts checked 13 Dec 2026 (updater rollback: host secret and status)

- `save/host-setup.token` (the launcher's host secret, new at every start) is left out of save backups and never written back by a restore (`ControlOperations.IsLeftOutOfBackup`). Before, the updater's rollback restored the save while HNMO already ran again and put the older secret back: the tray and the host commands got HTTP 403 until the next start.
- Save backups also leave out `*.lock` files: a restore over a lock file that a running program holds stopped half-way.
- The installer writes `save/updates/last.json` through a temporary file and a move. The update status re-reads it whenever its write time or length changed, and counts a read only once it parsed (not while an update runs in that process). The installer writes its result after it started the new version, so the admin panel showed the previous update's result until a restart.
