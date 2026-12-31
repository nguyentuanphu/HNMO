// How far a hero may be from an NPC to talk to it, and what happens when it can't get that close.
// Normal NPCs are walked up to (the server takes a talk from 3 cells). The Kanturu second-floor gateway
// machine stands in a fully blocked area, so the desktop client (ZzzInterface.cpp) talks to it from
// 550 units (5.5 cells); the server only opens its dialog within the same 5.5 cells, measured in a straight
// line (dx^2 + dy^2 <= 30.25). The web walks to a cell in that range (a real path) and stops with a message
// when there is none: it never sends a talk from farther away.

import { findPath, isWalkableCell, type Cell } from './pathfinding.js';

/** The gateway machine NPC (Kanturu second floor entry; MODEL_KANTURU2ND_ENTER_NPC). */
export const KANTURU_GATEWAY_NPC = 367;
/** Cells a normal NPC may be away for the server to accept the talk. */
export const TALK_DISTANCE = 3;
/** Cells (550 units / 100) the gateway machine may be away. */
export const GATEWAY_TALK_DISTANCE = 5.5;
/** The server's limit on dx^2 + dy^2 (KanturuGatewayPlugIn.TalkRangeSquared). */
export const GATEWAY_TALK_RANGE_SQUARED = GATEWAY_TALK_DISTANCE * GATEWAY_TALK_DISTANCE;

export type TalkDecision = 'talk' | 'walk' | 'unreachable';

/** Whether an offset in cells is inside the gateway machine's talk range (exactly 5.5 cells is in). */
export function gatewayInRange(dx: number, dy: number): boolean {
  return dx * dx + dy * dy <= GATEWAY_TALK_RANGE_SQUARED;
}

/**
 * @param npcType the NPC's type number
 * @param dx the NPC's cell minus the hero's cell, x
 * @param dy the same, y
 * @param canGetInRange whether a walkable cell in talk range can be reached (a normal NPC: a cell next to it)
 */
export function decideTalk(npcType: number | undefined, dx: number, dy: number, canGetInRange: boolean): TalkDecision {
  if (npcType === KANTURU_GATEWAY_NPC) {
    if (gatewayInRange(dx, dy)) return 'talk';
    return canGetInRange ? 'walk' : 'unreachable';
  }
  return Math.max(Math.abs(dx), Math.abs(dy)) <= TALK_DISTANCE ? 'talk' : 'walk';
}

/** The walkable cell within talk distance of a normal NPC that the hero reaches: for an NPC behind a counter or a wall. */
export function talkStandCell(flags: ArrayLike<number>, hero: Cell, npc: Cell): Cell | null {
  return standCell(flags, hero, npc, TALK_DISTANCE, () => true);
}

/**
 * The walkable cell within the gateway machine's range that the hero reaches by a real path (the hero's own
 * cell when it is in range already), the nearest one first; null when no such cell exists.
 */
export function gatewayStandCell(flags: ArrayLike<number>, hero: Cell, npc: Cell): Cell | null {
  return standCell(flags, hero, npc, Math.floor(GATEWAY_TALK_DISTANCE), gatewayInRange);
}

/** The nearest walkable cell in range of the NPC which the hero reaches by a real path, or null. */
function standCell(flags: ArrayLike<number>, hero: Cell, npc: Cell, reach: number, inRange: (dx: number, dy: number) => boolean): Cell | null {
  const candidates: (Cell & { distance: number })[] = [];
  for (let dy = -reach; dy <= reach; dy++) {
    for (let dx = -reach; dx <= reach; dx++) {
      const cell = { x: npc.x + dx, y: npc.y + dy };
      if (!inRange(dx, dy) || !isWalkableCell(flags, cell.x, cell.y)) continue;
      candidates.push({ ...cell, distance: Math.hypot(cell.x - hero.x, cell.y - hero.y) });
    }
  }
  candidates.sort((a, b) => a.distance - b.distance);
  for (const { x, y } of candidates) {
    if ((x === hero.x && y === hero.y) || findPath(flags, hero, { x, y }).length > 0) return { x, y };
  }
  return null;
}
