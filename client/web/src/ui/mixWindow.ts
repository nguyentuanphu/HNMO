// The chaos machine (mix_inventory.rml) as the desktop client's CMixInventory (UI/Inventory/MixInventory.cpp) and
// its packet handlers (WSclient.cpp ReceiveTalk, ReceiveMixExtended, ReceiveTradeInventoryExtended): talking to the
// Chaos Goblin (and the other mix NPCs) opens the 8 x 4 mix grid next to the inventory; items move in and out like
// in the vault (ItemMoveRequestExtended to the mix storage); the window shows which recipe the items make
// (game/mixRecipes.ts, the desktop's MixMgr), its success rate and zen, the ingredients; the mix button asks and
// sends ChaosMachineMixRequest with the recipe's mix id; the result fills the grid again.

import { BAG, MIX, NpcWindow, Storage, isMixStorage } from '../game/inventory.js';
import type { Inventory, Item } from '../game/inventory.js';
import { loadTooltipData, socketOptionText } from '../game/itemTooltip.js';
import type { TooltipCharacter } from '../game/itemTooltip.js';
import { loadItemValueData } from '../game/itemValue.js';
import { MIX_STORAGE, MixRecipes, MixType, SourceStatus, format, loadMixRecipes, mixItemsOf, mixRequest, recipeName, recipeText } from '../game/mixRecipes.js';
import type { MixItem, MixPreview } from '../game/mixRecipes.js';
import { healPetAtTrainer } from '../game/petHealing.js';
import { SocketChoice, seedOfSphere } from '../game/socketChoice.js';
import type { SocketProblem } from '../game/socketChoice.js';
import type { Connection } from '../net/connection.js';
import { BUTTONS, ItemWindow, emptyCells, formatGold } from './itemWindows.js';
import { prepareDocument } from './rml.js';
import { currentLanguage, localizedTable } from '../i18n.js';
import { showMenu } from './gameDialogs.js';
import type { ItemWindowModel, ItemWindows, PickedItem } from './itemWindows.js';

/** CMixInventory::MIX_STATE. */
export const MixState = { READY: 0, REQUESTED: 1, FINISHED: 2 } as const;
export type MixState = (typeof MixState)[keyof typeof MixState];

// The desktop's texts (I18N::Game).
const TEXT = localizedTable({
  chaos: 'Chaos', regular: 'Regular Combination', chaosWeapon: 'Chaos Weapon Combination', itemOption: 'Item option combination',
  store: 'Store', resurrectSpirit: 'Resurrect spirit', refine: 'Refine', restore: 'Restore', chaosCard: 'Chaos card combination',
  cherry: 'Spirit of Cherry Blossoms', extraction: 'Extraction', assembly: 'Assembly', application: 'Application', destruction: 'Destruction',
  combining: 'Combining', resurrection: 'Resurrection', resurrecting: 'Item resurrection', refining: 'Refining', restoring: 'Restoring',
  taxRate: 'Tax rate: %d%% (changed in real-time)', successRate: '%s Success rate: %d%%', requiredZen: 'Required zen: %s(%s)',
  requiredZenPotion: 'Required zen for potion: %s(%s)', prediction: 'Assembly prediction: %s', upload: 'Please upload the assembly items.',
  improper: 'Improper items for combination', inappropriate: 'Item inappropriate for %s', add380: 'Add 380 item option',
  notEnoughZen: 'Not enough Zen to combine items', lackOf: 'You are lack of %s items.', fromLevel: 'from above the level %d, %s enabled and on.',
  organize: 'Combine items after organizing your inventory.', talismans: 'You cannot use the Talisman of Chaos Assembly and Talisman of Luck together.',
  wantToCombine: 'Do you want to combine your items?', closeFirst: 'Close inventory after moving your items in the inventory.',
  succeeded: 'Chaos combination has succeeded', failed: 'Chaos combination has failed', wasSuccessful: '%s was successful.',
  hasFailed: '%s has failed..', hasFailed2112: '%s has failed.', chaosCardOperation: 'Chaos card combination',
  cherryOperation: 'Cherry blossom branch assembly', level10: 'Must be over level 10 to combine the invitation to Devil Square.',
  level15: 'Must be over level 15 to combine a Cloak of Invisibility.', resurrectionFailed: 'Resurrection failed.',
  trainer: 'Trainer', restoreLife: 'Restore life (durability)', loseLife: 'The life of the worn Dark Horse or Dark Raven', reviveDead: 'A pet which has lost all its life',
  selectMethod: 'Select method of combination', regularLines: ["Wings(7 types), Fruit, Devil's Invitation", 'Dinorant, +10, +15 items, Cloak of Invisibility', "Fenrir's Horn, Scroll of Blood, Condor's Feather"],
  chaosWeaponLines: ['Chaos Dragon Axe, Chaos Lightning Staff', 'Chaos Nature Bow'], close: 'Close',
  warning: '!! Warning !!', refinery: 'Refinery has started. Refinery is a part of process to change the item to Refining Stone to be reinforced. Refined item will be disapper, make sure to check the item.',
  refineItem: 'Refine the item to create', refiningStone: 'the Refining Stone.', forOnly: '%s for only %s', weaponsOrShields: 'Weapons or shields',
  allowed: 'Allowed', disappear: 'Item will disappear when failed.',
  restoration: ['Restoration is deleting the', 'reinforcement option', 'of the weapons.', 'For restoring reinforced item,', 'reinforcement option has to be', 'deleted through restoration.'],
  elpis: ['Getting through refining process', 'of Jewel of Harmony, orignal', 'gemstone will give more power.'],
  onceAtATime: 'Combinations can be used once at a time', space2x4: 'More than 2 X 4 space in inventory is needed.',
  specialItems: 'You can achieve special items with combinations.', golden255: '255 Golden Cherry Blossom Branches',
  sameCherry: 'Only the same type of Cherry Blossoms branches can be uploaded.', selectApplicable: 'Select applicable socket',
  selectDestructible: 'Select destructible socket', castleSenior: ['Brave one,', 'now you have become', 'a lord of the castle.', 'May the blessings', 'of the guardian', 'be upon you.'],
});

