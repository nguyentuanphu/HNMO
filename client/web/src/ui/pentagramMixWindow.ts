// The pentagram mixes, and the level up and rank up of errtels, in the game's mixing window (mix_inventory.rml): the
// items it takes as pictures in the grid, the chance, the price and the one button. The items stay in the bag; the
// server takes them from there, so the grid only shows them (one picture for each kind, with the number needed).

import { currentLanguage } from '../i18n.js';
import { elementName, hasMixDetails, levelUpCard, mixCard, mixTitle, mixViewOf, rankUpCard } from '../game/pentagram.js';
import type { MixCard, PentagramBagItem, PentagramMix, PentagramState } from '../game/pentagram.js';
import { Inventory, MIX, Storage } from '../game/inventory.js';
import type { Item } from '../game/inventory.js';
import { itemDefinition } from '../game/items.js';
import { showConfirm, showMenu } from './gameDialogs.js';
import { BUTTONS, ItemWindow, emptyCells, formatGold } from './itemWindows.js';
import type { ItemWindows } from './itemWindows.js';
import { emptyMixModel, line } from './mixWindow.js';
import type { MixModel } from './mixWindow.js';
import { prepareDocument } from './rml.js';

const tx = (en: string, vi: string): string => (currentLanguage() === 'vi' ? vi : en);
const PER_PAGE = 5;
/** Names the boxes of this window, so closing it closes them. */
const DIALOG = 'pentagram-mix-dialog';

/** An item which only its picture is needed of. */
export function pictureItem(group: number, number: number): Item {
  const definition = itemDefinition(group, number);
  return {
    group, number, level: 0, durability: 0, luck: false, skill: false, guardian: false, optionLevel: 0, optionType: 0, excellent: 0,
    ancientSet: 0, ancientBonus: 0, harmony: 0, sockets: [], socketBonus: 0, length: 0, width: definition?.width ?? 1, height: definition?.height ?? 1,
  };
}

/** What the player chose in the menu. */
type Work = { kind: 'mix'; mix: number; slot: number } | { kind: 'levelUp' | 'rankUp'; slot: number };

/** The card of a choice as the state offers it now. */
export function cardOf(state: PentagramState, work: Work): MixCard | null {
  if (work.kind === 'mix') {
    const mix = state.mixes?.find((entry) => entry.mix === work.mix && entry.slot === work.slot);
    return mix ? mixCard(state, mix) : null;
  }

  const item = state.items.find((entry) => entry.slot === work.slot);
  if (!item) return null;
  return work.kind === 'levelUp' ? levelUpCard(state, item) : rankUpCard(state, item);
}

class MixGrid extends ItemWindow<MixModel> {
  readonly shown = new Map<number, Item>();
  readonly counts = new Map<number, string>();

  override get items(): Map<number, Item> { return this.shown; }

  /** Puts an item into the first free place of the grid; the count is written on it. */
  add(item: Item, count: string): void {
    const slot = this.inventory.firstEmptySlot(this.shown, MIX, item);
    if (slot === null) return;
    this.shown.set(slot, item);
    this.counts.set(slot, count);
  }

  protected override setRegionCells(grid: typeof MIX, cells: ReturnType<typeof emptyCells>): void {
    cells.forEach((cell, i) => { cell.count = this.counts.get(grid.firstSlot + i) ?? ''; });
    super.setRegionCells(grid, cells);
  }
}

export interface PentagramMixOptions {
  itemWindows: ItemWindows;
  inventory: Inventory;
  state: () => PentagramState | null;
  /** Shows a card as the one the player looks at; it can be confirmed until the state changes it. */
  look: (card: MixCard | null) => void;
  /** Sends the confirmation of the card. */
  confirm: (card: MixCard) => void;
}

export class PentagramMixWindow {
  readonly window: MixGrid;
  private work: Work | null = null;
  private card: MixCard | null = null;
  /** Counts the openings, so a box which was asked for by an earlier one does nothing. */
  private session = 0;

  constructor(private readonly options: PentagramMixOptions) {
    const { itemWindows, inventory } = options;
    const model = emptyMixModel(() => { itemWindows.closeAll(); }, () => { void this.mix(); });
    this.window = new MixGrid({ inventory, picked: itemWindows.picked, documentName: 'mix_inventory', grid: MIX, storage: Storage.CHAOS_MACHINE, model });
    this.window.click = (event) => { this.click(event); };
    this.window.rightClick = () => undefined;
    itemWindows.dock(this.window, () => { this.close(); return true; });
    const previous = itemWindows.bag.interceptRightClick;
    itemWindows.bag.interceptRightClick = (slot, item) => {
      if (!this.window.isOpen) return previous?.(slot, item) ?? false;
      this.choose(slot);
      return true;
    };
    // Another NPC's window takes the same place.
    inventory.onChange((what) => { if (what === 'window' && inventory.openWindow !== null) this.close(); });
  }

