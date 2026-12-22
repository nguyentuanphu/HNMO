# Hosting HNMO on a VPS or behind a router (public IP)

This guide covers running the packaged HNMO folder on a machine that players reach over the internet.

Every port and setting below was checked in the code on branch `claude/vps-ip`. Each fact names its source file. Values marked **default** can be changed: a database created through the admin panel's install page can have a different number of game servers, and `ConnectServerPort` can be moved.

Nothing here was tested on a real VPS. See "What is verified" at the end.

## 1. Pick the topology

| Situation | Setting | What players are told |
|---|---|---|
| **A. The public IPv4 is on the machine's network card** (most VPS plans, a dedicated server, a "floating IP" added as a secondary address) | nothing: leave `GameAddress` empty (the default) | the address they connected to. This works for any IP, and it follows an IP change without a setting. |
| **B. Gateway / NAT: the public IP is on a router or cloud NAT, not on the card** (a home router with port forwarding; cloud "elastic", "reserved" or "external" IPs that are 1:1 NAT) | `GameAddress` = your DNS name, your public IPv4, or `public` | internet players: that public address. Players on the same machine or the LAN: the address they used. |

How to tell which one you have: run `ipconfig` (Windows) or `ip addr` (Linux) on the server. If the public IP is listed, you are in **A**. If only a private address shows (10.x, 172.16-31.x, 192.168.x), you are in **B**.

Why it matters: the connect server sends each player the game server's address (`ConnectionInfo`). In A, the player gets back the address it used (`ServerInfoRequestHandler`, `AdvertisedAddressPolicy`). Behind NAT, that address is the private one, and remote players can't reach it.

## 2. DNS

- Create one name for everything, for example `play.example.com`: **A record** → your public IPv4, TTL 60-300 s.
- **No AAAA record.** All player listeners are IPv4 only (`Network/Listener.cs`, bound to `0.0.0.0`). The connection info carries an IPv4 text of at most 15 characters.
- All Realms must share this one name. The desktop client reads Realm ports from `/data/seasons.json`, which has **ports only, no host names** (`RealmDiscovery.cpp`, `ParseSeasonsJson`).

## 3. Ports (EN / VI)

Season 9 (`s9`) adds **100**, Arena (`arena`) adds **200**, and Classic 0.97d (`classic`) adds **300** (`ClassicPortOffset` when enabled) to the connect, game and chat ports (`HnmoSeasonInstance.SeasonNinePortOffset/ArenaPortOffset/ClassicPortOffset`). `Startup/Program.cs` `MoveSeasonNinePortsAsync` shifts `ConnectServerDefinition`, `GameServerEndpoint` and `ChatServerEndpoint`.

Default ports of a new database (`DataInitializationBase.cs`): 3 game servers × 2 client definitions = 6 game ports per Realm (`45901-45906` base), connect server `44406` (plus optional `44405` for an external Classic Windows client definition), and chat server `45980`.

| Role | S6.3 (`s6`, base) | S9 (`s9`, +100) | Arena (`arena`, +200) | Classic 0.97d (`classic`, +300) | Open to the internet? |
|---|---|---|---|---|---|
| Web game & metadata (`WebUrls`) | 8080 (direct) or 443 (with 80 → 443) behind reverse proxy/tunnel | | | | **yes** (8080 direct, or 443/80 via proxy) |
| Connect server (HNMO desktop & web) | 44406 | 44506 | 44606 | 44706 | **yes** |
| Connect server (external Classic Windows client) | 44405 | 44505 | 44605 | 44705 | **optional** (only if you use an external Classic Windows client) |
| Game servers | 45901-45906 | 46001-46006 | 46101-46106 | 46201-46206 | **yes** |
| Chat server | 45980 | 46080 | 46180 | 46280 | **yes** |

