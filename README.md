# HNMO

A 3D online role-playing game you play in the web browser, alone or together
with friends. Everything is in this repository: the game server, the admin
panel, the web client and the game data.

| Folder | What's in it |
|---|---|
| [`server/`](server) | The game server: login and connect servers, game servers, chat, guilds, the admin panel and the API (.NET 10, PostgreSQL) |
| [`client/web/`](client/web) | The web game: the browser client (three.js), the HNMO launcher that starts everything with one click, the account page with free coins |
| [`client/src/bin/Data`](client/src/bin/Data) | The game data: maps, models, textures |
| [`client/`](client) | The desktop client and its tools |

## Play

Sending the game to a friend? Give them [`friends/README.md`](friends/README.md):
it has the download link and both ways to play.


| System | Start the server |
| --- | --- |
| Windows | Extract [HNMO.zip](https://hnmo.au/download) and open `Start HNMO.bat`. |
| macOS (Apple Silicon and Intel) | Extract [HNMO-macos.zip](https://hnmo.au/download?os=macos) and open `Start HNMO.app`. |
| Ubuntu and Debian (x64 and ARM64) | Open [HNMO-linux.deb](https://hnmo.au/download?os=linux) in the software installer, then open **HNMO** from the applications menu. |

The server opens the game in your browser. The downloads include .NET and
PostgreSQL. See the packaged `README.txt` for first launch and save locations.

### Host ports (EN / VI)

When hosting for friends over the internet (VPS or router port-forwarding), open only the public TCP ports below (see [`docs/deploy/vps.md`](docs/deploy/vps.md) for reverse proxy and NAT setup; never open loopback-only admin, bridge, or database ports):

- **Web:** `8080`, or `443` (with `80` → `443`) behind a reverse proxy or tunnel.
- **Desktop (public TCP per enabled realm):**
  - **Season 6.3 (`s6`, base):** Connect `44406`, Game `45901-45906`, Chat `45980`
  - **Season 9 (`s9`, `+100`):** Connect `44506`, Game `46001-46006`, Chat `46080`
  - **Arena (`arena`, `+200`):** Connect `44606`, Game `46101-46106`, Chat `46180`
  - **Classic 0.97d (`classic`, `+300`):** Connect `44706`, Game `46201-46206`, Chat `46280`
- **Optional:** Only if you use an external Classic Windows client (1.04.03 / 0.97d): TCP `44405` (`+100` S9 `44505` / `+200` Arena `44605` / `+300` Classic `44705`).

**Cổng máy chủ (Tiếng Việt):** Khi mở máy chủ cho bạn bè qua internet (VPS hoặc mở cổng router), chỉ mở các cổng TCP công khai dưới đây (xem [`docs/deploy/vps.md`](docs/deploy/vps.md) để cấu hình reverse proxy và NAT; tuyệt đối không mở các cổng nội bộ chỉ chạy loopback như admin, bridge hay cơ sở dữ liệu):

- **Web:** `8080`, hoặc `443` (kèm chuyển hướng `80` → `443`) sau reverse proxy hoặc tunnel.
- **Desktop (TCP công khai theo từng cụm đang bật):**
  - **Season 6.3 (`s6`, gốc):** Connect `44406`, Game `45901-45906`, Chat `45980`
  - **Season 9 (`s9`, `+100`):** Connect `44506`, Game `46001-46006`, Chat `46080`
  - **Arena (`arena`, `+200`):** Connect `44606`, Game `46101-46106`, Chat `46180`
  - **Classic 0.97d (`classic`, `+300`):** Connect `44706`, Game `46201-46206`, Chat `46280`
- **Tùy chọn:** Chỉ mở nếu dùng client Classic Windows bên ngoài (1.04.03 / 0.97d): TCP `44405` (`+100` S9 `44505` / `+200` Arena `44605` / `+300` Classic `44705`).

## Build

You need the .NET 10 SDK and Node.js 22.

```bash
npm ci --prefix client/web
# The whole HNMO folder (server, web client, data); add POSTGRES_DIR=<portable PostgreSQL> to bundle the database
client/web/tools/package-hnmo.sh "$PWD/server" win-x64 "$PWD/dist/HNMO"   # or linux-x64
```

Server only:

```bash
dotnet build server/src/HNMO.sln -c Release
dotnet test server/src/HNMO.sln -c Release --no-build
```

Web client during development: see [`client/web/README.md`](client/web/README.md).

Local repository hygiene pre-commit hook (optional developer-side advisory check): `git config core.hooksPath .githooks`. Note that CI remains the authoritative enforcement gate and checks the pull request head and branch tip (not every intermediate commit).

## Licenses

The server is released under the MIT license ([`server/licenses/LICENSE.txt`](server/licenses/LICENSE.txt)).