// Why no socket request may be sent (CMixInventory::PrepareSocketMix).
const SOCKET_PROBLEMS: Record<SocketProblem, string> = localizedTable({
  sameSphere: 'You cannot apply the same type of Sphere.', selectSocket: 'You must select the socket.',
  alreadyApplied: "It's already applied on the character.", selectDestructible: 'You must select the destructible socket.',
  nothingToDestroy: 'There are no destructible seed spheres.',
});
const isSocketMix = (type: MixType): boolean => type === MixType.ATTACH_SOCKET || type === MixType.DETACH_SOCKET;

// The window's title (the former RenderFrame() title switch) and the mix button's tooltip.
const mixTitle = (type: MixType): string => ([TEXT.regular, TEXT.chaosWeapon, TEXT.itemOption, TEXT.store, TEXT.resurrectSpirit, TEXT.refine,
  TEXT.restore, TEXT.refine, TEXT.chaosCard, TEXT.cherry, TEXT.extraction, TEXT.assembly, TEXT.application, TEXT.destruction][type] ?? TEXT.chaos);
const mixTooltip = (type: MixType): string => ({
  [MixType.TRAINER]: TEXT.resurrection, [MixType.OSBOURNE]: TEXT.refine, [MixType.JERRIDON]: TEXT.restore, [MixType.ELPIS]: TEXT.refine,
  [MixType.EXTRACT_SEED]: TEXT.extraction, [MixType.SEED_SPHERE]: TEXT.assembly, [MixType.ATTACH_SOCKET]: TEXT.application,
  [MixType.DETACH_SOCKET]: TEXT.destruction,
} as Partial<Record<MixType, string>>)[type] ?? TEXT.combining;
const GOBLIN: MixType[] = [MixType.GOBLIN_NORMAL, MixType.GOBLIN_CHAOSITEM, MixType.GOBLIN_ADD380];
const SHOWS_SUCCESS: MixType[] = [...GOBLIN, MixType.OSBOURNE, MixType.ELPIS, MixType.TRAINER, MixType.EXTRACT_SEED, MixType.SEED_SPHERE];
const SHOWS_ZEN: MixType[] = [...GOBLIN, MixType.CASTLE_SENIOR, MixType.TRAINER, MixType.JERRIDON, MixType.EXTRACT_SEED, MixType.SEED_SPHERE,
  MixType.ATTACH_SOCKET, MixType.DETACH_SOCKET];

/** The NPC windows (NpcWindowResponse) that open the mix window the same way (ReceiveTalk) and their mix types. */
export const MIX_NPC_WINDOWS: Partial<Record<number, MixType>> = {
  [NpcWindow.CHAOS_MACHINE]: MixType.GOBLIN_NORMAL,
  0x07: MixType.TRAINER,
  0x11: MixType.ELPIS,
  0x12: MixType.OSBOURNE,
  0x13: MixType.JERRIDON,
  0x15: MixType.CHAOS_CARD,
  0x16: MixType.CHERRYBLOSSOM,
  0x17: MixType.EXTRACT_SEED,
  0x18: MixType.ATTACH_SOCKET,
};

// A line of the window's lists (MixInventoryRmlModel::MixLine).
export interface MixLine { text: string; kind: string; row: number; align_left: boolean; fit: number }

