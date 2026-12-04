# Coordinate trace [219,132] -> [172,111] (S6.3 Noria), 3 Dec 2026 23:45 AEDT

**Explained, not a reconnect bug.** The two coordinates come from two different sessions of the Antigravity run on
3 Dec ~01:30–01:52 AEDT:
- Session 1 (~01:31–01:37): I129Six walked to [219,132] and fought a Spider; the TCP drop's reconnect failed (the old
  unencrypted reconnect login, "multiple of 11", since fixed in bc878593c).
- Session 2: the agent wrote at 14:51:43Z "Re-running S6.3 entry (I129Six), Noria warp, and TCP drop/restore"; its
  script logged in through the UI, warped to Noria (a random cell of the Noria spawn gate, x 171–176 / y 108–116), and
  the last result before "=== DROP 47902 at 01:51:48.531" was {"map":3,"position":[172,111]}. After the reconnect it
  stayed at [172,111].
Source: C:\Users\nguye\.gemini\antigravity\brain\b55d7a70-f3b6-4f1b-8b5b-42ee7059853a\.system_generated\logs\transcript.jsonl
(steps 6373–6434).

Live re-check on the QA stack (Main.exe of antigravity/desktop-client built 23:45, one PID):

| case | what | result |
|---|---|---|
| A | move to [219,132], drop 47902 for 6 s, restore | back at [219,132], alive |
| B | after a long single `move` (no server walk rejection seen) | position kept |
| C | drop 60 s next to monsters | back at [219,132], alive, HP unchanged: the server doesn't keep a disconnected character in the world |
| D1 | saved at Noria [207,121], a wall cell (terrain value 4 = Blocked, inside a 5×7 block of 4s) | moved into the town safezone at [175,109], alive; walking works; stored after logout [212,131]. Code: PlayerMapTransitions.cs:279–284 checks the cell, RecoverFromBlockedSpawnAsync → WarpToSafezoneAsync (no Information log line). My earlier code reading (Player.cs only) missed this path. |
| D2 | saved at [255,255] (value 4) | moved to the safezone [172,111]; a move into a blocked cell stopped short with no_path |

Case D ran 4 Dec ~05:00 AEDT on the QA package only, with a full pg_dump before any edit
(`trace\backup-20261204-050350.sql`) and the I129Six row snapshot; the row was restored exactly (same md5,
position [219,132]) and its 14 stat values match the dump; inventory rows were not compared.

Rule: the server restores the last saved position; it moves a character to a safezone on death (respawn at the
map's spawn gate), an inactive map, a mini game map without a running game, a missing map, a warp, or a saved
position on an unwalkable (blocked) cell.
