// The character's skills as the desktop client keeps them: the skill data (Data/Local/Eng/
// skill_eng.bmd, SkillAttribute), the learned skills by list index from the server (ReceiveMagicList:
// SkillListUpdate, SkillAdded, SkillRemoved), the skill hotkeys 1-9 and 0 (the key configuration's
// first 20 bytes, CSkillList) and the current skill (Hero->CurrentSkill), and the skill icons
// (UI::Skills::Icon::ResolveSkillIcon, the sprites of skill_icons.rcss).

import { fetchBytes } from '../bmd.js';
import { currentSeason, onSeasonChange } from '../dataRoot.js';
import { isNewSkill, loadNewSkills, NEW_SKILL_LOOKS } from './newSkills.js';
import { registerHueShiftedSprite } from '../ui/rml.js';
import type { Connection } from '../net/connection.js';

const RECORD = 108; // SKILL_ATTRIBUTE_FILE: 50 byte name, fields with MSVC alignment
const MAX_SKILLS = 650;
const BUX = [0xfc, 0xcf, 0xab];

/** A skill's data (SKILL_ATTRIBUTE). */
export interface SkillData {
  name: string;
  level: number; damage: number; mana: number; ability: number; distance: number; delay: number;
  energy: number; leadership: number; masteryType: number; useType: number; brand: number; killCount: number;
  classes: number[]; icon: number; strength: number; dexterity: number;
  /** The master skill's rank in its tree column (SkillRank). */
  rank: number;
}

let skillData: SkillData[] | null = null;
const skillDataListeners = new Set<() => void>();

/** Registers a callback run whenever skill data finishes loading. */
export function onSkillDataLoad(listener: () => void): () => void {
  skillDataListeners.add(listener);
  return () => { skillDataListeners.delete(listener); };
}

onSeasonChange(() => {
  skillData = null;
});

interface SeasonNineSkillEntry {
  number: number; name: string; level: number; mana: number; ability: number; distance: number; delayMs: number; classes: number[];
}

export async function loadSkillData(): Promise<SkillData[]> {
  if (skillData) return skillData;
  const season = currentSeason();
  let bytes: Uint8Array;
  if (season === 'classic' || season === 'arena') {
    const response = await fetch('/data/Local/Eng/skill_eng.bmd');
    if (!response.ok) throw new Error(`Failed to load /data/Local/Eng/skill_eng.bmd: ${response.status}`);
    bytes = new Uint8Array(await response.arrayBuffer());
  } else {
    bytes = await fetchBytes('/data/Local/Eng/skill_eng.bmd');
  }
  const decoder = new TextDecoder();
  const list: SkillData[] = [];
  for (let i = 0; i < MAX_SKILLS && (i + 1) * RECORD <= bytes.length; i++) {
    const r = new Uint8Array(RECORD);
    for (let j = 0; j < RECORD; j++) r[j] = bytes[i * RECORD + j] ^ BUX[j % 3];
    const v = new DataView(r.buffer);
    const end = r.indexOf(0);
    list.push({
      name: decoder.decode(r.subarray(0, end >= 0 && end < 50 ? end : 50)),
      level: v.getUint16(50, true), damage: v.getUint16(52, true), mana: v.getUint16(54, true), ability: v.getUint16(56, true),
      distance: v.getUint32(60, true), delay: v.getInt32(64, true), energy: v.getInt32(68, true), leadership: v.getUint16(72, true),
      masteryType: r[74], useType: r[75], brand: v.getUint32(76, true), killCount: r[80], classes: [...r.subarray(84, 91)], rank: r[91], icon: v.getUint16(92, true),
      strength: v.getInt32(96, true), dexterity: v.getInt32(100, true),
    });
  }
  // The data file says 3 for Cometfall and its two strengthened forms, the server lets them reach 6.
  for (const number of [13, 382, 484]) if (list[number]) list[number].distance = 6;
  // HNMO's own skills (700-727) from their list.
  for (const [number, data] of await loadNewSkills().catch(() => new Map<number, SkillData>())) list[number] = data;
  // Season 9-only skills (618-621) when running against a Season 9 world.
  if (currentSeason() === 's9') {
    const s9List = await fetch('/data/Season9/s9-skills.json')
      .then((r) => (r.ok ? r.json() as Promise<SeasonNineSkillEntry[]> : []))
      .catch(() => [] as SeasonNineSkillEntry[]);
    for (const s of s9List) {
      list[s.number] = {
        name: s.name, level: s.level, damage: 0, mana: s.mana, ability: s.ability, distance: s.distance, delay: s.delayMs,
        energy: 0, leadership: 0, masteryType: 0, useType: 0, brand: 0, killCount: 0, classes: s.classes, icon: 0, strength: 0, dexterity: 0, rank: 0,
      };
    }
  }
  skillData = list;
  for (const listener of skillDataListeners) listener();
  return list;
}

