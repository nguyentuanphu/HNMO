# HNMO Core Wave 6 Readiness Checklist

Concise tracking checklist for Wave 6 parity, live verification, and owner decisions at `core/integration-check` (`ac4303fb`). Detailed evidence and runbooks live in [`READINESS.md`](READINESS.md), [`BUILD-AND-TEST.md`](BUILD-AND-TEST.md), and [`OPS-AND-MIGRATIONS.md`](OPS-AND-MIGRATIONS.md).

## (a) Done and Verified in Core (`ac4303fb`)

- [x] **Standalone solution:** `server/src/HNMO.Core.sln` — 50 `.csproj` projects (31 `src/` + 19 `tests/`).
- [x] **All 8 subsystems of the `22 Dec` Core parity spec complete across Chunks 1–5** (including Item End Time & Timed Items, Chunks 2–5, and `FileHnmoStateStore` backup fix `b204220b`).
- [x] **19/19 Core test suites green:** **13,756 passed, 0 failed, 264 env-gated skipped** (`14,020` total), including `HNMO.Core.GameLogic.Tests` (7,423/0/0, 0 hangs), `HNMO.Core.GameServer.Tests` (1,517/0/0), `HNMO.Core.DataModel.Tests` (911/0/0), `HNMO.Core.Persistence.Tests` (885/0/0), `HNMO.Core.Discord.Tests` (66/0/0), `HNMO.Core.Persistence.Initialization.Tests` (283/0/32), `HNMO.Core.Persistence.EntityFramework.Tests` (441/0/169), `HNMO.Core.Startup.Tests` (257/0/63), `HNMO.Core.Interfaces.Tests` (243/0/0), and `HNMO.Core.Web.Tests` (188/0/0).
- [x] **Build and package hygiene:** **0 warnings, 0 errors, 0 vulnerable packages** on verified test graphs (`HNMO.Core.Web.Tests`, `HNMO.Core.Startup.Tests`).
- [x] **Packet contract parity:** `PacketGenerator` / `Packets` audit clean (705 catalog + 1 raw extension = 706 packets, 0 legacy XML/XSD, 19 generated `.g.cs` files, 749/749 `HNMO.Core.Packets.Tests` passing).
- [x] **Embedded Admin Panel seam:** `--with-admin-panel`, `AdminPanel:BasePort` / `ASPNETCORE_URLS`, `GET /healthz`, `AddApplicationPart` API controller discovery, `IApiKeyRegistry` DI seam in `ApiKeyAuthenticationHandler`, RBAC E2E tests (`401` / `403` / `200` / `404`), and `DiscordIntegration` coexistence verified on ephemeral loopback port `0`.
- [x] **Persistence & RealmData offline parity:** `SharedRealmSchemaSql`, `ISharedRealmSchemaInitializer`, `RealmDataManifestSerializer`, `DirectoryRealmDataSource`, `InMemoryRealmDataSource` (with duplicate normalized-key rejection), `RealmDataValidator`, `RealmDataSourceVerifier`, and `TableGameContent.FromRealmDataSource` verified across all 4 realms (`s6`, `s9`, `arena`, `classic`).
- [x] **Read-only source hygiene audit (`d06a3644`):** 4,168 `.cs`/`.razor` + 50 project/config files scanned — 0 unfinished stubs, 0 `FIXME`/`XXX`, 0 `Thread.Sleep`, 0 `async void`, 0 `Console.Write`/`Debug.Write` in production libs, 0 hardcoded local paths, 0 private IPs, 0 legacy sidecar references, 1 `TODO`, 600 `UNCONFIRMED` remarks catalogued.
- [x] **Docs hygiene:** `README.md`, `BUILD-AND-TEST.md`, `READINESS.md`, `OPS-AND-MIGRATIONS.md`, and `WAVE6-CHECKLIST.md` sanitized (0 local paths, 0 URLs, 0 secrets, 0 legacy sidecar terms).
- [x] **Resolved minor follow-ups (`d04dd036`):** Discord webhook segment validation, Discord embed total-length clamping, and `RealmTelemetrySnapshotBuilder._previous` `OrdinalIgnoreCase` realm-key comparison.
- [x] **Resolved owner decisions (`80a7ebdb`, `c7681378`, `3a30485c`, `7cefab2f`):**
  - `D3` decided: keep existing host data, `1.0.9` upgrade floor (migration code held until post-`1.0.9` spec; preserve IDs and unknown data).
  - 8 non-`GameLogic` `UNCONFIRMED` remarks closed (No. 1–7 Option A with No. 4 `GameServer <id>` fallback & No. 7 default-only note; No. 8 Option B `RealmAdmission` implemented).
  - 4 `ItemExtensions` stack overloads approved + 3 rules implemented (`14/29`, `14/101`, `14/110`, `>= definition.Durability`, `Durability > 1` keeps limit); Item End Time & Timed Items implemented (`7cefab2f`).
  - `CashShopCatalogCheck.cs:19` `TODO` retired via `AdminPanelRealmContext(SeasonKey)`.
  - `befdfb13` split: `Q6` and corrected `OQ-4` merged (`80a7ebdb`).

