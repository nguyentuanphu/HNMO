# HNMO Classic 0.97d Realm Architecture & Parity Reference

- **Scope Audited:** Complete Classic (`0.75` / `0.95d` / `0.97d`) architectural blueprint spanning `origin/main` (`03c09cc71`) foundations (`GameVersion`, `IntroducedGameVersions`, `Version075`/`Version095d`/`Version097d` data modules, `ItemSerializer075`/`095`, `HnmoSeasonInstance.ClassicPortOffset = 300`, `WebsiteController` & `Portal.CanonicalRealms`, `CashShopCatalogCheck.IsClassic097dConfiguration`, `WebsitePrefixMiddleware`, Desktop C++ `themes/classic` & `LookPreset::Classic`) AND the full Classic `0.97d` realm track (`HnmoSeasonInstance.Classic`, `Version097d` seeding, `ClassicRules`, `F5 58`/`F5 59`, Web/Bridge/Portal/AdminPanel/Launcher parity). Also cross-references [s6-s9-and-platform-architecture-108.md](s6-s9-and-platform-architecture-108.md) for cross-realm Gateway, Transactional Core, Security Shield, and Commercial Platform architecture.
- **Terminology & Baseline Clarification:**
  1. On `origin/main` (`03c09cc71`), `"Classic Windows client (port 44405)"` (`DataInitializationBase.cs`, `RestoreClassicConnectServerUpdatePlugIn.cs`) identifies **Season 6 Episode 3's desktop client endpoint** (`Season = 6, Episode = 3`), contrasting with `"Web game (port 44406)"` (`Season = 106`).
  2. Desktop C++ ships a complete **`Classic (0.97)` RmlUi theme** (`themes/classic`, `109` files) and `LookPreset::Classic` visual preset independently of server season.
  3. The full **Classic `0.97d` playable realm** (`HNMO_SEASON=classic`, `+300` ports, `ClassicRules`, `F5 58`/`F5 59`) extends `origin/main`'s `Version097d/Items/Jewels.cs`, `IntroducedIn` metadata, and AdminPanel `IsClassic097dConfiguration` scaffolding.
- **Note on Redactions:** Third-party commercial vendor names, local workstation paths, and legacy private server hashes are omitted. Legacy binary client diffs live in `docs/reference/s6-s9-legacy-binary-and-data-diff.md` and `docs/reference/s6-client-dissection-and-parity.md`.

---

## 1. Realm Topology, Port Offsets & Storage Isolation (`HnmoSeasonInstance.cs`)

In the Classic `0.97d` realm implementation, Classic operates alongside Season 6.3 (`s6`), Season 9 (`s9`), and Arena (`arena`), or standalone when `s6` and `s9` are disabled (`SupportsClassicStandalone => true`, falling back via `GetPrimarySeason` order `s6 -> s9 -> classic`):

| Dimension | `origin/main` (`03c09cc71`) | Classic `0.97d` Realm Track | Source / Behavior |
|---|---|---|---|
| **Season key / badge** | `s6`, `s9`, `arena` (`Parse()` falls back to `s6`); web UI maps `RealmMetadataKey` `'classic'` -> `'Classic 0.97d'` | `HnmoSeasonInstance.Classic` (`"classic"`), badge `"0.97d"` | Display: `"Classic 0.97d"` / `"Cổ điển 0.97d"` (`ServerCatalog.cs`, `HnmoSeasonInstance.cs`) |
| **Game / Connect ports** | `44405` (S6 desktop) / `44406` (S6 web), `+100` S9, `+200` Arena | `ClassicPortOffset = 300` | Default ConnectServer ports `44706` / `44705`; GameServer/Chat endpoints shift `+300` |
| **Admin port offset** | `8095` (S6), `8096` (S9), `8097` (Arena) | `AdminPortOffset = 3` (`127.0.0.1:8098`) | AdminPanel listener isolated per realm while sharing `admin` users behind `AdminGateway` |
| **Database / save path** | `<db>`, `<db>_s9`, `<db>_arena`; `save/`, `save/s9/`, `save/arena/` | `<db>_classic` (`hnmo_classic`), `save/classic/` | Separate configuration & character DB sharing `hnmo` canonical accounts/coins |
| **Lifecycle tests** | `Version075`, `Version095d`, `Version097d` data modules | `ClassicOnlyLifecycleTests`, `ClassicDbPoolSizingTests` | Verified standalone DB sizing & startup under `client/web/launcher-tests/` |

