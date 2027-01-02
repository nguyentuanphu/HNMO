// David's window (lucky_item.rml) as the desktop client's CLuckyItemWnd (UI/Inventory/LuckyItemWnd.cpp): the NPC asks
// whether to exchange a ticket for a lucky armor or to refine a lucky armor; the 8 x 4 grid takes one item, the button
// asks and sends ChaosMachineMixRequest. The server's result names the created item; it sends no item list here.

import { localizedTable } from '../i18n.js';
import { BAG, MIX, Storage, isMixStorage } from '../game/inventory.js';
import type { Inventory, Item } from '../game/inventory.js';
import { itemDefinition } from '../game/items.js';
import { loadTooltipData } from '../game/itemTooltip.js';
import { format } from '../game/mixRecipes.js';
import type { Connection } from '../net/connection.js';
import { BUTTONS, ItemWindow, emptyCells } from './itemWindows.js';
import type { ItemWindowModel, ItemWindows, PickedItem } from './itemWindows.js';
import { chooseInGame } from './mixWindow.js';
import { prepareDocument } from './rml.js';

/** NpcWindowResponse of David (579). */
export const LUCKY_ITEM_WINDOW = 0x26;

export const LuckyItemWork = { EXCHANGE: 0, REFINE: 1 } as const;
export type LuckyItemWork = (typeof LuckyItemWork)[keyof typeof LuckyItemWork];

/** The grid's storage, the mix it asks for and the tag of the items it takes, by the work. */
export const LUCKY_ITEM_WORKS: Record<LuckyItemWork, { storage: number; mix: number; tag: string }> = {
  [LuckyItemWork.EXCHANGE]: { storage: 15, mix: 51, tag: 'luckyItemTicket' },
  [LuckyItemWork.REFINE]: { storage: 16, mix: 52, tag: 'luckyItem' },
};

// The desktop's texts (I18N::Game).
const TEXT = localizedTable({
  menu: 'Combine Lucky Item', menuLine: 'Can exchange with a Lucky item or refine it.', close: 'Close',
  exchange: 'Exchange Lucky Item', refine: 'Refine Lucky Item', combining: 'Combining', refining: 'Refining',
  successRate: '%s Success rate: %d%%', hasFailed: '%s has failed..', exchanged: 'Exchange has been made.',
  lacking: 'Items for combination system is lacking.', inappropriate: 'Corresponding item is inappropriate.',
  noSpace: 'Inventory space is insufficient.', notUsable: 'Unequippble items cannot be combined.',
  closeFirst: 'Close inventory after moving your items in the inventory.',
  askExchange: ['Exchange Lucky Item', 'Will be exchanged with an item usable for', 'the player character.', 'Do you want to exchange?'],
  askRefine: ['Refine Lucky Item', 'Do you want to combine your items?'],
});

interface LuckyLine { text: string; color: string; align: string }

const RED = 'rgba(255,0,0,255)', YELLOW = 'rgba(255,255,0,255)', WHITE = 'rgba(255,255,255,255)';
const line = (text = '', color = WHITE, align = 'center'): LuckyLine => ({ text, color, align });

/** The window's text (OpeningProcess): '' is a blank line. */
const LINES: Record<LuckyItemWork, readonly LuckyLine[]> = {
  [LuckyItemWork.EXCHANGE]: [
    line('Place a Ticket item.', RED, 'left'), line(), line(), line('Only a Ticket item can be combined.'),
    line("An item usable for the player character's class"), line('will be created.'), line(), line(),
    line('!! Warning !!', YELLOW), line(), line('If you are a Dark Wizard, exclusive item', RED), line('for Dark Wizard will be created.', RED),
  ],
  [LuckyItemWork.REFINE]: [
    line('Please upload the assembly items.', RED, 'left'), line(), line(), line('You can combine an exclusive Refining Stone'),
    line('by refining the Lucky Item.'), line(), line(), line(), line('Material used for combining will disappear.', RED),
  ],
};

/** The lines below the grid; `rate` is the server's refining rate, null without an armor in the grid. */
export function luckyItemLines(work: LuckyItemWork, rate: number | null, finished: boolean): LuckyLine[] {
  if (finished) return work === LuckyItemWork.EXCHANGE ? [line(), line(TEXT.exchanged)] : [line()];
  const lines = LINES[work].map((entry) => ({ ...entry }));
  if (work === LuckyItemWork.REFINE && rate !== null) lines[1] = line(format(TEXT.successRate, TEXT.refining, rate), WHITE, 'left');
  return lines;
}

export const isLuckyItemFor = (work: LuckyItemWork, item: Pick<Item, 'group' | 'number'>): boolean =>
  itemDefinition(item.group, item.number)?.tags?.includes(LUCKY_ITEM_WORKS[work].tag) ?? false;

