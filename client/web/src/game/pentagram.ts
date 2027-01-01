// Season 9 pentagram and errtels: the state the server sends (HnmoPentagramState, F5 5C), the tooltip lines of
// pentagrams and errtels, and the colours of the elements.

import { currentLanguage } from '../i18n.js';
import { write } from '../net/packets.js';

export interface PentagramOption {
  index: number;
  level: number;
  value: number;
  name: string;
}

export interface PentagramErrtel {
  number: number;
  element: number;
  options: PentagramOption[];
}

export interface PentagramWorn {
  number: number;
  element: number;
  usable: number;
  errtels: (PentagramErrtel | null)[];
  /** The terms of taking each errtel out. */
  extract?: PentagramExtract[];
  /** Its set options, and whether its errtels meet their conditions (an older server sends none). */
  set?: PentagramSetOption[];
}

export interface PentagramSetOption {
  option: number;
  active: boolean;
  needs: { number: number; rank: number; level: number }[];
}

/** What a mix or an extraction costs and how likely it is; `terms` is the token the confirmation must send back. */
export interface PentagramTerms {
  zen: number;
  /** The chance of success, out of 10,000. */
  successRate: number;
  terms: number;
}

/** An item which an action takes from the bag: how many it needs and how many the player has. */
export interface PentagramMaterial {
  group: number;
  number: number;
  name: string;
  need: number;
  have: number;
}

export interface PentagramLevelUp extends PentagramTerms {
  toLevel: number;
  /** What it takes besides the Zen; empty or missing while the materials are off. */
  materials?: PentagramMaterial[];
}

export interface PentagramRankUp extends PentagramTerms {
  toRank: number;
  /** The bag slot of the second errtel, which is used up; only while the materials are off. */
  partnerSlot?: number;
  partnerOptions?: { index: number; level: number }[];
  materials?: PentagramMaterial[];
}

/** One of the mixes at the mix NPC. */
export interface PentagramMix extends PentagramTerms {
  mix: number;
  /** The bag slot of the pentagram which is used up; 0 for a mix without one. */
  slot: number;
  materials: PentagramMaterial[];
  /** What a success gives: one of these, by its share. */
  results: { number: number; name: string; share: number }[];
  pentagram?: { name: string; element: number; hasErrtels: boolean };
}

export interface PentagramExtract extends PentagramTerms {
  /** The pentagram's errtel slot. */
  slot: number;
}

export interface PentagramBagItem {
  slot: number;
  number: number;
  element: number;
  /** A pentagram's errtel slots. */
  errtels?: (PentagramErrtel | null)[];
  usable?: number;
  /** An errtel's own options. */
  errtel?: PentagramErrtel | null;
  /** The terms of a level-up (null at the highest level); missing on a server without details. */
  levelUp?: PentagramLevelUp | null;
  /** The terms of a rank-up (null without a partner or at the highest rank). */
  rankUp?: PentagramRankUp | null;
}

export interface PentagramState {
  v: number;
  enabled: boolean;
  /** 1 when the server sends the mix and extraction terms, 2 when these also name materials; missing on an older server. */
  details?: number;
  worn: PentagramWorn | null;
  items: PentagramBagItem[];
  /** The mixes at the mix NPC; empty while the materials are off. */
  mixes?: PentagramMix[];
  /** Set when the player talked to the mix NPC: the window opens. */
  open?: boolean;
  costs?: { levelUpZenPerLevel: number; rankUpZen: number; extractZen: number; mixNpc: number; npcName?: string };
  result?: string | null;
}

// Each element is strong against the next one (the server's rule, SeasonNineSystemsEngine.StrongAgainst): fire, darkness,
// wind, earth, water, and fire again.
const STRENGTH_RING = [1, 5, 4, 3, 2];

/** The elements as a wearer of `own` meets them, from the one he is weak against, over his own, to the one he is strong against. */
export function elementsByStrength(own: number): number[] {
  const at = STRENGTH_RING.indexOf(own);
  return at < 0 ? [] : [-1, -2, 0, 2, 1].map((step) => STRENGTH_RING[(at + step + 5) % 5]!);
}

