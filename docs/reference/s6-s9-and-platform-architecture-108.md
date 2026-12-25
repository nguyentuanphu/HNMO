# Season 6.3, Season 9, Arena, Gateway & Platform Architecture (`1.0.8`)

- **Scope Audited:** Cross-realm runtime topology, Web Bridge & Gateway, Dapr S3 split, transactional persistence & recovery, security shield & native integrity/signing, and platform/commercial controls audited against `origin/main` (`03c09cc71`) alongside the `1.0.8` feature/hardening tracks (`Classic 0.97d`, `Feature-Gate Core`, `Capacity/Addon`, `Shield Hardening`, `Setup Wizard`, `Native Security Prep`, `Langs/Dapr S3`, and `Mobile Shell Parity`).
- **Companion References:** [server-core-architecture.md](server-core-architecture.md) (containers, pipelines/crypto, EF Core source generation) and [classic-097d-architecture.md](classic-097d-architecture.md) (`0.75`/`0.95d`/`0.97d` realm, `ClassicRules`, `F5 58`/`F5 59`, and Classic theme parity).

---

## 1. Server, Realm, Gateway & Dapr Topology

### 1.1 Multi-Realm Server Matrix
Core server hosts (`server/src/Startup/Program.cs`, `server/src/Interfaces/HnmoSeasonInstance.cs`) orchestrate `ConnectServer` (`ConnectServerContainer`), `LoginServer`, `ChatServer` (`ChatServerContainer`), `GuildServer`, `FriendServer`, and per-realm `GameServer` instances (`GameServerContainer` wiring `InMemoryEventPublisher`, `InProcessMapHostLocator`, `MulticastConnectionServerStateObserver`, and `GameServerRestartException`):

| Realm Key | Role | Port Offset / Default Endpoints | Database & State Dir | AdminPanel Port | Baseline Status |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `s6` | Season 6.3 primary | `+0` (`44405` desktop, `44406` web game) | Primary `<db>` (default `hnmo`), `save/` | `8095` (`+0`) | `origin/main` |
| `s9` | Season 9 realm | `+100` | `<db>_s9`, `save/s9/` | `8096` (`+1`) | `origin/main` |
| `arena` | Shared Arena realm | `+200` | `<db>_arena`, `save/arena/` | `8097` (`+2`) | `origin/main` |
| `classic` | Classic `0.97d` realm | `+300` (`HnmoSeasonInstance.ClassicPortOffset = 300`, `44706` web fallback via `FallbackSeasonPort`) | `<db>_classic`, `save/classic/` | `8098` (`+3`) | `ClassicPortOffset`, `ClientDownloadPage`, `Portal.CanonicalRealms`, `WebsiteController`, & `WebsitePrefixMiddleware` on `origin/main`; full runtime in Classic `0.97d` track |

### 1.2 Web Bridge & Gateway (`client/web/bridge/`)
- **`Portal` (`client/web/bridge/Portal.cs`):** Serves `/portal/*` player/account endpoints under `WebsiteSessions` authentication and separate `per-visitor` vs `authPolicy` rate limiters. `origin/main` (`03c09cc71`) routes `s6`/`s9`/`arena` via `ResolveSeasonApiBase` and maintains `CanonicalRealms` (`s6`, `s9`, `arena`, `classic`) + cached launcher info fallback (`_lastGoodLauncherInfo`, `TryBuildFallbackLauncherInfoJson(RealmReadiness)`); the Classic `0.97d` track extends `ResolveSeasonApiBase` via `TryResolveSeasonBaseUrl` to route `classic` portal requests. (`WebsiteController.cs` on `origin/main` also emits canonical `s6`/`s9`/`arena`/`classic` entries and tree-walked `ReadAppVersion`.)
- **`/relay` WebSocket Proxy (`client/web/bridge/RelayRouting.cs`, `Program.cs`):** Validates browser origins via `TailscaleHelper.IsRelayOriginAllowed`, selects downstream TCP endpoints via `RelayRouting.Decide` (`IRelayEndpointLookup` / `RealmEndpointCatalog`), refuses loopback/disallowed `RelayPorts`, forwards client IP metadata via `ProxyHeader.BridgePortFor`, and enforces `VisitorLimits.TryOpen`.
- **`ControlEndpoints` & `AdminGateway` (`client/web/bridge/ControlEndpoints.cs`, `AdminGateway.cs`):** Exposes `/api/control/*` (realm start/stop/restart, operations, host-window, backup/restore/snapshots, update, tunnel, setup, `HostRestartCountdown`), `/api/client-update/*` (`ClientUpdateService`: immutable client update generations with `RetainedGenerations = 3` and Ed25519 manifest signing), and `<adminPath>/<season>/...` reverse-proxying with `X-HNMO-Website-Prefix`.
- **Host Updater (`client/web/bridge/Updater.cs`, `UpdateTrust.cs`):** `HnmoUpdater` verifies `manifest.json` + `manifest.json.sig` with Ed25519 (`UpdateTrust`, refusing unsigned packages on `official` channel), resolves the host target via `CurrentHostTarget()` (`win-x64`, `macos`, `linux-arm64`, `linux-x64`), executes `--apply-update` with backup & rollback, and blocks updates with HTTP `409` (`isRestoreBlocked`) while a database restore is active.
- **Developer Hub Link (`client/web/bridge/HubLinkService.cs`):** Implements PKCE `S256` host linking (`SessionLifetime = 30m`, `MaxPendingSessions = 16`, `MaxConsumedReplayEntries = 256`), persists credentials in `save/developer-hub.json`, checks online directory/link state via `GetStatusAndSyncFolderIfOnlineAsync`, and exposes `/api/control/hub-link/{status,start,poll,complete,refresh,unlink}`.

