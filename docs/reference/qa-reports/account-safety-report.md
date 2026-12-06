# Account Safety lifecycle audit: report (PR #508)

- Date: 04/12/2026 (Sydney)
- Worktree: `D:\WorkSpace\HNMO-acctsafety`, branch `claude/acctsafety`
- Base SHA: `a20b52301` (= PR head `86d4350c7` + web/test-only commits `e59e5f6bf`, `a20b52301`). Server source under audit is identical to `86d4350c7`.
- Fix commit: **`b5e67634c`** (local only, not pushed, merged or deployed)
- Build/tests: Debug only (`dotnet test ... -c Debug`). The demo server from `D:\WorkSpace\HNMO-c508` and its ports were not touched.
- TRX results: `D:\WorkSpace\qa-i135\acct-results\` (`before.trx` = new tests on unfixed source, `after.trx`, `pg-and-explicit.trx`, `lost-update-explicit.trx`, `full-hnmo-tests.trx`, `full-network-tests.trx`)

## Summary

| # | Finding | Result |
|---|---|---|
| F1 | A history write failure (backend error in `Save`) inside the `PlayerLoggedIn` callback breaks a valid login: `SetAccountAsync` throws → `CompleteLoginAsync` catch releases the login-server registration and sends `ConnectionError`, but the player stays `Authenticated` **with the Account set** (an account in session with no registration, so another connection can log in to the same account) | **FAIL → fixed** |
| F2 | A history write failure on a wrong password (`RecordFailedLogin`) throws out of `LoginAsync` **before** `LoginAttemptGuard.RecordFailure` runs, so the wrong-password throttle is skipped while the backend is down | **FAIL → fixed** |
| F3 | A disconnect before the account is set leaves the `PlayerLoggedIn` subscription in place, and a login that gets past its own disconnect check still records a success for a connection that is already gone | **FAIL → fixed** |
| F4 | `HnmoFeatureRowSync` updates `_lastJson` and clears dirty/full-scan before `UpsertBatch`. A failed write is treated as saved, so the retry writes nothing (the entry is lost until that account changes again) | **FAIL → fixed** |
| F5 | The same IP in a different notation (IPv4 and `::ffff:` IPv4-mapped, IPv6 with or without zeros) counted as a new address and triggered a false warning | **FAIL → fixed** (normalized in `AccountSafetyEngine.IsNewAddress`, masking unchanged) |
| F6 | Two stores (two processes) on one backend: a stale snapshot overwrites the whole account row, so history or item locks are lost, in both orders, in-memory and on real PostgreSQL | **FAIL, not fixed**: proposal + `[Explicit]` failing test |
| F7 | Backend error during the password check is counted as a wrong password (failed history row + throttle) | Reported as a policy question, behaviour unchanged |
| F8 | Logging in to character select without entering the world moves the baseline, so the warning is lost; a website success moves the baseline too | Reported as a policy question, behaviour unchanged |
| F9 | In-memory fallback with a file path: migration strips the legacy JSON section, then the data lives only in memory and is lost on restart | Reported (only without PostgreSQL) |
| E2E | Real web/desktop UI with video, process restart, dual Realm | **NOT RUN** |

Gate: as the brief specifies, Account Safety stays **NO-GO / not accepted**. F6 (cross-process lost update) is still open, and no E2E UI, restart or dual-Realm evidence exists yet. F1–F5 have been fixed locally and have tests.

Definition used for "success" (the code now matches it): **one success = one game session the server accepted**. That means the Account was assigned (`Player.SetAccountAsync`) while the connection was still alive. It is recorded **at most once per connection** (one `Player` is one connection and never returns to `LoginScreen`). It is recorded **before** `LoginResult.Ok` is sent. If sending `Ok` fails, that is logged and swallowed by `InvokeViewPlugInAsync` (`ObservableExtensions.cs:33-51`), the session stays accepted, and it is cleaned up on disconnect.

## Changes (diff in commit `b5e67634c`)

1. `server/src/GameLogic/PlugIns/AccountSafety/AccountSafetyPlugIn.cs`
   - `PlayerStateChangedAsync` (l.626): `LoginScreen→Authenticated` → `WaitForAccount` (Account null) or `RecordGameLogin` (Account already set). A state of `Disconnected/Finished` → `EndAccountWait` (l.757) removes the subscription. **Every exit path cleans up**, including a disconnect before the callback runs.
   - `WaitForAccount` (l.600): the handler is held in `Session.AccountWait` (per connection). Whichever of "callback" or "disconnect" takes the handler first (`Interlocked.CompareExchange`/`Exchange`) wins. The callback only records if the connection has not ended.
   - `RecordGameLogin` (l.578): idempotent guard `Session.LoginRecorded` (`Interlocked.Exchange`) = one record point per accepted attempt. Save goes through `TrySave` (l.742): a backend error is **logged** (`LogError` "...stays pending and is saved with the next change") and does not propagate into `SetAccountAsync`.
   - `RecordFailedLogin` (l.110): also uses `TrySave` → `LoginAttemptGuard.RecordFailure` always runs.
   - The warning is read and cleared atomically (`Interlocked.Exchange(ref NewAddressFrom)`, l.671).
2. `server/src/GameLogic/PlugIns/AccountSafety/AccountSafetyEngine.cs`: `IsNewAddress` (l.149) compares `NormalizeAddress` (l.158): trim, IPv4-mapped → IPv4, IPv6 canonical short form; non-IP text is compared as before (case-insensitive). `Mask` is unchanged. Stored history is unchanged (the raw address is still stored).
3. `server/src/Persistence/HnmoFeatureRowSync{T}.cs` `SaveChanges`: build upserts/deletes **without** changing state → `UpsertBatch` → only after a successful commit update `_lastJson`, clear `_dirtyKeys` and `_fullScanPending`. On error everything is kept for the retry. `AccountSafetyStore.SaveIfChanged` already leaves `_changed=true` when an exception occurs, so the next save (any change) retries. Successful behaviour is unchanged for every feature that uses `HnmoFeatureRowSync`.
4. Tests (new): `server/tests/HNMO.Tests/AccountSafetyLifecycleTest.cs`, `AccountSafetyStoreConcurrencyTest.cs`, `AccountSafetyTestBackend.cs` (a backend that can fail before the commit or hold a write at a gate).

## Section 1: Login lifecycle

All tests use the real `LoginAction`, the real `LoginServer.LoginServer`, and the plug-in registered on `GameServerContext`, with its store on `AccountSafetyTestBackend`. Sync points: `TaskCompletionSource` in a `PlayerLoggedIn` subscriber placed before the plug-in's, a `ManualResetEventSlim` gate in `UpsertBatch`, and a TCS in the `ShowLoginResultAsync(Ok)` mock. The "Before" column is `before.trx` on the unfixed source (a20b52301), "After" is `after.trx`.

| Case | Test (`AccountSafetyLifecycleTest.`) | Expected | Before | After |
|---|---|---|---|---|
| Disconnect after `Authenticated`, before `SetAccountAsync` | `DisconnectBeforeTheAccountIsSetLeavesNoHandlerAndNoSuccessAsync` | handler count 1→0 after disconnect; Account set late → 0 success | **FAIL**: handler still 1 (l.115), late success recorded | PASS |
| Disconnect while `PlayerLoggedIn` runs (before the plug-in handler) | `DisconnectWhileTheAccountIsBeingSetRecordsNoSuccessAsync` | 0 success, registration released | **FAIL**: 1 success recorded for a dropped connection (l.145) | PASS |
| Disconnect during the history Save (gate in `UpsertBatch`) | `DisconnectDuringTheHistorySaveKeepsOneSuccessAsync` | 1 success, persisted once, 0 handlers, registration released | PASS | PASS |
| Disconnect after the Account is set, before `Ok` | `DisconnectBeforeTheOkKeepsOneSuccessAsync` | success recorded **before** `Ok`; 1 success; registration released | PASS | PASS |
| Sending `Ok` throws | `FailingOkDocumentsTheCleanupAsync` | (documents) error swallowed by `InvokeViewPlugInAsync`; 1 success; no `ConnectionError`; registration kept until disconnect, then released | n/a (first draft assumed `ConnectionError`; corrected to match the code) | PASS |
| Account load returns null / throws | `AccountLoadFailureRecordsNothingAsync(False/True)` | `ConnectionError`, still `LoginScreen`, history unchanged, 0 handlers, registration released | PASS | PASS |
| Refused: account online; server full | `RefusedLoginsRecordNothingAsync` | `AccountAlreadyConnected` / `ServerIsFull`, 0 rows, 0 handlers | PASS | PASS |
| Duplicate login packet (sequential and concurrent) on one connection | `DuplicateLoginPacketsRecordOneSuccessAsync` | 1 success per connection, `Ok` once | PASS | PASS |
| History write fails during login | `HistoryWriteFailureDoesNotBreakAValidLoginAsync` | `Ok`, Account set, registration **kept**, no `ConnectionError`; the later save writes the entry **exactly once** with no new login | **FAIL**: `Ok` 0 times (l.321); per code `LoginAction.cs:339-345` → registration released + `ConnectionError`, player stays `Authenticated` with Account (F1) | PASS |
| History write fails on wrong password | `HistoryWriteFailureKeepsTheWrongPasswordLimitAsync` | 5 wrong attempts → locked; `LoginAsync` does not throw | **FAIL**: `InvalidOperationException` escaped `LoginAsync`, throttle skipped (F2) | PASS |
| Backend error in the password check | `BackendErrorDuringThePasswordCheckCountsAsAWrongPasswordAsync` | (documents current behaviour) `ConnectionError`; **counted as failed history + throttle**; correct password refused until the lock ends | PASS (documents) | PASS (documents) |
| Next login from the old / new IP | see Section 2 (`ReloginFromTheSameAddressHasNoWarningAsync`, `OneWarningPerNewAddressSessionAsync`) | | | PASS |

Exception and cleanup trace (by code, now covered by the tests):
- `SafeInvokeAsync` (`EventExtensions.cs:53-66,93-110`): with one subscriber it is a direct invoke; with several it calls each one, collects the exceptions and **rethrows** them. Before the fix, an exception from `RecordGameLogin→Save` went through `SetAccountAsync` (`Player.cs:682-686`) → `FinishLoginAsync` → the catch in `CompleteLoginAsync` (`LoginAction.cs:339-345`): `ReleaseLoginServerRegistrationAsync` + `ConnectionError`. The state change had already completed (`StateMachine.cs:173-186`), so the player stays `Authenticated` with Account = F1. After the fix the plug-in no longer throws into this path.
- The `IPlayerStateChangedPlugIn` plug-in point does not catch exceptions (`PlugInProxyTypeGenerator` emits no try/catch). An exception from the plug-in at `Disconnected` is caught by `Player.DisconnectAsync` (`Player.cs:1143-1157`). The new `EndAccountWait` does not throw.
- Registration: released on every refusal branch (`LoginAction.cs:481,494,525,533,540,548,576`), in `CompleteLoginAsync` when disconnected (l.331), and on disconnect/dispose (`Player.cs:1713`). No test left the registration stuck.

### Throttle vs backend error (F7, report only, not changed)
- `LoginAction.AuthenticateAsync` (`LoginAction.cs:349-368`) returns `null` when an exception occurs → `LoginAsync` (l.66-75) treats it like a wrong password: `RecordFailedLogin` (a `failed` row if the account is already in the store) + `LoginAttemptGuard.RecordFailure`. After 5 backend errors the account is locked for 10 minutes and the correct password is refused (test above).
- The ticket path is the same: `RedeemWebTicketAsync` (l.136-147) returns `false` when the shared ticket store fails → failed + throttle (l.116-126).
- Moderation/ban (l.52, l.79/`ValidateAccountStateAsync`), throttle-locked (l.57-62), account load failure after authentication (l.522-529), account online, server full: **none of them write history** (matches the policy "don't widen history"; confirmed by the tests above).
- Owner question: should backend errors be excluded from both history and throttle (return a distinct result instead of `null`)?

## Section 2: Logout, reconnect, warning

| Case | Test | Expected | Result |
|---|---|---|---|
| A, then B: warning shown once at `CharacterSelection→EnteredWorld`; warp (`ChangingMap→EnteredWorld`), repeated client-ready (transition refused), character change, `EnteredWorld→Authenticated` (BackToCharacterSelection) then entering again: no repeat; 1 success per connection; the warning contains A masked `198.51.x.x` | `OneWarningPerNewAddressSessionAsync` | 1 warning, history `[B✓, A✓]` | PASS |
| Full logout + login again from the same IP ×3 | `ReloginFromTheSameAddressHasNoWarningAsync` | 3 success (memory and persisted), 0 warnings | PASS |
| Web ticket (`LoginWithTicketAsync`) + web reconnect (new ticket) + desktop reconnect (`LoginAsync`); invalid ticket and wrong password probes | `TicketAndDesktopReconnectRecordOneSuccessPerSessionAsync` | history `[B✓,B✓,B✓,B✗(pw),B✗(ticket),A✓]`, 1 warning in the first session only | PASS |
| Warning = 1 call, fits 1 packet (≤241 UTF-8 bytes, `ShowMessagePlugIn.cs:36-65` splits longer messages) VI/EN, longest IPv4/IPv6 | `TheWarningFitsOnePacketAsync` ×3 | 1 message ≤ 241 B | PASS |
| IPv4 vs `::ffff:` IPv4-mapped, IPv6 equivalent forms, missing address, masking | `TheSameAddressInAnotherNotationIsNotNew` | not new; mask unchanged | **FAIL before (l.516) → PASS** |
| In game: A → `::ffff:A` (0 warnings) → B (1) → A (1) → no address (0) | `MappedAddressDoesNotWarnInTheGameAsync` | as listed | **FAIL before** (false warning "came from another address: 198.51.x.x") **→ PASS** |
| `NotifyNewAddress=false` | `NoWarningWhenItsOffAsync` | history grows, 0 warnings | PASS |
| Log in to character select then quit, log in again from B | `LoginWithoutEnteringTheWorldMovesTheBaselineAsync` | (documents) warning about A is **never shown** | PASS (documents) → **owner question** |
| Website success from B right before game ticket B | `WebsiteSuccessMovesTheBaselineAsync` | (documents) 0 warnings, even though the last game login was A | PASS (documents) → **owner question** |

What the tests do not show: these assertions are on the server `IShowMessagePlugIn` call (≤241 B means `ShowMessagePlugIn` sends 1 packet). **This is not proof of UI rendering** (see Section 4).

Website success source: only `POST api/website/account-safety/account` (`WebsiteAccountSafetyController.cs:103-120`) calls `AuthenticateAsync(..., recordSuccess: true)` (l.114). The `pin` (l.136) and `item` (l.195) endpoints pass `false`, so they record **only failures** (l.289-293). The address comes from the request **body** (`request.Address`), supplied by the website caller (API key, `AuthenticatedOperator` policy), not from the server's connection. The website's ticket issuing endpoint does not write history.

Owner policy questions (behaviour not changed):
1. Should the warning belong to the accepted session (current) or wait until the player actually enters the world? Currently a login that stops at character select still moves the baseline, so the warning is lost.
2. Should the baseline count website successes (current) or only game logins? Currently a successful `/account` call from B right before a game login from B hides the warning about A.
3. Should the baseline be per Realm? S9 uses its own DB (`ConfigFileDatabaseConnectionStringProvider.cs:96-125`), so history/baseline is separate per Realm even though accounts are shared.

## Section 3: Backend, restart, two Realms

| Case | Test (`AccountSafetyStoreConcurrencyTest.`) | Expected | Result |
|---|---|---|---|
| Row sync dirty-only: write fails, then retry | `ADirtyRowWhoseWriteFailedIsWrittenByTheNextSave` | written by the next save, no further change needed | **FAIL before** (Expected 1 but 0, l.59) **→ PASS** |
| Row sync full scan + delete: write fails, then retry | `AFullScanWhoseWriteFailedIsWrittenByTheNextSave` | 2 rows written (upsert + delete) | **FAIL before** (0, l.82) **→ PASS** |
| Account Safety: save fails, retry ×2, "restart" (new store) | `AFailedLoginSaveIsRetriedOnce` | 1 commit, restarted store reads the login | **FAIL before** (l.103) **→ PASS** |
| Same, on real **PostgreSQL** 16.9 (isolated) | `AFailedLoginSaveIsRetriedOnceOnPostgres` | as above | PASS (with `HNMO_TEST_ACCOUNT_SAFETY_PG`; Ignored without it) |
| Two stores on one backend (in-memory), opened before either writes; history then item lock / item lock then history | `TwoStoresOnOneBackendKeepEachOthersChanges(True/False)` `[Explicit]` | both changes kept | **FAIL** (True: history A lost → `["192.0.2.1"]`; False: item lock lost) |
| Same on **PostgreSQL** | `TwoStoresOnOnePostgresDatabaseKeepEachOthersChanges(True/False)` `[Explicit]` | both kept | **FAIL** (same as in-memory) |

PostgreSQL evidence: `D:\WorkSpace\qa-i129-pkg\postgres` (16.9), **new** data dir `D:\WorkSpace\qa-acct-pg\data`, port 15432 (127.0.0.1 only), DB `acctsafety_qa`. Started → tests → stopped (`pg_ctl stop`, port free again). Rows after the run (`hnmo.player_feature_state`, feature `accountSafety.account`): the history-first case has `logins=1, locks=1` (A's login lost); the lock-first case has `logins=2, locks=0` (lock lost). The test env var is `HNMO_TEST_ACCOUNT_SAFETY_PG` (new, separate from `HNMO_TEST_POSTGRES` so it cannot hit another DB).

Code findings:
- `AccountSafetyStore` caches per path within a process (`AccountSafetyStore.cs:53-57`). `store.Lock` only protects one process. `HnmoFeatureRowSync` loads a snapshot once (`LoadOrMigrate`). `PostgresHnmoPlayerStateRowBackend.UpsertBatch` (l.136-177) upserts the **whole** payload by `(feature, scope_id)` with no version → last writer wins (F6). This happens even sequentially, A then B, if B opened its store before A wrote (proven above).
- Two Realms: `EnableHnmoRowPersistence` (`PersistenceContextProvider.cs:68-76`) uses the `EntityDataContext` connection string; S9 uses its own DB (`ApplySeason`). So **S6.3 and S9 history is separate**, and lost updates only happen between processes on the **same** DB (e.g. a second process / S6.3 Classic if it shares a DB, or an admin/website process separate from the game). The real runtime configuration still needs confirming (Section 4).
- F9 in-memory fallback: `HnmoPlayerStateRowStoreRegistry.GetBackend` (l.35-49) falls back to in-memory when there is no PostgreSQL factory, even with a file path. `AccountSafetyStore.Load` (l.101-107) strips the legacy JSON section after migrating into this in-memory backend → lost on restart. Production with PostgreSQL always sets the factory before plug-ins open their stores (`Program.cs:1150-1153`), so this affects only configurations without PostgreSQL. Not changed. Recommendation: only strip legacy when the backend is durable.

Proposal for F6 (not implemented; it requires changing the backend contract shared by every feature):
1. Short term, history: split login/trade history into append-only rows (`accountSafety.login`, scope `login|ticks|guid`, with `expires_at_utc` for retention via `ArchiveExpired`). Appends never overwrite each other. Compute the warning baseline from those rows in commit order (`updated_at_utc`, id).
2. Locks/PIN tries: add a `version bigint` column to `hnmo.player_feature_state` and a conditional upsert `... WHERE version = @expected`. On conflict, reload the row (`FindRow`) and **replay the operation** (lock/unlock/tries) on the latest data, then retry. Do not merge snapshots.
3. Keep `[Explicit]` `TwoStores*` until (1) and (2) are done, then remove `[Explicit]`.

## Section 4: Real web/desktop E2E, video, restart, dual Realm

**NOT RUN.** Reason: the only running server is the demo from `D:\WorkSpace\HNMO-c508` on the live ports, which the brief forbids stopping or running Playwright against. No isolated server/DB was set up for a full game process in this session. Needed to run it:
- A separate server built from the fix SHA, running on free ports (not 44405/44406/45901-45906/55901-55906/54405/54406/8081/8095), on its own PostgreSQL DB (e.g. the 15432 instance above with a new DB + migrations + Season 6 data), and Account Safety enabled with `NotifyNewAddress=true`.
- A QA account + an existing character; two valid source addresses A/B (for the web bridge: two PROXY lines or two machines/NICs; for desktop: two LAN IPs).
- Web: Playwright with `video: 'on'` against that server: normal login + ticket/reconnect; count warnings in the chat UI with timestamps. Desktop: a real build, direct login and reconnect after deliberately cutting TCP; screen capture.
- Restart: stop/start the process gracefully (`/api/control/shutdown`), read history via `/api/website/account-safety/account` before and after.
- Dual Realm: start S9 against the same PostgreSQL cluster, confirm DB/feature key per process, read history from both sides.

## Final test runs (fix SHA `b5e67634c`, Debug)

- HNMO.Tests: **Passed 4265, Failed 0, Skipped 10** (Total 4275; the skips include the 6 new Postgres/[Explicit] cases), 5 m 9 s `full-hnmo-tests.trx`. HNMO_TEST_POSTGRES not set.
- HNMO.Network.Tests: **Passed 181, Failed 0, Skipped 4** (Total 185) `full-network-tests.trx`.
- New tests on the unfixed source: 10 FAIL / 16 PASS / 1 skip (`before.trx`); after the fix: 26 PASS / 1 skip (`after.trx`); Postgres + explicit runs as listed in Section 3.

## Addendum: owner decisions implemented (commit af8935e43, on top of b5e67634c)

| # | Decision | Change | Tests (fail before → pass after) |
|---|---|---|---|
| P1 | A backend error during the password check is not a wrong password | `LoginAction.AuthenticateAsync` now returns `(State, BackendError)`; when the backend errors, `LoginAsync` returns **before** `RecordFailedLogin`/`LoginAttemptGuard.RecordFailure`. The player gets **`LoginResult.ConnectionError` (7)**, the closest existing code (the enum has no "temporary/backend" result; `TemporaryBlocked` means a ban). It is logged at `LogError` "...password couldn't be checked (not counted as a wrong password)". The web ticket path is the same: an exception from the shared ticket store → `ConnectionError`, logged, nothing counted (previously `InvalidPassword` + failed + throttle). A rejected ticket still counts as before. New internal overload `LoginWithTicketAsync(..., Func<ValueTask<bool>> redeem)` serves as the test seam; the public signature is unchanged. | `BackendErrorDuringThePasswordCheckIsNotAWrongPasswordAsync`: **FAIL before** (6th attempt was throttled → only 5×`ConnectionError`) → PASS. `TicketStoreErrorIsNotAFailedLoginAsync`: new seam, so before = compile only → PASS. |
| P2 | The baseline moves only on world entry | New field `SafetyAccountRecord.Baseline` (persisted in the same JSON row). `AccountSafetyEngine.EnterWorld(login, address, now)` returns `(Previous, IsNew)` and moves the baseline to this address (a missing address leaves it unchanged). The plug-in calls it at the **first** `CharacterSelection→EnteredWorld` of each connection (`Session.WorldEntered`), then saves (`TrySave`) and shows the warning if `IsNew && NotifyNewAddress`. Later world entries in the same connection (character change, back to selection) neither move the baseline nor warn. Success rows are still recorded at login as before. Old records (no `Baseline`): the first successful login after upgrading copies the latest success into `Baseline`, so the first world entry from a different address still warns. | `LoginWithoutEnteringTheWorldKeepsTheWarningAsync`: **FAIL before** (0 warnings) → PASS. `AnUnusedLoginFromANewAddressDoesNotWarnTheNextWorldEntryAsync`: **FAIL before** (false warning about B) → PASS. `AnOldRecordStartsFromItsLastSuccess`: new API → PASS. `OneWarningPerNewAddressSessionAsync` still PASS. |
| P3 | A website success still moves the baseline (unchanged) | `RecordLogin(..., "website", success: true)` sets `Baseline` to that website entry immediately. A failed website login does not. The warning names the source ("the website"/"trang web"). | `WebsiteSuccessMovesTheBaselineAsync` (extended): website B → game B: 0 warnings; website B → game A: 1 warning naming B / "the website"; failed website login does not move the baseline → PASS |
| P4 | History and baseline stay per Realm (unchanged) | No code change. Each process writes `hnmo.player_feature_state` in **its own Realm DB** (S9 = its own DB per `ApplySeason`). Admin panel: each Realm runs its own admin panel, and `MainLayout.razor:95` shows the season badge (`hn-season-<season>`) on every page, including `/account-safety`, so admins can see which Realm's history they are reading. Website: `POST api/website/account-safety/account` returns JSON **without a realm/season field** (`WebsiteAccountSafetyController.StateAsync`, l.298-350); the website caller must know which Realm's API it is calling. **Follow-up (not done):** add `season`/`realm` to that JSON and show it on the account page. | n/a |

Cross-process lost update (F6): unchanged, still open as reported.

Runs: `policy-before.trx` (variant without the new APIs, against b5e67634c source: 3 FAIL/21 PASS), `policy-after.trx`, `full-hnmo-tests-policy.trx`, `full-network-tests-policy.trx`.

Full runs on af8935e43 (Debug): HNMO.Tests **4268 passed, 0 failed, 10 skipped** (4278); HNMO.Network.Tests **181 passed, 0 failed, 4 skipped** (185).