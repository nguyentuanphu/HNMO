# HNMO Core Wave 6 Readiness Checklist

Concise tracking checklist for Wave 6 parity, live verification, and owner decisions at `core/integration-check` (`2abed211`). Detailed evidence and runbooks live in [`READINESS.md`](READINESS.md), [`BUILD-AND-TEST.md`](BUILD-AND-TEST.md), and [`OPS-AND-MIGRATIONS.md`](OPS-AND-MIGRATIONS.md).

## (a) Done and Verified in Core (`2abed211`)

- [x] **Standalone solution:** `server/src/HNMO.Core.sln` — 50 `.csproj` projects (31 `src/` + 19 `tests/`).
- [x] **19/19 Core test suites green:** **13,636 passed, 0 failed, 264 env-gated skipped** (`13,900` total), including `HNMO.Core.GameLogic.Tests` (7,363/0/0, 0 hangs), `HNMO.Core.GameServer.Tests` (1,517/0/0), `HNMO.Core.Discord.Tests` (66/0/0), `HNMO.Core.Persistence.Initialization.Tests` (281/0/32), `HNMO.Core.Persistence.EntityFramework.Tests` (435/0/169), and `HNMO.Core.Web.Tests` (162/0/0).
- [x] **Build and package hygiene:** **0 warnings, 0 errors, 0 vulnerable packages** on verified test graphs (`HNMO.Core.Web.Tests`, `HNMO.Core.Startup.Tests`).
- [x] **Packet contract parity:** `PacketGenerator` / `Packets` audit clean (705 catalog + 1 raw extension = 706 packets, 0 legacy XML/XSD, 19 generated `.g.cs` files, 749/749 `HNMO.Core.Packets.Tests` passing).
- [x] **Embedded Admin Panel seam:** `--with-admin-panel`, `AdminPanel:BasePort` / `ASPNETCORE_URLS`, `GET /healthz`, `AddApplicationPart` API controller discovery, `IApiKeyRegistry` DI seam in `ApiKeyAuthenticationHandler`, RBAC E2E tests (`401` / `403` / `200` / `404`), and `DiscordIntegration` coexistence verified on ephemeral loopback port `0`.
- [x] **Persistence & RealmData offline parity:** `SharedRealmSchemaSql`, `ISharedRealmSchemaInitializer`, `RealmDataManifestSerializer`, `DirectoryRealmDataSource`, `InMemoryRealmDataSource` (with duplicate normalized-key rejection), `RealmDataValidator`, `RealmDataSourceVerifier`, and `TableGameContent.FromRealmDataSource` verified across all 4 realms (`s6`, `s9`, `arena`, `classic`).
- [x] **Read-only source hygiene audit (`d06a3644`):** 4,168 `.cs`/`.razor` + 50 project/config files scanned — 0 unfinished stubs, 0 `FIXME`/`XXX`, 0 `Thread.Sleep`, 0 `async void`, 0 `Console.Write`/`Debug.Write` in production libs, 0 hardcoded local paths, 0 private IPs, 0 legacy sidecar references, 1 `TODO`, 600 `UNCONFIRMED` remarks catalogued.
- [x] **Docs hygiene:** `README.md`, `BUILD-AND-TEST.md`, `READINESS.md`, `OPS-AND-MIGRATIONS.md`, and `WAVE6-CHECKLIST.md` sanitized (0 local paths, 0 URLs, 0 secrets, 0 legacy sidecar terms).
- [x] **Resolved minor follow-ups (`d04dd036`):** Discord webhook segment validation, Discord embed total-length clamping, and `RealmTelemetrySnapshotBuilder._previous` `OrdinalIgnoreCase` realm-key comparison.

## (b) Pending Real PostgreSQL and Game-Data Environment

- [ ] Execute **170 `HNMO_TEST_POSTGRES`** gated tests (`169` in `HNMO.Core.Persistence.EntityFramework.Tests` + `1` in `HNMO.Core.Startup.Tests`) against a dedicated PostgreSQL test database.
- [ ] Execute **94 `HNMO_GAME_DATA`** gated tests (`32` in `HNMO.Core.Persistence.Initialization.Tests` + `62` in `HNMO.Core.Startup.Tests`) against real `s6`, `s9`, `arena`, and `classic` data bundles.
- [ ] Validate all 4 real realm folders via `DirectoryRealmDataSource` + `RealmDataSourceVerifier`.
- [ ] Complete first live 4-realm boot (`s6` primary + `s9`, `arena`, `classic` secondary) with `PostgresBootstrap` + `PostgresSharedRealmSchemaInitializer`.
- [ ] Verify live shared-coin recovery, cross-realm tables (`public.hnmo_login_ticket`, `data."HnmoOnlinePlayer"`, `data."HnmoLicensedLogin"`, `data."HnmoCrossWhisper"`), and backup/restore + rollback drill.

## (c) Pending Owner / Maintainer Decisions

- [ ] **`D3` release gate** confirmation after live PostgreSQL and game-data runs pass.
- [ ] Review the **4 `ItemExtensions` `int? stackLimitOverride` catalog overloads**.
- [ ] Decide merge/disposition of parked **`core/persistence-updates-hardening-194` (`befdfb13`)** covering `PlayerContext`, `DataUpdateService`, `UpdatePlugInBase`, and feature-state version checks (`Q6`, `OQ-4..7`).
- [ ] Decide timing/specs for paused seams reverted from `core/integration-check`:
  - Price-band evaluator & capability-lease verifier (`core/economy-lease-seams-197`, `fc6403c3`, reverted by `96979cd8`)
  - Bounded boss contribution tracker & skill cooldown guard (`core/seams-boss-cooldown-195`, `c72980d5`, reverted by `5de92935`)
- [ ] Complete non-Core Wave 6 handoffs: **`W6-D3`**, **`W6-D4`**, **`W6-D6`**.
- [ ] Regenerate/verify web packet consumer (`client/web/tools/generate-packets.mjs`) against `PacketGenerator` web descriptors.
- [ ] Triage remaining minor non-blocking hygiene follow-ups: `CashShopCatalogCheck.cs:19` `TODO` (needs realm-config flag decision) and `CacheAwareRepositoryProvider.cs:36` inline `EnsureCachesAsync().AsTask().GetAwaiter().GetResult()` note (awaits already use `ConfigureAwait(false)`).
