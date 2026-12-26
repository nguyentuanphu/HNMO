# HNMO: instructions for Claude

Read this first in every session. It's what the owner expects; keep it up to date
when you learn something new about how they work (see the `hnmo` skill).

## Rules

- **Name:** the game, its parts and everything visible are called **HNMO**. In
  commits, pull requests, docs, comments and code, never mention the original
  game, its publisher or the projects this one started from. Keep third-party
  copyright notices and license files as they are (they're legally required).
- **Name players see:** the owner chose "HenryN Mu Online" (2026-11-14) as the visible game name.
  It's set in the admin panel (Plugins, "Game name"); the web game reads it (`src/gameName.ts`).
  Never hard-code a name in visible text: use `gameName()` / `data-game-name`. Code, commits and
  docs still say HNMO.
- **Time:** read and report all times in Sydney time (Australia/Sydney).
- **Desktop client (owner, 2026-12-02):** the pause of 2026-11-28 is over; the C++ client is worked on again like the web game.
- **Same as the desktop:** the web game must do everything the desktop client does, the same
  way. Check each feature against the desktop client's code and data before calling it done.
- **Art & UI (owner, 2026-12-01):** every window, button, icon and scrollbar uses the game's own art from the client data, in the installed game, the web game and on phones. Nothing is drawn by us, not even in a matching style (owner, 2026-12-26). If the client has no picture for something, show the owner the closest game picture first. No emoji.
- **TypeScript:** all web client code is strict TypeScript (`client/web/src`); no `any`
  without a reason, no `@ts-ignore`.
- **Small steps:** build features one at a time, test each in the real game
  (headless Chromium + the packaged HNMO folder), then commit.
- **Light tests (owner, 2026-11-23):** agents run only the tests of what they touched and group related fixes in one
  draft PR per area (each fix still with its test); GitHub runs every suite on the PR; main merges only on green checks
  and runs the full suites once per merge batch.
- **Report:** say what was verified and what wasn't; give download links for builds.
- **No hub reports from tests & local demo stack:** before running the HNMO server in tests, set `HNMO_DEVELOPER_HUB` to empty (`off` on
  Windows, which drops empty variables). That covers the packaged folder, the demo server, the bridge, CI and every
  headless Chromium run. A server that runs more than 10 minutes otherwise sends setup and weekly reports to the real
  hub as if it were a host. Real hosts' `start-hnmo.sh` / `Start HNMO.bat` don't set it and keep reporting.
  For local dev/E2E without touching live ports (`44405/44406/8080/8095`), use `HNMO_PORT_OFFSET=3000` (game `47405/47406`, admin `18095`, web bridge `18081`).

## Layout

- `server/` — game server + admin panel (.NET 10). Solution `server/src/HNMO.sln`,
  start project `server/src/Startup/HNMO.Startup.csproj`. Database name `hnmo`.
- `client/web/` — the web game. `src/` (browser client in strict TypeScript, built by
  `npm run build` into `public/js`; never write JavaScript there by hand), `public/` (page, three.js),
  `bridge/` (HNMO.Web: launcher, `/relay` WebSocket→TCP, `/data`, `/portal`),
  `tools/package-hnmo.sh` (builds the HNMO folder), `PARITY.md` (feature checklist).
- `client/src/bin/Data` — game data the web client reads.
- `client/` — desktop client (C++/CMake) and `ClientLibrary` (.NET). They take the
  packet definitions from `server/src/Network/Packets` (`HnmoServerSource`).

## Commands

```bash
dotnet build server/src/HNMO.sln -c Release && dotnet test server/src/HNMO.sln -c Release --no-build
npm ci --prefix client/web && npm run build --prefix client/web   # type-check + build the web client
node client/web/tools/generate-packets.mjs server/src/Network/Packets   # after packet XML changes
client/web/tools/package-hnmo.sh "$PWD/server" linux-x64 /tmp/HNMO     # whole folder
```

The packaged folder starts with one launch: `start-hnmo.sh` / `Start HNMO.bat`
start PostgreSQL (port 55432, data in `save/`), the server (admin panel on
127.0.0.1:8095, connect server 44406) and the web game (port 8080).
Test accounts: test0…test9, test300, test400 (password = name).
PostgreSQL refuses to run as root: test as a normal user.
Test runs first: `export HNMO_DEVELOPER_HUB=off` (PowerShell `$env:HNMO_DEVELOPER_HUB='off'`).

## Release checklist

A release is not finished when the package workflow is green. In this order:

1. Raise `VERSION` in its own commit on the working branch (a published version's files are written to the update
   storage once and never replaced); open a draft PR to `main`; wait for CI to complete.
2. **Ask the owner (popup) before squash-merging to `main`.** Main is always squashed. Never merge or deploy to main alone.
   - **Release PR conflicts with `main`:** `main` holds only the squash of the earlier release, so the working branch
     can show conflicts even though its tree already contains everything. Run `git merge origin/main`, resolve
     conflicts hunk by hunk, and run the tests on the merged tree. Never use `-s ours` and never force-push.
3. The `HNMO package` workflow on `main` (a push; a manual run only builds and tests) builds the folder and starts it on
   Windows, Linux and macOS. Then its release job, from those same tested artifacts, signs `manifest.json` via the hub's
   `POST /api/release-sign` (`manifest.json.sig`, Ed25519) and uploads `releases/<version>/` to Cloudflare R2 (served
   via `https://download.hnmo.au`) with `client/web/tools/hnmo/upload-release.sh`: `HNMO.zip`, `HNMO-macos.zip`,
   `HNMO-linux.deb` and `files/<sha256>` objects first, `manifest.json` and `manifest.json.sig` last. It fails without
   the R2 secrets, and with `version_conflict` if that version is already stored with other bytes. Check the run is green.
   When packaging `Data_S9`, run `client/web/tools/hnmo/check-s9-leak.py` on the output so no forbidden S9/client leaks ship.
4. **Latest release on the hub** (downloads at `hnmo.au/download`, `/api/latest` and servers' update checks
   read this tag, not R2; skipping it made players download 1.0.0 after 1.0.1 was out). Automatic when the secrets exist:
   the release job's next step (`client/web/tools/hnmo/publish-latest.sh`) signs `{tag, timestamp}` and calls the hub's
   `POST /api/publish-release`, which checks every object of the release on R2 (archives, manifest, sample of files)
   and only moves the latest release up. It runs after all uploads succeeded; it is skipped with a notice while the
   secrets are missing, retries only transport errors, 429 and 5xx, and fails visibly if the hub refuses, finds the
   upload partial or has no auth; "superseded" and "held" are warnings. The GitHub release page is mirrored after that
   (nothing is deleted first) and a failure there is reported on its own. Without the secrets, to go back to an older
   version or to resume after a hold, use the hub console (Security, "latest release"; only the owner can sign in: ask, then check).
   - Owner setup, once: make a random value (`openssl rand -hex 32`) and save the **same** value as `RELEASE_PUBLISH_KEY`
     in the GitHub repository's Actions secrets and in the hub site's Netlify environment variables. In GitHub also add
     `HUB_URL` (the hub site's `https://…` address) as a repository variable or secret. Never write the key in the repo,
     in a commit or in a chat. To change it, replace it in both places.
   - Verify: `curl -sI https://hnmo.au/download` redirects to `releases/<version>/HNMO.zip`.
5. Tell the owner the version, the zip link, what was verified and what was not (Sydney time from `date`).

Other lessons: the hub repo (`hnmobug`) is public, check a repo's visibility before pushing internal notes; cloud
sessions cannot delete branches or force-push; CI cancels the previous run on every push to the same branch, so batch
changes into one push; one combined PR is better than many (CI is slow, shard 8 takes ~70 min).