// mix_inventory.rml's data model (MixInventoryRmlModel).
export interface MixModel extends ItemWindowModel {
  mix_visible: boolean; mix_locked: boolean; mix_tooltip: string;
  show_tax_rate: boolean; tax_rate_text: string; tax_rate_fit: number;
  show_recipe: boolean; recipe_line1: string; recipe_line2: string; show_recipe_line2: boolean; recipe_ready: boolean;
  show_success_rate: boolean; success_rate_text: string; success_boosted: boolean;
  show_required_zen: boolean; required_zen_text: string;
  show_prediction: boolean; prediction_text: string;
  source_lines: MixLine[]; status_lines: MixLine[]; advice_lines: MixLine[]; description_lines: MixLine[]; descriptions_lowered: boolean;
  show_socket_prompt: boolean; socket_prompt_text: string; show_socket_list: boolean; socket_lines: { text: string; index: number; selected: boolean }[];
  mix_inventory_mix_click: () => void; mix_inventory_select_socket: (index: number) => void;
}

/** The zen a mix costs with the castle's tax. The server takes the tax only at the Chaos Goblin. */
export const mixPriceWithTax = (zen: number, tax: number, type: MixType): number =>
  GOBLIN.includes(type) ? zen + Math.floor((zen * tax) / 100) : zen;

// RenderText() shrinks a line to its box: the factor for a bold line of the window's text in a box of reference px.
let measure: CanvasRenderingContext2D | null = null;
function fitScale(text: string, box: number): number {
  measure ??= document.createElement('canvas').getContext('2d');
  if (!measure || !text) return 1;
  measure.font = 'bold 12px sans-serif';
  const width = measure.measureText(text).width;
  return width <= box ? 1 : Math.max(box / width, 0.55);
}

export const line = (text: string, kind: string, row = 0, alignLeft = false, box = 0): MixLine =>
  ({ text, kind, row, align_left: alignLeft, fit: box ? fitScale(text, box) : 1 });

/** The window's data model before anything is in the grid. */
export const emptyMixModel = (onClose: () => void, onMix: () => void): MixModel => ({
  text_px: 12, title: TEXT.chaos, grid_cells: emptyCells(MIX.columns * MIX.rows), window_close: onClose,
  mix_visible: true, mix_locked: false, mix_tooltip: TEXT.combining,
  show_tax_rate: false, tax_rate_text: '', tax_rate_fit: 1,
  show_recipe: true, recipe_line1: '', recipe_line2: '', show_recipe_line2: false, recipe_ready: false,
  show_success_rate: false, success_rate_text: '', success_boosted: false, show_required_zen: false, required_zen_text: '',
  show_prediction: false, prediction_text: '', source_lines: [], status_lines: [], advice_lines: [], description_lines: [],
  descriptions_lowered: false, show_socket_prompt: false, socket_prompt_text: '', show_socket_list: false, socket_lines: [],
  mix_inventory_mix_click: (() => {
    let lastClick = 0;
    return () => {
      const now = Date.now();
      if (now - lastClick < 500) return;
      lastClick = now;
      onMix();
    };
  })(), mix_inventory_select_socket: () => undefined,
});

/** The mix window: the grid, the recipe text, the mix button. */
export class MixWindow extends ItemWindow<MixModel> {
  mixType: MixType = MixType.GOBLIN_NORMAL;
  state: MixState = MixState.READY;
  /** The chaos machine's tax rate (CastleSiegeTaxRateNotification, g_nChaosTaxRate). */
  taxRate = 0;
  /** Crywolf's bonus to the success rate (CrywolfBenefitPlusChaosRate). */
  plusChaosRate = 0;
  /** The recipes of each mix type (loaded with the window). */
  recipesByType: MixRecipes[] = [];
  /** The grid's items as the recipes see them (CheckMixInventory), and whether the grid is empty (IsMixInit). */
  mixItems: MixItem[] = [];
  mixInit = true;
  /** The server's rate and price, for the items which were in the grid when they came. */
  private preview: { value: MixPreview; items: string } | null = null;
  /** Whether the shown rate and price are the server's; its rate already has every bonus. */
  fromServer = false;
  /** The socket the player chose for a seed sphere (CMixInventory::m_SocketSelection). */
  readonly socketChoice = new SocketChoice();
  /** The hero, for the socket options which grow with the level, life or mana. */
  character: () => TooltipCharacter | null = () => null;
  /** A bag item may go into the grid (AcceptsHeldItem); set by the machine. */
  accepts: (item: Item, fromStorage: number) => boolean = () => false;

  constructor({ inventory, picked, onClose, onMix }: { inventory: Inventory; picked: PickedItem; onClose: () => void; onMix: () => void }) {
    let self: MixWindow | null = null;
    // The button isn't there once the mix finished (RenderFrame()'s early return); defense in depth as on the desktop.
    const model = emptyMixModel(onClose, () => { if (self?.state !== MixState.FINISHED) onMix(); });
    model.mix_inventory_select_socket = (index) => { if (self?.state === MixState.READY && self.socketChoice.select(index)) self.updateModel(); };
    super({ inventory, picked, documentName: 'mix_inventory', grid: MIX, storage: Storage.CHAOS_MACHINE, model });
    self = this;
  }

  get recipes(): MixRecipes | null { return this.recipesByType[this.mixType] ?? null; }

