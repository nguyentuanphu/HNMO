// Lahap's jewel bundles, as the desktop client's COMGEM (GameLogic/Items/CComGem.cpp) and its dialogs
// (ShowGemIntegrationMenuDialog and the following): combine 10, 20 or 30 pieces of one of ten jewels into a
// bundle, or take a bundle apart. The fees are the server's (ItemStackAction).

import type { PacketValues } from '../net/packets.js';
import { currentLanguage } from '../i18n.js';
import { BAG } from './inventory.js';
import type { Item } from './inventory.js';

export interface JewelKind { item: number; single: readonly [number, number]; bundle: readonly [number, number] }

/** The jewels by the number the request names them with (the server's jewel mixes). */
export const JEWEL_KINDS: readonly JewelKind[] = [
  { item: 0, single: [14, 13], bundle: [12, 30] }, // Bless
  { item: 1, single: [14, 14], bundle: [12, 31] }, // Soul
  { item: 2, single: [14, 16], bundle: [12, 136] }, // Life
  { item: 3, single: [14, 22], bundle: [12, 137] }, // Creation
  { item: 4, single: [14, 31], bundle: [12, 138] }, // Guardian
  { item: 5, single: [14, 41], bundle: [12, 139] }, // Gemstone
  { item: 6, single: [14, 42], bundle: [12, 140] }, // Harmony
  { item: 7, single: [12, 15], bundle: [12, 141] }, // Chaos
  { item: 8, single: [14, 43], bundle: [12, 142] }, // Lower refining stone
  { item: 9, single: [14, 44], bundle: [12, 143] }, // Higher refining stone
];

export const COMBINE_FEE_PER_TEN = 500_000;
export const DISMANTLE_FEE = 1_000_000;
const PIECES_PER_LEVEL = 10;
const SIZES = [10, 20, 30] as const;
/** The end of the bag with its four extensions; behind it lies the personal store. */
const BAG_END = BAG.firstSlot + BAG.columns * (BAG.rows + 4 * 4);

const tx = (en: string, vi: string): string => (currentLanguage() === 'vi' ? vi : en);
const zen = (amount: number): string => amount.toLocaleString('en-US');
const isKind = (item: Item, [group, number]: readonly [number, number]) => item.group === group && item.number === number;

function* bagItems(items: ReadonlyMap<number, Item>): Generator<[number, Item]> {
  for (const entry of items) if (entry[0] >= BAG.firstSlot && entry[0] < BAG_END) yield entry;
}

/** The pieces of a jewel in the bag: the durability of a jewel is the size of its stack. */
export function jewelPieces(items: ReadonlyMap<number, Item>, kind: JewelKind): number {
  let pieces = 0;
  for (const [, item] of bagItems(items)) if (isKind(item, kind.single)) pieces += Math.max(1, item.durability);
  return pieces;
}

export interface JewelBundle { slot: number; kind: JewelKind; pieces: number }

/** The bundles in the bag, in the order of their slots. */
export function jewelBundles(items: ReadonlyMap<number, Item>): JewelBundle[] {
  const bundles: JewelBundle[] = [];
  for (const [slot, item] of bagItems(items)) {
    const kind = JEWEL_KINDS.find((candidate) => isKind(item, candidate.bundle));
    if (kind) bundles.push({ slot, kind, pieces: (item.level + 1) * PIECES_PER_LEVEL });
  }
  return bundles.sort((a, b) => a.slot - b.slot);
}

export interface JewelMixerOptions {
  items: () => ReadonlyMap<number, Item>;
  /** The name of an item in the player's language. */
  itemName: (group: number, number: number) => string;
  choose: (title: string, options: { label: string; lines: readonly string[] }[], cancelLabel: string) => Promise<number | null>;
  confirm: (text: string) => Promise<boolean>;
  message: (text: string) => void;
}

/** Asks what to combine or take apart; the request to send, or null when the player left. */
export async function askJewelMix(options: JewelMixerOptions): Promise<PacketValues | null> {
  const { items, itemName, choose, confirm, message } = options;
  const close = tx('Close', 'Đóng');
  const combineTitle = tx('Jewel Combination', 'Gộp ngọc'), dismantleTitle = tx('Dismantle Jewel', 'Tách ngọc');
  const mode = await choose('Lahap', [
    { label: combineTitle, lines: [tx('Combine 10, 20 or 30 jewels into one bundle.', 'Gộp 10, 20 hoặc 30 viên ngọc thành một bó.')] },
    { label: dismantleTitle, lines: [tx('Take a bundle apart into single jewels.', 'Tách một bó ngọc ra từng viên.')] },
  ], close);
  if (mode === null) return null;

  if (mode === 0) {
    const owned = JEWEL_KINDS.map((kind) => ({ kind, name: itemName(...kind.single), pieces: jewelPieces(items(), kind) }))
      .filter((jewel) => jewel.pieces >= SIZES[0]);
    if (owned.length === 0) {
      message(tx('You need at least 10 jewels of one kind in the inventory.', 'Cần ít nhất 10 viên ngọc cùng loại trong túi đồ.'));
      return null;
    }
    const picked = await choose(combineTitle, owned.map(({ name, pieces }) => ({ label: `${name} (${pieces})`, lines: [] })), close);
    if (picked === null) return null;
    const { kind, name, pieces } = owned[picked];
    const sizes = SIZES.filter((size) => size <= pieces);
    const fee = (size: number) => (size / PIECES_PER_LEVEL) * COMBINE_FEE_PER_TEN;
    const sizeIndex = await choose(name, sizes.map((size) => ({
      label: tx(`Combine ${size} (${zen(fee(size))} zen)`, `Gộp ${size} viên (${zen(fee(size))} Zen)`), lines: [],
    })), close);
    if (sizeIndex === null) return null;
    const size = sizes[sizeIndex];
    const sure = await confirm(`${tx(`Combine ${size} x ${name}?`, `Gộp ${size} viên ${name}?`)}\n\n${tx(`Cost: ${zen(fee(size))} zen`, `Phí: ${zen(fee(size))} Zen`)}`);
    return sure ? { Operation: 0, Item: kind.item, MixingStackSize: sizeIndex, UnmixingSourceSlot: 0 } : null;
  }

  const bundles = jewelBundles(items());
  if (bundles.length === 0) {
    message(tx('There is no jewel bundle in the inventory.', 'Trong túi đồ không có bó ngọc nào.'));
    return null;
  }
  const picked = await choose(dismantleTitle, bundles.map(({ kind, pieces }) => ({ label: `${itemName(...kind.single)} x ${pieces}`, lines: [] })), close);
  if (picked === null) return null;
  const { slot, kind, pieces } = bundles[picked];
  const sure = await confirm(`${tx(`Take ${itemName(...kind.single)} x ${pieces} apart?`, `Tách bó ${itemName(...kind.single)} x ${pieces}?`)}\n${
    tx(`It needs ${pieces} free places in the inventory.`, `Cần ${pieces} ô trống trong túi đồ.`)}\n\n${tx(`Cost: ${zen(DISMANTLE_FEE)} zen`, `Phí: ${zen(DISMANTLE_FEE)} Zen`)}`);
  // The bundle may have moved while the question was open.
  const still = items().get(slot);
  if (!sure || !still || !isKind(still, kind.bundle)) return null;
  return { Operation: 1, Item: kind.item, MixingStackSize: pieces / PIECES_PER_LEVEL - 1, UnmixingSourceSlot: slot };
}
