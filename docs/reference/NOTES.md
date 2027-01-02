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

## Desktop C++ client tests (Windows `<build-dir>`, preset `windows-x64`)

- `ctest -R "\[data\]"` runs about 734 data tests.
- `MU_TOOLTIP_SNAPSHOT_UPDATE=1` re-records `item_tooltip_snapshot.txt`.
- The `[buffs]` writer check needs `Buffs.json` in `WriteBuffsJson` order: `description` comes after `displayName`.
- Item descriptions need every UI locale. Vietnamese texts of shared lines live in `Data/Items/Tooltips/Tooltip.json` (keys such as `reinforcementJewel`).

## S9 interface extract (2 Dec 2026)
`s9-interface-extract/`: the tools that turn the 981 Season 9 interface textures into PNG (made locally, not committed) and the 96 Scaleform window files decrypted. The `.ozd`/`.ozg` files use the same ModulusCipher as S9 `.bmd`/`.map`/`.att` (`client/web/src/modulusCipher.ts`); `.ozd` -> DDS (DXT3), `.ozg` -> `GFX`. See its README.

## Facts checked 4 Dec 2026 (read before re-checking any of these)

**Item sizes:** `tables/item-sizes-hnmo.csv` (S6.3 realm, 856 items) and `tables/item-sizes-hnmo_s9.csv` (S9 realm, 1119 items).
- Columns: group, number, width, height, storable, tradable, durability, English name.
- Exported read-only from the local QA package databases (`<qa-package>`, PostgreSQL 55442; that package is an older server build). Re-export after big item changes.
- Example: Devil's Invitation (14,19) is 1x1. Its model is drawn taller than a cell in every theme; the s9 theme now fits models into their cells (`5d878662e`).

**Season 9 data in the repo:**
- `client/src/bin/Data_S9` holds 8,563 delta files (455 MB). `Data_S9.same-as-Data.txt` lists the 10,384 files identical to Data.
- The source is the local Season 9 client `Data/` pack.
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

**Local QA package (`<qa-package>`):**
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
  - The full difference list is `docs/reference/qa-reports/master-tree-diff.md`.

**Desktop build on this PC:**
- If the local vcpkg registry cache (`%LOCALAPPDATA%/vcpkg/registries/git/.git/config`) gets zeroed, rename the folder; it was renamed to `git.corrupt-20261204` and re-cloned.
- The build needs `<VS_INSTALL_DIR>/Microsoft Visual Studio/Installer` on `PATH` (for `vswhere`).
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

## Facts checked 12 Dec 2026 (desktop client and the Season 9 server features, #570)

- **C2 F5 62 has two meanings.** The server sends the skill cooldown snapshot (`SyncSkillCooldownsPlugIn`,
  `{"c":[[skill,remainingMs,totalMs],...]}`) and the Gremory Case list (`{"ok":...,"rewards":[...]}`) with the same
  header. A client must tell them apart by the JSON: the desktop's `ClassifyF5` takes a JSON object with `ok` or
  `rewards` as the list and anything else as the snapshot. The web Gremory window reads every F5 62 as a list, so a
  snapshot sets its "could not be loaded" status until the next list (the next open asks again).
- The server writes these JSON answers with System.Text.Json's default encoder: non-ASCII text (Vietnamese messages,
  `sourceVi`) arrives as `\uXXXX` escapes. Matching and store search use camelCase names and write `null` for an
  absent `error`, `message`, `myListingId`, `myApplication` and `guild`.
- The desktop sends F5 61/63/67/6A as raw C1 bytes through `Connection::Send` (the managed side sets the length
  byte), so the bytes on the wire are the ones its unit tests check; the build also regenerates the
  `SendHnmoGremoryCase*`, `SendHnmoMatchingCommand` and `SendHnmoStoreSearchRequest` bindings. Claim: `C1 18 F5 63`, the 16 bytes of the
  id's 32 hex digits in written order, then the auth code little-endian (`GameLogic/SeasonNine/S9ServerFeatures`).
