# Bridge readiness — fix and verification report (PR #508 follow-up)

- Worktree: `D:\WorkSpace\HNMO-readiness`, branch `claude/readiness`, base `a20b52301` (PR #508 head `86d4350c7` + 2 commits). Commit `68642d928` (local only; not pushed, merged or deployed).
- Live run: 2026-12-03 14:01–14:04 UTC (2026-12-04 01:01 Sydney), Windows 11, Debug builds, demo (in-memory) server with `HNMO_PORT_OFFSET=2000`, bridge on `127.0.0.1:18081`, admin on `127.0.0.1:18095`. Ports checked free before start; only processes I started were stopped. The c508 demo (8081/44406 …) and `qa-i129-pkg` were not touched (8081 and 44406 still listening afterwards, PIDs 26120/4056).
- `.github/workflows` not edited: snippets are in section 7.

## 1. Case table

| # | Case | Result | Evidence |
|---|---|---|---|
| 1 | Offset parse: unset/empty → 10000, `0` → off on purpose, `1..65534` used, non-numeric / negative / >65534 / int64 overflow → offset 0 **with an error** (no silent default) | PASS | `ProxyHeaderTest.ParseOffset` (14 cases) |
| 2 | Safe addition: `BridgePortFor` in 64-bit, `int.MaxValue` offset / port → null, no wraparound | PASS | `ProxyHeaderTest.BridgePortForDoesNotOverflow` |
| 3 | Invalid offset in the server: listener state `ConfigError` with reason; in the relay: connection refused with the reason; readiness reason shows it | PASS (unit) | `BridgeListenerHostTest.ConfigurationStates`, `RelayRoutingTests.InvalidOffsetIsRefusedWithItsReason` |
| 4 | `localhost` → `::1` first, `::1`, `::ffff:127.0.0.1`, `127.127.127.127` are all dialled as `127.0.0.1` | PASS (unit + live) | `RelayRoutingTests.LocalhostWhich…`; live: `host=::1 port=47902` and `host=localhost port=47904` → greeting `C1 0C F1 00` |
| 5 | Relay checks the **effective** port after the offset (45432+10000 = DB 55432 refused) | PASS (unit + live) | `RelayRoutingTests.EffectivePortIsCheckedAfterTheOffset`; live 45432 → 403 |
| 6 | Relay only reaches advertised game endpoints of a running Realm (snapshot allowlist); S9 port refused while S9 has no snapshot; 3389 refused | PASS (unit + live) | `RelayRoutingTests.OnlyGameEndpointsOfAKnownRealmAreRelayed`; live 3389/46506 → 403 "no game endpoint of a running Realm" |
| 7 | Offset mismatch relay ↔ server: relay uses the server's bound bridge port from the snapshot; mismatch named in readiness; server without bridge → refused with reason | PASS (unit) | `RelayRoutingTests.ServerWithoutBridgeListenerIsAnOffsetMismatch`, `RealmReadinessTests.OffsetMismatchIsSaidAsync` |
| 8 | `AlternativePublishedPort ≠ ListenerPort`: snapshot has advertised + bound; relay maps advertised → bound bridge of the right Realm | PASS (unit) | `BridgeGameServerListenerTest.AlternativePublishedPortIsInTheSnapshotAsync`, `RelayRoutingTests.AdvertisedPortIsMappedToTheBoundBridgePortOfItsRealm` |
| 9 | Fixture holds **ConnectServer** bridge port → snapshot `Retrying` with bind error; readiness names ConnectServer; `/health` ok; desktop hello ok; release → rebind ≤ deadline; relayed hello works | PASS (unit + live) | `BridgeBindFailureTest` (ConnectServer.Tests); live phase A→B: rebind 4.9 s |
| 10 | Fixture holds **GameServer** bridge ports → readiness names `GameServer 0 port 47902 (bridge 57902), greeting …(bridge Retrying: bind … failed)`; desktop player connects; release → rebind; relayed player gets PROXY address | PASS (unit + live) | `BridgeGameServerListenerTest.HeldBridgePortIsReportedAndRecoversAsync`; live phase B→C: rebind 4.3 s |
| 11 | Fixture holds **ChatServer** bridge port → readiness names `ChatServer port 47980 (bridge 57980), bridge-bind`; players' port accepts; release → rebind; relayed client gets PROXY address | PASS (unit + live) | `ChatBridgeBindFailureTest`; live phase C→D: rebind 2.9 s |
| 12 | After release: `/api/readiness` 200, Realm `ready`, all handshakes through `/relay` (server list → ConnectionInfo ×3 → greeting ×3) | PASS (live) | phase D, probe 0.5 s |
| 13 | Readiness state machine: `starting` → `unready` → `ready` → `degraded` (lost after ready) → `ready`; `Reset` on S9/Arena start/stop hides the Realm until a new probe passes | PASS (unit) | `RealmReadinessTests.*` |
| 14 | `/data/seasons.json`: `connect.s9`/`connect.arena` only when that Realm is web-ready; root `s9` keeps the asset-pack meaning; new `realms.{s6,s9,arena}.{state,ready}` | PASS (live for s6/off; S9 ready path NOT RUN) | live JSON in phase A–D |
| 15 | Bridge listener bound to 127.0.0.1 only (not reachable via the host's LAN IPv4) | PASS | `BridgeListenerHostTest.BridgeListenerIsLoopbackOnlyAsync` (ran, not ignored); live inventory: all 9 bridges `127.0.0.1` |
| 16 | No duplicate accept worker after rebind; stop is final (no rebind after stop, port freed) | PASS | `BridgeListenerHostTest.TakenPortIsRetriedAndRecoversAsync`, `StopEndsRetriesAsync` |
| 17 | `/api/internal/endpoints` local only: 200 from loopback program, 403 with a browser `Origin`, never through the website prefix | PASS (live) | `no-origin 200`, `with-origin 403` |
| 18 | Launcher `Ready` waits for S6 web readiness (90 s), else logs the failing endpoint and keeps desktop running | Implemented, NOT RUN end-to-end (packaged launcher not started) | `GameLauncher.cs:600-616` |
| 19 | Dual Realm S6.3 + S9 (+Arena) same host, S9 soft enable/disable loops, crash/restart, persistent DB profile | NOT RUN (needs packaged launcher + PostgreSQL + Data_S9; out of the free-port demo profile) | — |
| 20 | Web game E2E (Playwright), package smoke Windows/Linux/macOS | NOT RUN (CI / packaging runners) | snippets §7 |
| 21 | Suites: Network / ConnectServer / ChatServer / HNMO.Tests / Web.Tests / launcher / web unit | see §6 | |

## 2. What changed (files)

Server (`server/src`):
- `Network/ProxyHeader.cs:36-56,99-150,258-270` — `MaximumBridgePortOffset`, `ParseOffset` → `OffsetSetting(Offset, Error)`; `BridgePortOffsetError`; `BridgePortFor` in 64-bit (`:106`). Invalid → offset 0 + error, never a silent 10000.
- `Network/BridgeListenerHost.cs` (new) — one bridge `Listener` per primary port; `Start` (`:118`) binds once synchronously, a watch loop (`:213`) rebinds with backoff 250 ms → 5 s cap (`RetryDelay :108`, `MaximumRetryDelay :77`) and re-checks a bound listener every 1 s (covers a listener that closed itself). State `Off/Bound/Retrying/ConfigError/Stopped`, error, attempts, bound time. Stop (`:146`) is final under the same lock.
- `Network/EndpointRegistry.cs` (new) — per-process live snapshot (`EndpointSnapshot :49`): role, server id, client variant, primary bind/port/state, advertised host/port, bridge bind/port/state/error/attempts/bound time; `ProcessStartedUtc` identifies the start.
- `ConnectServer/ClientListener.cs:72-135`, `ChatServer/ChatServerListener.cs:58-95`, `GameServer/DefaultTcpGameServerListener.cs:133-170,250-300` — use `BridgeListenerHost`, register in the snapshot; GameServer registers advertised host/`PublishedPort` and binds the bridge next to the bound port; `Stop()` now stops the bridge even if the primary listener had already closed.
- `Web/AdminPanel/Auth/HostSetupEndpoints.cs:38,156-196` — `GET /api/internal/endpoints` (`IsAllowedCaller`: loopback, not via website prefix, no `Origin`/`Sec-Fetch-Site`, launcher token if set).

Bridge (`client/web/bridge`):
- `RelayRouting.cs` (new) — `PickAddress` (`:54`, loopback→127.0.0.1, IPv4 first) and `Decide` (`:89`): refused-port check before and **after** mapping (`:162`), allowlist from snapshots, advertised→bound bridge port per Realm, invalid offset refused, `0` → primary port without PROXY.
- `RealmEndpointCatalog.cs` (new) — polls each Realm's `/api/internal/endpoints` (S6 admin, S9 +1, Arena +2; disabled Realm forgotten → its ports leave the allowlist), snapshot max age 2 min.
- `RealmReadiness.cs` (new) — per-Realm probe through `/relay` (WebSocket, as a browser): CS hello + server list → per server a new CS connection with `ConnectionInfo` → GameServer greeting (`C1 .. F1 00`) with `encrypted=1`; chat = its bridge bind state from the snapshot (chat has no server greeting). 5 s deadline per step, no credentials. States `ready/starting/unready/degraded/off`, reason names role/id/port/bridge port/step + snapshot bind error, offset mismatch. `RealmReadinessService`: every 15 s when all ready, 3 s otherwise.
- `Program.cs:236-290` (offset read once with error, catalog, readiness, sources from live host settings), `:730-760` (relay uses `RelayRouting`), `:771-797` `GET /api/readiness` (host only; 200 all enabled Realms ready / 503; `?probe=1`), `:640-665` seasons.json gating. `/health` unchanged (liveness).
- `ControlEndpoints.cs:118-131` status `webGame` = S6 web readiness (+`webGameState/Reason`, `desktopReady`, `realms`); `:190-207` `/api/control/ports` adds every Realm's primary + bridge ports; `:247-251` sync returns `realms` besides `ok`.
- `GameLauncher.cs:600-616` Ready waits for S6 readiness (90 s); `:971,:1028` reset S9/Arena readiness on start/stop (route withdrawn before the stop).
- `RelayPorts.cs:22` also refuses the Arena admin port (+2).

Tests (new/extended): `Network.Tests/ProxyHeaderTest.cs`, `Network.Tests/BridgeListenerHostTest.cs`, `ConnectServer.Tests/BridgeBindFailureTest.cs`, `ChatServer.Tests/ChatBridgeBindFailureTest.cs`, `HNMO.Tests/BridgeGameServerListenerTest.cs` (+2), `Web.Tests/Bridge/RelayPortsTests.cs` (+8097), `launcher-tests/RelayRoutingTests.cs`, `launcher-tests/RealmReadinessTests.cs`. `BridgeIpPolicyTest` kept and passing.

Rebind vs. Realm restart: per-listener rebind was chosen. A Realm restart would drop every desktop session and in-memory state of that season while only the web path is broken; the rebind touches one socket, keeps the single `Listener` instance (one accept worker, handlers subscribed once) and has a defined recovery deadline: **≤ 5 s backoff cap + 1 s check, then ≤ 3 s readiness interval while unready ⇒ web ready again ≤ ~10 s after the port is released** (live: 2.9–4.9 s to rebind, readiness 200 on the next probe). Retries are unbounded in count but bounded in delay while the Realm runs; logged at the first failure and every 60th try.

## 3. Live run: commands

```powershell
# fixture holding bridge ports like a foreign program (released one group at a time)
powershell -File scratchpad\qa\hold-ports.ps1 -Dir scratchpad\qa      # 56406, 57901-57906, 57980 on 127.0.0.1
# server (demo, QA offset)
$env:HNMO_PORT_OFFSET=2000; $env:ASPNETCORE_URLS='http://127.0.0.1:18095'; $env:HNMO_DEVELOPER_HUB='off'; $env:HNMO_BRIDGE_PORT_OFFSET=10000
dotnet server\src\Startup\bin\Debug\HNMO.Startup.dll -demo -autostart -resolveIP:loopback
# bridge
dotnet run --no-build --project client\web\bridge\HNMO.Web.csproj -- --urls http://127.0.0.1:18081 --Launcher:WebPort=18081 `
  --Launcher:ConnectServerPort=46406 --Launcher:AdminUrl=http://127.0.0.1:18095 --Launcher:SavePath=<qa>\save `
  --Portal:ApiBaseUrl=http://127.0.0.1:18095 --GameName:AdminUrl=http://127.0.0.1:18095
# evidence per phase
curl http://127.0.0.1:18081/api/readiness?probe=1 ; curl /health ; curl /data/seasons.json ; TCP hello 46405/46406
Get-NetTCPConnection -State Listen | ? OwningProcess -in <server>,<bridge>,<holder>
```
Scripts and raw evidence: `C:\Users\nguye\AppData\Local\Temp\claude\5533083a9bf48040\b1315bef-9c1d-4014-b4e2-523969908afa\scratchpad\qa\` (`evidence.jsonl`, `sockets-A.txt`, `sockets-D.txt`, `endpoints-snapshot.json`, `relay-cases.txt`, `server.log`, `web.log`).

### Phases (PIDs: server 52456, bridge 29504, holder 49368)

| Phase (UTC) | Held | `/api/readiness` | Reason (excerpt) | `/health` | Desktop hello 46405/46406 | seasons `realms.s6` |
|---|---|---|---|---|---|---|
| A 14:02:38 | CS+GS+chat | 503 unready | `ConnectServer port 46406 (bridge 56406), hello/server-list: no answer within 5 s (bridge Retrying: bind 127.0.0.1:56406 failed: Only one usage …)`; chat also failing | ok | `C1 04 00 01` / `C1 04 00 01` | unready |
| B 14:03:25 (CS rebound 4.9 s) | GS+chat | 503 unready | `GameServer 0 port 47902 (bridge 57902), greeting: … (bridge Retrying …)`; GS 1/2 47904/47906 also failing; CS server-list OK | ok | ok / ok | unready |
| C 14:03:36 (GS rebound 4.3 s) | chat | 503 unready | `ChatServer port 47980 (bridge 57980), bridge-bind: bridge Retrying …`; CS + 3 greetings OK | ok | ok / ok | unready |
| D 14:03:47 (chat rebound 2.9 s) | none | **200 ready** | — (CS 9 ms, greetings 17–42 ms) | ok | ok / ok | ready |

Note in phase A the held port *accepts* TCP (the holder is a listener), so the relay's dial succeeds and the failure shows as "no answer"; the snapshot bind error is appended so the cause is explicit.

Live relay cases (`relay-cases.txt`): `127.0.0.1:46406`, `localhost:46406` → hello; `::1:47902`, `localhost:47904`, `127.127.127.127:47906` → greeting; `45432` (→ DB 55432), `3389`, `46506` (no S9) → 403 "no game endpoint of a running Realm"; `18095` → 403 "isn't a game server"; `example.org` → 403 not allowed.

Observation: the game servers register the advertised host `127.127.127.127` (`LoopbackIpResolver`, `-resolveIP:loopback`). The relay now dials any loopback as `127.0.0.1`, so this works for the bridge listeners bound to 127.0.0.1; I did not re-run the old relay to prove the pre-fix behaviour for that host.

## 4. Port table

Pairs are `primary → bridge` with `HNMO_BRIDGE_PORT_OFFSET=10000`. Bridges always `127.0.0.1`; primary listeners `0.0.0.0`.

| Component | Package / VPS package (source) | CI `web-e2e.yml` (source) | QA demo `HNMO_PORT_OFFSET=2000` (**verified live**, PIDs above) |
|---|---|---|---|
| HTTP `/relay` | 8080 (`0.0.0.0` default in package) | 8081 loopback | 18081 loopback (29504) |
| Admin S6 / S9 / Arena | 8095 / 8096 / 8097 loopback | 8095 | 18095 (52456); S9/Arena not run |
| PostgreSQL | 55432 loopback | in-memory | in-memory |
| S6 CS classic / web | 44405→54405 / 44406→54406 | same | 46405→56405 / 46406→56406 ✔ |
| S6 GS (3 servers × 2 endpoints) | 45901–45906→55901–55906 | same (seed) | 47901–47906→57901–57906 ✔ |
| S6 chat | 45980→55980 | same | 47980→57980 ✔ |
| S9 CS / GS / chat | 44505/44506→54505/54506, 46001–46006→56001–56006, 46080→56080 | not started | (would be 46505/46506, 48001–48006, 48080 → +10000) NOT RUN |
| Arena CS / GS / chat | 44605/44606→54605/54606, 46101–46106→56101–56106, 46180→56180 | not started | NOT RUN |

Count of bridge listeners per S6 Realm: **9** = 2 ConnectServer (classic + web) + 6 GameServer endpoints + 1 chat — confirmed by socket inventory (`sockets-D.txt`: 56405, 56406, 57901–57906, 57980, all 127.0.0.1, PID 52456) and by the snapshot. Why the earlier local report said 8: at `a20b52301` the ConnectServer and GameServer listeners log "Web bridge listener started, port …" on success, but `ChatServerListener.Start` logged nothing on success (only on failure), so a log-based count finds 8. Now every bridge logs start/rebind and appears in `/api/internal/endpoints`. Only the web CS (x406) and its GS endpoints (x902/x904/x906) are used by web players; the classic CS and GS endpoints x901/x903/x905 still get bridges.

Collision notes from source: upgraded DBs where `MoveServerPortsOutOfDynamicRange` kept `AlternativePublishedPort = 559xx` and moved `NetworkPort` to 459xx get bridge `559xx` = the published port; if a proxy really listens there the bridge shows `Retrying` with the reason (visible now instead of silent), and the relay maps the advertised port through the snapshot. Package 8080/8095–8097/55432 do not intersect any bridge range.

## 5. VPS topology guidance (no infra changed)

- Relay and Realm servers must share one host **and** one network namespace: the bridge listeners are on `127.0.0.1`; two containers on a bridge network each have their own loopback. Either run relay + servers on the host network / same pod, or one relay per Realm namespace and route the WSS path per Realm at the reverse proxy.
- Public: only HTTPS/WSS via the reverse proxy (WebSocket upgrade enabled, idle timeout > 20 s keep-alive). Admin (8095–8097), PostgreSQL (55432) and all bridge ports stay internal; do not NAT/port-forward any bridge port. Open primary game ports (44405/44406, GS, chat) only if desktop clients are served.
- Set `HNMO_KNOWN_PROXIES` to the reverse proxy's address so `X-Forwarded-For` gives the browser IP (`Program.cs` forwarded headers); otherwise every player is the proxy's IP in the PROXY line.
- Same `HNMO_BRIDGE_PORT_OFFSET` (or unset) for relay and all servers; an invalid value now disables bridges with an explicit error and readiness says so; a mismatch is reported in `/api/readiness`.
- Readiness for orchestration: liveness `GET /health`; readiness `GET /api/readiness` (loopback only — probe from the host/sidecar, not via the proxy). Do not route traffic to S9/Arena unless `realms[x].webReady`.
- Verify after deploy: `ss -ltnp` shows every bridge on `127.0.0.1` owned by the Realm PID; `curl -sf http://127.0.0.1:<web>/api/readiness?probe=1`; from outside, bridge ports must be closed.

## 6. Test runs (Debug, local Windows)

Command per suite: `dotnet test <project> -c Debug`; web: `npm run build && npm run test:unit` in `client/web`.

| Suite | Result | Notes |
|---|---|---|
| HNMO.Network.Tests | PASS 201 / skipped 4 / 205 | First run 1 FAIL: `ListenerTest.AtMostOnePendingAcceptPerGenerationAsync` timed out (10 s) while HNMO.Tests was building in parallel; `Listener.cs` is unchanged; rerun alone PASS. Treat as a load-sensitive flake. |
| HNMO.ConnectServer.Tests | PASS 16/16 | incl. `BridgeBindFailureTest` |
| HNMO.ChatServer.Tests | PASS 27/27 | incl. `ChatBridgeBindFailureTest` |
| HNMO.Tests | PASS 4241 / skipped 9 / 4250 | incl. `BridgeGameServerListenerTest` (+2), `BridgeIpPolicyTest` |
| HNMO.Web.Tests | PASS 1720/1720 | incl. `RelayPortsTests` (+8097) |
| HNMO.Launcher.Tests | 120 PASS / 1 FAIL | All new `RelayRoutingTests` and `RealmReadinessTests` pass. The FAIL is `LaunchProgressTests.ARedirectedOutputGetsPlainLinesWithoutCarriageReturns`: a `StringWriter` writes `\r\n` on Windows. That code is unchanged, so this fails on Windows only and is not caused by this change. I did not rerun the base commit to confirm this. |
| Web unit (`node --test`) | 251 PASS / 1 FAIL / 1 skipped | The FAIL is `launchers.test.mjs`: "macOS .command file must use LF line endings". The Windows checkout converts it to CRLF. No TS or launcher scripts were changed. Before the build, every file failed with `ERR_MODULE_NOT_FOUND public/js/*.js`, so you must run `npm run build` first. The tracked `world-editor.js` that the build rewrote was reverted. |

## 7. Workflow snippets (not applied)

`web-e2e.yml`, after "Start the server (demo) and the web client":
```yaml
      - name: Web readiness gate (relay handshakes, bridge listeners)
        run: |
          for i in $(seq 1 60); do
            curl -s -o "$RUNNER_TEMP/readiness.json" -w '%{http_code}' "$BASE_URL/api/readiness?probe=1" | grep -q 200 && break
            sleep 2
          done
          cat "$RUNNER_TEMP/readiness.json"
          curl -sf "$BASE_URL/api/readiness" > /dev/null
          curl -sf "$ADMIN_URL/api/internal/endpoints" | tee "$RUNNER_TEMP/endpoints.json"
          ss -ltnp | tee "$RUNNER_TEMP/listeners.txt"
          n=$(ss -ltn | awk '$4 ~ /^127\.0\.0\.1:(5440[56]|5590[1-6]|55980)$/' | wc -l)
          echo "bridge listeners: $n"; test "$n" -eq 9
```
(add `${{ runner.temp }}/readiness.json`, `endpoints.json`, `listeners.txt` to the artifact paths.)

Negative gate (new job or step before the server starts; proves the gate fails and recovers):
```yaml
      - name: Readiness goes red when a bridge port is taken, and recovers
        run: |
          python3 -c 'import socket,time;s=socket.socket();s.bind(("127.0.0.1",54406));s.listen();time.sleep(40)' &
          HOLD=$!
          (cd server/src/Startup && ASPNETCORE_URLS=http://127.0.0.1:8095 nohup dotnet run -c Release --no-build -- -demo -autostart -resolveIP:loopback > "$RUNNER_TEMP/server.log" 2>&1 &)
          (cd client/web/bridge && nohup dotnet run -c Release --no-build > "$RUNNER_TEMP/web.log" 2>&1 &)
          for i in $(seq 1 60); do curl -sf "$BASE_URL/health" >/dev/null && break; sleep 2; done
          sleep 20
          code=$(curl -s -o r.json -w '%{http_code}' "$BASE_URL/api/readiness?probe=1"); cat r.json
          test "$code" = 503 && grep -q '54406' r.json && curl -sf "$BASE_URL/health"
          wait $HOLD
          for i in $(seq 1 15); do curl -sf "$BASE_URL/api/readiness?probe=1" >/dev/null && exit 0; sleep 1; done; exit 1
```

`hnmo-package.yml` Windows smoke (after the existing 8080/8095 probes):
```powershell
$deadline = (Get-Date).AddMinutes(3)
do {
  try { $r = Invoke-WebRequest 'http://127.0.0.1:8080/api/readiness?probe=1' -UseBasicParsing -TimeoutSec 60; if ($r.StatusCode -eq 200) { break } } catch { $last = $_.ErrorDetails.Message }
  Start-Sleep 3
} while ((Get-Date) -lt $deadline)
if (-not $r -or $r.StatusCode -ne 200) { Write-Host $last; throw 'web readiness (relay handshake) failed' }
Get-NetTCPConnection -State Listen | ? { $_.LocalAddress -eq '127.0.0.1' -and $_.LocalPort -in (54405,54406,55901..55906 + 55980) } | ft
```
`client/web/tools/hnmo/smoke-unix-package.sh` (after the server is up):
```sh
for i in $(seq 1 60); do curl -sf "http://127.0.0.1:8080/api/readiness?probe=1" -o /tmp/readiness.json && break; sleep 3; done
curl -sf "http://127.0.0.1:8080/api/readiness" >/dev/null || { cat /tmp/readiness.json; exit 1; }
```

## 8. Residual risks / not done

- Dual-Realm (S6+S9+Arena) on one host, S9 enable/disable loops, crash/restart, persistent-DB profile, Playwright E2E, package smoke: NOT RUN here. The S9 gating in `seasons.json` and the reset on start/stop are unit-tested only.
- A probe round started before `Reset` may still store `ready` for a Realm being stopped (window ≤ one probe); disabling also removes it via `Enabled=false` on the next round.
- Readiness creates short-lived CS/GS connections every 15 s (3 s when unready); GS connections create a player object until disconnect (no login).
- A Realm whose admin panel does not serve `/api/internal/endpoints` (older binary, wrong token) is refused by the relay once any snapshot is known (fail-closed); without any snapshot the relay falls back to the shared offset computation.
- No preflight/`HostSettingsValidator` extension was done (brief item); actual binds are visible via snapshot + `/api/control/ports`.
- The probe checks chat only by its bridge bind state (chat sends no greeting); a protocol-level chat check needs an authenticated chat flow.

## Commit

`68642d928f097b0c368f0db213729829ec03a3f7` on `claude/readiness` (parent `a20b52301`), 22 files (+~2000 lines incl. tests). Local commit only: not pushed, no PR update, no merge or deploy, workflows untouched. Recommendation: still **NO-GO for bridge deployment acceptance** until §1 rows 18–20 (dual-Realm, S9 enable/disable, E2E, package smoke) are run on this SHA. The single-Realm readiness, rebind and routing items are now evidenced.