### 1.3 Dapr S3 Service Split (`server/src/HNMO.Dapr.sln`)
- `server/src/HNMO.Dapr.sln` isolates Dapr hosts (`HNMO.CentralServer.Host`, `HNMO.GameServer.Host`, `HNMO.AdminPanel.Host`, `HNMO.Discord.Host`, `HNMO.Dapr.Common`, `HNMO.ServerClients` plus shared core/persistence/web assemblies), keeping monolith `Startup`, `ClientLauncher`, and monolith test suites out of the Dapr build graph.
- The `1.0.8` S3/localization follow-up splits Dapr verification into `server/tests/HNMO.Dapr.Tests/` and introduces `server/src/PublishSatellitePruning.targets` to prune published satellite resource assemblies to supported cultures (`en`/`vi`).
- Internal Dapr endpoints verify `dapr-api-token` against `APP_API_TOKEN` via `DaprAppTokenAuthorizationFilter` (`server/src/Dapr/GameServer.Host/DaprAppTokenAuthorizationFilter.cs`) on `origin/main`, upgraded to fixed-time SHA-256 comparison in `DaprInternalTokenAuthorizationFilter` (`server/src/Dapr/Common/DaprInternalTokenAuthorizationFilter.cs`) on the shield-hardening track.

---

## 2. Core Risk/Stability & Transactional Architecture

