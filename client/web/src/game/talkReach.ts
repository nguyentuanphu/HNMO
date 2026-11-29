// How far a hero may be from an NPC to talk to it, and what happens when no cell next to it can be reached.
// Mirrors the desktop client's click on an NPC (ZzzInterface.cpp): most NPCs are walked up to; the Kanturu
// second-floor gateway machine stands in a fully blocked area, so the desktop talks to it from 550 units
// (5.5 cells) away and, when no path exists, talks anyway.

/** The gateway machine NPC (Kanturu second floor entry; MODEL_KANTURU2ND_ENTER_NPC). */
export const KANTURU_GATEWAY_NPC = 367;
/** Cells a normal NPC may be away for the server to accept the talk. */
export const TALK_DISTANCE = 3;
/** Cells (550 units / 100) the gateway machine may be away. */
export const GATEWAY_TALK_DISTANCE = 5.5;

export type TalkDecision = 'talk' | 'walk' | 'talk-anyway';

/**
 * @param npcType the NPC's type number
 * @param distance the hero's distance to it in cells (straight line for the gateway, the larger axis otherwise)
 * @param canWalkNextTo whether a walkable cell next to the NPC exists (and so a walk can start)
 */
export function decideTalk(npcType: number | undefined, distance: number, canWalkNextTo: boolean): TalkDecision {
  if (npcType === KANTURU_GATEWAY_NPC) {
    if (distance <= GATEWAY_TALK_DISTANCE) return 'talk';
    return canWalkNextTo ? 'walk' : 'talk-anyway';
  }
  if (distance <= TALK_DISTANCE) return 'talk';
  return 'walk';
}