---

## 2. `GameVersion` Ordering & Historical `0.97d` Content Cutoff

`GameVersion` (`server/src/DataModel/Configuration/GameVersion.cs`) assigns monotonic chronological integers (`major * 10000 + minor * 100 + patch` pre-Season 1; `season * 100000 + episode * 1000` for Seasons) so rules and editors enforce `IntroducedIn <= GameVersion.Version097d` uniformly:

- **`Version029 (2900)` – `Version075 (7500)`:** DW, DK, Fairy Elf, Lorencia, Dungeon, Devias, Noria, Lost Tower, Atlans, Arena/Battle Soccer, Vault, Chaos Machine + 1st Wings, Exile, Jewel of Bless (`14:13`), Jewel of Soul (`14:14`).
- **`Version084 (8400)` – `Version096y (9625)`:** Tarkan (`8`), Excellent items, Jewel of Life (`14:16`), Devil Square 1–4 (`9:1..4`), Icarus (`10`), Dinorant (`13:3`), Jewel of Creation (`14:22` historical tag), Magic Gladiator (`12`), Golden Budge Dragon/Titan/Soldier, 2nd classes & wings (`0.95k`), Blood Castle 1–6 (`0.96y`, maps `11`–`16`).
- **`Version097d (9704)`:** Target Classic `0.97d` ceiling — of `0.97p` (`9716`) it has Marlon's quests, the Blade Knight combo, the Great Reign Crossbow and the scrolls of Decay, Ice Storm and Nova; of content whose first version is not known the owner chose Alex, Thompson the Merchant, the Golden Goblin, Lizard King, Vepar, Tantallos and Wheel, the Wizard's Ring, the rings of Fire, Earth, Wind and Magic and the pendants of Ice, Wind, Water and Ability (`ClassicRules.LaterMonstersOfClassic`, `LaterItemsOfClassic`); excludes White Wizard (`0.97r` / `9718`), Chaos Castle & Ancient sets (`0.99`), Dark Lord & Kalima (`0.99GPlus`), Castle Siege (`1.00s`), SD shield, 3rd classes, Master Skill Trees, Harmony/380/Socket/Elemental, and Muun/Pentagram systems.

`IntroducedGameVersions.Apply()` (`server/src/Persistence/Initialization/IntroducedGameVersions.cs`) sets `.IntroducedIn` on unversioned maps, classes, mini-games, monsters, and items during DB initialization and mandatory updates (`SetIntroducedGameVersionsPlugIn075`, `SetIntroducedGameVersionsPlugIn095d`, `SetIntroducedGameVersionsPlugInSeason6`).

---

## 3. Persistence Initialization & Protocol Hybridization

### 3.1 Classic Data Initializers (`Version075`, `Version095d`, `Version097d`)
- **`Version075` (`32` files) & `Version095d` (`30` files) on `origin/main`:** `Version095d` (`Id = "0.95d"`, Season `0`, Ep `95`, `Version = "09504"`) seeds 4 classes (`CharacterClassInitialization` with `UseClassicPvp = true`), `Option`/`Luck`/`Excellent` item options (`MaximumItemLevel = 11`, `MaximumOptionLevel = 4`), `14` maps (through `Icarus` + `DevilSquare1..4`), `ChaosMixes` (`ChaosWeapon`, `Dinorant`, `+10/+11`, `1st Wings`, `DevilSquareTicket`), and `Version095d/Items/Jewels.cs` (`Jewel of Life`). On `origin/main`, `Version097d` (`1` file: `Version097d/Items/Jewels.cs`) subclasses `Version095d.Items.Jewels` to add `Jewel of Creation` (`14:22`, `DropLevel = 72`).
- **Dual Client Definitions in Classic `0.97d` Realm (`Version097d/DataInitialization.cs`):**
  - Registers `Id = "0.97d"` (`Caption = "0.97d - Classic"`, selected by `DataUpdateService`: `(0, 97) => Version097d.DataInitialization.Id`).
  - Registers **both** legacy `0.97d` (`Season = 0`, `Episode = 97`, `Version = "09704"`, Serial `4zYGWgYggf9ZENHc`) **and** open-source unified HNMO (`Season = 106`, `Episode = 3`, `Version = "20404"`, `"HNMO (Classic 0.97d)"`) so `GameServer` negotiates `ItemSerializer075` (`3`-byte) / `ItemSerializer095` (`4`-byte) and `[MinimumClient]` `*075` / `*095` adapters alongside modern desktop/web clients.
  - `RestoreClassicConnectServerUpdatePlugIn` repairs persisted `ConnectServerDefinition` client references across upgrades.

