# S6/S9 Infrastructure Audit, Post-27/11 Delta & Slimming Blueprint

- **Baseline Audited (Read-Only):** HNMO `VERSION = 1.0.6` (`f3f0619dd` / `a108e846`), packaging outputs, and `Data` / `Data_S9` `.hpk` + `.csproj` dependency graphs.
- **Coverage Ledger Baseline Pre-Refresh:** `docs/audit/coverage.md` (`a108e846`, committed at `77f96dd5a`): `Checked = 224 units / 624,731 lines`, `No game rules = 179 units / 644,556 lines`. *(Now refreshed by `tools/audit/coverage.mjs` to mark post-Nov-27 changes.)*

---

## Executive Summary

1. **Un-audited `"No game rules"` Infrastructure Modules Carried Concurrency & Multi-Season Risks:**
   - **`Discord` (`72` files / `7,621` lines):** Zero `HnmoSeasonInstance` awareness (`s6`/`s9`/`arena` collided on bot token, slash commands, status embeds, and `GuildChatBinding` rows); `DiscordBot.Administration` / `ChatBridge` bypassed `DiscordChatBridge._bindingLock`; `RunStatusLoopAsync` invoked `MaintainChatBridgeAsync` and `ProcessPendingRoleRevocationsAsync` outside `try/catch`; `_rankingCache` was unlocked; `DiscordMessageQueue` / `DiscordChatQueue` had a lazy `_worker` vs `DisposeAsync` race; channel sync issued sequential REST `GetGuildUserAsync` calls. *(Positive: `DiscordWebhookSender` rate-limit handling & `DiscordBackgroundQueue` bounded channels are well structured.)*
   - **`Pathfinding` (`28` files / `1,626` lines):** `PreCalculatedPathFinder.FindPath` compared `nextStep != end` after `TryGetValue` reset `nextStep = default(Point)` `(0,0)`, breaking all paths where `end != (0,0)`; `Monster.WalkToAsync` checked `_isCalculatingPath` non-atomically across `await`; static `PathFinderPoolInstance` / `TravelPathFinderPool` created process-wide cross-server contention; `FullGridNetwork.Prepare()` cleared all 65,536 nodes per search; `ScopedGridNetwork` allowed `diff == 16` past its `[offset..offset+15]` bounds before failing slow.
   - **`PlugIns` (`31` files / `2,854` lines) + `PlugIns.Generators`:** Neither compile-time (`PlugInProxyGenerator`) nor Roslyn fallback (`PlugInProxyTypeGenerator`) proxies wrapped listener invocations in per-plugin `try/catch`, while holding `ReaderLock[Async]` across `await`. `PlugInContainerBase.OnPlugInActivated` released `ReaderLock` before taking `WriterLock`. `HNMO.PlugIns` forced `Microsoft.CodeAnalysis.CSharp` (`4.14.0`, `9.73 MB` + `6.45 MB` locales) into **both** `server/` and `web/` despite `CustomPlugInSource` being commented out (`TODO`) and only `HNMO.Persistence.csproj` lacking `HNMO.PlugIns.Generators`.
   - **Dapr & Dev Tool Projects:** `6` Dapr `.csproj` + `3` `.dcproj` projects and `5` standalone CLI/WinForms/EF-DesignTime tools lived in the primary `HNMO.sln`, while `Web.Map` used `Sdk.Web` (instead of `Sdk.Razor`), requiring `FixNetSdkDiscoverAssetsBug` across 4 `.csproj` files.
