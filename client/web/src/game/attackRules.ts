// Whom the hero may attack and which character a click means, as the desktop client decides it
// (CheckAttack in ZzzInterface.cpp, SelectObjects in Selection.cpp). The server has the last word; these
// rules keep a click on a player from starting a fight the player did not ask for.

import type { BuffTracker } from './buffs.js';
import type { Character } from './characters.js';
import { DUEL_WATCH_BUFF } from './duel.js';
import { eventOfMap } from './events.js';
import { isPartyMemberSkill } from './skillCast.js';

/** The hero state from which on a player may be attacked by everybody (PVP_MURDERER2). */
export const MURDERER_STATE = 6;
/** The Gens battle field (WD_63PK_FIELD). */
const STRIFE_MAP = 63;
/** Illusion Temple 1-6 (WD_45CURSEDTEMPLE_LV1..6). */
const isIllusionTemple = (map: number | null): boolean => map !== null && map >= 45 && map <= 50;
/** GuildTypes.h: GUILD_RELATION. */
const Relation = { NONE: 0, UNION: 1, RIVAL: 2, UNION_MASTER: 4, RIVAL_UNION: 8 } as const;
/** eBuffState: the sides of the castle siege and the cloak. */
const SiegeBuff = { DEFENSE: 14, ATTACK_1: 15, ATTACK_2: 16, ATTACK_3: 17, CLOAKING: 18 } as const;
const SIEGE_SIDES: readonly number[] = [SiegeBuff.DEFENSE, SiegeBuff.ATTACK_1, SiegeBuff.ATTACK_2, SiegeBuff.ATTACK_3];

/** What the rules look at. */
export interface AttackSituation {
  heroId: number;
  map: number | null;
  /** Ctrl held (attack anybody) and Alt held. */
  ctrl: boolean;
  alt: boolean;
  buffs: Pick<BuffTracker, 'has'> | null;
  heroState: (id: number) => number;
  /** The Gens family of the hero (id null) or of a player. */
  gens: (id: number | null) => number;
  /** A player's guild (null without one) and its relation to the hero's. */
  guild: (id: number) => { guildId: number | null; relationship: number };
  heroGuildId: number | null;
  inParty: (name: string) => boolean;
  /** The guild war of the hero's guild: its enemies, and whether it is battle soccer. */
  guildWar: { isEnemy: (id: number) => boolean; soccer: boolean } | null;
  duel: { enabled: boolean; isEnemy: (character: Pick<Character, 'id' | 'name'>) => boolean } | null;
  siegeStarted: boolean;
}

function siegeSide(s: AttackSituation, id: number): 'attack' | 'defense' | null {
  if (s.buffs?.has(id, SiegeBuff.DEFENSE)) return 'defense';
  return SIEGE_SIDES.some((buff) => s.buffs?.has(id, buff)) ? 'attack' : null;
}

function mayAttackOnStrifeMap(s: AttackSituation, target: Character): boolean {
  const { guildId, relationship } = s.guild(target.id);
  const atWar = s.guildWar ? s.guildWar.isEnemy(target.id) : null;
  if (s.alt) return false;
  if (s.ctrl) return atWar ?? true;
  if (guildId !== null && guildId === s.heroGuildId) return !s.inParty(target.name) && (atWar ?? relationship === Relation.NONE);
  if (relationship === Relation.UNION || relationship === Relation.UNION_MASTER) return false;
  if (atWar !== null) return atWar;
  if (s.inParty(target.name)) return relationship === Relation.RIVAL || relationship === Relation.RIVAL_UNION;
  return true;
}

/** CheckAttack: whether an attack on this character is allowed now. */
export function mayAttack(s: AttackSituation, target: Character): boolean {
  if (target.dead || target.id === s.heroId) return false;
  if (target.kind === 'monster') {
    if (s.guildWar) return s.guildWar.soccer;
    return !s.buffs?.has(s.heroId, DUEL_WATCH_BUFF);
  }
  if (target.kind !== 'player') return false;
  if (eventOfMap(s.map) === 'chaosCastle') return true;
  if (s.map === STRIFE_MAP && s.gens(target.id) !== s.gens(null)) return mayAttackOnStrifeMap(s, target);
  if (s.siegeStarted) {
    const own = siegeSide(s, s.heroId);
    // Another attacking guild is no enemy here, a player of the other side (or of none) is.
    if (own !== null && siegeSide(s, target.id) !== own) return !s.buffs?.has(target.id, SiegeBuff.CLOAKING);
  }
  const { guildId, relationship } = s.guild(target.id);
  if (relationship === Relation.RIVAL || relationship === Relation.RIVAL_UNION) return true;
  const murderer = s.heroState(target.id) >= MURDERER_STATE;
  if (s.guildWar && murderer && guildId !== null && guildId === s.heroGuildId) return false;
  if (s.duel?.enabled) return s.duel.isEnemy(target);
  if (s.buffs?.has(s.heroId, DUEL_WATCH_BUFF)) return false;
  if (s.guildWar) return s.guildWar.isEnemy(target.id);
  if (murderer || s.ctrl) return true;
  return isIllusionTemple(s.map) && !s.inParty(target.name);
}

/** The kinds a click looks for, one after the other: players first for the skills cast at a friend. */
export function pickOrder(classIndex: number, skill: number | null): readonly ('monster' | 'player')[] {
  return skill !== null && isPartyMemberSkill(classIndex, skill) ? ['player', 'monster'] : ['monster', 'player'];
}
