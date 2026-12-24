# HNMO Server Core & Persistence Architecture

- **Scope Audited:** Server runtime topologies (`server/src/Startup/Program.cs` vs `server/src/HNMO.Dapr.sln`), startup integrity & licensing gates, core server containers (`ConnectServer`, `LoginServer`, `ChatServer`, `GuildServer`, `FriendServer`, `GameServer`), `System.IO.Pipelines` transport/cryptography, `#682` (`AL-9`) reliability & Layer-4 DoS hardening, EF Core source-generated persistence, and multi-season PostgreSQL coordination against `origin/main` (`03c09cc71`) with `Classic` and `1.0.8` hardening track notes where noted. See also [s6-s9-and-platform-architecture-108.md](s6-s9-and-platform-architecture-108.md) for Gateway/Bridge, Transactional Core, Shield/Native Security, and Platform/Commercial controls.
- **Runtime Stack:** `.NET 10` (`net10.0` runtime assemblies; `netstandard2.0` Roslyn analyzers/source generators), `Entity Framework Core 10.0.2`, `Npgsql.EntityFrameworkCore.PostgreSQL 10.0.0`, `System.IO.Pipelines 10.0.1`, `Pipelines.Sockets.Unofficial 2.2.8`, `Dapr 1.16.1`, `Serilog 4.3.0`, `OpenTelemetry 1.19.x` (`server/src/Directory.Packages.props`).
- **Note on Redactions:** Private signing keys, developer hub internal URLs, deployment IP addresses, and third-party vendor identifiers are omitted; security subsystems are described at architectural boundary level.

---

## 1. Hosting Topologies: All-in-One Monolith vs. Distributed Dapr

| Aspect | All-in-One Host (`server/src/Startup/Program.cs`) | Dapr Distributed Hosts (`server/src/Dapr/`) |
|---|---|---|
| **Primary role** | Single-process host for standalone & multi-realm deployments (`S6.3`, `S9`, `Arena`; extended to `Classic` in the Classic `0.97d` track) | Multi-container deployment isolating singleton central state from horizontal `GameServer` nodes |
| **Central services** | `LoginServer`, `GuildServer`, `FriendServer`, `DiscordIntegration`, `ChatServer` registered in one DI host | `CentralServer.Host`: `PersistentLoginServer` + `LoginStateCleanup`, `GuildServer` + `GuildChangePublisher`, `FriendServer` + `FriendNotifier`, `ChatServer` + `ChatServerHostedServiceWrapper`, `ConnectServerCollection` + `ConnectServerListUpdater`, `GameServerRegistry` |
| **Game servers** | `GameServerContainer` hosts `IGameServer` instances wired via `InMemoryEventPublisher` + `InProcessMapHostLocator` | `GameServer.Host`: hosts single `GameServer{id}` (`GameServerIdResolver.Determine()`), `ShutdownTimeout = 50s`, `AddMapApp()`, `DaprAppTokenAuthorizationFilter`, `GameServerStatePublisher`, `EventPublisher` |
| **Control & Admin** | Blazor `AdminPanel` + `MapAdminMcp` + `IBackupService` / `IDatabaseSnapshotService` + `LocalServerProvider` + `ServerRestartService` | `AdminPanel.Host` (`DockerGameServerInstanceManager`, `DockerConnectServerInstanceManager`) + `Discord.Host` |
| **Infra & RPC** | Direct PostgreSQL (`PrepareRepositoryProviderAsync`) or `-demo` `InMemoryPersistenceContextProvider` | `DaprService.CreateBuilder` (`AddDaprClient()`, Swagger, OpenTelemetry, `SecretStoreDatabaseConnectionSettingsProvider`, DB health checks, `ServerClients` RPC proxies) |

---

## 2. Startup Sequence, Integrity & Shutdown Order (`server/src/Startup/Program.cs`)

1. **JSON & Build Integrity (`VerifyBuildIntegrity` -> `StartupIntegrityGate.Evaluate`):**
   - Registers `LocalizedStringJsonConverter` and `BinaryAsHexJsonConverter`.
   - Routes cryptographic checks through `IntegrityVerifier` -> `HNMO.Security.Core.NativeSecurityBridge` (loading optional `HNMO.Security.Native` NativeAOT C-ABI shared library, or falling back cleanly to pure managed `Ed25519Verifier`).
   - Validates `HnmoBuildStamp` and package manifest: a build with changed files, a wrong signature or a wrong stamp runs as the free server (`10` players) with an admin warning; only changed credit files refuse the start; `Integrity:RequireSigned` / `HNMO_REQUIRE_SIGNED` refuses builds without a genuine signature.