- **Optional:** Only if you use an external Classic Windows client (1.04.03 / 0.97d): TCP `44405` (`+100` S9 `44505` / `+200` Arena `44605` / `+300` Classic `44705`).
- Internal admin panels, web-bridge listeners (`+10000`), and the PostgreSQL instance bind to loopback (`127.0.0.1`) only and **must never be opened or forwarded** in any firewall.
- If you created more game servers, open their ports too. The admin panel lists every endpoint.

**Tiếng Việt (Cổng TCP công khai):**
- **Web:** `8080` (trực tiếp), hoặc `443` (kèm chuyển hướng `80` → `443`) sau reverse proxy / tunnel.
- **Desktop (TCP công khai theo từng cụm đang bật):**
  - **Season 6.3 (`s6`, gốc):** Connect `44406`, Game `45901-45906`, Chat `45980`
  - **Season 9 (`s9`, `+100`):** Connect `44506`, Game `46001-46006`, Chat `46080`
  - **Arena (`arena`, `+200`):** Connect `44606`, Game `46101-46106`, Chat `46180`
  - **Classic 0.97d (`classic`, `+300`):** Connect `44706`, Game `46201-46206`, Chat `46280`
- **Tùy chọn:** Chỉ mở nếu dùng client Classic Windows bên ngoài (1.04.03 / 0.97d): TCP `44405` (`+100` S9 `44505` / `+200` Arena `44605` / `+300` Classic `44705`).
- Tuyệt đối không mở các cổng nội bộ chỉ nghe loopback (`127.0.0.1`) như trang quản trị (admin), web-bridge hay cơ sở dữ liệu.

**Firewall (inbound TCP), generic:**

```
allow 8080 (direct) or 80, 443         # web game, website, desktop metadata (443 with 80->443 behind reverse proxy/tunnel)
allow 44406, 45901-45906, 45980        # Season 6.3 (s6, base)
allow 44506, 46001-46006, 46080        # Season 9 (s9, +100), if SeasonNineEnabled
allow 44606, 46101-46106, 46180        # Arena (arena, +200), if ArenaEnabled
allow 44706, 46201-46206, 46280        # Classic 0.97d (classic, +300), if ClassicEnabled
allow 22 (or RDP 3389) from your own IPs only
deny everything else
```

**RHEL / Oracle Linux / Fedora (`firewalld`):**

```bash
# Direct web (8080) + Season 6.3 desktop ports (behind reverse proxy/tunnel, replace --add-port=8080/tcp with --add-port=80/tcp --add-port=443/tcp):
sudo firewall-cmd --permanent --add-port=8080/tcp --add-port=44406/tcp --add-port=45901-45906/tcp --add-port=45980/tcp
# Add +100 (S9), +200 (Arena), and +300 (Classic 0.97d) for each enabled secondary realm:
# sudo firewall-cmd --permanent --add-port=44506/tcp --add-port=46001-46006/tcp --add-port=46080/tcp
# sudo firewall-cmd --permanent --add-port=44606/tcp --add-port=46101-46106/tcp --add-port=46180/tcp
# sudo firewall-cmd --permanent --add-port=44706/tcp --add-port=46201-46206/tcp --add-port=46280/tcp
sudo firewall-cmd --reload
```

**Gateway / NAT (B):** forward the same public ports to the same private ports on the server (same number outside and inside). The advertised port is the listener's own port; there is no port mapping.

## 4. Server settings (`save/hnmo-settings.json`)

| Key | Default | Set it to |
|---|---|---|
| `GameAddress` | `""` | A: leave empty. B: `play.example.com`, your public IPv4, or `public` (asks a public IP service, api.ipify.org). |
| `GameAddressRefreshSeconds` | `300` | How often a name or `public` is looked up again (30-86400; 0 = off). A fixed IPv4 is never looked up. |
| `PublicAddress` | `localhost` | `play.example.com`. Shown in the admin panel only; it does not change what players are told. |
| `WebUrls` | `http://0.0.0.0:8080` | `http://127.0.0.1:8080` when everything goes through the reverse proxy. The readiness probes use whatever address the bridge listens on (`Program.cs`, `ApplicationStarted`), so loopback works (code reading). |
| `OpenBrowserUrl` | `http://localhost:8080/` | `https://play.example.com/` (optional) |
| `RelayAllowedHosts` / `RelayAllowLoopback` | `["127.0.0.1","localhost"]` / `true` | leave as is. In both A and B the web bridge reaches the game servers over loopback. |
| `SeasonNineEnabled`, `ArenaEnabled` | `false`, `false` | as you need |

