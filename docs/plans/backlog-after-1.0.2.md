# Backlog after HNMO 1.0.2 (30 Nov 2026, Sydney)

For whoever picks work from the board. Every item says what, why, where to look and when it is done.
Rules that always apply: HNMO is the only name in text; Sydney time; test runs set `HNMO_DEVELOPER_HUB=off`;
build with `-m:1`; light tests (only what you touched, CI runs the rest); one combined PR per area; never put keys
or tokens in the repo; the hub repo (`hnmobug`) is public.

Evidence branches (tests only, no product change): `claude/audit-website-key-tests`, `claude/audit-money-tests`.

## A. Release 1.0.2 itself (owner action)
- [ ] Release PR #504 goes to `main` by itself when CI is green (flaky specs allowed after one rerun). Check
      `releases/1.0.2/` has HNMO.zip, HNMO-macos.zip, HNMO-linux.deb and manifest.json on the update storage.
- [ ] **Owner:** set "latest release" 1.0.2 in the hub console only after the four files exist (an early set made
      downloads answer 404 for two minutes).
- [ ] Merge hub draft PR hnmobug#24 (download page) after the owner has set latest 1.0.2.
- [ ] Owner, once: `RELEASE_PUBLISH_KEY` (same value in GitHub Actions secrets and Netlify) and `HUB_URL`, so the release
      job sets latest by itself. Never write the key anywhere in the repo.
- [ ] Add to `CLAUDE.md` Release checklist: when the release PR conflicts with `main` (main holds only the squash),
      merge `main` into the working branch with `-s ours`; the tree does not change and CI then runs.

## B. 1.0.3: website key and reverse proxy (P1, about 6.5 to 8 days)
Source: audit of 30 Nov (tests on `claude/audit-website-key-tests`). Order:
1. Safe key file (0.5 d): write a temp file in the same folder, flush, rename; 0600 on POSIX, proper ACL on Windows;
   refuse symlink/junction; `FirstHostAccount`/`Portal` never throw 500 on a bad file; `Handle` in
   `client/web/bridge/HostAccountEndpoints.cs` always strips `websiteKey` and catches `InvalidOperationException`;
   "kept" only when the stored key still works (`api/status`).
2. Key rejected is not a wrong password (0.5 d): `Portal.cs` maps an upstream 401 about the key to a "temporary
   problem" answer, does not feed `AccountGuessGuard`, and players never see host instructions.
3. Reverse proxy hole (1 d): default nginx rewrites Host to loopback and adds no `X-Forwarded-*`, so `HostOnly`
   treats an Internet client as the host. Require the host token for every state-changing `/api/control/*`,
   `/portal/setup` and the first host account; `UseForwardedHeaders` with configurable known proxies; real client
   IP for sign-up limits.
4. First-account order and repair (0.5 to 1 d): create the website key before disabling setup keys (or one
   transaction); command `--issue-website-key` for hosts that already have an admin.
5. Dedicated website role (2 to 3 d): not inherited, only `/api/website/*`, account create, by-email, capped welcome
   grant. Temporary step: role `Operator,CashShop` instead of Administrator (one line in `FirstHostAccountService.cs`).
   Verified-ticket and password reset must not work for any account just because the key is valid.
6. Website sessions without the password in memory (2 d): server-issued revocable session token.
Done when: the new tests in the evidence branch are turned into the correct expectations and pass; Windows run shows
the key file with the right ACL; sign-up, sign-in and enter-the-world still pass on a clean host and on an upgraded 1.0.1 host.

## C. Real money (keep OFF until every gate passes; about 7 to 9 days)
Source: money audit (11 failing tests on `claude/audit-money-tests`). BankTopUp, Market, EscrowContracts and
TopUpMilestones are disabled by default.
1. Quick stops (0.5 d): reject receipts with neither provider id nor bank reference; an unmatched escrow receipt
   must not fall into the top-up lane; escrow lane must check `IsActive`.
2. Escrow (0.5 d): no "release to seller" without payment; `MarkPayoutPaid` needs the dispute window over and a real
   bank reference; `RefundOwed` then `MarkRefunded(reference)`.
3. Receiving account, currency and amount checked (1 d).
4. One PostgreSQL inbox with unique provider event id and canonical bank transaction key, one effect per receipt,
   durable reconciliation rows, webhook answers 2xx only after the row is stored (2 to 3 d).
5. Outbox for grant plus milestone (1 to 2 d).
6. Real admin name in the audit log, second approval for large payouts, rate limit on `/api/topup/pending` (1 d).
7. Restore/import never turns the four plug-ins on (0.5 d); regression test that Stripe live keys are refused.
Gates before any real money: all `MoneyAudit` tests green, plus real-PostgreSQL tests for the unique constraints and
concurrency, incident drills (crash between grant, status and milestone; duplicate webhooks; late payment), sandbox
payments with each provider first.

## D. Features and gaps
- Muun exchange (off by default): test switched on in a real game (Monica, Alt+N, replay, full bag); the Convert and
  LevelUp paths still treat an unknown commit result as a failure (same class of bug as the exchange had).
- Folder purchase: run end to end against the real hub with sandbox payments; open owner decisions: refund policy,
  trial licences, purchase near expiry, effect of refund or dispute on the base licence, PayOS add-ons (off).
  `LicencePickupService` retries every 5 minutes without limit (log noise).
- #487 folder seat clock on Windows: waits for the Windows check.
- Web game gaps against the desktop: Gatekeeper 408 and Quarrel 407 confirm dialog; NPCs with no correlated reply
  (257, 543, 544, 566, 568, 236); not implemented (249, 478, 247, 224, 205 to 209); Stat Re-Initializer (25) and Lucky
  Item (38) say "not yet supported"; sweep covers 6 of 16 maps; click-target misses 230, 247, 250, 407; map 34 NPC 204.
- Host home: two-factor sign-in for administrators, HTTPS and an extra confirmation before the admin path is
  reachable from outside this computer.

## E. Platforms and packaging
- macOS by hand (needs a Mac): bundled PostgreSQL runs without Homebrew, Gatekeeper and quarantine on the browser
  download, Finder launcher.
- Linux arm64, the `.deb`, distros older than Ubuntu 22.04 (glibc), minimal containers without libz.
- Code signing: Windows SmartScreen and macOS notarization (needs the owner's certificates).
- Hub download page: macOS card still says to install PostgreSQL; fix after a Mac check.
- Check `version.json` in the main package says 1.0.2.
- Tailscale: test an iPhone playing through a Tailscale address (sign-up, enter the world, `/relay` WebSocket).

## F. Quality and process
- Rebase and review old PRs #416, #386, #381; see the other old PRs listed in the owner decisions.
- Flaky specs: `hud:5`, `auto-play-*`, `object-message`, `walk-resume`, `pet-zen`, `movement`, `touch`, `trade`;
  CI shard 8 takes about 70 minutes.
- Hub console: check the update storage before it accepts a manual "latest release" (prevents a 404 download).
- Listener: `ProxyHeader` has no host/port allow-list for relays; the Dapr `GameServerInitializer` was not read.
- Update `.claude/skills/hnmo/SKILL.md` with lessons from this release (one push per CI, owner offline runs,
  release PR conflict with main).
