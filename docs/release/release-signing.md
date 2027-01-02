# Release signing and updater integrity (i172)

Status: implemented in the packaging scripts, the upload script and the launcher's updater. The workflow change is
applied in `.github/workflows/hnmo-package.yml` (section 10). The hub side (key, `/api/release-key`,
`/api/release-sign`) is deployed. No real key was used: every test makes disposable Ed25519 keys.

**Official releases are signed by the developer hub** (section 1a): the hub makes and holds the Ed25519 key; GitHub
holds no signing key, only `RELEASE_PUBLISH_KEY` (the HMAC key that authenticates the workflow to the hub). The local
key mode (`HNMO_SIGNING_KEY` / `HNMO_SIGNING_KEY_FILE`) stays for development and tests.

## 1. What is signed

One Ed25519 key signs two documents in the HNMO folder. For an official release that key is made and held by the
developer hub (section 1a); for local and test builds it is a local key (`HNMO_SIGNING_KEY` / `HNMO_SIGNING_KEY_FILE`):

| File | Content | Checked by |
|------|---------|------------|
| `server/HNMO.integrity.json` + `server/HNMO.integrity.sig` | Unchanged format: `projectId`, `buildStamp`, `created`, `algorithm`, `files[{path, sha256}]` of the security-sensitive files (start-up programs, `HNMO.*.dll`, deps/runtimeconfig, launcher scripts, web bundle, `version.json`). `.sig` = base64 of the raw signature. | The server at start-up and every minute (`IntegrityVerifier`). |
| `manifest.json` + `manifest.json.sig` | The update manifest (every file of the folder: path, sha256, size, exec; `version`, `build`, `buildMetadata`, and a new `channel`: `official` or `development`). The `.sig` is JSON: `{"schemaVersion":1,"algorithm":"Ed25519","keyId":"<16 hex>","signature":"<base64>"}`. `keyId` = first 16 hex digits of SHA-256 of the public key (SPKI DER); `package-signing.py key-id <pem>` prints it. | The launcher's updater; `upload-release.sh`. |

`manifest.json` and `manifest.json.sig` are not listed in the manifest (no circular hash). The integrity manifest is
made first and is listed in the update manifest like any other file. The signature covers the **exact bytes** of
`manifest.json`; nothing re-serialises it.

## 1a. Remote signing by the developer hub

`package-signing.py sign --official --remote-signer` (or `HNMO_REMOTE_SIGNER=1`) signs without any private key on the
build computer. It needs `HUB_URL` and `RELEASE_PUBLISH_KEY` in the environment and a tag (`--tag`, default: the
`version` of `version.json`; it must equal it). Python standard library only (`urllib`, `hmac`, `hashlib`).

- For each document, in the same order as the local mode (integrity first, then `manifest.json` is written again, then
  the manifest), it sends `POST {HUB_URL}/api/release-sign` with
  `{tag, kind: "integrity"|"manifest", payload: base64 of the exact bytes, timestamp: unix seconds as a string, signature}`;
  `signature` = lowercase hex HMAC-SHA256 with `RELEASE_PUBLISH_KEY` of
  `release-sign\n{tag}\n{kind}\n{sha256 hex of the payload}\n{timestamp}` (no trailing newline).
- The hub answers `200 {signature: base64 of the raw 64-byte Ed25519 signature, keyId}` or `4xx/503 {error}`. It refuses
  a manifest whose `version` is not the tag or whose `channel` is not `official`, and payloads over 5 MiB.
- Every returned signature is checked on the build computer before it is written: the `keyId` must be the id of the
  embedded `integrity-pub.pem` and the signature must verify with it. Another key, or a signature that does not verify,
  fails the build (exit 3 / 4). Then the whole folder is verified as before.
- A network error is tried again twice (each try signed again with a new second; the hub accepts a request once). Any
  HTTP error fails at once and prints the hub's short `error` code (exit 5). The HMAC key is never printed.
- The remote signer signs official releases only (`--official` is required; `--trusted-public-key` is refused).
- `GET {HUB_URL}/api/release-key` returns `{publicPem, keyId, made}`: the public half of the hub's key.

