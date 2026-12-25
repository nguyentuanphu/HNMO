# Season 9 Pentagram and Errtel: evidence and plan (27 Nov 2026, Sydney)

Owner's decision (27 Nov, popup): build Muun and Pentagram/Errtel in full. This file covers Pentagram/Errtel only.

## What HNMO had before this branch

| Part | Where | State |
|---|---|---|
| Item definitions: 15 pentagrams (12/200–214), 5 errtels (12/221, 231, 241, 251, 261) | `server/src/Persistence/Initialization/Updates/SeasonNine/SeasonNineOnlyItemsCatalog.cs:137-155` | item definition only (slot -1, no equip slot) |
| Pentagram grade per item, errtel options (60 rows: rank, option, values at level 0/5/10), extraction rates (55 rows) | `server/src/GameLogic/PlugIns/SeasonNineSystems/SeasonNineSystemsCatalog.cs:193-290` | data only |
| Element advantage (fire > darkness > wind > earth > water > fire), extraction rate | `SeasonNineSystemsEngine.cs:175-225` | calculation engine only, not called by combat |
| Settings: `PentagramEnabled`, `PentagramElementalDamageMultiplier`, `PentagramElementalAdvantageBonusPct`, `PentagramErrtelMixBonusPct`, `PentagramErrtelExtractBonusPct` | `SeasonNineSystemsConfiguration.cs:37-50` | no effect in play |
| `/pentagram` | `PentagramChatCommandPlugIn.cs` | shows the settings only |
| Desktop client | `client/src/source/Core/Globals/_enum.h:4162-4173` | buff effect ids for pentagram jewels only; no slot, window or packet |
| Web client | `client/web/public/data/lang/*.json` | texts only |
| Monster elements | none in HNMO's data | — |

The old socket seed system (`SocketCount`, seed spheres) is separate and untouched.

## What this branch adds (vertical slice)

