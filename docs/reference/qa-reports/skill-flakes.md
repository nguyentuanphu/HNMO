# Skill-effect flakes (shard 9): Dragon Slasher groundWind, Lightning Shock lightningMega

Tree: D:\WorkSpace\HNMO-c508 @ e59e5f6bf (tracked files untouched). Probes: client/web/tests-local/skill-flakes-dragon.spec.ts, skill-flakes-lshock.spec.ts. Logs: D:\WorkSpace\qa-i135\probe-*.log, CI logs in D:\WorkSpace\qa-i135\logs\. Fix: D:\WorkSpace\qa-i135\skill-flakes.diff (test-only, `git apply --check` passes).

## 1. skill-effects.spec.ts dragon-slasher: no joint:groundWind (proven)

- Wind is made once, in `dragonKickDummy.move` (src/render/effects/rageEffects.ts:547-557), on the first effect tick that sees the hero's key past 4 (`frame > 4 && before < 5`). This is not random. The dummy dies first if `owner.currentAction() !== DRAGONKICK` (rageEffects.ts:545).
- The kick plays at about 15 keys/s (0.4 + rage). A frame can be up to 0.5 s long (MAX_FRAME_SECONDS, main.ts:353). On a slow machine, one frame can take the oneShot from key ≤4 past its last key (9). `Character.update` ends it in that same frame (characters.ts:659-661), before `effects.update` runs. The dummy then sees the stance action (123) and dies without making wind.
- The per-tick log of a miss: `[14,252,2.1,dummy] -> [15,123,5,no dummy]`, and the same pattern with keys 3.6 and 3.3.
- `particle:lightningMega` still passes in a miss because test400's own +15 weapons make one every tick (nextGrade.ts:44, from keepSparkles in main.ts:2190). In the misses, every lightningMega came from nextGrade.js; the dummy made none. So that assertion doesn't check the dummy.
- Local runs, current case: 3/15 misses. With `actionSpeed: 5, shotAt: 1400`: 0/15. This follows the same pattern as chain-drive and dragon-roar, and the assertions are unchanged.
- Client note (not fixed): players on hitchy frames also lose the wind. A client fix would make the wind when the action ends before key 5 has been seen.

## 2. skill-effects-cast.spec.ts:142 lightning-shock: no particle:lightningMega (proven)

- The cast always makes lightningMega. The burst alone makes 17 per tick × 12 ticks = 204 or more (summonerEffects.ts:539-549, 591). In the failing CI line, the cast is otherwise complete (shiny2 22, magic 5, stone 12), so the megas were made.
- The spec then subtracts the ambient count: `made - ambient × (wall-time ratio) × 1.5`. testgm2's Summoner carries +15 weapons, so ambient is 2 lightningMega per tick. Effect ticks per wall second vary a lot (6 to 40 ticks in a 1.5 to 5 s window, because of MAX_TICKS_PER_UPDATE=10 and slow frames). The scaled subtraction erases the cast's megas.
- Local runs: 5/12 misses (net from -631 to -92). With the standing tasks' objects left out of the count, the net is 253 to 792 and there are 0/12 misses.