2. **Release Size & Asset Slimming Levers (`1.0.8` Safe Optimization Targets):**
   - **Server + Web Packaging (`S1–S5`):** `-99.05 MB` / `-8,468` files measured on Windows (`ItemEditor` excluding loose `8,383` PNGs alongside `items.zip` + removing `10.52 MB` static web asset manifest + dropping unused `Moq`; centralizing `<GenerateDocumentationFile>false</GenerateDocumentationFile>` `-19.85 MB` / `-29` `.xml`s; `<SatelliteResourceLanguages>` `-6.45` to `-12.90 MB`; decoupling unused Roslyn from `HNMO.PlugIns` `-9.73 MB` + `-6.45 MB` locales per output folder; extending shared `.NET 10` `runtime/<rid>/` across per-OS builds while **strictly keeping `HNMO.Web` as a separate process from `HNMO.Startup`**).
   - **Data Packs (`HPK2` Zstd-9 + CAS Dedup + KTX2 Source Cleanup):** `Data`/`Data_S9` `.hpk` raw corpus (`1,301.37 MiB`) -> CAS deduplication (`-218.02 MiB` / `-16.8%`) + `HPK2` `Zstd-9` (`764.78 MiB`, `-41.2%` combined; decompresses `2.5x` faster at `919 MiB/s` vs Deflate `371 MiB/s`); optionally stripping `8,149` redundant source textures paired with `.ktx2` saves **`456.37 MiB`** raw (`~300.26 MiB` zipped); plus excluding leaked `.psd` (`13`) & `.attbak` (`1`) files in `package-hnmo.sh`.

---

## Part 1: Infrastructure Modules Audit (`"No game rules"`)

### 1.1 `server/src/Discord` (`72` files, `7,621` lines)
- **High — Multi-Season Isolation (`Startup/Program.cs:673, 736, 1254-1286`, `DiscordServiceCollectionExtensions.cs`, `DiscordGameDataProvider.cs`):** Scope Discord settings/keys by `HnmoSeasonInstance.Current` (or disable secondary bots by default unless configured per realm), add realm tags to status embeds/messages, and isolate `GuildChatBindingStore` rows per realm.
- **High — Locking Bypass (`DiscordChatBridge.cs:48`, `GuildChatBindingStore.cs`, `DiscordBot.Administration.cs:219`, `DiscordBot.ChatBridge.cs:428, 443`):** Route all `SetAsync`/`RemoveAsync`/`ReloadAsync` calls through `_bindingLock`.
- **Medium — Uncaught Periodic Exceptions (`DiscordBot.cs:344, 632-650`, `DiscordBot.ChatBridge.cs:455-494`):** Guard `MaintainChatBridgeAsync()` and `ProcessPendingRoleRevocationsAsync(false)` inside `RunStatusLoopAsync` `try/catch`; debounce `OnReadyAsync` command registration on gateway reconnect; handle exceptions around `ShutdownAsync()` in `OnLogAsync`; synchronize `_rankingCache`, track `_disposed` under queue lock in `DiscordMessageQueue`/`DiscordChatQueue`, and throttle/batch REST `GetGuildUserAsync` lookups.

### 1.2 `server/src/Pathfinding` (`28` files, `1,626` lines) + `GameLogic`
- **High — `PreCalculatedPathFinder.FindPath` (`PreCalculation/PreCalculatedPathFinder.cs:26-42`):** Compare `start != end` on line `36` instead of `nextStep != end` (which was clobbered to `(0,0)` on final `TryGetValue` `false`).
- **High — `Monster.WalkToAsync` (`GameLogic/NPC/Monster.cs:137-164`):** Replace non-atomic `_isCalculatingPath` bool check across `await _pathFinderPool.GetAsync()` with `Interlocked.CompareExchange`.
- **Medium — Allocation & Contention:** Scope `PathFinder` pools per `GameContext` instead of process-wide statics (`GameContext.PathFinderPoolInstance`, `BotNavigator.TravelPathFinderPool`); replace 65,536-slot clear loop in `FullGridNetwork.Prepare()` (`FullGridNetwork.cs:23, 41-50`) with a generation stamp ID (`O(1)`); tighten `ScopedGridNetwork.Prepare` (`line 65`) from `diff > 16` to `diff >= this._maximumSegmentSideLength`; replace `yield return` in `BaseGridNetwork.GetPossibleNextNodes` with caller-owned/pooled buffers.