interface LuckyItemModel extends ItemWindowModel {
  mix_visible: boolean;
  mix_tooltip: string;
  text_lines: LuckyLine[];
  lucky_item_mix_click: () => void;
}

/** The grid and the text of the window. */
class LuckyItemGrid extends ItemWindow<LuckyItemModel> {
  /** Whether an item may go into the grid now; set by the machine. */
  accepts: (item: Item, fromStorage: number) => boolean = () => false;

  constructor({ inventory, picked, onClose, onMix }: { inventory: Inventory; picked: PickedItem; onClose: () => void; onMix: () => void }) {
    super({
      inventory, picked, documentName: 'lucky_item', grid: MIX, storage: LUCKY_ITEM_WORKS[LuckyItemWork.EXCHANGE].storage,
      model: {
        text_px: 12, title: '', grid_cells: emptyCells(MIX.columns * MIX.rows), window_close: onClose,
        mix_visible: true, mix_tooltip: '', text_lines: [], lucky_item_mix_click: onMix,
      },
    });
  }

  override click(event: MouseEvent): void {
    if (event.target instanceof Element && event.target.closest(`${BUTTONS}, #btn_mix`)) return;
    const source = this.picked.source;
    if (source && !isMixStorage(source.storage) && !this.accepts(source.item, source.storage)) return;
    super.click(event);
  }

  // A right click sends the item back to the bag.
  override rightClick(event: MouseEvent): void {
    if (this.picked.source || this.inventory.pendingMove) return;
    const slot = this.itemAtGridSlot(this.gridSlotAt(this.pointOf(event)));
    const item = slot === null ? undefined : this.items.get(slot);
    if (slot === null || !item) return;
    const target = this.inventory.firstEmptySlot(this.inventory.items, BAG, item);
    if (target !== null) this.inventory.move(this.storageKind, slot, Storage.INVENTORY, target);
  }
}

export interface LuckyItemOptions {
  connection: Pick<Connection, 'send' | 'onPacket'>;
  inventory: Inventory;
  itemWindows: ItemWindows;
  message: (text: string) => void;
  confirm: (text: string) => Promise<boolean>;
  choose?: typeof chooseInGame;
  play?: (id: string) => void;
  /** Loads the item data and the window's document. */
  prepare?: () => Promise<unknown>;
  /** Closes conflicting docked panels before opening David and the inventory. */
  beforeOpen?: () => void;
}

/** David's exchange and refining. */
export class LuckyItemMachine {
  readonly window: LuckyItemGrid;
  work: LuckyItemWork = LuckyItemWork.EXCHANGE;
  /** No further mix until the window is opened again. */
  finished = false;
  /** A request is on its way. */
  private requested = false;
  private asking = false;
  private talking = false;
  private rate: number | null = null;

  constructor(private readonly options: LuckyItemOptions) {
    const { inventory, itemWindows, connection } = options;
    this.window = new LuckyItemGrid({ inventory, picked: itemWindows.picked, onClose: () => itemWindows.closeAll(), onMix: () => { void this.mix(); } });
    this.window.accepts = (item, fromStorage) => fromStorage === Storage.INVENTORY && this.accepts(item);
    itemWindows.dock(this.window, (ended) => (ended ? this.ended() : this.close()), true);
    // While the window is open, a right click on a bag item puts it into the grid.
    const previous = itemWindows.bag.interceptRightClick;
    itemWindows.bag.interceptRightClick = (slot, item) => {
      if (!this.window.isOpen) return previous?.(slot, item) ?? false;
      if (slot >= BAG.firstSlot && !inventory.pendingMove && this.accepts(item)) {
        const target = inventory.firstEmptySlot(inventory.mix, MIX, item);
        if (target !== null) inventory.move(Storage.INVENTORY, slot, this.window.storageKind, target);
      }
      return true;
    };
    inventory.onChange((what) => {
      if (what === 'window') { if (inventory.openWindow === LUCKY_ITEM_WINDOW && !this.window.isOpen) void this.talk(); return; }
      if (!this.window.isOpen) return;
      // The rate belongs to the armor which was in the grid.
      if (inventory.mix.size === 0) this.rate = null;
      this.sync();
    });
    connection.onPacket((bytes) => this.handle(bytes));
  }

  get isOpen(): boolean { return this.window.isOpen; }

  private accepts(item: Item): boolean {
    return !this.finished && !this.requested && this.options.inventory.mix.size === 0 && isLuckyItemFor(this.work, item);
  }

  // ShowLuckyTradeMenuDialog.
  private async talk(): Promise<void> {
    if (this.talking) return;
    this.talking = true;
    try {
      const choice = await (this.options.choose ?? chooseInGame)(TEXT.menu, [
        { label: TEXT.exchange, lines: [TEXT.menuLine] }, { label: TEXT.refine, lines: [] },
      ], TEXT.close);
      if (this.options.inventory.openWindow !== LUCKY_ITEM_WINDOW) return;
      if (choice === null) this.leave();
      else await this.open(choice === 0 ? LuckyItemWork.EXCHANGE : LuckyItemWork.REFINE);
    } finally {
      this.talking = false;
    }
  }