### 3.2 Schema & Content Filtering (`Version097d/GameConfigurationInitializer.cs`, `RestrictToVersion097d`)
- **Combat & Level Caps:** `UseClassicPvp => true` (disables SD shield layer; PvP rates match PvM), `MaximumLevel = 350`, `MaximumMasterLevel = 0`, `MasterExperienceRate = 0`, `MinimumMonsterLevelForMasterExperience = byte.MaxValue`.
- **Chaos Machine Mixes:** Filtered to `ClassicChaosMixNumbers` (`{ 1, 2, 3, 4, 5, 6, 7, 8, 11 }` — Chaos Weapon, Devil Square Ticket, `+10`/`+11` upgrades, Dinorant, Fruit, 2nd Wings, Blood Castle Ticket, 1st Wings).
- **Disabled Plugins & Post-0.97d Entities (`RestrictToVersion097d`):**
  - Deactivates `19` post-0.97d plugins (`DisabledByDefaultClassicPlugIns`, including `CashShopFeaturePlugIn`, `CrywolfPlugIn`, `DoppelgangerFeaturePlugIn`, `ImperialGuardianFeaturePlugIn`, `KanturuStartPlugIn`, `RaklionPlugIn`, `Gens*`, `MountChainPlugIn`, `SeasonNineSystemsPlugIn`, `SeasonNineEventsPlugIn`, `ArenaPlugIn`, `CombiningLeftoversPlugIn`, `SeasonPlanPlugIn`, `OfflineLevelingChatCommandPlugIn`, `UltimateAutoPlayPlugIn`).
  - Configures `MuHelperConfiguration { Enabled = false, MaxLevel = 350 }` and `UltimateAutoPlayConfiguration { Enabled = false }`.
  - Deactivates `20` `NonClassicNpcWindows`, deactivates monsters/items with `IntroducedIn == GameVersion.Unknown || IntroducedIn > GameVersion.Version097d`, marks non-allowed maps/warps/mini-games inactive, and removes/disables non-supported Cash Shop packages (`IsForSale = false`).

---

## 4. Runtime Enforcement (`ClassicRules`), Shared Accounts & Coins

- **`ClassicRules` (`server/src/GameLogic/PlugIns/ClassicRules.cs`):**
  - **Classes (`AllowedCharacterClassNumbers`):** `{ 0, 2, 4, 6, 8, 10, 12 }` (Dark Wizard/Soul Master, Dark Knight/Blade Knight, Fairy Elf/Muse Elf, Magic Gladiator) enforced via `IsClassAllowed`.
  - **Maps (`AllowedMaps`):** `20` map entries spanning IDs `0..16`: Lorencia (`0`), Dungeon (`1`), Devias (`2`), Noria (`3`), Lost Tower (`4`), Exile (`5`), Arena (`6`), Atlans (`7`), Tarkan (`8`), Devil Square 1–4 (`9:1..4`), Icarus (`10`), Blood Castle 1–6 (`11..16`), checked via `IsMapAllowed`.
  - **Mini-Games (`IsMiniGameAllowed`):** Permits Blood Castle `1–6` and Devil Square `1–4` only.
  - **Subsystem Guards:** `MountChainPlugIn.cs` (and related feature checks) gate execution on `!ClassicRules.Active`.