| Component | Location | Safety / Transactional Mechanism | Key Constants & Failure Behavior |
| :--- | :--- | :--- | :--- |
| **`AssetOperationCommitter`** | `server/src/GameLogic/AssetOperationCommitter.cs` | Durable asset-op receipt commit with SHA-256 `PayloadHash` and isolated `TryReadReceiptAsync` context | `OutcomeReadAttempts = 6`, `OutcomeReadDelay = 2s`, `UncertainLimit = 15m`; `IsUncertain` cleared via `ClearUncertainAtLogin`; `MarkOutcomeLost` and `IsEscrowOrMarket` uncertain outcomes invoke `Player.DisconnectWithoutSave` |
| **`SharedCoinCoordinator`** | `server/src/GameLogic/Seasons/SharedCoinCoordinator.cs`, `server/src/Persistence/SharedCoinCoordination.cs` | PostgreSQL 2PC via `PREPARE TRANSACTION` keyed by `SharedCoinGid` (`hnmo:<realm>:<operationId:N>`) | `ExecuteAsync` returns `{ Refused, AlreadyCommitted, Conflict, Committed, CanonicalCommitDeferred }`; `RecoverAsync` serializes orphan recovery with per-realm `RecoveryGates` + `TryAcquireRecoveryLockAsync` (`SharedCoinGid.RecoveryLockKey`) |
| **`SeasonSharedAccounts`** | `server/src/GameLogic/Seasons/SeasonSharedAccounts.cs` | Shared account & coin mirroring with per-realm `ItemStorage` vaults and `Baselines` | Per-login `SyncLocks` coordinate `MirrorAsync`, `TrySyncCoinsAsync`, `UndoCoinSyncAsync`, and `SaveWithCoordinatedCoinsAsync` |
| **`VipStateStore` & `VipPlugIn`** | `server/src/GameLogic/PlugIns/Vip/VipStateStore.cs`, `VipRules.cs`, `VipPlugIn.cs`, `HnmoStateStore.cs` | Persists `"vip"` section in `HnmoStateStore` (`hnmo-state.json`) with `KnownAccountIds` & idempotent `paymentId` ledger | Fail-closed `InvalidDataException` on corrupt `"vip"` state; `VipPlugIn` (`IDisabledByDefault`) serializes via `RunPersistenceExclusiveAsync` and guards `VipWallet.HasUnconfirmed` |
| **`DatabaseRestoreCoordinator`** | `client/web/bridge/DatabaseRestoreCoordinator.cs` | Allowlisted multi-DB discovery, SQL section splitting/inspection, and transactional DB + save restore with rollback | `AllowedDatabaseNames = { hnmo, hnmo_s9, hnmo_arena, hnmo_classic, classic }`, `IsSafeDatabaseIdentifier`, `DiscoverHnmoDatabasesAsync`, `SplitDatabaseDumpSections`, `InspectDumpSectionsAsync`, `ExecuteBackupRestoreAfterStopAsync` |
| **`GameLauncher`** | `client/web/bridge/GameLauncher.cs` | Ordered async lock hierarchy (`_lifecycleLock` -> `DatabaseRestoreLock`, plus `_databaseStartLock`) and per-realm PID/intent tracking | `DatabaseStartTimeout = 10m`, `DatabaseStopTimeout = 5m`, `SecondaryStartTimeout = 10m`, `GracefulStopTimeout = 5s`; `SecondaryPidFile`, `_primaryIntentionalStop` vs `_intentionalStop`, `StopAllReport` / `ShutdownOutcome` |

---

## 3. Security Shield & Native Security Architecture

### 3.1 Web Bridge Shield (`origin/main 03c09cc71`)
- **`BridgeRateLimiter` (`client/web/bridge/BridgeRateLimiter.cs`):** Enforces fixed/chained HTTP limits returning HTTP `429`: `per-visitor = 120/min`, `relay-upgrade = 120/min`, `website-read = 240/min`, `LoopbackLimitPerMinute = 3000`, and `auth-strict` combining `AuthPerAccountLimitPerMinute = 12` with `AuthSharedNatIpLimitPerMinute = 120` (NAT) or `AuthAnonymousIpLimitPerMinute = 60` (anonymous).
- **`AccountGuessGuard` (`client/web/bridge/AccountGuessGuard.cs`):** Blocks credential stuffing after `MaximumFailures = 10` within `Window = 15m` for `LockTime = 15m` (bounded cache `MaximumTrackedEntries = 10_000`), inspecting `POST` login payloads with a bounded `65_536`-byte reader before returning HTTP `413`.
- **`VisitorLimits` (`client/web/bridge/VisitorLimits.cs`):** Enforces per-visitor `/relay` WebSocket quotas: `ConnectionsPerAddress = 6`, `NewConnectionsPerMinute = 30`, `PacketsPerSecond = 60`, `PacketBurst = 200` (loopback exempt).

