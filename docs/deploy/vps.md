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

## 3. Ports

Season 9 adds **100** and the Arena adds **200** to the connect, game and chat ports (`HnmoSeasonInstance.SeasonNinePortOffset/ArenaPortOffset`). `Startup/Program.cs` `MoveSeasonNinePortsAsync` shifts `ConnectServerDefinition`, `GameServerEndpoint` and `ChatServerEndpoint`.

Default ports of a new database (`DataInitializationBase.cs`): 3 game servers × 2 client definitions = 6 game ports per Realm. Connect servers start at 44405, one per client definition.

| Role | S6.3 | S9 (+100) | Arena (+200, only if `ArenaEnabled`) | Open to the internet? |
|---|---|---|---|---|
| Connect server (HNMO desktop and web) | 44406 | 44506 | 44606 | **yes** |
| Connect server, classic client definition | 44405 | 44505 | 44605 | only if you use that client |
| Game servers | 45901-45906 | 46001-46006 | 46101-46106 | **yes** |
| Chat server | 45980 | 46080 | 46180 | **yes** |
| Web bridge listeners (game port + 10000) | 54406, 55901-55906, 55980 | 54506, 56001-56006, 56080 | 54606, 56101-56106, 56180 | **no**: bound to 127.0.0.1 (`Listener.cs`, `bridge: true`) |
| Admin panel | 8095 | 8096 | 8097 | **no**: the launcher binds it to 127.0.0.1 (`Program.cs`, `AdminUrl`) |
| PostgreSQL | 55432 (one instance) | | | **no**: `listen_addresses=127.0.0.1` (`GameLauncher.cs`) |
| Web game (`WebUrls`, default `http://0.0.0.0:8080`) | 8080 | | | through the reverse proxy (section 5); see the note for the desktop client |

- The bridge offset is `HNMO_BRIDGE_PORT_OFFSET`, default 10000 (`Network/ProxyHeader.cs`).
- If you created more game servers, open their ports too. The admin panel lists every endpoint.

**Firewall (inbound TCP), generic:**

```
allow 80, 443                          # reverse proxy (web game, website, desktop metadata)
allow 44406, 45901-45906, 45980        # Season 6.3
allow 44506, 46001-46006, 46080        # Season 9, if SeasonNineEnabled
allow 44606, 46101-46106, 46180        # Arena, only if ArenaEnabled
allow 22 (or RDP 3389) from your own IPs only
deny everything else (8080, 8095-8097, 55432, 54406-56199 in particular)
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

**Refresh** (`Network/ConfigurableIpResolver.cs`, `AdvertisedAddressRefresher.cs`):
- A name or `public` is looked up again on the interval. A new address is logged once ("The advertised address changed from … to …"), and every game server registers again with it.
- A failed lookup keeps the last good address and logs one warning until a lookup works again.
- The first lookup at start is fail-safe (`ConfigurableIpResolver.ResolveIPv4Async`): when it fails or takes longer than 15 s, the servers still start and register with 127.127.127.127, the address of the local default. Every client is then told the address it reached this computer on (fine on this computer and the LAN; internet players behind the NAT can't connect yet). One warning is logged ("could not be looked up at start; 127.127.127.127 is used meanwhile").
- The refresh timer looks it up again; the first good answer is logged as a change from 127.127.127.127 and every game server registers again with it. With `GameAddressRefreshSeconds` = 0 there is no timer, so the fallback stays until the next restart.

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
- **Desktop client metadata needs plain HTTP without redirects.**
  - The desktop client fetches `http://<ServerIP>:<WebPort>/data/seasons.json` and `/website/data` or `/website/data/s9` (`RealmDiscovery.cpp`, `BuildWebBaseUrl`).
  - It always uses `http`, and it refuses redirects (`CURLOPT_FOLLOWLOCATION 0`; a 3xx is a failure).
  - Without these files the Season 9 Realm is unavailable on the desktop.
  - So on port 80 serve those paths without a redirect, and redirect only the rest to HTTPS.
  - Then set the desktop `WebPort=80`, or open 8080 and keep `WebPort=8080`.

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
    location = /data/seasons.json { proxy_pass http://127.0.0.1:8080; proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for; }
    location ^~ /website/data     { proxy_pass http://127.0.0.1:8080; proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for; }
    location / { return 301 https://$host$request_uri; }
}
```

## 6. Desktop clients

`config.ini` next to `Main.exe`, section `[CONNECTION SETTINGS]` (`GameConfigConstants.h`):

```ini
[CONNECTION SETTINGS]
ServerIP=play.example.com
ServerPort=44406
WebPort=80
ServerRole=connect
```

- Use the **name**, not the IP. The client looks the name up again on every connect (`DeferredTcpPipe.ConnectAsync`). After a server move, a fresh login and the in-game reconnect's rediscovery (commit 024dec2e1) reach the new address once DNS has changed.
- The launcher's `hnmo-server.json` (`{"schemaVersion":1,"displayName":"HNMO","host":"play.example.com","port":44406}`) now passes the host name on to `Main.exe` (commit 5b0635c9f).
- The desktop client has no Arena in this release: it shows only the Season 6.3 and Season 9 tabs.

## 7. Verify

1. On the server, check that the ports listen: `netstat -ano | findstr LISTENING` (Windows) or `ss -ltnp` (Linux).
   - Expect 44406/44506 and 45901+/46001+ on `0.0.0.0`.
   - Expect 8095-8097, 55432 and 54406+/55901+ on `127.0.0.1` only.
2. From **outside** (a phone hotspot, not the LAN), check that each public port connects: `Test-NetConnection play.example.com -Port 44406` (and 45901, 45980, 44506, …). The closed ones (8095, 55432, 54406) must fail.
3. Check the web from outside:
   - `curl -i http://play.example.com/data/seasons.json` gives 200 with JSON, **not** a 301.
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
  - the desktop Arena behaviour.
- **Code reading only:** the port table, firewall and proxy notes in this guide.
- **Not run on a real VPS, router or cloud NAT:** hairpin NAT behaviour, provider firewalls, DNS TTL, TLS.
