# 1.0.8 Reference Index, QA Metrics & Public Audit Summary

- **Baseline Reference:** Consolidated from the December 2026 audit corpus (`1.0.7` gate verification + `1.0.8` multi-track architecture, parity, gameplay, UX, updater, and slimming audits).
- **Companion Public Reference Files Created/Updated in This Archive:**
  - [`s6-client-dissection-and-parity.md`](s6-client-dissection-and-parity.md) — Season 6.3 legacy PE/extension architecture & C++ client parity matrix
  - [`s9-client-dissection-and-parity.md`](s9-client-dissection-and-parity.md) — Season 9 Scaleform GFx / RTTI / `.bmd` inventory & updated C++ parity matrix
  - [`s6-s9-legacy-binary-and-data-diff.md`](s6-s9-legacy-binary-and-data-diff.md) — S6.3 & S9 client/server suite checksum, schema & patch-level diff
  - [`gameplay-events-qa-gaps.md`](gameplay-events-qa-gaps.md) — In-game progression/events gap matrix & live playtest runner design
  - [`../plans/s6-s9-infra-and-slimming-plan.md`](../plans/s6-s9-infra-and-slimming-plan.md) — `Discord` / `Pathfinding` / `PlugIns` / `.csproj` / `S1–S5` + `HPK2` slimming & `JS -> TS` roadmap
  - [`../audit/coverage.md`](../audit/coverage.md) — Audit ledger refreshed via `node tools/audit/coverage.mjs`
  - [`NOTES.md`](NOTES.md) — Synced engineering reference notes across Dec 2026 checks

---

## 1. Public vs. Private Archive Classification

HNMO keeps architectural specs, feature parity matrices, gameplay/UI QA gap lists, slimming benchmarks, and non-sensitive engineering notes in public `docs/` while retaining sensitive security, exploitation, operational secret, and raw binary reverse-engineering material exclusively in the **private engineering archive**:

| Category | Public `HNMO/docs/` Status | Kept Strictly Private (Private Engineering Archive) |
|---|---|---|
| **S6.3 & S9 Binary Dissections & Suite Diff** | **Published (Curated)** in `s6-client-dissection-and-parity.md`, `s9-client-dissection-and-parity.md`, `s6-s9-legacy-binary-and-data-diff.md` (architecture, RTTI, GFx/BMD tables, parity matrices) | Raw PE crack/bypass hex offsets, code-cave instructions, commercial protector licensee/Taggant emails, third-party vendor branding, PDB local paths, legacy IPs & INI hashes |
| **Coverage Ledger, Gameplay/Events Gaps & Slimming Blueprint** | **Published** in `coverage.md`, `gameplay-events-qa-gaps.md`, `plans/s6-s9-infra-and-slimming-plan.md` | Local benchmark machine folder dumps and `.rar`/unpacked build caches |
| **Core Server, Bridge, Updaters, C++ Infra & Parity Summaries** | **Published (Summary)** below for architectural tracking, reliability fixes, and `1.0.8` parity checklists | Pre-auth packet DoS byte payloads, SSRF/redirect PoCs, Flood/DDoS shield firewall scripts, Escrow duplication vectors (`TradeOpened`), and private Developer Hub keys/console internals |
| **Developer Hub Auth/Feature Flags & Multi-Host Ops Specs** | High-level public feature boundaries summarized only | Private Developer Hub repository internals (`i122` OAuth/OTP keys, admin console routes, trial-abuse guards), VPS IPs, and external PostgreSQL PITR deployment secrets |
| **Multi-Branch Coordination, Cross-Reviews & Raw Gate Logs** | Superseded / summarized in `NOTES.md` and `1.0.8` summary | Transient multi-branch merge runbooks, verbatim PR cross-review transcripts, local machine BSOD/port diagnostics, and raw `.log`/PNG QA captures |

---

## 2. Quantitative Source & `1.0.7` QA Census Summary

