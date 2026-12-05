# i129 Phase 1 — macOS Acceptance Checklist (Intel `x86_64` & Apple Silicon `arm64`)

Run on native macOS hardware (Intel `x86_64` and Apple Silicon `arm64`) against the PR #509 baseline commit (`bbcfe4c9a`). Use QA machines/VMs and fresh data only; do not disturb any live server or copy production saves/credentials.

## 1. Build & Unit Tests
```sh
git fetch origin refs/pull/509/head
git checkout --detach bbcfe4c9aefbf3659348546a0cf5c9ffa16badbd
git submodule update --init --recursive
cd client
cmake --preset <macos-x64|macos-arm64> -DBUILD_TESTING=ON
cmake --build --preset <macos-x64-release|macos-arm64-release>
ctest --test-dir out/build/<macos-x64|macos-arm64> -C Release --output-on-failure -R "\[data\]"
```
- Optional diagnostic build with control socket:
  - Apple Silicon: `cmake --preset macos-arm64-in-game-tests` -> `cmake --build --preset macos-arm64-in-game-tests-release --target Main`
  - Intel: `cmake --preset macos-x64 -B out/build/macos-x64-qa -DENABLE_CONTROL_SOCKET=ON` -> `cmake --build out/build/macos-x64-qa --config Release --target Main`

## 2. Package & Start Isolated Dual-Realm Host
```sh
POSTGRES_DIR="$QA_PG_DIR" HNMO_S9_DATA_DIR="$QA_S9_PACK" \
  bash client/web/tools/package-hnmo.sh "$PWD/server" <osx-x64|osx-arm64> "$QA_PACKAGE"
```
Configure `save/hnmo-settings.json` with isolated QA ports (e.g. `WebPort: 18081`, `AdminPort: 18095`, `ConnectServerPort: 44416`, `DatabasePort: 55442`, `SeasonNineEnabled: true`, `ArenaEnabled: false`), then start:
```sh
cd "$QA_PACKAGE"
./start-hnmo.sh --foreground
```
Verify HTTP probes:
```sh
curl -fsS http://127.0.0.1:18081/health
curl -fsS -D seasons.headers http://127.0.0.1:18081/data/seasons.json -o seasons.json
curl -fsS -D s6.headers http://127.0.0.1:18081/website/data -o s6.json
curl -fsS -D s9.headers http://127.0.0.1:18081/website/data/s9 -o s9.json
```

## 3. Clean UI Run (Same PID)
Set `config.ini` next to `Main.app/Contents/MacOS/Main`:
`ServerIP=127.0.0.1`, `ServerPort=44416`, `WebPort=18081`, `RmlTheme=legacy`.
Record PID, binary SHA-256, `uname -m`, macOS version, and an uncut screen recording:
1. **S6.3**: Confirm `#realm_tabs` (`Season 6.3` / `Season 9`), enter `I129Six`, warp to Noria, leave safe zone, fight a monster, drop S6.3 GameServer TCP, restore, verify auto-reconnect on same PID.
2. **S9**: `ESC -> Select Server`, click `Season 9`, confirm theme switches to `s9`, enter `I129Nine`, warp to Noria, fight a monster, drop S9 GameServer TCP, restore, verify auto-reconnect on same PID.
3. **Return to S6.3**: `ESC -> Select Server`, click `Season 6.3`, confirm theme restores to `legacy`, enter `I129Six`, drop S6.3 GameServer TCP on 3rd stage, restore, verify auto-reconnect on same PID.

## 4. Failure & Recovery Tests (Same PID)
1. **S9 Off on S6.3 Picker**: Stop only the S9 process (`kill <S9_PID>`), verify `/website/data/s9` fails, click `Season 9` -> refused (`Realm is unavailable or disabled.`), `legacy` kept, 0 target TCP dials, S6.3 still playable; restart S9 and verify `Season 9` recovers.
2. **Wrong Metadata (`S9 -> S6.3`)**: Behind a loopback reverse proxy returning `{"worlds":null,"servers":[]}` on `GET /website/data` only, click `Season 6.3` from S9 -> refused, `s9` theme kept, 0 target TCP dials; restore proxy -> `Season 6.3` + `legacy` recover.
3. **Classic & Web Smoke**: Verify Classic `44405` and Web `44406` separately on `bbcfe4c9a`.