  /** CheckMixInventory: what the grid's items make. */
  check(): void {
    const recipes = this.recipes;
    if (!recipes) return;
    this.mixItems = mixItemsOf([...this.items.entries()].sort(([a], [b]) => a - b).map(([, item]) => item));
    this.mixInit = this.mixItems.length === 0;
    recipes.checkRecipe(this.mixItems);
    this.fromServer = recipes.useServerPreview(this.preview?.items === this.itemsKey() ? this.preview.value : null);
    recipes.checkSimilarity(this.mixItems);
    this.socketChoice.update(this.mixType, isSocketMix(this.mixType) ? recipes.firstItemSockets : []);
  }

  private itemsKey(): string { return JSON.stringify([...this.items.entries()].sort(([a], [b]) => a - b)); }

  /** Keeps the server's rate and price for the items which are in the grid now. */
  setPreview(value: MixPreview): void { this.preview = { value, items: this.itemsKey() }; }

  /** What keeps a seed sphere from being attached or destroyed; null when the request may be sent. */
  socketProblem(): SocketProblem | null {
    if (this.mixType === MixType.DETACH_SOCKET) return this.socketChoice.problemOfDestroying();
    if (this.mixType !== MixType.ATTACH_SOCKET) return null;
    const seeds = [...this.items.values()].map((item) => seedOfSphere(item.group, item.number, item.level));
    return this.socketChoice.problemOfAttaching(seeds.find((seed) => seed !== null) ?? null);
  }

  isMixSource(item: Item): boolean {
    return this.recipes?.isMixSource(item, this.mixType, this.mixItems) ?? false;
  }

  // Items from the grid always move; a bag item only while the machine is ready and it's a source of a recipe.
  override click(event: MouseEvent): void {
    if (event.target instanceof Element && event.target.closest(`${BUTTONS}, #btn_mix, #socket_list`)) return;
    if (this.state === MixState.REQUESTED) return;
    const source = this.picked.source;
    if (source && !isMixStorage(source.storage) && !this.accepts(source.item, source.storage)) return;
    super.click(event);
  }

  // A right click sends a grid item back to the bag (ProcessMixItemAutoMoveToInventory), only while ready.
  override rightClick(event: MouseEvent): void {
    if (this.picked.source || this.inventory.pendingMove || this.state !== MixState.READY) return;
    const slot = this.itemAtGridSlot(this.gridSlotAt(this.pointOf(event)));
    const item = slot === null ? undefined : this.items.get(slot);
    if (slot === null || !item) return;
    const target = this.inventory.firstEmptySlot(this.inventory.items, BAG, item);
    if (target !== null) this.inventory.move(this.storageKind, slot, Storage.INVENTORY, target);
  }