- **S6.3 vs S9 Game Content Census (`fd05a1586`, `i261` Baseline):**
  - Maps: `73` S6 + `10` S9 = **`83` entries (`78` unique map IDs)**
  - Monsters / NPCs: `512` S6 + `108` S9 = **`620`**
  - Items: `825` S6 + `289` S9 = **`1,114`** server definitions (`1,265` Web client JSON entries)
  - Quests & UI: `595` quests + `4` missions; `132` `.rml` + `14` HTML + `118` Admin Razor routes + `96` `.ozg` Scaleform assets
  - Full QA coverage matrix structure (`i261`): `966` total rows (`Map` 83, `Monster` 620, `ItemGroup` 22, `Quest` 22, `Event` 39, `System` 18, `Window` 162); `i231` soak reached Hour 2 before pausing for `1.0.7` gate verification (`0` server crashes).
- **`1.0.7` Deferred Architectural Caveats Tracked Into `1.0.8` (`(a)–(e)`):**
  - `(a)` `i264`: `GameLauncher.RestartRealmAsync("s6")` re-entering non-reentrant `_lifecycleLock` + graceful stop/save-commit proof before restart.
  - `(b)` `i265`: Desktop C++ one-click ticket sign-in state ordering in `WSclient.cpp` (`RECEIVE_JOIN_SERVER_SUCCESS` vs `ShowLoginWindow()`).
  - `(c)` `i250`: Admin `/login-limits`, `/connection-limits`, and `/anti-cheat` discoverability (`AntiCheatPlugIn` defaults OFF).
  - `(d)` `i263`: Web (`World 1 — Origin`) vs Desktop (`Valhalla`) server group naming parity across all enabled realms.
  - `(e)` `ESC-01`: Escrow subsystem kept disabled by default until transaction/bounds hardening lands.

---

## 3. `1.0.8` Engineering Track Summaries (Verified Source Findings)

### 3.1 Core Server Reliability & Hardening Targets (`Startup`, `Network`, `ConnectServer`, `ChatServer`, `LoginServer`)
- **Pipe Backpressure & Bounds (`PacketPipeReaderBase.cs`, `PipelinedSimpleModulusDecryptor.cs`, `Connection.cs`):** Ensure partial packets advance `Source.AdvanceTo(buffer.Start, buffer.End)` to eliminate tight spin loops; validate `length >= 3 && length <= MaxAllowedPacketSize` and non-zero decryptor block sizes; make `Connection.DisconnectAsync` idempotent via `Interlocked.Exchange`.
- **Observer Teardown & Timer Safety (`RemotePlayer.cs`, `ObservableExtensions.cs`, `CastleSiegeStatueIntelligence.cs`):** Snapshot observers under `ObserverLock` before awaiting network writes to avoid slow-reader teardown deadlocks; wrap `System.Threading.Timer` callbacks in `try/catch`; batch chat log writes via bounded `Channel<T>` rather than unbounded `Task.Run`; serialize `GameServerContainer` (`Program.cs:725` duplicate hosted service removal) and set `e.Cancel = true` on initial `Ctrl+C`.
- **Listener, Chat & Login State Concurrency (`ChatRoom.cs`, `ChatServer.cs`, `ConnectServer/Client.cs`, `PostgresSharedLoginTicketStore.cs`, `LicensedPlayerLimit.cs`, `LoginAction.cs`):** Replace `ReaderWriterLockSlim` held across `await` in `ChatRoom` with async-safe locking; dispose `ConnectServer.Client` on disconnect to stop `_onlineTimer` leaks and `return;` immediately after disconnect checks; guard `PostgresSharedLoginTicketStore` table init with `SemaphoreSlim` and make `LicensedPlayerLimit` updates asynchronous and idempotent across failed logins.