Trade-off: no signing key can leak from GitHub or a build computer any more, but **whoever controls the hub, or holds
`RELEASE_PUBLISH_KEY`, can have anything signed**. The environment `release-signing` (main only; no required reviewers
on purpose, the owner approves each signed release before its merge to main) only guards the workflow: `RELEASE_PUBLISH_KEY` is also used by the release job (`publish-latest.sh`), so it
is not only inside that environment. Keep the hub's console and its secrets protected like the signing key itself.

### Switching to the hub's key (owner, before the first remotely signed release)

1. Make the key in the hub console.
2. Fetch `GET {HUB_URL}/api/release-key` and check its `keyId` with `package-signing.py key-id <publicPem saved as a file>`.
3. Replace `client/web/tools/hnmo/integrity-pub.pem` with that `publicPem` in a release (a reviewed commit); the server
   and the launcher embed it, and the remote signer trusts only it. **Not done here**: the new key does not exist yet.
4. The private half of the current `integrity-pub.pem` (key id `2a5f31c533c2509e`) is lost, so the key embedded today
   can sign nothing, and the rotation of section 7 (a release signed with the old key that carries the new one) is not
   possible. Installed launchers trust only `2a5f31c533c2509e`, so they cannot verify a hub signature: the release that
   carries the new `integrity-pub.pem` must reach them while the hub still offers updates unsigned (before it sends
   `signedManifest`, section 5), or through the manual trusted bootstrap of section 8. A folder that already holds a
   `manifest.json.sig` refuses unsigned offers and needs that bootstrap.
5. `client/web/tools/hnmo/sign-license.sh` and `server/src/Integrity/PlayerLicense.cs` use the same embedded key for
   hand-made licences (PlayerLicense also accepts a separate embedded licence key when one is built in). After the
   switch, `sign-license.sh` has no private key to sign with: hand-made licences need the hub's licence flow.

### Generation order (`client/web/tools/package-hnmo.sh`)