  override updateModel(): void {
    const m = this.model;
    this.check();
    const recipes = this.recipes;
    const type = this.mixType;
    m.title = mixTitle(type);
    m.mix_tooltip = mixTooltip(type);
    m.mix_visible = this.state !== MixState.FINISHED;
    m.mix_locked = this.state === MixState.REQUESTED;
    m.show_tax_rate = GOBLIN.includes(type);
    m.tax_rate_text = format(TEXT.taxRate, this.taxRate);
    m.tax_rate_fit = fitScale(m.tax_rate_text, 160);
    m.show_recipe = this.state !== MixState.FINISHED;
    const ready = recipes?.readyToMix ?? false;
    m.recipe_ready = ready;
    // GetCurRecipeName: the recipe, or why the items make none.
    const current = recipes?.current ?? null;
    if (current && current.mixOption === 'C') m.recipe_line1 = TEXT.add380;
    else if (current) m.recipe_line1 = recipeName(current);
    else if (type === MixType.TRAINER) m.recipe_line1 = format(TEXT.inappropriate, TEXT.resurrecting);
    else if (type === MixType.OSBOURNE || type === MixType.ELPIS) m.recipe_line1 = format(TEXT.inappropriate, TEXT.refining);
    else if (type === MixType.JERRIDON) m.recipe_line1 = format(TEXT.inappropriate, TEXT.restoring);
    else m.recipe_line1 = TEXT.improper;
    m.show_recipe_line2 = false;
    m.recipe_line2 = '';
    const rawRate = recipes?.successRate ?? 0;
    const rate = Number.isFinite(rawRate) ? Math.max(0, Math.min(100, Math.round(rawRate))) : 0;
    m.show_success_rate = SHOWS_SUCCESS.includes(type);
    m.success_boosted = ready && this.plusChaosRate > 0 && current?.mixOption === 'F';
    if (m.success_boosted && !this.fromServer) m.success_rate_text = `${format(TEXT.successRate, TEXT.combining, rate)} + ${this.plusChaosRate}%`;
    else if (type === MixType.TRAINER) m.success_rate_text = format(TEXT.successRate, TEXT.resurrecting, rate);
    else if (type === MixType.OSBOURNE || type === MixType.ELPIS) m.success_rate_text = format(TEXT.successRate, TEXT.refining, rate);
    else m.success_rate_text = format(TEXT.successRate, TEXT.combining, rate);
    const zen = recipes?.requiredZen ?? 0;
    m.show_required_zen = SHOWS_ZEN.includes(type);
    m.required_zen_text = format(ready && current?.zenType === 'C' ? TEXT.requiredZenPotion : TEXT.requiredZen,
      formatGold(mixPriceWithTax(zen, this.taxRate, type)), formatGold(zen));

    // The prediction, the most similar recipe's ingredients, or what's wrong.
    const sources: MixLine[] = [], status: MixLine[] = [], advice: MixLine[] = [];
    const similar = recipes?.mostSimilar ?? null;
    m.show_prediction = false;
    if (recipes && similar) {
      if (!ready) { m.show_prediction = true; m.prediction_text = format(TEXT.prediction, similar.mixOption === 'C' ? TEXT.add380 : recipeName(similar)); }
      for (let i = 0; i < 8; i++) {
        const source = recipes.sourceName(i, this.mixItems, this.mixInit);
        if (source.status === SourceStatus.ERROR) break;
        sources.push(line(source.text, source.status === SourceStatus.NO ? 'missing' : source.status === SourceStatus.PARTIALLY ? 'partial' : 'ready', 0, false, 156));
      }
    } else if (this.mixInit) status.push(line(TEXT.upload, 'missing', 0, false, 156));
    else { status.push(line(format(TEXT.prediction, ' '), 'missing', 0, false, 156)); status.push(line(TEXT.improper, 'missing', 0, false, 156)); }
    // The recipe's description when ready, else the advice of the most similar one.
    const texts = ready ? current?.descriptions : similar?.advice;
    for (const id of texts ?? []) if (id > 0) advice.push(line(recipeText(id), 'missing', 0, false, 156));
    m.source_lines = sources;
    m.status_lines = status;
    m.advice_lines = advice;

    // RenderMixDescriptions(): the mix type's own instructions.
    const descriptions: MixLine[] = [];
    const describe = (text: string, kind: string, row: number, left = false) => descriptions.push(line(text, kind, row, left, left ? 180 : 160));
    m.descriptions_lowered = type === MixType.CASTLE_SENIOR;
    if (type === MixType.CASTLE_SENIOR) TEXT.castleSenior.forEach((text, i) => describe(text, 'dim', i));
    else if (type === MixType.OSBOURNE) {
      describe(TEXT.refineItem, 'normal', 0); describe(TEXT.refiningStone, 'normal', 1);
      describe(format(TEXT.forOnly, TEXT.refining, TEXT.weaponsOrShields), 'normal', 2); describe(TEXT.allowed, 'normal', 3); describe(TEXT.disappear, 'loss', 4);
    } else if (type === MixType.JERRIDON) TEXT.restoration.forEach((text, i) => describe(text, 'normal', i));
    else if (type === MixType.ELPIS) TEXT.elpis.forEach((text, i) => describe(text, 'normal', i));
    else if (type === MixType.CHAOS_CARD) {
      describe(TEXT.warning, 'warning', 4); describe(TEXT.onceAtATime, 'normal', 6, true); describe(TEXT.space2x4, 'normal', 7, true); describe(TEXT.specialItems, 'normal', 8, true);
    } else if (type === MixType.CHERRYBLOSSOM) {
      describe(TEXT.warning, 'warning', 0); describe(TEXT.golden255, 'normal', 2, true); describe(TEXT.sameCherry, 'normal', 3, true); describe(TEXT.space2x4, 'normal', 4, true);
    }
    m.description_lines = descriptions;
    m.show_socket_prompt = isSocketMix(type);
    m.show_socket_list = m.show_socket_prompt;
    m.socket_lines = this.socketChoice.sockets.map((socket, index) => ({
      text: `${index + 1}: ${socketOptionText(socket, this.character())}`, index, selected: index === this.socketChoice.selected,
    }));
    m.socket_prompt_text = type === MixType.ATTACH_SOCKET ? TEXT.selectApplicable : TEXT.selectDestructible;
  }
}

/**
 * ShowChaosMixMenuDialog: the desktop's generic_menu_dialog.rml laid out like its chaos-mix box: the
 * highlighted title, each recipe's lines above its button, and Close. The index chosen, null for Close.
 */
export function chooseInGame(title: string, options: { label: string; lines: readonly string[] }[], closeLabel: string): Promise<number | null> {
  return showMenu({
    kind: 'chaos-mix', title, highlightTitle: true, tag: 'mix-method-dialog',
    buttons: [...options.map((option) => ({ label: option.label, lines: option.lines })), { label: closeLabel, compact: true }],
  });
}