## (b) Pending Real PostgreSQL and Game-Data Environment

- [ ] **Environment note:** PostgreSQL / Docker unavailable here — run **170 `HNMO_TEST_POSTGRES`** gated tests (`169` in `HNMO.Core.Persistence.EntityFramework.Tests` + `1` in `HNMO.Core.Startup.Tests`) on a throwaway PostgreSQL instance.
- [ ] Run **94 `HNMO_GAME_DATA`** gated tests (`32` in `HNMO.Core.Persistence.Initialization.Tests` + `62` in `HNMO.Core.Startup.Tests`) once exported `s6`, `s9`, `arena`, and `classic` data bundles are available.
- [ ] Validate all 4 real realm folders via `DirectoryRealmDataSource` + `RealmDataSourceVerifier`.
- [ ] Complete first live 4-realm boot (`s6` primary + `s9`, `arena`, `classic` secondary) with `PostgresBootstrap` + `PostgresSharedRealmSchemaInitializer`.
- [ ] Verify live shared-coin recovery, cross-realm tables (`public.hnmo_login_ticket`, `data."HnmoOnlinePlayer"`, `data."HnmoLicensedLogin"`, `data."HnmoCrossWhisper"`), and backup/restore + rollback drill.

## (c) Pending Owner / Maintainer Decisions

- [ ] Decide merge/disposition of remaining parked **`befdfb13` items (`OQ-5`, `OQ-6`, `OQ-7`)** after live PostgreSQL verification.
- [ ] `D3` `1.0.9 -> 1.1` migration (held until post-`1.0.9` spec).
- [ ] Host-layer boundary items kept outside Core (see `READINESS.md` Chunk 5 Host-Layer Boundary Notes).
- [x] Restored and refined all 4 previously paused seams (Batch #31–#32, PG16-verified clean on `fd5e9225`; opt-in `Enabled = false` and unwired pending live thresholds/wiring):
  - Price-band evaluator & capability-lease verifier (`IPriceBandEvaluator`, `ICapabilityLeaseVerifier`, `3f3c0749`; `BelowBandPercent = 98m` awaiting decision)
  - Bounded boss contribution tracker & skill cooldown guard (`IBossContributionTracker`, `ISkillCooldownGuard`, `3f3c0749`)
- [ ] Non-Core Wave 6 handoffs (owned outside Core): **`W6-D3`**, **`W6-D4`**, **`W6-D6`**, and `client/web/tools/generate-packets.mjs`.
- [ ] Remaining minor note: `CacheAwareRepositoryProvider.cs:36` inline `EnsureCachesAsync().AsTask().GetAwaiter().GetResult()` (awaits already use `ConfigureAwait(false)`).