- **Shared Auth & Two-Phase Coins (`LoginAction.cs`, `VipGameActions.cs`, `HnmoVipRequestHandlerPlugIn.cs`):**
  - `LoginAction` mirrors/verifies canonical accounts from `hnmo` (`EnsureSharedAccountMirroredAsync`), executes dummy BCrypt (`DummyBCryptHash`) on missing accounts so password-timing / account-enumeration matches invalid-password handling, and fails closed on database outages.
  - `VipGameActions` uses `SharedCoinCoordinator` two-phase commit (`PurchaseCoordinatedAsync` / `SaveVipWithCoordinatedCoinsAsync`); `HnmoVipRequestHandlerPlugIn` registers at `[MinimumClient(0, 97, ClientLanguage.Invariant)]`, while desktop clients check `CanToggleVipHotkey(state)` (`!state.IsClassicRealm()` in `SeasonNineClientState.h`).

---

## 5. Capability Negotiation (`F5 58` / `F5 59`) & Client Parity

### 5.1 Wire Negotiation (`0xF5 0x58` / `0xF5 0x59`)
`HnmoSeasonNineClientRequestHandlerPlugIn` (`0xF5 0x58`, `[MinimumClient(106, 3)]`) calls `SeasonNineSystemsPlugIn.BuildRealmClientStateJson(gameContext)` and replies via `HnmoSeasonNineClientViewPlugIn` (`0xF5 0x59`):

```json
{"v":2,"season":"classic","isClassic":true,"minimap":false,"cashShop":false,"muHelper":false,"masterLevel":false,"sdShield":false,"gens":false,"sockets":false}
```

*(Active Season 9 realms may emit `{v:1, minimap}` via `ClientStateJson()`, while `BuildRealmClientStateJson` emits unified `v=2` feature flags across Classic, Season 6.3, and Season 9.)*

### 5.2 Desktop C++ Client (`client/src/`) & `Classic (0.97)` RmlUi Theme
- **Realm Selection & Protocol Fallback:** `ConnectionKind.h` classifies TCP `44288–44543` (`0xAD00..0xADFF`) as `ConnectServer` when `ServerRole` is implicit, `RealmDiscovery.cpp` maintains `m_classicDirectMode` fallback for direct `44405`/`44406` endpoints, and `CServerSelWin::SwitchRealmByKey` (`client/src/source/UI/Windows/ServerSelWin.cpp`) switches to `"classic"` (fallback port `44706`).
- **Runtime UI Gates (`SeasonNineClientState.h`):** Exposes `IsClassicRealm()`, `CashShopEnabled()`, `MuHelperEnabled()`, `MasterLevelEnabled()`, `SdShieldEnabled()`, `GensEnabled()`, `SocketsEnabled()`, and `CanToggleVipHotkey`, suppressing post-`0.97d` panels and packets.
- **`Classic (0.97)` Theme (`client/src/bin/Data/Interface/RmlUi/themes/classic/`, `109` files):** Inherits `legacy` (`Base=legacy` in `theme.ini`), switches assets to `Data/Interface/Classic/` (`106` total files: `73` top-level textures plus `099b/`, `s1/`, `s2/` backfill sprites) and `Data/Logo/Classic/` (`22` login/char-select textures), preserves `0.97` `640x480` widget coordinates (`server_select.rcss` `--px: calc(100vh / 480)`, `tokens.ini`, `login.rml`, `main_frame.rml`, `match_status.rml`, `chat_input.rcss`), and uses `Verdana` typography (`ThemeFonts.h`).
- **`LookPreset::Classic` Rendering (`GameConfigConstants.h`, `Winmain.cpp`, `LightMood.h`, `ScopedBloomExclusion`):** Defaults `CfgDefaultLook = L"Classic"`, disables MSAA and post-processing bloom on characters/mounts/items/pets, and preserves baked world lighting.