2. **State Migration & License Enforcement (`MoveOldStateFiles`, `ApplyPlayerLicense`):**
   - Migrates legacy state files from `server/` into `save/` via `HnmoSaveFolder`.
   - Evaluates `PlayerLicense` (`license.hnmo`), `DeveloperHub.IsWithdrawn`, `LicensedPlayerLimit.ApplyLicence` (`10`-player default cap without valid host license), and `StartFolderSeat()` (`FolderIdentity`).
3. **Startup `503` Status Host (`StartStartingAdminHostAsync`):**
   - Binds an early `WebApplication.CreateSlimBuilder()` listener answering HTTP `503` (`Retry-After: 5`) while PostgreSQL bootstrap/migrations execute, stopping gracefully before the main host binds.
4. **Persistence & Shared Realm Wiring (`DeterminePersistenceContextProviderAsync`):**
   - **`-demo` mode:** Uses `InMemoryPersistenceContextProvider`, seeds test accounts when `HNMO_TEST_ACCOUNTS=1` or `-demo`, defaults `HostSettingsStore.DefaultsWhenMissing` (`testgm`, `testgm2`), and shifts ports by `HNMO_PORT_OFFSET + HnmoSeasonInstance.PortOffsetFor` (`ShiftPortsAsync`).
   - **PostgreSQL mode:** Calls `ConnectionConfigurator.DetectServerConnectionsAsync` and `PrepareRepositoryProviderAsync` (enables `HnmoPlayerStateRowStoreRegistry`, `ItemSerials`, `ItemTraceRegistry`, `GiftItemRegistry`, `GmCommandLogRegistry`, `PostgresDbLogRetentionStore`, `PostgresItemTraceScanner`, and `ChatLogBatchSink`), executes `MoveSeasonNinePortsAsync`, wires shared auth/tickets/Arena ratings (`UseSharedAccounts` -> `PostgresSharedLoginTicketStore`, `PostgresArenaShared`, `LicensedPlayerLimit.StartSharing()`, `PostgresSharedAccountStore`), and reconciles crash-recovered coins (`RecoverSharedCoinsAsync` -> `SharedCoinCoordinator.RecoverAsync`).
5. **Host Services & Two-Step Shutdown (`CreateHostAsync`, `HandleCancelKeyPress`):**
   - Configures Serilog + OpenTelemetry (`AddLoggingAndTelemetry`), AdminPanel + `MapAdminMcp`, backup/snapshot services, `HostLicenseProvider`, `PostgresPasswordUpdater`, and hosted background services (`ItemTraceFlushService` registered first so it stops last after saves flush, `DeveloperHubWeeklyService`, `AdvertisedAddressRefreshService`, `LicencePickupService`, `ItemTraceScanService`).
   - Registers `RegisterHostedServerContainers` (`ChatServerContainer`, `GameServerContainer`, `ConnectServerContainer`) and optional `ActorControlService` (`HNMO_ACTOR_PORT`, registered last so reverse-ordered shutdown logs test actors out cleanly before game servers stop).
   - `HandleCancelKeyPress` intercepts the first `Ctrl+C` (`e.Cancel = true`) for confirmation/graceful cancellation, enforcing a `15s` shutdown timeout in `DisposeAsync()` alongside `ChatLogBatchSink.DisposeAsync()`.

---

## 3. Managed Containers & Server Subsystems

### 3.1 `ServerContainerBase` & Multi-Server Lifecycle
- Serializes restarts and database re-initializations via `SemaphoreSlim _restartGate = new(1, 1)` (throwing `RestartInProgressException` on overlap) and reacts to `SetupService.DatabaseInitializing` / `DatabaseInitialized`.

