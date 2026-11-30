# Folder seats: one switch state and last-program release (plan)

Status: proposal, no product code changed. It builds on the clock change in PR #487
(`claude/folder-seat-clock`; line numbers of that branch are marked "#487"). The third rule of the seats stays as is:
when the computer's lock is not had within `SharedStateFile.LockWait` (5 s, `Interfaces/SharedStateFile.cs:26`), the
program goes on without it (fail open).

Terms: a *folder* is one HNMO install (code from `FolderIdentity.CodeOf`, `Interfaces/FolderIdentity.cs:28`); a
*program* is one server process of it (Season 6.3, Season 9, Arena). All programs of a folder share one seat file
`<machine>.<folder>.seat` in `FolderSeats.DefaultDirectory()` (`GameLogic/FolderSeats.cs:93`).

## 1. One switch state for all folders

### Today
- The switch (`limits.enforce`) comes from the hub's answers to the weekly report, the setup report and the update check.
  Each folder keeps it in its own `save/developer-hub.json` (`GameLogic/DeveloperHub.cs:225-229`, weekly at `:543`,
  update check at `:306-310`; kept at most 14 days, `Interfaces/HubFolderLimits.cs:22,67-70`; also relaxed after
  `GraceDays` without a hub answer, `DeveloperHub.cs:215-220`).
- Every program reads only its own folder's state: `FolderSeat.Evaluate` (`GameLogic/FolderSeat.cs:69-84`) calls
  `DeveloperHub.FolderLimitEnforced`; when it is false and the folder was enforced, it calls `FolderSeats.Release()`
  (`:78`) and runs freely.
- Folders get answers at different times (weekly timer, launcher update check), so two folders can disagree for days:
  A sees Off, deletes its seat file and does not beat; B still sees On, takes the free seat, and blocks its own players
  if it is not first. When A sees On again it lines up by its process start (`FolderSeats.cs:70,151`, #487 test
  `SwitchOffAndOnIsPerFolderAndReleasedFolderLinesUpByItsStartAgain`, lines 139-158).

### Proposed
All folders of one computer use ONE switch state: the newest one any folder of that computer received from the hub.
While it is Off every folder runs freely and writes no seat file (as today); when it turns On every folder lines up by
its start (as today), all at the same moment. A folder's own state file stays the source for that folder when the
shared record is missing or unreadable (so the worst case is today's behaviour).

### Ways to do it
**1A. Shared switch record (recommended).** New file `<machine>.switch` beside the seats (not `.seat`, so old versions
never read it as a folder): `{ "enforce": bool, "receivedUtc": ..., "seq": long, "folder": "<code>" }`.
- Written under the computer's lock (`FolderSeats.TakeLock`, `:166`) by `RememberFolderLimits` (and the launcher's
  `HubFolderLimits.Remember`) whenever a hub answer arrives: `seq = previous seq + 1`, written beside and renamed into
  place like `Write` (`:337-356`).
- `FolderSeat.Evaluate` reads it before deciding. The effective state is the shared record when it is newer than the
  folder's own (compare `seq`, not wall time, so a clock set back does not make an old answer win; the folder's own
  answer is merged into the record the first time it is seen), else the folder's own state. The 14-day rule applies to
  `receivedUtc` as today.
- Pro: one read per beat, one writer at a time, no change to the seat format, the switch is visible to all folders at
  their next beat (at most 30 s, `FolderSeats.Heartbeat`). Con: a new file and one more thing to keep writable by every OS
  user.

**1B. Flag in every seat file, newest wins.** Each beat writes `enforce` + `enforceAt` in the folder's own seat file; a
folder is On when the live seat file with the newest `enforceAt` says On.
- Pro: no new file. Con: a folder that sees Off writes no file today, so its Off is invisible; it would have to keep a
  file while off, which breaks "while the limit is off nothing happens" (`FolderSeat.cs:11`) and the admin text.

**1C. Keep the line stable (only a refinement, not a fix by itself).** Never `Release` on Off; keep beating and order by
the first time the folder was seen On. This removes the re-lining reordering but not the disagreement, and costs a seat
file per folder while off. Not recommended; 1A already gives the same order, because every folder re-lines by process
start at the same moment.