  private leave(): void {
    this.options.connection.send('ClientToServer', 'CraftingDialogCloseRequest', {});
    this.options.inventory.openWindow = null;
  }

  private async open(work: LuckyItemWork): Promise<void> {
    this.options.beforeOpen?.();
    const { itemWindows, inventory } = this.options;
    await (this.options.prepare?.() ?? Promise.all([loadTooltipData(), prepareDocument('lucky_item')]));
    this.work = work;
    this.finished = false;
    this.requested = false;
    this.rate = null;
    inventory.mix.clear();
    this.window.storageKind = LUCKY_ITEM_WORKS[work].storage;
    this.sync();
    const gen = itemWindows.closeGeneration;
    itemWindows.willOpenSecondary?.();
    await itemWindows.bag.open(itemWindows.parent);
    await this.window.open(itemWindows.parent);
    if (gen !== undefined && itemWindows.closeGeneration !== gen) {
      this.window.close();
      itemWindows.bag.close();
      return;
    }
    itemWindows.placeAll();
  }

  /** ClosingProcess: not while an item is in the grid or on the cursor. */
  close(): boolean {
    const { inventory, itemWindows, message } = this.options;
    if (!this.window.isOpen) return true;
    if (this.requested || inventory.mix.size > 0 || itemWindows.picked.source) { message(TEXT.closeFirst); return false; }
    this.leave();
    return this.ended();
  }

  /** The dialog is over, including when the server ended it (hero died): returns what lay in the grid. */
  private ended(): boolean {
    const { inventory } = this.options;
    this.window.close();
    this.finished = false;
    this.requested = false;
    this.rate = null;
    inventory.openWindow = null;
    inventory.mix.clear();
    return true;
  }

  private sync(): void {
    const model = this.window.model, refine = this.work === LuckyItemWork.REFINE;
    model.title = refine ? TEXT.refine : TEXT.exchange;
    model.mix_tooltip = refine ? TEXT.refining : TEXT.combining;
    model.mix_visible = !this.finished && !this.requested;
    model.text_lines = luckyItemLines(this.work, this.rate, this.finished);
    this.window.refresh();
  }

  /** The button (Process_BTN_Action): the checks, the question, the request. */
  async mix(): Promise<void> {
    const { inventory, itemWindows, message, confirm, connection, play } = this.options;
    if (this.finished || this.requested || this.asking || itemWindows.picked.source || inventory.pendingMove) return;
    play?.('SOUND_CLICK01');
    const item = [...inventory.mix.values()][0];
    if (!item) { message(TEXT.lacking); return; }
    if (!isLuckyItemFor(this.work, item)) { message(TEXT.inappropriate); return; }
    if (inventory.firstEmptySlot(inventory.items, BAG, { width: 4, height: 4 } as Item) === null) { message(TEXT.noSpace); return; }
    this.asking = true;
    try {
      if (!(await confirm((this.work === LuckyItemWork.REFINE ? TEXT.askRefine : TEXT.askExchange).join('\n')))) return;
    } finally {
      this.asking = false;
    }
    // Only when nothing changed while asking.
    if (!this.window.isOpen || inventory.pendingMove || itemWindows.picked.source || [...inventory.mix.values()][0] !== item) return;
    this.requested = true;
    connection.send('ClientToServer', 'ChaosMachineMixRequest', { MixType: LUCKY_ITEM_WORKS[this.work].mix, SocketSlot: 0 });
    this.sync();
  }

  private handle(bytes: Uint8Array): void {
    if (!this.window.isOpen || bytes[0] !== 0xc1) return;
    if (bytes[2] === 0x88 && bytes.length >= 12) {
      // ItemCraftingPreviewExtended: the rate which the server will roll for the armor in the grid.
      this.rate = bytes[3] === LUCKY_ITEM_WORKS[LuckyItemWork.REFINE].mix ? bytes[4] : null;
      this.sync();
    } else if (bytes[2] === 0x86 && this.requested) {
      // ItemCraftingResult: the inventory has put a created item into the grid already.
      const { inventory, message, play } = this.options;
      this.requested = false;
      this.rate = null;
      if (bytes[3] === 1) {
        this.finished = true;
        play?.('SOUND_JEWEL01');
      } else if (bytes[3] === 0 && this.work === LuckyItemWork.REFINE) {
        // The armor is lost; no item list tells it.
        this.finished = true;
        inventory.mix.clear();
        message(format(TEXT.hasFailed, TEXT.refining));
      } else {
        message(this.work === LuckyItemWork.REFINE ? TEXT.inappropriate : TEXT.notUsable);
      }
      this.sync();
    }
  }
}
