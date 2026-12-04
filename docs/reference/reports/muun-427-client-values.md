Muun values read from the owner's Season 9 desktop pack, Fri 27 Nov (Sydney). The pack stays on the PC; these values were added to the repo on 4 Dec 2026 (owner approved).

The comparison covers two things:
- the Muun table from #403 (`SeasonNineSystemsCatalog.cs`, which this PR doesn't change);
- this PR's logic (`MuunCompanion.cs`, `SeasonNineSystemsEngine.cs`).

Paths are relative to the pack's `Data` folder. How the files were read:
- Each file uses the old 3-byte XOR, with the key restarting at each record.
- I re-decoded a sample myself: the first Muun, the row count, and the dates of Luki/Tony.

## What matches

**`Local/MuunInfo.bmd`** (76 records of 14 x i32): all 76 Muuns match on every number. That covers item, Muun type, rank, option index, add-option type and value, evolution item, and skill delay (0/10000). No row is missing on either side.

**Highest level:** for every Muun, the number of non-zero Lv1..Lv5 values is rank + 1, which matches `MuunMaximumLevel`.

**`Local/Eng/MuunOption_eng.bmd`** (37 records): all 37 options match on option type, the evolved value, Lv1..Lv5, condition type, and condition values 1 and 2.

**Conditions:** the client's own condition texts confirm the PR's reading:

| Condition | Values | Client text | PR reading |
|---|---|---|---|
| 1 map | 56 | Swamp of Peace hunting field | map 56 |
| 2 level | 1-200, 1-300, 201-750 | "Level 1 ~ 200", "201 ~ Master Level" | level + master level |
| 3 hour | 1-12, 13-24, 18-24 | "1 ~ 12AM", "1 ~ 12PM", "6 ~ 12PM" | hours 1..24 |
| 4 weekday | 56, 60, 71, 79 | Mon-Wed, Mon-Thu, Thu-Sun, Wed-Sun | Sun=64 ... Sat=1 |

**Option types:** the option-type to stat mapping in `MuunCompanion.StatOf` agrees with the client texts.

## Mismatches

| What | PR | Client |
|---|---|---|
| Add-option period (all 76 Muuns) | none: the add option always applies | each Muun has a start and end date, for example Luki/Tony 2013-08-01..2013-09-14 and Taaf 2015-02-03..2015-03-03; 35 distinct periods, all between 2013 and 2015 |
| Add-option type 3 (value 2) | no bonus (`_ => baseVal`) | 18 Muuns have it (Lycan, Behemoth, Hound, Cyclop, Muty, Chafer, Sporty Girl, Taaf, Frozen and their forms); the client has no formula for any add-option type |
| Options 8, 10, 11, 12, 14, 53 | also apply in PvP | the client text says "(non-PvP)" |
| Option 36 text | "Increases +%d skill damage (Non-PvP)" | empty in the client |
| 6 evolved names | "(Evolved)" | "Witch (evolved)", "Skull (evolved)", "Pumpy (evolved)", "Purssil(Evolved)", "Loor(Evolved)", "Frozen(Evolved)" |

- **Add-option period:** the client alone can't show whether the server only applies the add option inside its period. If it does, the PR gives a bonus that never ends.

## Not in the pack
The values below have nothing in the client to check against:

| What | Client | PR |
|---|---|---|
| Level-up cost | no field, and no Muun recipe in `Local/Mix.bmd` | 10 energy x level (HNMO's own value) |
| Evolution cost / success rate | none; 13/211 Evolution Stone exists only as an item; the evolution target items match | 1 stone, 100% |
| Energy converter points (13/239) | none | rank + level formula (HNMO's own value) |
| Muun drop rates | none, they are server-only | `MuunDropRatePermille` 50 |

**Muun exchange (`Local/MuunExchange.bmd`):** this PR doesn't implement it. My reading, partly unclear:
- 2, 2 or 3 Wizardry Stones (13/240) give Scolpy (13/280), Chafer (13/282) or Mantis (13/278).
- The records also name 13/211 and a value 22, whose roles are unclear.

## Run and not run
- **Run:** read the client files with a local decoder script, then compared them with the PR's data and code.
- **Not run:** no tests and no game run; nothing about this PR was tested in the game.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