const SET_OPTIONS: Record<number, [string, string]> = {
  1: ['Elemental damage +10%', 'Sát thương nguyên tố +10%'],
  2: ['Elemental defense +10%', 'Phòng thủ nguyên tố +10%'],
  3: ['Chance of a critical elemental hit +10%', 'Tỉ lệ chí mạng nguyên tố +10%'],
  4: ['5% of your defense counts as elemental defense', '5% phòng thủ tính thêm vào phòng thủ nguyên tố'],
  5: ['1% of your damage counts as elemental damage', '1% sát thương tính thêm vào sát thương nguyên tố'],
  6: ['5% less damage from the stronger element', 'Giảm 5% sát thương từ hệ khắc mình'],
  7: ['5% less elemental damage', 'Giảm 5% sát thương nguyên tố'],
};

/** A set option of a pentagram; while its errtels are missing, with what it needs. */
export function setOptionText(entry: PentagramSetOption, errtelName: (number: number) => string): string {
  const texts = SET_OPTIONS[entry.option];
  if (!texts) return '';
  const text = texts[vi() ? 1 : 0];
  if (entry.active) return text;
  const needs = entry.needs.map((need) => `${errtelName(need.number)} ${vi() ? 'bậc' : 'rank'} ${need.rank} +${need.level}`).join(', ');
  return `${text} (${vi() ? 'cần' : 'needs'} ${needs})`;
}

/** What the errtels of a worn pentagram add against an element, in percent. */
export function bonusAgainst(worn: PentagramWorn, element: number): { attack: number; defense: number } {
  const sum = (...indexes: number[]): number => worn.errtels.slice(0, worn.usable)
    .flatMap((errtel) => errtel?.options ?? [])
    .reduce((total, option) => total + (indexes.includes(option.index) ? option.value : 0), 0);
  return { attack: sum(9 + element, 109 + element), defense: sum(59 + element, 159 + element) };
}

/** The pentagram slot of the inventory's item storage (after the personal store). */
export const PENTAGRAM_SLOT = 236;

const ELEMENT_NAMES: Record<number, [string, string]> = {
  1: ['Fire', 'Lửa'],
  2: ['Water', 'Nước'],
  3: ['Earth', 'Đất'],
  4: ['Wind', 'Gió'],
  5: ['Darkness', 'Bóng tối'],
};

const ELEMENT_COLORS: Record<number, [number, number, number]> = {
  1: [1, 0.35, 0.2],
  2: [0.3, 0.6, 1],
  3: [0.75, 0.6, 0.3],
  4: [0.45, 1, 0.55],
  5: [0.75, 0.45, 1],
};

function vi(): boolean {
  return currentLanguage() === 'vi';
}

/** The name of an element in the player's language ("" for none). */
export function elementName(element: number): string {
  const names = ELEMENT_NAMES[element];
  return names ? (vi() ? names[1] : names[0]) : '';
}

/** The colour of an element's damage number (white for none). */
export function elementColor(element: number): [number, number, number] {
  return ELEMENT_COLORS[element] ?? [1, 1, 1];
}