Validation (`HostSettingsValidator`): `GameAddress` must be empty, `public`, an IPv4 address or a DNS name. A URL, a port or IPv6 is refused.

Both `GameAddress` and `GameAddressRefreshSeconds` can also be set in the admin panel: **Host settings** (`/host-settings`, on the host computer only), fields "Game address" and "Look up again every (s)". The page checks them with the same rules before it saves, and a change applies after **Restart**.

**What `GameAddress` does** (`client/web/bridge/ServerStartArguments.cs`): every Realm's server program starts with `-resolveIP:<GameAddress>` (or `-resolveIP:public`) instead of `-resolveIP:loopback`, plus:
- `HNMO_GATEWAY_MODE=1`
- `HNMO_ADDRESS_REFRESH_SECONDS=<GameAddressRefreshSeconds>`

The file is read again at each server start, so a change applies after **Restart** in the control page.

**In gateway mode** (`Network/AdvertisedAddressPolicy.cs`), both the game server address (connect server) and the chat server address (friend chat) follow these rules:
- a connection that arrived on loopback, including the web bridge's, gets the loopback address it used;
- a client from a private network (10/8, 172.16/12, 192.168/16, 169.254/16) gets the machine's address it used;
- every other client gets the public address.

**Refresh and fail-safe startup** (`server/src/GameServer/DefaultTcpGameServerListener.cs`, `server/src/Network/ConfigurableIpResolver.cs`, `server/src/Network/PublicIpResolver.cs`, `server/src/Network/AdvertisedAddressRefresher.cs`, `server/src/Startup/AdvertisedAddressRefreshService.cs`, `server/src/ConnectServer/ConnectServer.cs`; commits `d43b0ddb7`, `040f50c9a`, `ca0eda23b`):
- **Non-blocking socket bind & ConnectServer registration (`040f50c9a`):** `DefaultTcpGameServerListener.StartAsync` binds the primary TCP listener, the loopback WebSocket bridge listener, and `EndpointRegistry` first, before running any external HTTP lookup. It then calls `ConfigurableIpResolver.ResolveInitialNonBlockingAsync()`, which waits at most `InitialLookupWaitBudget` (**250 ms** default) on `RunInitialLookupLockedAsync`.
- **250 ms fail-safe fallback (`d43b0ddb7`, `040f50c9a`):** If the initial public IP lookup fails or does not complete within **250 ms** (while `LookupTimeout` for an individual lookup stays 15 s), `ResolveInitialNonBlockingAsync` immediately returns `FallbackAddress` (`127.127.127.127` / `LoopbackIpResolver.LoopbackAddress`, sets `IsUsingFallback = true`) and registers the game server right away so listener startup and `ConnectServer` registration never block. Clients on the same host and LAN keep receiving the local address they connected on while external lookups retry in the background.
- **Ordered HTTPS provider failover (`ca0eda23b`, `040f50c9a`):** `PublicIpResolver` tries `https://api.ipify.org/?format=text`, `https://ipv4.icanhazip.com/`, and `https://checkip.amazonaws.com/` in order (overridable via `HNMO_PUBLIC_IP_URLS`) with 4 s per-provider timeouts and strict IPv4 parsing that rejects HTML/XML error pages, JSON bodies, and IPv6 literals.
- **Automatic backoff recovery even when `GameAddressRefreshSeconds = 0` (`040f50c9a`):** `AdvertisedAddressRefreshService` always starts `AdvertisedAddressRefresher` whenever `ConfigurableIpResolver.IsRefreshable` is true (with nullable steady interval: `null` when `GameAddressRefreshSeconds = 0`). While `IsUsingFallback` is active, `AdvertisedAddressRefresher` runs fast exponential backoff retries (**2 s, 5 s, 15 s, 30 s, 60 s**) until a real public IPv4 is obtained, even if steady periodic refresh is off (`0`); once steady periodic refresh is off, the loop stops after leaving fallback.
- **Atomic re-registration without server-list drop gaps (`040f50c9a`):** When `ConfigurableIpResolver` detects a new address (including recovery from `127.127.127.127` or a steady-interval IP change), it logs `"The advertised address changed from … to …"` once, raises `AddressChanged`, and `ConnectServer.RegisterGameServer` updates `ServerListItem` and `ConnectInfos` atomically in place without removing existing entries. A subsequent failed steady refresh keeps the last good address and logs one warning until a lookup succeeds again.