### 1.3 `server/src/PlugIns` (`31` files, `2,854` lines) + `PlugIns.Generators`
- **High — Proxy Lock & Fault Isolation (`PlugInProxyTypeGenerator.cs:184-196, 242-254`, `PlugInProxyGenerator.cs:227-250`):** Snapshot `ActivePlugIns` under `ReaderLock`, release lock *before* awaiting plugin handlers, and isolate exceptions per listener with `ILogger.LogError`.
- **Medium — Activation Window & Roslyn Split (`PlugInContainerBase.cs:180-226`, `HNMO.PlugIns.csproj:32`, `NumberField.razor:4`, `HNMO.Persistence.csproj:38`):** Re-check active state inside `WriterLock` in `OnPlugInActivated`/`OnPlugInDeactivated`; drop stray `@using` in `NumberField.razor:4`; add `HNMO.PlugIns.Generators` to `HNMO.Persistence.csproj`; split `PlugInProxyTypeGenerator` / `SyntaxTreeExtensions` out of core `HNMO.PlugIns` so Roslyn (`9.73 MB` + locales) is excluded from `Startup` and `Web` runtimes.

### 1.4 Solution & `.csproj` Consolidation (`47` Server + `3` Web Projects)
1. **Extract `HNMO.Dapr.sln`:** Move the `6` Dapr projects (`Dapr/Common`, `ServerClients`, `GameServer.Host`, `CentralServer.Host`, `AdminPanel.Host`, `Discord.Host`) + `3` `.dcproj` files out of the primary build solution.
2. **Extract `HNMO.Tools.sln`:** Move `5` standalone CLI/WinForms/design projects (`ClientErrorLogDecryptor`, `SimpleModulusKeyGenerator`, `Network/Analyzer.WinForms`, `Network/LoginProbe`, `Persistence/EntityFramework.DesignTime`).
3. **Clean `Web.Map` & `ItemEditor`:** Convert `HNMO.Web.Map.csproj` from `Sdk.Web` to `Sdk.Razor` (removing `FixNetSdkDiscoverAssetsBug` workarounds across `Startup`, `AdminPanel`, and `Dapr`), fold `AdminPanel.Mcp` (`14` `.cs` files) into `AdminPanel.Operations`, and keep `client/web/bridge/HNMO.Web.csproj` strictly in its own OS process (supervisor, updater, static `.hpk` server, `/relay`).

---

## Part 2: Post-`27/11` S6 & S9 System Deltas Requiring Continuous Coverage Tracking

Major gameplay and infrastructure additions landed after `77f96dd5a` (`2026-11-27`) across all layers:
- **Master Tree Rank 6–9 & Per-Realm Nodes:** `RankSixToNine*UpdatePlugIn`, `SeasonNineMasterTreeUpdatePlugIn` (`314/321/374/409`), `CooldownSkillPlugInBase`, `RealmSkillCooldowns`.
- **S9 Social/Reward Systems:** `GremoryCaseService` (`F5 61–66`), `S9MatchingService` (`F5 67–69`), `S9StoreSearchService` (`F5 6A–6B`), server-authoritative Desktop `MU Rummy` (`F5 6C–6D`), `MuunCompanion` + `MuunExchangeNpcPlugIn`, `Pentagram` elemental combat (`AttackableExtensions.cs:312-316`), `SeasonNineMapsAndGatesUpdatePlugIn`, `SeasonNineEventsPlugIn`, `CharacterTimedEffect` relog persistence, `EventRewardLedger`.
- **Economy, Audit & Security Safety:** `K3/K4` `BoundItemInheritance` / `EscrowBoundSaleFrozen` / `MarketBoundResolution`, `ItemTraceRegistry` / `PostgresItemTraceScanner`, `AssetOperationCommitter` Escrow Postgres migration, `K2` `StarterKitWeapons`, `EpisodeQuestsUpdatePlugIn`, `AntiCheat` flag-only bot detector, multi-season (`+100`/`+200`) port offsets, Desktop One-Click Ticket (`F5 24`), `Data/hnmo.pak` signed client bundle.

### Remaining S9 Gameplay Parity Gaps Summarized
- **Muun Companion:** Missing option types `50/53` (active attack skills), hero appearance Muun field, `MuunDropRatePermille` drop wiring, dedicated storage tab vs main bag.
- **Event Inventory (`T_Event_Inventory`), NPC Buy-Back (`CancelItemSale`), Monster Kill Counter, BC/IT 6/Day DB Limit, `PeriodItemInfo` Type 2:** Documented open parity gaps in `docs/audit/s9-sql-feature-gap.md`.
- **Arca Battle / CCS / Tormented Square:** Missing Arca mark ranking / guild group cap (`6x30`) and persistent CCS/DSF rank tables alongside client UI panels (`ArkaBattle*`, `OrdealSquare*`, `StrongestMatch*`, `NaviMap`).
- **Discord Process Isolation:** Needs `HnmoSeasonInstance` scoping when `s6`, `s9`, `arena`, or `classic` run concurrently.

