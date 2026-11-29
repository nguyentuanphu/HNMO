// Season 9 pentagram and errtels: the state the server sends (HnmoPentagramState, F5 5C), the tooltip lines of
// pentagrams and errtels, and the colours of the elements. The desktop client has no pentagram window or tooltip (only
// the pentagram jewels' buff effects), so this follows the web game's own window and tooltip patterns.

import { currentLanguage } from '../i18n.js';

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
}

/** What a mix or an extraction costs and how likely it is; `terms` is the token the confirmation must send back. */
export interface PentagramTerms {
  zen: number;
  /** The chance of success, out of 10,000. */
  successRate: number;
  terms: number;
}

export interface PentagramLevelUp extends PentagramTerms {
  toLevel: number;
}

export interface PentagramRankUp extends PentagramTerms {
  toRank: number;
  /** The bag slot of the second errtel, which is used up. */
  partnerSlot: number;
  partnerOptions: { index: number; level: number }[];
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
  /** 1 when the server sends the mix and extraction terms; missing on an older server. */
  details?: number;
  worn: PentagramWorn | null;
  items: PentagramBagItem[];
  costs?: { levelUpZenPerLevel: number; rankUpZen: number; extractZen: number; mixNpc: number };
  result?: string | null;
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

/** An option's text with its value. */
export function optionText(option: PentagramOption): string {
  const text = option.name.includes('%d') ? option.name.replace('%d', String(option.value)).replace('%%', '%') : `${option.name} ${option.value}`;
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
  return !!state && state.details === 1;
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

export type MixKind = 'levelUp' | 'rankUp' | 'extract';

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
  return {
    kind: 'levelUp',
    title: vi() ? 'Nâng cấp Errtel' : 'Level up the Errtel',
    lines: [
      ...commonLines(t, state),
      { label: vi() ? 'Vật liệu' : 'Materials', text: vi() ? `Chính Errtel này (${bagSlotText(item.slot)}) và ${zenText(t.zen)}; không cần vật phẩm nào khác.` : `This Errtel (${bagSlotText(item.slot)}) and ${zenText(t.zen)}; no other items.` },
      { label: vi() ? 'Kết quả' : 'Result', text: vi() ? `Thành công: mọi dòng của Errtel lên +${t.toLevel}. Thất bại: Errtel giữ nguyên, mất Zen.` : `Success: every option of the Errtel goes to +${t.toLevel}. Failure: the Errtel stays as it is and the Zen is lost.` },
    ],
    warning: vi() ? 'Thất bại vẫn mất Zen. Errtel không bị mất.' : 'A failure still takes the Zen. The Errtel itself is not lost.',
    slot: item.slot,
    index: 0,
    terms: t.terms,
  };
}

/** The card of a rank-up, naming the second errtel (slot and options) that is used up, or null without terms. */
export function rankUpCard(state: PentagramState, item: PentagramBagItem): MixCard | null {
  const t = item.rankUp;
  if (!t || !item.errtel) return null;
  const partner = state.items.find((other) => other.slot === t.partnerSlot);
  const partnerText = partner?.errtel ? errtelOptionsText(partner.errtel) : t.partnerOptions.map((o) => `#${o.index} +${o.level}`).join(', ');
  return {
    kind: 'rankUp',
    title: vi() ? 'Nâng bậc Errtel' : 'Rank up the Errtel',
    lines: [
      ...commonLines(t, state),
      { label: vi() ? 'Errtel được nâng' : 'Errtel raised', text: `${bagSlotText(item.slot)}: ${errtelOptionsText(item.errtel)}` },
      { label: vi() ? 'Errtel phụ bị dùng hết' : 'Second Errtel used up', text: `${bagSlotText(t.partnerSlot)}: ${partnerText}` },
      { label: vi() ? 'Kết quả' : 'Result', text: vi() ? `Thành công: Errtel nhận thêm một dòng bậc ${t.toRank} (ngẫu nhiên theo bảng), cấp +0. Thất bại: Errtel giữ nguyên.` : `Success: the Errtel gets one more option of rank ${t.toRank} (random by the table) at +0. Failure: the Errtel stays as it is.` },
    ],
    warning: vi() ? 'Errtel phụ sẽ MẤT dù thành công hay thất bại, và Zen cũng mất.' : 'The second Errtel is LOST whether it succeeds or not, and the Zen is taken either way.',
    slot: item.slot,
    index: t.partnerSlot,
    terms: t.terms,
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