export function skillInfo(skill: number): SkillData | null {
  return skillData?.[skill] ?? null;
}

// Skill numbers the HUD treats specially (_enum.h).
export const SkillNumber = {
  TELEPORT: 6, TELEPORT_ALLY: 15, SPIRAL_SLASH: 57, STUN: 67, REMOVAL_BUFF: 72, PLASMA_STORM_FENRIR: 76,
  PET_COMMAND_DEFAULT: 120, PET_COMMAND_END: 124,
  ALICE_DRAINLIFE: 214, ALICE_THORNS: 217, ALICE_BERSERKER: 218, ALICE_SLEEP: 219, ALICE_BLIND: 220,
  ALICE_WEAKNESS: 221, ALICE_ENERVATION: 222, SUMMON_EXPLOSION: 223, SUMMON_REQUIEM: 224, SUMMON_POLLUTION: 225,
  LIGHTNING_SHOCK: 230, STRIKE_OF_DESTRUCTION: 232, EXPANSION_OF_WIZARDRY: 233, RECOVER: 234, MULTI_SHOT: 235,
  FLAME_STRIKE: 236, GIGANTIC_STORM: 237, CHAOTIC_DISEIER: 238, KILLING_BLOW: 260, MASTER_BEGIN: 300,
} as const;
export const SkillUseType = { NONE: 0, MASTER: 1, BRAND: 2, MASTERLEVEL: 3, MASTERACTIVE: 4 } as const;

const isHiddenFromList = (skill: number) => skill >= SkillNumber.STUN && skill <= SkillNumber.REMOVAL_BUFF;

// ResolveSkillIcon + IconSpriteName: the sprite of skill_icons.rcss for a skill, '' for none.
// Master skills come from the master tree's atlas (master_skill_icons.rcss), by their data's icon.
export function skillIconSprite(skill: number, usable: boolean): string {
  if (skill === 0) return '';
  const S = SkillNumber;
  const data = skillInfo(skill);
  const cell = (atlas: string, column: number, row: number) => `skill-icon-${atlas}-${usable ? 'lit' : 'grey'}-${column}-${row}`;
  if (isNewSkill(skill)) {
    // A game icon in another colour (registered as its own sprite for the decorators).
    const look = NEW_SKILL_LOOKS[skill];
    const base = look ? skillIconSprite(look.icon.from, usable) : '';
    if (!base || !look) return '';
    const name = `skill-icon-hnmo-${skill}-${usable ? 'lit' : 'grey'}`;
    registerHueShiftedSprite(name, base, look.icon.hue);
    return name;
  }
  if (skill >= S.MASTER_BEGIN) return data ? masterIconSprite(data.icon, usable) : '';
  if (skill >= S.PET_COMMAND_DEFAULT && skill <= S.PET_COMMAND_END) {
    const command = skill - S.PET_COMMAND_DEFAULT;
    return cell('command', command % 8, Math.floor(command / 8));
  }
  if (skill === S.PLASMA_STORM_FENRIR) return cell('command', 4, 0);
  if (skill >= S.ALICE_DRAINLIFE && skill <= S.ALICE_THORNS) return cell('skill2', (skill - S.ALICE_DRAINLIFE) % 8, 3);
  if (skill >= S.ALICE_SLEEP && skill <= S.ALICE_BLIND) return cell('skill2', (skill - S.ALICE_SLEEP + 4) % 8, 3);
  if (skill === S.ALICE_BERSERKER) return cell('skill2', 10, 3);
  if (skill >= S.ALICE_WEAKNESS && skill <= S.ALICE_ENERVATION) return cell('skill2', skill - S.ALICE_WEAKNESS + 8, 3);
  if (skill >= S.SUMMON_EXPLOSION && skill <= S.SUMMON_REQUIEM) return cell('skill2', (skill - S.SUMMON_EXPLOSION + 6) % 8, 3);
  if (skill === S.SUMMON_POLLUTION) return cell('skill2', 11, 3);
  if (skill === S.STRIKE_OF_DESTRUCTION) return cell('skill2', 7, 2);
  if (skill === S.CHAOTIC_DISEIER) return cell('skill2', 3, 8);
  if (skill === S.RECOVER) return cell('skill2', 9, 2);
  if (skill === S.MULTI_SHOT) return cell('skill2', 0, 8);
  if (skill === S.FLAME_STRIKE) return cell('skill2', 1, 8);
  if (skill === S.GIGANTIC_STORM) return cell('skill2', 2, 8);
  if (skill === S.LIGHTNING_SHOCK) return cell('skill2', 2, 3);
  if (skill === S.EXPANSION_OF_WIZARDRY) return cell('skill2', 8, 2);
  if (data?.useType === SkillUseType.MASTERACTIVE) return cell('skill2', data.icon % 12, Math.floor(data.icon / 12) + 4);
  if (skill >= S.KILLING_BLOW) return cell('skill3', (skill - S.KILLING_BLOW) % 12, Math.floor((skill - S.KILLING_BLOW) / 12));
  if (skill >= S.SPIRAL_SLASH) return cell('skill2', (skill - S.SPIRAL_SLASH) % 8, Math.floor((skill - S.SPIRAL_SLASH) / 8));
  return cell('skill1', (skill - 1) % 8, Math.floor((skill - 1) / 8));
}