### 3.2 `ConnectServerContainer` & `ConnectServer` (`server/src/ConnectServer/`)
- Resolves listener port overrides via `ResolveClientListenerPort` (`HostSettings.ConnectServerPort + HnmoSeasonInstance.PortOffsetFor`) and applies idle timeouts.
- Maintains live `ServerList` (`ConnectInfos`), enforces socket plugins (`CheckMaximumConnectionsPlugin`, `ClientConnectionCountPlugin`) and `PreAuthIpGate`, and routes protocol packets via `ClientPacketHandler`.
- `ClientListener` adds `BindRetryDelays` (12 bounded steps, `250 ms`..`5 s`), loopback `BridgeListenerHost`, and `DefaultIdleTimeout = 60s` (`EffectiveTimeout`).

### 3.3 `LoginServer` (`server/src/LoginServer/`)
- In-process authority protected by `AsyncLock _syncRoot`, tracking case-insensitive `_connectedAccounts` (`accountName -> serverId`) and 5-minute TTL `_reservations` (`TryReserveAccountAsync`).
- `LogOffAsync(accountName, serverId)` removes an account entry only if `currentServerId == serverId`, preventing a slow disconnect on an older server from clearing a newer session on another server.

### 3.4 `ChatServerContainer` & `ChatServer` (`server/src/ChatServer/`)
- `ChatServerContainer` loads `ChatServerDefinition` and manages `ChatServer` lifecycle (`DefaultMaximumConnections`, client/room cleanup timers, `ChatRoom` locking via `Lock _syncRoot` + `ChatServer._clientsLock`, `ChatServerListener` decrypt pipeline, `BridgeListenerHost`, and `PreAuthIpGate`).

### 3.5 `GameServerContainer`, `GameServer` & `DefaultTcpGameServerListener`
- `GameServerContainer` populates `ClientVersionResolver.Register`, instantiates `GameServer` + `GameServerContext` (`_playersByGuild`, normalized `_rivalGuildPairs`, `GameServerMapInitializer`), binds `DefaultTcpGameServerListener` per `GameServerEndpoint`, enforces a `15s` startup readiness timeout (`GameServerRestartException`), and disposes servers in `StopInnerAsync` so periodic timers terminate cleanly.
- `GameServer` routes versioned packets/views through `PacketHandlerPlugInContainer<THandler>` and `ViewPlugInContainer` using `[MinimumClient]`/`[MaximumClient]` attributes (`PlugInTypeExtensions.IsPlugInSuitable`), and guards custom `0xF5` extension packets per `Player` via `HnmoPacketRateLimiter` (`ConditionalWeakTable<Player, Bucket>`, `Burst = 40`, `PerSecond = 20`).
- `DefaultTcpGameServerListener` enforces connection capacity (`PreAuthIpGate`), binds the primary player port (`ConnectionIdleTimeoutSeconds` = `120s` default) + loopback `BridgeListenerHost`, and maintains `MulticastConnectionServerStateObserver` registrations (`ConfigurableIpResolver` / `AdvertisedAddressRefresher`).

---

## 4. Network Pipeline, Framing & Cryptography (`server/src/Network/`)

```text
TCP Socket (0.0.0.0:port) ────► Listener (AcceptRun, PreAuthIpGate) ──┐
                                                                       ▼
Web Relay (127.0.0.1:port+offset) ► BridgeListenerHost ► ProxyHeader ► Decryptor ► PacketPipeReaderBase ► Connection
                                                                                                               │
Outbound Frame ◄── PipelinedEncryptor (MaxPacketSize = 64 KB) ◄── OutputLock + SendFlushTimeout (5s) ◄─────────┘
```

- **Packet Framing (`Network/Readme.md`, `Network/Packets/`):**
  - `0xC1`/`0xC2`: Unencrypted (or XOR-32 obfuscated) packets with 1-byte (`<= 255`) or 2-byte (`<= 65535`) lengths.
  - `0xC3`/`0xC4`: `SimpleModulus`-encrypted blocks embedding a rolling `0x00..0xFF` counter stripped before handler dispatch.
  - Local PreBuild XSLT transforms (`GenerateStructs.xslt`, `GenerateRefStructs.xslt`, `GenerateExtensions.xslt`) emit heap-free `ref struct *Ref` (`Span<byte>`) senders and `struct` (`Memory<byte>`) readers.