### 3.2 Desktop C++ & `ClientLibrary` Reliability Targets (`18` Findings: `8 High / 7 Med / 3 Low`)
- **NativeAOT Transport & Packet Bounds:** Abort `_pipe` cleanly before awaiting `OutputLock` in `ConnectionWrapper.ShutdownAsync`; enforce `span`/length bounds across `WSclient.cpp` packet handlers (`326` raw casts vs `36` `safe_cast<>`, plus `ReceiveMagicList` `ListType == 0x02` `Offset` advancement and `MAX_SKILLS` check); initialize `Dotnet/` lazy function pointers thread-safely (`static const auto`) and check UTF-8 byte lengths (`<= 255`) in chat sends.
- **Reconnect, S9 Sync & Startup Packaging (`B1–B4`):** Close stale `SocketClient` on timeout retries and reset `ReconnectManager` on `SwitchRealmByKey`; move `RealmDiscovery` & `EnsureS9BundleFromLocalOrHost` off the SDL main thread under `ScopedFileLock`; enforce packaged `requirePak = true` (`Winmain.cpp` / `SeasonDataRoot.cpp`), deterministic `disk + PAK` merging (`ItemJsonStorage`, `RmlTheme`), and `m_layer1` (`Data_S9`) PAK enumeration parity (`HnmoPak.cpp`).
- **Desktop Stability & Lifetimes:** Differentiate multi-client `HNMO-error.log` handles or guard `spdlog` rotation contention; convert shared `Winmain.cpp` `Destroy`/`CPU_AVG` globals to `std::atomic`; guard null `SocketClient` in `ControlCommandsSession`; verify live registry IDs inside `RmlTheme::ReloadAllThemedDocuments`; convert `FileDownloader::m_bBreak` to `std::atomic<bool>` with atomic `.tmp` rename after HTTP 2xx; validate `BMD::Open2` binary counts cleanly without blocking `MessageBox`.