/** The master tree atlas's sprite of an icon cell (UI::Skills::MasterTree::IconSpriteName). */
export function masterIconSprite(icon: number, usable: boolean): string {
  return `master-icon-${usable ? 'lit' : 'grey'}-${icon}`;
}

// SKILL_REPLACEMENTS: a strengthened (master) skill and the skill it takes the place of.
export const SKILL_REPLACEMENTS: ReadonlyMap<number, number> = new Map([
  [384, 1], [379, 3], [480, 3], [378, 5], [483, 5], [389, 7], [489, 7], [385, 9], [487, 9], [388, 10], [382, 13], [484, 13],
  [381, 14], [486, 14], [403, 16], [404, 403], [328, 19], [329, 20], [326, 22], [479, 22], [327, 23], [414, 24], [418, 414],
  [413, 26], [417, 27], [423, 417], [420, 28], [422, 420], [387, 38], [330, 41], [481, 41], [332, 330], [331, 42], [333, 331],
  [336, 43], [356, 48], [360, 356], [424, 51], [416, 52], [490, 55], [482, 56], [509, 66], [508, 61], [514, 508], [512, 62],
  [516, 512], [511, 64], [515, 511], [517, 515], [441, 77], [518, 78], [458, 214], [455, 215], [469, 218], [454, 219], [456, 230],
  [337, 232], [383, 380], [380, 233], [551, 260], [554, 551], [552, 261], [555, 552], [558, 262], [559, 263], [560, 264],
  [573, 267], [569, 268], [572, 569],
  // The rank 6-9 nodes (the suites' Brand): proficiencies, masteries and strengtheners of the new active skills.
  [339, 336], [342, 339], [340, 337], [343, 340], [363, 360], [390, 2], [391, 39], [393, 391], [394, 390], [406, 404], [411, 235], [431, 411],
  [459, 221], [460, 222], [462, 458], [470, 469], [472, 470], [491, 489], [492, 236], [494, 492], [493, 490], [496, 237], [519, 65], [520, 518],
  [522, 517], [523, 238], [561, 560], [562, 558], [563, 559], [564, 265], [566, 564], [346, 344], [497, 495], [429, 426], [433, 430], [434, 427], [463, 461], [524, 521], [567, 565],
]);

/**
 * The rank 6-9 active skills of the master tree without Season 9 effects of their own (render/effects/
 * masterSkillEffects.ts has the others): Summon Satyros shows the elf's summon, Blind (the Dimension Master's) the
 * Summoner's Blind.
 */
export const MASTER_ACTIVE_LOOKS: ReadonlyMap<number, number> = new Map([
  [432, 36], [461, 220],
]);

/** The skill whose effects a cast shows: the base skill, or the look of a rank 6-9 active skill. */
export function skillEffectOf(skill: number): number {
  const base = masterSkillToBaseSkill(skill);
  return MASTER_ACTIVE_LOOKS.get(base) ?? base;
}

