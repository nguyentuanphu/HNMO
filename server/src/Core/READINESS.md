# HNMO Core Wave 6 Readiness

This document records the verified Core baseline at `core/integration-check` (`ac4303fb`), the 19/19 test scorecard, the `PacketGenerator` / `Packets` audit, the exact breakdown of skipped integration tests, the read-only source hygiene audit, the runbook for the first full real-game Core execution, and the items intentionally parked or deferred past `1.0.9`.

## 1. Verified Baseline (`core/integration-check` @ `ac4303fb`)

- **Standalone solution:** `server/src/HNMO.Core.sln` — **50 `.csproj` projects** (52 solution entries including 2 solution folders)
  - `src/`: **31** Core library, generator, tooling, and host projects under `server/src/Core/`
  - `tests/`: **19** Core test projects under `server/tests/HNMO.Core.*`
- **Build hygiene:** **0 warnings, 0 errors, 0 `NU*` vulnerability warnings** across the affected Core build graphs verified on `core/integration-check` (including `HNMO.Core.Interfaces`, `HNMO.Core.GameLogic`, `HNMO.Core.GameServer`, `HNMO.Core.Discord`, `HNMO.Core.Web.AdminPanel`, `HNMO.Core.Web.AdminPanel.Operations`, `HNMO.Core.Persistence.Initialization`, `HNMO.Core.Persistence.EntityFramework`, and `HNMO.Core.Startup`).
- **NuGet audit:** `HNMO.Core.Web.Tests` and `HNMO.Core.Startup.Tests` transitive vulnerability checks report **0 vulnerable packages**.
- **Embedded Admin Panel seam:** `AdminPanelHostExtensions` embeds `HNMO.Core.Web.AdminPanel` inside `RealmHost` on an opt-in basis (`--with-admin-panel` or explicit `AdminPanelHostExtensions` construction), exposing anonymous `GET /healthz` and guarding `MapStaticAssets()` when running under non-Web SDK hosts (`Startup` / `testhost`).

### 1.1 19/19 Test Scorecard (`ac4303fb`)

| Test Project | Passed | Failed | Skipped | Verified Commit |
|---|---:|---:|---:|---|
| `HNMO.Core.AttributeSystem.Tests` | 110 | 0 | 0 | `eb13484f` |
| `HNMO.Core.DataModel.Tests` | 911 | 0 | 0 | `93567adf` |
| `HNMO.Core.Discord.Tests` | 66 | 0 | 0 | `d04dd036` |
| `HNMO.Core.GameLogic.Tests` | 7,423 | 0 | 0 | `ac4303fb` *(0 hangs)* |
| `HNMO.Core.GameServer.Tests` | 1,517 | 0 | 0 | `f45e3795` |
| `HNMO.Core.GeneratorsAndTelemetry.Tests` | 40 | 0 | 0 | `f45e3795` |
| `HNMO.Core.Interfaces.Tests` | 243 | 0 | 0 | `c7681378` |
| `HNMO.Core.Network.Analyzer.Tests` | 79 | 0 | 0 | `eb13484f` |
| `HNMO.Core.Network.Tests` | 36 | 0 | 0 | `2849f458` |
| `HNMO.Core.Packets.Tests` | 749 | 0 | 0 | `2849f458` |
| `HNMO.Core.Pathfinding.Tests` | 60 | 0 | 0 | `eb13484f` |
| `HNMO.Core.Persistence.EntityFramework.Tests` | 441 | 0 | 169 | `66e0372c` |
| `HNMO.Core.Persistence.InMemory.Tests` | 176 | 0 | 0 | `8639f421` |
| `HNMO.Core.Persistence.Initialization.Tests` | 283 | 0 | 32 | `80a7ebdb` |
| `HNMO.Core.Persistence.Tests` | 885 | 0 | 0 | `66e0372c` |
| `HNMO.Core.PlugIns.Tests` | 56 | 0 | 0 | `f45e3795` |
| `HNMO.Core.SmallServers.Tests` | 236 | 0 | 0 | `eb13484f` |
| `HNMO.Core.Startup.Tests` | 257 | 0 | 63 | `66e0372c` |
| `HNMO.Core.Web.Tests` | 188 | 0 | 0 | `b2d141c6` |
| **Total (19/19 suites)** | **13,756** | **0** | **264** | **`14,020` total** |

## 2. Exact Breakdown of Skipped Tests (`264` Total)

When `HNMO_TEST_POSTGRES` and `HNMO_GAME_DATA` are unset, exactly **264** Core tests are skipped cleanly via `Assert.Ignore`:

| Test Project | Skipped | Gate Breakdown | Primary Guard Locations |
|---|---:|---|---|
| `HNMO.Core.Persistence.EntityFramework.Tests` | 169 | 169 × `HNMO_TEST_POSTGRES` (102 per-test + 67 `OneTimeSetUp`) | `TestDatabase.cs:30`, `ConnectionTests.cs:343` *(secondary `HNMO_GAME_DATA` check in `PersistenceContextProviderTests.cs:159` runs only after PostgreSQL is configured)* |
| `HNMO.Core.Startup.Tests` | 63 | 62 × `HNMO_GAME_DATA` + 1 × `HNMO_TEST_POSTGRES` | `RealmHostTests.cs:84`, `TestRealmDatabase.cs:38` |
| `HNMO.Core.Persistence.Initialization.Tests` | 32 | 32 × `HNMO_GAME_DATA` (`OneTimeSetUp`) | `GameDataTests.cs:42` *(secondary realm-only skip `"Only the first realm has them."` at `GameDataTests.cs:185` runs only after `HNMO_GAME_DATA` is set)* |
| **Total** | **264** | **170 × `HNMO_TEST_POSTGRES` + 94 × `HNMO_GAME_DATA`** | — |

The other 16 Core test projects have **0** environment-gated skips.

## 3. `PacketGenerator` & `Packets` Audit

Read-only audit at `190f1116` found zero drift, zero legacy XML/XSD definitions, and clean idempotence verification:

- **`server/src/Core/PacketGenerator/` — 25 files total**
  - **9** non-spec files: `HNMO.Core.PacketGenerator.csproj` + **8** C# files (`Program.cs`, `CatalogReader.cs`, `CatalogValidationException.cs`, `ProtocolBundle.cs`, `IdentifierFormatting.cs`, `CSharpPacketEmitter.cs`, `WebDescriptorEmitter.cs`, `DesktopInteropEmitter.cs`)
  - **15** JSON definition files under `Spec/definitions/` (`index.json`, `packet-headers.json`, `common-enums.json`, `s2c-shared-types.json`, `chat-server.json`, `connect-server.json`, `client-to-server.json`, `s2c-auth-and-character.json`, `s2c-combat-and-skills.json`, `s2c-events-and-minigames.json`, `s2c-hnmo-extensions.json`, `s2c-items-and-inventory.json`, `s2c-shops-and-cashshop.json`, `s2c-social-party-guild.json`, `s2c-world-and-movement.json`)
  - **1** schema file under `Spec/schema/` (`packet-spec.schema.json`)
- **Declared catalog totals (`Spec/definitions/index.json`)**
  - Packets: **705** catalog + **1** raw extension = **706** total
  - Headers: **8**
  - Structures: **8** top-level + **62** packet-local = **78** including headers
  - Enums: **7** common + **33** top-level + **95** packet-local = **135** total
- **`server/src/Core/Packets/` — 23 files total**
  - **19** generated `.g.cs` files under `Generated/`
  - **3** handwritten `.cs` files (`ByteSpanExtensions.cs` + 2 files under `ServerToClient/`)
  - **1** project file (`HNMO.Core.Packets.csproj`)
  - Legacy `.json` / `.xml` / `.xsd` files under `Packets/`: **0**
- **`server/tests/HNMO.Core.Packets.Tests/` — 7 files total**
  - `All705PacketsRoundTripTests.cs`, `DeterministicVectorTests.cs`, `GeneratorIdempotenceAndContractTests.cs`, `HNMO.Core.Packets.Tests.csproj`, `PacketEdgeCaseTests.cs`, and **2** vector files under `Vectors/` (`c2s-connect-chat-vectors.json`, `s2c-vectors.json`).
  - Covers full round-trip serialization, deterministic wire vectors, edge-case handling, and generator idempotence / CRLF-normalized drift checks (**749/749 passing, 0 skipped** at `2849f458`).

## 4. Runbook: First Full Real-Game Core Execution

Set all commands with `-m:2` on single projects (no full-solution build required until hardware budget allows) and always disable external hub reporting during test runs.

### 4.1 Required Environment Variables

| Variable | Purpose |
|---|---|
| `HNMO_DEVELOPER_HUB=off` | Prevents tests or local runs from contacting an external developer hub. |
| `HNMO_GAME_DATA=<game-data-root>` | Root directory containing realm data folders (`s6`, `s9`, `arena`, `classic`). Enables the 94 `HNMO_GAME_DATA` tests across `Initialization.Tests` and `Startup.Tests`. |
| `HNMO_TEST_POSTGRES=<connection-string>` | Dedicated PostgreSQL test database connection string (never a production instance). Enables the 170 `HNMO_TEST_POSTGRES` tests across `EntityFramework.Tests` and `Startup.Tests`. |
| `HNMO_SEASON=<s6\|s9\|arena\|classic>` | Selects the realm profile (`s6` default when unset). |

### 4.2 Realm Data Manifest Verification

