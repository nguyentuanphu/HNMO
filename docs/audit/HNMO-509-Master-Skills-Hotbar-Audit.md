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
- NOT RUN live: the tooltips of the other 17 skills, including 524 and 567.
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
- NOT RUN live: the cooldown sweep of 463, 524 and 567. NOT RUN: after a reconnect and after a Realm switch. Whether
  `SkillDelay` is cleared on those paths was not traced in this pass.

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
- NOT RUN live: binding, rebinding and clearing each of the 18, relog, reconnect, character switch, Realm switch.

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

These live results are from group A's run on `eb9c4c9e5`, Windows, Season 6.3.

| Skill | Icon lit | Icon grey | Selected | Tooltip | Cooldown | Hotkey | Cast regression | Relog / reconnect | Realm switch |
|---|---|---|---|---|---|---|---|---|---|
| 463 | PASS (`3-icon-463-s6-1600.jpg`) | NOT RUN | NOT RUN | PASS (`3-tooltip-463-s6-1600.jpg`) | NOT RUN | NOT RUN | PASS (cast in i165) | NOT RUN | NOT RUN |
| 524 | PASS (`3-icon-524-s6-1024.jpg`) | NOT RUN | NOT RUN | NOT RUN | NOT RUN | NOT RUN | PASS (i165) | NOT RUN | NOT RUN |
| 567 | PASS (`3-icon-567-s6-1600.jpg`) | NOT RUN | NOT RUN | NOT RUN | NOT RUN | NOT RUN | PASS (i165) | NOT RUN | NOT RUN |
| other 15 | NOT RUN | NOT RUN | NOT RUN | NOT RUN | NOT RUN | NOT RUN | PASS for the 10 cast in i165 (497 and Satyros in group A) | NOT RUN | NOT RUN |

| Platform | Season 6.3 | Season 9 |
|---|---|---|
| Windows x64 | partial (above) | NOT RUN |
| macOS Intel x64 | BLOCKED: no Mac here | BLOCKED |
| macOS Apple Silicon | BLOCKED: no Mac here | BLOCKED |

There is no "before" screenshot of the numbers in this pass. The QA report in #506 (comment 7423741641) has them.

## 10. Build identity

- Live: `Main.exe` from the `windows-x64-in-game-tests` Release build of `eb9c4c9e5`, built 5 Dec 14:03 AEDT,
  SHA-256 `12F76834…1912`.
- Unit tests: `windows-x64` Release build of this audit's commit.

## 11. Remaining work and blockers

1. **NOT RUN:** a live pass of the rest of section 9 on Windows for both Realms. It needs about 1.5-2 hours with the
   in-game-tests build and the QA package. Characters for every class are needed; the QA DB has them.
2. **BLOCKED:** macOS Intel and Apple Silicon. They need a Mac; the CI only builds.
3. **Owner decisions:** both are taken and done: Cure to 3 s (section 6); hotkeys follow the strengthener after a relog
   (section 7).

## 12. Recommendation

- **Hotbar scope: GO for the icon fix.** The root cause is proven; 463, 524 and 567 draw their icons on Windows; the
  data, sprites, cooldown values and hotkey numbers of all 18 are pinned by tests.
- **NO-GO for "full acceptance"** until the live items in section 11 are run or accepted as BLOCKED.
- This says nothing about the rest of #509.