/** CSkillManager::MasterSkillToBaseSkillIndex: the first skill a strengthened skill grew from. */
export function masterSkillToBaseSkill(skill: number): number {
  let base = skill;
  for (let replaced = SKILL_REPLACEMENTS.get(base); replaced !== undefined; replaced = SKILL_REPLACEMENTS.get(base)) base = replaced;
  return base;
}

/** The character's stats the skill requirements are checked against. */
export interface SkillStats {
  level: number; strength: number; agility: number; energy: number; leadership: number;
}

/** What a skill asks of the character. */
export interface SkillRequirement {
  level: number; strength: number; agility: number; energy: number; leadership: number;
}

/**
 * The requirements as the server checks them (C2 F5 7A). The game's own skill file also asks for a level which the
 * server doesn't know, and doesn't follow what a host changes; it counts as long as no server told more.
 */
const serverRequirements = new Map<number, SkillRequirement>();

/** Another character enters the world, maybe on a server which sends none. */
export function forgetServerSkillRequirements(): void {
  serverRequirements.clear();
}

/** Seven Castle Siege skills gated outside a running siege unless the host enables F5 87 (N84). */
export const CASTLE_SIEGE_ONLY_SKILLS: ReadonlySet<number> = new Set([44, 45, 46, 57, 73, 74, 269]);

/** Server -> Client subcode under group 0xF5 carrying one byte (0 = OFF, 1 = ON). */
export const CASTLE_SIEGE_SKILL_SUBCODE = 0x87;

let siegeSkillsAnywhere = false;

/** True when the current server has enabled Castle Siege skills on ordinary maps via F5 87 (OFF by default). */
export function isSiegeSkillAnywhereAllowed(): boolean {
  return siegeSkillsAnywhere;
}

/** Updates the host switch from F5 87. */
export function setSiegeSkillAnywhereAllowed(allowed: boolean): void {
  siegeSkillsAnywhere = Boolean(allowed);
}

/** Resets the host switch back to OFF when leaving a server or starting a new session. */
export function resetSiegeSkillAnywhere(): void {
  siegeSkillsAnywhere = false;
}

/** Parses C1 [len>=5] 0xF5 0x87 <0|1>. Returns null when the packet is not F5 87. */
export function parseSiegeSkillAnywherePacket(bytes: Uint8Array): boolean | null {
  if (bytes.length < 5 || bytes[0] !== 0xc1 || bytes[2] !== 0xf5 || bytes[3] !== CASTLE_SIEGE_SKILL_SUBCODE) return null;
  return bytes[4] !== 0;
}

/** Single rule for whether a skill may be used right now with respect to the Castle Siege gate. */
export function isCastleSiegeSkillAllowed(
  skill: number,
  siegeBattleStarted: boolean,
  allowedAnywhere: boolean = siegeSkillsAnywhere,
): boolean {
  if (!CASTLE_SIEGE_ONLY_SKILLS.has(skill)) return true;
  return siegeBattleStarted || allowedAnywhere;
}

/** Reads the server's requirements: per skill the number and level (2 bytes), strength, agility, energy and command (4). */
export function readServerSkillRequirements(bytes: Uint8Array): boolean {
  if (bytes.length < 5 || bytes[0] !== 0xc2 || bytes[3] !== 0xf5 || bytes[4] !== 0x7a) return false;
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
  serverRequirements.clear();
  for (let at = 5; at + 20 <= bytes.length; at += 20) {
    serverRequirements.set(view.getUint16(at, true), {
      level: view.getUint16(at + 2, true), strength: view.getInt32(at + 4, true), agility: view.getInt32(at + 8, true),
      energy: view.getInt32(at + 12, true), leadership: view.getInt32(at + 16, true),
    });
  }
  return true;
}

/** What the skill asks: the server's values, else the ones of the game's own file. */
export function skillRequirement(skill: number, classIndex: number): SkillRequirement | null {
  const server = serverRequirements.get(skill);
  if (server) return server;
  const data = skillInfo(skill);
  return data && {
    level: data.level, strength: data.strength, agility: data.dexterity, energy: requiredEnergy(skill, classIndex),
    leadership: data.leadership,
  };
}

// GetSkillInformation_Energy: the energy a skill needs.
export function requiredEnergy(skill: number, classIndex: number): number {
  const data = skillInfo(skill);
  if (!data || data.energy === 0) return 0;
  if (data.level === 0) return data.energy;
  if (classIndex === 1) return 10 + Math.floor(data.energy * data.level * 4 / 100); // Dark Knight
  if (skill === SkillNumber.SUMMON_EXPLOSION || skill === SkillNumber.SUMMON_REQUIEM) return 20 + Math.floor(data.energy * data.level * 3 / 100);
  return 20 + Math.floor(data.energy * data.level * 4 / 100);
}