export interface ChaosMachineOptions {
  connection: Connection;
  inventory: Inventory;
  itemWindows: ItemWindows;
  /** A line for the chat (the desktop's system log). */
  message: (text: string) => void;
  /** A yes / no question (the mix confirmation, the refinery warning). */
  confirm: (text: string) => Promise<boolean>;
  /** The hero's level (the recipes' required level). */
  level: () => number;
  /** The hero for the socket options' values. */
  character?: () => TooltipCharacter | null;
  /** Plays one of the game's sounds by its id (SOUND_MIX01, …). */
  play?: (id: string) => void;
  /** Closes conflicting docked panels before opening mix and inventory. */
  beforeOpen?: () => void;
}

const u8 = (bytes: Uint8Array, at: number): number => bytes[at] ?? 0;

/** The mix NPCs' windows and their packets. */
export class ChaosMachine {
  readonly window: MixWindow;
  private readonly options: ChaosMachineOptions;

  constructor(options: ChaosMachineOptions) {
    this.options = options;
    const { inventory, itemWindows, connection } = options;
    this.window = new MixWindow({
      inventory, picked: itemWindows.picked, onClose: () => itemWindows.closeAll(), onMix: () => { void this.mix(); },
    });
    if (options.character) this.window.character = options.character;
    this.window.accepts = (item, fromStorage) => fromStorage === Storage.INVENTORY && this.window.state === MixState.READY && this.window.isMixSource(item);
    itemWindows.dock(this.window, (ended) => (ended ? this.ended() : this.close()), true);
    // While the machine is open, a right click on a bag item puts it into the grid (ProcessMyInvenItemAutoMove).
    const previous = itemWindows.bag.interceptRightClick;
    itemWindows.bag.interceptRightClick = (slot, item) => {
      if (!this.window.isOpen) return previous?.(slot, item) ?? false;
      if (slot >= BAG.firstSlot && this.window.state === MixState.READY && this.window.isMixSource(item)) {
        const target = inventory.firstEmptySlot(inventory.mix, MIX, item);
        if (target !== null) inventory.move(Storage.INVENTORY, slot, this.window.storageKind, target);
      }
      return true;
    };
    inventory.onChange((what) => {
      if (what !== 'window') return;
      const type = inventory.openWindow === null ? undefined : MIX_NPC_WINDOWS[inventory.openWindow];
      if (type !== undefined && !this.window.isOpen) void this.talk(inventory.openWindow!, type);
    });
    connection.onPacket((bytes) => this.handle(bytes));
  }

  get isOpen(): boolean { return this.window.isOpen; }

  // ReceiveTalk: the refinery asks first; the Chaos Goblin's window opens with the method menu.
  private async talk(npcWindow: number, type: MixType): Promise<void> {
    const { inventory, connection } = this.options;
    if (npcWindow === 0x12 && !(await this.options.confirm(`${TEXT.warning}\n\n${TEXT.refinery}`))) {
      connection.send('ClientToServer', 'CloseNpcRequest', {});
      inventory.openWindow = null;
      return;
    }
    if (npcWindow === 0x07) {
      // ShowTrainerMenuDialog: heal a living pet, or bring one back in the mix window.
      const choice = await chooseInGame(TEXT.trainer, [
        { label: TEXT.restoreLife, lines: [TEXT.loseLife] },
        { label: TEXT.resurrectSpirit, lines: [TEXT.reviveDead] },
      ], TEXT.close);
      if (choice !== 1) {
        if (choice === 0) {
          await loadItemValueData();
          await healPetAtTrainer({
            items: inventory.items, money: () => inventory.money, choose: chooseInGame,
            send: (name, fields) => connection.send('ClientToServer', name, fields), onPacket: (listener) => connection.onPacket(listener),
          });
        }
        connection.send('ClientToServer', 'CloseNpcRequest', {});
        inventory.openWindow = null;
        return;
      }
    }
    if (npcWindow === 0x17) {
      const choice = await chooseInGame('Seed Master', [
        { label: 'Seed Extraction', lines: ['Extract a seed from an excellent/ancient item.'] },
        { label: 'Seed Sphere Assembly', lines: ['Combine a Seed and a Sphere into a Seed Sphere.'] },
      ], TEXT.close);
      if (choice === null) {
        connection.send('ClientToServer', 'CloseNpcRequest', {});
        inventory.openWindow = null;
        return;
      }
      await this.open(choice === 0 ? MixType.EXTRACT_SEED : MixType.SEED_SPHERE);
      return;
    }
    if (npcWindow === 0x18) {
      const choice = await chooseInGame('Seed Researcher', [
        { label: 'Attach Seed Sphere', lines: ['Mount a Seed Sphere onto a socket item.'] },
        { label: 'Destroy Seed Sphere', lines: ['Remove a Seed Sphere from a socket item.'] },
      ], TEXT.close);
      if (choice === null) {
        connection.send('ClientToServer', 'CloseNpcRequest', {});
        inventory.openWindow = null;
        return;
      }
      await this.open(choice === 0 ? MixType.ATTACH_SOCKET : MixType.DETACH_SOCKET);
      return;
    }
    await this.open(type);
  }