/** The server sends the option names in English; these are the Vietnamese ones, without the kind of fight. */
const OPTION_NAMES_VI: Record<string, string> = {
  'Elemental Dmg +%d': 'Sát thương nguyên tố +%d',
  'Elemental Dmg -%d%%': 'Giảm sát thương nguyên tố %d%%',
  'Elemental Damage +%d%%': 'Sát thương nguyên tố +%d%%',
  'Elemental Damage Absorb %d%%': 'Hấp thụ sát thương nguyên tố %d%%',
  '+%d%% Attack Against Fire Element': '+%d%% tấn công hệ Lửa',
  '+%d%% Attack Against Water Element': '+%d%% tấn công hệ Nước',
  '+%d%% Attack Against Earth Element': '+%d%% tấn công hệ Đất',
  '+%d%% Attack Against Wind Element': '+%d%% tấn công hệ Gió',
  '+%d%% Attack Against Dark Element': '+%d%% tấn công hệ Bóng tối',
  '+%d%% Defense Against Fire Element': '+%d%% phòng thủ trước hệ Lửa',
  '+%d%% Defense Against Water Element': '+%d%% phòng thủ trước hệ Nước',
  '+%d%% Defense Against Earth Element': '+%d%% phòng thủ trước hệ Đất',
  '+%d%% Defense Against Wind Element': '+%d%% phòng thủ trước hệ Gió',
  '+%d%% Defense Against Dark Element': '+%d%% phòng thủ trước hệ Bóng tối',
  'Elemental Attack Dmg +%d': 'Sát thương tấn công nguyên tố +%d',
  'Ranged Elemental Attack Dmg +%d': 'Sát thương nguyên tố tầm xa +%d',
  'Melee Elemental Attack Dmg +%d': 'Sát thương nguyên tố cận chiến +%d',
  'Elemental Critical Rate +%d%%': 'Tỉ lệ chí mạng nguyên tố +%d%%',
  'Elemental Defense +%d': 'Phòng thủ nguyên tố +%d',
  'Ranged Elemental Defense +%d': 'Phòng thủ nguyên tố tầm xa +%d',
  'Melee Elemental Defense +%d': 'Phòng thủ nguyên tố cận chiến +%d',
  'Elemental Attack Success Rate +%d%%': 'Tỉ lệ đánh trúng nguyên tố +%d%%',
  'Elemental Defense Success Rate +%d%%': 'Tỉ lệ tránh đòn nguyên tố +%d%%',
  'Elemental Debuff Success Rate +%d%%': 'Tỉ lệ gây hiệu ứng xấu nguyên tố +%d%%',
  'Strength +%d': 'Sức mạnh +%d',
  'Agility +%d': 'Nhanh nhẹn +%d',
  'Energy +%d': 'Năng lượng +%d',
  'Stamina +%d': 'Thể lực +%d',
  'Maximum HP +%d': 'HP tối đa +%d',
  'Maximum Mana +%d': 'Mana tối đa +%d',
  'Maximum AG +%d': 'AG tối đa +%d',
  'Maximum SP +%d': 'SD tối đa +%d',
  'Elemental Attack Excellent Rate +%d%%': 'Tỉ lệ sát thương hoàn hảo nguyên tố +%d%%',
  'Additional Elemental Occurence Chance +%d%%': 'Tỉ lệ thêm hiệu ứng nguyên tố +%d%%',
};

/** The name of an option in the player's language; an unknown option uses a localized fallback in both languages. */
function optionName(name: string): string {
  const base = name.replace(/ \(in (PvP|Raids)\)/, '');
  const translated = OPTION_NAMES_VI[base];
  if (!translated) return vi() ? 'Tùy chọn khác' : 'Unknown option';
  if (!vi()) return name;
  const fight = name.includes('(in PvP)') ? ' (PvP)' : name.includes('(in Raids)') ? ' (đánh quái)' : '';
  return translated + fight;
}

/** An option's text with its value. */
export function optionText(option: PentagramOption): string {
  const name = optionName(option.name);
  const text = name.includes('%d') ? name.replace('%d', String(option.value)).replace('%%', '%') : `${name} ${option.value}`;
  return `${text} (+${option.level})`;
}

/** Whether the item is a pentagram (12/200..214) or an errtel (12/221, 231, 241, 251, 261). */
export function isPentagramItem(group: number, number: number): boolean {
  return group === 12 && ((number >= 200 && number <= 214) || [221, 231, 241, 251, 261].includes(number));
}