- Desktop entry points on a Season 9 Realm: the window menu (U, or the HUD's window button) has a box of four rows
  above its six: Gremory Case, Matching, Store Search, Event Inventory (owner's decision, 12 Dec 2026). Alt+K/L/S/E
  stay as extra shortcuts behind one switch (`kSeasonNineAltShortcuts` in `UI/HUD/HotKey.cpp`) until the owner
  decides. The event inventory part is "Coming soon": the server has none.
- The server answers every Gremory claim with F5 64 and then a fresh F5 62 (`GremoryCaseService`), so the list
  arrives right after a failed claim: the desktop keeps the claim's error shown across that list. A reward past its
  `expiresAtUtc` has its Claim button disabled (the server would answer `gone`).
- A store search answer with `partial: true` is `ok` and carries a notice ("only a part was searched") in
  `message`: the desktop shows it as a neutral line, not an error.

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

## Facts checked 12 Dec 2026 (bound items, K3 leak closure)

Checked on main 6ec25b113 with tests (each fails without the fix, branch `feat/bound-lifecycle-hardening`).
- Bound status lives in `GiftItemRegistry`, keyed by `Item.Serial`, outside the EF save. A tag is never removed (unbinding re-registers it with `IsBound = false`), so a deleted item's tag can still be read by its serial. The fixes bind *before* the save, so a failed save can only leave an extra bound tag, never a free item.
- `PostgresGiftItemStore` (table `data."GiftItemTag"`) keeps a 5 s cache, misses included: a binding written by another process (the account editor) is seen at most 5 s later. A database that can't be reached makes `IsBound` throw; it is never read as "not bound".
- On main these turned a bound item into a free one: applying a jewel (the item wasn't bound), quest hand-in rewards, NPC registration rewards (dropped for anyone once the owner time ended), Pentagram attach/extract/rank-up, Muun evolve/feed/exchange/energy, Combining Leftovers outputs and coins, Mount Chain crafts and salvage shards, the S6 Lucky Coin/Cherry Blossom/Mu Rummy exchanges, Pandora Pick mining and repair, and the S9 Trophy of Battle mix (which also pays coins).
- Not leaks: trade, market, escrow, personal store, Gremory, mail and dropping check `IsBound` when the item moves (market and escrow hold the item from the listing). The Jewel Bank refused bound deposits (`JewelBankPlugIn`); replaced by a separate bound balance, see the next section.
- Value that is carried over several requests (NPC registration hand-ins, Muun energy, mount shards, a Mu Rummy game) is tracked by a saved marker: a tag stored under `BoundItemInheritance.PendingKey(scope, owner id)`. It is taken (`UnboundBy = "reward-given"`) when the reward is given.
- Coins (GoblinPoints, WCoin) can leave the account (escrow, market and shop prices), so an exchange that can pay coins refused bound tokens; replaced, see the next section.

## Facts checked 12 Dec 2026 (bound items, owner answers Q1-Q6)

Owner answers of 12 Dec 2026 to #569 part 1, built on `feat/bound-lifecycle-hardening` after merging main (Gremory Case #573); each rule has a test that fails without it.
- Q1 Zen: Zen paid for bound inputs is still paid. Zen stays on the character and can't be moved as an item.
- Q2 Coins: an exchange of bound tokens/materials is made, its items are given bound and only its coins are left out, with the note "No coins are given for bound items." / "Vật phẩm đã khóa không được đổi ra xu." (Combining Leftovers exchanges, S6 Lucky Coin/Cherry Blossom tiers, S9 Trophy of Battle). Free inputs are always taken first (`S6EventsEngine.TryConsumeStackedItemsKeepingBoundAsync`, the leftovers and mount bags are read free-first), so a player who has free inputs gets the coins.
- Q3/Q4 "only the bound part is bound":
  - Muun energy and mount shards are kept as two amounts: `MuunState.BoundEnergy` (in the Muun state JSON, `boundEnergy`) and `MountAccountState.BoundShards`, both counted inside the total. Rule (deterministic): bound units are spent first. A level-up or craft is bound only if it spends at least one bound unit; when the bound amount reaches 0 the marker is closed, so the free rest levels or crafts free items.
  - A Mu Rummy game takes one Card Deck (free decks first), so a game is wholly bound or free; its marker is taken when the game is finished.
  - The Pandora Pick is a tool, not an input: jewels mined with a bound pick are free. Owner decision 12 Dec 2026 (round 3): a bound jewel that repairs the pick no longer binds it either (`PickRepairRule.BoundJewelBindsPick = false`, the one switch); a bound jewel can so turn into free mined jewels, which the owner accepts.
  - An errtel keeps its own status: attaching a bound errtel binds the pentagram and leaves a marker for that socket (`PentagramActions.SocketKey`); taking the errtel out binds it only from that marker, which is closed after the save. A free errtel from a bound pentagram comes out free.
  - Tags are still written before the save where the registry is outside the transaction (a tag written after a save that then can't be written would leave a free bound-derived item). A failed save can leave an extra tag on an item that never existed or on one that is rightly bound. The socket marker is the exception: closed after the save.
- Q5 Jewel Bank: a bound jewel goes into the jewel's bound balance, stored as `JewelBankBalance` rows with the key `bound:<key>` (the key column is text up to 64, so no migration). Withdrawing `bound:<key>` gives jewels bound with the trace of the newest bound deposit (marker `JewelBankPlugIn.BoundBalanceKey(account)`). Escrow's bank keys: see the round-3 section (before it, escrow used keys equal to the currency name, `JewelBless`…, a pool the Jewel Bank never fills). The website withdraws configured keys only. Both balances show in the F7 window (with "Withdraw bound"), on the website account widget (bound shown, game-only) and on the admin Jewel Bank page (per-account free/bound table). Concurrency: two withdrawals of the whole bound balance at once give it once (PostgreSQL test).
- Q6: castle siege marks and mission progress count normally; event and mission rewards are not bound.
- Hardening: `HeldItems.GiveAsync` checks the binding again when a held market/escrow item is given (an item bound while held goes only back to the account which held it; `HeldByAccountId` in the snapshots, empty for old entries), the personal store checks it again under the store lock, and Blood Castle's quest item / Illusion Temple's relic lost at death are, when bound, only for their owner (`DroppedItem.LostBy`).
- CI note: the test configuration has `ItemDropDuration = 0`, so a drop's remove timer fires at once and `DisposeAsyncCore` sets its owners to null, after which `IsPlayerAnOwner` is true for anyone. Drop tests that check owners must set a drop time first.

## Facts checked 12 Dec 2026 (bound items, review round 3)

Fixes on `feat/bound-lifecycle-hardening` after an independent review; each has a test that fails without it.
- Escrow and the Jewel Bank: escrow names jewels by currency (`JewelBless`, `JewelSoul`, `JewelChaos`, `JewelCreation`, `JewelLife`), the bank by key (`bless`, `soul`, `chaos`, `creation`, `life`). `EscrowJewelKeys.ToBankKey` maps both; any other key from the client (`bound:bless`, unknown) is refused on create and nothing is taken. Before, the client's key was used as it was: `bound:bless` moved a bound balance to another account, and `JewelBless` debited a balance nobody fills. Contracts made before keep their old line keys; refunds map them. The escrow window's balances are now the bank's free balances.
- Withdrawing a bound balance with no marker for the account (`JewelBankPlugIn.EnsureBoundBalanceMarker`) writes a marker first, so the jewels come out bound to the account, never free.
- Held market/escrow items bound while held: the buy or accept checks `HeldItems.IsBoundNowAsync` before any payment. Market: the listing is cancelled and the item goes to the seller's deliveries. Escrow: the contract is cancelled as admin, everything goes back to the seller. A delivery found bound when claimed (`GiveResult.Bound`) goes back to `HeldByLogin` (new in the snapshots) and the claim goes on with the other deliveries; it is never counted as "bag full". Entries made before (no `HeldByLogin`) stay held.
- A bound item's tag must carry its serial before it is saved into a held storage: `GiftItemRegistry` is keyed by serial, and the in-memory test context keeps a copy made at save time. `Item.Equals` compares ids, so tests compare items with `ReferenceEquals`.
- `DroppedItem` keeps the named owners in a readonly field: `_owners` is set to null when the drop is disposed, after which a bound drop was open to anyone.
- NPC registration and Mu Rummy markers are cleared when a new round starts (registration count 1, Rummy "start"), so a marker left by a crash or a count reset doesn't bind the next round.
- Muun feed: the bind stays before the save (a registry write after a good save could fail and leave a free item). A failed save (false or an exception; an exception used to skip the undo) puts the active Muun's tag back (`MuunCompanion.UndoFeedBinding`): its earlier tag, or unbound with `UnboundBy = "save-failed"`. The Mu Rummy marker fix has no test of its own (same pattern as the registration test).
- Mount craft: binds by the bound-shard count `MountChainEngine.CompleteCraft` returns from the update that spent them; bound shards whose marker was lost still make a bound mount.
- Gremory Case: a bound item put in the case leaves a marker (`GremoryCaseService.BoundOriginKey`); the claimed item's tag keeps the original binding time, so the auto-unbind clock doesn't restart.
- F7 window: a bound bag jewel's deposit button says "Deposit 1 (bound)" (`data-jb-deposit-bound`), free jewels of the same kind are offered first, and "Deposit all" counts the bound ones.

## Facts checked 13 Dec 2026 (player context save guard, #575 follow-up)

- The player's own context now refuses its saves itself. `ISaveBlockingContext` (Persistence) is implemented by `EntityFrameworkContextBase` and `InMemoryContext`, so by both player contexts.
  - `PlayerPersistence.DisableSaves` (called by `Player.DisconnectWithoutSave` and `DisableSavesForTests`) sets `SavesDisabled` and calls `BlockSaves()` on the player's `PersistenceContext`, before any await.
  - Once blocked, `SaveChangesAsync` returns false and `SaveChangesWithAssetOperationAsync` returns Refused, whoever calls them (a cast, an alias, a helper, a `.razor` page). The in-memory `SaveChanges()` returns false too.
  - EF checks the block once the context's save lock is held, so a save waiting behind a running one doesn't write after the block. PostgreSQL-checked (`EscrowPostgreSqlTests.SavesWaitingForTheContextLockAreRefusedAfterTheBlockAsync`): with the context's `_lock` held, a queued `SaveChangesAsync` and a queued `SaveChangesWithAssetOperationAsync` return false / Refused once the saves are turned off before the lock is released; the Zen is unchanged and there is no receipt.
  - The block starts at `AssetOperationCommitter.MarkOutcomeLost`, after the outcome read-back. While the read-back runs, the context isn't blocked yet; the guard then is the persistence-lock convention (`CommitAsync`'s caller holds the player's persistence lock, so no other save of the context runs meanwhile).
  - `PlayerPersistence.DisableSaves` is atomic (`Interlocked.Exchange` on an int; of two callers only one starts the disconnect), and `SavesDisabled` is read with `Volatile.Read`. `InMemoryContext`'s blocked flag is volatile, like EF's.
  - Contexts that don't implement it (test mocks, the `SaveFailingContext` proxy) aren't blocked; a warning is logged, and only the gates guard them.
  - PostgreSQL-checked (`EscrowPostgreSqlTests.ABlockedPlayerContextWritesNothingAsync`): after the block, a plain save and an asset commit write nothing (Zen unchanged, no receipt row). With saves on, both write.
- `SeasonSharedAccounts.SaveWithCoordinatedCoinsAsync` is now internal and returns false at once when `player.SavesDisabled`, before the shared coin store is reached.
- `Player.SaveOwnContextAsync` is now internal (only GameLogic calls it).
- `PlayerContextSaveGuardTests.ARemotePlayerHandlesPacketsThroughTheExclusiveGateAsync`: a packet raised on a `RemotePlayer`'s connection reaches no handler once its packets are dropped.
- The source scan moved from `EscrowConsistencyTests` to `PlayerContextSaveGuardTests.ThePlayersOwnContextIsSavedOnlyThroughTheGate`. It is the second layer.
  - It scans `.cs` and `.razor`, with comments skipped.
  - It finds direct saves in any shape (`!`, `?.`, casts, `as`), saves through an alias (`as`, `?.`, `this.Player.PersistenceContext`, a plain assignment, `is T x`), and a `PersistenceContext` passed to a method or constructor whose body saves a context parameter.
  - The allow-list is per method, not per file. An entry that matches nothing fails.
  - Allowed: `Player.SaveOwnContextAsync`, `PlayerPersistence.SaveProgressAsync`, `SeasonSharedAccounts.SaveWithCoordinatedCoinsAsync`, `AssetOperationCommitter.CommitAsync`. Also, for the admin panel's own context: `ItemTable.OnCreateClickAsync` / `OnRemoveClickAsync` and `MapEditor.ImportFileSelectedAsync`.
  - It is text-based, so it can still be fooled (a delegate, reflection, a helper two calls deep); the context block is what holds then.
- Negative controls, each fix taken out alone:
  - the in-memory block made a no-op or ignored: `EverySaveOfABlockedContextIsRefusedAsync(True)` fails;
  - the EF block ignored: `ABlockedPlayerContextWritesNothingAsync(True)` fails;
  - the `SavesDisabled` check in the coordinated-coin save removed: `TheCoordinatedCoinSaveRefusesWhenSavesAreOffAsync(True)` fails;
  - `RemotePlayer` calling the packet handler directly: `ARemotePlayerHandlesPacketsThroughTheExclusiveGateAsync(True)` fails;
  - the EF block checked before the context's lock instead of after it: `SavesWaitingForTheContextLockAreRefusedAfterTheBlockAsync` fails.
- Follow-up, not fixed: a trade completed by the partner writes the blocked player's trade items through the trade context (a context of its own, not blocked). It is safe: the blocked player's packets are dropped, and Zen moves as deltas. The trade receipt doesn't check `AssetOperationCommitter.IsUncertain`.
- `FirstRunDatabaseKeepPostgreSqlTest` now uses the server of `HNMO_TEST_POSTGRES` (skipped when it is unset) instead of a hard-coded localhost:5432, and drops and creates only a database of its own with a unique name (`hnmo_firstrun_<guid>`), dropped again at the end. Before, it recreated the database `hnmo` of whatever ran on localhost:5432.

## Facts checked 13 Dec 2026 (bound items, review round 10)

- MF-1: the Gift Box collect (`GiftBoxGameActions`) and the VIP actions (`VipGameActions`: pending coins, purchase, daily) saved the player's own context directly, outside the gate. After `SavesDisabled` was set, they could still write the suspect context (the reviewer's probe: 19 of 20 runs).
  - `Player.SaveOwnContextAsync` is now the one gate for a direct save of a player's own `PersistenceContext`: it writes nothing once saves are off.
  - Direct saves of a player's own context in `server/src`, after the fix:
    - `Player.SaveOwnContextAsync` (the gate);
    - `PlayerPersistence.SaveProgressAsync`, and `SeasonSharedAccounts.SaveWithCoordinatedCoinsAsync` / `SharedCoinCoordinator` which it calls (gated by `SavesDisabled`);
    - `AssetOperationCommitter.CommitAsync` (central gate);
    - `GiftBoxGameActions` and `VipGameActions` (now through the gate).
  - Every other `SaveChangesAsync` in GameLogic saves a context of its own (trade and player store item contexts, letters, dropped items, mission coins, gift codes, Gremory, event rewards, combining leftovers, VIP daily, castle siege, Gens, mini games, chat). The website Gift Box/VIP controllers save their own contexts, and the admin `ItemTable` saves the panel's context.
  - (Moved and hardened, see "player context save guard".) `EscrowConsistencyTests.ThePlayersOwnContextIsSavedOnlyThroughTheGate` fails on a new direct save of `PersistenceContext` (or of a local alias of it) outside these files.
- SF-1: `Player.HandlePacketExclusiveAsync` drops a packet when `IsDroppingPackets` is set (the same flag as `SavesDisabled`). It checks before taking the persistence lock and again once the lock is held. `DisconnectWithoutSave` sets the flag before any await, and `RemotePlayer` handles packets through it.
- The disconnect message is the `PlayerMessage` resource `DatabaseInterruptedLogInAgain` (EN, VI).
- Escrow calls `MarkOutcomeLost` itself only for a replaced commit (tests); `CommitAsync` does it otherwise. The BOM added to `AssetOperationCommitter.cs` in round 9 is removed.

## Facts checked 13 Dec 2026 (bound items, review round 9)

Negative controls, each fix taken out alone (148 tests of the affected suites):
- disconnect without a save: 12 fail;
- central gate: 3 fail;
- clear at login: 1 fails;
- time limit: 1 fails;
- legacy receipt: 1 fails;
- SF-b: 2 fail;
- loop stop after Unknown: 0 fail. It is backed by the `SavesDisabled` break at the top of the loop and the check in `GiveGoodsOnceAsync`.

`DatabasePoolLimitPostgreSqlTests` (from #581) needs a test server that allows more than 235 connections. With `max_connections=100` the shipped-limits case fails with 53300; at 300, all 5 pass.

Owner decision (round 9), replacing the round-8 SF-4 bag reconcile. The reconcile let goods given with a lost answer be spent, moved, traded or dropped before the receipt check; `TakeGoodsBackAsync` only took back what was still in the bag (reproduced: 500 owed, 800 received). The new rule: an unknown outcome disconnects the player WITHOUT a save.
- `AssetOperationCommitter.CommitAsync` returning null (the outcome can't be read) calls `MarkOutcomeLost`, which runs `Player.DisconnectWithoutSave`:
  - `PlayerPersistence.SavesDisabled` is set, so every `SaveProgressAsync` of that context (periodic, logout, teardown) returns false and writes nothing;
  - the player gets "The connection to the database was interrupted; please log in again." (VI: "Kết nối tới cơ sở dữ liệu bị gián đoạn; vui lòng đăng nhập lại.");
  - then the player is disconnected.
- The next login loads the character from the database: the goods are there when the commit went through. When it didn't, they aren't, and the delivery is still owed, guarded by its receipt.
- The round-8 `SettleUnknownGiveAsync` and the reconciler set in `GiveGoodsOnceAsync` are removed. The Muun exchange keeps its own `SuspectReconciler` mechanism.
- Central gate (MF-2): `CommitAsync` returns Refused while the account `IsUncertain` or the player's saves are off. This covers `TryAdjustJewelBankAsync` (escrow jewels), `MuunCompanion.CommitStateAndSaveAsync` and every other `CommitAsync` caller (Gremory, event rewards, combining leftovers, Jewel Bank).
- The escrow and market claim loops stop after an Unknown outcome.
- SF-a: the uncertain flag holds the operation id and since when. It is cleared:
  - at a login (`Player.SetAccountAsync`, a fresh load; logged as a warning);
  - when the disconnect without a save ends;
  - after `UncertainLimit` (15 minutes), with an error log line naming the operation and the account.
- SF-b: when the read-back after a lost answer finds this operation's receipt, escrow and market operations (source `escrow`, kind `escrow*` or `market*`) don't use `AcceptChangesOfCommittedOperation`. The player is disconnected without a save instead (the result is still Committed). Other kinds accept as before.
- Gremory claims and every other `CommitAsync` user now also disconnect on an unknown outcome.
- Nits:
  - the admin texts name the refund tool: the Gift box / Mail page (Zen or coins; it asks for a reason and writes to the activity log);
  - a legacy escrow item (no storage id) counts as held only while its delivery's goods receipt `escrow:claim-goods:<id>` isn't written (an unreadable receipt counts as held).
- (Round 10: the Gift Box and VIP direct saves of the player's own context were found and gated, see "review round 10".) Follow-up, not fixed: direct `SaveChangesAsync` calls on separate item contexts (trade, player store, letters, dropped items) don't pass the gate. They only matter in the moment between the lost answer and the disconnect, which starts right away.
- PostgreSQL-checked: with a lost answer, the database ends with the delivery's Zen once and one receipt, whether the receipt was written or not, even when the context's Zen was spent before. Negative control in the same fixture: the context saved anyway (a plain save) writes the Zen with no receipt, and the relog is given it again.

## Facts checked 13 Dec 2026 (bound items, review round 8)

Negative control: with the MF-E, SF-A, SF-B (escrow and market), SF-3, SF-4 and confirmation fixes taken out, 8 of the 9 new test cases failed; the 9th (coins already given by their reference) passes either way.

Owner decision (round 8), replacing the round-5 rule: a paid sale whose held item turns out bound is ALWAYS frozen with an admin alert. There is no automatic refund or undo any more, in escrow or in the market; the admin settles it with the audited actions (return the goods, release the payout, mark settled). Four review rounds of auto-undo edge cases (the last, MF-E: a partly given delivery undone as "whole", buyer 1,500 and seller 500 on a 1,000 sale) showed the auto-undo itself was the risk.
- `EscrowEngine.ResolveBoundSale` and `MarketEngine.ResolveBoundPurchase` only freeze: what is left of the goods and the seller's unclaimed payout go to the frozen list / `MarketBoundAlert`; a payout marked by a claim stays with its claim (given: the seller's; not given: frozen when the claim ends). The reason code stays informative: escrow `CoinPrice`, `OffPlatformPrice`, `PartlyDelivered`, `PayoutClaimed`, `BoundDuringClaim`, and the new `BoundAfterSale` (whole goods, payout waiting); market `NoPaymentFound`, `CoinPrice`, `PayoutClaimed`, `NoHolder`, `BoundAfterSale`. Removed with the undo: `EscrowContract.BoundRefundAtUtc`, the `-bound-return`/`-bound-refund` deliveries, the market `refund:`/`bound-return:` entries, the "BoundRefund" notice and the claim's second run. `EscrowBoundSaleVoid` is now `EscrowBoundSaleFrozen`.
- SF-B: the seller is recorded as having the payout (`BoundPayoutClaimedBy`, `MarketBoundAlert.PayoutClaimedBy`) whenever the payout isn't among the unclaimed payouts or the price was coins, whatever the code (before: only `PayoutClaimed`/`CoinPrice`).
- MF-E: a claim that gives a delivery only in part writes what is left back while the delivery is still marked (`EscrowEngine.TrimClaimedDelivery`, one store change). Before, `RestoreOwedDelivery` was a no-op while the delivery was still in the store. The parts given leave the delivery; Zen or legacy items whose outcome is unknown stay, and their receipt decides at the next claim. A delivery given in part ends Unknown (mark kept), not NotGiven.
- SF-A: the receipt shortcut for a mark left by a stopped claim only applies to a seller-payout-shaped delivery (only Zen or jewels). A delivery with items or coins runs its claim again; each part is given once (held items by their storage, Zen/legacy items and jewels by their receipts, coins by the reference `escrow-owed:<id>`).
- SF-3: `MissionCoinGranter.GrantOnceAsync` returns `CoinGrantResult` (Granted, AlreadyGranted, NoAccount, Invalid, Failed). A save that throws is read back by the reference (there means AlreadyGranted). The escrow claim goes on only on Granted/AlreadyGranted; otherwise the coins keep waiting. `GrantAsync` keeps its old meaning (true only when given now).
- A jewel refund with a `Conflict` receipt counts as given, like the goods.
- (Replaced in round 9 by disconnect-without-save, see "review round 9".) SF-4 (was on main): when a give's commit lost its answer, the goods stayed in the bag and the next ordinary save wrote them with no receipt; after a restart the delivery was given again. Now `GiveGoodsOnceAsync` (escrow deliveries and market Zen payouts) sets `Player.SuspectReconciler`, the mechanism the Muun exchange already used: every save and every give first reads the receipt with a context of its own. Written with this give's payload, the changes are accepted as saved. Not written, the goods leave the bag (items detached, Zen taken back). Unreadable, saves keep waiting. Follow-up, not fixed: accepting the changes as saved also accepts unrelated changes made between the lost answer and the read (same as the Muun exchange), and Zen spent meanwhile can't be fully taken back (logged as an error).
- Admin pages: "Return to original account" asks for a confirmation when that account also has the payout by its own claim, and the activity-log entry says so. While the seller's payout is only marked by a claim, the badge reads "Payout claimed by the seller X (may still be in progress)".
- Test hooks: the static `CommitOutcomeForTests` is replaced by the instance hooks `EscrowContractsPlugIn.CommitForTests` / `MarketPlugIn.CommitForTests` (they commit in place of `AssetOperationCommitter.CommitAsync`) and `EscrowContractsPlugIn.CoinGrantForTests`.

## Facts checked 13 Dec 2026 (bound items, review round 7)

Fixes on `feat/bound-lifecycle-hardening` after the re-review of round 6; with the fixes reverted, 9 of the 11 bound-payout test cases tried failed (the 2 that passed cover paths the fixes don't touch).
- MF-D: a claim's end is now three-way (`GiveOutcome`: Given, NotGiven, Unknown). The mark is lifted only when it is certain nothing was given. These keep the mark: the commit's outcome can't be read (`AssetOperationCommitter.CommitAsync` returns null), the account's operations wait (`IsUncertain`), a jewel refund's outcome is unknown, part of the delivery was given already, or an error came after the give. A kept mark counts as claimed for the bound check, so the buyer's claim freezes the sale with nothing refunded. Before, the payout was unmarked and a 1,000 Zen sale paid out 1,900.
- SF-A: a mark left by a claim that stopped is settled first by its receipts (`escrow:claim-goods:<id>` and, for jewels, `escrow:refund:claim:<id>`; market `market:zen-payout:<id>`). When all are written, the payout is closed as given (`RecordStaleClaimGiven`, `RecordStaleZenPaid`), and a frozen sale records it as claimed by the seller (`BoundPayoutClaimedBy`, `MarketBoundAlert.PayoutClaimedBy`) instead of freezing it. When none is written, the payout of a frozen sale is frozen for the admin as before. When the database can't tell, it waits.
- SF-B: while the alert is open, the goods don't go back to an account that has the payout by its own claim, or that got the coins at the sale (`BoundAdminResult.ClaimedByThem`, with its own toast). After the admin marks the alert settled, they can. A release with nothing frozen because the seller's claim paid it gives AlreadyDone, with an "already paid by claim" toast; the admin page shows a badge for it.
- Records from before `PayoutReleasedTo` was kept: a released payout with no login counts as released to the seller.
- `PayoutClaims` (the running claims) assumes one process per state file: each season has its own escrow and market files, and its admin panel runs in the same process. An admin panel hosted on its own against the same files is not supported.
- Test hook (replaced in round 8 by `CommitForTests`): `EscrowContractsPlugIn.CommitOutcomeForTests` replaced a give's commit outcome, to simulate an answer lost after the commit.

## Facts checked 13 Dec 2026 (bound items, review round 6)

Fixes on `feat/bound-lifecycle-hardening` after the re-review of round 5; 7 of the 8 new test cases failed with the fixes reverted (the 8th, an error right after a give, is held by the receipt that was already there).
- Race (MF-C): a claim used to give a seller payout first and take it out of the store after. A buyer's claim in between saw the payout as unclaimed and undid the sale, so a 1,000 Zen sale paid out 1,900. Now a claim marks each escrow owed delivery (`EscrowOwedDelivery.ClaimId`) and each market Zen payout (`MarketPendingZen.ClaimId`) with its claim id before giving (`EscrowEngine.BeginClaim`, `MarketEngine.BeginZenClaim`). `ResolveBoundSale` and `ResolveBoundPurchase` count a marked payout as claimed: the sale is frozen (`PayoutClaimed`) and the marked payout is left to its claim. The claim ends with `EndClaim`/`EndZenClaim`: a given payout leaves the store; one not given is unmarked, or goes to the frozen payouts when its sale was frozen meanwhile.
- Running claims are kept in memory (`PayoutClaims`). A mark of a claim not running any more (the server stopped between the mark and the give) is taken over by the next claim, except that the payout of a sale frozen meanwhile is frozen instead.
- Market Zen payouts are now paid with a receipt like escrow deliveries (`EscrowContractsPlugIn.GiveGoodsOnceAsync`, operation key `market:zen-payout:<payout id>`). An admin release keeps the payout id, so a payout paid before it was frozen is not paid again.
- Old data (SF-1): a contract stored with the round-4 `BoundAlert` text reads back with `BoundAlertCode` = `Legacy`, and the admin page shows the old text. `BoundAlert` is read only and not written when empty.
- An escrow item recorded before the held storage (no storage id, made from its record at the give) counts as held while its delivery waits, and is checked bound by its serial.
- Admin actions return `BoundAdminResult` (Done, NotFound, AlreadyDone, WouldGetBoth, NoRecipient), and each refusal has its own EN/VI toast. The "nobody gets both" check compares against the login the other half actually went to (`PayoutReleasedTo`, `BoundGoodsReturnedTo`). Market stuck reasons (BoundNoHolder, BoundNoRefundFound, ReturnedBound, ReturnedByAdmin and others) show as EN/VI text.

## Facts checked 13 Dec 2026 (bound items, review round 5)

Fixes on `feat/bound-lifecycle-hardening` after the re-review of round 4; each has a test, and all 8 new test cases failed with the fixes reverted (negative control).
- (Replaced in round 8 by "always freeze + admin", see "review round 8" above.) Rule for a paid sale whose held item is found bound at the buyer's claim: it is undone automatically ONLY when the market or escrow can undo it whole: every held item still in escrow storage and the seller's whole payout still unclaimed, taken back in the same store change. In every other case nothing is refunded: the sale is frozen (items stay held, the seller's unclaimed payout is frozen with them) and an alert goes to the admin page with the buyer, the seller, the amount and a reason code. No path creates Zen, jewels or coins.
- Market (`MarketEngine.ResolveBoundPurchase`): auto-undone only for a Zen price whose `zen:<listing>` payout is still pending (buyer gets pending Zen `refund:<listing>`, the item goes back to the holder). A coin price (paid to the seller at the buy), a claimed Zen payout or no payment found go to `MarketStoreData.BoundAlerts` (`MarketBoundAlert`, codes `CoinPrice`, `PayoutClaimed`, `NoPaymentFound`, `NoHolder`). The market no longer grants coins back (`market-refund:` is gone), so SF-A (a granter returning false for a reference granted before) no longer applies to bound paths.
- Escrow (`EscrowEngine.ResolveBoundSale`): auto-undone only for a Zen or jewel price, every contract item still in its storage (`HeldItems.ReadHeldAsync`, storage only), the goods delivery whole (Zen and jewels as escrowed), and the seller's whole Zen/jewel payout delivery still owed. Otherwise the goods delivery (only the items still held) and the payout go to `EscrowStoreData.FrozenBoundDeliveries` and the contract gets `BoundAlertCode`: `CoinPrice`, `OffPlatformPrice`, `PartlyDelivered`, `PayoutClaimed`, or `BoundDuringClaim` (bound between the check and the give).
- Why MF-A happened: an escrow owed delivery keeps all its items until it is done (`RestoreOwedDelivery` doesn't replace a delivery still in the store), so after a partial claim it still lists items given already; the old check read their serials. Items given (gone from storage) no longer count.
- Admin pages (Market, Escrow Contracts): the alert text is rendered from the code with `L(en, vi)`; actions "Return to original account", "Release payout to seller" and "Mark settled". The seller never gets both: returning goods to the seller is refused after the payout was released to the seller, and the other way round. Each action is written with `ActivityLogPlugIn.RecordExternal` with the admin's login name (also the set-aside "Return to original account").
- Market claim: a held item found gone is logged at error level when no earlier give was recorded (`MarketPendingDelivery.GiveAttemptedAtUtc`, set before each give), at warning level otherwise.

## Facts checked 13 Dec 2026 (bound items, review round 4)

Fixes on `feat/bound-lifecycle-hardening` after the round-3 re-review; each has a test with a negative control.
- Website market buy (`WebsiteMarketController.BuyLockedAsync`): checks `HeldItems.IsBoundNowAsync(context, storageId, serial)` right after the listing is claimed and before any debit. A bound item: the listing is put back and cancelled as admin, the item goes to the seller's deliveries, nobody is debited, the result is `ItemBound`. Before, the website sold it.
- Market and escrow snapshots now carry the item serial; the bound check reads the registry by serial first, then the held storage. (Round 5: the paid-sale check at the claim reads the held storage only.)
- (Replaced in round 5, see "review round 5" above: a paid sale found bound is no longer always refunded.)
- Off-platform money (Direct VND seller confirm and webhook, host VND payment, admin dispute award) is refused before anything moves when an item is bound (`EscrowEngine.RefuseBoundCompletionLocked`): the contract is frozen, the alert code `CompletionRefused` is set (round 5: a code, not text), a host VND payout becomes `RefundOwed`. The webhook answers 409 `ItemBound`. Trade Credit accept and the atomic accept refuse with `ItemBound` too.
- A bound held item with no holder recorded (or no payment found) no longer blocks a claim: market deliveries go to `StuckBoundDeliveries`, escrow items to `StuckBoundItems`; the rest is given. The admin Market and Escrow Contracts pages list them with "Return to original account", which finds the login by `HeldByAccountId`. A held item found gone counts as given in the market claim too.
- In the escrow accept the bound check now comes after the frozen, party and target-buyer checks.
- Gremory Case: the binding-time marker of a reward is closed on claim and when the reward is removed (cap, expiry).
- Escrow jewel keys are found in the Jewel Bank configuration by item group/number (Bless 14:13, Soul 14:14, Chaos 12:15, Creation 14:22, Life 14:16); a renamed bank key keeps escrow working.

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
- The website's Vietnamese credit line is "Vận hành bởi HNMO, phát triển bởi HenryN" (`client/web/src/websiteThemeEntry.ts`); the admin panel footer (`PoweredByHnmoDevelopedBy`) now uses the same words.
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
- **Round 6 (SF1 to SF3, nits a to d), replacing the round-5 rules where they differ:**
  - A way back counts only when the database came back (SF1): `PostRollbackRestoreAsync` needs `"dbRestored": true` in the answer of `/api/control/restore` (it answers 200 with `dbRestored: false` for a backup without `database.sql`). Otherwise the try counts and fails, the marker stays (files back, save not) and the game server stays held.
  - No update starts without a backup that holds the database (SF1): `/api/control/backup` now answers `databaseDump` (whether `database.sql` went into the zip). `HnmoUpdater.BackupAsync` throws when the answer has no `backup.fileName` or `databaseDump` isn't `true` (the database port didn't answer, or `pg_dump` failed or is missing). That is before the plan, the manifest or any file is written and before HNMO stops: the update state is `failed`, the host sees "The update didn't start: … Nothing was changed.", and update.log gets the same line.
  - Only the save game from before settles an update waiting for it (SF2): `UpdateApplier.SaveRestored(root, fileName, fromOtherFolder)` (called by the restore endpoint when `dbRestored`) takes the plan's `BackupZip`, or a backup of this folder (not `FromOtherFolder`, looked at before the restore) whose name time (`hnmo-backup-yyyyMMdd-HHmmss.zip`, Sydney; an ambiguous hour is read as the later instant, a skipped one isn't taken) is before the marker's `StartedUtcTicks`. A newer, foreign or other-named backup is restored as asked but the game server keeps waiting (logged). The `RestoreNeeded` message names the zip; it is in `last.json`, so the control page shows it.
  - The restore itself marks the save as back (nit a): under an installer `SaveRestored` writes `SaveBack` and leaves the settling to the installer; without one it settles. `GameLauncher.StartGameAsync` refuses while the save is pending, an installer's Start too (no bypass any more), so a host Start during the installer's health wait can't run the old game server on the newer database.
  - Stuck installer (SF3, nit c): `.in-use.since` is now the installer's last progress. It is written when the lock is taken, at each logged step, and in every wait loop (ports free, web and HNMO waits, tray wait; the 3-minute process wait marks before it). A start counts the lock as stuck after 30 minutes with no progress (was 30 minutes plus the start timeout since the lock was taken, shorter than a legitimate run, whose waits add up to about 49 minutes). A progress time more than 2 minutes in the future counts as stuck too.
  - The heartbeat file holds the marker's `StartedUtcTicks` and counts only when equal (nit b); no clock is compared.
  - A start that ends under a running version (S1, nit d) writes its message to update.log too (a tray start has no console). It names HNMO's programs (name and process id), or says that another program holds HNMO's web port (with its name when `PortOwner` can tell) when no program of the folder runs. A second start while the old version runs with its game server held says that it waits for the named backup, not that HNMO "doesn't answer".
  - Tests: `SignedUpdateTests` (`AWayBackWhoseRestoreBringsNoDatabaseIsNoWayBackAsync`, `AnUpdateWhoseBackupHoldsNoDatabaseChangesNothingAsync`, `OnlyTheSaveGameFromBeforeSettlesAnUpdateWaitingForIt`, `AnInstallerThatMovesIsNeverStuckAndATimeFromTheFutureProvesNothing`, `AStartThatEndsUnderARunningVersionSaysWhatRunsInTheLogToo`, `TheGameServerOfAVersionWaitingForItsSaveGameIsNamedWithTheBackup`, `NoStartRunsTheGameServerBeforeTheSaveGameIsBackAnInstallersEitherAsync`, and the round-5 tests changed for SF2 and nit b). The stand-in HNMO answers a restore with `dbRestored: true`. `BackupRestoreEndpointTests` (#582): a backup without its dump is now no way back for the updater.
- **The way back from 1.0.6 to 1.0.5 (accepted limit):** an update to 1.0.6 is installed by the 1.0.5 installer (the copy of the launcher that started it), so a way back from an unconfirmed 1.0.6 follows the 1.0.5 rules: it puts the 1.0.5 files back and starts 1.0.5 fully, game server included, on the 1.0.6 database, and restores the save from before the update only after that, up to a few minutes later. The round-5 and round-6 rules (game server held until the save is back) apply from the 1.0.6 installer on, i.e. to updates from 1.0.6. Release-notes line for 1.0.6: "If an update to 1.0.6 has to go back, 1.0.5 runs for up to a few minutes on the 1.0.6 database before the save game from before the update is restored."
- **Rule: 1.0.6 database migrations stay additive** (new tables, new columns with defaults, new indexes; no drop, rename or type change, no change to what existing rows mean), so that 1.0.5 can run on a 1.0.6 database during that window without failing or damaging data.
- **State at the end of round 6 (13 Dec 2026, for the next agent):**
  - Done and pushed on `feat/i7-per-os-downloads` (draft PR #543): round 6 (`1f3bcc1bb`) on top of the merge of main with #575 and #582 (`c84392624`). The re-review of round 5 found no must-fix; round 6 is SF1 to SF3 plus nits a, b, c and d.
  - Checked locally on Windows: launcher tests passed in Release and Debug (296 passed, 3 skipped). The skipped three are #575's database start tests, which need `HNMO_TEST_POSTGRES_BIN`. `test-release-scripts.sh` passed 165 of 165. Every round-6 negative control failed its test. End-to-end A (1.0.6 portable to 1.0.7 win-x64, TEST key, everything killed in the health wait) passed with the save and database note restored.
  - Not done:
    - The CI result for the round-6 head: it was still running when the round ended, and no CI was rerun.
    - An end-to-end host restore of a newer backup (unit-tested only).
    - A real 1.0.5 to 1.0.6 way back.
    - The three database start tests with `HNMO_TEST_POSTGRES_BIN` set.
    - The macOS and linux-arm64 per-OS packages started by hand (CI starts them).
  - Still open for the owner: the PR stays a draft and VERSION stays 1.0.5. Before 1.0.6: add the release-notes line above, keep migrations additive, and set the repository variable `HNMO_REQUIRE_PER_OS` to `1` from 1.0.7. Merging and any signed release need the owner's go.
  - Next steps if review asks for more: the code is in `client/web/bridge/Updater.cs` (`UpdateApplier`, `HnmoUpdater`), `Program.cs` (the pending switch), `GameLauncher.cs` (the game-server hold), `ControlEndpoints.cs` (backup and restore). The tests are in `client/web/launcher-tests/SignedUpdateTests.cs`.
- **Windows on ARM64 (SF2):** the `win-x64` package fits (x64 emulation); `CurrentHostTarget` names `win-x64` on every Windows. On Linux and macOS no emulation is assumed.
- **Clean-up (SF5):** a confirmed update keeps one rollback set, its own `save/updates/<version>/backup`, and takes away the `backup` folders of the other updates. Since 1.0.9 the running version also takes away the downloaded files and the installer (`save/updates/runner`) once no update is unsettled, and that rollback set 7 days after the update, while it answers (`bridge/UpdateLeftovers.cs`; it logs the size in `save/logs/update.log`). A version newer than the installed one keeps its files. The installer's runtime copy (`save/updates/runner/dotnet`) goes only while no installer holds its lock and no update is in flight: at the next start, or, in the version an installer started, once that installer has ended (M1: deleting it under a running way back made the installer crash before it restored the save). The installer's environment has no `DOTNET_ROOT`, `DOTNET_ROOT_X64`, `DOTNET_ROOT_ARM64` or `DOTNET_ROOT_X86`.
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
- Four programs (with Classic): a program started as the fourth has smaller pools (Season 6.3: 51,
  the others: 55; all four 216). 1.0.9 (i420): switching a season off restarts none. Switching one on restarts only as
  many as it takes until all fit into the limit minus 3 reserved minus 50 free (`ProgramsBudgetFor`: 247 at 300, 164 at
  200, 123 at 150, 81 at 100). At 300 one program may keep its large pools (75 + 3 x 55 = 240), so two of three restart,
  Season 6.3 last. With a limit of 350 none would (291 of 297). `SeasonSwitchRestarts.Get` decides it for the launcher and
  for the questions in the host windows and on the Seasons page. Pool sizes a host sets are not counted.
- With a Shared Host (each season in a program and a database of its own), counted from the constants at the limit of 300:
  - The Shared Host is a program of its own with small pools of its own, always the same: 10 + 5 + 3 x 2 + 6 = 27. It
    never restarts because of a season switch. Season 6.3 is a season like the others: 80, or 55 with small pools.
  - Budget for all pools together: 247 (300 minus 3 reserved minus 50 free). Two seasons: up to 187. Three: 242, one of
    them with small pools, nothing restarts. Four: 247, all with small pools, so the fourth restarts the large ones.
  - When seasons start together, the small pools go to the Arena first, then Classic, then Season 9, and Season 6.3
    last, whatever the order in which they start (`SeasonSwitchRestarts.PlanStarts`).
  - Outside the pools, out of the 50 kept free: one connection per running season as its mark for the others (4) and up
    to 2 for settling open coin changes. The peak of the programs is therefore up to 253. The connections of a backup
    count apart from that and also come out of the 50.
  - Below 300 everything is smaller in proportion. At PostgreSQL's default of 100 four seasons need up to 89 of the 97
    connections, so only 8 stay free instead of 16.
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
- Deploy files (since the 13 Dec owner decision): every compose file that runs PostgreSQL starts it with
  `command: ["postgres", "-c", "max_connections=300"]` (`server/deploy/all-in-one/docker-compose.yml`,
  `server/deploy/all-in-one-traefik/docker-compose.yml` and its standalone `docker-compose.prod.yml`,
  `server/deploy/distributed/docker-compose.yml` uses 500, below) and passes `HNMO_DB_MAX_CONNECTIONS: "300"` to every
  HNMO container (all-in-one: `hnmo-startup`). The Helm chart has
  `database.maxConnections: 300` (`values.yaml`): the bundled postgres:17 gets `args: ["-c", "max_connections=300"]`
  (`templates/infrastructure.yaml`) and `hnmo.commonEnv` (`templates/_helpers.tpl`) gives every HNMO container
  `HNMO_DB_MAX_CONNECTIONS`; `0` leaves both out. Checked only by a YAML parse of the compose files and `values.yaml`
  (no docker or helm on the dev PC). The `tests/reconnect-real/stack.sh` web test already starts it with 300.
- Distributed compose (owner, 13 Dec 2026): its PostgreSQL starts with `max_connections=500` and its five HNMO
  containers (central server, admin panel, Discord, both game servers) get `HNMO_DB_MAX_CONNECTIONS: "500"`. From 300 on,
  `ScaledPoolSize` keeps the shipped sizes (it never grows them), so each program uses at most 80 (30 + 20 + 3 x 5 + 10,
  plus 5 where the admin users live in another database): 5 x 80 = 400 < 497 (500 minus 3 reserved). Each further game
  server adds up to 80. Written in the compose file's comment and `deployment/startup-parameters.md`.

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

## Facts checked 13 Dec 2026 (admin panel keys in the save folder; restoring another folder's backup)

**Data protection key ring (release 1.0.6):**
- The admin panel's ASP.NET data protection key ring (application name `HNMO.AdminPanel`) protects the sign-in cookies,
  admin authenticator secrets (`AdminUserSecretProtector`), trusted browsers, the website e-mail password
  (`WebsiteMailSettingsStore`), e-mail challenges, the payment test keys (`WebsiteStripeTestSettings`). Before 1.0.6 it
  was `<working folder>/data-protection-keys`; the launcher starts all three programs (Season 6.3, Season 9, Arena) with
  the working folder `server/`, so the packaged folder kept it in `server/data-protection-keys`, outside `save/`.
- Now, without `AdminPanel:Auth:DataProtectionKeyPath`, it is `save/keys/data-protection`
  (`DataProtectionKeyFolder.PathIn`, the save folder of `HnmoSaveFolder.Default`). At every start
  (`AdminPanelAuthExtensions.ResolveDataProtectionKeyDirectory` -> `DataProtectionKeyFolder.Migrate`) each `*.xml` of
  `<working folder>/data-protection-keys` and `<program folder>/data-protection-keys` missing in the new folder is
  copied to `<name>.copying.tmp` (written with a FileStream and `Flush(true)`), its SHA-256 compared with the
  original, then renamed into place. A same-name file with other bytes is kept (logged) when it is whole XML; one that
  is empty or not whole XML (cut short by a power loss) is replaced from the old folder ("Replaced the damaged key
  file"). Leftover `*.copying.tmp` files are deleted first. The old folder is never changed (an older version after a
  rollback still uses it; a key it makes there is copied at the next start). The copy runs under the lock
  `save/keys/data-protection-copy.lock` (30 s wait). If a key can't be copied, that run uses the old folder only when
  `save/keys/data-protection` has no `*.xml` at all; otherwise it uses the save folder and logs each old key still
  missing there ("the old key ... is missing there"), and the next start tries again. The lines are logged as "Admin
  panel key ring: ...".
- A manual downgrade to 1.0.5 (not the updater's rollback) reads `server/data-protection-keys` only: values protected
  by a key that 1.0.6 made later in `save/keys/data-protection` (new keys every 90 days, or the first key of a new
  folder) can't be read there. This goes in the 1.0.6 release notes (PR #582 body; the repo has no release-notes file).
- A configured `AdminPanel:Auth:DataProtectionKeyPath` is used as before (relative to the working folder), nothing
  copied. Both Dockerfiles (`Startup`, `Dapr/AdminPanel.Host`) set `ENV AdminPanel__Auth__DataProtectionKeyPath=
  /app/data-protection-keys`, and the compose files and the Helm admin panel set it too: in containers the key ring
  stays on the mounted volume. In Docker the save folder resolves to `/app/save`, which no compose file persists.
  `all-in-one-traefik/docker-compose.prod.yml` had no keys volume at all (keys lost on every re-create); it now mounts
  `adminpanel-keys`.
- Backups: `IsLeftOutOfBackup` never left `keys/` out, so `save/keys/data-protection/key-*.xml` is in every backup; its
  `.lock` and `.tmp` files are not. A restore writes it back while the programs are stopped (the restore endpoint stops
  the game first), so the next start reads it. A value protected in one folder, backed up and restored into a new
  folder unprotects there; the new folder without the restore throws `CryptographicException`
  (`DataProtectionKeyRestoreTests`). The control page's backup card says backups hold secrets and must be kept private
  (EN/VI; de/zh carry the English text).

**Restoring a backup from another HNMO folder (install id):**
- `save/install-id` (`FolderIdentity`) was always in backups and a restore always wrote it back: restoring another
  folder's backup silently took that folder's install id.
- Now `ControlOperations.InspectBackupOrigin` reads `save/install-id` from the zip: "from another folder" = the backup
  has a valid id (16-64 hex) and this folder has another one or none yet. A backup without an id, or with this folder's
  id, asks nothing. `RestoreBackupZip(save, file, InstallIdChoice)` throws `InstallIdChoiceRequiredException` for a
  backup from another folder without a choice, before writing anything; `KeepThisFolder` skips `save/install-id`,
  `TakeBackup` writes it. The updater's rollback restores a backup of the same folder, so it needs no choice.
- API: `GET /api/control/backup-origin?file=` (host secret) gives `fromOtherFolder`; `POST /api/control/restore` takes
  `installId: "takeBackup" | "keepThisFolder"`, answers 409 `installIdChoiceRequired` without it for another folder's
  backup (checked before the game is stopped), 400 for any other value.
- Every restore appends one line to `save/logs/restore.log` (Sydney time, file, which case / which choice); `logs/` is
  not backed up.
- The control page opens a native modal `<dialog>` for such a backup: two radio options, none pre-selected, Restore
  disabled until one is picked, Cancel focused first. A backup of this folder keeps the old confirm box.
- The install-id choice also decides `save/developer-hub.json` (the hub state for this server: report times, the last
  licence request with the host's name and contact, withdrawn licences, the error-report key, the hub's folder-limit
  switch, the hub-unreachable dates). `ControlOperations.IdentityFileNames` = `install-id`, `developer-hub.json`:
  `KeepThisFolder` skips both, `TakeBackup` writes both. Whether an archive entry is an identity file is decided from
  its resolved destination in the save folder (without case on Windows), and `OriginOf` finds the install id the same
  way, so `SAVE/install-id`, `save/Install-Id` (Windows) or `save/./install-id` can't skip the question or slip past
  "keep". Both files are held back and written last, each whole (temporary file, `Flush(true)`, rename): the hub state,
  then the install id; a restore that fails half-way leaves this folder's own pair. An empty or invalid install id in a
  backup is never written, and a backup without a valid install id brings no `developer-hub.json` either.
- The updater's rollback restores its own pre-update backup with `installId: "takeBackup"`
  (`UpdateApplier.PostRollbackRestoreAsync`), so a folder whose install id went missing during the update is still
  rolled back. A restore that needs the choice only after the game was stopped answers 409 `installIdChoiceRequired`
  (`ControlEndpoints.RestoreFailure`); an unknown `installId` value answers 400 `installIdChoiceInvalid`. Other save files were checked (`host-settings.json`,
  `hnmo-state.json`, `setup-complete.json`, `license.hnmo`, the website/game data files, `keys/`): they are data or
  settings, not the server's identity, and come over either way. The restore log line says "install id and hub state".
- Folder code (owner, 13 Dec 2026): from 1.0.6 it is the first 16 hex digits of SHA-256 of the install id alone
  (`FolderIdentity.CodeOf(installId)`); up to 1.0.5 it was SHA-256 of `installId|folder path`
  (`FolderIdentity.LegacyCodeOf`). So "move the server here" is the same server for the hub and the licence's folder
  limit at any path. The launcher computes no folder code (only the server programs do, in `Program.StartFolderSeat`).
- Two folders with the same install id (a copy, or a moved server whose old folder still runs) now have one code: on
  one computer they share one seat file, and the hub sees one folder. Accepted by the owner.
- Upgrade from 1.0.4/1.0.5 without using a second folder slot: the server sends `folder` (new code) and `legacyFolder`
  (old code) in the setup and weekly reports (`DeveloperHub.LegacyFolderCode`). The hub (hnmobug PR #44, draft) drops
  the computer's `legacyFolder` entry when it notes the new code, and carries on the weekly and bug report gaps from the
  old last-sent key. Without it the upgraded folder would count twice on the hub for up to 14 days (`ACTIVE_DAYS`); old
  servers send only `folder` and are noted as before. Locally `FolderSeats` (given the legacy code) takes over the
  still-live seat file `<machine>.<old code>.seat` the 1.0.5 run left (keeps its `since`, deletes it) and doesn't count
  it as another folder; before, the upgraded folder would wait up to 2 minutes behind its own old seat when one folder
  is allowed.

**Follow-ups:**
- Remove the old copy (`server/data-protection-keys`) in a release after 1.0.7, once rollback past 1.0.6 is no longer
  supported. Until then it is kept on purpose.
- Stop sending `legacyFolder` once no 1.0.5 folder reports any more (the hub's take-over can stay).

## Facts checked 13 Dec 2026 (host update flow, review round 2: signature kinds, order, what is left)

- **Cross-kind signature (fixed).** The release key signs the update manifest and the integrity list with no prefix. Up
  to 1.0.5, `IntegrityVerifier` read a missing `files` as an empty list and answered Ok. So a signed file-less JSON
  (the first draft signed latest.json that way, as kind `manifest`) saved as `server/HNMO.integrity.json`/`.sig` would
  make any changed folder report integrity OK and lift the integrity-based player cap. This also works against shipped
  1.0.4/1.0.5, so **never publish an unprefixed signature over a file-less JSON**.
- **The fix, in three places.**
  - latest.json is now signed as hub kind `latest` over `HNMO-LATEST-V1` + a newline + its bytes (`LATEST_SIGN_DOMAIN` in
    `package-signing.py`, `LatestReleaseFile.SignDomain`). The stored file stays plain JSON.
  - The hub refuses `manifest`/`integrity` without a non-empty `files` (hub draft PR #45 on hnmobug, not deployed yet).
  - `IntegrityVerifier` returns ManifestInvalid for a list with no files, or with an entry lacking path or sha256.
- **The order at the quiet time.**
  - From 30 minutes before the quiet time (phase `preparing`), the launcher asks the update check and downloads the files
    (`HnmoUpdater.PrefetchAsync`, download only, no backup or plan). Nothing is said in the game.
  - Once the files are downloaded and checked (phase `ready`), the players always get a full 10-minute countdown (10/5/1).
  - Then the players are saved, and `Start` backs up and installs; the files are already staged.
- **Other changes from the review.**
  - A refusal is final: 403/404 from the update check, or an offer that fails its checks.
  - "No offer" or a not-newer signed offer is `not-yet`: latest.json is read again, and the update is planned, 12 hours later.
  - While the updater is downloading or installing, nothing times out. An update the host started is watched: it is not
    counted as a try and gets no countdown.
  - A `done` that falls back to the old version is a failed try. This covers the updater's rollback and #543's
    "never confirmed" rollback.
  - A signature that doesn't match its file is read again after 15 minutes, up to 4 times in a row.
  - A signed older latest.json (`publish-latest-file.sh --withdraw`) drops a plan that is not yet counting down.
  - `HNMO_LATEST_URL`: a Release build takes only `off`/`none`; any other address works in a Debug build only.
  - update.log lines are stamped in the host's timezone, with its offset.
  - `HostSettings.ResolveTimeZone` converts IANA and Windows ids. The launcher runs without ICU, so on Windows it falls
    back to a list of common zones (`CommonIanaToWindows`) instead of Sydney.
  - The 10/5-minute player text says "will be saved" (EN/VI/pt).
- **Not done in round 2 (for the next agent):**
  1. The banner is not yet authorised: `HostUpdateBanner.razor` should render only inside an AuthorizeView for
     `AdminPolicies.Administrator`, and `RetryAsync` (and the popup-shown POST) should check the user first. Its bUnit
     tests need `AddAuthorization()`.
  2. `docs/release/latest-file-workflow.patch` is not reworked yet. It still needs to:
     - apply on both main and #543's workflow (`origin/feat/i7-per-os-downloads`), or ship as two named variants;
     - run only when the hub step really moved to this version (not rc 10);
     - follow the new upload order, which the script already does (json first, then the signature).
  3. `client/web/tests/host-update-e2e.py` still expects the old order (countdown, then the update check at the quiet
     time). It was not run in round 2 and will fail as written. Rework it with `HNMO_TEST_HOST_UPDATE_UPDATER` (a Debug
     stub of the updater: POST /prepare and /install, where 200 = ok, 403 = refused, 204 = not yet), and check that
     prepare comes before notice 10.
  4. The full server solution and the hub's deploy were not run in round 2. Before the release job can sign latest.json,
     hub PR #45 must be deployed.

## Facts checked 13 Dec 2026 (host update flow: latest file, quiet time, countdown)

- The flow lives in the launcher: `client/web/bridge/HostUpdatePlanner.cs` (pure decisions, time given),
  `HostUpdateService.cs` (state, actions), `HostUpdateWiring.cs` (settings, endpoints, Debug test switches),
  `LatestReleaseFile.cs` (the static latest file). It only decides WHEN; the install is the existing updater
  (`HnmoUpdater.StatusAsync(true)` = hub update-check with the licence, then `Start`, which backs up and applies).
- State: `save/updates/host-update.json` (Format 1). `save/updates/` is left out of save backups
  (`ControlOperations.IsLeftOutOfBackup`), so a rollback's restore keeps the schedule. Tray balloon memory:
  `save/updates/tray-notified.txt`. Each step: `save/logs/update.log` ("Host update: ..."), the launcher log, and the
  S6.3 admin panel's activity log (Administration, account "host") through `POST /api/host-setup/update-notice`.
- Latest file: `https://download.hnmo.au/latest.json` + `latest.json.sig` (R2 root), read every 7 days after a good
  read, 12 hours after a failed one (offline, 404, bad JSON, bad signature: quiet, `lastCheckProblem` only).
  Format: `{"schemaVersion":1,"artifactType":"hnmo-latest","channel":"official","version","releaseDate","notes":{"en","vi"}}`,
  signature = the manifest.json.sig format over the exact bytes, checked with `UpdateTrust.Embedded`. `HNMO_LATEST_URL`
  overrides ("off" = no check); `HNMO_DEVELOPER_HUB=off` also turns it off. An older or same version never resets the
  schedule (an old cached copy can't move it back).
- Schedule: first quiet time after detection + 1 hour (so a host is warned before), capped at detection + 3 days.
  Quiet time = `HostSettings.HostUpdateQuietTime` (default "04:00", HH:mm 24 h, validated) in `HostSettings.TimeZoneId`;
  DST gap -> first minute after the gap, repeated hour -> the first one (`HostSettings.ConvertToUtc`). A quiet time
  missed by more than 2 hours (machine off) moves to the next one; past the 3 days it installs at the next start after a
  10-minute countdown. Changing the quiet time or timezone re-plans a schedule not yet counting down.
- Countdown: notices at 10, 5, 1 minutes (a late start says the real minutes left first), players saved at 1 and again
  at 0; then the install. Up to 3 tries (a restart on the old version or `last.json` failed/rolled-back counts);
  then phase `failed`. A hub refusal (403/404, no offer, invalid offer) = phase `refused`: shown, never tried again by
  itself; the host's Try again (`POST /api/control/host-update/retry`) re-plans at the next quiet time.
- Endpoints (host token): `GET /api/control/host-update`, `POST /api/control/host-update/popup-shown {version}`,
  `POST /api/control/host-update/retry`. The admin panel's `HostUpdateBanner` (MainLayout) calls them with
  `HNMO_HOST_SETUP_TOKEN`; the launcher port comes from `HNMO_LAUNCHER_WEB_PORT`. The popup is noted at the launcher,
  so it shows once for every admin and browser.
- In-game text: PlayerMessage `HostUpdateRestartInMinutes` / `HostUpdateRestartNow` (EN + vi), golden + blue message;
  `IGameServer.SendHostUpdateNoticeAsync` / `SaveAllPlayersAsync` are default interface methods (0) implemented in
  `GameServer`.
- Debug-only test switches (ignored by Release launchers): `HNMO_TEST_LATEST_KEY_FILE` (extra trusted PEM),
  `HNMO_TEST_HOST_UPDATE_CLOCK` (ISO start instant), `HNMO_TEST_HOST_UPDATE_SPEED`, `HNMO_TEST_HOST_UPDATE_STEP_SECONDS`.
  E2E: `py -3 client/web/tests/host-update-e2e.py` (ports 18411 stub storage, 18412 stub hub, 18480 launcher, 18495 demo
  admin with HNMO_PORT_OFFSET=4300; about 3 minutes).
- The launcher (bridge) is built with `InvariantGlobalization` (no ICU): on Windows it can't find IANA ids, so a
  `TimeZoneId` like "Australia/Sydney" in hnmo-settings.json falls back to the Sydney default there; the admin panel's
  timezone list stores Windows ids on Windows ("AUS Eastern Standard Time"), which it finds. The view and logs name the
  zone with `HostUpdatePlanner.ZoneName`: IANA where known, else the system's display name
  ("(UTC+10:00) Canberra, Melbourne, Sydney").
- Release tooling: `client/web/tools/write-latest-file.py` (local key or `--remote-signer`, hub kind "manifest", which
  only checks version == tag and channel == official) and `client/web/tools/hnmo/publish-latest-file.sh` (needs
  `releases/<v>/manifest.json` on R2, refuses to move back: exit 10, sig first then file, max-age=300). Notes:
  `docs/release/latest-notes.json` (its "version" must match, "TODO" is refused). Workflow step not applied:
  `docs/release/latest-file-workflow.patch` (`git apply --check` passes on main cb16d8320).

## Facts checked 5–8 Dec 2026 (CI flakes, Master Tree, S9 scenes/skills, Admin/VIP/Launcher, PRs #510–#515 & #519)

**Web E2E & Desktop C++ test notes:**
- One browser context left unclosed inside a Playwright worker keeps WebGL rendering active for the remainder of the worker (2–6 fps). Always close spawned `browser.newContext()` contexts.
- Software SwiftShader WebGL in `src/ui/rml.ts` stalled on 2D `toBlob`/`toDataURL` GPU readbacks; `{ willReadFrequently: true }` (`canvasContext2d`) cuts main-thread stalls (~90% -> idle, longest frame ~467 ms).
- `/move <map>` on the same map is a teleport (`OnlineWorld.mapChanged` resets walk goals and clears scoped characters). Use `moveAndLand(page, map)` to await the packet before interacting with NPCs, and `walkIntoView(stander, walker)` before 2-player checks (since gate 17 landing `133..150 x 118..134` exceeds `InfoRange = 12` on ~9.5% of random spawns; Lorencia `(135,121)`, `(140,128)`, `(136,133)` are NOMOVE safe cells).
- `online.walkTo(cell)` returns `false` when the hero already stands on `cell`. `page.screenshot()` hangs during `/portal/login-ticket` reloads if the route answers before the screenshot finishes.
- Automatic error report daily caps (`AutomaticDailyLimitPerAccount = 20`) persist in `save/hnmo-state.json` under `sections.bugReports.AutoAccountCounts` / `AutoServerCount`.
- macOS C++ builds require `<cstdlib>` `strtol` instead of MSVC-only `sscanf_s` (`MasterLevel.cpp`) and `'\r'` escapes rather than raw `0x0D` bytes. Client unit tests use **doctest** (`mu_add_test`), not Catch2; `.NET` runtime archive downloads validate `<url>.sha512`.

**Master Tree Rank 6–9 skills, cooldowns & server/client combat:**
- Skills `344/346, 495/497, 521/524, 425, 426/429, 430/433, 427/434, 432, 461/463, 565/567`: Web uses `skillCast` (with `PARTY_MEMBER_SKILLS` selecting targets before self fallback), Desktop C++ implements `MasterActiveSkills.h` + `MasterActiveSkillCast.cpp` (`ExecuteSkill`, `MOVEMENT_SKILL`, `ReceiveMagic`), and Server validates `SkillDelays` + `ManaUsageReduction` (`SkillManaCost.h` matches `MasterSkillInfo 357+604`).
- `skill_eng.bmd` layouts: S6 (`Data/Local`) uses `108`-byte records; S9 (`Data_S9/Local`) uses `112`-byte records (client loads `Data/Local`'s at startup). Delays: Cure/Bless `3000`, Iron Defense `60000`, Blood Howling `120000`, Satyros `0`, others `10000`; Energy floors: Earth Prison `127`, Satyros `280`, Party Healing/Bless `100`, Blind `201`. Earth Prison applies effect `0x39` `IsFrozen` (5 s, -1 s per hit); Poison Arrow applies `0x37` (10 s, 3% current HP every 3 s).
- Cooldown persistence (`CooldownSkillPlugInBase`, `Player.SkillLastUses`, Desktop `CooldownMemory()`) scopes to `IGameContext` / realm generation + `SelectedCharacter.Id`: survives same-realm relog/logout, resets on new realm connection (`i176`).
- `Summon` entities clear cleanly on logout (`Player.RemoveFromGameAsync` calls `_summon.RemoveAsync()`), `MoveByClientRequestAsync` rejects client moves while frozen/stunned/asleep, and `GM /item` drops expire via `GameConfiguration.ItemDropDuration` (20 s items / 15 s Zen).
- Per-realm Master Tree gating on S6 removes and refunds S9-only nodes `314/321/374/409`; Noria `[219,132]` -> `[172,111]` shift occurs only on dead respawn before 3 s timer (`RespawnAtAsync`) or blocked-spawn recovery (`Gates.cs:174`, `Terrain4.att`), not normal idle reconnects (`i145`).

**Desktop S9 assets, scenes, markers & HTTPS metadata:**
- S9 login is `World95`/`Object95` (`Angle Z -45, FOV 35`); S9 char select is `World94`/`Object94` (`EncTerrain94.obj` plain map cipher, 5 pedestal objects types `13–17` + marker types `60–61`, `Angle X -84.5, Angle Z -80`). Scene loader checks `Effect/` for `Object94` textures (`star01_R.jpg`).
- S9 `Data/s9/Item/*.bmd` maps to `Data_S9/Item/*` via `SeasonItemModelFiles` and clears on return to S6 (`SeasonSharedAssets::Reload`); 24 S9 glow items use `seasonNineGlowPlanes` in `RenderStyles.json` (`glowMeshes`/`solidMeshes`); 84 S9-only group `0–11` items use common group anchor/scale blocks (Ambition Armor `8,58` uses `scale 0.0027`, `anchor [0.5, 0.95]`).
- Desktop C++ extended `MAX_SKILLS` to `750` (keeping `MAX_BMD_SKILLS = 650`) with `HnmoSkills.h/.cpp` (`700–727`), `HnmoSkillCast`, `SkillIconAtlas`, and `SkillTooltipModel`; S6 master atlas icon cells for `463/524/567` map to `master-icon-s9-*` (`IsSeasonNineOnlyIconCell`).
- S9 `skill` / `effect` assets, Scaleform `DefineSubImage` atlases (`GensFrame_I3` 49 parts, `HelpWindow`, `Caution` `generic_confirm_dialog`, `canvasdp = 480 / 768 dp`), and map markers (Debenter `67` heat haze, Illusion Temple `78` / `AlphaTileGround03.Tga` transparency hole, Chaos Castle `6–12` clouds) are mapped in RmlUi/Web.
- Desktop HTTPS metadata fetch (`i173`, `GameLogic/SeasonNine/MetadataEndpoint.{h,cpp}`): defaults to `https` (`443`), allows plain loopback `http` only for `localhost`/`127.0.0.0/8`/`::1`, sets TLS `>=1.2`, zero redirects, `1 MiB` body cap, Schannel best-effort CRL check when `WebCaFile` is provided.
- VPS / Gateway IP exposure (`i157`): `hnmo-settings.json` adds `GameAddress` & `GameAddressRefreshSeconds` (`300` default); `ConfigurableIpResolver` uses `LookupTimeout = 15s` and `AdvertisedAddressPolicy` serves loopback/LAN echo to local/private clients and public IP externally. S9 `+100` / Arena `+200` shift connect, game, and chat ports.

**AdminPanel, Second Load (`i175`), Escrow, Security & Release Signer (`#510–#515`, `#519`):**
- Admin catalog uses `12` groups (`AdminNavCatalog.cs` — no Advanced group; EN/VI `AdminNavHints <= 30 chars`; `IAuthorizationService` permission filtering in `AdminNavAccess`; `ScopeOverrides`; `/host` folded into Dashboard `#host-overview`; `PageHelp` `<details class="page-help">`; `/website-appearance` serves `/images/portal-themes/*.webp`; `"Licence"` renamed `"Server plan"` / `"Gói máy chủ"` in UI with `/server-plan` route).
- `HostSettings.CurrentTimeZone()` / `ResolveTimeZone` (`i178`) unifies timezone formatting across Admin, Launcher, Offline Trade, Season Plan, CashShop history, and State Retention.
- Second-load protection (`i175`): `OfflinePlayerManager` preserves `ILoginServer` registration until `OfflinePlayer.InternalDisconnectAsync` saves; same-server and cross-server re-logins (`IEventPublisher.StopOfflineSessionAsync`) stop offline sessions cleanly while refusing double real-player logins.
- Escrow & Personal Store safety: Personal Store Zen sales and Escrow claims (`escrow:claim-goods:{deliveryId}` w/ attempt nonce + `AssetOperationCommitter`) execute atomically with PostgreSQL persistence; `Persistence/BasicModel/*.Generated.cs` `Equals` uses Entity `Id` (compare unsaved entities by reference).
- Remote release signing (`#519`, `HNMO_REMOTE_SIGNER=1`): verifies Ed25519 manifest/latest responses against embedded trust (`integrity-pub.pem`, key ID `2a5f31c533c2509e` + `IntegrityVerifier.LoadEmbeddedLicenceKeyPem` fallback for licences).
- `buildMetadata` (`client/web/tools/build-metadata.py` + `write-update-manifest.py`) records verified `commitSha` & `revisionState` in `version.json` / `manifest.json` (`format 2` signed manifest + `.sig` required strictly together by `Updater.cs`).

## Facts checked 16 Dec 2026 (`1.0.7 -> 1.0.8` multi-domain audits & Q1 / `#569 B1–B4` verification)

Comprehensive curated audit docs added into the repository so modules do not need full re-reads (sensitive exploit reproducers, raw binary cracking offsets, and private hub internals remain in the private engineering archive):
- **Summary & Master Index:** `docs/reference/108-audits-and-qa-summary.md` (consolidates `1.0.7` caveats `(a)–(e)`, `i261` S6.3 vs S9 source counts [`83` map entries / `620` mobs / `1,114` items], core reliability targets, desktop C++ `18` findings, Web/Bridge `19` multi-season findings, updater parity, 6-theme `parchment` contrast & data-point fixes, VIP per-season isolation & desktop `CHnmoVipWindow` stub, 1-page AutoPlay `55`-setting merge + `16` ON->OFF character defaults, Classic `0.97d` 4-surface parity, mobile 5-viewport touch QA + Capacitor `mobile/` shell).
- **Legacy S6.3 & S9 Client Architecture & Diff:** `docs/reference/s6-client-dissection-and-parity.md`, `docs/reference/s9-client-dissection-and-parity.md`, and `docs/reference/s6-s9-legacy-binary-and-data-diff.md` (S6 `main.exe` + extension DLL vs C++ client; S9 Scaleform GFx `96` `.ozg` / `981` `.ozd` / `44` `.OZP` + `1,555` RTTI classes updating stale `client-s6-s9-ui-parity.md`; 1:1 client pack SHA-256 verification).
- **Gameplay & Events QA Gaps:** `docs/reference/gameplay-events-qa-gaps.md` (identifies synthetic-packet E2E blind spots, S9 `SeasonNineEventsPlugIn` Acheron/Arca/CCS/Tormented Square win-flow gaps, missing `Medusa (561)` spawn in `SwampOfCalmness.cs`, skills `618–621` learn path, `npcWindows.ts` / `Event Inventory` stubs, `ChaosCastle`/`IllusionTemple` `MinimumPlayerCount = 2` solo trap, and isolated `TestActors` + Playwright playtest plan).
- **Infrastructure, `JS -> TS` & Slimming Plan:** `docs/plans/s6-s9-infra-and-slimming-plan.md` (`Discord` `HnmoSeasonInstance` isolation & locking, `Pathfinding` `PreCalculatedPathFinder` `start != end` & `Monster.WalkToAsync`, `PlugIns` lock/fault isolation, `Dapr`/`Tools` `.sln` split, `S1–S5` `-99.05 MB` / `-8,468` files server+web slimming while keeping `HNMO.Web` process isolated, `HPK2` Zstd-9 + CAS `-41.2%` data optimization, `12` JS + `6` HTML inline script -> TS roadmap).
- **P0 Desktop Startup CWD + `B1–B4` Clean-Unzip Split (`#569`):** `package-client.ps1` places `HNMO-game.exe` in `client/game/` and the data packs (`hnmo.pak` and, since `1.1.0`, `hnmo-*.pak`, see `docs/release/release-signing.md`) in `client/Data/`; `Winmain.cpp` `SetWorkingDirectoryToBasePath()` vs `ResolveWorkingDirectory()` requires `requirePak = true` shipped detection (`is_regular_file`), propagated `TryApplyWorkingDirectory` errors + explicit log dir fallback (`MuLogger.cpp`), unconditional `disk + PAK` merge in `ItemJsonStorage.cpp` & `RmlTheme.cpp`, and `m_layer1` (`Data_S9`) directory enumeration parity (`HnmoPak.cpp`).
- **Q1 S9 Combat Fixture Root Cause:** Seeded `test400Dk` (`hnmo_s9`) starts at `110 / 1110` HP (`ClassDarkKnight.cs:44` + `AccountInitializerBase.cs:241`) and has `>= 140` `DefenseRatePvm` vs Lorencia Lich `AttackRatePvm = 62` (`3%` MU hit floor in `AttackableExtensions.cs:819-823`) while receiving `0` XP at Lv 400 (`MaxLevelReached`) — fixed cleanly by warping `test400` to `Vulcanus`/`Tarkan`/`KanturuRelics` or testing combat on `test0`.
- **Q3 AntiCheat & Seeded Level Check:** `MuHelperConfiguration.MinLevel = 80` leaves `test6Dk` (Lv `61`) and `test7Dk` (Lv `71`) blocked (`test8Dk`/`test9Dk` pass); disconnecting a 5th concurrent session in `AntiCheatPlugIn` (`IpLimit`) at `LoginScreen -> Authenticated` could leave the account orphaned online until cleanup/kick.
- **Website One-Click `playNowButton` & `HEAD /website/settings`:** `accountPage.ts:429` hid `#playLogin` on cookie login leaving `sessionCreds = null` (blocking one-click Play + omitting desktop ticket `user`/`ticket`); live `main.ts` ping polled `HEAD /website/settings` returning `405` (replace with `GET /health`).

## Facts checked 17–18 Dec 2026 (`1.0.8` Owner Decisions `A1–A5`, Fail-Closed Auth & Post-Review Invariants)

- **Owner Scope Decisions `A1–A5` (`18 Dec 2026`):** `A1` AutoPlay server toggle + `/offlevel` stay enabled while all `16` player character defaults stay `OFF`; `A2` **macOS Player Launcher (`HNMO.app` / `HNMO-client-macos.zip`) moves into `1.0.8`** while Capacitor store APK/IPA signing defers to `1.0.9`; `A3` Developer Hub `featurePolicy` runtime enforcement (`Bots`, `UltimateAutoPlay`, `Vip`, `WorldEditor`, `AntiCheat`, `Classic`) keeps `<= 10` free-tier baseline when `enforceFeatureGates=false`, kills features cleanly across `GlobalDisable`/`DisabledFeatures`, and resets clock high-water marks against trusted Hub/issued timestamps on newer signed revisions without unsigned grace fallbacks; `A4` remove merged worktrees only at `dirty=0`, keep repo visibility unchanged until explicit Owner instruction; `A5` keep `HNMO_BUILD_NATIVE_SECURITY` toggleable (`0` -> `1`) across 3-OS packaging bring-up.
- **Fail-Closed Secondary Shared-Account `LoginAction`:** Secondary realms (`S9`, `Arena`, `Classic`) NEVER fall back to realm-local copies when the shared DB or mirror fails (`LoginResult.ConnectionError` `"server busy, try again later"` EN/VI for password & ticket login incl. GMs + AdminPanel outage surfacing), while `AccountMissing` returns `LoginResult.InvalidPassword` (`"account or password is incorrect"` / `"Sai tài khoản hoặc mật khẩu"` in Web + Desktop). Real-PG startup tests must also verify secondary `EnsureSharedSchemaMigratedAsync` lock ordering and detect empty-data pre-migrated S6 DBs (`InitializeDataAsync`).
- **Mobile LAN Cleartext `HTTP` Policy (`mobile/`):** Only private/LAN ranges (`10/8`, `172.16/12`, `192.168/16`, `100.64/10` Tailscale, `.local`) allow plain-HTTP with EN/VI notice; public `HTTP` fails both JS (`GuardedWS` separate prototype preventing `WebSocket`/`EventSource` bypasses, strict IPv4 octet regex `^(0|[1-9][0-9]{0,2})$`) and native gates (iOS `NSAllowsLocalNetworking=true`, `NSAllowsArbitraryLoads=false`, origin-gated `WKUIDelegate`; Android `usesCleartextTraffic="false"`, private-range allowlist, `ServiceWorkerClientCompat` `403`, `addDocumentStartJavaScript`).
- **Bot Load Switch (`IncludeBotsInLoadIndicators`):** Per-realm switch (`S6`, `S9`, `Arena`, `Classic`, default `false`) toggles bot inclusion in server load, Admin totals, and public `/status` `playersList`; bots never block real players or count toward website/hub/plan limits.
- **`U1–U6` + Classic `0.97d` Content/Shop Rules:** `U1` `/api/control/updates` passes `X-HNMO-Host-Token`; `U2` EN & VI only in UI (`de`/`zh` hidden, fallbacks retained); `U3` eliminate implicit `LocalizedString` serialization (`"||"` / `src=`); `U4` single host brand/logo across realms (no SVG/animated uploads, `nosniff`, strip bidi/zero-width chars) + tamper-checked credit (`"Powered by HNMO, developed by HenryN"` / `"Vận hành bởi HNMO, phát triển bởi HenryN"`) refusing startup if stripped; `U5` card-grid CashShop editor checking negative prices across all packages; `U6` EN/VI unreachable-launcher notice + full `12`-group / `108+`-route Admin parity. Classic `0.97d` hides `IntroducedIn == Unknown` across drops, Chaos Machine, quests/events, gift codes, starter kits, admin create, and CashShop (toggleable in `"Classic content"`), with CashShop OFF by default (`WCoin` buys per-realm VIP via `SharedCoinCoordinator` two-phase commit).
- **`#653` `Sdk.Razor` Scoped CSS, Restore/Stop Atomicity & Hygiene Map:** `Microsoft.NET.Sdk.Razor` packages (`AdminPanel`, `HNMO.Web.Map`, `ItemEditor`) serve scoped styles via `_content/<Package>/<Package>.bundle.scp.css` (not `*.styles.css`). `DatabaseRestoreCoordinator` snapshots save files alongside multi-DB restores under lifecycle/restore mutual exclusion (`409` on overlapping `HnmoUpdater` runs), while `stop-hnmo.sh` (`save/database`, `server-*.pid` ownership checks) and `hnmo-tray.ps1` wait cleanly without silent mid-save force-kill. `RepoHygieneGuardTests` + `repo-hygiene.test.mjs` scan tracked trees via `git ls-files -z` (`PinnedQaLogLocalPathFiles`). `docs/audit/` comprises `coverage.{md,json}`, `audit-method.md`, `findings/` (`363`), `references/` (`21`), `inventory/` (`4`), and `data/` (`158`).