---

## Part 3: Release Binary & Data Pack Slimming Blueprint (`S1–S5` + `HPK2`)

### 3.1 Server & Web Runtime Slimming (`S1–S5`)

| Fix | Root Cause | Solution Blueprint | Measured Impact |
|---|---|---|---|
| **S1 — `ItemEditor` Single-Source Icons** | `HNMO.Web.ItemEditor.csproj` (`Sdk.Razor`) emits `8,383` PNGs (`46.05 MB`) + `10.52 MB` `staticwebassets.endpoints.json` on publish even though `ItemIconEndpoint.cs` reads `items.zip` (`46.92 MB`); plus unused `Moq` reference. | Move `wwwroot/img/items/` outside `wwwroot/` (or exclude from `StaticWebAsset`) and ship `items.zip` (`CompressionLevel.NoCompression`) as the single icon asset; remove `<PackageReference Include="Moq" />`. | **`-46.05 MB`** PNGs + **`-10.45 MB`** manifest + **`-8,383`** files on plain publish |
| **S2 — Centralize `DocumentationFile`** | 20+ `.csproj` files hardcode `<DocumentationFile>` in Release, ignoring CLI `-p:GenerateDocumentationFile=false`. (`PacketAnalyzer.cs` only needs 5 packet XMLs = `0.85 MB` + `ConnectionSettings.xml` `3.8 KB`.) | Remove per-project hardcoded `<DocumentationFile>`/`<OutputPath>` blocks; set `<GenerateDocumentationFile>$(IsLocalDevBuild)</GenerateDocumentationFile>` in `server/src/Directory.Build.props`. | **`-19.85 MB`** (`-29` doc `.xml` files) |
| **S3 — Restrict Satellite Languages** | Missing `<SatelliteResourceLanguages>` copies `13` CodeAnalysis locale folders (`6.45 MB` per output folder) into both `server/` and `web/`. | Set `<SatelliteResourceLanguages>` in `Directory.Build.props` and `HNMO.Web.csproj` (e.g., `en;vi` or shipped UI/data locales); strip `tsconfig.json`/`createdump.exe` from publish output. | **`-6.45 MB` to `-12.90 MB`** across folders |
| **S4 — Decouple Roslyn from Runtime** | `HNMO.PlugIns.csproj` pulls `Microsoft.CodeAnalysis.CSharp` (`9.73 MB` + `6.45 MB` CA) into both `Startup` and `Web` while runtime scripting is commented out and `NumberField.razor:4` has a stray `@using`. | Add `HNMO.PlugIns.Generators` to `HNMO.Persistence.csproj`, remove stray `@using`, split runtime dynamic compilation into an optional `HNMO.PlugIns.RuntimeCompiler` package. | **`-9.73 MB`** binaries + **`-6.45 MB`** locales per output dir |
| **S5 — Shared `.NET 10` Runtime (`runtime/<rid>/`)** | Loose-DLL per-OS builds duplicate `345` DLLs (`124.90 MB` overlap) between `server/` and `web/` (only `5` DLLs = `1.32 MB` are Web-specific). | **Never merge `HNMO.Web` into `HNMO.Startup` process**; share ONE `.NET 10` `runtime/<rid>/` folder via `DOTNET_ROOT` across `win-x64`/`linux-x64`/`osx` packages just like `portable`. | Eliminates dual `.NET 10` runtime copy (~`60–80 MB` compressed / `~115–125 MB` raw overlap) |

*Net Verified Reductions:* **`99.05 MB`** (`-8,468` files) verified against mixed Windows `server/`+`web/` outputs (`476.13 MB -> <=377 MB`), and **`16.18 MB`** (`-28` files) on already-pruned CI `server/` output (plus shrinking `web/HNMO.exe` and optional shared `runtime/<rid>/`).