- **Dual Listener & Web Bridge Relay (`Listener`, `BridgeListenerHost`, `ProxyHeader`):**
  - `Listener` isolates bind lifecycles with generation-scoped `AcceptRun` tasks.
  - `BridgeListenerHost` binds `127.0.0.1:(PrimaryPort + BridgePortOffset)` (default offset `-14_000`, `10_000` for game ports up to 24000, via `HNMO_BRIDGE_PORT_OFFSET`; `0` disables) with `250 ms`..`5 s` exponential backoff, keeping connected desktop players isolated if the web bridge port retries.
  - `ProxyHeader.ReadRequiredAsync` requires a version-1 HAProxy `PROXY ` line (`MaximumLength = 107` bytes, `RequiredDeadline = 5s`) before creating decryptors, attributing real client IPs while preserving trailing payload bytes across split reads.
- **Framing Bounds, Lifecycle & Slow-Consumer Protection:**
  - `PacketPipeReaderBase` caps inbound frames at `DefaultMaxPacketSize = 16 * 1024`, rejects invalid `< 3` (`0xC1`/`0xC3`) or `< 4` (`0xC2`/`0xC4`) headers with `InvalidPacketHeaderException`, calls `Source.AdvanceTo(buffer.Start, buffer.End)` on partial packets to prevent CPU spin, and ensures single-shot `NotifyCompleteOnceAsync` (`Interlocked.Exchange`). Outbound encryptors override `MaxPacketSize` to `ushort.MaxValue`.
  - `Connection` pairs `IDuplexPipe` with `PipelinedDecryptor` / `PipelinedEncryptor`, detects RDP probes (`0x03 0x00 0x00`), runs idle watchdogs, and synchronizes disconnect teardown (`Interlocked.Exchange`, `_disconnectCompleted`, `ActiveDisconnectedEventOwner`).
  - `ConnectionExtensions.SendAsync` bounds `OutputLock` acquisition + flush with `SendFlushTimeout` (`5s` default), disconnecting slow/stalled consumers; `ObservableExtensions.ForEachObservingAsync` copies observer snapshots and exits `IObservable.ObserverLock` before awaiting callbacks.
- **Cryptography (`SimpleModulus/`, `Xor/`):**
  - `PipelinedSimpleModulusDecryptor` / `PipelinedSimpleModulusEncryptor` handle `0xC3`/`0xC4` blocks (`8 -> 11` byte variant vs old), while `PipelinedXor32Decryptor` / `PipelinedXor32Encryptor` apply the 32-byte key (`DefaultKeys.Xor32Key`). `SimpleModulusKeySerializer` serializes `.dat` key files (`0x12, 0x11` header, up to `16` XOR-obfuscated key triples).

---

## 5. Persistence, Code Generation & Multi-Realm Coordination

### 5.1 PreBuild & Analyzer Code Generation (`HNMO.Persistence*`, `HNMO.PlugIns*`)
- `HNMO.DataModel` entities carry no ORM/FK boilerplate. PreBuild runs `HNMO.Persistence.SourceGenerator` to emit `HNMO.Persistence.BasicModel` (for `InMemory`) and `HNMO.Persistence.EntityFramework.Model` (`Guid Id`, shadow/typed foreign keys, `CollectionAdapter`, `ManyToManyCollectionAdapter`, `[Table(Schema = ...)]`, `ExtendedTypeContext.Generated.cs`).
- Roslyn analyzers (`HNMO.Persistence.Generators`, `HNMO.PlugIns.Generators`, `HNMO.SourceGenerators`, `netstandard2.0`) emit compile-time `IPersistentTypeRegistry` lookups and plugin point proxies/registries (bypassable via `HNMO.PlugIns.DisableGeneratedRegistries` or external `plugins/` DLL loading).

### 5.2 Multi-Schema Isolation & Eager Caching (`Persistence/EntityFramework/`)

