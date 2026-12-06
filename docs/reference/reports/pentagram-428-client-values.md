Pentagram and Errtel values read from the owner's Season 9 desktop pack, Fri 27 Nov (Sydney). The pack stays on the PC; these values were added to the repo on 4 Dec 2026 (owner approved).

The comparison covers two things:
- the table from #403 (`SeasonNineSystemsCatalog.cs`);
- this PR's logic (`Pentagram.cs`, `PentagramActions.cs`).

Paths are relative to the pack's `Data` folder. How the files were read:
- Each file uses the old 3-byte XOR, with the key restarting at each record.
- I re-decoded the first errtel rows and the first mix recipe myself.

## Pentagram items (`Local/Eng/PentagramOption_eng.bmd`, `Local/Eng/Item_eng.bmd`)

**Grades and options:** these match for 12/200..214.
- Grades: 200-207 = 1, 208-211 = 2, 212-214 = 3.
- Options: 203: 2; 205: 3; 207: 1; 208: 4,3; 209: 5,3; 210: 4,6; 211: 5,6; 212: 7,3; 213: 7,4; 214: 7,5.

**Slots:** the client has no slot count per pentagram, so nothing in it supports `UsableSlots = grade + 2` or "any errtel in any open slot".
- The UI has five slot images (`Interface/GFx/pentaSlot0..4.ozd`).
- The set-option requirements (below) name a slot index together with an errtel rank and level.
- This suggests slot i holds one errtel kind, in the order 0 Anger, 1 Blessing, 2 Integrity, 3 Divinity, 4 Gale. This reading is tentative.

**Elemental attack and defense:** the pentagram's own elemental attack is in `Item_eng.bmd`.
- The catalog's min/max match it, for example 200: 30/45, 212-214: 209/284.
- A third value is probably elemental defense, for example 200: 30, 212-214: 288.
- `Pentagram.ElementalDamage` uses only the errtel options and ignores both values.

**Level of 12/202..214:** the item catalog on `integration/s9` has 255, the client 300, probably because the catalog stores level in a byte. This is outside this PR.

## Errtel options (`Local/Eng/PentagramJewelOptionValue_eng.bmd`, 60 records)
All 60 rows match on item, rank, option number, option rate, and the values at levels 0, 5 and 10.

**Mismatch, levels 1-4 and 6-9:** the client has a value for every level 0..10. `Pentagram.OptionValue` draws a straight line between levels 0, 5 and 10. For 23 options that line is wrong, and too high every time:

| Options | Client Lv0..Lv10 | PR at the differing levels |
|---|---|---|
| 0 Elemental damage | 30 33 38 45 54 65 78 93 113 138 168 | Lv1-4: 37 44 51 58; Lv6-9: 85 106 126 147 |
| 20, 21, 30, 31, 120, 121, 130, 131 | 30 35 43 54 66 80 97 117 142 172 207 | 40 50 60 70 / 105 130 156 181 |
| 50, 70, 71, 80, 81, 170, 171, 180, 181 | 10 13 17 22 28 35 43 52 62 73 85 | 15 20 25 30 / 45 55 65 75 |
| 200, 240 | 1 2 3 4 5 6 7 8 10 12 15 | Lv7-9: 9 11 13 |
| 220, 221, 222 | 20 25 30 35 40 50 60 70 80 90 100 | Lv1-4: 26 32 38 44 |

The other options (the 5-20% ones, 140/141, 190/191, 210-213, 223) are linear in the client too, and match.

**Option 240:** the client text reads "Occurence".

**Per-level rates:** each record also has a rate for each of levels 1..10. These are probably the errtel level-upgrade success rates, which this PR doesn't have:

| Options | Lv1..Lv10 |
|---|---|
| 0-91 (except below) | 90 80 70 70 60 60 60 50 50 50 % |
| 170, 171, 180, 181 | 90 80 70 70 60 60 60 50 50 40 % |
| 100-164, 190, 191 | 80 80 70 70 60 60 50 50 40 40 % |
| 200-240 | 70 70 60 60 50 50 40 40 30 30 % |

