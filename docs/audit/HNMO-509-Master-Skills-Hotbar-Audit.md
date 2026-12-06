# HNMO #509: desktop hotbar, icons, tooltips, cooldown and hotkeys of the 18 rank 6-9 active skills

## 1. Date and source

- Written 5 Dec 2026, about 16:30-17:30 AEDT (UTC+11), which is 12:30-13:30 ICT (UTC+7).
- Baseline: `4850af8c3` (the handoff's).
- Head audited: `7b672ba88`, the #509 head when the audit started. The fix for 463/524/567 was already in that head as
  `6a1a7673c`, merged through `eb70bfcbc`.
- This document and its patch are the commit after `7b672ba88`.
- The code was read on that head.
- Live evidence comes from the `windows-x64-in-game-tests` Release build of `eb9c4c9e5`. Its `client/` tree is the
  same as `7b672ba88`'s, apart from this audit's patch. That build ran against the QA package `qa-i129-pkg`, whose
  server was built from `7f060f58b`.
- Screenshots are in `D:\WorkSpace\qa-i135\small-fixes-a\` and are not in the repo.

## 2. Status words

- **VERIFIED**: checked in the code or the data on the audited head.
- **PASS**: an automated test or a live check ran on the stated build and passed.
- **FAIL**: it ran and failed.
- **BLOCKED**: it cannot run here (for example, no Mac).
- **NOT RUN**: it could run but was not run in this pass.
- **N/A**: does not apply, with the reason given.

## 3. Root cause of the numbers (463, 524, 567)

The root cause is VERIFIED by source, data and runtime.

The data chain for a hotbar slot:

1. `CharacterAttribute->Skill[slot]` holds the learned skill number.
2. `SkillAttribute[number].Magic_Icon` comes from `Data/Local/<lang>/Skill_<lang>.bmd`.
3. The client loads that file in both Realms (`ZzzOpenData.cpp` `OpenBasicData()`, line ~2212). There is no Season 9
   copy of the skill data on the desktop.
4. `UI::Skills::Icon::ResolveSkillIcon()` (`SkillIconAtlas.cpp` line 54): every number from `AT_SKILL_MASTER_BEGIN` on
   uses the master atlas, cell `magicIcon` (25 columns).
5. `IconSpriteName()` turns the cell into `MasterTree::IconSpriteName(magicIcon, usable)`.
6. That name is looked up in the `@spritesheet` in `themes/*/master_skill_icons.rcss`, which the RmlUi hotbar draws.

Every link of this chain was correct. The data is right too: the strengtheners have their own valid cells (163, 224,
267). The fault was in the art:

- The Season 6.3 atlases (`Data/Interface/new_Master_Icon.OZJ` and `new_Master_non_Icon.OZJ`) have a printed number
  instead of art in 18 cells, including 163, 224, 265 and 267.
- The Season 9 atlases in `Data_S9/Interface` have the art in those cells.

Of the handoff's hypotheses:

- No. 1 (missing or invalid Magic_Icon) is false.
- No. 2 and 3 (sprite not registered, or a name mismatch) are false.
- No. 5 (wrong atlas branch) is false.
- No. 6 (mixing up the learned number, slot and icon) is false.
- No. 7 (cache) is not relevant: interface textures are loaded once, not per Realm.
- No. 4 (the Realms use different atlases) is the closest. The difference is in the art, and the desktop shows the
  Season 6.3 atlas in both Realms.

**Fix** (`6a1a7673c`):

- `MasterTree::IsSeasonNineOnlyIconCell()` (`MasterSkillTreeLayout.cpp` lines 26-39) lists the 18 cells. The cells
  were found by comparing the two atlas pairs cell by cell.
- `IconSpriteName()` names `master-icon-s9-lit-*` and `master-icon-s9-grey-*` for those cells.
- Both themes register two more sprite sheets (`../../../../../Data_S9/Interface/new_Master_Icon.jpg` and
  `new_Master_non_Icon.jpg`).
- No icon number is hard-coded per skill.
- The 25-column grid is unchanged.
- The skill numbers in requests and hotkeys are unchanged.
- No Season 9 image is in the repo. The sheets point at the Season 9 data folder the game already ships (leak guard
  OK).

**Dependency** (VERIFIED): on a host without the `Data_S9` folder, these 18 cells draw nothing (an empty slot), not a
number. Every HNMO package ships `Data_S9`.

## 4. The 18 skills

From `Data/Local/Eng/skill_eng.bmd`, read at the fields the client uses. "Base" is SkillBrand (0 for a base skill,
shown here as itself). Every row's SkillUseType is 4 (`SKILL_USE_TYPE_MASTERACTIVE`). The table is VERIFIED by the test
in section 8.

| ID | Name | Base | Classes in the data | Mana | AG | Cooldown (Delay) | Magic_Icon | Row,Col | Sprites (lit / grey) |
|---|---|---|---|---|---|---|---|---|---|
| 344 | Blood Storm | 344 | DK/MG | 87 | 29 | 10 s | 44 | 1,19 | `master-icon-lit-44` / `master-icon-grey-44` |
| 346 | Blood Storm Strengthener | 344 | DK/MG | 95 | 31 | 10 s | 46 | 1,21 | `master-icon-lit-46` / `master-icon-grey-46` |
| 495 | Earth Prison | 495 | DW/MG | 180 | 15 | 10 s | 197 | 7,22 | `master-icon-lit-197` / `master-icon-grey-197` |
| 497 | Earth Prison Strengthener | 495 | DW/MG | 198 | 17 | 10 s | 201 | 8,1 | `master-icon-lit-201` / `master-icon-grey-201` |
| 521 | Iron Defense | 521 | DL | 64 | 29 | 60 s | 23 | 0,23 | `master-icon-lit-23` / `master-icon-grey-23` |
| 524 | Iron Defense Strengthener | 521 | DL | 70 | 31 | 60 s | 224 | 8,24 | `master-icon-s9-lit-224` / `master-icon-s9-grey-224` |
| 425 | Cure | 425 | Elf | 72 | 10 | 3 s (see 6) | 125 | 5,0 | `master-icon-lit-125` / `master-icon-grey-125` |
| 426 | Party Healing | 426 | Elf | 66 | 12 | 10 s | 126 | 5,1 | `master-icon-lit-126` / `master-icon-grey-126` |
| 429 | Party Healing Strengthener | 426 | Elf | 72 | 13 | 10 s | 129 | 5,4 | `master-icon-lit-129` / `master-icon-grey-129` |
| 430 | Bless | 430 | Elf | 108 | 18 | 3 s | 130 | 5,5 | `master-icon-lit-130` / `master-icon-grey-130` |
| 433 | Bless Strengthener | 430 | Elf | 118 | 20 | 3 s | 133 | 5,8 | `master-icon-lit-133` / `master-icon-grey-133` |
| 427 | Poison Arrow | 427 | Elf | 22 | 27 | 10 s | 127 | 5,2 | `master-icon-lit-127` / `master-icon-grey-127` |
| 434 | Poison Arrow Strengthener | 427 | Elf | 24 | 29 | 10 s | 131 | 5,6 | `master-icon-lit-131` / `master-icon-grey-131` |
| 432 | Summon Satyros | 432 | Elf | 525 | 52 | none | 132 | 5,7 | `master-icon-lit-132` / `master-icon-grey-132` |
| 461 | Blind | 461 | Sum | 115 | 25 | 10 s | 161 | 6,11 | `master-icon-lit-161` / `master-icon-grey-161` |
| 463 | Blind Strengthener | 461 | Sum | 126 | 27 | 10 s | 163 | 6,13 | `master-icon-s9-lit-163` / `master-icon-s9-grey-163` |
| 565 | Blood Howling | 565 | RF | 100 | 200 | 120 s | 265 | 10,15 | `master-icon-s9-lit-265` / `master-icon-s9-grey-265` |
| 567 | Blood Howling Strengthener | 565 | RF | 110 | 220 | 120 s | 267 | 10,17 | `master-icon-s9-lit-267` / `master-icon-s9-grey-267` |

**Classes** (VERIFIED): the data's class columns agree with the server (`SkillsInitializer.RankEightActives.cs`):

- Blood Storm: Blade Master and Duel Master;
- Earth Prison: Grand Master and Duel Master;
- Iron Defense: Lord Emperor;
- the five Elf skills: High Elf;
- Blind: Dimension Master;
- Blood Howling: Fist Master.

They also agree with the cast table, `MasterActiveSkills.h` `Table` (line 111). No class gets a skill the server
doesn't give it. The hotbar only shows learned skills, the ones the server sent.

**Season**: the desktop uses the same 18 numbers and the same skill data in both Realms (VERIFIED). Whether the Season 9
server configuration gives the same 18 skills was not checked in this pass (NOT RUN). Live casts on Season 9 were seen
for 10 skills in i165.

## 5. Tooltips (VERIFIED in code)

- `Tooltip::BuildModelForSlot(Type)` (`SkillTooltip.cpp`):
  - `Type` is a skill slot (`CSkillList::QueueTooltip`, or `FindHotKey()` on the siege skill), not a skill number.
  - It reads the learned number from `CharacterAttribute->Skill[Type]` and builds everything from
    `SkillAttribute[learned number]`.
  - So a strengthener shows its own name, mana, AG and cooldown, not its base skill's.
- **Fixed in this audit:**
  - `BuildModelForSlot` had no bounds check before `Skill[Type]`. No current caller passes a bad slot: the pet commands
    (120-128) are handled first, and the tooltip index is set only from real slots.
  - It now returns "no tooltip" for `Type < 0` or `Type >= MAX_SKILLS`.
- **Live** (PASS, Windows, Season 6.3): Blind Strengthener's tooltip is "Blind Strengthener / Wizardry Dmg 329~656 /
  Range 3 / Mana 126 / A G use 27 / Cooldown 10.0 sec / Energy Requirement 201". Mana and AG match the data above
  (`3-tooltip-463-s6-1600.jpg`, `3-tooltips-crop.png`).
- Live tooltips of the other skills: see section 9.
- **Languages:** the skill names come from the skill data of the selected language. The labels (Mana, Range, Cooldown)
  come from GlobalText, in English and Vietnamese. The Vietnamese tooltip is NOT RUN live.
- **Seen in passing, not in scope:** Plasma Storm's red line prints "50%%" (a doubled percent in a text shown without
  formatting). It is a Fenrir skill, not one of the 18, and was not changed.

## 6. Cooldown (VERIFIED in code)

- The hotbar sweep (`CSkillList::GetHotKeySlotCooldownFraction` → `ComputeSkillCooldownFraction(slot)`) is keyed by
  skill slot.
- It uses `CharacterAttribute->SkillDelay[slot]` against `SkillAttribute[Skill[slot]].Delay`. So each learned skill
  has its own timer.
- A strengthener replaces its base skill in its slot, so they never run two timers.
- The timer starts in `CSkillManager::CheckSkillDelay` when a cast is sent. Moving a skill to another hotkey does not
  touch the slot's timer, so a rebind neither resets nor skips a cooldown.
- **Data against the server** (VERIFIED, and pinned by the new test): the data's Delay equals the server's
  `SkillDelays` for all 18 (Summon Satyros has none on either side).
- **One gap, fixed:** the server also gave Cure a 20-second cooldown of its own (`CureSkillPlugIn.Cooldown`), on top of
  the 3-second skill delay.
  - The desktop's sweep and tooltip show 3 s, so a second Cure within 20 s was refused while the client looked ready.
  - **Owner decision (5 Dec 2026): 3 s.** `CureSkillPlugIn.Cooldown` is now 3 s.
  - A new server test (`EveryCoolTimePlugInMatchesTheSkillDelay`) checks that every cool-time plug-in equals the skill
    delay: Blind 10 s, Blood Howling 2 min, Cure 3 s, Iron Defense 1 min, Party Healing 10 s, Poison Arrow 10 s.
- Live sweeps: see section 9. NOT RUN: after a reconnect and after a Realm switch. Whether `SkillDelay` is cleared on
  those paths was not traced.

## 7. Hotkeys (VERIFIED in code)

- A hotkey holds a skill slot (`CSkillList::m_iHotKeySkillType`). The learned number is looked up from the slot when
  the skill is used or drawn.
- **Saved** (`SaveOptions()`, `ZzzOpenData.cpp` ~line 1530): as the slot's full 16-bit skill number, big-endian
  (`SkillHotkeyConfiguration.h`).
- **Loaded** (`WSclient.cpp` ~line 9984): read back by finding the slot that holds that number. A hotkey whose skill
  isn't learned isn't bound.
- So 463, 524 and 567 survive a save and load without being cut to 8 bits. The new test pins this for all 18.
- `IsArrayUp` / `IsArrayIn` take a `BYTE`, but they are given slot indices (fewer than 64) and pet commands (120-128),
  never skill numbers. This is VERIFIED and was not changed.
- **Upgrade to a strengthener:** the server puts the strengthener in the base skill's slot. A bound hotkey follows it
  at once, because it holds the slot.
  - Before this audit: if the options were saved before the upgrade, the saved number was the base skill's, and after a
    relog that hotkey came back empty (the original client's behaviour).
  - **Owner decision (5 Dec 2026): keep the hotkey.** The load path (`WSclient.cpp`) now uses
    `HotkeyConfiguration::SlotForSavedSkill()`. It takes the exact skill first, else the slot whose master skill
    replaced the saved one, following SkillBrand up to 8 steps: base, strengthener, proficiency, mastery.
  - A strengthener never binds to its base skill.
  - Tests are in `test_skill_hotkey_configuration.cpp`.
- Live binding, rebinding and relog: see section 9. NOT RUN: reconnect and Realm switch.

## 8. Patch and automated tests

**Patch** (this audit's commit):

- `SkillTooltip.cpp`: the slot bounds check (section 5).
- `SkillHotkeyConfiguration.h` and `WSclient.cpp`: a saved hotkey follows the skill's strengthener (section 7), with
  four new test cases in `test_skill_hotkey_configuration.cpp`.
- Server `CureSkillPlugIn`: cool time 3 s, with the parity test above (section 6).
- `client/tests/ui/test_skill_icon_atlas.cpp`, two new test cases:
  - "the 18 rank 6-9 active skills: skill data, base skill, cooldown and hotkey number agree". It is table-driven over
    all 18 and checks:
    - SkillUseType is master active;
    - SkillBrand equals the cast table's base skill;
    - Delay equals the server's `SkillDelays`;
    - the 16-bit hotkey round trip;
    - a strengthener has its own icon cell, not its base skill's.
  - "an empty skill slot draws no icon and names no sprite".
  - The existing test from `6a1a7673c` already checks that the 36 lit and grey sprites of the 18 skills exist in both
    themes and that the Season 9 atlases exist.

**Results** (Windows x64, Release, on this commit's tree):

- `skill_icon_atlas_tests` built.
- `ctest -R "skills\]"`: 30 of 30 passed.
- The full CTest is in section 11.

**Not covered by unit tests:**

- The RmlUi drawing itself.
- The tooltip model with a live hero (it needs the game's globals).
- The cooldown sweep timing.
- These are live items (section 9).

## 9. Live matrix

**Run:** 5 Dec 2026, about 18:55-19:45 AEDT, on Windows 11 x64. The build is in section 10, `4b541df16`. It ran against
the QA package `qa-i129-pkg`: Season 6.3 on 44416, Season 9 on 44516. The window was 1024x768 with the legacy theme in
both Realms. Screenshots are in `D:\WorkSpace\qa-i135\hotbar-live\` and are not in the repo.

**Characters** (QA DB): the test400 account has DK, DW, Elf, DL and MG; testgm2 has Sum and RF. No DB value was changed
in this pass; a backup was taken first.

**How each column was checked:**

- **Icon lit:** the icon in the skill list and on the hotbar shows its art, not a printed number.
- **Selected:** the skill is set as the current skill, and the current-skill box shows its icon.
- **Tooltip:** name, mana, AG and cooldown are compared with the section 4 table.
- **Cooldown:** screenshots at about 0.8 s, half of the cooldown, cooldown minus 0.7 s, and cooldown plus 1.5 s. The
  sweep must cover the icon right after the cast, shrink, and be gone at the end.
- **Hotkey:**
  - Ctrl+digit binds the hovered skill.
  - Binding the same skill to another digit is the rebind, and the old digit must become empty.
  - There is no separate "clear" action in the UI. Rebinding empties the old key, and that was seen every time.
- **Relog:** log out to character select, choose the same character again, and look at the hotbar.
- **Cast regression:** one cast that the server accepts, with mana or AG going down.

Season 6.3 Realm:

| Skill | Class | Icon lit | Icon grey | Selected | Tooltip | Cooldown | Hotkey bind / rebind | Cast | Relog | Files |
|---|---|---|---|---|---|---|---|---|---|---|
| 344 | DK | PASS | NOT RUN (a) | PASS | PASS 87 / 29 / 10 s | PASS 10 s | PASS 1 -> 2 | PASS | PASS | `s6-344-*` |
| 346 | MG | PASS | NOT RUN (a) | PASS | PASS 95 / 31 / 10 s | PASS 10 s | PASS -> 2 | PASS (b) | PASS | `s6-346-*`, `s6-497-346-*` |
| 495 | DW | PASS | NOT RUN (a) | PASS | PASS 180 / 15 / 10 s (c) | PASS 10 s | PASS 1 -> 4 | PASS | PASS | `s6-495-*` |
| 497 | MG | PASS | NOT RUN (a) | PASS | PASS 198 / 17 / 10 s | PASS 10 s | PASS 1 -> 3 | PASS | PASS | `s6-497-*` |
| 521 | DL | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | |
| 524 | DL | PASS | NOT RUN (a) | PASS | PASS 70 / 31 / 60 s | PASS 60 s | PASS 1 -> 5 | PASS | PASS | `s6-524-*` |
| 425 | Elf | PASS | NOT RUN (a) | PASS | PASS 72 / 10 / 3 s | PASS 3 s (e) | PASS 6 -> 1 | PASS | PASS | `elf-tip-*`, `s6-425-*`, `s6-elf-*` |
| 426 | Elf | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | |
| 429 | Elf | PASS | NOT RUN (a) | PASS | PASS 72 / 13 / 10 s | PASS 10 s | PASS -> 2 | PASS | PASS | `elf-tip-*`, `s6-429-*`, `s6-elf-*` |
| 430 | Elf | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | |
| 433 | Elf | PASS | NOT RUN (a) | PASS | PASS 118 / 20 / 3 s | PASS 3 s | PASS -> 3 | PASS | PASS | `elf-tip-*`, `s6-433-*`, `s6-elf-*` |
| 427 | Elf | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | |
| 434 | Elf | PASS | NOT RUN (a) | PASS | PASS 24 / 29 / 10 s | PASS 10 s | PASS -> 4 | PASS | PASS | `elf-tip-*`, `s6-434-*`, `s6-elf-*` |
| 432 | Elf | PASS | NOT RUN (a) | PASS | PASS 525 / 52 / no cooldown | PASS: no sweep | PASS -> 5 | PASS | PASS | `elf-tip-*`, `s6-432-*`, `s6-elf-*` |
| 461 | Sum | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | |
| 463 | Sum | PASS | NOT RUN (a) | PASS | PASS 126 / 27 / 10 s | PASS 10 s | PASS 1 -> 2 | PASS | PASS | `s6-463-*` |
| 565 | RF | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | N/A (d) | |
| 567 | RF | PASS | NOT RUN (a) | PASS | PASS 110 / 220 / 120 s | PASS 120 s | PASS 1 -> 3 | PASS | PASS | `s6-567-*` |

Season 9 Realm (separate Season 9 characters of the same accounts; their hotbar started empty):

| Skill | Class | Icon lit | Icon grey | Selected | Tooltip | Cooldown | Hotkey bind / rebind | Cast | Relog | Files |
|---|---|---|---|---|---|---|---|---|---|---|
| 463 | Sum | PASS | NOT RUN (a) | PASS | PASS 126 / 27 / 10 s | PASS 10 s | PASS 1 -> 2 | PASS: mana -144, AG -27 | PASS | `s9-463-*` |
| 524 | DL | PASS | NOT RUN (a) | PASS | PASS 70 / 31 / 60 s | PASS 60 s (f) | PASS 1 -> 2 | PASS | PASS | `s9-524-*` |
| 567 | RF | PASS | NOT RUN (a) | PASS | PASS 110 / 220 / 120 s | PASS 120 s (f) | PASS 1 -> 3 | PASS: AG -220 (g) | PASS (h) | `s9-567-*` |

Tooltip and cooldown visible together: `s6-463-tooltip-cooldown-1024.jpg`, `s6-524-tooltip-cooldown-1024.jpg`,
`s6-567-tooltip-cooldown-1024.jpg`, `s9-463-tooltip-cooldown-1024.jpg`, `s9-524-tooltip-cooldown-1024.jpg` and
`s9-567-tooltip-cooldown-1024.jpg`.

**Notes:**

- (a) **Grey: NOT RUN.** On these characters the grey state comes only from stat requirements (energy: 461/463 201,
  495/497 127, 432 280) and the Monk rules. Mana is not a grey condition (`IsHudSkillUsable`). The run rules allow
  raising level and energy in the QA DB but not lowering them, so no grey condition was reachable.
- (b) Blood Storm (344, 346): the server charged 29 AG for 346, while the tooltip says 31. The server source gives 346
  87 mana and 29 AG (`SkillsInitializer.cs` line 698); the client data gives 95 and 31. The client mana bar did not
  drop on 344 or 346 casts. This is a data difference between client and server, not a hotbar fault. It is reported and
  not fixed.
- (c) While the 495 tooltip was open, system notices were drawn over its cooldown line. The same happened over the
  name line of 524 and 567 in Season 9. This is z-order: the notices draw above the tooltip.
- (d) **N/A:** the base skills 521, 426, 427, 430, 461 and 565 are not on any of these characters' hotbars. The
  learned strengthener (524, 429, 434, 433, 463 and 567) replaces the base skill in its slot (section 6), so the base
  skill cannot be drawn, bound or cast. Their data rows are pinned by the test in section 8.
- (e) **Cure:** a second Cure 4.3 s after the first was refused by the server (no mana or AG spent) while the client
  showed it ready. This is expected. The package server is built from `7f060f58b`, which does not have the 3 s Cure
  cool time (section 6), so it still uses 20 s. The 3 s server change is NOT RUN live.
- (f) At half of the cooldown about 40% of the icon was clear, not 50%. The sweep was gone at cooldown minus 0.7 s and
  at cooldown plus 1.5 s. `ComputeSkillCooldownFraction` is linear. The likely cause is the overlay's size against the
  Season 9 cell; it was not traced.
- (g) In Season 9 the mana bar dropped more than the tooltip says. 567 dropped 126 on two casts, where the tooltip and
  the server source say 110. 463 dropped 144, where the tooltip says 126. AG matched both times. Not traced.
- (h) After the 567 relog in Season 9 the key 3 icon was still under its sweep, so the cooldown survived the relog.
- **Reconnect** (a lost connection, not a logout) and **Realm switch** with the same character: NOT RUN. The two Realms
  have separate characters, so a hotkey cannot carry from one Realm to the other.
- **Seen, out of scope:**
  - The Sum and RF skill lists (and others) have cells that are plain white or a grey statue, with no tooltip. These are
    likely skills with no Season 6.3 skill data. They are not among the 18.
  - In the Season 9 theme, the skill tooltip is drawn far to the right of the hovered cell. For example, a cell at
    x 527 had its tooltip at x 705-910.
  - In the Season 9 tray, the small hotkey digit is drawn up and to the left of its cell.

| Platform | Season 6.3 | Season 9 |
|---|---|---|
| Windows x64 | PASS for the 12 visible skills; grey NOT RUN; 6 base skills N/A | PASS for 463, 524 and 567; grey NOT RUN |
| macOS Intel x64 | BLOCKED: no Mac here | BLOCKED |
| macOS Apple Silicon | BLOCKED: no Mac here | BLOCKED |

There is no "before" screenshot of the numbers in this pass. The QA report in #506 (comment 7423741641) has them.

## 10. Build identity

- Live (section 9): `Main.exe` from the `windows-x64-in-game-tests` Release build of `4b541df16`. It was built in its
  own worktree on 5 Dec 2026 at 18:51:57 AEDT. It is 37,210,624 bytes, SHA-256
  `50c48245ede3b4e11ac7709e4528133edeea976da8b5134bab93efe6aa1cff30`.
- Server: the QA package `qa-i129-pkg`, built from `7f060f58b`. It does not have this audit's Cure change.
- The earlier group A evidence (section 5, the first 463 tooltip) came from the build of `eb9c4c9e5`, built
  5 Dec 14:03 AEDT, SHA-256 `12F76834…1912`.
- Unit tests: `windows-x64` Release build of this audit's commit.

## 11. Remaining work and blockers

1. **NOT RUN** (section 9): the grey icon state, a reconnect, the Realm switch with one character, and Cure's 3 s
   cool time on a server that has it. The rest of the Windows live pass ran on `4b541df16`.
2. **BLOCKED:** macOS Intel and Apple Silicon. They need a Mac; the CI only builds.
3. **Owner decisions:** both are taken and done: Cure to 3 s (section 6); hotkeys follow the strengthener after a relog
   (section 7).

## 12. Recommendation

- **Hotbar scope: GO for the icon fix.** The root cause is proven; 463, 524 and 567 draw their icons on Windows; the
  data, sprites, cooldown values and hotkey numbers of all 18 are pinned by tests.
- **NO-GO for "full acceptance"** until the live items in section 11 are run or accepted as BLOCKED.
- This says nothing about the rest of #509.
