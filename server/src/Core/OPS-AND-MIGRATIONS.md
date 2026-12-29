# HNMO Core Operations and Migrations Guide

Operational reference for deploying the four clean-room Core realms, initializing PostgreSQL schemas, validating realm data bundles, configuring Discord notifications, and executing the remaining environment-gated Wave 6 checks. For project inventory see [`README.md`](README.md); for build commands see [`BUILD-AND-TEST.md`](BUILD-AND-TEST.md); for the verified test scorecard see [`READINESS.md`](READINESS.md); for Wave 6 gating status see [`WAVE6-CHECKLIST.md`](WAVE6-CHECKLIST.md).

## 1. Four-Realm Deployment Topology

`HnmoSeasonInstance` (`HNMO.Interfaces`) and `RealmProfile` (`HNMO.Startup`) partition the four realms by database name, listener offset, admin port offset, and log path:

| Realm (`HNMO_SEASON`) | Role | Database (`DatabaseNameFor`) | Game Port Offset (`PortOffset`) | Admin Port Offset (`AdminPortOffset`) | Default Data Version |
|---|---|---|---:|---:|---|
| `s6` | Primary (`IsPrimary == true`) | `hnmo` | `+0` | `+0` | `SeasonSixDataInitialization.Id` |
| `s9` | Secondary | `hnmo_s9` | `+100` | `+1` | `SeasonSixDataInitialization.Id` |
| `arena` | Secondary | `hnmo_arena` | `+200` | `+2` | `SeasonSixDataInitialization.Id` |
| `classic` | Secondary | `hnmo_classic` | `+300` | `+3` | `ClassicDataInitialization.Id` |

- **Database routing:** `ConfigFileDatabaseConnectionStringProvider` keeps `AdminPanelContext` and the primary realm (`s6`) on the shared primary database and maps secondary realms via `HnmoSeasonInstance.DatabaseNameFor`. `HnmoSeasonInstance.SharedDatabaseName` strips the secondary suffix to resolve the shared primary database name.
- **Connection pool scaling:** `ConnectionConfigurator.ShippedPoolSizeFor` distinguishes primary vs secondary pool profiles using `HnmoSeasonInstance.IsPrimary`.
- **Log isolation:** `RealmProfile.GetLogPath` suffixes secondary realm default log paths (`logs/log.txt` → `logs/log-<season>.txt`) so parallel realm processes do not contend on the same file.
- **Embedded Admin Panel (`AdminPanelHostExtensions`):**
  - Opt-in CLI flag: `--with-admin-panel` (`AdminPanelHostExtensions.CommandLineFlag`). Omitting it preserves headless `HostExtensions` behavior.
  - Port binding: when `ASPNETCORE_URLS` is unset, `AdminPanel:BasePort` (env override `AdminPanel__BasePort`) is resolved via `AdminPanelHostExtensions.ResolveAdminPort(basePort, realm)` → loopback `basePort + realm.AdminPortOffset`. Values `<= 0` disable automatic port binding.
  - Explicit URL override: `ASPNETCORE_URLS` overrides `AdminPanel:BasePort` (for example, loopback port `0` during isolated smoke tests).
  - Health probe: `GET /healthz` (`AdminPanelHostExtensions.HealthEndpointPath`) is mapped anonymously and returns `200 OK` JSON `{"status":"ok"}`.
  - Protected endpoints: `WebApplicationExtensions.AddAdminPanel` registers controllers via `AddApplicationPart(typeof(WebApplicationExtensions).Assembly)` and wires `ApiKeyAuthenticationHandler` against `IApiKeyRegistry`.

## 2. PostgreSQL Bootstrap, Locking, and Shared Schema

### 2.1 Advisory Locking (`PostgresBootstrap`)

`PostgresBootstrap.LockAsync` serializes schema bootstrap and restore operations across processes:

- Connects to the `postgres` maintenance database (falling back to the target database only on `InvalidCatalogName`, `InsufficientPrivilege`, or `InvalidAuthorizationSpecification`) so restore operations can safely replace the target database.
- Disables lock wait timeout (`SET lock_timeout = 0`) and acquires a key-scoped lock via `SELECT pg_advisory_lock($1)`, releasing it with `SELECT pg_advisory_unlock($1)` on lease disposal.
- Ensures non-model runtime schema objects including `hnmo.player_feature_state` (with `version`), `hnmo.archived_feature_state`, and lowercase unique indexes `ix_account_login_name_lower`, `ix_character_name_lower`, and `ix_guild_name_lower`.

