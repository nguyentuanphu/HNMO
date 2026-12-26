// The warp list (/move and the move window M): Data/Local/Eng/MoveReq_eng.bmd as the desktop reads it
// (CMoveCommandData: a count, then 84-byte records xor'ed with the BUX code), and who may warp where
// (CMoveCommandWindow::SettingCanMoveMap).

import { fetchBytes } from '../bmd.js';
import type { Item } from './inventory.js';

export interface Warp { index: number; mapName: string; subName: string; level: number; maxLevel: number; zen: number; gate: number }

const BUX = [0xfc, 0xcf, 0xab];
const RECORD = 84; // index, main name[32], sub name[32], level, max level, zen, gate
let warps: Warp[] | null = null;

export async function loadWarps(): Promise<Warp[]> {
  if (warps) return warps;
  const bytes = await fetchBytes('/data/Local/Eng/MoveReq_eng.bmd');
  const count = new DataView(bytes.buffer, bytes.byteOffset).getInt32(0, true);
  const decoder = new TextDecoder();
  const text = (r: Uint8Array) => { const end = r.indexOf(0); return decoder.decode(r.subarray(0, end < 0 ? r.length : end)); };
  const list: Warp[] = [];
  for (let i = 0; i < count && 4 + (i + 1) * RECORD <= bytes.length; i++) {
    const r = new Uint8Array(RECORD);
    for (let j = 0; j < RECORD; j++) r[j] = bytes[4 + i * RECORD + j] ^ BUX[j % 3];
    const v = new DataView(r.buffer);
    list.push({
      index: v.getInt32(0, true), mapName: text(r.subarray(4, 36)), subName: text(r.subarray(36, 68)),
      level: v.getInt32(68, true), maxLevel: v.getInt32(72, true), zen: v.getInt32(76, true), gate: v.getInt32(80, true),
    });
  }
  warps = list;
  return list;
}

/**
 * The last row of the list that Classic (0.97d) has: the rows 1 to 23 are Arena, Lorencia, Noria, Devias, Dungeon,
 * Atlans, Lost Tower, Tarkan and Icarus. A Classic server refuses the maps of the later rows (ClassicRules.AllowedMaps).
 */
const LAST_CLASSIC_WARP_INDEX = 23;

/** The rows the realm offers: Classic only the maps it has, the others the whole list. */
export function offeredWarps(list: readonly Warp[], classic: boolean): Warp[] {
  return list.filter((warp) => !classic || (warp.index >= 1 && warp.index <= LAST_CLASSIC_WARP_INDEX));
}

export interface WarpCheck {
  classIndex: number; level: number; money: number; outlaw: boolean;
  wings: Item | undefined; helper: Item | undefined; rings: (Item | undefined)[];
}

// The level a warp or a gate asks for (the server's GetEffectiveMoveLevelRequirement): Magic Gladiators, Dark Lords and
// Rage Fighters need 34 % less, but not for the level 400 maps.
export function warpLevel(warp: { level: number }, classIndex: number): number {
  return [3, 4, 6].includes(classIndex) && warp.level !== 400 ? Math.floor((warp.level * 66) / 100) : warp.level;
}

/** The index of the gens battle zone in the warp list (Vulcanus; CMoveCommandWindow::SetStrifeMap). */
export const BATTLE_ZONE_WARP_INDEX = 42;

/**
 * The zen the server takes for a warp (WarpAction.GetCosts): an outlaw from PK level 2 up pays 50 times the costs, into
 * the gens battle zone twice (owner, 26 Nov and 4 Dec 2026); everyone else the costs.
 */
export function warpCost(warp: Warp, outlaw: boolean): number {
  if (!outlaw) return warp.zen;
  return warp.zen * (warp.index === BATTLE_ZONE_WARP_INDEX ? 2 : 50);
}

export function canWarp(warp: Warp, check: WarpCheck): boolean {
  if (check.level < warpLevel(warp, check.classIndex) || check.money < warpCost(warp, check.outlaw) || check.outlaw) return false;
  const helper = check.helper;
  if (warp.mapName === 'Icarus') {
    // Wings, a Dinorant, a Dark Horse or a Fenrir (not a Uniria) — HasFlightEquipment; an item at 0 durability gives
    // nothing, so it doesn't fly. The transformation rings that forbid Icarus come with the rings.
    const flying = (check.wings?.durability ?? 0) > 0
      || (helper?.group === 13 && [3, 4, 37].includes(helper.number) && helper.durability > 0);
    return flying && !(helper?.group === 13 && helper.number === 2);
  }
  if (warp.mapName.startsWith('Atlans')) return !(helper?.group === 13 && (helper.number === 2 || helper.number === 3));
  return true;
}