### 3.3 Web Bridge, Multi-Season Routing, Updaters & Admin Consolidation
- **Multi-Season & Portal Topology:** Parameterize `HnmoSeasonInstance` (`s6`, `s9`, `arena`, `classic`) uniformly across `GameLauncher.cs` (per-realm PID files, per-realm intentional-stop flags, multi-DB backup/restore/vacuum covering `hnmo`, `hnmo_s9`, `hnmo_arena`, `hnmo_classic`), `AdminGateway.cs`, `Website.cs`, `Portal.cs`, `WebsitePrefixMiddleware.cs` (`^/[A-Za-z0-9][A-Za-z0-9_-]{2,39}(/s9|/arena|/classic)?$`), and client `?season=` URL propagation (`accountPlay.ts`, `ClientDownloadPage.cs`, `main.ts` `readTicketFromHash()`).
- **Web Relay, Caching & Blazor Hygiene:** Enforce frame-level WS budget checks + `ArrayPool<byte>.Shared` + explicit idle/send timeouts in `/relay`; allow `1.1 MB` body limit on `/portal/escrow/direct/receipt` and invalidate cached session password on change; fix `WebShellCache` HTML/CSS revalidation, `HEAD /website/settings` `405` ping (switch to `GET /health`), `/data/s9/` texture ordering, `ItemViewModel.cs:740` `!contains` condition, and Blazor component timer/`PropertyChanged` disposal.
- **Updaters (`Host` + `ClientLauncher`):** Call `DeleteVerifyState` before restarting HNMO on `ApplyFiles` catch recovery; probe all enabled season ports (`s9`/`arena`/`classic`) in `Updater.IsHealthyAsync`; unify client version file (`version.txt` across packager, C# `ClientHostUpdater`, and C++ `VersionFiles.h`), add Ed25519 `.sig` enforcement to `PakRepairAndUpdater`, and stage self-locked PE swaps out-of-process with rollback.

### 3.4 Website 6-Theme Parity, VIP Flow & 1-Page AutoPlay Redesign
- **6-Theme & Light-Mode (`parchment`) Contrast Audit:** `home`, `account`, `topup`, `calculator`, and `guide` retain dark card hex colors (`#151a26`, `#20241a`, `#1d2333`, `#142238`) alongside light `--gold: #795015` / `#f1cf7a` under `parchment`'s dark `--text: #302819`. Key data fixes: repair `accountPage.ts` `data-account-section="vip"` hiding selector, `.season-picker[hidden]` flex override, `calculator.ts` `/game-name.json` & `hnmo.language` sync, `?season=` propagation, and `6 themes × 2 langs × 3 viewports` WCAG contrast + zero-`>=400` Playwright verification.
- **VIP End-to-End Parity (`AdminPanel -> Purchase -> Runtime`):** `/vip` creates up to `12` bilingual levels and `4` coin offers per tier (`WCoinC`/`WCoinP`/`GoblinPoints`). Web Portal (`account.html`, offline coins) and In-Game Web (`Alt+U`, online atomic persistence) share `VipWallet` grants, while Desktop C++ `CHnmoVipWindow` (`vip_window.rml`) had 0 callers / mismatched JSON contract and Classic `0.97d` hit `[MinimumClient(106,3)]`. VIP entitlements (`AccountAttributeGrant`) remain per-season (`SharedAccounts` mirrors login & coins only).
- **In-Game AutoPlay 1-Page Consolidation & Default-OFF Matrix:** Consolidates `5` tabs + `3` sub-tabs + docked `mu_helper_detail` (`55` total settings) into **1 scrollable 6-section page** preserving the 257-byte server wire contract, eliminating `1280x720` / `844x390` collisions and redundant placeholders. Aligns Web & C++ defaults by flipping all **16** active player character flags (`returnToOriginalPosition`, `buffDuration`, `buffDurationParty`, `fallbackBasicAttack`, `returnWhenBagFull`, `returnWhenOutOfPotions`, `sellJunk`, `alertOnDeath`, `alertOnBagFull`, `preset='custom'`, `useManaPotion`, `autoDepositJewels`, `prioritizeRareDrops`, `retreatHpPercent=0`, `showUltimateHud=false`, `sparkleGuide=false`) to `OFF` by default.

### 3.5 Classic `0.97d`, Mobile UX & Capacitor App Shell (`Android` / `iOS`)
- **Classic `0.97d` Parity Across All 4 Surfaces:** Uses `+300` connect port (`44706`/`44705`), `+3` Admin (`8098`), `Version097d` (`MaximumLevel = 350`, `MaximumMasterLevel = 0`). Requires `WebsitePrefixMiddleware` `/classic` allowance, disabling post-0.97d feature plugins (`Crywolf`, `ImperialGuardian`, `Raklion`, `Gens`, optional `MuHelper`/`UltimateAutoPlay`/`OfflineLeveling`), and hiding `DL`, `SUM`, `RF`, `ML`, `#bar_sd`, `#btn_cshop`, `A` Master Tree, `B` Gens, Sockets, `S9` systems across Website, Bridge `/portal/*`, Web HUD, Desktop C++ (`CharMakeWin` / `RealmDiscovery` / `ServerSelWin`), and `ClientLauncher`.
- **Mobile & Tablet Touch QA (`5` Viewports):** Verified 0 uncaught JS `pageErrors`, while exposing portrait phone top-HUD collisions (`#touchBar` vs `#mobileHeroCard`), oversized fixed panels (`Cash Shop` `640px`, `Settings` `440px`, `Move` left-clipping), `#touchFight` overlap on RmlUi close/save controls, `.rml-hnmo_onboarding` click interception, and missing `"Continue in portrait"` option — informing the responsive RmlUi frame sizing and Mobile HUD V2 redesign.
- **Android / iOS Capacitor Hybrid Shell (`mobile/`):** Boots bundled `launcher.html` ( bookmarks, QR/`hnmo://join`, `CapacitorHttp` probes) then navigates the WebView directly to the chosen `HNMO.Web` origin (`SameSite=Strict`, `/relay`, `/data/*` on-demand via HTTP cache — no `SharedArrayBuffer` COOP/COEP needed). Enforces phones landscape-only (`smallestScreenWidthDp < 600` / iPhone) and tablets portrait+landscape, adds hardware Back cascade, keyboard `resize: 'none'`, notch safe-area vars, iOS `.m4a` + WebAudio `GainNode` audio compatibility, external `Browser.open()` for Google OAuth, and App/Play Store BYOS `storeMode` gating (`macOS` Desktop player client sequenced after Android/iOS).