// CSkillManager::AreSkillAttributeRequirementsMet: level, strength, agility, energy, leadership. A master skill which
// strengthens another one asks for what that one asks: the rows of some hold no real level (337, 380).
export function skillRequirementsMet(learned: number, stats: SkillStats, classIndex: number): boolean {
  // The server checks the learned skill itself, also a strengthened one.
  const needed = serverRequirements.get(learned) ?? skillRequirement(masterSkillToBaseSkill(learned), classIndex);
  if (!needed) return true;
  return needed.level <= stats.level && needed.strength <= stats.strength && needed.agility <= stats.agility
    && needed.energy <= stats.energy && needed.leadership <= stats.leadership;
}

const HOTKEY_COUNT = 10;
const POWER_SLASH_STR = 482, TRIPLE_SHOT_STR = 414, TRIPLE_SHOT_MASTERY = 418, TRIPLE_SHOT = 24;
const FREE_HOTKEY = 0xffff;
const MAX_MAGIC = 64;

/** The learned skills, the hotkeys 0-9 and the current skill. */
export class SkillList {
  /** List index -> skill number (CharacterAttribute->Skill). */
  readonly skills = new Map<number, number>();
  readonly levels = new Map<number, number>();
  /** Hotkey 0-9 -> list index, -1 for none (m_iHotKeySkillType). */
  readonly hotkeys: number[] = Array(HOTKEY_COUNT).fill(-1);
  /** The list index of the skill used on a right click (Hero->CurrentSkill). */
  current = 0;
  /** The hotkey row shows 6-9 and 0 instead of 1-5 (m_bHotKeySkillListUp). */
  listUp = false;
  /** Skill numbers of the hotkeys from the key configuration, until the skills they name are known. */
  private pendingHotkeys: number[] | null = null;
  private readonly listeners = new Set<() => void>();

  constructor(connection: Connection, private readonly classIndex: number, private readonly saveHotkeys: (numbers: number[]) => void) {
    connection.onPacket((bytes) => this.handle(bytes));
  }

  onChange(listener: () => void): () => void {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  }

  private changed(): void {
    for (const listener of this.listeners) listener();
  }

  /** How many skills the list holds (CharacterAttribute->SkillNumber). */
  get count(): number {
    let count = 0;
    for (const skill of this.skills.values()) if (skill !== 0) count++;
    return count;
  }

  skillAt(index: number): number {
    return this.skills.get(index) ?? 0;
  }

  // ReceiveMagicList (C1 F3 11).
  handle(bytes: Uint8Array): void {
    if (bytes[0] !== 0xc1 || bytes[2] !== 0xf3 || bytes[3] !== 0x11) return;
    const value = bytes[4], listType = bytes[5];
    const entry = (at: number) => ({ index: bytes[at], skill: bytes[at + 1] | (bytes[at + 2] << 8), level: bytes[at + 3] });
    if (value === 0xff) {
      const { index } = entry(6);
      this.skills.delete(index); this.levels.delete(index);
    } else if (value === 0xfe) {
      const { index, skill, level } = entry(6);
      this.skills.set(index, skill); this.levels.set(index, level);
    } else if (listType === 0x02) {
      for (let i = 0; i < value; i++) { const { index } = entry(6); this.skills.delete(index); this.levels.delete(index); }
    } else {
      if (listType === 0x00) { this.skills.clear(); this.levels.clear(); }
      for (let i = 0; i < value && 6 + i * 4 + 3 < bytes.length; i++) {
        const { index, skill, level } = entry(6 + i * 4);
        this.skills.set(index, skill); this.levels.set(index, level);
      }
      if (this.classIndex === 4) { // Dark Lord: the raven's commands
        for (let skill = SkillNumber.PET_COMMAND_DEFAULT; skill < SkillNumber.PET_COMMAND_END; skill++) this.skills.set(skill, skill);
      }
    }
    // Keep the current skill on something real.
    const count = this.count;
    if (this.current >= count || count === 1 || this.skillAt(this.current) === 0) this.current = 0;
    for (let i = 0; i < MAX_SKILLS && isHiddenFromList(this.skillAt(this.current)); i++) this.current++;
    // A strengthened Power Slash or Triple Shot hides the plain one (Master_Skill_Bool).
    let master = -1, plain = -1;
    for (const [index, skill] of this.skills) {
      if (skill === POWER_SLASH_STR || skill === TRIPLE_SHOT_STR || skill === TRIPLE_SHOT_MASTERY) master = index;
      if (skill === POWER_SLASH || skill === TRIPLE_SHOT) plain = index;
    }
    if (master > -1 && plain > -1) this.skills.delete(plain);
    if (this.pendingHotkeys) this.applyHotkeys(this.pendingHotkeys);
    this.changed();
  }