  /** Shows the mix window of a mix type next to the inventory (OpeningProcess). */
  async open(type: MixType): Promise<void> {
    this.options.beforeOpen?.();
    const { itemWindows, connection } = this.options;
    const [recipes] = await Promise.all([loadMixRecipes(), loadTooltipData(), loadItemValueData(), prepareDocument('mix_inventory')]);
    this.window.recipesByType = recipes.map((list) => new MixRecipes(list));
    this.window.mixType = type;
    this.window.storageKind = MIX_STORAGE[type];
    this.window.plusChaosRate = 0;
    connection.send('ClientToServer', 'CrywolfChaosRateBenefitRequest', {});
    this.window.state = MixState.READY;
    const gen = itemWindows.closeGeneration;
    itemWindows.willOpenSecondary();
    await itemWindows.bag.open(itemWindows.parent);
    await this.window.open(itemWindows.parent);
    if (itemWindows.closeGeneration !== gen) {
      this.window.close();
      itemWindows.bag.close();
      return;
    }
    itemWindows.placeAll();
    if (type !== MixType.GOBLIN_NORMAL) return;
    // ShowChaosMixMenuDialog: regular, chaos weapon or item option combination; Close closes the machine.
    const choice = await chooseInGame(TEXT.selectMethod, [
      { label: TEXT.regular, lines: TEXT.regularLines }, { label: TEXT.chaosWeapon, lines: TEXT.chaosWeaponLines },
      { label: TEXT.itemOption, lines: [TEXT.add380] },
    ], TEXT.close);
    if (!this.window.isOpen) return;
    if (choice === null) { itemWindows.closeAll(); return; }
    this.window.mixType = GOBLIN[choice];
    itemWindows.refresh();
  }

  /** ClosingProcess: not while items are in the grid or on the cursor; tells the server the window closed. */
  close(): boolean {
    const { inventory, itemWindows, connection, message } = this.options;
    if (!this.window.isOpen) return true;
    if (inventory.mix.size > 0 || itemWindows.picked.source) { message(TEXT.closeFirst); return false; }
    if (this.window.mixType === MixType.TRAINER) connection.send('ClientToServer', 'CloseNpcRequest', {});
    else connection.send('ClientToServer', 'CraftingDialogCloseRequest', {});
    return this.ended();
  }

  private confirming = false;
  private noAnswerTimer: ReturnType<typeof setTimeout> | null = null;

  private clearNoAnswerTimer(): void {
    if (this.noAnswerTimer !== null) { clearTimeout(this.noAnswerTimer); this.noAnswerTimer = null; }
  }

  /** The dialog is over, also when the server ended it (the hero died): it then returns what lay in the grid. */
  private ended(): boolean {
    this.clearNoAnswerTimer();
    this.confirming = false;
    const { inventory } = this.options;
    this.window.close();
    this.window.recipes?.clear();
    this.window.socketChoice.clear();
    this.window.mixType = MixType.GOBLIN_NORMAL;
    inventory.openWindow = null;
    inventory.mix.clear();
    return true;
  }

  /** The mix button (CMixInventory::Mix): the checks, then the question, then ChaosMachineMixRequest. */
  async mix(): Promise<void> {
    const { inventory, itemWindows, message, level, play } = this.options;
    const window = this.window;
    if (this.confirming || window.state !== MixState.READY) return;
    window.check();
    play?.('SOUND_CLICK01');
    const recipes = window.recipes;
    if (!recipes) return;
    if (mixPriceWithTax(recipes.requiredZen, window.taxRate, window.mixType) > inventory.money) { message(TEXT.notEnoughZen); return; }
    const recipe = recipes.current;
    if (!recipe) { message(format(TEXT.lackOf, TEXT.combining)); return; }
    if (level() < recipe.requiredLevel) { message(format(TEXT.fromLevel, recipe.requiredLevel, recipeName(recipe))); return; }
    if (recipe.width !== -1) {
      const size = { width: recipe.width, height: recipe.height } as Item;
      if (inventory.firstEmptySlot(inventory.items, BAG, size) === null) { message(TEXT.organize); return; }
    }
    recipes.calcCharmBonus(window.mixItems);
    recipes.calcChaosCharmCount(window.mixItems);
    if (recipes.totalChaosCharmCount > 0 && recipes.totalCharmBonus > 0) { message(TEXT.talismans); return; }
    if (itemWindows.picked.source) return;
    const socketProblem = window.socketProblem();
    if (socketProblem) { message(SOCKET_PROBLEMS[socketProblem]); return; }
    const type = window.mixType, id = recipe.id, socket = window.socketChoice.selected ?? 0;
    this.confirming = true;
    let accepted = false;
    try {
      accepted = await this.options.confirm(`${recipeName(recipe)}\n${TEXT.wantToCombine}`);
    } finally {
      this.confirming = false;
    }
    if (!accepted) return;
    // ConfirmMix: only when nothing changed while asking.
    if (!window.isOpen || window.state !== MixState.READY) return;
    window.check();
    if (window.mixType !== type || window.recipes?.currentMixId !== id) return;
    if (isSocketMix(type) && (window.socketChoice.selected !== socket || window.socketProblem())) return;
    window.state = MixState.REQUESTED;
    this.clearNoAnswerTimer();
    // Never reset REQUESTED to READY by time alone: a late server answer could allow a second mix.
    this.noAnswerTimer = setTimeout(() => {
      this.noAnswerTimer = null;
      if (this.window.isOpen && this.window.state === MixState.REQUESTED) {
        this.options.message(currentLanguage() === 'vi'
          ? 'Chưa có phản hồi từ server. Hãy chờ hoặc kiểm tra túi đồ trước khi thử lại.'
          : 'No answer from the server. Wait or check your bag before trying again.');
      }
    }, 6000);
    const request = mixRequest(id, socket);
    this.options.connection.send('ClientToServer', request.name, request.fields);
    itemWindows.refresh();
  }