/** The extra tooltip lines of a pentagram or errtel: its element, and its errtels or options. */
export function pentagramTooltipTexts(entry: PentagramBagItem | PentagramWorn | null): { text: string; color: string }[] {
  if (!entry) return [];
  const lines: { text: string; color: string }[] = [];
  if (entry.element > 0) lines.push({ text: `${vi() ? 'Nguyên tố' : 'Element'}: ${elementName(entry.element)}`, color: 'gold' });
  const own = 'errtel' in entry ? entry.errtel : null;
  if (own) {
    own.options.forEach((option, rank) => lines.push({ text: `${vi() ? 'Bậc' : 'Rank'} ${rank + 1}: ${optionText(option)}`, color: 'blue' }));
  }

  const slots = 'errtels' in entry ? entry.errtels : undefined;
  if (slots) {
    const usable = ('usable' in entry ? entry.usable : undefined) ?? slots.length;
    for (let i = 0; i < usable; i++) {
      const errtel = slots[i] ?? null;
      const label = `${vi() ? 'Ô' : 'Slot'} ${i + 1}`;
      if (!errtel) {
        lines.push({ text: `${label}: ${vi() ? 'trống' : 'empty'}`, color: 'gray' });
        continue;
      }

      lines.push({ text: `${label}: ${errtel.options.map(optionText).join(', ')}`, color: 'blue' });
    }
  }

  return lines;
}

let latest: PentagramState | null = null;
const listeners = new Set<(state: PentagramState) => void>();

/** Takes a new state from the server. */
export function setPentagramState(state: PentagramState): void {
  latest = state;
  for (const listener of listeners) listener(state);
}

/** The last state the server sent, or null. */
export function pentagramState(): PentagramState | null {
  return latest;
}