  // Receive_Master_LevelGetSkill: a master skill learned or raised takes the place of the skill it
  // strengthens; a new one goes to the first free index.
  learnMasterSkill(skill: number, level: number): void {
    const replaced = SKILL_REPLACEMENTS.get(skill);
    if (replaced !== undefined) {
      const index = [...this.skills].find(([, s]) => s === replaced)?.[0];
      if (index !== undefined) { this.skills.delete(index); this.levels.delete(index); }
    }
    const known = [...this.skills].find(([, s]) => s === skill)?.[0];
    if (known !== undefined) this.levels.set(known, level);
    else {
      for (let index = 0; index < MAX_MAGIC; index++) {
        if (this.skillAt(index) !== 0) continue;
        this.skills.set(index, skill); this.levels.set(index, level);
        break;
      }
    }
    this.changed();
  }

  /** The skill hotkeys of the key configuration (first 20 bytes, each skill number high byte first). */
  applyKeyConfiguration(configuration: Uint8Array): void {
    const numbers: number[] = [];
    for (let i = 0; i < HOTKEY_COUNT; i++) numbers.push((configuration[i * 2] << 8) | configuration[i * 2 + 1]);
    this.pendingHotkeys = numbers;
    this.applyHotkeys(numbers);
    this.changed();
  }

  private applyHotkeys(numbers: number[]): void {
    let all = true;
    numbers.forEach((number, hotkey) => {
      if (number === FREE_HOTKEY || number === 0) { this.hotkeys[hotkey] = -1; return; }
      const index = [...this.skills].find(([, skill]) => skill === number)?.[0];
      if (index === undefined) { all = false; return; }
      this.hotkeys[hotkey] = index;
    });
    if (all) this.pendingHotkeys = null;
  }

  // SetHotKey: a skill sits on one hotkey only. Saved at once, as the desktop does (SaveOptionsIfInGame).
  setHotkey(hotkey: number, index: number): boolean {
    if (this.hotkeys[hotkey] === index) return false;
    const previous = this.hotkeys.indexOf(index);
    if (previous >= 0) this.hotkeys[previous] = -1;
    this.hotkeys[hotkey] = index;
    this.pendingHotkeys = null;
    this.saveHotkeys(this.hotkeys.map((i) => (i < 0 ? FREE_HOTKEY : this.skillAt(i))));
    this.updateListUp();
    this.changed();
    return true;
  }

  // UseHotKey: the number keys pick the current skill.
  useHotkey(hotkey: number, hasPet = false): void {
    const index = this.hotkeys[hotkey];
    if (index === -1) return;
    if (index >= SkillNumber.PET_COMMAND_DEFAULT && index < SkillNumber.PET_COMMAND_END && !hasPet) return;
    if (this.skillAt(index) === 0) return;
    this.current = index;
    this.updateListUp();
    this.changed();
  }

  select(index: number): void {
    this.current = index;
    this.updateListUp();
    this.changed();
  }

  // CSkillList::Update: the row shows the half (1-5 or 6-0) the current skill's hotkey is in.
  private updateListUp(): void {
    const hotkey = this.hotkeys.indexOf(this.current);
    if (hotkey >= 0) this.listUp = hotkey === 0 || hotkey > 5;
  }

  /** The hotkey (0-9) of a list index, -1 for none (GetSkillHotKeyNumber). */
  hotkeyOf(index: number): number {
    return this.hotkeys.indexOf(index);
  }

  // GetHotKeySlotNumber: the hotkey a slot of the row shows (1-5, or 6-9 and 0), -1 for none.
  slotHotkey(slot: number, hasPet = false): number {
    if (slot < 0 || slot >= 5 || this.count === 0) return -1;
    let hotkey = (this.listUp ? 6 : 1) + slot;
    if (hotkey === 10) hotkey = 0;
    const index = this.hotkeys[hotkey];
    if (index === -1) return -1;
    if (index >= SkillNumber.PET_COMMAND_DEFAULT && index < SkillNumber.PET_COMMAND_END && !hasPet) return -1;
    return hotkey;
  }