### 3.2 Core Transport, Packet Flood & Edge Hardening
- **`PreAuthIpGate` (`server/src/Network/PreAuthIpGate.cs`, `PreAuthGateOptions.cs`):** Pre-auth TCP admission & strike isolation (`DefaultMaxConcurrentPerIp = 64`, `DefaultBurstPerIp = 48`, `DefaultReplenishPerSecond = 12.0`, `DefaultConnectionRateBurst = 60`, `DefaultConnectionRateReplenishPerSecond = 30.0`, `DefaultMalformedStrikeThreshold = 5`, `DefaultMalformedIpStrikeThreshold = 25`, `DefaultBanDuration = 2m`, `DefaultMaxTrackedEntries = 50_000`, CIDR/loopback exemptions).
- **`HnmoPacketRateLimiter` (`server/src/GameServer/MessageHandler/HnmoPacketRateLimiter.cs`):** In-session packet flood limiter (`Burst = 40`, `PerSecond = 20`).
- **`1.0.8` Shield-Hardening Additions:**
  - `PreAuthGateOptions`: `DefaultAuthenticatedConnectionRateBurst = 500` (`250.0` replenish/s) separating authenticated session throughput from unauthenticated pre-auth ceilings.
  - `Listener` (`server/src/Network/Listener.cs`): Bounded pre-auth socket backlog and handshake queue (`DefaultBacklog = 512`, `DefaultMaxPendingHandshakes = 256`).
  - `AdminPanelEdgeProtection` (`server/src/Web/AdminPanel/Services/AdminPanelEdgeProtection.cs`) & `AdminMcpExtensions` (`server/src/Web/AdminPanel.Mcp/AdminMcpExtensions.cs`): Configures Kestrel edge ceilings (`32 MiB` max request body, `1000` concurrent TCP connections, `500` upgraded connections, `15s` request header timeout, `240 B/s` minimum request body data rate), fixed-window per-IP rate limiting, and the `"HNMO.Mcp"` MCP rate policy.

### 3.3 Native Security, Obfuscar & Ed25519 Manifest Signing
- **`NativeSecurityBridge` & `StartupIntegrityGate` (`server/src/Security/HNMO.Security.Core/NativeSecurityBridge.cs`, `HNMO.Security.Native.csproj`, `server/src/Startup/StartupIntegrityGate.cs`):**
  - Bridges managed startup checks to NativeAOT `HNMO.Security.Native` (`hnmo_security_abi_version`, `hnmo_verify_ed25519_pem`, `hnmo_verify_manifest_v1`, `hnmo_validate_build_stamp`) with a managed `Ed25519Verifier` fallback.
  - `StartupIntegrityGate` caps a build with changed files, a wrong signature, manifest or stamp to `10` players and refuses only changed credit files (since `1.0.9`); the `1.0.8` native-security-prep track adds `ParseRequireNative` / `HNMO_REQUIRE_NATIVE` to disallow managed fallback when native enforcement is required.
- **Key Isolation (`server/src/Integrity/IntegrityVerifier.cs`):** Enforces domain-separated Ed25519 public keys across subsystems (`integrity-pub.pem`, `licence-pub.pem`, `hub-link-pub.pem`, `admin-auth-pub.pem`, `release-pub.pem`, `hvr-pub.pem`, `legacy-build-pub.pem`).
- **Obfuscar & Manifest Signing (`HnmoObfuscar.targets`, `run-obfuscar.mjs`, `client/web/tools/hnmo/PROTECTION.md`, `client/web/tools/hnmo/obfuscar.xml.in`):** Release builds apply `4` `.xml.in` Obfuscar configurations (`HideStrings`, `SuppressIldasm`, `KeepPublicApi`, `HidePrivateApi`, keeping `skipFields="true"` on `HNMO.GameLogic.dll`), then sign `HNMO.integrity.json` / `.sig` (alongside Ed25519-signed `manifest.json` / `.sig` in `Updater` and `ClientUpdateService`).

---

## 4. Platform, Commercial Model, Setup & Client Parity

### 4.1 Free Player Cap & Capacity / Commercial Add-ons
- **Online Cap & Grace (`server/src/GameLogic/LicensedPlayerLimit.cs`, `DeveloperHub.cs`):** Unlicensed / free deployments enforce `DefaultMaximum = 10` online players across all running realms synchronized via `ArenaShared.Current` (`PublishLicensed` 30s heartbeat), with `DeveloperHub.HubOfflineGraceDays = 14` days of hub-offline tolerance for paid plans and folder concurrency accounting (`FolderSeat`, `DefaultFolders = 1`, `MaximumFolders = 50`, `FolderSeat.IsBlocked`).
- **Commercial Packages (`server/src/GameLogic/HubLicencePackage.cs`):** Represents `Kind` (`plan` | `trial` | `addon`), commercial add-on scopes (`players`, `upgrade`, `move`, `second-machine`, `folders`), feature toggle flags (`Features`, `HasDisabledFeature`, `HasKilledFeature`), and billing adapters (`Stripe`, `PayOs`, VietQR `Bank`).