**Servers run without the launcher** use the same switches by hand:
- `-resolveIP:<name|ip|public>` or env `RESOLVE_IP`;
- `HNMO_GATEWAY_MODE=1`;
- `HNMO_ADDRESS_REFRESH_SECONDS`.

A start parameter or `RESOLVE_IP` wins over the database's `SystemConfiguration.IpResolver` (`IpAddressResolverFactory.cs`).

## 5. Reverse proxy and TLS for the web

The browser game and website run on the bridge (default port 8080). Put a TLS reverse proxy (nginx, Caddy, IIS ARR) in front of it:

- **443 (HTTPS):** everything → `http://127.0.0.1:8080`.
  - WebSocket upgrade must pass for `/relay`: the browser's game connection (`Program.cs`, `app.Map("/relay")`).
  - Send `X-Forwarded-For`, `X-Forwarded-Proto` and `X-Forwarded-Host`.
- **Bridge env `HNMO_KNOWN_PROXIES=127.0.0.1`** (or `HNMO:KnownProxies`). The bridge then takes the browser's address from `X-Forwarded-For`, so login history and limits see real players (`Program.cs`, `ForwardedHeadersOptions`).
- **The control page stays host-only.** A request that carries any forwarding header is never treated as the host (`HostOnly.cs`). So the proxy must always add those headers, which also keeps `/control` closed to visitors.
- **The desktop client reads its metadata over HTTPS only (tracker i173).**
  - It fetches `https://<ServerIP>:<WebPort>/data/seasons.json`, then `/website/data` or `/website/data/s9` (`RealmDiscovery.cpp`, `FetchMetadataJson`; `MetadataEndpoint.cpp`). `WebPort` defaults to 443.
  - The certificate must be valid for the name in `ServerIP` (or the launcher's host): the client checks the chain and the name (`CURLOPT_SSL_VERIFYPEER`, `CURLOPT_SSL_VERIFYHOST`), needs TLS 1.2 or newer, refuses redirects (a 3xx is a failure), and refuses a response over 1 MiB.
  - A failed HTTPS request is an error in the server choice and in the log. The client never retries it over plain HTTP.
  - Without these files the Season 9 Realm is unavailable on the desktop.
  - So the 443 server block below is enough. Port 80 may redirect everything to HTTPS.

nginx sketch (generic):

```nginx
server {
    listen 443 ssl;
    server_name play.example.com;
    # ssl_certificate ... (Let's Encrypt or your own)
    location / {
        proxy_pass http://127.0.0.1:8080;
        proxy_http_version 1.1;
        proxy_set_header Upgrade $http_upgrade;
        proxy_set_header Connection "upgrade";
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
        proxy_set_header X-Forwarded-Host $host;
        proxy_read_timeout 1h;
    }
}
server {
    listen 80;
    server_name play.example.com;
    location / { return 301 https://$host$request_uri; }
}
```

Older guides served `/data/seasons.json` and `/website/data` on port 80 without a redirect for the desktop client. Desktop clients from i173 on no longer read port 80; keep those two locations only while players still run older clients.

## 6. Desktop clients

Settings belong to the player, not to the client folder. The launcher and the game share one `config.ini`:

| System | File |
|---|---|
| Windows | `%LOCALAPPDATA%\HNMO\config.ini` |
| macOS | `~/Library/Application Support/HNMO/config.ini` |
| Linux | `$XDG_CONFIG_HOME/HNMO/config.ini`, or `~/.config/HNMO/config.ini` |

The client package has no `config.ini`. The first start makes the file; when an older install has one next to the client, it is copied once and the old file stays. The launcher passes the server with `connect /u<host> /p<port>` and the path of the file and the realm in the environment (`HNMO_CONFIG_PATH`, `HNMO_REALM`). A game started by hand uses the same file, section `[CONNECTION SETTINGS]` (`GameConfigConstants.h`):

```ini
[CONNECTION SETTINGS]
ServerIP=play.example.com
ServerPort=44406
ServerRole=connect
```

- No `WebScheme` and no `WebPort`: the realm list is read from `https://play.example.com:443`.
- Use the **name**, not the IP. The client looks the name up again on every connect (`DeferredTcpPipe.ConnectAsync`). After a server move, a fresh login and the in-game reconnect's rediscovery (commit 024dec2e1) reach the new address once DNS has changed.
- The launcher's `hnmo-server.json` (`{"schemaVersion":1,"displayName":"HNMO","host":"play.example.com","port":44406}`) now passes the host name on to `Main.exe` (commit 5b0635c9f).
- The desktop client has no Arena in this release: it shows only the Season 6.3 and Season 9 tabs.
- **First-install limitation:** Official `HNMO-client.zip` releases are signed with Ed25519 (`HNMO-client.manifest.json` + `HNMO-client.manifest.json.sig`, `artifactType: "hnmo-desktop-client"`), but the Windows binaries do not carry an Authenticode certificate yet; Windows SmartScreen may prompt on first launch, so verify the SHA-256 / Ed25519 manifest before running. Home hosts without HTTPS on port 443 also cannot serve desktop realm lists directly (use the web game or place a reverse proxy with a valid certificate in front of the bridge).

### Metadata settings (tracker i173)

The realm list (`/data/seasons.json`, `/website/data*`) comes from the host in `ServerIP` or the launcher's `/u`. Settings in `[CONNECTION SETTINGS]` (`GameConfigConstants.h`, `MetadataEndpoint.h`):

| Key | Values | Missing |
|---|---|---|
| `WebScheme` | `https` or `http`. `http` is accepted only for a server on this computer: `localhost`, `127.0.0.0/8`, `::1`. For any other host it is refused and nothing is requested. | `https` |
| `WebPort` | 1-65535 | 443 for https, 8080 (the bridge) for http |
| `LocalWebHttp` | `1`: when `WebScheme` is not set, plain http for a server on this computer; every other server stays https. `0`: https for this computer as well. | on |
| `WebCaFile` | path to a PEM file of trusted certificate authorities, for a local or QA server with its own CA. It replaces the system trust store for these requests; chain and name checks stay on. A private CA has no revocation service, so with `WebCaFile` the revocation check is best effort (`CURLSSLOPT_REVOKE_BEST_EFFORT`, Windows Schannel): a certificate known to be revoked is still refused. | the system trust store, with the TLS library's normal revocation check |

A value that is not valid (a typo in `WebScheme`, `WebPort=abc`, a port out of range, a `WebCaFile` that is not there, a host that is not a valid name or IP) is refused with a message in the server choice and the log, in English and Vietnamese. It is never replaced by a guess.

**Migration from an older `config.ini`:**

- A public server (VPS, router): delete `WebPort=80` or `WebPort=8080`, or set `WebPort=443`. Keep `ServerIP` the DNS name the certificate is for. Older clients wrote `WebPort=8080` into every `config.ini`; with HTTPS that port answers plain HTTP, so the request fails (the client sent only a TLS greeting, nothing in plain text).
- A server on the same computer (`ServerIP=localhost` or `127.0.0.1`, the bridge on 8080): nothing to do. With `LocalWebHttp=0` or `WebScheme=https` the client asks `https://localhost:8080`, which the bridge doesn't serve.
- A public server reached by IP (`ServerIP=203.0.113.5`): the certificate must be valid for that IP, which public CAs rarely issue. Use a DNS name.

**Development and QA without a public certificate.** Two explicit choices; neither falls back from HTTPS to HTTP:

1. Plain http to this computer only: `LocalWebHttp=1` (the default) or `WebScheme=http`. Traffic never leaves the machine, and the client turns off any proxy for it.
2. HTTPS with your own CA: put a reverse proxy with a certificate from a local CA (for example one made with mkcert or openssl) in front of the bridge, and set `WebCaFile=` to that CA's certificate. The name in `ServerIP` must be in the certificate.

Why not a switch that turns verification off: a client with such a switch can be talked into using it, and the owner's rule is "no HTTP fallback". Both choices above keep certificate and name checks on for every host that isn't this computer.

## 7. Verify

1. On the server, check that the ports listen: `netstat -ano | findstr LISTENING` (Windows) or `ss -ltnp` (Linux).
   - Expect the enabled public realm ports (`44406`, `45901-45906`, `45980`, plus `+100` S9 / `+200` Arena / `+300` Classic 0.97d) on `0.0.0.0`.
   - Expect internal admin, web-bridge, and database listeners on `127.0.0.1` only (and `8080` on `127.0.0.1` when behind a reverse proxy on `443`).
2. From **outside** (a phone hotspot, not the LAN), check that each enabled public port connects: `Test-NetConnection play.example.com -Port 44406` (and `443`, `45901`, `45980`, plus enabled realm offsets), and run `vps-preflight` to confirm no internal port is exposed externally.
3. Check the web from outside:
   - `curl -i https://play.example.com/data/seasons.json` gives 200 with JSON, **not** a 301 (no `-k`: the certificate must verify).
   - `connect.s9` is a port when Season 9 is on.
   - `https://play.example.com/` opens the game.
4. Gateway mode (B) only:
   - In the launcher's console or log, after a start, look for "Gateway mode: the game servers advertise …".
   - Pick a server from the desktop client outside the LAN: it must enter the game.
   - A client on the server machine itself must still enter too (loopback echo).
5. In the control page, the Realm readiness for S6 and S9 must reach "ready". The bridge checks every game server through its own relay; in both modes it is told a loopback address.

## What is verified

- **Unit tests:**
  - address policy: echo / gateway / LAN / container / IPv6;
  - refresh: once per change, failure keeps the last good address with one warning, reconfiguration, timer;
  - listener re-registration;
  - the launcher's start line and environment, settings validation;
  - the desktop Arena behaviour;
  - desktop metadata over HTTPS (i173): the settings, host and port checks, the libcurl policy, and real requests to loopback servers in the tests (a plain HTTP server and an OpenSSL TLS server with a CA made at run time): unknown CA, wrong name, expired certificate, TLS 1.1, redirects, size limit, timeout, and no plain-HTTP fallback (`tests/data/test_metadata_endpoint.cpp`, `test_metadata_transport.cpp`);
  - VPS preflight fixture tests (`client/web/tests/vps-preflight.test.mjs` covering `client/web/tools/hnmo/vps-preflight.sh` and `vps-preflight.ps1`: overrides, Classic `+300` ports, `i273` multi-realm DB sections, EN/VI messages, and exit codes `0`/`1`/`2`).
- **Code reading only:** the port table, firewall and proxy notes in this guide.
- **Not run on a real VPS, router or cloud NAT:** hairpin NAT behaviour, provider firewalls, DNS TTL, TLS.