  // RebuildGridSnapshot: the list indexes the skill popup shows, in order.
  gridIndexes(): number[] {
    const result: number[] = [];
    for (let i = 0; i < MAX_MAGIC; i++) {
      const skill = this.skillAt(i);
      if (skill === 0 || isHiddenFromList(skill)) continue;
      const useType = skillInfo(skill)?.useType ?? 0;
      if (useType === SkillUseType.MASTER || useType === SkillUseType.MASTERLEVEL) continue;
      result.push(i);
    }
    return result;
  }
}

/** What the grey-icon checks look at: the hands, the pet slot and the stats with their bonuses. */
export interface SkillEquipment {
  right: { group: number; number: number } | null;
  left: { group: number; number: number } | null;
  helper: { group: number; number: number; durability: number } | null;
  strength: number;
  agility: number;
}

const TWISTING_SLASH = 41, RAGEFUL_BLOW = 42, DEATH_STAB = 43, IMPALE = 47, ICE_ARROW = 51, FIRE_SLASH = 55,
  POWER_SLASH = 56, EARTHSHAKE = 62, BLOCKING = 18, SLASH = 23;

// IsHudSkillUsable's equipment checks (the desktop greys the icon when they fail): melee skills
// need a weapon that isn't a staff or book, Multi-Shot a bow with arrows or a crossbow with bolts,
// Earthshake a living dark horse, Impale a horn mount and a spear, and riding a horn mount rules
// out the knight's basic skills. The buff, party, map and pet checks come with those features.
export function skillUsableWithEquipment(skill: number, equipment: SkillEquipment, kindOf: (item: { group: number; number: number }) => string | undefined): boolean {
  const { right, left, helper } = equipment;
  const kind = (item: { group: number; number: number } | null) => (item ? kindOf(item) : undefined);
  const staffOrBook = (item: { group: number; number: number } | null) => kind(item) === 'staff' || kind(item) === 'book';
  const melee = right !== null && !staffOrBook(right) && !staffOrBook(left);
  const hornMount = helper !== null && helper.group === 13 && [2, 3, 37].includes(helper.number);
  if (skill === IMPALE && (!hornMount || (kind(left) !== 'spear' && kind(right) !== 'spear'))) return false;
  if (hornMount && ((skill >= BLOCKING && skill <= SLASH) || skill === POWER_SLASH)) return false;
  if (skill === EARTHSHAKE && !(helper && helper.group === 13 && helper.number === 4 && helper.durability > 0)) return false;
  if (skill === FIRE_SLASH && (equipment.strength < 596 || !melee)) return false;
  if (skill === ICE_ARROW && equipment.agility < 646) return false;
  if ((skill === TWISTING_SLASH || skill === RAGEFUL_BLOW || skill === DEATH_STAB || skill === SkillNumber.FLAME_STRIKE) && !melee) return false;
  if (skill === SkillNumber.MULTI_SHOT) {
    const bow = kind(left) === 'bow' && right?.group === 4 && right.number === 15;
    const crossbow = kind(right) === 'crossbow' && left?.group === 4 && left.number === 7;
    if (!bow && !crossbow) return false;
  }
  return true;
}

/**
 * The skills' cooldowns (CharacterAttribute->SkillDelay, CheckSkillDelay / CalcSkillDelay): a skill
 * whose data has a delay starts it when it's cast and can't be cast again until it ran out; the
 * skill bar's wipe shows the part that's left (ComputeSkillCooldownFraction).
 *
 * Scoped by (realm, account, character) and canonical base skill so another character, account,
 * or Realm never inherits cooldowns, master/strengthener variants share cooldown with their base skill,
 * and authoritative server sync (`C2 F5 62`) restores remaining cooldowns across relog/reload/device switches.
 */
export interface ServerCooldownTuple {
  skill: number;
  remainingMs: number;
  totalMs: number;
}