### 2.2 Raw-SQL Runtime Tables (`SharedRealmSchemaSql` & `ISharedRealmSchemaInitializer`)

`SharedRealmSchemaSql` provides idempotent `CREATE TABLE IF NOT EXISTS` / `CREATE INDEX IF NOT EXISTS` DDL executed inside a single transaction per call. `PostgresSharedRealmSchemaInitializer` implements `ISharedRealmSchemaInitializer` and dispatches by `HnmoSeasonInstance.IsPrimary(season)`:

- **Primary shared database (`EnsureSharedRealmTablesAsync`):**
  - `public.hnmo_login_ticket` (`UNLOGGED`, PK `hash`) — also runnable standalone via `EnsureLoginTicketTableAsync`
  - `data."GiftItemTag"` (PK `"Serial"`)
  - `data."GmCommandLog"` (PK `"Id"`) + index `"IX_GmCommandLog_TimeUtc"` (`DESC`)
  - Six shared Arena / cross-realm tables in `data`: `"HnmoArenaAccount"`, `"HnmoArenaGuildXp"`, `"HnmoArenaSchedule"`, `"HnmoCrossWhisper"`, `"HnmoLicensedLogin"`, `"HnmoOnlinePlayer"`
- **Secondary realm databases (`EnsureRealmFeatureTablesAsync`):**
  - `data."GiftItemTag"`
  - `data."GmCommandLog"` + `"IX_GmCommandLog_TimeUtc"`

### 2.3 Backup and Restore Operational Notes

- `BackupService` exports and restores ZIP archives containing JSON entries prefixed by entity type (accounts optional via `BackupOptions.IncludeAccounts`).
- `InMemoryBackupService` supports export only and throws `NotSupportedException` on restore.
- Before restoring a PostgreSQL realm database, stop realm game listeners, take a fresh backup snapshot, hold the `PostgresBootstrap.LockAsync` advisory lock, restore into a clean target database, then re-run `PostgresSharedRealmSchemaInitializer.EnsureSchemaAsync` before restarting listeners.
- If a restore is interrupted, `IInterruptedRestoreRecovery` / `SetupService.RestoreDatabaseAsync` coordinate recovery hooks before surfacing `InterruptedRestoreException`.

## 3. Realm Data Manifest Verification

Before booting a realm against real assets under `HNMO_GAME_DATA`, verify each realm folder (`s6`, `s9`, `arena`, `classic`):

1. **`RealmDataManifestSerializer`:** parses and validates `manifest.json` (`DefaultFileName`) using strict JSON rules (no comments, trailing commas, or unmapped extra fields).
2. **`DirectoryRealmDataSource`:** enforces `RealmDataValidator.IsSafeRelativePath`, resolves files strictly inside the bundle root, and rejects escaping links/reparse points.
3. **`RealmDataValidator`:** checks supported seasons (`s6`, `s9`, `arena`, `classic`), positive `SchemaVersion`, all required `GameTableSchema.Tables` keys, non-negative row counts, unique `.att` terrain paths, valid 64-char hex SHA-256 checksums, and R0-only localization bundles (`en`, `vi`).
4. **`RealmDataSourceVerifier`:** verifies every declared asset exists, enforces `TerrainFiles.MaximumLength` on terrain entries, and compares computed SHA-256 digests against the manifest.
5. **`TableGameContent.FromRealmDataSource`:** wires table reading and `TerrainFiles` loading from an `IRealmDataSource` (with optional `terrainPrefix`).

For isolated offline testing, `InMemoryRealmDataSource` mirrors safe-path containment, defensive byte copying, and duplicate normalized/case-insensitive key rejection without touching disk.

## 4. Discord Integration Configuration Keys

`DiscordServiceCollectionExtensions.AddDiscordIntegration` registers `DiscordIntegration` as both `IManageableServer` and `IGameEventListener` inside `RealmServices.AddRealm`, coexisting cleanly with `AdminPanelHostExtensions`. Configuration binds to section `Discord` (`DiscordSettings`):