/** Calls back on each new state; returns the unsubscribe. */
export function onPentagramState(listener: (state: PentagramState) => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

let boundItems: Map<number, { group: number; number: number }> | null = null;

/** Binds the inventory's slot map, so a tooltip can find an item's slot. */
export function bindPentagramInventory(items: Map<number, { group: number; number: number }>): void {
  boundItems = items;
}

/** The pentagram tooltip lines of an inventory item ([] for other items or before the first state). */
export function pentagramTooltipFor(item: { group: number; number: number }): { text: string; color: string }[] {
  if (!latest?.enabled || !isPentagramItem(item.group, item.number) || !boundItems) return [];
  for (const [slot, candidate] of boundItems) {
    if (candidate === item) return pentagramTooltipTexts(pentagramEntryOfSlot(slot));
  }

  return [];
}

/** The state's entry for a bag slot (a pentagram or an errtel), or the worn pentagram for its slot. */
export function pentagramEntryOfSlot(slot: number): PentagramBagItem | PentagramWorn | null {
  if (!latest) return null;
  if (slot === PENTAGRAM_SLOT) return latest.worn;
  return latest.items.find((item) => item.slot === slot) ?? null;
}

/** Whether the server sends the terms of the mixes and the extraction (an older server does not). */
export function hasMixDetails(state: PentagramState | null): boolean {
  return !!state && (state.details === 1 || state.details === 2);
}

/** A chance out of 10,000 as a percentage text ("50%", "33.5%"). */
export function rateText(rate: number): string {
  const percent = Math.round(rate) / 100;
  return `${Number.isInteger(percent) ? percent : percent.toFixed(2).replace(/0$/, '')}%`;
}

/** An amount of Zen with thousands separators. */
export function zenText(zen: number): string {
  return `${Math.round(zen).toLocaleString('en-US')} Zen`;
}

/** Where the mixes are done: at the mix NPC when one is set, else in a safe zone. */
export function placeText(mixNpc: number | undefined): string {
  if (mixNpc && mixNpc > 0) return vi() ? `Tại NPC ngũ hành (số ${mixNpc})` : `At the pentagram NPC (number ${mixNpc})`;
  return vi() ? 'Trong vùng an toàn' : 'In a safe zone';
}

/** A bag slot as "row r, column c" (the bag starts at slot 12 and is 8 wide). */
export function bagSlotText(slot: number): string {
  const index = Math.max(0, slot - 12);
  return vi() ? `hàng ${Math.floor(index / 8) + 1}, cột ${(index % 8) + 1}` : `row ${Math.floor(index / 8) + 1}, column ${(index % 8) + 1}`;
}

export type MixKind = 'levelUp' | 'rankUp' | 'extract' | 'mix';

/** What the window shows before the player confirms one action, and what it sends when they do. */
export interface MixCard {
  kind: MixKind;
  title: string;
  lines: { label: string; text: string }[];
  warning: string | null;
  /** The command's slot and index fields. */
  slot: number;
  index: number;
  /** The terms token shown; the confirmation sends it back. */
  terms: number;
  /** Set when a material is missing: the card can be read, but not confirmed. */
  blocked?: string | null;
}

/** The materials with what is there and what is needed. */
export function materialsText(materials: PentagramMaterial[]): string {
  return materials.map((m) => `${m.name} ${m.have}/${m.need}`).join(', ');
}

/** Tells the player what is missing, or null when everything is there. */
export function missingText(materials: PentagramMaterial[] | undefined): string | null {
  const missing = (materials ?? []).filter((m) => m.have < m.need);
  if (missing.length === 0) return null;
  const list = missing.map((m) => `${m.name} ×${m.need - m.have}`).join(', ');
  return vi() ? `Còn thiếu: ${list}.` : `Still missing: ${list}.`;
}

/** The name of a mix: its result, or the pentagram it uses up. */
export function mixTitle(mix: PentagramMix): string {
  if (mix.pentagram) {
    const element = elementName(mix.pentagram.element);
    const name = element ? `${mix.pentagram.name} (${element})` : mix.pentagram.name;
    return vi() ? `Phân rã ${name}` : `Break down ${name}`;
  }

  if (mix.results.length === 1) return vi() ? `Ghép ${mix.results[0]!.name}` : `Make ${mix.results[0]!.name}`;
  return vi() ? 'Ghép Errtel' : 'Make an Errtel';
}

/** The card of a mix at the mix NPC. */
export function mixCard(state: PentagramState, mix: PentagramMix): MixCard {
  const total = mix.results.reduce((sum, r) => sum + r.share, 0) || 1;
  const results = mix.results.length === 1 ? mix.results[0]!.name : mix.results.map((r) => `${r.name} ${rateText((r.share * 10000) / total)}`).join(', ');
  const npc = state.costs?.npcName || 'Adniel';
  const lines = [
    { label: vi() ? 'Giá' : 'Price', text: zenText(mix.zen) },
    { label: vi() ? 'Tỉ lệ thành công' : 'Success rate', text: rateText(mix.successRate) },
    { label: vi() ? 'Địa điểm' : 'Where', text: vi() ? `Đứng cạnh ${npc}` : `Next to ${npc}` },
  ];
  if (mix.pentagram) lines.push({ label: vi() ? 'Ngũ hành bị dùng hết' : 'Pentagram used up', text: `${mix.pentagram.name}, ${bagSlotText(mix.slot)}` });
  lines.push(
    { label: vi() ? 'Vật liệu (có/cần)' : 'Materials (have/need)', text: materialsText(mix.materials) },
    { label: vi() ? 'Thành công nhận' : 'A success gives', text: results },
  );
  return {
    kind: 'mix',
    title: mixTitle(mix),
    lines,
    warning: vi() ? 'Vật liệu và Zen MẤT dù thành công hay thất bại.' : 'The materials and the Zen are LOST whether it succeeds or not.',
    slot: mix.slot,
    index: mix.mix,
    terms: mix.terms,
    blocked: mix.pentagram?.hasErrtels
      ? (vi() ? 'Hãy tháo hết Errtel ra khỏi ngũ hành này trước.' : 'Take all Errtels out of this pentagram first.')
      : missingText(mix.materials),
  };
}

function commonLines(terms: PentagramTerms, state: PentagramState): { label: string; text: string }[] {
  return [
    { label: vi() ? 'Giá' : 'Price', text: zenText(terms.zen) },
    { label: vi() ? 'Tỉ lệ thành công' : 'Success rate', text: rateText(terms.successRate) },
    { label: vi() ? 'Địa điểm' : 'Where', text: placeText(state.costs?.mixNpc) },
  ];
}

function errtelOptionsText(errtel: PentagramErrtel | null | undefined): string {
  return errtel ? `${elementName(errtel.element)} — ${errtel.options.map(optionText).join(', ')}` : '';
}

/** The card of a level-up of a bag errtel, or null without terms. */
export function levelUpCard(state: PentagramState, item: PentagramBagItem): MixCard | null {
  const t = item.levelUp;
  if (!t || !item.errtel) return null;
  const materials = t.materials ?? [];
  return {
    kind: 'levelUp',
    title: vi() ? 'Nâng cấp Errtel' : 'Level up the Errtel',
    lines: [
      ...commonLines(t, state),
      materials.length > 0
        ? { label: vi() ? 'Vật liệu (có/cần)' : 'Materials (have/need)', text: materialsText(materials) }
        : { label: vi() ? 'Vật liệu' : 'Materials', text: vi() ? `Chính Errtel này (${bagSlotText(item.slot)}) và ${zenText(t.zen)}; không cần vật phẩm nào khác.` : `This Errtel (${bagSlotText(item.slot)}) and ${zenText(t.zen)}; no other items.` },
      { label: vi() ? 'Kết quả' : 'Result', text: vi() ? `Thành công: mọi dòng của Errtel lên +${t.toLevel}. Thất bại: Errtel giữ nguyên, mất ${materials.length > 0 ? 'Zen và vật liệu' : 'Zen'}.` : `Success: every option of the Errtel goes to +${t.toLevel}. Failure: the Errtel stays as it is, the ${materials.length > 0 ? 'Zen and the materials are' : 'Zen is'} lost.` },
    ],
    warning: materials.length > 0
      ? (vi() ? 'Thất bại vẫn mất Zen và vật liệu. Errtel không bị mất.' : 'A failure still takes the Zen and the materials. The Errtel itself is not lost.')
      : (vi() ? 'Thất bại vẫn mất Zen. Errtel không bị mất.' : 'A failure still takes the Zen. The Errtel itself is not lost.'),
    slot: item.slot,
    index: 0,
    terms: t.terms,
    blocked: missingText(materials),
  };
}

/** The card of a rank-up, naming the materials or the second errtel (slot and options) that is used up, or null without terms. */
export function rankUpCard(state: PentagramState, item: PentagramBagItem): MixCard | null {
  const t = item.rankUp;
  if (!t || !item.errtel) return null;
  const materials = t.materials ?? [];
  const partnerSlot = t.partnerSlot ?? 0;
  if (materials.length === 0 && partnerSlot === 0) return null;
  const partner = state.items.find((other) => other.slot === partnerSlot);
  const partnerText = partner?.errtel ? errtelOptionsText(partner.errtel) : (t.partnerOptions ?? []).map((o) => `#${o.index} +${o.level}`).join(', ');
  return {
    kind: 'rankUp',
    title: vi() ? 'Nâng bậc Errtel' : 'Rank up the Errtel',
    lines: [
      ...commonLines(t, state),
      { label: vi() ? 'Errtel được nâng' : 'Errtel raised', text: `${bagSlotText(item.slot)}: ${errtelOptionsText(item.errtel)}` },
      materials.length > 0
        ? { label: vi() ? 'Vật liệu (có/cần)' : 'Materials (have/need)', text: materialsText(materials) }
        : { label: vi() ? 'Errtel phụ bị dùng hết' : 'Second Errtel used up', text: `${bagSlotText(partnerSlot)}: ${partnerText}` },
      { label: vi() ? 'Kết quả' : 'Result', text: vi() ? `Thành công: Errtel lên bậc ${t.toRank}, nhận thêm một dòng ngẫu nhiên ở cấp +0. Thất bại: Errtel giữ nguyên.` : `Success: the Errtel gets rank ${t.toRank}: one more random option at +0. Failure: the Errtel stays as it is.` },
    ],
    warning: materials.length > 0
      ? (vi() ? 'Vật liệu và Zen MẤT dù thành công hay thất bại. Errtel không bị mất.' : 'The materials and the Zen are LOST whether it succeeds or not. The Errtel itself is not lost.')
      : vi() ? 'Errtel phụ sẽ MẤT dù thành công hay thất bại, và Zen cũng mất.' : 'The second Errtel is LOST whether it succeeds or not, and the Zen is taken either way.',
    slot: item.slot,
    index: partnerSlot,
    terms: t.terms,
    blocked: missingText(materials),
  };
}

/** The card of taking the errtel of a pentagram slot out, or null without terms. */
export function extractCard(state: PentagramState, slotIndex: number): MixCard | null {
  const worn = state.worn;
  const t = worn?.extract?.find((e) => e.slot === slotIndex);
  const errtel = worn?.errtels[slotIndex] ?? null;
  if (!worn || !t || !errtel) return null;
  return {
    kind: 'extract',
    title: vi() ? 'Tháo Errtel ra' : 'Take the Errtel out',
    lines: [
      ...commonLines(t, state),
      { label: vi() ? 'Errtel' : 'Errtel', text: `${vi() ? 'Ô' : 'Slot'} ${slotIndex + 1}: ${errtelOptionsText(errtel)}` },
      { label: vi() ? 'Vật liệu' : 'Materials', text: vi() ? `${zenText(t.zen)} và một chỗ trống trong túi đồ.` : `${zenText(t.zen)} and one free place in the bag.` },
      { label: vi() ? 'Kết quả' : 'Result', text: vi() ? `Thành công: Errtel về túi đồ nguyên vẹn. Thất bại: Errtel bị vỡ và mất hẳn.` : 'Success: the Errtel comes into your bag intact. Failure: the Errtel breaks and is lost for good.' },
    ],
    warning: vi() ? `Có ${rateText(10000 - t.successRate)} khả năng Errtel bị VỠ và mất vĩnh viễn; Zen mất dù thế nào.` : `There is a ${rateText(10000 - t.successRate)} chance the Errtel BREAKS and is lost for good; the Zen is taken either way.`,
    slot: 0,
    index: slotIndex,
    terms: t.terms,
  };
}

/** The length of the command of the actions 1 to 4 (and of every command an older server knows). */
export const PENTAGRAM_COMMAND_BASIC_LENGTH = 7;
/** The length of the terms-aware command of the actions 5 to 8. */
export const PENTAGRAM_COMMAND_TERMS_LENGTH = 11;

function isByte(value: number): boolean {
  return Number.isInteger(value) && value >= 0 && value <= 255;
}

/**
 * Builds the pentagram command (F5 5B): exactly 7 bytes for the actions 1 to 4, exactly 11 bytes (with the terms token
 * as a little-endian uint32) for the actions 5 to 8. Returns null, and sends nothing, for any other action, a slot or
 * index that is not a byte, a missing or invalid token for 5 to 8, or an encoder answer of an unexpected length.
 */
export function encodePentagramCommand(action: number, slot: number, index: number, terms?: number): Uint8Array | null {
  if (!Number.isInteger(action) || action < 1 || action > 8 || !isByte(slot) || !isByte(index)) return null;
  const withTerms = action >= 5;
  if (withTerms) {
    if (typeof terms !== 'number' || !Number.isInteger(terms) || terms < 0 || terms > 0xffffffff) return null;
    const bytes = write('ClientToServer', 'HnmoPentagramCommand', { Action: action, Slot: slot, Index: index, Terms: terms });
    return bytes.length === PENTAGRAM_COMMAND_TERMS_LENGTH && bytes[1] === PENTAGRAM_COMMAND_TERMS_LENGTH ? bytes : null;
  }

  // The writer builds the full packet; the older shape is its first 7 bytes with its own header length.
  const full = write('ClientToServer', 'HnmoPentagramCommand', { Action: action, Slot: slot, Index: index });
  if (full.length !== PENTAGRAM_COMMAND_TERMS_LENGTH) return null;
  const bytes = full.slice(0, PENTAGRAM_COMMAND_BASIC_LENGTH);
  bytes[1] = PENTAGRAM_COMMAND_BASIC_LENGTH;
  return bytes;
}

/** The card as the given state would show it now, or null when the state no longer offers it. */
export function freshCardFor(state: PentagramState | null, card: MixCard): MixCard | null {
  if (!state) return null;
  if (card.kind === 'extract') return extractCard(state, card.index);
  if (card.kind === 'mix') {
    const mix = state.mixes?.find((entry) => entry.mix === card.index && entry.slot === card.slot);
    return mix ? mixCard(state, mix) : null;
  }

  const item = state.items.find((entry) => entry.slot === card.slot);
  if (!item) return null;
  return card.kind === 'levelUp' ? levelUpCard(state, item) : rankUpCard(state, item);
}

const MIX_ACTION: Record<MixKind, number> = { extract: 5, levelUp: 6, rankUp: 7, mix: 8 };

/**
 * The card the player is looking at, and the one rule for sending a mix: only the card on screen, still the same as
 * the latest state shows it (same terms, same item), the server sending terms (details = 1), and a uint32 token.
 * The card goes on close, on disconnect, on a page restored from the BFCache and on any state that changes it.
 */
export class PentagramCardSession {
  private state: PentagramState | null = null;
  private current: MixCard | null = null;

  public get card(): MixCard | null {
    return this.current;
  }

  /** Takes the server's newest state; returns whether a card shown was dropped because the state changed it. */
  public setState(state: PentagramState, answered: boolean): boolean {
    this.state = state;
    const shown = this.current;
    if (!shown) return false;
    const fresh = freshCardFor(state, shown);
    const same = !!fresh && fresh.terms === shown.terms && fresh.index === shown.index && fresh.slot === shown.slot;
    if (answered || !same || !hasMixDetails(state)) {
      this.current = null;
      return !answered;
    }

    return false;
  }

  /** Shows a card (the player is looking at it now); null clears it. */
  public show(card: MixCard | null): void {
    this.current = card && hasMixDetails(this.state) && freshCardFor(this.state, card)?.terms === card.terms ? card : null;
  }

  /** The window closed, the connection ended or the page was restored: nothing shown may be confirmed. */
  public clear(): void {
    this.current = null;
  }

  /** Drops the state too (a new connection). */
  public reset(): void {
    this.current = null;
    this.state = null;
  }

  /** The bytes of the confirmation of this very card, or null (and the card is dropped) when it can't be sent. */
  public confirm(card: MixCard): Uint8Array | null {
    const shown = this.current;
    this.current = null;
    if (!shown || shown !== card || !hasMixDetails(this.state)) return null;
    const fresh = freshCardFor(this.state, shown);
    if (!fresh || fresh.blocked || fresh.terms !== shown.terms || fresh.index !== shown.index || fresh.slot !== shown.slot) return null;
    return encodePentagramCommand(MIX_ACTION[shown.kind], shown.slot, shown.index, shown.terms);
  }
}

/** What the mixing window shows of a card: the items it takes, the price and the chance. */
export interface MixView {
  zen: number;
  successRate: number;
  /** The item worked on (or used up) in the bag, or 0. */
  subject: number;
  /** A second bag item which is used up, or 0. */
  partner: number;
  materials: PentagramMaterial[];
}

/** What the mixing window shows of a card, from the state which made the card; null when the state doesn't offer it. */
export function mixViewOf(state: PentagramState, card: MixCard): MixView | null {
  if (card.kind === 'mix') {
    const mix = state.mixes?.find((entry) => entry.mix === card.index && entry.slot === card.slot);
    return mix ? { zen: mix.zen, successRate: mix.successRate, subject: mix.slot, partner: 0, materials: mix.materials } : null;
  }

  const item = state.items.find((entry) => entry.slot === card.slot);
  const terms = card.kind === 'levelUp' ? item?.levelUp : card.kind === 'rankUp' ? item?.rankUp : null;
  if (!terms) return null;
  return { zen: terms.zen, successRate: terms.successRate, subject: card.slot, partner: card.kind === 'rankUp' ? card.index : 0, materials: terms.materials ?? [] };
}