export function parseServerCooldownsPacket(bytes: Uint8Array): ServerCooldownTuple[] | null {
  if (bytes.length < 6 || bytes[0] !== 0xc2 || bytes[3] !== 0xf5 || bytes[4] !== 0x62) return null;
  let end = 5;
  while (end < bytes.length && bytes[end] !== 0) end++;
  const text = new TextDecoder().decode(bytes.subarray(5, end));
  try {
    const parsed = JSON.parse(text) as { c?: unknown };
    if (!parsed || !Array.isArray(parsed.c)) return null;
    const result: ServerCooldownTuple[] = [];
    for (const row of parsed.c) {
      if (!Array.isArray(row) || row.length < 2) continue;
      const skill = Number(row[0]), remainingMs = Number(row[1]), totalMs = Number(row[2] ?? row[1]);
      if (Number.isFinite(skill) && Number.isFinite(remainingMs) && skill > 0 && remainingMs > 0) {
        result.push({ skill: Math.trunc(skill), remainingMs: Math.trunc(remainingMs), totalMs: Math.max(Math.trunc(remainingMs), Math.trunc(totalMs)) });
      }
    }
    return result;
  } catch {
    return null;
  }
}

export class SkillCooldowns {
  private readonly scopes = new Map<string, Map<number, { end: number; length: number }>>();
  private activeScope = '';

  private scopeKey(realm: string, account: string, character: string): string {
    return `${realm}\0${account}\0${character}`;
  }

  private mapFor(scope = this.activeScope, create = false): Map<number, { end: number; length: number }> | undefined {
    let map = this.scopes.get(scope);
    if (!map && create) {
      map = new Map();
      this.scopes.set(scope, map);
    }
    return map;
  }

  /** Switch active (realm, account, character) scope without leaking from previous character/account/Realm. */
  setScope(realm: string, account: string, character: string): void {
    this.activeScope = this.scopeKey(realm, account, character);
  }

  get scope(): string {
    return this.activeScope;
  }

  /** Clears the active scope (e.g. leaving world to character/server select) without deleting other scopes. */
  resetActiveScope(): void {
    this.scopes.delete(this.activeScope);
  }

  clearAll(): void {
    this.scopes.clear();
  }

  /** Canonical cooldown group key: master/strengthener skills share their delayed base skill's cooldown. */
  static canonicalSkill(skill: number): number {
    const base = masterSkillToBaseSkill(skill);
    if (base !== skill) {
      const ownDelay = skillInfo(skill)?.delay ?? 0;
      const baseDelay = skillInfo(base)?.delay ?? 0;
      if (ownDelay > 0 && baseDelay === 0) return skill;
    }
    return base;
  }

  /** Replace/hydrate cooldowns for active scope from server `C2 F5 62` snapshot. */
  applyServerSnapshot(entries: readonly ServerCooldownTuple[], now = performance.now()): void {
    const map = this.mapFor(this.activeScope, true)!;
    map.clear();
    for (const entry of entries) {
      if (entry.skill <= 0 || entry.remainingMs <= 0) continue;
      const key = SkillCooldowns.canonicalSkill(entry.skill);
      const length = Math.max(entry.remainingMs, entry.totalMs);
      const prev = map.get(key);
      const end = now + entry.remainingMs;
      if (!prev || end > prev.end) {
        map.set(key, { end, length });
      }
    }
  }

  /** CheckSkillDelay: false while the skill is cooling down; otherwise starts its delay (if any). */
  tryStart(skill: number, delayMs: number, now = performance.now()): boolean {
    if (delayMs <= 0) return true;
    const key = SkillCooldowns.canonicalSkill(skill);
    if (this.remaining(key, now) > 0) return false;
    this.mapFor(this.activeScope, true)!.set(key, { end: now + delayMs, length: delayMs });
    return true;
  }

  remaining(skill: number, now = performance.now()): number {
    const map = this.mapFor(this.activeScope);
    if (!map) return 0;
    const key = SkillCooldowns.canonicalSkill(skill);
    const entry = map.get(key);
    if (!entry) return 0;
    const left = entry.end - now;
    if (left <= 0) { map.delete(key); return 0; }
    return left;
  }

  /** The part of the delay still to run, 0..1 (the wipe's height). */
  fraction(skill: number, now = performance.now()): number {
    const map = this.mapFor(this.activeScope);
    if (!map) return 0;
    const key = SkillCooldowns.canonicalSkill(skill);
    const entry = map.get(key);
    return entry ? Math.min(1, this.remaining(key, now) / entry.length) : 0;
  }

  get active(): boolean {
    const map = this.mapFor(this.activeScope);
    return map ? map.size > 0 : false;
  }
}

export const skillCooldowns = new SkillCooldowns();