1. `build-metadata.py` precheck (dirty tree, ignored inputs, official policy) and `version.json` (`--version-only`).
2. Source leak guard and S9 leak guard.
3. `write-update-manifest.py` writes `manifest.json`.
4. With a key, `HNMO_REMOTE_SIGNER=1` (the hub signs) or `HNMO_OFFICIAL_RELEASE=1`: `package-signing.py sign` writes the integrity manifest and its signature,
   writes `manifest.json` again (now with the integrity files' final hashes and the channel), signs it, then verifies the
   whole folder. `version.json` must already be final; the script checks its bytes did not change.
5. Without a key: an `UNSIGNED` warning; the build is a development build.

### Official builds

`HNMO_OFFICIAL_RELEASE=1` (or `--official`):

- a missing key fails early (exit 3), before anything is built, unless `HNMO_REMOTE_SIGNER=1` (the hub signs);
- the key must be the one whose public half is embedded (`client/web/tools/hnmo/integrity-pub.pem`), otherwise exit 3;
  `--trusted-public-key` is refused;
- the channel is `official`;
- `build-metadata.py` treats the build as a release: a dirty tree fails, and so do ignored files inside the folders
  that `package-hnmo.sh` copies as they are (`client/src/bin/Data`, `client/src/bin/Data_S9`, `client/web/public`, except
  the rebuilt `client/web/public/js/`). CI builds (`CI` set) and `HNMO_RELEASE_BUILD=1` get the same input checks.

A local developer can sign with a disposable key: `HNMO_SIGNING_KEY_FILE=<key> HNMO_TRUSTED_PUBLIC_KEY=<pub>`.

### Windows file names

Git Bash reports `[ -f server/HNMO.Startup ]` as true when only `HNMO.Startup.exe` exists, so the old shell loop could
list a name that is not in the folder. `package-signing.py integrity-files` reads the real directory entries
(`os.scandir`) and the required programs per target:

| Target | Required |
|--------|----------|
| `portable` | `server/HNMO.Startup.dll`, `web/HNMO.dll` |
| `win-*` | `server/HNMO.Startup.exe`, `server/HNMO.Startup.dll`, `web/HNMO.exe` |
| `linux-*`, `osx-*` | `server/HNMO.Startup`, `server/HNMO.Startup.dll`, `web/HNMO` |

Two paths that differ only by case fail the build.

## 2. Immutable and host-mutable files

Host-mutable (never repaired, never in the integrity manifest; the updater does not overwrite them):
`server/appsettings.json` (the admin panel writes logging and Discord settings there), `web/appsettings.json`,
`server/ConnectionSettings.xml`, and everything under `save/`. Everything else in the folder is immutable and listed in
the signed update manifest; `package-signing.py verify` fails when the folder holds a file the manifest does not list.

## 3. The updater (`client/web/bridge/Updater.cs`, `UpdateTrust.cs`)

Trust is local only, never from a remote flag:

- trusted keys = the embedded `integrity-pub.pem` + `client/web/tools/hnmo/update-keys/*.pem` (embedded resources), less
  the key ids in `update-keys/revoked.txt`;
- **a folder requires signed updates** when it has `manifest.json.sig` or its manifest says `"channel":"official"`;
- a signed folder refuses an unsigned offer; a legacy unsigned folder still accepts an unsigned offer and verifies a
  signed one (the migration path); a bad signature is never accepted;
- the offered version must be strictly newer (no downgrade or replay); the same version is not an update.

A signed offer is checked in this order: signature (known, not revoked key); strict parse; version equals the offer;
newer than installed; `packageTarget` present and equal to the installed one; fits this computer (platform,
architecture); official channel; the hub's file list equals the signed list; the hub's `buildMetadata` equals the
signed one. Paths are rejected when unsafe (absolute, `..`, backslash, `:`, control characters, device names, trailing
dot or space, `save/` in any case, the manifest pair), listed twice or colliding by case; sizes and hashes must be well
formed. The download base must be HTTPS (plain HTTP only to loopback) without user info.

Staging and apply: downloads do not follow redirects and must end on the same origin; size and SHA-256 are checked
while writing (`.part` removed on failure); installed files are checked on disk; the exact signed bytes and signature are
kept in `save/updates/<version>/`; a preflight checks every staged file again before `plan.json` is written. The apply
step re-verifies the signature of a signed plan, refuses an unsigned plan over a signed install, writes a journal line
before each move, retries locked files, sets or clears the executable flag, hashes every copied file and puts the old
files back on failure. A journal left by an interrupted apply is rolled back at the next launcher start
(`UpdateApplier.RecoverInterrupted`).

The admin panel's update page shows a "signed" badge and, when an offer was refused, the reason (EN/VI) instead of
"Up to date".

## 4. Upload (`client/web/tools/hnmo/upload-release.sh`)

When the folder has `manifest.json.sig`, the whole folder is verified (`package-signing.py verify`, launcher trust set)
before anything is written, and the signature is stored as `releases/<v>/manifest.json.sig` (and `builds/<run>/`)
right before `manifest.json`, under the same write-once / `version_conflict` rule. `HNMO_REQUIRE_SIGNED_RELEASE=1`
makes an unsigned or badly signed folder fail with exit 5 before any write.

## 5. Update Hub contract (BLOCKED / NOT VERIFIED)

The hub's update check currently returns `manifestVersion`, `downloadBase`, `token`, `files` and optional
`buildMetadata`, from a cache of `{version, files, buildMetadata}`; it does not keep the original manifest bytes, so the
launcher cannot check a signature from it today. Needed in the hub (separate private repository, not changed here):

- read `releases/<v>/manifest.json` and `releases/<v>/manifest.json.sig` from the storage **as bytes** and cache them;
- add to the update-check answer `signedManifest` (base64 of the exact `manifest.json` bytes) and `manifestSignature`
  (base64 of the exact `manifest.json.sig` bytes);
- keep `files` and `buildMetadata` equal to the signed manifest (the launcher refuses the offer when they differ);
- keep serving `update-file` without redirects.

Until the hub sends these fields, a signed install refuses every offer with "not signed" (it cannot be updated through
the hub), and legacy installs keep updating unsigned as today.

## 6. Key separation

| Key | Purpose | Where |
|-----|---------|-------|
| Release signing key (Ed25519) | Integrity manifest, update manifest (official releases). | Made and held by the developer hub; GitHub holds none. Public half: `integrity-pub.pem` (after the switch in section 1a). |
| `HNMO_SIGNING_KEY` (Ed25519) | Local and test signing; today also hand-made licences (`sign-license.sh`). | Not a GitHub secret. The private half of the current embedded key (`2a5f31c533c2509e`) is lost. |
| `RELEASE_PUBLISH_KEY` (HMAC) | Tells the hub which version is the latest (`publish-latest.sh`) and authenticates signing requests (`/api/release-sign`). Holding it lets anyone ask the hub to sign. | Actions secret + Netlify. |
| Authenticode certificate | Windows code signing. **Not configured.** | — |
| Apple Developer ID / notarisation | macOS code signing. **Not configured** (the app is ad-hoc signed). | — |

Owner decision: the same Ed25519 key signs licences and releases. A separate release key (added to `update-keys/`)
would let one be rotated without the other.

## 7. Rotation and revocation

- New key: add its public PEM as `client/web/tools/hnmo/update-keys/<name>.pem`, ship a release signed with the **old**
  key that contains the new public key, then sign later releases with the new key.
- Withdrawn key: add its key id (`package-signing.py key-id <pem>`) to `update-keys/revoked.txt` and ship a release
  signed with a still-trusted key. A revoked id is refused even if its PEM is still built in.
- The server's integrity check trusts only `integrity-pub.pem`; replacing that key needs a release whose server embeds
  the new one.

## 8. Migration of installed launchers

- The minimum updater that verifies signatures is the one that ships this code. Older launchers ignore
  `manifest.json.sig` and keep updating unsigned (they also ignore the new `channel` key).
- Proposal (needs owner approval): ship the first signed release through the existing channel. Old launchers install it
  like any update; from then on their folder holds `manifest.json.sig`, so they require signed updates. Alternative: a
  manual trusted bootstrap (download the signed HNMO.zip from the official page and replace the folder, keeping `save/`).
- The hub must send `signedManifest` and `manifestSignature` (section 5) **before** the first signed release goes out,
  otherwise signed installs cannot receive the next update.

## 9. Server start-up when files changed (owner decision)

`package-hnmo.sh` writes `Integrity:OnMismatch = refuse` and PROTECTION.md says a changed signed build refuses to start,
but the server's `VerifyBuildIntegrity` never reads that setting and never calls `IntegrityResult.ShouldRefuseStartup`:
a mismatch only reports "modified" and limits the player count. This work leaves the runtime unchanged. Proposal:
refuse to start on `SignatureInvalid` and on `FileMismatch` unless `Integrity:OnMismatch = warn` (fail closed), with a
clear message in the tray and the log.

## 10. Owner setup (workflow)

The change below is applied in `.github/workflows/hnmo-package.yml` (it was `docs/release/signing-workflow.patch`).
Setup:

1. Repository Settings, Environments: create `release-signing`; limit deployment branches to `main`. No required
   reviewers (owner's choice): the owner approves each signed release before the merge to main.
2. No signing key in GitHub. The sign job uses `RELEASE_PUBLISH_KEY` (secret) and `HUB_URL` (variable or secret), with
   `HNMO_REMOTE_SIGNER=1`. Make the key in the hub console and ship its public key as `integrity-pub.pem` first
   (section 1a); until then every remote signature is refused because its key id is not the embedded one.
3. Confirm that `client/web/tools/hnmo/integrity-pub.pem` is the hub's public key: its `package-signing.py key-id` must
   equal the `keyId` of `GET {HUB_URL}/api/release-key`. **Not verified here** (the hub key does not exist yet).
4. Merge only after the release that ships the hub's public key (1.0.4); the first signed release is 1.0.5.

What the change does: top-level permissions `contents: read` (the release job alone gets `contents: write`); the package
job uploads `HNMO-unsigned`; a new `sign` job (push to `main` only, environment `release-signing`, only python3 and
openssl while `RELEASE_PUBLISH_KEY` is present) has the hub sign the folder (`--official --remote-signer --tag <VERSION>`),
checks each signature with the embedded key, verifies the folder, packs `HNMO.zip` and the .deb again
and uploads them as `HNMO`; pull requests and manual runs get an `unsigned` pass-through job; the smoke tests start
whichever `HNMO` exists; the release needs `sign` and runs `upload-release.sh` with `HNMO_REQUIRE_SIGNED_RELEASE=1`.
The macOS app and the .deb wrap HNMO.zip unchanged, so signing the HNMO folder covers them.

## 11. Commands

```
python3 client/web/tools/package-signing.py sign   --folder <HNMO> --target <runtime> [--official]
HUB_URL=... RELEASE_PUBLISH_KEY=... python3 client/web/tools/package-signing.py sign --official --remote-signer \
    [--tag <version>] --folder <HNMO> --target <runtime>
python3 client/web/tools/package-signing.py verify --folder <HNMO> --target <runtime>
python3 client/web/tools/package-signing.py integrity-files --folder <HNMO> --target <runtime>
python3 client/web/tools/package-signing.py key-id <public pem>
python3 client/web/tools/test_package_signing.py
bash client/web/tools/hnmo/test-release-scripts.sh
```

## 12. Key switch in 1.0.4 (8 Dec 2026)

- `client/web/tools/hnmo/integrity-pub.pem` is now the hub-held release key, key id `c98d42ed2e1127d3`. The hub made it on 8 Dec 2026, and `GET /api/release-key` returns the same PEM. Its private half never leaves the hub.
- The previous build key (key id `2a5f31c533c2509e`) has a lost private half, so it can sign nothing new. It is kept as `legacy-build-pub.pem` **for licences only**: `PlayerLicense.CheckWithEmbeddedKeys` tries the build key, then the hub licence key, then this legacy key, so licences signed before 1.0.4 stay valid. The legacy key never verifies the build integrity or an update; the updater trust set is unchanged (`integrity-pub.pem` + `update-keys/`).
- 1.0.4 itself is shipped **unsigned**. Installs on 1.0.3 (unsigned) accept it. From 1.0.4 on, the launcher trusts the new key, so 1.0.5 can be the first signed release (hub signing plus the workflow patch).

## The latest file (host update flow, 12 Dec 2026)

Every launcher reads `latest.json` + `latest.json.sig` at the root of the update storage once a week to learn that a newer
version exists (no hub function call); the update itself still goes through the licence-gated update check.

- `client/web/tools/write-latest-file.py --version <v> --notes docs/release/latest-notes.json --out latest-file
  --remote-signer --official` writes the pair. It signs through `/api/release-sign` with kind `latest`, over
  `HNMO-LATEST-V1` + a newline + the exact bytes of latest.json (`package-signing.py LATEST_SIGN_DOMAIN`); the stored
  file stays plain JSON. The hub checks the prefix, `version` = the tag, `channel` = `official`, `artifactType` =
  `hnmo-latest` and that there is no `files` (hub draft PR: kind `latest`; it must be deployed first). It verifies the
  answer with the embedded key before writing. `docs/release/latest-notes.json` must name the same `version` and must
  not say `TODO`.
- **Why the prefix (must never be dropped):** the update manifest and the integrity list
  (`server/HNMO.integrity.json` + `.sig`) are signed with the same release key and **no** prefix. Up to 1.0.5 the
  server's integrity check read a missing `files` as an empty list, so any signed file-less JSON saved as the integrity
  list would make a changed folder report "integrity OK" (and lift the integrity-based player cap). So: never sign a
  file-less JSON without a prefix, with any kind. Since 1.0.6 the integrity check refuses a list with no files, and the
  hub refuses kinds `manifest` and `integrity` without a non-empty `files` array.
- `client/web/tools/hnmo/publish-latest-file.sh <v> latest-file` uploads it (latest.json first, then its signature) once
  `releases/<v>/manifest.json` is on the storage, and never over a latest file that names a newer version (exit 10).
  `publish-latest-file.sh --withdraw <older v> <folder>` is the only way back: a normal signed pair for the older
  version, only when the storage names a newer one (else exit 11), printed as a warning.
- The release job does not run these yet: `docs/release/latest-file-workflow.patch` adds the step after the hub step
  (`git apply docs/release/latest-file-workflow.patch`). Its failure is a warning in the summary, not a failed release.

## Client folder integrity (`client-integrity`, Commit 4)

- `sign-client` in `.github/workflows/hnmo-package.yml` calls `package-signing.py sign-client-integrity --official --remote-signer --tag "$version" --client-dir pak-sign-stage/HNMO-client --version "$version" --commit "$GITHUB_SHA"` to write and verify `Data/hnmo.client.integrity.json` and `Data/hnmo.client.integrity.json.sig` inside `HNMO-client.zip`.
- Signing uses kind `client-integrity` through `POST {HUB_URL}/api/release-sign`, over the domain-separated payload `HNMO-CLIENT-INTEGRITY-V1\n` + exact bytes of `Data/hnmo.client.integrity.json` (`CLIENT_INTEGRITY_SIGN_DOMAIN` in `package-signing.py`). The hub must accept `kind = "client-integrity"` and verify the prefix (matching how `latest` and `pak-manifest` were deployed) before a `main` release workflow run.
- Both `HNMO.exe` (`PakRepairAndUpdater` / `MainForm`) and `HNMO-game.exe` (`VerifyClientIntegrity` / `VerifyPreConnectCreditState`) verify the detached signature with the embedded Ed25519 key; credit/theme/RML asset tampering refuses launch/connection even without a valid `.pak` mismatch.
- The `release` job runs `client/web/tools/hnmo/verify-release-keys.py` against `HNMO-Integrity.dll`, `HNMO.exe`, and `HNMO-game.exe` to fail release if any built binary embeds a non-production public key (cross-checking `integrity-pub.pem`, `HNMO_CLIENT_PUBLIC_KEY`, and `GET {HUB_URL}/api/release-key`).

## Data packs of the game (since 1.1.0)

- `pack-client-data.py` writes six packs into `Data/`, each with its own index: `hnmo.pak` (interface, texts, fonts, shaders and whatever no other pack takes), `hnmo-monster.pak`, `hnmo-character.pak`, `hnmo-map.pak`, `hnmo-sound.pak` and `hnmo-season9.pak` (everything of `Data_S9`). The same input gives the same bytes (`test_pack_client_data.py`), so a release changes only the packs whose files changed. The names and the rule which file goes where stand in the packer and in `HnmoPak.cpp`; the launchers hold the names in `ClientPacks.cs`. Change them together.
- One signed document names all of them: `Data/hnmo.pak.manifest.json` + `.sig` (kind `pak-manifest`, as before) has a list `packs` with the size and SHA-256 of every pack. The game and the launchers refuse a manifest without this list, a pack which is missing or isn't the one of the list, and a list which differs from the one of all files. Packs of two releases can't be mixed.
- The fields beside `packs` still describe `hnmo.pak`, and this pack keeps its old name: the launchers of 1.0.9 carry out the first update, and they can check the new folder with what they know. The old single pack is the backup of that update and is deleted once the new launcher has checked every new file.
- Updates: a server's website offers the single files. The download site offers `HNMO-client.zip`; the launcher reads the signed list of files out of it by HTTP ranges and fetches only the files which differ. Without ranges, or if the list isn't signed, is of another version or doesn't name every file, it downloads the whole archive, whose SHA-256 is signed. Finished and broken downloads are kept and used by the next attempt.
- The versions of Python/zlib, `ffmpeg` and the font tools decide the bytes of the packs. A new version of one of them makes every player download the packs it touches once.