| Schema (`SchemaNames.cs`) | Primary Data & `DatabaseRole` | Security & Loading Pattern |
|---|---|---|
| **`config`** | `GameConfiguration`, maps, items, skills, monsters, mixes, definitions (`Configuration`) | Loaded and cached globally via `CacheAwareRepositoryProvider` / `ConfigurationTypeRepository<T>` and PostgreSQL JSON queries |
| **`data`** | `Account`, `Character`, `ItemStorage`, `Item`, vault (`Account`) | Eager-loaded whole account graph per `IPlayerContext`; cross-account transfers (`TradeContext`) re-attach tracked items atomically |
| **`guild` / `friend`** | `Guild`, `GuildMember`, alliances (`Guild`); `Friend`, letters (`Friend`) | Scoped to `IGuildServerContext` / `IFriendServerContext` |
| **`admin`** | AdminPanel auth accounts & `AdminAuditEntry` (`AdminPanelContext`) | Explicitly **not granted** to game/configuration database roles |
| **`hnmo` (shared)** | Row stores (`PostgresHnmoPlayerStateRowBackend`), item serials, item trace, gift items, GM logs | Serialized DDL/role grants via `PostgresBootstrap.WithDatabaseBootstrapLockAsync` (`pg_advisory_lock`) |

*(Note: When PostgreSQL is unconfigured, `HnmoPlayerStateRowStoreRegistry` automatically isolates state in `InMemoryHnmoPlayerStateRowBackend`.)*

### 5.3 Multi-Season & Shared Two-Phase Coordination (`HnmoSeasonInstance`, `SharedCoinCoordination`)
- `origin/main` (`03c09cc71`) defines `s6` (primary, `+0`), `s9` (`+100`, `<db>_s9`, `save/s9/`), `arena` (`+200`, `<db>_arena`, `save/arena/`), `HnmoSeasonInstance.ClassicPortOffset = 300`, and `Startup/hnmo-worlds.json` logical world mappings; the `Classic` track completes full `classic` runtime hosting (`+300`, `<db>_classic`, `save/classic/`).
- **Dapr S3 Split & Auth Hardening:** `server/src/HNMO.Dapr.sln` isolates Dapr hosts (`HNMO.CentralServer.Host`, `HNMO.GameServer.Host`, `HNMO.AdminPanel.Host`, `HNMO.Discord.Host`, `HNMO.Dapr.Common`, `HNMO.ServerClients`); on `origin/main`, `DaprAppTokenAuthorizationFilter` (`APP_API_TOKEN` / `dapr-api-token`) guards Dapr HTTP endpoints, while `1.0.8` S3/shield tracks add `DaprInternalTokenAuthorizationFilter`, `HNMO.Dapr.Tests`, and `PublishSatellitePruning.targets` (`en`/`vi` satellite pruning).
- Secondary realms share web login tickets (`PostgresSharedLoginTicketStore`), Arena state (`PostgresArenaShared`), and canonical accounts/coins (`PostgresSharedAccountStore`) via PostgreSQL `PREPARE TRANSACTION` GIDs (`SharedCoinGid`: `hnmo:<realm>:<operationId:N>` scoped by `HNMO_REALM_ID` / `SharedCoinRealm`) with startup crash recovery (`SharedCoinCoordinator.RecoverAsync`).

---

## 6. Layer-4 Defense, `#682` (`AL-9`) Hardening & Failure Modes

### 6.1 Pre-Auth IP Gate (`server/src/Network/PreAuthIpGate.cs`)
- **Concurrency & Eviction:** `DefaultMaxConcurrentPerIp = 64`, `DefaultMaxTrackedEntries = 50_000`.
- **Token Buckets:** `DefaultBurstPerIp = 48` (`DefaultReplenishPerSecond = 12.0`); per-connection packet limiter `DefaultConnectionRateBurst = 60` (`DefaultConnectionRateReplenishPerSecond = 30.0`).
- **Strike Isolation:** `DefaultMalformedStrikeThreshold = 5` (single connection) vs `DefaultMalformedIpStrikeThreshold = 25` (`DefaultBanDuration = 2 minutes`), plus loopback and CIDR exemptions (`PreAuthGateOptions`) for NAT/LAN cafes.
- **Additional `1.0.8` Shield Hardening Track Controls:** Adds `DefaultAuthenticatedConnectionRateBurst = 500` (`250.0` replenish/s) on `PreAuthGateOptions`, `Listener.DefaultBacklog = 512` and `DefaultMaxPendingHandshakes = 256` (bounded socket handshake queue in `server/src/Network/Listener.cs`), `AdminPanelEdgeProtection` (`server/src/Web/AdminPanel/Services/AdminPanelEdgeProtection.cs`), and `AdminMcpExtensions` (`server/src/Web/AdminPanel.Mcp/AdminMcpExtensions.cs`).

