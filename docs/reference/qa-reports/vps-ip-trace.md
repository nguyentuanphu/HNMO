# HNMO: VPS move / public IP change: source trace and deployment design

Read-only trace. Nothing was edited, built or run against HNMO ports.

| Checkout | Branch | HEAD (`git rev-parse HEAD`) |
|---|---|---|
| `D:\WorkSpace\HNMO-desktop` (PR #509) | `antigravity/desktop-client` | `d37896e6f26f528e151f4f48c9d42d6559385cfc` |
| `D:\WorkSpace\HNMO-c508` (PR #508) | `claude/508-smoke` | `02873505f64f2eafff4f1d16917edc63868df362` |

Paths: `D:` = `D:\WorkSpace\HNMO-desktop`, `C:` = `D:\WorkSpace\HNMO-c508`. **PROVEN** means read in code at that line. **HYPOTHESIS** means inferred and not run.

---

## Headline findings

1. **The packaged server always runs in "echo" mode.** The bridge launcher starts every Realm with the hard-coded flag `-resolveIP:loopback` (`C:client/web/bridge/GameLauncher.cs:838,1081`; `D:` the same at `:721,882`). A start flag wins over `RESOLVE_IP` and over the database setting, and it switches off runtime reconfiguration (`C:server/src/Network/IpAddressResolverFactory.cs:37,105-122`). So **`RESOLVE_IP` has no effect on a packaged HNMO**. The game servers register `127.127.127.127`. Then `ServerInfoRequestHandler` sees a loopback address that "is on the same host" and replies with **the local address the client used to reach the connect server** (`C:server/src/ConnectServer/PacketHandler/ServerInfoRequestHandler.cs:45-67`). PROVEN.
   - If the public IPv4 is bound on the VPS network card, the reply is correct for any IP, and it follows an IP change with no server setting. PROVEN by the logic above; HYPOTHESIS until tested on a real VPS.
   - Behind 1:1 NAT (the public IP is not on the network card, as on AWS, GCP, Azure, Oracle and DigitalOcean reserved IPs), the reply is the **private** address, so remote clients fail. The same happens in Docker (`DOTNET_RUNNING_IN_CONTAINER`, `:49,53`), where the client gets the cached `127.127.127.127`. PROVEN by the code path.
2. **The desktop client pins the game server to an IPv4 literal.** `ConnectionInfo` carries an IP literal. `ReconnectManager` caches it (`D:client/src/source/Network/Server/WSclient.cpp:663-667`, `ReconnectManager.cpp:82-97`) and probes **only that literal**, every 5 s, with no limit (`ReconnectManager.cpp:24,28,252-309,466-495`). After an IP change the in-game reconnect never succeeds. PROVEN.
3. **Fresh login:** dialling the connect server looks up a host name again through the OS (`D:client/ClientLibrary/DeferredTcpPipe.cs:141-145`, `Dns.GetHostAddressesAsync`). This works **only if `config.ini` holds a host name**. The launcher resolves `hnmo-server.json`'s host to IPv4 itself and passes `/u<literal>` (`D:server/src/ClientLauncher/Launcher.cs:113,141,183-209`), so a client started from the launcher stays on the old IP until it is restarted from the launcher. PROVEN.
4. **Desktop realm metadata is always plain `http://host:WebPort` and refuses redirects** (`D:client/src/source/GameLogic/SeasonNine/RealmDiscovery.cpp:585-590,725,746-750`). A reverse proxy that answers port 80 with a redirect to HTTPS breaks S9 discovery. PROVEN.
5. **c508 readiness gates S9 for the desktop client too.** `/data/seasons.json` advertises `connect.s9` only when the S9 Realm is web-ready (`C:client/web/bridge/Program.cs:644-656`). The desktop client dials only Realms with `state==Active && port>=1` (`RealmDiscovery.cpp:313-317,592-600,663-668`; `ServerSelWin.cpp:571-577`). Web readiness asks `ConnectionInfo` through `/relay` and dials the host it gets back (`C:client/web/bridge/RealmReadiness.cs:262-285`).
   - In echo mode that host is `127.0.0.1`, so readiness passes.
   - If someone advertises a public IP or host name instead (a gateway or NAT setup), the relay refuses the host unless it is in `RelayAllowedHosts` (`RelayRouting.cs:61-69`). Even when it is allowed, the relay dials it directly with no PROXY line or bridge listener (`RelayRouting.cs:109-113`). So **S9 disappears from `seasons.json` for both desktop and web**. PROVEN by the code path.
6. **Bugs found on the way (not fixed):**
   - `/u` is copied with `wcscpy` into `wchar_t g_lpszCmdURL[50]` without a bound. A host name of 50 or more characters overflows it (`D:…/Winmain.cpp:902,914`). PROVEN.
   - `ReceiveServerConnect` converts `Data->IP` with `ConvertFromUtf8(IP, Data->IP)` and no length limit (`maxSourceLength=-1`), into `wchar_t IP[16]` (`WSclient.cpp:614-615`, `MultiLanguage.cpp:60-80`). No packet length check was found on this path (HYPOTHESIS for the dispatcher at `WSclient.cpp:13497-13517`).
   - Port 44606 without `ServerRole` is classified as a game server: only 44288-44543 count as connect ports (`ConnectionKind.h:15-31`). PROVEN.

---

## 1. Client config path

| Step | Where | Status |
|---|---|---|
| Section and keys: `[CONNECTION SETTINGS]` `ServerIP`, `ServerPort`, `WebPort`, `ServerRole` (optional: `connect` or `game`) | `D:client/src/source/Data/GameConfig/GameConfigConstants.h:10,34-37` | PROVEN |
| Defaults: `localhost`, 44406, 8080, `""` | `GameConfigConstants.h:113-116`. The template ships only ServerIP and ServerPort (`client/src/bin/config.ini.template:14-16`) | PROVEN |
| Load: IP trimmed (empty gives the default), ports limited to 1-65535 | `GameConfig.cpp:80-86`; `GameConfigValidation.cpp:11-26` | PROVEN |
| Save writes IP, Port and WebPort; the role is never written but survives because ini writes are per key | `GameConfig.cpp:160-162` | PROVEN |
| File location: `<exe dir>/config.ini`, or `MU_CONFIG_PATH` only in `MU_ENABLE_CONTROL_SOCKET` builds | `GameConfig.cpp:28-56`; `GameConfigValidation.cpp:108-115`; `GameConfigConstants.h:182,185` | PROVEN |
| Windows: next to `Main.exe`. macOS: `Main.app/Contents/MacOS/config.ini`, inside the signed bundle | `ci.yml:1095-1099`; `WinApiShims.h:120-146` | PROVEN (path); HYPOTHESIS that writing there breaks signing or fails under /Applications |
| `SelectConnectServer`: `/u` and `/p` win, and the role becomes 0. Otherwise config.ini, with the role mapped to 1 (connect) or 2 (game) | `Winmain.cpp:1959-1980`, `GetConnectServerInfo` `:903-926` | PROVEN |
| Role fallback by port range | `Network/Server/ConnectionKind.h:15-31`; used at `LoginScene.cpp:292-298` | PROVEN |
| Launcher: `hnmo-server.json` {schemaVersion 1, displayName, host, port}, validation | `ClientLauncher/HostProfileLoader.cs:77-210`, `HostProfile.cs:21,26` | PROVEN |
| Launcher: resolves the host to the **first IPv4**, maps 127.0.0.1 to 127.127.127.127, writes the registry (best effort), then starts `Main.exe connect /u<ip> /p<port>` | `Launcher.cs:54-64,99-142,183-209` | PROVEN |

## 2. Realm switch and metadata

- The metadata host is always `szServerIpAddress`, the same host as the connect server. The scheme is always `http`, and the port is `WebPort` (default 8080) (`RealmDiscovery.cpp:585-590`). `seasons.json` carries **ports only, never hosts** (`RealmDiscovery.cpp:274-322`). So both Realms must sit behind one host name. PROVEN.
- `ServerSelWin::Show` does a blocking 500 ms GET of `/data/seasons.json`, then `RefreshRealmMetadata` (`ServerSelWin.cpp:196-222`). `SwitchRealmByKey` (`:542-636`) works in this order:
  1. `RefreshRealmMetadata` runs two GETs of 2.5 s each: `/data/seasons.json`, then `/website/data` or `/website/data/s9` (`RealmDiscovery.cpp:621-708`).
  2. `CanDialRealm` is checked.
  3. The port comes from discovery.
  4. `SwitchRealm` bumps the generation (`RealmDiscovery.cpp:1000-1023`).
  5. `ConnectForLogin(host, port, ConnectServer)` dials.

  HYPOTHESIS: these requests block the UI thread.
- **The fallback ports 44406, 44506 and 44606 are dead code.** `CanDialRealm` already requires `obs.port>=1` (`RealmDiscovery.cpp:599`), so `fallbackPort` at `ServerSelWin.cpp:580` is never used. **Arena always fails**: `RefreshRealmMetadataWithFetcher` returns WrongTarget for Arena (`RealmDiscovery.cpp:636-640`). PROVEN.
- Missing or bad metadata:
  - A network error, HTTP status other than 2xx, 3xx redirect, bad JSON, bad schema, duplicate port or wrong `worlds.season` leaves the realm undialable and shows "Realm is unavailable or disabled." (`RealmDiscovery.cpp:647-698`; `ServerSelWin.cpp:571-577`).
  - `s9:false`, or `connect.s9` null, gives Disabled (`RealmDiscovery.cpp:311-316`).
  - S6 keeps working with no metadata only in "classic direct mode" (`RealmDiscovery.cpp:845-851`, default true at `.h:199`). That mode is cleared by any Realm switch (`:1011`), so after S6 → S9 → S6 the S6 Realm needs metadata too. PROVEN.
- c508 readiness: `seasons.json` gives `connect.s6` always, and `connect.s9` and `connect.arena` only when enabled and `WebReady` (`C:client/web/bridge/Program.cs:631-664`). Readiness probes every 15 s, or every 3 s while not ready (`RealmReadiness.cs:400-430`). PROVEN.

## 3. Server advertisement

- Resolver choice, in order of precedence (`IpAddressResolverFactory.cs:105-123`):
  1. `-resolveIP:{loopback|public|local|<ip-or-host>}`
  2. env `RESOLVE_IP` (`local|public|loopback|<value>`; `:71-86`)
  3. `SystemConfiguration.IpResolver` and `IpResolverParameter` from the database (`Startup/Program.cs:791-800`)
  4. Development gives loopback; otherwise public.

  Runtime `Configure` works only for sources 3 and 4 (`:37`; `ConfigurableIpResolver.cs:56-64`). PROVEN.
- `ConfigurableIpResolver` builds the effective resolver lazily: an IP literal gives `CustomIpResolver`; anything else gives `HostNameIpResolver` (first non-loopback IPv4 of `Dns.GetHostEntryAsync`; `HostNameIpResolver.cs:36-49`). PROVEN.
- **When the address is resolved:** once, in `DefaultTcpGameServerListener.StartAsync` (`:134-136`), and again only on `ConfigurableIpResolver.ConfigurationChanged` (`:138-141,187-208`). That event fires from `ConfigurationChangeHandler.OnSystemConfigurationChanged` (`Startup/ConfigurationChangeHandler.cs:80-88`) and at startup (`Startup/Program.cs:194-198`), and is ignored for a start flag or env source. There is **no periodic refresh**: a `HostNameIpResolver` or `PublicIpResolver` advertises a stale IP until the listener or process restarts. PROVEN.
- Ports: the listener uses `endpoint.NetworkPort`, or the override `listenerPort` (`:101`). The published port is `AlternativePublishedPort>0 ? it : listener` (`:106`). The bridge listener is on `127.0.0.1:(listener + HNMO_BRIDGE_PORT_OFFSET)`, default offset 10000 (`:259-273`; `Network/ProxyHeader.cs:30,97-108`). Players' listeners bind `0.0.0.0` and are **IPv4 only** (`Network/Listener.cs:68,114`). PROVEN.
- Registration: `ConnectServer.RegisterGameServer` → `ServerListItem.EndPoint` set. `ConnectInfo` is a 22-byte `C1 16 F4 03`: address as UTF-8 in bytes 4-19 (zero-padded, from `IPAddress.ToString()`), port little-endian at 20-21 (`ConnectServer.cs:175-206`; `ServerListItem.cs:28,81-87`; `ConnectServerPacketsRef.cs:244,254-258`; `ByteSpanExtensions.cs:133-137`). PROVEN.
- `ServerInfoRequestHandler` (`:45-80`):
  - If the registered address is on the same host and it is not Docker and the client's `LocalEndPoint` differs from it, the handler echoes `LocalEndPoint.Address` with the registered port.
  - Otherwise it sends the cached bytes.
  - `IsOnSameHost` is true for loopback, or for an address in a process-lifetime cache of `Dns.GetHostAddresses(hostname)` (`IpAddressExtensions.cs:24-38`). HYPOTHESIS: that cache is stale after a network card change without a restart.
  - An IPv6 `LocalEndPoint` (longer than 16 bytes) would make `WriteString` throw. The listener is IPv4 only, so this can't happen today.
- Port table (`HostSettings.cs:20-45`; `HnmoSeasonInstance.cs:31-34,94-99`; `DataInitializationBase.cs:311-346`):

| Role | S6.3 | S9 (+100) | Arena (+200) | Bridge (127.0.0.1, +10000) | Public? |
|---|---|---|---|---|---|
| Connect server | 44406 | 44506 | 44606 | 54406 / 54506 / 54606 | yes |
| Game servers | 45901… (one per server and client) | 46001… | 46101… | 55901… / 56001… / 56101… | yes |
| Chat | 45980 | 46080 | 46180 | 55980 / 56080 / 56180 | yes |
| Admin panel | 8095 | 8096 | 8097 | – | **no** |
| PostgreSQL | 55432 | (same instance) | | – | **no** |
| Web bridge | 8080 (`WebUrls`) | | | – | only via reverse proxy |

The S9 and Arena game ports assume the +100 and +200 offsets apply to game and chat ports as they do to the connect port (HYPOTHESIS; the offset code was read only for connect, admin and database). Port 44405 was not traced.

## 4. Client decode of ConnectionInfo

- Desktop struct `PRECEIVE_SERVER_ADDRESS` {3-byte header, SubCode, `char IP[15]`, `WORD Port`} sits outside any `#pragma pack(1)` block (`WSclient.h:1013-1018`; pack blocks end at `:798` and resume at `:1178`). With natural alignment, IP is at 4-18, byte 19 is padding and Port is at 20. That matches the server's layout, and byte 19 is the server's 16th address byte (always NUL for IPv4). PROVEN layout. It works by alignment luck, not by design.
- `ReceiveServerConnect`:
  - The conversion reads until NUL with no limit, into `wchar_t IP[16]` (`WSclient.cpp:613-615`; `MultiLanguage.cpp:60-80`). For IPv4 this is at most 15 characters plus NUL, so it is OK. A short or malformed packet could overread. HYPOTHESIS: no size guard was found.
  - Then: generation and pending-choice guard (`:618-622`), `DeleteSocket`, `CreateSocket(IP, Port, GameServer)` (`:623-631`).
- The web reads the same packet via generated packet definitions: `ConnectionInfo {IpAddress, Port}` (`C:client/web/src/net/session.ts:43,135-142`). Readiness reads `ASCII(info,4,16).TrimEnd('\0')` and the port at 20-21 LE (`RealmReadiness.cs:265-267`). PROVEN.
- **The web reconnect probe already re-asks the connect server every time**: `probeGameServer` → `fetchGameServerAddress(relay, connect, serverId)` → greeting (`C:client/web/src/main.ts:3901-3911`). PROVEN. This is the model for desktop rediscovery.

## 5. Reconnect after an IP change: exact behaviour

Packaged echo mode, public IP on the network card, the DNS A record moved to the new IP.

| Situation | What happens | Status |
|---|---|---|
| **In-game drop** | `RequestBegin` → Probing. `StartStandby` dials `m_serverIp` (the IPv4 literal echoed when the game server was picked) every 5 s, forever (`ReconnectManager.cpp:134-154,252-309`). After teardown, `UpdateRetrying` redials the same literal every 5 s (`:466-495`). A literal never goes through DNS (`DeferredTcpPipe.cs:143-145`). **It never reaches the new VPS.** The dialog stays until the player presses Cancel → `Abort` → login scene (`:517-534`). | PROVEN |
| **Login scene after Cancel, client started from config.ini with a host name** | `LoginScene` dials `szServerIpAddress:g_ServerPort` (`LoginScene.cpp:290-298`). `DeferredTcpPipe` resolves the name through the OS (DNS cache and TTL apply). The connect server echoes the **new** local IP (`ServerInfoRequestHandler.cs:52-67`). Picking a server dials the new IP. **Works.** The S9 metadata GET also uses the host name, so it follows. | PROVEN (code); HYPOTHESIS until tested |
| **Login scene, client started by the launcher** | `szServerIpAddress` is the IPv4 the launcher resolved (`Launcher.cs:113,141`; `Winmain.cpp:1963-1967`). Every dial, including the metadata HTTP request, goes to the old IP. **Broken until the player restarts from the launcher.** | PROVEN |
| Game server lost on the login scene | `LoginSceneReconnect` → `GameLoginSceneLink::Connect(Game)` uses the cached literal (`GameLoginSceneLink.cpp:58-81,118-127`). Same as the in-game case. | PROVEN |
| Server restarted with `-resolveIP:<hostname>` before DNS updated (manual or NAT setup) | `HostNameIpResolver` resolves once at start, so the old IP is advertised until the next restart. Echo does not apply, because the registered address is not on this host. | PROVEN |

## 6. Web bridge (c508)

- `/relay?host&port&encrypted`:
  - Resolves the host, then `PickAddress` lets it through only if its name or address is in `RelayAllowedHosts` (default `["127.0.0.1","localhost"]`), or it is loopback while `RelayAllowLoopback`. Loopback is dialled as `127.0.0.1` (`Program.cs:715-767,800-818`; `RelayRouting.cs:54-78`; `HostSettings.cs:65-70`).
  - Ports go through the refused list: database, admin and web (`Program.cs:267-268`).
  - A loopback target must be an advertised endpoint of a running Realm, and is mapped to its bridge port with a PROXY line (`RelayRouting.cs:115-167`).
  - A **non-loopback target is dialled directly with no PROXY line** (`:109-113`).
- Readiness walks the real browser route through its own `/relay`: hello and server list, then `ConnectionInfo` per server, then the greeting through `/relay` to the advertised host (`RealmReadiness.cs:223-329`).
- **In a VPS topology:**
  - **Echo mode:** the bridge dials the connect server at 127.0.0.1, so the echo is `127.0.0.1`, which is loopback and goes to the bridge listener. The web path is independent of the public IP. PROVEN by the code path.
  - **Non-echo (gateway or NAT with a public `-resolveIP`):** the advertised public IP is refused unless allowed. If allowed, the bridge hairpins to its own public IP without a PROXY line, so the login history loses the browser's address, and readiness depends on the provider allowing hairpin. If readiness fails, S9 is hidden from both clients. PROVEN (code); hairpin is a HYPOTHESIS that depends on the provider.
- The reverse proxy must forward `X-Forwarded-*`, and `HNMO_KNOWN_PROXIES` or `HNMO:KnownProxies` must list it, so the browser address is right (`Program.cs:313-331`). PROVEN.

---

## (a) Recommended topology

**Design rule:** one stable host name for everything; keep echo mode; the public IPv4 on the VPS network card.

1. **DNS:** `play.example.com` A → public IPv4, TTL 60-300 s. **No AAAA**: listeners are IPv4 only. With an AAAA record, `DeferredTcpPipe` may try IPv6 first and only fall back after its attempt delay.
2. **Public IP:** best is a provider floating or reserved IP **configured on the network card** (for example a secondary address). A move then means reattaching the IP, and DNS never changes. If the provider only offers NAT IPs (AWS EIP, GCP, Azure, Oracle, DO reserved IP), see the "gateway or NAT" note below.
3. **Both Realms on the same host name.** The client can't do otherwise: `seasons.json` has ports only. S6.3 is 44406, S9 is 44506, Arena 44606 (optional).
4. **HTTPS and WSS on 443** through a reverse proxy to `127.0.0.1:8080`. **Plain HTTP on 80 must serve `/data/seasons.json` and `/website/data*` with no redirect**, because the desktop client refuses redirects and has no HTTPS option. The desktop `WebPort` is then 80.
5. Admin (8095-8097), database (55432), web 8080 and bridge listeners (54406+, 55901+) stay private. The bridge listeners already bind 127.0.0.1.

`config.ini` (desktop, both Windows and macOS):
```ini
[CONNECTION SETTINGS]
ServerIP=play.example.com
ServerPort=44406
ServerRole=connect
WebPort=80
```
`hnmo-server.json` (launcher). This works today, but it pins the IP for the client's lifetime, so prefer config.ini until the launcher passes host names:
```json
{ "schemaVersion": 1, "displayName": "HNMO", "host": "play.example.com", "port": 44406 }
```
`save/hnmo-settings.json` (server host), relevant fields:
```json
{
  "WebPort": 8080,
  "WebUrls": "http://127.0.0.1:8080",
  "AdminPort": 8095,
  "ConnectServerPort": 44406,
  "DatabasePort": 55432,
  "PublicAddress": "play.example.com",
  "RelayAllowedHosts": ["127.0.0.1", "localhost"],
  "RelayAllowLoopback": true,
  "SeasonNineEnabled": true,
  "ArenaEnabled": false,
  "OpenBrowserUrl": "https://play.example.com/"
}
```
(`PublicAddress` is informational only: `HostOverviewService.cs:34`, `HostProfile.razor.cs:83`. It does not drive advertisement. Binding `WebUrls` to loopback is a HYPOTHESIS to check against the launcher's port self-check at `Program.cs:132-160`.)

**RESOLVE_IP values:**
- **Packaged:** none for S6 and none for S9. It is ignored because the launcher passes `-resolveIP:loopback`, and echo mode is what we want.
- **Manual or unpackaged servers on a network-card IP:** `RESOLVE_IP=loopback` for both, which gives the same echo behaviour.
- **Gateway or NAT:** `RESOLVE_IP=play.example.com` for both Realm processes. This also needs three changes:
  - the launcher must stop forcing loopback;
  - a small server change: echo when the client's `LocalEndPoint` is loopback, else advertise the public name;
  - a restart after any IP change, because resolution happens only at start.

**Firewall (inbound TCP), generic:**
```
allow 80,443                         # reverse proxy
allow 44406, 45901-45920, 45980      # S6.3 connect / game / chat (size the game range to your server count)
allow 44506, 46001-46020, 46080      # S9
allow 44606, 46101-46120, 46180      # Arena, only if ArenaEnabled
allow 22 from <admin IPs>
deny  8080, 8095-8097, 55432, 54406-56199 and everything else
```
**Reverse proxy (generic, nginx-style):**
```
server :443 tls  play.example.com
  location /        -> http://127.0.0.1:8080  (Upgrade/Connection headers for /relay WebSocket; X-Forwarded-For/Proto/Host)
server :80 play.example.com
  location = /data/seasons.json   -> http://127.0.0.1:8080   (no redirect, no cache)
  location ^~ /website/data       -> http://127.0.0.1:8080   (no redirect)
  location /                      -> 301 https://play.example.com$request_uri
bridge env: HNMO_KNOWN_PROXIES=127.0.0.1
```
**Gateway or NAT note:** a plain TCP gateway (cloud load balancer or HAProxy on a stable IP) in front of the game ports breaks echo. The server then sees the gateway's target address. It also needs the server tweak above and every game port forwarded. Prefer a network-card-bound floating IP.

## (b) What breaks when the public IP changes, and bounded desktop rediscovery

**What breaks:**
- In-game and login-scene reconnects keep dialling the old literal forever.
- Clients started by the launcher keep the old IP for connect and metadata until restarted.
- Server-side, only non-echo setups (hostname or public resolver) go stale until restart.
- DNS TTL and OS caches delay even fresh logins.
- Web players are unaffected server-side; browsers follow DNS.

**Smallest client change: bounded rediscovery on reconnect failure (design only, no code).**
1. **Remember the server ID.** Add `serverId` to `ConnectAttempt` (`WSclient.cpp:399-408`) and set it in `ReceiveServerConnect` (`:618-631`; the ID is what `ConsumeValidPendingServerChoice` consumed, which needs a variant that returns it, `RealmDiscovery.cpp:924-950`). Extend `ReconnectManager::CacheServer(ip, port, generation, serverId)` (`ReconnectManager.cpp:82`, call site `WSclient.cpp:665`).
2. **Trigger.** Count consecutive failed standby dials in `PollStandby` (`ReconnectManager.cpp:311+`) and failed `UpdateRetrying` dials (`:488-494`). After 2 failures, roughly 10 s, enter a new `Phase::Rediscovering` once. Allow at most 3 rediscoveries per reconnect, then `Abort()` to the login scene with a message. Each rediscovery has one 10 s deadline.
3. **Rediscover.**
   - Capture `gen = m_realmGeneration`.
   - `OpenConnectionForLater(szServerIpAddress, RealmSessionCache::ActiveConnectPort() or g_ServerPort, ConnectServer)`. This dials the **bootstrap host name** again, so `DeferredTcpPipe` re-resolves it.
   - On the hello, send `ConnectionInfoRequest(serverId)` once.
   - Optional first step for S9: `RefreshRealmMetadata` to pick up a changed connect port.
4. **Route the answer.** At the top of `ReceiveServerConnect` (`WSclient.cpp:611`):
   - Check `Size >= 22` and NUL-terminate within 16 bytes before converting.
   - If `ReconnectManager::IsRediscovering()`, call `OnRediscovered(ip, port)` and return, bypassing the pending-choice path.
   - A server-list reply (ID gone) or `F4 05` busy means `Abort` to the server list.
5. **Apply.** Drop the result if `!IsCurrentGeneration(gen)`, if Cancel was pressed, or if the endpoint is unchanged. Otherwise set `m_serverIp`/`m_serverPort` with the same generation, close the connect-server connection, and go back to Probing. The existing standby, TakeStandby and **one login per attempt** path stays unchanged (`StandbyCheck.h`, `ReconnectManager.cpp:368`). The rediscovery connection is ConnectServer-kind and never sends a login.
6. **Launcher companion.**
   - Pass the host **name** in `/u` when the profile holds a name (`Launcher.cs:113,141`).
   - In the client, size `g_lpszCmdURL` to 256 with a bounded copy (`Winmain.cpp:902,914`).
   - The same rediscovery then covers launcher starts.
7. Optional: do the same for the login-scene game reconnect (`GameLoginSceneLink::AddressOf(Game)`, `:118-127`), falling back to the connect server's list.

## (c) QA plan for cutover and rollback on one Windows machine, without DNS or network changes

**Doable locally:**
- **Loopback aliases.** Windows treats all of 127.0.0.0/8 as loopback with no setup (HYPOTHESIS; verify with a QA listener on 127.0.0.2). These stand in for "old VPS" 127.0.0.2 and "new VPS" 127.0.0.3.
- **QA fake Realm (test double).** The real servers bind `0.0.0.0` (`Listener.cs:68`) and can't be made reachable on one 127.x address but not another. So use a small console tool that binds **specific** 127.x addresses on **QA-only ports** (for example connect 47406/47506, game 47901/48001; never 44405, 44406, 55901+, 8081, 8095, 18081). It speaks:
  - hello `C1 04 00 01`;
  - server list `C2 F4 06`;
  - `ConnectionInfo` `C1 16 F4 03`, echoing its own `LocalEndPoint`;
  - a game greeting `C1 F1 00`;
  - it **counts login packets** (`C3 … F1 01`, without decrypting);
  - it serves `seasons.json` and `/website/data*` over HTTP on a QA port.
- **Test resolver for the QA client only.** The client uses the OS resolver (`DeferredTcpPipe.cs:145`, libcurl in `RealmDiscovery.cpp:710-759`). Add a QA-only host map, for example `MU_QA_HOST_MAP=play.qa.test=127.0.0.2`, compiled only with `MU_ENABLE_CONTROL_SOCKET`. Apply it in `DeferredTcpPipe.ConnectAsync` (before `Dns.GetHostAddressesAsync`) and in `FetchHttpJson` (`CURLOPT_RESOLVE`). Use `MU_CONFIG_PATH` for a QA config.ini. No hosts file and no system DNS change.
- **Cases:**
  1. Fresh login via the host name gets the fake's echoed IP.
  2. Switch to S9 (port 47506 from the fake's `seasons.json`).
  3. **Cutover in game:** kill the 127.0.0.2 fake, point the map at 127.0.0.3, start the 127.0.0.3 fake. Expect rediscovery within its bound, a single login on the new fake, and the generation guard honoured. Also test a Realm switch during rediscovery.
  4. **Rollback:** point the map back to 127.0.0.2.
  5. Failure bounds: fakes down, so expect Abort after the cap; server ID missing; busy reply; malformed or short `ConnectionInfo`.
  6. Launcher path with `/u<name>`.
  7. Redirect on the metadata port gives "unavailable".
- **Baseline today, without client changes:** case 3 should show endless probing of 127.0.0.2. That confirms §5.

**Needs real infrastructure:**
- Real login and character join against the new IP.
- Echo behaviour with a network-card-bound public IP vs NAT.
- Floating-IP reattach timing.
- DNS TTL and resolver caching in the wild.
- Reverse proxy, TLS and WSS, firewall rules.
- Hairpin behaviour for any non-echo setup.
- macOS bundle config writes.

Suggested setup: one staging VPS pair (or one VPS plus a floating IP) with `play.staging.example.test` at TTL 60, run as a cutover drill.