  get isOpen(): boolean { return this.window.isOpen; }

  /** Opens the window next to the bag, with the menu of the mixes. */
  async open(): Promise<void> {
    const session = ++this.session;
    const { itemWindows } = this.options;
    await prepareDocument('mix_inventory');
    if (session !== this.session) return;
    const gen = itemWindows.closeGeneration;
    itemWindows.willOpenSecondary();
    await itemWindows.bag.open(itemWindows.parent);
    await this.window.open(itemWindows.parent);
    if (session !== this.session || itemWindows.closeGeneration !== gen) {
      this.window.close();
      itemWindows.bag.close();
      return;
    }
    this.work = null;
    this.refresh();
    itemWindows.placeAll();
    const work = await this.askWork();
    if (session !== this.session || !this.isOpen) return;
    if (!work) { itemWindows.closeAll(); return; }
    this.work = work;
    this.refresh();
  }

  close(): void {
    this.session++;
    this.work = null;
    this.card = null;
    this.options.look(null);
    this.window.close();
  }

  /** Shows the choice as the newest state offers it. */
  refresh(): void {
    if (!this.isOpen) return;
    const state = this.options.state();
    const { window: grid, work } = this;
    this.card = state && work && hasMixDetails(state) ? cardOf(state, work) : null;
    this.options.look(this.card);
    const view = state && this.card ? mixViewOf(state, this.card) : null;
    grid.shown.clear();
    grid.counts.clear();
    const m = grid.model;
const mix = work?.kind === 'mix' ? state?.mixes?.find((entry) => entry.mix === work.mix && entry.slot === work.slot) : undefined;
    m.title = work?.kind === 'rankUp' ? tx('Rank up', 'Nâng bậc') : work?.kind === 'levelUp' ? tx('Level up', 'Nâng cấp') : tx('Pentagram mixes', 'Ghép Ngũ hành');
    m.show_recipe = true;
    m.recipe_ready = !!this.card && !this.card.blocked;
    m.mix_visible = m.recipe_ready;
    m.mix_tooltip = tx('Combining', 'Ghép');
    m.recipe_line1 = mix ? menuLabel(mix) : this.card ? this.card.title : work && work.kind !== 'mix' ? tx('Choose an Errtel of the bag', 'Chọn một Errtel trong túi') : tx('Choose a mix', 'Chọn cách ghép');
    m.show_success_rate = m.show_required_zen = !!view;
    m.source_lines = [];
    m.advice_lines = [];
    if (view && this.card) {
      m.success_rate_text = tx(`Success rate: ${view.successRate / 100}%`, `Tỉ lệ thành công: ${view.successRate / 100}%`);
      m.required_zen_text = tx(`Required zen: ${formatGold(view.zen)}`, `Zen cần: ${formatGold(view.zen)}`);
      for (const slot of [view.subject, view.partner]) {
        const item = slot > 0 ? this.options.inventory.items.get(slot) : undefined;
        if (item) grid.add(item, '');
      }

      if (mix?.pentagram) m.source_lines.push(line(mix.pentagram.name, 'ready'));
      for (const material of view.materials) {
        grid.add(pictureItem(material.group, material.number), material.need > 1 ? String(material.need) : '');
        m.source_lines.push(line(`${material.name} ${material.have}/${material.need}`, material.have >= material.need ? 'ready' : material.have > 0 ? 'partial' : 'missing'));
      }

      const note = this.card.blocked && view.materials.every((material) => material.have >= material.need) ? this.card.blocked : this.card.warning;
      if (note) m.source_lines.push(line(note, 'loss'));
    }

    grid.refresh();
  }

  private click(event: MouseEvent): void {
    if (event.target instanceof Element && event.target.closest(`${BUTTONS}, #btn_mix`)) return;
    const picked = this.options.itemWindows.picked;
    const source = picked.source;
    if (source) {
      if (source.storage !== Storage.INVENTORY) return;
      picked.drop();
      this.options.itemWindows.refresh();
      this.choose(source.slot);
      return;
    }

    // A click on the empty grid asks again: which errtel, or which mix.
    void this.ask();
  }