### 6.2 Verified Hardening & Regression Matrix (`#682 AL-9`, `server/tests/HNMO.Tests/CoreNetworkReliabilityTests.cs`)

| Failure / Crash Mode | Root Cause | Hardening Fix | Verified Test (`CoreNetworkReliabilityTests.cs` / Source) |
|---|---|---|---|
| 1-byte partial packet CPU spin | Ambiguous cursor advance caused tight `ReadAsync` loop | `PacketPipeReaderBase` calls `AdvanceTo(buffer.Start, buffer.End)` and single-shot `NotifyCompleteOnceAsync` | `PartialPacketDoesNotSpinAndCompletesOnceAsync` |
| Invalid `<3`/`<4` or oversized frame | Weak header bounds vs legitimate >16 KB outbound sends | Inbound raises `InvalidPacketHeaderException` above `16 KB`; outbound encryptors allow `ushort.MaxValue` | `InvalidOrOversizedHeaderRejectedImmediatelyAndCompletesOnceAsync`, `OutgoingPacketsAbove16KbAllowedWhileInboundCappedAsync` |
| Zero-payload / empty `0xC4` / forged length `SimpleModulus` crash (`#682`) | Missing `blockSize <= counterSize`, empty `0xC4`, or declared-length checks caused index/range faults | `PipelinedSimpleModulusDecryptor` checks `declaredPacketSize < headerSize`, `packet.Length != declaredPacketSize`, `declaredPacketSize > MaxPacketSize`, `contentSize <= 0`, and `decryptedContentSize <= counterSize` | `SimpleModulusDecryptorRejectsZeroPayloadDecryptedBlockCleanlyAsync`, `SimpleModulusDecryptorRejectsEmptyC4PacketCleanlyAsync`, `SimpleModulusDecryptorRejectsDeclaredVsActualLengthMismatchCleanlyAsync` |
| Corrupt `.dat` key file crash (`#682`) | Missing stream length / multiple-of-12 / max-16 bounds checks | `SimpleModulusKeySerializer.TryDeserialize` checks `0x12`/`0x11` header, `remainingBeforeLength >= sizeof(uint)`, `length > 0 && length <= remainingBytes && (length % 12) == 0`, `keyCount <= _encryptionKeys.Length` | `SimpleModulusKeySerializer_TryDeserialize_RejectsMalformedHeadersAndOutOfBoundsLengths` |
| ConnectServer idle timeout disabled or sub-second (`#682`) | `Timeout <= 0` disabled drops or misconfigured timeouts dropped fast | `ConnectServer/ClientListener.DefaultIdleTimeout = 60s` (`EffectiveTimeout`) across listeners and `Client` | Verified in `server/src/ConnectServer/ClientListener.cs` |
| Slow-consumer `ObserverLock` / flush deadlock | Holding `ObserverLock` across `await` sends or blocking `OutputLock` stalled logout/shutdown | `ObservableExtensions.ForEachObservingAsync` releases `ObserverLock` before callbacks; `ConnectionExtensions.SendAsync` enforces `SendFlushTimeout` (`5s`); idempotent `Connection.DisconnectAsync` | `ConcurrentConnectionDisconnectIsIdempotentWithoutNullReferenceAsync`, `ForEachObservingAsyncReleasesObserverLockBeforeAwaitingObserverActionAsync`, `SlowConsumerBroadcastAndRemotePlayerDisconnectDoNotDeadlockAsync`, `SlowConsumerSendFlushTimeoutKicksConnectionAndReleasesOutputLockAsync` |
| Web bridge fragmented `PROXY ` reads | Split `\r`/`\n` TCP segments dropped valid headers | `ProxyHeader.ReadRequiredAsync` buffers incremental reads cleanly while preserving trailing game bytes | `ProxyHeaderHandlesSplitCrLfAndTrailingBytesAsync` |
| Persistent chat log contention (`#682`) | Slow DB writes under `_lock` blocked game chat | `ChatLog.Add` snapshots `PersistentSink` outside `_lock`; `ChatLogBatchSink` queues up to `2048` entries with oldest eviction (`DroppedCount`) | Verified in `GameLogic/PlugIns/Chat/ChatLog.cs` & `Startup/ChatLogBatchSink.cs` |