- **Storage.** `Item.PentagramElement` (0 none, 1 fire, 2 water, 3 earth, 4 wind, 5 darkness) and `Item.PentagramErrtels` (text) on the item, with migration `20261126173519_AddPentagramToItem` and regenerated compiled models; `AssignValues` copies both. An errtel keeps its options (`index:level` per rank); a pentagram keeps its five slots (`number=element=options`, separated by `|`). No new configuration data, so no initializer or update plug-in is needed.
- **Slot.** `InventoryConstants.PentagramSlot` = 236 (after the personal store in the inventory's item storage), so no bag slot number changes. `PentagramActions.EquipAsync` and `UnequipAsync`. Unequipping needs room in the bag.
- **Errtels.** `PentagramActions.AttachErrtelAsync` and `RemoveErrtelAsync`:
  - an errtel must match the pentagram's element;
  - a pentagram has grade + 2 usable slots;
  - taking an errtel out needs room in the bag, else nothing changes;
  - each action is saved at once; a failed save puts everything back.
- **Damage.** `Pentagram.ElementalDamage`, added at the end of `AttackableExtensions.CalculateDamageAsync`:
  - attack = errtel "Elemental Dmg" (option 0), plus the "in PvP" options 20 and 120 in PvP;
  - defense = "Elemental Defense" (50), plus 70 and 170 in PvP;
  - the result (attack − defense) is multiplied by:
    - the advantage (`CalculateElementalMultiplier` with the admin settings);
    - "+% attack against an element" (10–14, 110–114);
    - "+% defense against an element" (60–64, 160–164);
    - in PvP: "+% damage" (140), "−% damage" (90) and "absorb" (190).
  - Option values come from HNMO's own data: at levels 0/5/10, linear in between.
- **Set options.** `PentagramSetOptions`: up to two for each kind of pentagram, from `PentagramOption_eng.bmd` (268 bytes per option; up to three conditions of errtel kind counted from 0, rank and level, 255 = unused). 1: attack +10 %, 2: defense +10 %, 3: 10 % chance of a critical elemental hit, 4: 5 % of the character's PvP defense counts as elemental defense, 5: 1 % of the hit counts as elemental attack, 6: 5 % less from the stronger element, 7: 5 % less from every element. The file has no value for the critical damage: `PentagramCriticalBonusPct` (default 20) is HNMO's own.
- **Season gate.** Everything only when `SeasonNineSystemsPlugIn.IsActive()` (Season 9 realm) and `PentagramEnabled`.

## Where each value comes from (rule 9, owner 27 Nov: "Rà lại, làm theo desktop")

| Value | Source | Where it lives now |
|---|---|---|
| Pentagram items 12/200–214: names, size 3x3, `"slot": "pentagram"`, defense, level/energy requirements, classes | **desktop data**: `client/src/bin/Data/Items/Group12_Wing.json:4064` and following (one entry per pentagram) | item definitions (`SeasonNineOnlyItemsCatalog.cs:137-151`) |
| Errtel items 12/221–261 (names, size 2x2) | **desktop data** (same file) | item definitions (`SeasonNineOnlyItemsCatalog.cs:152-156`) |
| Pentagram grades (usable slots = grade + 2) | built-in table from #403 (`SeasonNineSystemsCatalog.cs:193-210`), not in the desktop data | **admin**: `PentagramGrades` (empty = built-in); **waiting for the S9 pack** |
| Errtel options: rank, weight, values at levels 0/5/10, texts (60 rows) | built-in table from #403 (`SeasonNineSystemsCatalog.cs:213-277`), not in the desktop data | **admin**: `ErrtelOptions` (empty = built-in); **waiting for the S9 pack** |
| Errtel extraction rates (55 rows) | built-in table from #403 (`SeasonNineSystemsCatalog.cs:278+`) | **admin**: `ErrtelExtractionRates` (empty = built-in); **waiting for the S9 pack** |
| Element advantage cycle and +15 % / −7.5 % | #403 engine (`SeasonNineSystemsEngine.cs:175-213`) | **admin**: `PentagramElementalAdvantageBonusPct`, `PentagramElementalDamageMultiplier` |
| Monster elements | not in HNMO's data | **admin**: `MonsterElements` (default: none); **waiting for the S9 pack** |
| Pentagram / errtel drops | not in HNMO's data | **admin**: `PentagramDropChance`, `ErrtelDropChance` (default 0 = off), `PentagramDropMinimumMonsterLevel`; **waiting for the S9 pack** |
| Mix costs and rates | `SeasonNineSystemsCatalog.PentagramMixes`, `PentagramMixes.cs` | **admin**: the 18 mixes (100,000 Zen each), level-up (one frame and one Bless), rank-up (Spirit Powder, Bless and Soul, 1 to 4 of each; 100,000 to 200,000 Zen at 50 %), extraction 100,000 Zen. `PentagramMaterialsEnabled` off: a level-up needs just Zen, a rank-up Zen and a second errtel |
| Mix NPC | Adniel (582) | the 18 mixes always need the NPC next to the player: `PentagramMixNpcNumber`, or Adniel while it is 0. Level-up, rank-up and extraction: that NPC, or any safe zone while it is 0 |
| Desktop UI | the desktop client has no pentagram window or slot handling (`client/src/source`: no use of the `pentagram` slot; `_enum.h:4162-4173` only buff effect ids) | the web follows its own HNMO panel pattern (`ui/pentagramWindow.ts`, as `ui/jewelBankWindow.ts`) |

The local Claude reads the pack's values and posts them on #428. They then go into the admin settings: no code change is needed, because every table above is a setting.

## Network and web (this branch, second step)

- **Packets** (XML + generated code):
  - `HnmoPentagramCommand` (C1 F5 5B): request, wear, take off, put in, take out, level up, rank up, mix.
  - `HnmoPentagramState` (C2 F5 5C): JSON state with the worn pentagram, the bag's pentagrams and errtels, the costs and the last result.
  - `HnmoElementalHit` (C1 F5 5D): target id, elemental damage, element.
  - The state is sent on entering the world (S9 realms) and after each action.
  - Terms before confirming (`details: 1` in the state): each bag errtel has `levelUp` and `rankUp` (`zen`, `successRate` out of 10,000, `terms`, plus `toLevel` / `toRank`, `partnerSlot`, `partnerOptions`), and the worn pentagram has `extract` (one entry per filled slot). The numbers come from `PentagramData.LevelUpTerms / RankUpTerms / ExtractTerms`, the same code the actions use. F5 5B carries the `terms` token the window showed (11 bytes); the server refuses a mix or extraction whose terms or items changed (`TermsChanged`) and takes nothing. An older server sends no `details`: the window says "no details yet" and hides Level up, Rank up and Take out.
  - With the materials in use the state has `details: 2`: `levelUp` and `rankUp` name their `materials` (`need`, `have`) and no second errtel, and `mixes` lists the mixes with their materials and the share of each result. A page which only knows `details: 1` hides the actions. `open` is set after a click at the mix NPC, which also makes a bunch of each 5 equal fragments.
- **Web:**
  - `ui/pentagramWindow.ts` (Ctrl+P): the game's own window (`Interface/GFx/Pentagram.ozg`), built from its pictures (`ui/seasonNinePictures.ts` decodes them): the disc with the worn pentagram and its five places, the rank lights, and two tabs (what it does; the elements by strength). A click puts an item in or takes it out, also with one on the cursor.
  - `ui/pentagramMixWindow.ts`: mixes, level up and rank up in the game's mixing window (`mix_inventory.rml`) next to the bag, opened by the window's button or by Adniel. The items stay in the bag; the server takes them from there.
  - `game/pentagram.ts`: element and errtel lines on item tooltips.
  - Elemental damage shows above the target in the element's colour.
  - EN and VI texts.
  - Not done: a pentagram slot drawn in the inventory window itself. The window is the desktop's RML layout, which has no such slot; the worn pentagram shows in the pentagram window.

## Still missing (next steps)

1. **Network.** Packets (XML in `server/src/Network/Packets`): the worn pentagram and its errtels, equip/unequip, attach/remove; the item serialization of element and errtels to the client; then regenerate the web packets.
2. **Web UI.** Pentagram slot in the character window, errtel window, element shown on items, elemental damage colour in the damage numbers.
3. **Desktop UI.** It has no pentagram window today: needs a new window (Windows build, not compiled here).
4. **Errtel sources and mixes.**
   - Where errtels and pentagrams come from: drops, an element given on drop.
   - The errtel level-up and rank mixes at the NPC (with `PentagramErrtelMixBonusPct`, all or nothing in one save).
   - Extraction from a pentagram with the existing rates and `PentagramErrtelExtractBonusPct`.
   - The data for the mix costs is not in HNMO yet: it needs the owner's numbers or the S9 client data.
5. **Monster elements.** HNMO's data has none, so against monsters only the attack counts. Needs a monster element list.
6. **Other options.** Success/critical/excellent rates (100, 150, 200, 230, 240, 40, 41) and the stat and max HP/MP/AG/SP options of errtel 261 (210–223) aren't applied yet. Neither are the raid-only options (21, 71, 121, 171, 191).
