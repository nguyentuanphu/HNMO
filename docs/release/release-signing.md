# Release signing and updater integrity (i172)

Status: implemented in the packaging scripts, the upload script and the launcher's updater. The workflow change is a
**proposal only** (`docs/release/signing-workflow.patch`, not applied). The Update Hub change is **BLOCKED / NOT
VERIFIED** (the hub is a separate repository). No real key was used: every test makes disposable Ed25519 keys.

## 1. What is signed

One Ed25519 key (the existing `HNMO_SIGNING_KEY` / `HNMO_SIGNING_KEY_FILE`) signs two documents in the HNMO folder:

| File | Content | Checked by |
|------|---------|------------|
| `server/HNMO.integrity.json` + `server/HNMO.integrity.sig` | Unchanged format: `projectId`, `buildStamp`, `created`, `algorithm`, `files[{path, sha256}]` of the security-sensitive files (start-up programs, `HNMO.*.dll`, deps/runtimeconfig, launcher scripts, web bundle, `version.json`). `.sig` = base64 of the raw signature. | The server at start-up and every minute (`IntegrityVerifier`). |
| `manifest.json` + `manifest.json.sig` | The update manifest (every file of the folder: path, sha256, size, exec; `version`, `build`, `buildMetadata`, and a new `channel`: `official` or `development`). The `.sig` is JSON: `{"schemaVersion":1,"algorithm":"Ed25519","keyId":"<16 hex>","signature":"<base64>"}`. `keyId` = first 16 hex digits of SHA-256 of the public key (SPKI DER); `package-signing.py key-id <pem>` prints it. | The launcher's updater; `upload-release.sh`. |

`manifest.json` and `manifest.json.sig` are not listed in the manifest (no circular hash). The integrity manifest is
made first and is listed in the update manifest like any other file. The signature covers the **exact bytes** of
`manifest.json`; nothing re-serialises it.

### Generation order (`client/web/tools/package-hnmo.sh`)

1. `build-metadata.py` precheck (dirty tree, ignored inputs, official policy) and `version.json` (`--version-only`).
2. Source leak guard and S9 leak guard.
3. `write-update-manifest.py` writes `manifest.json`.
4. With a key (or `HNMO_OFFICIAL_RELEASE=1`): `package-signing.py sign` writes the integrity manifest and its signature,
   writes `manifest.json` again (now with the integrity files' final hashes and the channel), signs it, then verifies the
   whole folder. `version.json` must already be final; the script checks its bytes did not change.
5. Without a key: an `UNSIGNED` warning; the build is a development build.

### Official builds

`HNMO_OFFICIAL_RELEASE=1` (or `--official`):

- a missing key fails early (exit 3), before anything is built;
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
| `HNMO_SIGNING_KEY` (Ed25519) | Integrity manifest, update manifest, and today also licences (`sign-license.sh`). | Proposed: secret of the protected environment `release-signing`. |
| `RELEASE_PUBLISH_KEY` (HMAC) | Tells the hub which version is the latest (`publish-latest.sh`). Not a signing key of the files. | Actions secret + Netlify. |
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

## 10. Owner setup (workflow proposal)

The workflow is not changed. To adopt `docs/release/signing-workflow.patch`:

1. Repository Settings, Environments: create `release-signing`; add required reviewers; limit deployment branches to
   `main`.
2. Add the secret `HNMO_SIGNING_KEY` (PEM text of the private key) to that environment only, not to repository secrets.
3. Confirm that `client/web/tools/hnmo/integrity-pub.pem` is the public half of that key
   (`openssl pkey -in <key> -pubout` must give the same PEM). **Not verified here** (no access to the real key).
4. Apply the patch (`git apply docs/release/signing-workflow.patch`), review, and merge.
5. Ship the hub change of section 5 first.

What the patch does: top-level permissions `contents: read` (the release job alone gets `contents: write`); the package
job uploads `HNMO-unsigned`; a new `sign` job (push to `main` only, environment `release-signing`, only python3 and
openssl while the key is present) signs the folder with `--official`, verifies it, packs `HNMO.zip` and the .deb again
and uploads them as `HNMO`; pull requests and manual runs get an `unsigned` pass-through job; the smoke tests start
whichever `HNMO` exists; the release needs `sign` and runs `upload-release.sh` with `HNMO_REQUIRE_SIGNED_RELEASE=1`.
The macOS app and the .deb wrap HNMO.zip unchanged, so signing the HNMO folder covers them.

## 11. Commands

```
python3 client/web/tools/package-signing.py sign   --folder <HNMO> --target <runtime> [--official]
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
