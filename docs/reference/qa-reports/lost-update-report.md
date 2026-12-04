# Account Safety cross-process lost update (F6): fix report

- Date: 04/12/2026 (Sydney)
- Worktree: `D:\WorkSpace\HNMO-lostupdate`, branch `claude/acct-lostupdate`, base `87f83641a` (PR #508 head)
- Fix commit: **`f3801cbe6`** (local only; not pushed)
- Build/tests: Debug only. The demo server (`D:\WorkSpace\HNMO-c508`) and the QA package were not touched (the package's PostgreSQL binaries were only used read-only).
- Results (TRX): `D:\WorkSpace\qa-i135\lostupdate-results\` (`before.trx`, `after-memory.trx`, `after-postgres.trx`, `after-postgres-oldschema.trx`, `web-accountsafety.trx`, `full-hnmo-tests.trx`, `full-network-tests.trx`)

## Problem

Each process has its own `AccountSafetyStore` with a snapshot of every account. A save upserted the whole account row (`accountSafety.account`) from that snapshot, so the later of two processes overwrote the other's login history entries or item locks. This happened even one after the other (A writes, then B writes from a copy it read before A's write).

## Design

1. **The login history is append-only.** Each login is its own row: feature `accountSafety.login`, scope `login|ticks(D19)|guid`, payload = `SafetyLoginEntry`, `expires_at_utc = AtUtc + LoginHistoryDays` (so the retention plug-in archives it). These rows are inserted with `ON CONFLICT DO NOTHING` and never rewritten. A retry after a failed write reuses the same key, so the entry is stored **exactly once**. Rows beyond the newest 500 or older than the history window (measured from the newest entry) are deleted by key in the same transaction. A row that another process added after the read is never touched.
2. **The rest of the account is one versioned row.** Item locks, PIN wrong tries and lockout, `PinChangedAtUtc`, baseline and trades stay in `accountSafety.account`, which gets a new `version` column. Every engine change goes through `AccountSafetyStore.Update(key, create, change)`. The change is applied to this process's copy at once (that is the result the caller gets) and is also kept as a pending **operation**. The save then does this:
   - read the latest row and its version, plus the account's login rows
   - re-apply this process's pending operations, in order, to that latest row (never to the snapshot)
   - write it with `UPDATE … WHERE version = @read`, or `INSERT … ON CONFLICT DO NOTHING` when there was no row, together with the login appends and deletes, in one transaction
   - on a conflict (0 rows), roll back and start again. There are at most `MaxSaveAttempts = 8` attempts. After that it throws, and the operations stay pending for the next save.

   Under READ COMMITTED, a concurrent writer is waited for and then the condition is checked again, so exactly one of two writers that read the same version succeeds. Operations depend only on the record they are given and the values they captured. For example, wrong PIN tries are incremented on top of the latest count, not copied, so wrong tries from two processes add up. A lock that another process removed is not brought back by an old copy. The row is not written when the operations change nothing.
3. **Only mark saved after commit** (keeps the earlier fix). Pending operations and logins are cleared only after `TryCommit` returns true. A backend exception leaves everything pending, and `SaveIfChanged` rethrows. The plug-in's `TrySave` still logs and swallows the error, so a login does not break.
4. **Freshness.** Mutating engine calls read the account again before they apply the change (`Update(..., refresh: true)`; `RecordLogin` does it explicitly). Reads (`IsLocked`, `Locks`, `Logins`, `Baseline` …) read it again when the last read is older than `ReadRefreshInterval` (5 s). A read failure falls back to this process's copy. Unknown names (for example failed logins with made-up names) leave no cached state behind.
5. **Backend contract.** A new optional interface `IHnmoVersionedRowBackend` provides `LoadAllVersioned`, `FindVersioned`, `LoadScopeRows` and `TryCommit`. It is implemented by `InMemoryHnmoPlayerStateRowBackend` (versions kept under its lock, same semantics, used by the tests) and by `PostgresHnmoPlayerStateRowBackend`. Backends without versions (only test spies and benchmarks) keep the old whole-row behaviour unchanged. The generic `UpsertBatch` now also bumps `version` on update, so a non-versioned writer is still detected by versioned writers. Other features' row handling is otherwise unchanged.
6. **Per Realm.** Nothing changes here. Each process uses its own Realm DB (S9 its own), so history and baseline stay per Realm.

## Migration (no data loss)

- **Schema:** `PostgresBootstrap` SharedSchemaSql adds `version BIGINT NOT NULL DEFAULT 0` only when the column is missing (a DO block checks `information_schema`, so there is no ALTER lock at every start). It also adds a partial index `ix_hnmo_pfs_safety_login (scope_id text_pattern_ops) WHERE feature='accountSafety.login'`. Verified with EXPLAIN: the per-account prefix read is an index-only scan on it.
- **Old whole-payload rows** (logins inside `accountSafety.account`) are read as they are and shown merged with the login rows. On the account's first save, its embedded logins are inserted as login rows with stable keys (`login|ticks|legacyNNN`), so two processes migrating at once insert the same rows. In the same versioned transaction, the account row is rewritten without logins.
- **Legacy JSON section** (`hnmo-state.json` → `accountSafety`): on first start with no rows, the accounts become old-format rows exactly as before (then the item above applies). The section is stripped as before.
- **Verified on an old-schema DB:** a table created without `version`, plus a pre-existing old-format row. After the new code ran, the column was added, the old row was intact (version 0, logins kept) and all 20 tests passed (`after-postgres-oldschema.trx`).

## Changed code (file:line at f3801cbe6, under `server/`)

- `src/Persistence/IHnmoVersionedRowBackend.cs` (new): the contract, `HnmoVersionedRow` and `HnmoVersionedWrite`.
- `src/Persistence/InMemoryHnmoPlayerStateRowBackend.cs`: `FindVersioned` l.64, `LoadScopeRows` l.73, `TryCommit` l.85; versions are bumped by `Put`.
- `src/Persistence/EntityFramework/PostgresHnmoPlayerStateRowBackend.cs`: `UpsertBatch` bumps the version (l.158), `FindVersioned` l.204, `LoadScopeRows` l.222, `TryCommit` l.247.
- `src/Persistence/EntityFramework/PostgresBootstrap.cs`: version column l.159, login index l.163.
- `src/GameLogic/PlugIns/AccountSafety/AccountSafetyStore.cs`: the design notes are in the class remarks. `MaxSaveAttempts` l.49, `ReadRefreshInterval` l.88, `Find` l.141, `Update` l.174, `AppendLogin` l.215, `SaveIfChanged` l.249, `TakeDirectEdits` l.383 (direct `Data` edits + `Changed()`, for tools/tests only: last writer wins on those fields), `Refresh` l.412, `Build` l.438, `SaveAccount` l.485, `LoadVersioned` l.572.
- `src/GameLogic/PlugIns/AccountSafety/AccountSafetyEngine.cs`: every mutation goes through `Store.Update` / `Store.AppendLogin`. See `CheckPin` l.231 (BCrypt check outside the lock, captured), `Lock` l.388, `RecordLogin` l.502, `EnterWorld` l.562, `RecordTrade` l.624, `PruneLocks` l.696.
- Tests: `tests/HNMO.Tests/AccountSafetyStoreConcurrencyTest.cs` and `tests/HNMO.Tests/AccountSafetyTestBackend.cs` (now versioned, with a `BeforeNextCommit` hook to inject another process's write between read and commit, and a `Conflicts` count).

## Tests (fail before → pass after)

Every test runs both in memory and on PostgreSQL (`[Values] bool postgres`; the PG case needs `HNMO_TEST_ACCOUNT_SAFETY_PG` and is Ignored without it). The two former `[Explicit]` tests were merged into the regular `TwoStoresOnOneBackendKeepEachOthersChanges`.

| Test | Covers | Before (unfixed source) | After (mem + PG) |
|---|---|---|---|
| `TwoStoresOnOneBackendKeepEachOthersChanges(pg, historyFirst)` l.136 | both orders A/B, both stores opened before either writes, restart reads both | **FAIL ×4** (history lost: `192.0.2.1` only; lock lost) | PASS ×4 |
| `AWriteBuiltOnAnOldVersionIsAppliedAgainOnTheLatest(pg)` l.185 | both stores read; store 2 commits a login, a lock and a website baseline between store 1's read and commit → conflict → re-apply | **FAIL ×2** (no conflict detected) | PASS ×2 (1 conflict, all 3 logins, both locks, baseline B) |
| `AnOldCopyDoesNotBringBackARemovedLock(pg)` l.219 | store 2 removes a lock; store 1 (stale) records a trade and a wrong PIN | **FAIL ×2** (lock came back) | PASS ×2 |
| `WrongTriesOfTwoProcessesAddUp(pg)` l.250 | wrong PIN tries from two processes | **FAIL ×2** (1 instead of 2) | PASS ×2 |
| `AFailedSaveIsRetriedOnceWithoutLosingTheOtherProcess(pg)` l.272 | backend error before commit, the other process writes a lock, retry without a new login | **FAIL ×2** (lock lost) | PASS ×2 (login exactly once, lock kept) |
| `ConcurrentLoginsAndLockChangesAreAllKept(pg)` l.305 | 2 threads × 25 rounds: login append + lock / lock+unlock, each saved | **FAIL ×2** (26 of 51 logins, locks empty) | PASS ×2 (51 logins, no duplicates; locks as expected) |
| `AnOldWholeRowIsReadAndItsLoginsMoveToRows(pg)` l.360 | old-format row: read as is; after saves from 2 stores the logins move to rows; nothing lost; row holds no logins | n/a (new-format API; not compiled before) | PASS ×2 |
| `AFailedLoginSaveIsRetriedOnce` / `…OnPostgres`, row-sync retry tests | earlier fix (only mark saved after commit) | PASS | PASS |

"Before" = `before.trx`: the unfixed `87f83641a` source with a variant of the new tests (same assertions; the store reads go through `Data.Accounts`, and the hook sits in `UpsertBatch`). Result: **14 FAIL / 6 PASS**. After: `after-memory.trx` (all Account Safety, state store and migration tests: 56 passed, 9 PG-skipped), `after-postgres.trx` (20/20 on PG), `after-postgres-oldschema.trx` (20/20), `web-accountsafety.trx` (HNMO.Web.Tests Account Safety 11/11).

PostgreSQL: bundled 16.x binaries from `D:\WorkSpace\qa-i129-pkg\postgres\bin` (read-only use), a **new** data dir `D:\WorkSpace\qa-acct-pg2\data`, port 15433 on 127.0.0.1, DBs `acctsafety_qa2`, `acctsafety_old` and `acctsafety_before`. Started → tests → stopped (`pg_ctl stop -m fast`, port free). After the concurrency run, the busiest account row had reached version 27 with 25 locks and 0 embedded logins, and every login was a separate row with version 1.

## Final runs (f3801cbe6, Debug, no PG env vars)

- HNMO.Tests: **Passed 4278, Failed 0, Skipped 18** (Total 4296), 5 m 36 s, `full-hnmo-tests.trx`. The skips include the 9 PG cases of this fixture.
- HNMO.Network.Tests: **Passed 201, Failed 0, Skipped 4** (Total 205), `full-network-tests.trx`.

## Limits / notes

- Another process's change becomes visible here on the next mutation of that account, or on a read once the 5-second refresh interval has passed. It is not pushed. `KnownAccounts` (the admin search) lists the accounts this process loaded or touched.
- An operation is re-applied on the latest data, so its outcome can differ from what the caller was told. Example: the caller sees "Locked", but meanwhile another process filled the lock limit, so the replay doesn't add it. Nothing is overwritten, but the user message may be optimistic in that rare race.
- Direct edits of `Store.Data` plus `Changed()`/`MarkAccountDirty` (tools/tests only; the engine never uses them) write the edited fields over the latest row (last writer wins on those fields; logins are not written that way).
- F9 (in-memory fallback strips the legacy JSON) is unchanged.
- Not run: real game/website E2E with two processes, which still needs an isolated server pair.