### 3.2 Game Data Pack Optimization (`HPK2` Zstd-9 + CAS Dedup + KTX2 Cleanup)

Benchmarked read-only against `Data/packs` (`58` `.hpk`, `15,818` entries, `859.31 MiB` raw incl. WAV/MP3 or `708.70 MiB` after CI WAV->Opus) and `Data_S9/packs` (`62` `.hpk`, `12,940` entries, `443.93 MiB` raw) — **`1,301.37 MiB` (`28,758` entries)** combined raw payload:

1. **Drop Paired `.ozj`/`.ozt`/`.jpg`/`.tga` Source Textures Already Covered by `.ktx2` (`8,149` files):** Removes **`456.37 MiB`** raw (`~300.26 MiB` inside outer ZIP) while retaining `1,736` unpaired textures (`109.56 MiB`: terrain tiles, `Interface/`, `Local/`, `<4x4`).
2. **Cross-Season + Intra-Season Content-Addressed Deduplication (CAS):** Even after `build-s9-pack.mjs`, `4,855` entries (`132.37 MiB`) are identical bytes under different paths (`Item/IngameShop/*`, `Player/*`) plus `2,134` internal `Data` dupes (`85.66 MiB`) and `1,222` `Data_S9` dupes (`41.49 MiB`). Global CAS reduces `28,758` entries -> **`21,769` unique blobs (`-218.02 MiB` / `-16.8%` raw)**; `HnmoPak` Layer 0/1 can also share `offset` pointers with zero C++ format breakage!
3. **`HPK2` Per-Entry `Zstd-9` (`min(comp, raw)` skipping `.ktx2` & `.opus`/`.ogg`):**
   - `Zstd-9` cuts `.hpk` payloads by **`28.8%` (`-374.50 MiB` alone)** or **`-41.2%` (`764.78 MiB`, `-536.59 MiB` combined with CAS)**, decompresses `2.5x` faster than Deflate (`919 MiB/s` vs `371 MiB/s`), and pairs directly with HTTP `Content-Encoding: zstd` (while keeping audio uncompressed for `O(1)` HTTP `206` Range seeks).
   - Note: `DataPack.cs`, `WorldEditorDataService.cs`, and `client/web/tools/hnmo/check-s9-leak.py` must all support `HPK2` headers cleanly alongside `.psd`/`attbak` exclusion fixes in `package-hnmo.sh`.
4. **C++ `HnmoPak::ReadEntry` Stream Cache:** Reuse a persistent file stream under `m_ioMutex` instead of opening a fresh `std::ifstream` on every asset read (`HnmoPak.cpp:354-367`).

---

## Part 4: Remaining JavaScript -> TypeScript Migration Roadmap

- **Already TS / Bundled:** `client/web/src/` (`285` `.ts` files), `src/worldEditor.ts` -> `AdminPanel/wwwroot/js/world-editor.js`, `Map/Scripts/livemap/*.ts` -> `HNMO.Web.Map.js`.
- **Remaining Browser/Blazor JS (`12` files, `1,659` lines) + `6` HTML Inline `<script>` Hosts + `102` `.mjs` Tool/Test Files:**
  1. Compile `sw-game.js` (130L) and `sw-alerts.js` (37L) from `src/workers/*.ts` (`WebWorker` lib, preserving `/` scope).
  2. Wire `Microsoft.TypeScript.MSBuild` (`SkipTypeScript!='true'`) for `Shared`/`AdminPanel`/`Map` `.razor.ts` and utility scripts (`auth.js`, `clipboard.js`, `LogFiles`, `ThemeSelector`, `PacketGrid`, `ReconnectModal`, `ItemStorageField`, `map-launcher.js`, `MapEditor.razor.js`, `TerrainEditor.razor.js`).
  3. Extract inline `<script>` blocks from `account.html`, `control.html`, `control-recovery.html`, `starting.html` into `client/web/src/*.ts` under `bundle-web.mjs`.
  4. Enable `"allowJs": true, "checkJs": true` in `tsconfig.tests.json` & add `tsconfig.tools.json` so `npm run typecheck` checks all `.mjs` tools and test suites.