Before booting a realm against real assets, validate each realm directory with `DirectoryRealmDataSource` and `RealmDataSourceVerifier` (`HNMO.Core.Persistence.Initialization.RealmData`):

1. Ensure each realm folder contains a valid `manifest.json` matching `RealmDataManifestSerializer` and all listed asset entries.
2. Run `RealmDataSourceVerifier` to confirm every required asset exists, matches declared hashes/lengths, and passes `RealmDataValidator` checks with zero errors before seeding or starting listeners.

### 4.3 Shared Realm PostgreSQL Schema Initialization

When running multi-realm PostgreSQL databases (e.g., `s6` + `s9` / `classic`), initialize the shared schema tables via `SharedRealmSchemaSql` (`HNMO.Core.Persistence.EntityFramework`) / `ISharedRealmSchemaInitializer` (`HNMO.Core.Startup`) prior to cross-realm login or shared-coin recovery.

### 4.4 Launching Core Host with Embedded Admin Panel

```powershell
$env:HNMO_DEVELOPER_HUB = 'off'
$env:HNMO_SEASON = 's6'
$env:HNMO_GAME_DATA = '<game-data-root>'
dotnet run --project server/src/Core/Startup/HNMO.Core.Startup.csproj -- --with-admin-panel -autostart
```

- **Port configuration:** Set `AdminPanel:BasePort` in `appsettings.json` (or environment override `AdminPanel__BasePort`) to a non-reserved port; `AdminPanelHostExtensions` binds `127.0.0.1:(BasePort + realm.AdminPortOffset)` unless `ASPNETCORE_URLS` is explicitly set.
- **Default-off safety:** Omitting `--with-admin-panel` keeps the headless `HostExtensions` behavior unchanged.
- **Health check:** Verify `GET /healthz` returns `200 OK` with `{"status":"ok"}` and `GET /login` returns `200 OK`.

### 4.5 Executing the Full Environment-Enabled Core Test Gates

Run each gated project sequentially with `-m:2`:

```powershell
$env:HNMO_DEVELOPER_HUB = 'off'
$env:HNMO_GAME_DATA = '<game-data-root>'
$env:HNMO_TEST_POSTGRES = '<postgres-connection-string>'

dotnet test server/tests/HNMO.Core.Persistence.Initialization.Tests/HNMO.Core.Persistence.Initialization.Tests.csproj -m:2
dotnet test server/tests/HNMO.Core.Persistence.EntityFramework.Tests/HNMO.Core.Persistence.EntityFramework.Tests.csproj -m:2
dotnet test server/tests/HNMO.Core.Startup.Tests/HNMO.Core.Startup.Tests.csproj -m:2
```

Expect **0 failed** and **0 environment-gated skips** (only the realm-specific secondary check in `GameDataTests` may skip when running non-primary realms).

## 5. Deferred, Paused, and Decided Items

- **D3 decided:** keep existing host data with `1.0.9` as the upgrade floor (no migration code yet; preserve IDs and unknown data).
- **`befdfb13` split:** `Q6` (`PlayerContext` feature-state version increment) and corrected `OQ-4` (`DataUpdateService` transitive block skip respecting sufficient already-installed prerequisite versions) are merged at `80a7ebdb`; **`OQ-5`, `OQ-6`, and `OQ-7` remain parked** until live PostgreSQL testing.
- **8 non-`GameLogic` `UNCONFIRMED` remarks closed (`c7681378`):** No. 1–7 resolved under Option A (No. 4 keeps `GameServer <id>` fallback; No. 7 default-only note); No. 8 implemented under Option B (`RealmAdmission`).
- **`RealmAdmission` wiring — open (rule tested, not yet wired):** `HostExtensions.GetAdmission()` currently returns `null` and no code under `server/src/Core/` constructs `RealmAdmission`. Wiring awaits three host-side inputs:
  - whether Season 9 data is present (`hasSeasonNineData`),
  - the old list of realms that already ran together (`previousRealms`),
  - the one season that already had characters (`soleRealmWithCharacters`).