  private async ask(): Promise<void> {
    const session = this.session;
    const work = this.work && this.work.kind !== 'mix' ? await this.askErrtel(this.work.kind) : await this.askWork();
    if (session !== this.session || !this.isOpen || !work) return;
    this.work = work;
    this.refresh();
  }

  /** Takes an errtel of the bag for the level up or rank up which is open. */
  private choose(slot: number): void {
    const item = this.options.state()?.items.find((entry) => entry.slot === slot);
    if (!item?.errtel || !this.work || this.work.kind === 'mix') return;
    this.work = { kind: this.work.kind, slot };
    this.refresh();
  }

  private async askWork(): Promise<Work | null> {
    const state = this.options.state();
    if (!state || !hasMixDetails(state)) return null;
    const mixes = state.mixes ?? [];
    const labels = [tx('Level up an Errtel', 'Nâng cấp Errtel'), tx('Rank up an Errtel', 'Nâng bậc Errtel'), ...mixes.map(menuLabel)];
    const index = await this.menu(tx('Select method of combination', 'Chọn cách ghép'), labels);
    if (index === null) return null;
    const mix = mixes[index - 2];
    if (mix) return { kind: 'mix', mix: mix.mix, slot: mix.slot };
    const kind = index === 0 ? 'levelUp' : 'rankUp';
    return (await this.askErrtel(kind)) ?? { kind, slot: 0 };
  }

  private async askErrtel(kind: 'levelUp' | 'rankUp'): Promise<Work | null> {
    const items = this.options.state()?.items.filter((item) => item.errtel && item[kind]) ?? [];
    if (items.length === 0) {
      await showConfirm({ tag: DIALOG, lines: [kind === 'levelUp' ? tx('No Errtel in your bag can be levelled up.', 'Trong túi không có Errtel nào nâng cấp được.') : tx('No Errtel in your bag can be ranked up.', 'Trong túi không có Errtel nào nâng bậc được.')] });
      return null;
    }

    const index = await this.menu(kind === 'levelUp' ? tx('Level up an Errtel', 'Nâng cấp Errtel') : tx('Rank up an Errtel', 'Nâng bậc Errtel'), items.map(errtelLabel));
    const item = index === null ? undefined : items[index];
    return item ? { kind, slot: item.slot } : null;
  }

  private menu(title: string, labels: string[]): Promise<number | null> { return pagedMenu(title, labels, DIALOG); }

  private async mix(): Promise<void> {
    const card = this.card;
    if (!card || card.blocked) return;
    const session = this.session;
    const answer = await showConfirm({
      tag: DIALOG, title: card.title, severity: 'warning', showCancel: true,
      lines: [tx('Do you want to combine your items?', 'Bạn có muốn ghép không?'), ...(card.warning ? [card.warning] : [])],
      primaryLabel: tx('OK', 'Đồng ý'), cancelLabel: tx('Cancel', 'Hủy'),
    });
    if (answer.button === 'primary' && session === this.session) this.options.confirm(card);
  }
}

/** A mix in the menu, short enough for its button; the window then names the pentagram and shows its picture. */
export function menuLabel(mix: PentagramMix): string {
  return mix.pentagram ? tx(`Break down (${elementName(mix.pentagram.element)})`, `Phân rã (${elementName(mix.pentagram.element)})`) : mixTitle(mix);
}

/** An errtel of the bag in a menu: its element, rank and levels. */
export function errtelLabel(item: PentagramBagItem): string {
  const options = item.errtel?.options ?? [];
  return `Errtel ${elementName(item.element)} ${tx('R', 'B')}${options.length} ${options.map((option) => `+${option.level}`).join(' ')}`;
}

/** The game's menu with a page for each five choices; the index chosen, or null. */
export async function pagedMenu(title: string, labels: string[], tag: string): Promise<number | null> {
  for (let from = 0; ;) {
    const page = labels.slice(from, from + PER_PAGE);
    const more = labels.length > PER_PAGE;
    const buttons = [...page.map((label) => ({ label })), ...(more ? [{ label: tx('More…', 'Xem thêm…') }] : []), { label: tx('Close', 'Đóng'), compact: true }];
    const index = await showMenu({ title, highlightTitle: true, tag, buttons });
    if (index === null) return null;
    if (index < page.length) return from + index;
    from = from + PER_PAGE < labels.length ? from + PER_PAGE : 0;
  }
}