### Effects
- S6/S9/Arena started together: unchanged; they share the folder's switch state already (same `developer-hub.json`).
- Clock set back (#487): ordering uses `since`/`tick`; the switch uses `seq`, so it does not depend on the wall clock;
  the 14-day check stays on the wall clock like today (an answer "from the future" counts as none,
  `HubFolderLimits.cs:70`). Add a test with the clock set back across a switch write.
- Several OS users: the record is written by rename into the 777/Users-Modify directory (`EnsureDirectory`, `:297-321`),
  so any user can replace it, the same trust as seat files today. A user could set the switch Off; they can already
  delete seat files. Not a new exposure.
- Windows / Linux / macOS: same code path as the seat files (lock via `FileShare.None`, atomic rename). macOS and Linux
  use `/var/tmp/hnmo-seats`; Windows `%ProgramData%\HNMO\seats`. If the file is deleted or the directory is unwritable,
  fall back to the folder's own state (fail open, as `FolderSeat.cs:73-83`).
- Sudden stop (kill, power loss): nothing to clean; the record is just a last value.
- Compatibility: older programs ignore `.switch` and keep per-folder behaviour; a mixed computer is no worse than today.

## 2. Release only when the folder's last program exits

### Today
- `FolderSeats.Release()` (`FolderSeats.cs:147-161`) resets this program's clock and deletes the folder's seat file
  (`:155`) under the lock. It is called only from `Evaluate` when the switch turns Off (`FolderSeat.cs:78`); nothing
  releases on exit, so a stopped folder's seat is free after `Expiry` (2 min, `:36`) without a beat.
- The file is shared by all programs of the folder, so one program's Release removes the seat of programs still
  running; their next beat (up to 30 s) writes it again, and meanwhile another folder sees a free seat (#487 test
  `ReleaseRemovesTheFoldersSharedSeatFileUntilTheOtherProgramBeats`, lines 160-179).

### Proposed
`Release` removes only this program's claim; the seat file is deleted only when no other program of the folder is live.
Optionally (question 3) the same call runs on a clean server stop, so a stopped last program frees the seat at once
instead of after 2 minutes.

### Ways to do it
**2A. Program list in the seat file (recommended).** Add `programs: [{ "id": "<pid>:<start ticks>", "start": ...,
"beat": ..., "tick": ... }]` to `SeatRecord` (`:359-378`); keep `since`/`beat` for old readers (unknown fields are
ignored by `System.Text.Json`).
- `Refresh` (under the lock) upserts its own entry and drops entries whose beat/tick is older than `Expiry` (steady clock
  of #487). `Release` removes its own entry and deletes the file only if no live entry is left; else it rewrites the file
  without the entry. `since` stays sticky as today (the file's `since` is kept while the file is live, `:132`); it is not
  recomputed when the oldest program leaves, so the folder does not lose its place because a program restarted.
- Pro: one file, atomic under the existing lock, old readers keep working. Con: an old-version program in the same
  folder rewrites the file without the list; its sibling's entry comes back at its next beat (<= 30 s), and in that
  window a `Release` may delete the file (today's behaviour). Folders are updated whole, so this is rare.

**2B. One marker file per program.** `<machine>.<folder>.<pid>.prog`, touched each beat, deleted on release. `Release`
deletes the `.seat` file when no live `.prog` of the folder remains.
- Pro: old programs cannot overwrite the list. Con: more files and directory scans per beat, stale `.prog` cleanup,
  pid reuse needs the start time in the name, and the `.seat` and `.prog` states can disagree after a crash. Old
  programs must not see these files as folders: the extension must not end in `.seat` (the scan is
  `<machine>.*.seat`, `:202`).

### Effects
- S6/S9/Arena started together: each upserts its entry under the lock; the folder holds one seat. Today's
  `FolderProcessTests` case 2 (`FolderProcessTests.cs:64-89`) stays true: the earliest start is never lost.
- Switch Off (with rule 1 it happens for all folders at once): each program releases its own entry; the last one deletes
  the file. A program that is still beating stays listed, so its folder is never absent while a program runs.
- Clock set back/forward (#487): entry liveness uses the same steady-clock test as the file (`IsLive(seat, now, tick)`);
  a hung program (no beat for `Expiry`) is dropped and re-added at its next beat like today's `_started = now`
  (#487 `:127-133`).
- Several OS users: the file is replaced by rename, so a program of another user can update it; nothing is opened for
  writing in place.
- Windows / Linux / macOS: no new API. `Process.StartTime` is already used (`FolderSeats.cs:227-240`); the id
  `<pid>:<start ticks>` avoids pid reuse. On Linux/macOS an entry's start can differ by a few ms between reads; use it
  only as an id written once by its owner.
- Kill or power loss: no release runs; the entry expires after `Expiry` and, when it was the last one, the file with it
  (`Live(..., removeStale: true)`, `:194-225`). Same as today.

## Tests to write
Unit (extend `FolderSeatClockTests` style, both clocks faked, after #487 is merged):
1. Shared switch: A receives Off, B still has an old On: B's next beat sees Off, no seat file, players allowed.
2. Switch Off then On for two folders: both line up by process start at once; the older folder keeps the seat.
3. `seq` beats the wall clock: clock set back across a switch write; the newer answer still wins.
4. Switch record missing / corrupt / unwritable: each folder uses its own state; no exception leaves `Evaluate`.
5. 14-day and unreachable-hub grace apply to the shared record.
6. Release with two programs of a folder: the file stays with the other program's entry; other folders do not see a
   free seat (replaces the open-point-2 test).
7. Release by the last program deletes the file; an expired entry (clock jump, no beat) is dropped; `since` stays.
8. A file written by the old format (no `programs`) is read as one program and upgraded at the next beat.
9. Old program overwrites the file in the middle of two new ones: seat never lost to another folder for more than one
   beat; documented window.
Real processes (`HNMO.FolderProbe`, `FolderProcessTests`; new probe commands `switch` and `release`):
10. Three probes of one folder plus a second folder at full speed: two probes release one after another; the seat file
    exists until the third releases; the second folder never holds the seat before that.
11. Several probes write the switch record at once (8 writers x 200 rounds): `seq` strictly increases, no torn file,
    every reader sees On or Off, never neither.
12. `Process.Kill` of the last program: the seat is free after `Expiry`, not before (run with a shortened expiry through
    a test hook, so it needs no 2-minute wait).
13. One probe holds the computer's lock for more than 5 s: the others still finish (fail open) and nothing is lost.
Existing: `FolderLimitTests` (`:204-230` seats shared/released, `:433` dead older folder) must pass unchanged.

## Risks
- A bug in the shared switch could lock every folder (players blocked): keep fail open on any read/parse error and on a
  record older than 14 days; keep the log line on every state change.
- Two answers racing: `seq` under the lock settles it; the launcher must use the same lock or its write can lose.
- 2A rewrites the file on each beat from more than one program: bigger JSON, still one rename per beat; the beat rate
  (30 s per program) is unchanged.
- Release on clean stop changes visible behaviour (seat free at once): documented in the admin text.

## Order of work
1. Merge #487 first (both rules depend on its `Tick` and test fakes); rebase this work on it.
2. Rule 2 (2A) with unit tests 6-9 and process tests 10, 12 (self-contained, no hub change).
3. Rule 1 (1A) with unit tests 1-5 and process test 11; the launcher write in `HubFolderLimits.Remember`.
4. Admin panel text and `docs` for the hub contract note (`limits.enforce` is still per answer; the server shares it).
5. Package the folder and run the Windows checks below.

## Estimate
| Item | AI hours | Windows checks |
|---|---|---|
| Rule 2 (2A) code + tests | 4-5 | 2 |
| Rule 1 (1A) code + tests | 5-6 | 2 |
| Process tests, probe commands | 3 | included |
| Packaging, admin text, docs | 1-2 | 1 |
| Total | 13-16 | 5 passes |

Windows passes: (1) two folders, switch Off then On from the admin panel, check seats follow; (2) S6+S9+Arena of one
folder started together, stop two, the third keeps the seat; (3) kill the last program with Task Manager, the seat frees
after 2 minutes; (4) second Windows user runs a second folder; (5) clock set back and forward by 10 minutes while
running. Linux and macOS: the same cases by script, one pass each.

## Decisions needed
1. When folders' hub answers differ, which wins: the newest answer (proposed), or On if any folder says On?
2. Hub outage grace (`GraceDays`): one shared clock for the computer (any folder reaching the hub resets it, proposed),
   or still per folder?
3. Also release the seat on a clean server stop (last program frees it at once), or keep the 2-minute expiry only?
4. Programs of one folder from different versions overwrite each other's list for up to 30 s: accept (proposed) or
   require 2B?
5. Do both rules go in one pull request after #487 is merged (proposed), or rule 2 first as its own release?