- **`Discord:Language`:** `"en"` or `"vi"` (default `"en"`).
- **`Discord:Webhooks`:** dictionary keyed by `DiscordChannelCategory` (supply values only via deployment secrets or environment overrides — never commit real endpoints).
- **`Discord:DisabledNotifications`:** list of disabled `DiscordChannelCategory` values.
- **`Discord:EventAnnouncingServerIds`:** list of `byte` sub-server IDs allowed to announce events.
- **`Discord:MaximumQueuedMessages`:** per-channel embed queue capacity (clamped to `>= 1`, default `100`).
- **`Discord:UseBot`:** nullable `bool` (`null` auto-enables when `Discord:Bot:Token` is non-whitespace).
- **`Discord:Bot` (`DiscordBotSettings`):**
  - `Token` (secret; inject via environment/secret store only)
  - `GuildId`, `StatusChannelId`, `Channels` (per-category overrides)
  - `LayoutFile`, `CreateScheduledEvents`, `StatusUpdateInterval` (values `<= 0` fall back to 1 minute)
  - `ChatBridge` (`DiscordChatBridgeSettings`): `BindingMode`, `AllowedDiscordServerIds`, `AutoCreateHostedChannels`, `ReadMessages`, `MaximumMessageLength` (clamped `>= 1`), `MaximumMessagesPerMinute` (clamped `>= 1`).

## 5. Runbook: Environment-Gated Test Suites and First Live Run

Always set `HNMO_DEVELOPER_HUB=off` and use `-m:2` on single test projects.

### 5.1 Run All 170 `HNMO_TEST_POSTGRES` + 94 `HNMO_GAME_DATA` Skipped Tests

```powershell
$env:HNMO_DEVELOPER_HUB = 'off'
$env:HNMO_GAME_DATA = '<game-data-root>'
$env:HNMO_TEST_POSTGRES = '<dedicated-postgres-test-connection-string>'

dotnet test server/tests/HNMO.Core.Persistence.Initialization.Tests/HNMO.Core.Persistence.Initialization.Tests.csproj -m:2
dotnet test server/tests/HNMO.Core.Persistence.EntityFramework.Tests/HNMO.Core.Persistence.EntityFramework.Tests.csproj -m:2
dotnet test server/tests/HNMO.Core.Startup.Tests/HNMO.Core.Startup.Tests.csproj -m:2
```

- `HNMO.Core.Persistence.Initialization.Tests`: clears 32 `HNMO_GAME_DATA` skips.
- `HNMO.Core.Persistence.EntityFramework.Tests`: clears 169 `HNMO_TEST_POSTGRES` skips.
- `HNMO.Core.Startup.Tests`: clears 62 `HNMO_GAME_DATA` + 1 `HNMO_TEST_POSTGRES` skips.
- Expected outcome: **0 failed**, **0 warnings**, **0 errors**, **0 environment-gated skips** (the secondary realm-only check in `GameDataTests` skips only on non-primary realms).

### 5.2 First Live Four-Realm Core Execution

1. Verify each realm bundle under `HNMO_GAME_DATA` with `DirectoryRealmDataSource` + `RealmDataSourceVerifier` (zero errors).
2. Confirm PostgreSQL connectivity, take a baseline backup, and ensure `PostgresBootstrap` + `PostgresSharedRealmSchemaInitializer` run cleanly for primary `s6` first, then `s9`, `arena`, and `classic`.
3. Launch primary realm (`s6`) with a non-reserved `AdminPanel:BasePort` (or `AdminPanel__BasePort`):

```powershell
$env:HNMO_DEVELOPER_HUB = 'off'
$env:HNMO_SEASON = 's6'
$env:HNMO_GAME_DATA = '<game-data-root>'
dotnet run --project server/src/Core/Startup/HNMO.Core.Startup.csproj -m:2 -- --with-admin-panel -autostart
```

4. Probe `GET /healthz` (`200 OK`, `{"status":"ok"}`), `GET /login` (`200 OK`), and verify an unauthenticated `POST /api/players/<name>/disconnect` returns `401 Unauthorized`.
5. Launch secondary realms (`s9`, `arena`, `classic`) sequentially with their respective `HNMO_SEASON` values, confirming unique log files (`logs/log-<season>.txt`), independent DB names, and non-overlapping listener/admin ports.
6. Exercise live backup export/restore in a disposable test environment and verify cross-realm shared-table rows (`public.hnmo_login_ticket`, `data."HnmoOnlinePlayer"`, `data."HnmoLicensedLogin"`, `data."HnmoCrossWhisper"`).

### 5.3 Rollback Checklist

1. Stop secondary realms first (`classic`, `arena`, `s9`), then primary (`s6`), so game servers flush player departures before shared servers stop.
2. Preserve all realm logs (`logs/log*.txt`) and capture the latest backup archive before making changes.
3. Restore the pre-cutover PostgreSQL backup under the `PostgresBootstrap.LockAsync` advisory lock if schema or data state must be reverted.
4. Confirm `GET /healthz` returns `200 OK` and verify player login and Admin Panel RBAC after rollback.
