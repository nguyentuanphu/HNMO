# HNMO #509: desktop client, Master Tree rank 6-9 active skills

Branch `claude/desktop-skills`, based on #509 `7f060f58b`. Written 5 Dec 2026.

## Status words

- **IMPLEMENTED**: the code is on the branch. Nothing more is claimed.
- **AUTOMATED TEST PASS**: a unit test (CTest/doctest) or server test (NUnit) covers it and passed on this branch.
- **LIVE VERIFIED**: cast from the desktop client (`windows-x64-in-game-tests` Release build of this branch) against the
  local QA package `qa-i129-pkg` (server built from #509 `7f060f58b`). The server accepted it, and the effect was seen in a
  screenshot.
  - The cast is proven by a `skill` → `Cast` result plus a server-side change: mana/AG spent, a buff, a kill, a heal or
    the summon.
  - Screenshots are in `D:\WorkSpace\qa-i135\desktop-skills\` and are not in the repo.
  - The QA package's server does not contain this branch's server patch (below).

## What the desktop did before

The desktop had no enum values for these skills: 344/425/461/495/521/565 existed in `_enum.h` only as monster numbers. It
had no cast path and no effect, so a click on one of them did nothing.

## The change (client)

**One table** (`client/src/source/GameLogic/Skills/MasterActiveSkills.h`, `Table`, line 111).

- Each of the 18 numbers has one row:
  - learned number and base skill
  - classes
  - cast shape (which packet, which target)
  - weapon need
  - server range
  - whether auto attack continues
  - caster action
  - effect
- A strengthener's row repeats its base's behaviour. This is a test, not a convention.
- Everything else reads the table: `BaseOf`, `IsLearnedBy`, `ShapeOf`, `UsesAreaRequest`, `WeaponOf`, `KeepsAutoAttack`,
  `ServerCastRange`, `CastRange`, `ActionOf`, `LookOf`, `TargetKeyFor`.

**Wire.**
- The number the hero learned (e.g. 346, 429, 433, 434, 463, 497, 524, 567) is what is sent. The base number is only
  used to pick the behaviour.
- Existing packet builders are used and no protocol was added:
  - `SendRequestMagic` → TargetedSkill C3 0x19
  - `SendRequestMagicContinue` → AreaSkill C3 0x1E
- Both carry `SkillId` as u16 big-endian at offset 3:
  - client binding `Dotnet/PacketBindings_ClientToServer.h:225/233` (`uint16_t`)
  - server `Network/Packets/ClientToServer/ClientToServerPackets.xml:2302-2320` (0x19) and `:2388-2428` (0x1E)
- The server's echoes (SkillAnimation 0x19, AreaSkillAnimation 0x1E, `ServerToClientPackets.xml:1398-1420` / `:1362-1396`)
  also carry u16 and echo the cast number. The client rebuilds it as `(MagicH << 8) + MagicL` (`WSclient.cpp:4125/5165`).
- Nothing above 255 is truncated. Season 6.3 and the S9 realm use the same definitions.
- The 1-byte variants (`*075`/`*095`) are only for 0.75-0.95 clients.

**Cast** (`client/src/source/GameLogic/Combat/MasterActiveSkillCast.cpp`, `CastMasterActiveSkill`, line 499).
1. Checks the class, mana (uses a potion when short), AG and energy (the skill data's flat requirement; the server has
   the same, e.g. Earth Prison 127, Satyros 280).
2. Checks the weapon: a melee weapon for Blood Storm, or a bow plus arrows for Poison Arrow.
3. Walks into range if needed (MOVEMENT_SKILL; the walk's end casts it, `ZzzInterface.cpp:1496`).
4. Checks the wall and the cool time, sends, and plays the caster's action once.

It is hooked into `ExecuteSkill` (`SkillExecution.cpp:256` for auto attack, `:330` for dispatch).
`CSkillManager::GetSkillDistance` (`SkillManager.cpp`) now never returns less than the server range. Earth Prison's data
says 0, and with that the hero walked onto the target and never cast; this was found live and fixed.

**Effects** (`ShowMasterActiveSkill`, line 536).
- They are played from the server's echo (`WSclient.cpp:4171` for 0x19, `:5180` for 0x1E), for every caster.
- The local caster's action is played at cast time. The echo plays the action only for other casters, so there is no
  duplicate local animation.
- Only existing effect primitives are reused. **There is no visual parity with the original client**:
  - Blood Storm: red meteors, crater and shock waves.
  - Earth Prison: the Fury Strike ground blow, crater, earth waves, rocks and an earthquake.
  - Iron Defense: a spirit ring with a steel shock wave.
  - Cure: flare joints and twilight.
  - Party Healing: a heal ring and green waves.
  - Bless: Alice buff effects in gold.
  - Poison Arrow: an arrow plus a poison model and smoke.
  - Satyros: a summon ring.
  - Blind: a curse circle at the caster and an Alice effect on the target.
  - Blood Howling: red shock waves and fire.
- The S9 skill models (`blood_storm_sword`, `earth_prison_tower`, …) are not used.
- Cleanup: everything is spawned through `CreateEffect`, `CreateParticle` or `CreateJoint`, which have their own
  lifetimes. No state is kept between casts. There is no test for this. It was only seen in screenshots, where nothing
  stayed behind on the next cast.

**Party cards:** `IsPartyMemberSkill` (`PartyMemberSkill.cpp`) now covers Cure, Party Healing and Bless.
**Strengtheners:** `SKILL_REPLACEMENTS` (`SkillManager.cpp`) maps 346/497/524/429/433/434/463/567 to their bases.

### Targeting

| Shape | Skills | Packet | Target key |
|---|---|---|---|
| AreaAtTarget | Blood Storm, Earth Prison | AreaSkill at the aimed cell (selected target's cell, else clicked ground), extra target = selected | the server hits everything in diameter 3 around TargetX/Y |
| SelfBuff | Iron Defense, Blood Howling | TargetedSkill | always the caster (server: ImplicitPlayer / Self) |
| FriendlyOrSelf | Cure, Party Healing, Bless | TargetedSkill | the selected live player, else the caster |
| Summon | Summon Satyros | TargetedSkill | the caster |
| EnemyTarget | Poison Arrow, Blind | TargetedSkill | the selected attackable target; nothing is sent without one |

**What the server accepts** (traced, file:line from the server tree):
- **Cure** (`CureSkillPlugIn.cs:115-129`) and **Party Healing** (`PartyHealingSkillPlugIn.cs:203-222`) accept any
  player, the caster included.
  - There is no party or safe-zone check. The range is 6+2.
  - Party Healing then heals up to 3 members of the target's party within 3 tiles.
  - On a monster it returns silently, with nothing spent.
- **Bless** (default plug-in) accepts any player, including the caster, but not from a safe zone.
  - `AttackableExtensions.cs:616-640` also accepts a summoned monster.
- **Satyros:** any target within range 0+2, normally the caster. A second cast removes the summon (toggle).
  - Monster 597 in S9, falling back to 353 in Season 6.3 (`TargetedSkillDefaultPlugin.cs:33, 40-43`).

**Web comparison.**
- The web plan (`client/web/src/game/skillCast.ts:651-655`) marks Cure, Party Healing, Bless and Satyros
  `targetSelf: true`.
- This is **not a bug**. `combat.ts:194/320` sends to a selected player first when `isPartyMemberSkill` holds, and
  `PARTY_MEMBER_SKILLS` (`skillCast.ts:481-486`) contains Cure, Party Healing(_STR) and Bless(_STR). `targetSelf` is only
  the fallback.
- The desktop does the same: selected player, else self.
- The test "the key each rank 6-9 active skill is sent to" pins this, including that Iron Defense and Blood Howling go to
  self whatever is selected. `client/web` was not changed.

## The 18 numbers

Columns:
- **Server:** the enum is `server/src/Persistence/Initialization/Skills/SkillNumber.cs`; the definition (RE) is
  `server/src/Persistence/Initialization/VersionSeasonSix/SkillsInitializer.RankEightActives.cs`. It is added by
  `SkillsInitializer.cs:1184` (new DBs) and `Updates/RankSixToNineActiveSkillsUpdatePlugIn.cs:49` (existing DBs).
- **Client:** `_enum.h` line; the table row in `MasterActiveSkills.h`.
- **Before:** missing for all 18 (no enum, no cast, no effect).
- **Now:** IMPLEMENTED for all 18, and AUTOMATED TEST PASS for all 18 (mapping, class, shape, range, weapon, action,
  effect, target key, wire number).
- **Live:** LIVE VERIFIED per realm, or "not cast".

| # | Skill | Server enum / definition | Server shape, classes, effect | Client enum / row | Live S6.3 | Live S9 |
|---|---|---|---|---|---|---|
| 344 | Blood Storm | SkillNumber.cs:330 / RE:76-78 | AreaSkillAutomaticHits, range 3, area 3; BM, DM | _enum.h:396 / h:112 | LIVE VERIFIED (test400Dk: mana 420→323, 2 kills) | LIVE VERIFIED (test400Dk: mana 420→323, kill) |
| 346 | Blood Storm Str. | :332 / RE:81 | same | :397 / h:113 | LIVE VERIFIED (test400Mg: 3 kills) | LIVE VERIFIED (test400Mg: mana 659→641) |
| 495 | Earth Prison | :386 / RE:98-101 | AreaSkillAutomaticHits, range 3, area 3, Freeze 0x39 5 s; GrM, DM | :495 / h:114 | LIVE VERIFIED (test400Dw: mana 3260→3180, hit 1494) | LIVE VERIFIED (test400Dw: mana 3260→3181) |
| 497 | Earth Prison Str. | :388 / RE:104 | same | :496 / h:115 | not cast: test400Mg has energy 26 < 127, refused by the client as the server would (no request) | not cast (same) |
| 521 | Iron Defense | :395 / RE:119-124 | Buff, ImplicitPlayer/Self, effect 187 10 s; LE | :508 / h:116 | not cast (test400Dl holds only 524) | not cast |
| 524 | Iron Defense Str. | :398 / RE:127 | same | :509 / h:117 | LIVE VERIFIED (test400Dl: buff 187, mana 1038→996) | LIVE VERIFIED (buff 187, mana 1038→996) |
| 425 | Cure | :358 / RE:141 | Other, Explicit/Player, range 6; HE | :447 / h:118 | LIVE VERIFIED (self: mana 1029→976) | LIVE VERIFIED (self: mana 786→735) |
| 426 | Party Healing | :359 / RE:142-146 | Regeneration, Explicit/Player, range 6; HE | :448 / h:119 | not cast (the elf holds 429) | not cast |
| 429 | Party Healing Str. | :362 / RE:148 | same | / h:120 | LIVE VERIFIED (self: HP 150→241, mana 976→894) | LIVE VERIFIED (HP 79→120) |
| 430 | Bless | :363 / RE:165-174 | Buff, Explicit/Player, range 6, effect 142; HE | :451 / h:121 | not cast (the elf holds 433) | not cast |
| 433 | Bless Str. | :366 / RE:177 | same | / h:122 | LIVE VERIFIED (self: buff 142, max mana 1056→1166) | LIVE VERIFIED (buff 142, max mana 786→893) |
| 427 | Poison Arrow | :360 / RE:179 | DirectHit, range 6, Poisoned 0x37 10 s; HE | :449 / h:123 | not cast (the elf holds 434) | not cast |
| 434 | Poison Arrow Str. | :367 / RE:180 | same | / h:124 | LIVE VERIFIED (hit 1622, kill, mana 1056→1029) | LIVE VERIFIED (hit 1164) |
| 432 | Summon Satyros | :365 / RE:197 | SummonMonster; monster 353 (S6.3) / 597 (S9); HE | :452 / h:125 | LIVE VERIFIED ("Satyros of test400Elf" in view, mana 798→256) | not cast: the S9 DB's elf has energy below 280 (raised to 300 only in the S6 DB), refused by the client |
| 461 | Blind | :374 / RE:199-206 | DirectHit/curse, range 3, Blind 0x49 7 s; DiM | :474 / h:126 | not cast (testgm2Sum holds 463) | not cast |
| 463 | Blind Str. | :376 / RE:209 | same | / h:127 | LIVE VERIFIED (cast accepted; effect seen) | LIVE VERIFIED (mana 4564→4420, AG spent; also seen by a second client) |
| 565 | Blood Howling | :281 / RE:225-229 | Buff, ImplicitPlayer/Self, effect 188 60 s; FM | :528 / h:128 | not cast (testgm2Rf holds 567) | not cast |
| 567 | Blood Howling Str. | :283 / RE:232 | same | / h:129 | LIVE VERIFIED (buff 188, mana 3452→3326) | LIVE VERIFIED (buff 188, mana 3452→3326; also seen by a second client) |

**Base numbers not cast live.** 521, 426, 430, 427, 461 and 565 were not cast live because the QA characters hold the
strengtheners instead. They use the same table row behaviour as their strengtheners, which the test "a strengthener
behaves exactly as its active skill" pins.

**Remote observer (S9).** A second desktop client (testgmDk) next to the caster saw Blind (463) and Blood Howling (567):
`s9-observer-463-blind.jpg`, `s9-observer-567-blood-howling.jpg`. Remote observers of the other skills were not checked.

## Server P0 checks

### Earth Prison: freeze and movement

**Trace** (AUTOMATED TEST PASS on the branch; the freeze was not observed live):
1. **Cast.** `AreaSkillAttackHandlerPlugIn.cs:52` → `AreaSkillAttackAction.AttackAsync` (`AreaSkillAttackAction.cs:31`):
   - CanAttack at `:39`, mana/AG at `:44`, animation at `:54`, automatic hits at `:56-60` → `:155`.
2. **Freeze.**
   - `ApplySkillAsync` `:301-318` → `TryApplyElementalEffectsAsync` (`AttackableExtensions.cs:476-531`).
   - Earth resistance test `:503-509`.
   - Effect 0x39 Freeze, `Stats.IsFrozen` = 1 for 5 s (`:516-521` → `:1027-1100`).
   - A walking target is stopped and resynchronised (`:1086-1099`).
3. **Move rejected.**
   - Walk: `PlayerMovement.WalkToAsync` checks IsFrozen/IsStunned/IsAsleep, rejects and puts the client back.
   - Teleport skill: `WizardTeleportAction.cs:20-27/:43` blocks it.
   - Monsters: `BasicMonsterIntelligence.cs:185/279/320` stop moving.
   - **Gap found and fixed:** the instant move request (C1 0x15, `CharacterMoveBaseHandlerPlugIn.cs`) called
     `player.MoveAsync` with no check, so a frozen player could still move. See the patch below.
4. **Freeze removed.** `MagicEffect` timer → `DisposeAsync` → `MagicEffectsList.OnEffectTimeOutAsync` removes the
   power-up; IsFrozen returns to 0.
5. **Move OK.** Walk and instant move are accepted again.

**Note:** each hit with health damage shortens the freeze by 1 s (`Player.cs:850-853`, `AttackableNpcBase.cs:140-142`).
This is the same as Ice Arrow and was not changed.

**Patch (narrow):**
- `PlayerMovement.MoveByClientRequestAsync`, plus `Player.MoveByClientRequestAsync`.
- `CharacterMoveBaseHandlerPlugIn` uses it. A frozen, stunned or asleep player keeps its position and the client is put
  back, as for a rejected walk.
- Server-side `MoveAsync` (used by move-to-target skills) is unchanged. There is no rebalancing.

### Poison Arrow: poison, ticks, expiry

**Trace** (AUTOMATED TEST PASS):
1. **Hit.** TargetedSkill 427/434 → `PoisonArrowSkillPlugIn` (10 s cool time) → DirectHit `ApplySkillAsync` → hit.
2. **Poison applied.** `TryApplyElementalEffectsAsync` checks PoisonResistance, then creates a `PoisonMagicEffect`
   (`AttackableExtensions.cs:1052-1055`): effect 0x37, 10 s.
3. **Ticks.** A 3000 ms timer → `ApplyDamageTickAsync`. Damage = target's current HP × attacker's
   `PoisonDamageMultiplier` (0.03, `CharacterClassInitialization.cs:168`), via `ApplyPoisonDamageAsync`. About 3 ticks.
4. **Expiry.** After 10 s the effect is disposed, the damage timer stopped and IsPoisoned removed.
5. **No more damage.** A tick after expiry does 0.

**Change:** a refactor only. The tick body moved into `internal ApplyDamageTickAsync()`, so the test can drive ticks
without waiting. Behaviour is unchanged.

### Server tests added

`server/tests/HNMO.Tests/EarthPrisonAndPoisonArrowTest.cs` (7 tests):
- `EarthPrisonFreezesAPlayerUntilTheEffectEndsAsync(495/497)`
- `InstantMoveRequestOfAFrozenPlayerIsRejectedAsync` (a real 0x15 packet through the handler)
- `EarthPrisonHoldsAMonsterUntilTheEffectEndsAsync`
- `PoisonArrowPoisonsTicksAndStopsAsync(427/434)`
- `FullPoisonResistanceResistsPoisonArrowAsync`

They apply the effect through `TryApplyElementalEffectsAsync`, the same call the cast path makes. They do not send a
whole AreaSkill or TargetedSkill packet.

## Tests

The numbers are filled in for the final commit in the hand-off report (see the commit list there). Earlier runs on the
working tree:
- **CTest** `windows-x64` with BUILD_TESTING: 2667 tests, 2665 passed, 2 failed, 5 skipped.
  - The 2 failures are the known environment flakes `deferred_tcp_pipe` and "each Enhanced feature switch …".
  - Both passed on `--rerun-failed`.
  - The 11 new doctest cases in `client/tests/gamelogic/test_master_active_skills.cpp` all passed.
  - A 12th case, the GetSkillDistance floor, was added after the live Earth Prison finding.
- **Server** `HNMO.Tests` (full project): 4341 tests, 4322 passed, 1 failed, 18 skipped.
  - The failure was `FolderProcessTests.TheFolderRunningLongestKeepsItsSeatWhileProgramsBeatTogether`: a file-move
    UnauthorizedAccessException under the parallel load of a client build. It passed alone.
  - The 7 new tests passed (8/8 together with that rerun).
- **Web:** `client/web` and the shared Data JSON were not touched, so the web unit and e2e tests were not run.

## Platform matrix

| Platform | Season 6.3 | Season 9 |
|---|---|---|
| Windows x64 (this PC, VS2022 Release, in-game-tests preset) | LIVE VERIFIED (see table) | LIVE VERIFIED (see table) |
| macOS Intel (x64) | BLOCKED: no native Mac here | BLOCKED |
| macOS arm64 | BLOCKED: no native Mac here | BLOCKED |
| Linux x64 | not run | not run |

The new client code is platform-neutral C++ with no Windows API. Whether it compiles on the macOS and Linux presets was
not checked here.

## Not done / known gaps

- **Skill icons.** The hotbar shows the skill number instead of an icon for 463/524/567 (e.g. `s6-524-iron-defense-a.jpg`).
  The tooltip of the new skills was not checked.
- **Look.** The effects are approximations from existing effects. The S9 skill models were not used.
- **Earth Prison freeze.** The freeze itself (a monster or player that stops moving) was not observed live. It is
  covered by the server tests only.
- **Control socket walks.** The automation's walk into range is slow in the Dungeon: a 15 s `skill` deadline timed out
  on a long path round walls. The live casts were therefore made next to the target.
- **Summon label after relog (not caused by this branch).** After the elf logged out, the client labelled the still-shown
  Satyros "Satyros of <current hero>" for the next characters. This was not investigated.