  // The finished combination's message (AddMixResultMessage).
  private resultMessage(succeeded: boolean): void {
    const type = this.window.mixType;
    let text: string | null = null;
    if (GOBLIN.includes(type) || type === MixType.EXTRACT_SEED || type === MixType.SEED_SPHERE) text = succeeded ? TEXT.succeeded : TEXT.failed;
    else if (type === MixType.OSBOURNE) text = format(succeeded ? TEXT.wasSuccessful : TEXT.hasFailed, TEXT.refining);
    else if (type === MixType.JERRIDON) text = format(succeeded ? TEXT.wasSuccessful : TEXT.hasFailed, TEXT.restoring);
    else if (type === MixType.ELPIS) text = format(succeeded ? TEXT.wasSuccessful : TEXT.hasFailed2112, TEXT.refining);
    else if (type === MixType.CHAOS_CARD) text = format(succeeded ? TEXT.wasSuccessful : TEXT.hasFailed2112, TEXT.chaosCardOperation);
    else if (type === MixType.CHERRYBLOSSOM) text = format(succeeded ? TEXT.wasSuccessful : TEXT.hasFailed2112, TEXT.cherryOperation);
    if (text) this.options.message(text);
  }

  private setState(state: MixState): void {
    this.clearNoAnswerTimer();
    this.window.state = state;
    this.options.itemWindows.refresh();
  }

  private handle(bytes: Uint8Array): void {
    const play = this.options.play;
    if (bytes[0] === 0xc1 && bytes[2] === 0x86) {
      // ItemCraftingResult (ReceiveMixExtended); the inventory put a created item into the grid.
      if (!this.window.isOpen) return;
      const result = u8(bytes, 3);
      if (result === 0) { this.setState(MixState.FINISHED); this.resultMessage(false); }
      else if (result === 1) { this.setState(MixState.FINISHED); this.resultMessage(true); play?.('SOUND_MIX01'); play?.('SOUND_JEWEL01'); }
      else if (result === 2 || result === 0x0b) { this.setState(MixState.READY); this.options.message(TEXT.notEnoughZen); }
      else if (result === 4) { this.options.message(TEXT.level10); this.setState(MixState.FINISHED); }
      else if (result === 9) { this.options.message(TEXT.level15); this.setState(MixState.FINISHED); }
      else this.setState(MixState.FINISHED);
    } else if (bytes[0] === 0xc1 && bytes[2] === 0x88 && bytes.length >= 12) {
      // ItemCraftingPreviewExtended: what the server will really take and roll for these items.
      const price = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength).getUint32(8, true);
      this.window.setPreview({ mixId: u8(bytes, 3), successRate: u8(bytes, 4), price });
      if (this.window.isOpen) this.options.itemWindows.refresh();
    } else if (bytes[0] === 0xc2 && bytes[3] === 0x31 && (u8(bytes, 4) === 3 || u8(bytes, 4) === 5)) {
      // StoreItemList of a mix (ReceiveTradeInventoryExtended): what the mix left fills the grid again.
      if (u8(bytes, 4) === 5) this.options.message(TEXT.resurrectionFailed);
      this.setState(MixState.FINISHED);
      play?.('SOUND_MIX01');
      play?.('SOUND_BREAK01');
    } else if (bytes[0] === 0xc1 && bytes[2] === 0xbd && bytes[3] === 0x09) {
      this.window.plusChaosRate = u8(bytes, 4); // CrywolfBenefitPlusChaosRate
      this.options.itemWindows.refresh();
    } else if (bytes[0] === 0xc1 && bytes[2] === 0xb2 && bytes[3] === 0x1a && u8(bytes, 4) === 1) {
      this.window.taxRate = u8(bytes, 5); // CastleSiegeTaxRateNotification of the chaos machine (ReceiveTaxInfo)
      this.options.itemWindows.refresh();
    }
  }
}