### 4.2 `47`-ID `FeaturePolicyMap` & Dual-Layer Gating (`1.0.8` Feature-Gate Tracks)
- **Catalog (`server/src/GameLogic/PlugIns/FeaturePolicyMap.cs`):** Organizes `7` top-level feature groups (`payments-vip`, `ultimate-autoplay`, `studio-content`, `scale-bots`, `enterprise-security`, `whitelabel-classic`, `directory`) and `47` sub-feature IDs (`54` canonical IDs in `AllCanonicalFeatureIds`).
- **Layer 1 (`SignedFeaturePolicyEvaluator`, `server/src/Integrity/SignedFeaturePolicyEvaluator.cs`, `SecurityLicenseParser`):** Preserves free features when unlinked (`Missing`), retains verified kill-switches while clearing `EnabledFeatures` when `Expired`, and fails closed (keeping last verified kills) on tampered or stale-revision tokens.
- **Layer 2 (`HubFeatureGate`, `server/src/GameLogic/HubFeatureGate.cs`, `FeatureGateActionFilter`):** Combines signed policy with disable-only `hostFeaturePauses` in `save/hnmo-state.json`, maps AdminPanel routes/operations via `RequiresHubFeatureAttribute`, and enforces fail-closed Hub directory checks on `directory:listing` and `directory:join-links` inside `DeveloperHub.SyncDirectoryAsync`.

### 4.3 `SetupWizard` & `SeasonAdmissionService` (`1.0.8` Setup-Wizard Track)
- **`ISetupWizardService` & `/finish-setup` (`server/src/Web/AdminPanel/Services/ISetupWizardService.cs`, `SetupWizardService.cs`, `Pages/FinishSetup.razor`):** Guides new hosts after admin login through `5` steps:
  1. Brand & Identity
  2. Public Address & SMTP (with test send verification)
  3. Hub PKCE Link + Active Seasons + optional Player Google OAuth
  4. Payments / VietQR / VIP
  5. Checklist with complete/skip/resume persistence
- **`SeasonAdmissionService` (`server/src/Integrity/SeasonAdmissionService.cs`):** Enforces `UnlinkedMaxSeasons = 1` vs `LinkedMaxSeasons = 4` (with `arena` requiring one other season: `s6`, `s9`, or `classic`), while preserving grandfathered multi-realm host configurations.

### 4.4 Website Themes, `?season=`, AdminPanel EN/VI & Mobile Shell Parity
- **Multi-Theme Website & `?season=` (`origin/main`):**
  - `client/web/src/websiteTheme.ts`, `websiteThemeEntry.ts`, and `ClientDownloadPage.cs` (`AllowedThemes`) expose `6` themes: `WEBSITE_THEMES = ['classic', 'azure', 'ember', 'jade', 'violet', 'parchment']`.
  - `client/web/src/launchSeason.ts` (`parseLaunchSeason`, `appendSeasonToUrl`, `isPerSeasonPortalRequest`) propagates `?season=s6|s9|classic|arena` across web game, portal, and client downloads; `client/web/src/main.ts` maps `RealmMetadataKey` and `websiteDataUrlForRealm`.
- **AdminPanel EN/VI & Scope UI:** `server/src/Web/AdminPanel/WebApplicationExtensions.cs` configures `supportedCultures = ["en", "vi"]`, `WebsitePrefixMiddleware` resolves realm prefixes `(/(classic|s9|arena))?$`, and `AdminNavScopeBadge` / `CashShopCatalogCheck.IsClassic097dConfiguration` surface realm/version constraints.
- **Mobile Landscape HUD & Native Shell Parity (`1.0.8` Classic & Mobile-Shell Tracks):**
  - Web touch/HUD layer (`client/web/src/ui/mobileHud.ts`, `touchControls.ts`) switches to compact landscape controls and hides the `7` `CLASSIC_EXCLUDED_MENU_EVENTS` in Classic `0.97d`.
  - Android (`mobile/android/app/src/main/java/au/hnmo/mobile/MainActivity.kt`) locks phones (`smallestScreenWidthDp < 600`) to `SCREEN_ORIENTATION_SENSOR_LANDSCAPE` while allowing tablets (`>= 600`) full rotation.
  - iOS (`mobile/ios/App/App/HnmoBridgeViewController.swift`) locks `.phone` to `.landscape` (vs `.all`), supports `refreshUserScripts`, provides `exitApp` / `confirm` haptics, and keeps `mobileBridge.ts` parity enforced by `mobile/tests/mobile-shell-parity.test.mjs`.