**Extraction rates:** the catalog's `ErrtelExtractionRates` has no counterpart in the client, so it can't be checked.

## Set options (`Local/Eng/PentagramOption_eng.bmd`, second table)
None of the seven is implemented here. Requirements are given as (slot, errtel rank, errtel level); this reading is tentative.

| # | Text | Requirements |
|---|---|---|
| 1 | Pentagram damage +10% | (0,2,3) |
| 2 | Pentagram defense +10% | (0,2,3) |
| 3 | Elemental critical damage chance +10% | (0,2,3) |
| 4 | Defense to elemental defense +5% | (0,3,5), (1,3,5) |
| 5 | Damage to elemental attack +1% | (0,3,5), (1,3,5) |
| 6 | Resistance against the stronger element +5% | (1,3,6), (2,3,6) |
| 7 | Resistance against elemental attack +5% | (1,3,6), (2,3,6), (3,3,6) |

## Mixes
**`Local/PentagramMixNeedSource.bmd`** (30 recipes): the file doesn't say what each mix makes. The likely meaning of each type is given in brackets; it is not confirmed.

| Type | # | Sources | Success | Zen |
|---|---|---|---|---|
| 0 (making materials / errtels?) | 1 | Mithril Fragment Bunch 12/148 + Chaos | 80% | 100,000 |
| 0 | 2 | Elixir Fragment Bunch 12/149 + Chaos | 60% | 100,000 |
| 0 | 3 | Mithril 12/145 + Elixir 12/147 + Bless | 50% | 100,000 |
| 0 | 4-18 | each pentagram 12/200..214 + 1 Jewel of Harmony | 50% | 100,000 |
| 2 (errtel level upgrade?) | 1-10 | Jewel Combination Frame 12/150 + Bless, for levels 0..9 | 0 here, probably the per-level rates above | 100k, 100k, 150k, 200k ... 500k |
| 3 (errtel rank upgrade?) | 2 | Spirit Powder + Bless + Soul (1 each) | 50% | 100,000 |
| 3 | 3 | Spirit Powder + Bless + Soul (2 each) | 50% | 100,000 |

**`Local/Mix.bmd`**, chaos mix of a pentagram (12/200..214):

| Upgrade | Jewels | Zen | Success |
|---|---|---|---|
| +9 to +10 | Chaos 1, Bless 1, Soul 1 | 2,000,000 | 60% |
| +10 to +11 | Chaos 1, Bless 2, Soul 2 | 4,000,000 | 55% |
| +11 to +12 | Chaos 1, Bless 3, Soul 3 | 6,000,000 | 50% |
| +12 to +13 | Chaos 1, Bless 4, Soul 4 | 8,000,000 | 45% |
| +13 to +14 | Chaos 1, Bless 5, Soul 5 | 10,000,000 | 40% |
| +14 to +15 | Chaos 1, Bless 6, Soul 6 | 12,000,000 | 30% |

**What this PR does:**
- It has none of these mixes, and its mix and extract bonus settings are unused.
- Errtel removal (`RemoveErrtelAsync`) is free and always succeeds. The client has no extraction recipe or rate to check that against.

**Side note on `Mix.bmd`:** its recipes are 660 bytes long, while the web client's `mixRecipes.ts` reads 656.

## Not in the pack
- **Monster elements:** `Npcname_eng.bmd` holds names only; the monster files are models.
- **Element advantages:** the element-advantage cycle and its 15% bonus (this PR's own values).
- **Drop rates:** pentagram, errtel and material drop rates (server-only).
- **Extraction:** the errtel extraction rate and cost.

## Run and not run
- **Run:** read the client files with a local decoder script, then compared them with the PR's data and code.
- **Not run:** no tests and no game run; nothing about this PR was tested in the game.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