### 5.3 Web Client & Mobile Landscape HUD (`client/web/src/`, `classic-realm-parity.test.mjs`)
- **Web UI (`game/seasonNineClient.ts`, `main.ts` `syncClassicRealmUi`):** Applies body classes `hnmo-classic-realm`, `hnmo-no-cash-shop` (`NO_CASH_SHOP_CLASS`), `hnmo-no-mu-helper`, `hnmo-no-master-level`, `hnmo-no-sd-shield`, and `hnmo-no-gens`; delegates HUD gating (`hud.setClassicGating`), disables AutoPlayBar/settings when `!f.muHelper`, hides Gens menu toggle and ranking `+ML` (`formatMyRankSummaryHtml`), and scopes `askNewCharacter` class choices.
- **Mobile Landscape HUD (`ui/mobileHud.ts`, `ui/touchControls.ts`):** Both CSS rules (`body.hnmo-classic-realm #touchMore button[data-event="..."]`) and JS menu builders (`CLASSIC_EXCLUDED_MENU_EVENTS`) hide the exact same `7` events under Classic:
  `hnmo-escrow-open`, `hnmo-jewel-bank-open`, `hnmo-leftovers-open`, `hnmo-market-open`, `hnmo-marriage-open`, `hnmo-mount-chain-open`, `hnmo-season-plan-open` (alongside `hnmo-no-market` / `hnmo-no-escrow` / `hnmo-no-arena`).

---

## 6. Bridge, Website, Portal, AdminPanel & Launcher Surface Matrix

| Surface | Classic `0.97d` Mechanism | Files / Symbols |
|---|---|---|
| **Bridge & Lifecycle** | Spawns Classic (`HNMO_SEASON=classic`, `server-classic.log`, port `+300`, admin `+3`) on `hnmo_classic`; scales DB pools and promotes Classic cleanly if `s6`/`s9` are disabled | `client/web/bridge/Program.cs`, `GameLauncher.cs` |
| **Website & Catalog** | Proxies `/website/market/classic` and `/website/data/classic`; forwards `?season=classic` (`appendRequestedSeason`, `parseLaunchSeason`) across `/website/items?season=classic`, guides, and trackers | `client/web/bridge/Website.cs`, `client/web/src/launchSeason.ts`, `client/web/src/main.ts` |
| **Account Portal** | Routes per-season `/portal/*` endpoints (`isPerSeasonPortalRequest`: overview, password, test-topup orders, email, VIP, missions, gift-box, resets, safety, market, jewel-bank, escrow) through `TryResolveSeasonBaseUrl` | `client/web/bridge/Portal.cs`, `client/web/src/websiteSessionRequest.ts` |
| **Client Downloads & Launcher Info** | Already maps `"classic"` in `ClientDownloadPage` (`FallbackSeasonPort` `basePort + 300` / fallback `44706`, `DefaultSeasonLabel` `"Classic 0.97d"`), `HnmoSeasonInstance.ClassicPortOffset` (`300`), `Portal.CanonicalRealms`, and `WebsiteController` `seasons` on `origin/main`; Classic realm track reuses `ClassicPortOffset` across download/runtime wiring | `client/web/bridge/ClientDownloadPage.cs`, `Portal.cs`, `WebsiteController.cs`, `HnmoSeasonInstance.cs` |
| **Admin Gateway & Panel Prefix** | Forwards `<adminPath>/classic/...` to Classic AdminPanel (`8098`) with `X-HNMO-Website-Prefix` (`WebsitePrefixMiddleware` permits `(/(classic\|s9\|arena))?$`); blocks website-proxied setup mode until admin user created | `client/web/bridge/AdminGateway.cs`, `server/src/Web/AdminPanel/WebsitePrefixMiddleware.cs`, `Pages/HostSettingsPage.razor.cs` |
| **AdminPanel Scope & Version Gates** | `AdminNavCatalog` enables `cash-shop-catalog`, `castle-siege`, and `content-activation` (`"Classic content"`) for Classic; `AdminNavScopeBadge` labels `"Classic 0.97d only"`; `CashShopCatalogCheck.IsClassic097dConfiguration` & `CashShopCatalog.razor.cs` cap classes/items at `GameVersion.Version097d` (awaiting Classic flag `TODO` on `origin/main`) | `AdminNavCatalog.cs`, `AdminNavScopeBadge.cs`, `ContentActivation.razor.cs`, `CashShopCatalog.razor.cs`, `CashShopCatalogCheck.cs` |
| **Desktop Launcher** | Offers `"Classic 0.97d"` (`Id = "classic"`, `Badge = "0.97d"`) in `ServerSeasonOption` (`%LocalAppData%\HNMO\servers.json`) | `server/src/ClientLauncher/ServerCatalog.cs`, `MainForm.cs` |