- **4 `ItemExtensions` stack overloads approved (`3a30485c`) and item end time implemented (`7cefab2f`):** 3 stack rules implemented (`14/29`, `14/101`, `14/110`, `>= definition.Durability`, `Durability > 1` keeps limit); nullable `Item.ExpiresAtUtc` and `CharacterTimedEffect.IsPurchased` landed across all 4 layers; all 8 subsystems of the `22 Dec` Core parity spec are complete across Chunks 1–5 (`ac4303fb`).
- **`CashShopCatalogCheck.cs:19` `TODO` retired (`3a30485c`):** replaced with `AdminPanelRealmContext(SeasonKey)`.
- **Unlocked, restored, and refined seams (Batch #31–#32, PG16-verified clean on `fd5e9225`; opt-in `Enabled = false` and unwired pending live threshold/wiring confirmation):**
  - Price-band evaluator & capability-lease verifier seams (`IPriceBandEvaluator`, `ICapabilityLeaseVerifier`, restored from `fc6403c3` and refined in `3f3c0749`; `PriceBandOptions.BelowBandPercent = 98m` documented awaiting decision).
  - Bounded boss contribution tracker & skill cooldown guard seams (`IBossContributionTracker`, `ISkillCooldownGuard`, restored from `c72980d5` and refined in `3f3c0749`).
- **Non-Core Wave 6 handoffs:**
  - `W6-D3`, `W6-D4`, `W6-D6`, and `client/web/tools/generate-packets.mjs` consumer regeneration/verification are owned outside Core.
- **Environment status:** PostgreSQL and Docker are unavailable in the verification environment (`170` PG tests pending a throwaway PostgreSQL instance; `94` game-data tests pending exported data bundles).

## 6. Read-Only Source Hygiene Audit (`d06a3644`)

Scanned **4,168** `.cs`/`.razor` files and **50** configuration/project files under `server/src/Core/` at `d06a3644`:

- **0** unfinished `NotImplementedException` / `NotSupportedException` stubs (**20** hits total, all intentional contracts, serializers, or guards)
- **0** `FIXME` / `XXX` markers
- **0** `Thread.Sleep` calls
- **0** `async void` methods
- **0** `Console.Write` / `Debug.Write` calls in production libraries
- **0** hardcoded local paths, **0** private IP literals, **0** legacy sidecar references
- **1** `TODO` (`Web.AdminPanel/Services/CashShopCatalogCheck.cs:19`)
- **600** `UNCONFIRMED` spec-assumption remarks: `GameLogic` **408**, `GameServer` **92**, `Persistence` **56**, `Persistence.InMemory` **16**, `Persistence.EntityFramework` **13**, `Interfaces` **6**, `DataModel` **3**, `Startup` **2**, `Persistence.Initialization` **2**, `Network.Analyzer` **1**, `Persistence.SourceGenerator` **1**
- **Minor follow-ups status:**
  - **Resolved (`d04dd036`):** Discord webhook segment validation, Discord embed total-length clamping, and `RealmTelemetrySnapshotBuilder._previous` `OrdinalIgnoreCase` realm-key comparison.
  - **Resolved (`3a30485c`):** 4 `ItemExtensions` stack overloads approved and 3 rules implemented; `CashShopCatalogCheck.cs:19` `TODO` retired via `AdminPanelRealmContext(SeasonKey)`.
  - **Open note:** `CacheAwareRepositoryProvider.cs:36` inline `EnsureCachesAsync().AsTask().GetAwaiter().GetResult()` (awaits already use `ConfigureAwait(false)`).
  - **Brown Panda Ring (`13:77`):** Implemented in Batch #36 (`6d3e229a`) with all 6 power-ups from the `1.0.9` spec (`TransformationSkin = 646`, `MoneyAmountRate = 1.5f`, `BaseDamageBonus = 30f`, `CurseBaseDmg = 30f`, `BonusExperienceRate = 0.30f`, `IsBrownPandaRingEquipped = 1f`); Batch #37 (`ca01764c`) aligned `Stats.IsBrownPandaRingEquipped` GUID to `2C4E8A19-7F3B-4D15-8A61-9E2C4B7D1032` and added the Panda pet pair cap (`+65%` total bonus EXP when paired with `13:80`). Transformation/decoration ring combo XP bonus percentages remain outside this spec.

### Chunk 3 Deferred / Minimal-Scope Notes

- `AssetOperationCommitter` and receipt persistence are deferred (existing `PersistenceTurns` retained).
- Full `MarketPlugIn` item/claim/delivery/admin-review pipeline, Auction types, and Auction/Gremory `Web.AdminPanel` pages are deferred.
- Full `Escrow` EF/raw-SQL table pipeline is deferred (pure-logic helpers added on `IHnmoStateStore`).
- Full `GiftBox` claim/delivery pipeline is deferred (`ArenaUnavailable` guard added).
- `SharedCoinRealmPresence` class is absent in Core (`PostgresBootstrap.Lease.DisposeAsync` already unlocks `pg_advisory_unlock($1)` before closing).
- `BackupService` / `RestoreDatabaseAsync` in `Persistence.EntityFramework` are absent (`BuildMarkMissedWelcomeCoinsSql()` extracted for both fresh init and future restore paths).

### Chunk 4 Deferred / Outside-Core Notes

- Packet `0x71` is held (owned by `PingResponseHandlerPlugIn`; awaiting exact client-device opcode/subcode).
- Host/startup-layer items are held outside Core: `SeasonLoginTracker`, folder-seat limits/re-entry, `AdvancedAntiCheat` gating/rules, public Hall of Fame / ban list, and account rename / final deletion coordinators.
- Absent Core types (not invented): `MuHelperFeaturePolicy`, `MuHelperBlobCodec`, `UltimateAutoPlayConfiguration`, `EventChannels`, `TeleportTarget` on `PlayerMovement` (area skills stay safe while teleporting), cross-server Castle Siege `ExtraPrize` delivery, and `ArcaBattle` event engine (`6 x 30` cap awaits engine; only chat/NPC stubs exist).

### Chunk 5 Host-Layer Boundary Notes

Items kept cleanly outside Core without speculative stubs:

- `DB_SEASON_*` machine-bound PostgreSQL logins
- `pg_dump`/`.enc` encrypted backups
- `HnmoArenaGuildMember` sync
- `WorldRegistry`
- Runtime multi-season teardown
- `StartFolderSeat`, `HostRulesStart`, and `HostFeatureRules`
- Native security binary tamper fallback
- Licence sync, revocation, and doubt windows
- `HostAgreement`
- Activity-log archiver
- Storage overflow recovery, quarantine, and expiry

## 7. Final Verified Parity Status (Batches #23–#53)

- **Live PostgreSQL 16.16 verified green through Batch #35 (`57d4c6d5`):** `0` blockers, `0` heavy faults, zero EF migrations (`20261225024943_GameBaseline` single baseline migration intact).
  - MultiVault active-page identity, `1.0.9` `hnmo.player_feature_state` startup loading (`HnmoFeatureStateCache`), `buy` preserving previously bought pages, and `pendingPurchases` receipt verification (`hnmo-extra-vault:{login}:{operation}`).
  - Atomic single-DB & multi-DB coin/gift persistence (`AccountCoinDeltaHelper`, `CashShopCoinGrantGuardHelper` with `AND "AppliedAt" IS NULL`, caller-owned transaction deferral, inverted `LastSaveFailedBeforeCommit` pre-commit guard, explicit `OpenConnectionAsync` pre-commit guard, `SaveErrors.IsTransient` wrapped exception safety).
  - Lock-free `ExecutionContext.Run(Clean, ...)` in `BackgroundWork.StartAsync`, `/banacc` persist-before-disconnect, `LoginAction.TryLogInAsync` unconditional reload, Chaos Talisman `Reference = 0` protection & stack capping, Lucky/Jewel/Pentagram rules, `RequiemSkillPlugIn` (`MasteryStunChance` only, `3 s`, stop-walk), per-`GameContext` `GameServerRateStore`, `BonusItemDropRate`, `ExperienceFormula`/`MasterExperienceFormula`, and `FinalizeBossContribution` cleanup on non-player kills.
- **All 4 previously paused seams restored, refined, and switch-gated live (default-OFF, Classic-off):**
  - `IPriceBandEvaluator` (`BelowBandPercent = 85m` default; `MarketPlugIn.ComputeNetPayout` / `TryBuyListing`).
  - `ICapabilityLeaseVerifier` (`(host, realm, nonce)` scoping, cross-season active re-verify; `HostCapabilityLeaseGate` + `SeasonRegistry.ToFeatureSeasonKey`).
  - `IBossContributionTracker` (full fight accumulation, top-N at snapshot; `AttackableNpcBase` + `Party.PartyId`).
  - `ISkillCooldownGuard` (learned-skills-only slot tracking; `SkillUse.TryBegin`).
- **Batch #36 landed (zero EF migrations):**
  - Brown Panda Ring (`13:77`, `6d3e229a`): `CharacterTransformationSkin.BrownPanda = 646`, `Stats.IsBrownPandaRingEquipped`, and all 6 power-ups (`attributes.csv` / `StatsTests` `323 -> 324`).
  - `F5:52`/`F5:53` & `F5:56`/`F5:57` wire updates (`fa40fcaf`): `F5:52` action codes `0..10` & `F5:53` JSON envelope (`{ inArena, account, ticket, message, ranked, team, royale, guildWar, shop }`), and `F5:56`/`F5:57` `v: 2` policy format (disabled payload, 13 integer-`mode` `features` entries, 23 clamped `defaults` keys).
- **Batch #37 landed (`e1edbd9e`, zero EF migrations; core verified cleanly by Acting Main pending final Batch #38 verification):**
  - `F5:53`/`F5:57` inner shapes & atomic Arena shop buy (`af2fc08d`): home/Arena `null` rules and inner fields on `F5:53` (incl. PascalCase `shop.items` metadata), wire-side `0=Off, 1=Free, 2=VipOnly, 3=HigherVip` mode mapping + default VIP gates + string `defaults.preset` / `defaults.targetPriority` on `F5:57`, and immediate save + rollback/refund without `0x22` on Action `4` save failure (using existing `IItemAppearPlugIn`).
  - Brown Panda Ring GUID & pair rule (`ca01764c`): `Stats.IsBrownPandaRingEquipped` GUID aligned to `2C4E8A19-7F3B-4D15-8A61-9E2C4B7D1032`, and `-0.15f` `AddRaw` pair adjustment when worn with Panda pet (`13:80`) for `+65%` total bonus EXP.
- **Batch #38 verified GREEN (`694aa9c0`, zero EF migrations; Arena window, EN/VI rendering, `royale.winner`, `side`/`winner` ints, and Guild War display fields verified):**
  - Final Arena polish (`67d76306`): `F5:53` `guildWar.days`/`guildWar.times`/`royale.times` serialized as strings, `team.side`/`guildWar.side` (`0`/`1`/`2`) and `team.winner`/`guildWar.winner` (`1`/`-1`/`0`) as integers, `royale.winner` emits character name (never `WinnerLogin`), legacy shop `Price`/`Level` + Action `4` index lookup compatibility, and Guild War display names (`IGuildServer.GetGuildAsync`) + signed-up member counts (`GetGuildWarSignups`).
- **Batch #39 verified GREEN (`f5e69eae`, zero EF migrations; `1.0.9 -> 1.1.0` upgrade verified):**
  - `ArenaShopItem.Price` round-trip fix (`fead3bbd`): legacy `"Price": 500` populates `PricePoints` across deserialize/re-save regardless of JSON property order (explicit `PricePoints > 0` wins).
- **Batch #40 verified (`09f57803`, zero EF migrations; full 11-suite green `13,204/0/268`, 0w/0e/0h):**
  - `1.1.0 -> 1.0.9` rollback safety (`39cf8752`): `ArenaShopItem.Price` emits `PricePoints` alongside `PricePoints` on serialize (while keeping `PricePoints` preferred on deserialize and tolerating `"Price": null`).
- **Batch #41 verified GREEN on real `1.0.9` PG16 (`042cf3e6`, zero new EF migrations; 158 tables / 62,526 rows upgraded with zero data loss, idempotent second start, atomic rollback, interrupted first-start recovery, all 22 localized-text plug-ins clean):**
  - `1.0.9` DB upgrade bridge & empty-world recovery (`dd945fcb`): `LegacyDatabaseUpgrade` detects `20261225070000` / `20261225070000_*` (refusing unknown/older schemas with EN/VI message), atomically adds the 5 nullable `data."CashShopStorageItem"` columns, ensures `config."ConfigurationUpdate"."Key"` (`uuid NOT NULL`), migrates JSON `GiftMessage` snapshots defensively (`information_schema.columns` check), and records `20261225024943_GameBaseline` alongside `1.0.9` rows for audit provenance. `SetupService` requires `ConfigurationUpdateState` to report `Initialized`, and `DatabasePreparation` rebuilds only when `Account` count is `0` (refusing destructively when accounts exist).
  - `1.0.9` plug-in JSON compatibility (`eb610cc7`): `LocalizedStringJsonConverter` registered via `JsonConverterRegistry.RegisterConverterIfMissing` in `PlugInLoader` & `PlugInSettings` (kept strict per `BUG-INT-02`), `EscrowCurrencyListJsonConverter` (numeric `0..8` + string + mixed + `null`), `StringOrRawJsonConverter` (`LmsExtraPrize` & `LorenDeepExtraPrize`), and `JsonStringEnumConverter<WorldBossRankBy>` on `WorldBossDefinition.RankBy`.
- **Batch #42 verified locally (`c7932e2e`, zero new EF migrations; full 12-suite green `13,274/0/268`, 0w/0e/0h; pending live PG16 check):**
  - `GiftMessage` upgrade safety & rollback preservation (`7c350373`): `LegacyDatabaseUpgrade` requires exact `Kind == "cash-shop-bought-product-v1"` AND `StorageItemId == rowId` before parsing, and preserves original `"GiftMessage"` text intact for `1.0.9` rollback.
  - `ReferenceHandler.Preserve` wrappers & legacy alias (`c83a2389`): `EscrowCurrencyListJsonConverter` and `PreservedCollectionJsonConverter` (all 9 array/list properties on `S6EventsConfiguration` + nested `S6ExchangeTier.RewardItems`) accept `{"$id":"...","$values":[...]}` alongside plain arrays/`null`; `WorldBossRankByJsonConverter` maps `"Player"` (case-insensitive) to `WorldBossRankBy.Character`.
- **Batch #43 verified locally (`e2f68503`, zero new EF migrations; full 12-suite green `13,276/0/268`, 0w/0e/0h; pending live PG16 check):**
  - Bound gifts preservation (`724861ea`): `GiftItemRegistry.MarkBoundRange` + read-only `LegacyDatabaseUpgrade.LoadBoundGiftSerialsAsync` (`data."GiftItemTag"` where `"IsBound" = true`, defensive `information_schema.columns` check, table untouched for `1.0.9` rollback) hydrated in `RealmHost.RunHostAsync` before `StartServersAsync`.
- **Batch #44 verified cleanly (`e45ce5f6`, zero new EF migrations; full 12-suite green `13,278/0/268`, 0w/0e/0h):**
  - Security & combat hardening (`b8900bad`): `CashShopBoughtProduct.TryReadLegacyGiftMessage` / `SanitizeGiftMessage` enforce exact ordinal `Kind == "cash-shop-bought-product-v1"` AND matching `StorageItemId == item.Id` (leaving unverified/forged JSON untouched as plain text); `BasicMonsterIntelligence` enforces a 10-second no-player-hit cooldown before restoring health on leash (`ResetLastPlayerHit()` on `Monster.OnRevived()`).
- **Batch #45 verified cleanly (`02571ad9`, zero new EF migrations; full 12-suite green `13,309/0/268`, 0w/0e/0h):**
  - Gameplay & durability fixes (`47b6f5b7`, `a5fb6cd7`): `SkillCosts.GetHealthAfterElectricSpike` preserves `>= 1f` HP on party members (preventing `0 < hp < 1` limbo); `FenrirUpgrade.HasColorOption` enforces single color (`Black`/`Blue`/`Gold`, `BUG-ACTIONS-08`); `SimpleItemCraftingHandler.RequiredItemMatches` restricts `+10..+15` upgrades to upgradeable equipment slots (`<= WingsSlot`, rejecting Box of Kundun, rings, seeds, orbs across S6.3/S9/Classic); `ItemExtensions.CanLevelBeUpgraded` rejects Dark Raven for Jewels of Bless/Soul.
- **Batch #46 verified cleanly (`9fa62783`, zero new EF migrations; full 12-suite green `13,336/0/268`, 0w/0e/0h):**
  - Player death & state-machine durability (`9f776c48`, `a957358d`): `Player.ReturnAsync` sets `ChangingMap` before `LeaveMap()`; repeated `ClientReadyAfterMapChangeAsync` clears stale `ChangingMap` (when `_destination is null`); `UpdateStateOfLifeAsync` kills cleanly under leftover `NpcDialogOpened` or stale `ChangingMap`; `PlayerFight` and `Player.ReviveIfDead` reject/recover `<= 0` and non-finite/`NaN` HP on entry, disconnect, and map-move; `AttributeValueExtensions` / `ClientValueExtensions` / `Player.GetWhole` display fractional `0 < HP < 1` as `1` (never `0`) across all 16 audited stats/health wire packets.
- **Batch #47 verified cleanly (`09a91a3f`, zero new EF migrations; full 12-suite green `13,351/0/268`, 0w/0e/0h):**
  - Trade-exit deadlock & Vault/Chaos disconnect durability (`156190f5`, `80c34e67`): `StateMachine.StateChangedAfterRelease` fires `IPlayerStateChangedPlugIn` strictly after releasing `_turn` and `_surroundingTransition` (eliminating `StateMachine._turn` -> `PlayerPersistence._turn` AB-BA deadlock on trade exit and respawn while keeping `MaximumConnectionsPerIpPlugIn` ordering intact); `Player.TrySyncMixBackup(npc)` clears stale pre-mix `BackupInventory` when `OpenedNpc` changed mid-mix; `IsLeaving` guards added to `MoveItemAction`, `ItemCraftAction`, `TryDepositVaultMoney`, and `TryTakeVaultMoney`; post-`await` window/item/state re-validation added in `MoveItemAction` and `ItemCraftAction`.
- **Batch #48 verified cleanly (`3bb70598`, zero new EF migrations; full 12-suite green `13,374/0/268`, 0w/0e/0h):**
  - AutoPlay (`MuHelper`) & Party Bot combat parity (`d05ac964`, `f9fa61f6`): `CombatHandler` keeps current valid live target inside `HuntingRange` (switching early only on `UseSelfDefense` PvP hit via `OfflinePlayer.Opponent` or melee monster within `1–2` tiles vs target `>= 5` tiles & `> 30%` HP); `ItemPickupHandler` defers looting walks while `HP < 35%`; `OfflineParty.GetHumanPartyLeaderInRange` (`<= 14` tiles, same map, non-bot), `Player.RecentAttackTarget` (`10s`), and `BotNavigator`/`CombatHandler` re-anchor and assist human party leaders while keeping solo `OnlyHuntSafeMonsters` and buff/heal priority intact.
- **Batch #49 verified locally (`3915b708`, zero new EF migrations; full 12-suite green `13,383/0/268`, 0w/0e/0h):**
  - Post-upgrade NPC settings recovery & Cash Shop package completeness (`de059ba0`, `893bbcaa`): `PlugInSettings.Create` skips persisting empty/unresolved NPC/item configs when game data is empty, and `PlugInSettingsRepair` runs idempotently before `plugInManager.ReadConfigurations` repairing dangling `$ref` GUIDs, `CrywolfPlugIn.AlwaysVisibleNpcNumbers` (`[406, 407]` incl. Werewolf Quarrel), `NpcTalkPlugInBase` defaults, Doppelganger, Buffer, Teleport, BlessJewel, and ShopCurrencies; `CashShopActions.GetVisiblePackages` filters `!IsForSale`, duplicate sequences, and undeliverable/negative-price packages in `CaptureShownPrices`, and `LegacyDatabaseUpgrade.EnableValidCashShopPackagesAsync` auto-enables valid unique packages when all start `IsForSale = false` (preserving host-curated catalogs and using `COALESCE(..., false)` inside `BOOL_AND`/`BOOL_OR`).
- **Batch #50 verified cleanly (`ea5a70c4`, zero new EF migrations; full 12-suite green `13,398/0/268`, 0w/0e/0h):**
  - Multi-season shared-account login mirror & offline self-defense legality (`2a7b8548`, `ca8abb21`): `SeasonSharedAccounts.MirrorAccountOnLoginAsync` called from `LoginAction.TryLogInAsync` before `findAccount` (password & ticket) creates/refreshes local `Account` fields (`PasswordHash`, `SecurityCode`, `EMail`, `State`, `LanguageIsoCode`, `ChatBanUntil`, coins) and sets `SharedCoinCoordinator.SetBaseline` (missing -> reject; unreachable/error -> fail-closed `ConnectionError`); `OfflinePlayer.OnHitBy(attacker, hit)` ignores `TotalDamage == 0` misses and `DamageAttributes.Reflected` hits, and `GetRecentPlayerAttacker()` enforces `2 * HuntingRange` and `BotPvpRules.IsLegalPvpTarget`.
- **Batch #51 verified cleanly (`47402115`, zero new EF migrations; full 12-suite green `13,404/0/268`, 0w/0e/0h):**
  - Login-mirror ordering, coin baseline accuracy, `-demo` compatibility & all-off Cash Shop preservation (`142ef710`, `67c3dc7a`): `LoginAction.TryLogInWithSharedStoreAsync` authenticates/bans-checks/stops offline session/establishes session before re-reading shared coins & mirroring local `Account` (zero mutation on failed or occupied logins); `SharedCoinCoordinator` sets post-commit baseline from `CoinBalances.Of(account)`; `ISharedAccountStore.IsAuthoritativeForLogin` set `false` for `-demo`/non-PG fallback; `LegacyDatabaseUpgrade.SelectPackagesToEnable` returns `[]` and logs when all Cash Shop packages have `IsForSale == false`.
- **Batch #52 verified cleanly (`acf6d859`, zero new EF migrations; full 12-suite green `13,418/0/268`, 0w/0e/0h):**
  - Character Equipment Inspect & Live Events Timetable (`8f4959d9`, `93161184`): `EquipmentInspectService` (`0..11`, server-enforced `hideEquipment` -> `hidden_by_player` with `Target = null` and `Slots = []`, optional `IHnmoStateStore`, same-realm/same-map `<= 16` tiles, `1 / 2s` rate limit, Classic `0.97d` stripping via `SeasonRegistry`); `EventTimetableQuery` + `TimetableEngine` (UTC ascending, `IsActive` -> `SecondsUntilStart = 0`, wired into existing `F5:32` handler, strict Classic `0.97d` filtering keeping `BloodCastle`, `DevilSquare`, `GoldenInvasion`, `RedDragonInvasion`).
- **Batch #53 landed (zero new EF migrations; pending full 12-suite & Acting Main verification):**
  - `TalkNpcAction` stale-dialog auto-close (`aafd8fbc`): inside the exclusive section after validating distance/realm/window/outlaw checks (and keeping active Trade strictly refused), auto-closes stale `OpenedNpc` via `CloseNpcDialogAction.CloseAsync(player)` (returning any Chaos Machine / crafting items once and flushing deferred saves) before `TryAdvanceFromAsync`.
- **Still intentionally deferred / outside Core:**
  - `GuildMember.LastSeenUtc` (requires an EF schema migration; held under zero-migration rule).
  - Arena SSO ticket issuer service (Action `1` returns `ticket: ""` with localized message until host issuer is wired).
  - `268` environment-gated skips (`172` EF PG, `32` Initialization data, `64` Startup PG/data) require live PostgreSQL / exported game-data bundles.
