// The cash shop (HNMO gives its coins for free), as the desktop client's CInGameShop (in_game_shop.rml),
// CMsgBoxIGSBuyPackageItem / CMsgBoxIGSBuySelectItem (igs_buy_package.rml, igs_buy_select.rml), the buy, use and
// storage item dialogs (MsgBoxIGS*.cpp) and their packets (WSclient.cpp ReceiveIGS_*): X or the HUD's shop button
// asks the server (CashShopOpenState); the window shows the sales zones, the categories, the packages with their
// items and prices 9 a page (game/cashShopScript.ts), the coins, the storage and gift lists. Buy asks and sends
// CashShopItemBuyRequest; a bought item waits in the storage until Use (CashShopStorageItemConsumeRequest) moves it
// to the inventory (seals and scrolls work at once).

import { gameName } from '../gameName.js';
import { currentSeason } from '../dataRoot.js';
import { applyApprovedWindowLook } from './windowLook.js';
import { appendSeasonToUrl, type LaunchSeasonKey } from '../launchSeason.js';
import { itemDefinition } from '../game/items.js';
import type { Item } from '../game/inventory.js';
import type { Connection } from '../net/connection.js';
import { read } from '../net/packets.js';
import { CashShopScript, GIFT_ENABLED, isTopUpLink, productLabel, PACKAGES_PER_PAGE, convertGold, loadCashShopScript, loadHostCashShopBanner, loadTopUpEnabled, OWN_BANNER, sanitizeHostBannerLink, scriptFolder, ServerShopPrices, shownPrice } from '../game/cashShopScript.js';
import { onRealmFeaturesChange, realmFeatures } from '../game/seasonNineClient.js';
import type { ServerPriceList, ShopCategory, ShopPackage } from '../game/cashShopScript.js';
import { drawItem } from './itemIcons.js';
import { openDocument } from './rml.js';
import type { RmlDocument, RmlModel } from './rml.js';
import { currentLanguage, onLanguageChange, translate } from '../i18n.js';
import { fitCentredLines, fitElementLine, fittedPanelScale, measureText, nativeTextPx, themeFontsReady, uiScale } from './nativeText.js';
import { confirmOpen, dismissConfirm, showConfirm, type DialogLine } from './gameDialogs.js';
import { ItemTooltipView } from './itemTooltipView.js';
import { isPlainKey, isTyping } from '../game/windowKeys.js';

// The desktop's texts (I18N::Game); the shop's own name is the game's name (gameName.ts).
export const IGS_TEXT = {
  myWCoin: 'My W Coin : ', myWCoinP: 'My W Coin(P) : ', goblinPoints: 'Goblin Points : ', storage: 'Storage', giftInventory: 'Gift Inventory',
  buy: 'Buy', gift: 'Gift', cancel: 'Cancel', use: 'Use', itemName: 'Item Name', duration: 'Duration', durationShort: 'Term', storageShort: 'Stored', giftsShort: 'Gifts', sendWCoin: 'Send W Coin',
  recharge: 'Recharge W Coin', update: 'Update Information', close: 'Close', shop: 'Shop', error: 'Error', error2: 'error2',
  restricted: 'Restricted Function',
  get notSupported() { return `This function is not supported in the ${gameName()} Item Shop.`; },
  get safeZoneOnly() { return `You can only use the ${gameName()} Item Shop in a town or safe zone.`; },
  get reconnect() { return `Cannot open ${gameName()} Item Shop.\nPlease reconnect to the game.`; },
  purchaseConfirmation: 'Purchase Confirmation', wishToBuy: 'Do you wish to buy the following item(s)?', item: 'Item: %s', price: 'Price: %s',
  durationS: 'Duration: %s', noReturn: 'Bought items used or taken out of storage cannot be returned.',
  purchaseCompleted: 'Purchase Completed', purchaseMade: 'Your purchase has been made.', purchaseFailed: 'Purchase Failed',
  notEnoughCoins: 'You do not have enough W Coin or points.', storageFull: 'You do not have enough space in storage.', soldOut: 'This item has sold out.',
  notAvailable: 'This item is not currently available.', noLonger: 'This item is no longer available.', cannotBuy: 'This item cannot be bought.',
  eventItems: 'Event items cannot be bought.', eventLimit: "You've exceeded the maximum number of times you can purchase event items.",
  wrongCoin: 'You have selected an incorrect W Coin type. Please select again.', dbFailed: 'Database access failed.', dbError: 'A database error has occurred.',
  unknown: 'Unknown Error', noUsable: 'There is no usable item.', itemInfo: 'Item Info Window', giftInfo: 'Gift Info Window', quantity: 'Quantity: %s',
  giftFrom: "It's a gift from %s.", useConfirmation: 'Use Confirmation',
  wishToUse: 'Do you wish to use %s?\n\n*With the exception of seals and scrolls, all items will be transferred to your Inventory.\n\nItems removed from storage or gift inventory cannot be recovered or returned.',
  itemUsed: 'Item Used', hasBeenUsed: 'The item has been used.', failedToUse: 'Failed to Use', storageMissing: '[Use Storage] does not exist.',
  pcCafe: 'You can receive this item only from a PC cafe.', colorPlan: 'An active Color Plan exists in the selected period.',
  fixedPlan: 'An active Personal Fixed Plan exists in the selected period.', inventoryFull: 'Not enough space in the Inventory.\nPlease try again.',
  cannotUse: 'Cannot use the selected item.', conflicting: "This item cannot be used along with an item that's already in use.",
  anError: 'There has been an error.', dbAccess: 'A database access error has occurred.', wCoins: 'W Coin %s Coins', sWCoin: '%s W Coin',
  quantityDuration: 'Quantity: %d / Duration: %s', sendGift: 'Send Gift Items', recipient: 'Recipient:',
  message: '<Message to the Recipient>', giftConfirm: 'Gifted items cannot be returned. Deliver the gift(s)?', giftDelivered: 'Gift Delivered',
  giftDone: 'Your gift has been delivered.', giftFailed: 'Gift Delivery Failed', notEnoughCash: 'You do not have enough cash.',
  recipientFull: "The recipient's storage is full.", noRecipient: 'Cannot find the recipient.', notGiftable: 'This item cannot be sent as a gift.',
  noRecipientId: "Gift recipient's ID is missing.", giftToSelf: 'You cannot send a gift to yourself.', giftConfirmation: 'Gift Confirmation',
  wishToGift: 'Do you want to gift the following item(s)?',
  // HNMO's own: the coins, gift and refresh buttons (owner, i354).
  topUp: 'Top Up Coins', balanceUpdated: 'Balance updated.', choosePackage: 'Choose the package you want to give.',
} as const;

/** The refresh button's lock (owner: 2 seconds). */
const REFRESH_LOCK_MS = 2000;
/** The points that come later than this are not taken for the refresh button's answer any more. */
const REFRESH_ANSWER_MS = 5000;
/** The server may refuse to open the shop without an answer (an arena battle): it can be asked again after this. */
const OPEN_ANSWER_MS = 5000;
/** The buttons' own messages: they give way to whatever the player opens next. */
const BUTTON_NOTICE = 'message-dialog igs-button-notice';
/** The questions before a purchase, a gift or the use of an item: they end with the shop. */
const QUESTION = 'igs-confirm';

/** The app stores' versions of the game sell nothing (mobileBridge.ts hides their other ways to the top-up page). */
const inStoreMode = (): boolean => document.documentElement.classList.contains('hnmo-store-mode')
  || Boolean(window.HNMONative?.storeMode) || Boolean(window.HNMOMobileBridge?.storeMode);

const format = (text: string, ...values: (string | number)[]): string => {
  let i = 0;
  return text.replace(/%[sd]/g, () => String(values[i++] ?? ''));
};

/** An item to draw from its code (group * 512 + number); null for none (65535). */
export function itemOfCode(code: number): Item | null {
  if (code < 0 || code >= 0xffff) return null;
  const group = code >> 9, number = code & 0x1ff;
  const definition = itemDefinition(group, number);
  if (!definition) return null;
  return {
    group, number, level: 0, durability: 1, luck: false, skill: false, guardian: false, optionLevel: 0, optionType: 0, excellent: 0,
    ancientSet: 0, ancientBonus: 0, harmony: 0, sockets: [], socketBonus: 0, length: 5, width: definition.width ?? 1, height: definition.height ?? 1,
  };
}

/** An OK box in the game with a title (CreateOkMessageBoxWithTitle: generic_confirm_dialog.rml). Doesn't block. */
export async function messageInGame(title: string, text: string): Promise<void> {
  await showConfirm({ title, lines: [text], tag: 'message-dialog' });
}

/** A cash shop dialog's one-line texts fitted to their boxes after each update (see CashShop.fitNames). */
function fitDialogLines(doc: RmlDocument, model: RmlModel): void {
  const update = doc.update;
  model.__update = () => {
    update();
    fitCentredLines(doc.root);
    fitDialogBoxes(doc.root);
    // The left-aligned lines (the item's name, price and duration, the description) in their line boxes.
    for (const span of doc.root.querySelectorAll<HTMLElement>('.sharp-text:not(.sharp-centre):not(.sharp-right)')) {
      const box = span.parentElement;
      const px = Number(box?.style.getPropertyValue('--igs-line-px')) || undefined;
      if (box && box.id !== 'panel' && span.getClientRects().length) fitElementLine(span, box.getBoundingClientRect().right - span.getBoundingClientRect().left, px);
      if (px && parseFloat(getComputedStyle(span).fontSize) > px) span.style.fontSize = `${px}px`;
    }
  };
  doc.update = model.__update; // a resize's redraw fits them too
  model.__update();
}

/** The buttons' labels and the price keep clear of their art's edges; `scale`: screen pixels per unit. */
function fitDialogBoxes(root: ParentNode): void {
  const scale = fittedPanelScale(640, 480);
  for (const label of root.querySelectorAll<HTMLElement>('.igs-btn-label')) fitElementLine(label, 44 * scale, LABEL_MINIMUM_PX);
  const price = root.querySelector<HTMLElement>('#igs_price');
  if (price) fitElementLine(price, 70 * scale, PRICE_MINIMUM_PX);
  const name = root.querySelector<HTMLElement>('#igs_name .sharp-text');
  if (name) fitElementLine(name, 184 * scale, NAME_MINIMUM_PX);
}

/** DivideStringByPixel: the text broken into lines no wider than `width` screen pixels at the native text size. */
function wrapToWidth(text: string, width: number, px = nativeTextPx()): string[] {
  const lines: string[] = [];
  let line = '';
  for (const word of text.split(' ')) {
    const next = line ? `${line} ${word}` : word;
    if (line && measureText(next, px) > width) { lines.push(line); line = word; } else line = next;
  }
  if (line) lines.push(line);
  return lines;
}

/** The player's language for a text that goes on as a part of another one (a unit, an item's name). */
const local = (text: string): string => translate(text) ?? text;
const itemName = (item: StorageItem): string => productLabel(item.name, translate);

/** The shop's own words get smaller than the native minimum before they are cut: on a phone the boxes are narrow. */
const LABEL_MINIMUM_PX = 7;
const NAME_MINIMUM_PX = 8;
/** A price is never cut: the longest one in its box on a phone. */
const PRICE_MINIMUM_PX = 6;
/** The centred texts and the room their box's art leaves free on each side, in the panel's units. */
const CENTRED_TEXTS: [selector: string, side: number, minimumPx: number][] = [
  ['.igs-zone-label', 8, LABEL_MINIMUM_PX], ['.igs-category-label', 7.5, LABEL_MINIMUM_PX], ['.igs-storage-tab-label', 3.5, LABEL_MINIMUM_PX],
  ['.igs-storage-header .sharp-text', 0, LABEL_MINIMUM_PX], ['.igs-btn-label', 3.5, LABEL_MINIMUM_PX], ['#igs_character .sharp-text', 4, NAME_MINIMUM_PX],
  ['.igs-package-name .sharp-text', 3.5, NAME_MINIMUM_PX], ['.igs-package-price .sharp-text', 3.5, LABEL_MINIMUM_PX],
];

/** A description's place in units, the farthest its lines stand apart and its smallest letters (more lines than fit then scroll). */
interface DescriptionBox { width: number; height: number; line: number; minimumPx: () => number }
/** Above the options of a package with several prices. */
const DESCRIPTION: DescriptionBox = { width: 186, height: 60, line: 11.5, minimumPx: () => NAME_MINIMUM_PX };
/** The scrolling box of a package with one price: 160 units without its inset; it scrolls before its letters get tiny. */
const PACKAGE_DESCRIPTION: DescriptionBox = { width: 154, height: 91, line: 13, minimumPx: () => Math.max(nativeTextPx() * 0.8, NAME_MINIMUM_PX) };
/** A line of the theme's font is this much higher than its size. */
const LINE_HEIGHT = 1.17;

/**
 * A package's description ('#' breaks its lines) in the player's language: the largest letters whose lines all fit the
 * box, first with its empty lines, then without them.
 */
function fitDescription(description: string, box: DescriptionBox): { lines: string[]; px: number } {
  const scale = fittedPanelScale(640, 480), minimum = box.minimumPx();
  const parts = description.split('#').map((part) => local(part.trim()).replace(/,(?=[^\s\d])/g, ', ')); // lists without spaces can break too
  while (parts.length && !parts[parts.length - 1]) parts.pop();
  while (parts.length && !parts[0]) parts.shift();
  const at = (px: number, empty: boolean): string[] => parts.flatMap((part) => (part ? wrapToWidth(part, box.width * scale, px) : empty ? [''] : []));
  const fits = (lines: string[], px: number): boolean => lines.length * px * LINE_HEIGHT <= box.height * scale;
  let px = nativeTextPx(), lines = at(px, true);
  if (!fits(lines, px)) lines = at(px, false);
  while (px > minimum && !fits(lines, px)) { px = Math.max(px - 0.5, minimum); lines = at(px, false); }
  return { lines, px };
}

/** The one-price window's name: one too long for a line at the smallest letters takes two, between the picture and the box. */
function placePackageName(dialog: RmlDocument, name: string, scale: number): void {
  const line = dialog.$('#igs_name'), text = line?.querySelector<HTMLElement>('.sharp-text');
  if (!line || !text) return;
  const width = 184 * scale, full = local(name.trim());
  line.querySelector('.igs-long-name')?.remove();
  const long = measureText(full, NAME_MINIMUM_PX, true) > width;
  text.style.visibility = long ? 'hidden' : '';
  if (!long) return;
  const lines = document.createElement('div');
  lines.className = 'igs-long-name';
  lines.dataset.noI18n = '';
  lines.textContent = full;
  Object.assign(lines.style, { position: 'absolute', left: '7px', width: '184px', top: '7px', transform: 'translateY(-50%)', textAlign: 'center', whiteSpace: 'normal',
    fontSize: `${NAME_MINIMUM_PX / scale}px`, lineHeight: '1.12' });
  line.append(lines);
}

interface RadioEntry { name: string; selected: boolean; last: boolean }
type RadioList = RadioEntry[] & { size: number };
const radio = (names: string[], selected: number): RadioList =>
  Object.assign(names.map((name, i) => ({ name, selected: i === selected, last: i === names.length - 1 })), { size: names.length });

// in_game_shop.rml's data model (InGameShopRmlModel).
interface ShopModel extends RmlModel {
  text_px: number; character_name: string; wallet: { label: string; value: string }[]; zones: RadioList; categories: RadioList;
  packages: { name: string; price: string; shown: boolean }[]; page: string; total_pages: string; storage_tabs: RadioList;
  storage_rows: { name: string; period: string; selected: boolean }[]; storage_page: string; storage_total_pages: string;
  buy_label: string; use_label: string; item_name_label: string; duration_label: string; gift_hint: string; charge_hint: string;
  refresh_hint: string; close_hint: string; gift_mode: boolean; charge_shown: boolean; refresh_locked: boolean; banner_src: string; banner_rect: string; banner_linked: boolean; script_version: string; banner_version: string;
  igs_zone: (i: number) => void; igs_category: (i: number) => void; igs_storage_tab: (i: number) => void; igs_buy: (i: number) => void;
  igs_page: (d: number) => void; igs_storage_page: (d: number) => void; igs_gift: () => void; igs_charge: () => void; igs_refresh: () => void;
  igs_use: () => void; igs_close: () => void; igs_banner: () => void; igs_select_storage: (i: number) => void;
}

/** A storage or gift list entry (GameShop::StorageItem). */
export interface StorageItem {
  storageSeq: number; storageItemSeq: number; groupCode: number; productSeq: number; priceSeq: number; cashPoint: number;
  type: string; name: string; num: string; count: number; period: string; itemCode: number; sender: string; message: string;
}

/** A price option of a package (GameShop::BuyOption). */
/** `detail`: the option's quantity and time, or nothing when it has neither (as the desktop's BuyOptionDetail). */
interface BuyOption { priceSeq: number; cashType: number; itemCode: number; name: string; price: string; period: string; detail: string }

/**
 * On the page's body until the server names the shop's script: the buttons of the cash shop are hidden (a season whose
 * host turned the cash shop off, owner 2026-11-28: classic play without pay to win).
 */
export const NO_CASH_SHOP_CLASS = 'hnmo-no-cash-shop';

export interface CashShopOptions {
  /** The server named the shop's script: this season has a cash shop (the HUD shows its button). */
  onAvailable?: () => void;
  connection: Connection;
  /** The hero's name. */
  heroName: string;
  /** Whether the hero stands in a safe zone (the shop only opens there) and is walking. */
  safeZone: () => boolean;
  walking?: () => boolean;
  /** The realm being played: the top-up page and the banner's link open on it. */
  realm?: () => LaunchSeasonKey | undefined;
  /** Closes the other windows (HideAll). */
  closeOthers?: () => void;
  /** Lights the HUD's shop button while the shop is open (MAINFRAME_BTN_PARTCHARGE). */
  onToggle?: (open: boolean) => void;
  click?: () => void;
}

const u = (bytes: Uint8Array, at: number): number => bytes[at] ?? 0;

export class CashShop {
  private doc: RmlDocument | null = null;
  private dialog: RmlDocument | null = null;
  private readonly model: ShopModel;
  private readonly options: CashShopOptions;
  /** The script version the server named (CashShopScriptVersion). */
  scriptVersion: { zone: number; year: number; id: number } | null = null;
  script: CashShopScript | null = null;
  private readonly serverPrices = new ServerShopPrices();
  /** The coins (SetCashCreditCard, SetCashPrepaid, SetTotalMileage). */
  coins = { wCoinC: 0, wCoinP: 0, goblinPoints: 0 };
  zoneIndex = 0;
  categoryIndex = 0;
  page = 1;
  /** IGS_SAFEKEEPING_LISTBOX (0) or IGS_PRESENTBOX_LISTBOX (1). */
  storageBox = 0;
  storageItems: StorageItem[] = [];
  selectedRow = -1;
  storagePage = 0;
  storageTotalPages = 0;
  private storagePageCount = 0;
  private storageReceived = 0;
  private selectedStorageIndex = 0;
  private requestCurrentPage = false;
  /** From asking for the shop until its window stands (or doesn't): a second key press opens nothing more. */
  private opening = false;
  private openTimer: number | null = null;
  private showing = false;
  /** Screen pixels per unit of the window. */
  private scale = 1;
  /** Counts the dialogs asked for: one that loaded too late (another was asked for, the shop closed) isn't shown. */
  private dialogTurn = 0;
  private hostTurn = 0;
  private paymentsEnabled = false;
  private bannerLink = '';
  /** The gift button is pressed: the next package is chosen to be given, not bought. */
  private readonly saleEndsAtMs = new Map<number, number>();
  private saleCountdownTimer: number | null = null;
  private giftMode = false;
  /** Runs while the refresh button is locked. */
  private refreshTimer: number | null = null;
  /** When the refresh button asked for the points, until they came. */
  private refreshAskedAt: number | null = null;
  private readonly tooltip = new ItemTooltipView(document.body, () => null);
  private readonly canvases: HTMLCanvasElement[] = [];

  constructor(options: CashShopOptions) {
    this.options = options;
    this.model = {
      text_px: 12, character_name: options.heroName, wallet: [], zones: radio([], 0), categories: radio([], 0), packages: [],
      page: '1', total_pages: '1', storage_tabs: radio([IGS_TEXT.storage, IGS_TEXT.giftInventory], 0), storage_rows: [],
      storage_page: '0', storage_total_pages: '0', buy_label: IGS_TEXT.buy, use_label: IGS_TEXT.use, item_name_label: IGS_TEXT.itemName,
      duration_label: IGS_TEXT.duration, gift_hint: IGS_TEXT.sendGift, charge_hint: IGS_TEXT.topUp, refresh_hint: IGS_TEXT.update,
      close_hint: IGS_TEXT.close, gift_mode: false, charge_shown: false, refresh_locked: false, banner_src: '', banner_rect: '0 0 152 62', banner_linked: false, script_version: '', banner_version: '',
      igs_zone: (i) => this.selectZone(i), igs_category: (i) => this.selectCategory(i), igs_storage_tab: (i) => this.selectStorageBox(i),
      igs_buy: (i) => this.buyPackage(i), igs_page: (d) => this.turnPage(d > 0), igs_storage_page: (d) => this.turnStoragePage(d > 0),
      igs_gift: () => this.toggleGiftMode(), igs_charge: () => this.openTopUpPage(), igs_refresh: () => this.refreshBalance(),
      igs_use: () => { void this.useStorageItem(); }, igs_close: () => this.close(), igs_banner: () => this.openBannerLink(),
      igs_select_storage: (i) => { if (i >= 0 && i < this.storageItems.length) { this.selectedRow = i; this.sync(); } },
    };
    options.connection.onPacket((bytes) => this.handle(bytes));
    window.addEventListener('keydown', (event) => {
      if (isTyping(event)) return;
      if (event.ctrlKey || event.altKey || event.metaKey) return;
      if (event.key === 'Escape' && this.doc && !this.dialog) { this.close(); return; }
      if (isPlainKey(event, 'X')) { event.preventDefault(); void this.toggle(); }
    });
    window.addEventListener('resize', () => this.place());
    onLanguageChange(() => this.sync()); // other widths, and so other short words
    // The host turned the cash shop off: an open shop closes.
    onRealmFeaturesChange(() => { if (!this.available) this.close(); });
  }

  get isOpen(): boolean { return this.doc !== null; }

  /** Whether this season has a cash shop: the server named its script and the host didn't turn the shop off. */
  get available(): boolean { return this.scriptVersion !== null && realmFeatures().cashShop; }

  private send(name: string, values: Record<string, number | boolean | string> = {}): void {
    this.options.connection.send('ClientToServer', name, values);
  }

  /** X or the HUD's button (CHotKey / CMainFrameWindow): asks the server to open the shop, or closes it. */
  async toggle(): Promise<void> {
    if (this.doc) { this.close(); return; }
    // No cash shop on this season (the host turned it off, classic play): nothing opens and nothing is said.
    if (!this.available || this.opening) return;
    // IsInGameShopOpen: not while walking, only in a safe zone, only once the server named the script.
    if (this.options.walking?.()) return;
    if (!this.options.safeZone()) { void messageInGame(IGS_TEXT.error, IGS_TEXT.safeZoneOnly); return; }
    this.opening = true;
    // The host's banner and the coins button follow by themselves: the shop doesn't wait for the website.
    void this.loadHostSettings();
    try {
      const v = this.scriptVersion!;
      this.script = await loadCashShopScript(scriptFolder(v.zone, v.year, v.id));
    } catch (error) {
      this.opening = false;
      this.downloadFailed(error);
      return;
    }
    this.send('CashShopOpenState', { IsClosed: false });
    this.options.onToggle?.(true);
    this.openTimer = window.setTimeout(() => { this.openTimer = null; this.openingDone(false); }, OPEN_ANSWER_MS);
  }

  private downloadFailed(error: unknown): void {
    void messageInGame(IGS_TEXT.error, `${gameName()} Item Shop information download failed!\n\nPlease reconnect to the game.\n${String(error)}`);
  }

  /** The asked for shop is open, refused or never answered: the HUD's button shows which, and it can be asked for again. */
  private openingDone(open: boolean): void {
    if (this.openTimer !== null) window.clearTimeout(this.openTimer);
    this.openTimer = null;
    this.opening = false;
    this.options.onToggle?.(open);
  }

  /** What the host set, asked again at every opening: the banner and its link, and whether coins can be topped up. */
  private async loadHostSettings(): Promise<void> {
    const turn = ++this.hostTurn;
    const banner = async (): Promise<void> => {
      const own = await loadHostCashShopBanner();
      const src = own?.imageUrl ?? OWN_BANNER;
      if (turn !== this.hostTurn) return;
      this.model.banner_src = src;
      this.bannerLink = own && !(inStoreMode() && isTopUpLink(own.linkPath)) ? own.linkPath : '';
      this.model.banner_linked = this.bannerLink !== '';
      this.sync();
    };
    const payments = async (): Promise<void> => {
      const enabled = !inStoreMode() && await loadTopUpEnabled(this.options.realm?.());
      if (turn !== this.hostTurn) return;
      this.paymentsEnabled = enabled;
      this.sync();
    };
    await Promise.all([banner(), payments()]);
  }

  /** CInGameShop::Close: tells the server and closes. */
  close(): void {
    if (!this.doc) return;
    if (this.saleCountdownTimer !== null) {
      window.clearInterval(this.saleCountdownTimer);
      this.saleCountdownTimer = null;
    }
    this.send('CashShopOpenState', { IsClosed: true });
    this.cancelChoice();
    this.giftMode = false;
    this.refreshAskedAt = null;
    this.tooltip.hide();
    this.doc.close();
    this.doc = null;
    this.canvases.length = 0;
    // ClosingProcess: the storage list starts over next time.
    this.storageBox = 0;
    this.clearStorage();
    this.options.click?.();
    this.options.onToggle?.(false);
  }

  // ReceiveIGS_ShopOpenResult then CSystem::Show(INTERFACE_INGAMESHOP): OpeningProcess.
  private async show(): Promise<void> {
    if (this.doc || this.showing) return;
    this.showing = true;
    this.opening = true;
    if (this.openTimer !== null) window.clearTimeout(this.openTimer); // answered: only the window has to load now
    this.openTimer = null;
    try {
      await this.openWindow();
      this.openingDone(true);
      if (!this.available) this.close(); // turned off while the window was loading
    } catch (error) {
      (this.doc as RmlDocument | null)?.close();
      this.doc = null;
      this.send('CashShopOpenState', { IsClosed: true });
      this.openingDone(false);
      this.downloadFailed(error);
    } finally {
      this.showing = false;
    }
  }

  private async openWindow(): Promise<void> {
    this.options.closeOthers?.();
    this.options.click?.();
    this.coins = { wCoinC: 0, wCoinP: 0, goblinPoints: 0 };
    this.zoneIndex = 0; this.categoryIndex = 0; this.page = 1;
    this.doc = await openDocument('in_game_shop', this.model, { parent: document.body });
    if (currentSeason() === 'classic') applyApprovedWindowLook(this.doc, 'menu', 'classic');
    this.doc.host.style.zIndex = '45';
    this.doc.$('#igs_character')?.setAttribute('data-no-i18n', ''); // a player's name
    const fixStyle = document.createElement('style');
    fixStyle.textContent = '#igs_wallet, .igs-wallet-row { pointer-events: none !important; } .igs-icon-btn { pointer-events: auto !important; }';
    this.doc.host.shadowRoot?.append(fixStyle);
    const panel = this.doc.$('#panel');
    if (panel) {
      panel.style.pointerEvents = 'auto';
      panel.addEventListener('pointerdown', (event) => event.stopPropagation());
      panel.addEventListener('contextmenu', (event) => event.preventDefault());
      // The icon buttons' hints, as on the desktop (a finger has no hover: the hint would stay after the tap).
      panel.addEventListener('pointerover', (event) => { if (event.pointerType === 'mouse') this.showButtonHint(event.target); });
      panel.addEventListener('pointerout', (event) => { if (event.target instanceof Element && event.target.closest('[data-hint]')) this.tooltip.hide(); });
    }
    // After each redraw the long names are fitted to their boxes.
    const update = this.doc.update;
    this.model.__update = () => { update(); this.fitNames(); };
    this.doc.update = this.model.__update;
    this.place();
    this.sync();
    void themeFontsReady().then(() => this.sync());
  }

  private showButtonHint(over: EventTarget | null): void {
    const button = over instanceof Element ? over.closest('[data-hint]') : null;
    const text = button?.getAttribute('data-hint');
    if (!button || !text) return;
    const box = button.getBoundingClientRect();
    void this.tooltip.showLines([{ text, color: 'white', bold: false, background: null, spacer: false }],
      { left: box.left, top: box.top, width: box.width, height: box.height }, button);
  }

  /**
   * The one-line texts on their boxes (the package names on their cards, the tabs, the list's headings,
   * the item names in the storage list): shrunk towards the native minimum and, still too wide, cut with
   * ".." (fitLine), as the desktop fits its one-line texts. Long package names ("[Normal] eX700 OBT -
   * Celebration Package") ran off their cards, and "Gift Inventory" off its tab on small screens.
   */
  private fitNames(): void {
    const root = this.doc?.root;
    if (!root) return;
    const scale = this.scale;
    for (const [selector, side, minimumPx] of CENTRED_TEXTS) {
      for (const text of root.querySelectorAll<HTMLElement>(selector)) {
        if (text.getClientRects().length) fitElementLine(text, text.parentElement!.getBoundingClientRect().width - 2 * side * scale, minimumPx);
      }
    }
    // A balance first, its label in the room it leaves.
    for (const row of root.querySelectorAll('.igs-wallet-row')) {
      const label = row.querySelector<HTMLElement>('.igs-wallet-label'), value = row.querySelector<HTMLElement>('.igs-wallet-value');
      if (!label || !value) continue;
      fitElementLine(value, 62 * scale, NAME_MINIMUM_PX);
      fitElementLine(label, value.getBoundingClientRect().left - label.getBoundingClientRect().left - 4 * scale, LABEL_MINIMUM_PX);
    }
    // A duration first, from the row's right edge; the name in the room it leaves.
    for (const row of root.querySelectorAll('.igs-row')) {
      const name = row.querySelector<HTMLElement>('.igs-cell-name'), period = row.querySelector<HTMLElement>('.igs-cell-period');
      if (!name || !period) continue;
      period.style.width = 'auto';
      name.style.lineHeight = period.style.lineHeight = `${row.clientHeight}px`; // one line, whatever the letters' sizes
      fitElementLine(period, 38 * scale, LABEL_MINIMUM_PX);
      fitElementLine(name, Math.min(name.clientWidth, row.clientWidth - period.getBoundingClientRect().width - 3 * scale), NAME_MINIMUM_PX);
    }
  }

  /** `text`, or `short` where even the smallest text is too wide for a box of `units`. */
  private wordFor(text: string, short: string, units: number, bold: boolean): string {
    return measureText(local(text), LABEL_MINIMUM_PX, bold) > units * this.scale ? short : text;
  }

  private place(): void {
    if (!this.doc) return;
    const scale = this.scale = fittedPanelScale(640, 429);
    this.doc.setScale(scale);
    this.model.text_px = nativeTextPx();
    const panel = this.doc.$('#panel');
    if (panel) Object.assign(panel.style, { transform: `scale(${scale})`, transformOrigin: 'left top', left: `${this.left(scale)}px`, top: `${this.top(scale)}px` });
    this.placeDialog();
    this.sync();
  }

  private left(scale: number): number { return Math.max(8, Math.round((window.innerWidth - 640 * scale) / 2)); }
  private top(scale: number): number {
    if (window.innerHeight - 48 * scale >= 429 * scale) {
      return Math.max(0, Math.round((window.innerHeight - 48 * scale - 429 * scale) / 2));
    }
    return Math.max(8, Math.round((window.innerHeight - 429 * scale) / 2));
  }

  // ---------- zones, categories, pages ----------

  get zones(): ShopCategory[] { return this.script?.zones() ?? []; }
  get categories(): ShopCategory[] { return this.script?.categoriesOf(this.zones[this.zoneIndex] ?? null) ?? []; }
  /** The packages of the category which the server sells: the script also lists the ones the host took off sale. */
  get categoryPackages(): ShopPackage[] {
    return (this.script?.packagesOf(this.categories[this.categoryIndex] ?? null) ?? []).filter((pack) => this.serverPrices.sells(pack));
  }
  /** GetTotalPages: the desktop counts one page more when the list fills its pages exactly. */
  get totalPages(): number { return Math.floor(this.categoryPackages.length / PACKAGES_PER_PAGE) + 1; }
  get displayPackages(): ShopPackage[] {
    const start = (this.page - 1) * PACKAGES_PER_PAGE;
    return this.categoryPackages.slice(start, start + PACKAGES_PER_PAGE);
  }

  selectZone(index: number): void {
    if (index < 0 || index >= this.zones.length || index === this.zoneIndex) return;
    this.zoneIndex = index; this.categoryIndex = 0; this.page = 1;
    this.sync();
  }

  selectCategory(index: number): void {
    if (index < 0 || index >= this.categories.length || index === this.categoryIndex) return;
    this.categoryIndex = index; this.page = 1;
    this.sync();
  }

  private turnPage(next: boolean): void {
    if (next && this.totalPages > this.page) this.page++;
    else if (!next && this.page > 1) this.page--;
    this.sync();
  }

  // ---------- the storage ----------

  private storageCode(): number { return (this.storageBox === 0 ? 'S' : this.storageBox === 1 ? 'G' : 'Z').charCodeAt(0); }

  private requestStorage(page: number): void {
    this.send('CashShopStorageListRequest', { PageIndex: page, InventoryType: this.storageCode() });
  }

  private selectStorageBox(index: number): void {
    if (index < 0 || index > 1 || index === this.storageBox) return;
    this.storageBox = index;
    this.selectedStorageIndex = 0;
    this.requestCurrentPage = true;
    this.requestStorage(1);
    this.sync();
  }

  private turnStoragePage(next: boolean): void {
    const page = next ? this.storagePage + 1 : this.storagePage - 1;
    if ((next && this.storagePage < this.storageTotalPages) || (!next && this.storagePage > 1)) {
      this.selectedStorageIndex = 0;
      this.requestCurrentPage = true;
      this.requestStorage(page);
    }
  }

  private clearStorage(): void {
    this.storageItems = [];
    this.selectedRow = -1;
    this.storagePage = 0;
    this.storageTotalPages = 0;
    this.storagePageCount = 0;
    this.storageReceived = 0;
  }

  // InitStorage.
  private initStorage(_total: number, pageCount: number, totalPages: number, page: number): void {
    this.clearStorage();
    this.storagePageCount = pageCount;
    this.storageTotalPages = totalPages;
    this.storagePage = totalPages > 0 ? page : 0;
    if (this.selectedStorageIndex === 0 || !this.requestCurrentPage) this.selectedStorageIndex = pageCount;
    this.requestCurrentPage = false;
    this.sync();
  }

  // CInGameShop::AddStorageItem: the entry's name, count and duration from the script.
  private addStorageItem(entry: Omit<StorageItem, 'name' | 'num' | 'count' | 'period' | 'itemCode'>): void {
    const script = this.script;
    const item: StorageItem = { ...entry, name: '', num: '-', count: 1, period: '-', itemCode: -1 };
    if (entry.type === 'C' || entry.type === 'c') {
      const value = convertGold(entry.cashPoint);
      item.name = format(IGS_TEXT.wCoins, value);
      item.num = format(IGS_TEXT.sWCoin, value);
      item.count = entry.cashPoint;
    } else if ((entry.type === 'P' || entry.type === 'p') && script) {
      const info = (attribute: 'name' | 'count' | 'period' | 'itemCode') => (entry.priceSeq > 0
        ? script.infoByPrice(entry.productSeq, entry.priceSeq, attribute) : script.infoByProduct(entry.productSeq, attribute));
      const name = info('name');
      if (!name) { if (entry.priceSeq > 0) item.name = 'aaa'; else return; } else item.name = name.text;
      const count = info('count');
      if (count && count.value > 0) { item.num = `${count.value} ${local(count.text)}`; item.count = count.value; }
      const period = info('period');
      if (period && period.value > 0) item.period = `${period.value} ${local(period.text)}`;
      item.itemCode = info('itemCode')?.value ?? -1;
    } else return;
    this.storageReceived++;
    this.storageItems.push(item);
    this.selectedRow = this.storageItems.length - 1;
    if (this.storageReceived >= this.storagePageCount) {
      this.selectedRow = this.selectedStorageIndex > this.storagePageCount ? this.storagePageCount - 1 : this.selectedStorageIndex - 1;
    }
    this.sync();
  }

  // UpdateStorageItemList: the page again after an item was used.
  private refreshStorage(): void {
    const line = this.selectedRow + 1;
    this.requestCurrentPage = true;
    if (this.storagePageCount === 1 && this.storageTotalPages > 1) { this.selectedStorageIndex = 1; this.requestStorage(Math.max(1, this.storagePage - 1)); }
    else if (line === 1) { this.selectedStorageIndex = line; this.requestStorage(this.storagePage); }
    else if (this.storagePageCount < 9) { this.selectedStorageIndex = line - 1; this.requestStorage(this.storagePage); }
    else { this.selectedStorageIndex = line; this.requestStorage(this.storagePage); }
  }

  // UseStorageItem: the item's window (gift or not), then the use question, then the request.
  private async useStorageItem(): Promise<void> {
    if (!this.storageItems.length) { void messageInGame(IGS_TEXT.error, IGS_TEXT.noUsable); return; }
    const item = this.storageItems[this.selectedRow];
    if (!item) return;
    // ShowIGSGiftStorageItemInfoDialog / ShowIGSStorageItemInfoDialog, then ShowIGSUseItemConfirmDialog.
    const gift = this.storageBox === 1;
    const lines: DialogLine[] = [{ text: itemName(item), bold: true }, ...(gift ? [{ text: format(IGS_TEXT.giftFrom, item.sender) }] : []),
      { text: format(IGS_TEXT.quantity, item.num) }, { text: format(IGS_TEXT.durationS, item.period) }, ...(gift ? [{ text: item.message }] : [])];
    if (!(await this.confirmWithItem(gift ? IGS_TEXT.giftInfo : IGS_TEXT.itemInfo, lines, item.itemCode))) return;
    if (!(await this.confirmWithItem(IGS_TEXT.useConfirmation, [{ text: format(IGS_TEXT.wishToUse, itemName(item)) }], -1))) return;
    this.send('CashShopStorageItemConsumeRequest', { BaseItemCode: item.storageSeq, MainItemCode: item.storageItemSeq, ItemIndex: item.itemCode & 0xffff, ProductType: item.type.charCodeAt(0) });
    this.requestPoints();
  }

  /** The desktop's GenericConfirmDialog with a title, OK and Cancel, and the item drawn left of the lines (item3D). */
  private async confirmWithItem(title: string, lines: DialogLine[], itemCode: number): Promise<boolean> {
    this.cancelChoice();
    const answer = await showConfirm({ title, lines, showCancel: true, item: itemOfCode(itemCode), tag: QUESTION });
    return answer.button === 'primary';
  }

  // ---------- buying ----------

  // BuyPackage: one price shows igs_buy_package, several igs_buy_select.
  buyPackage(index: number): void {
    const pack = this.displayPackages[index];
    if (!pack || !this.script) return;
    if (this.giftMode) { void this.openGiftFor(pack); return; }
    if (pack.priceCount > 1) {
      const options = this.buyOptions(pack);
      if (options.length === 0) {
        this.notice(IGS_TEXT.purchaseFailed, IGS_TEXT.notAvailable);
        return;
      }
      void this.openBuyDialog(pack, options);
      return;
    }
    if (pack.priceCount === 1 || (pack.priceCount <= 0 && pack.price > 0)) {
      if (!this.serverPrices.sells(pack, 0)) {
        this.notice(IGS_TEXT.purchaseFailed, IGS_TEXT.notAvailable);
        return;
      }
      void this.openBuyDialog(pack, null);
      return;
    }
    this.notice(IGS_TEXT.purchaseFailed, IGS_TEXT.notAvailable);
  }

  /** The price as the server charges it, or the script's until the server told it, with its coin. */
  private priceOf(pack: ShopPackage, priceSeq = 0): { price: string; cashType: number } {
    const { price, cashType, unit } = shownPrice(this.script!, this.serverPrices, pack, priceSeq);
    return { price: `${convertGold(price)} ${local(unit)}`, cashType };
  }

  /** Returns the package's own item code when valid, or the first valid product item code (for multi-item bundles). */
  private packageItemCode(pack: ShopPackage | undefined): number {
    if (!pack) return -1;
    if (itemOfCode(pack.itemCode)) return pack.itemCode;
    if (!this.script) return -1;
    for (const productSeq of pack.productSeqs) {
      const candidate = this.script.infoByProduct(productSeq, 'itemCode')?.value ?? -1;
      if (itemOfCode(candidate)) return candidate;
    }
    return -1;
  }

  /** What a package with one price costs and gives (CMsgBoxIGSBuyPackageItem). */
  private singleOption(pack: ShopPackage): BuyOption {
    const period = this.script!.infoByProduct(pack.productSeqs[0] ?? 0, 'period');
    return {
      priceSeq: 0, itemCode: this.packageItemCode(pack), name: pack.name, ...this.priceOf(pack),
      period: period && period.value > 0 ? `${period.value} ${local(period.text)}` : '-',
      detail: '',
    };
  }

  // CMsgBoxIGSBuySelectItem::AddData: each price option's item, name, price and duration; the last one picked.
  private buyOptions(pack: ShopPackage): BuyOption[] {
    const script = this.script!;
    const productSeq = pack.productSeqs[0] ?? 0;
    return pack.priceSeqs.filter((priceSeq) => this.serverPrices.sells(pack, priceSeq)).map((priceSeq) => {
      const info = script.infoByPrice(productSeq, priceSeq, 'period');
      const period = info && info.value > 0 ? `${info.value} ${local(info.text)}` : '-';
      const quantity = script.infoByPrice(productSeq, priceSeq, 'count')?.value ?? 0;
      const detail = quantity > 0 ? format(IGS_TEXT.quantityDuration, quantity, period) : period === '-' ? '' : format(IGS_TEXT.durationS, period);
      return {
        priceSeq, itemCode: script.infoByPrice(productSeq, priceSeq, 'itemCode')?.value ?? -1,
        name: script.infoByPrice(productSeq, priceSeq, 'name')?.text ?? '',
        ...this.priceOf(pack, priceSeq),
        period, detail,
      };
    });
  }

  /** `give`: chosen in gift mode, so its Buy button is off and only Gift goes on. */
  private async openBuyDialog(pack: ShopPackage, options: BuyOption[] | null, give = false): Promise<void> {
    if (options && options.length === 0) {
      this.notice(give ? IGS_TEXT.giftFailed : IGS_TEXT.purchaseFailed, IGS_TEXT.notAvailable);
      return;
    }
    const only = this.singleOption(pack);
    const giftEnabled = pack.giftFlag === GIFT_ENABLED;
    let selected = options ? options.length - 1 : -1;
    const chosen = (): BuyOption | undefined => (options ? options[selected] : only);
    const lines = fitDescription(pack.description, options ? DESCRIPTION : PACKAGE_DESCRIPTION).lines;
    const model: RmlModel = {
      text_px: this.model.text_px, title: give ? IGS_TEXT.sendGift : IGS_TEXT.shop, name: pack.name,
      price: chosen()?.price ?? '',
      description_lines: options ? lines : lines.map((text) => ({ text })),
      options: (options ?? []).map((option, i) => ({ name: option.name, detail: option.detail, selected: i === selected })),
      buttons: [{ label: IGS_TEXT.buy, enabled: !give }, { label: IGS_TEXT.gift, enabled: giftEnabled }, { label: IGS_TEXT.cancel, enabled: true }],
      debug_lines: [],
      igs_select_option: (i: number) => {
        if (!options || i < 0 || i >= options.length) return;
        selected = i;
        model.price = options[i].price;
        model.options = options.map((option, j) => ({ name: option.name, detail: option.detail, selected: j === selected }));
        this.drawDialogItem(options[i].itemCode);
        this.dialog?.update();
      },
      igs_dialog_button: (i: number) => {
        const option = chosen(); // the picked option's item (BuySelect Update)
        if (!option) return;
        if ((i === 0 && give) || (i === 1 && !giftEnabled)) return;
        this.options.click?.();
        this.closeDialog();
        if (i === 0) void this.confirmBuy(pack, option);
        else if (i === 1) { if (give) this.endGiftMode(); void this.sendGift(pack, option); }
      },
    };
    const dialog = await this.openDialog(options ? 'igs_buy_select' : 'igs_buy_package', model);
    if (!dialog) return;
    this.placeDialog();
    if (options) this.placeDescription(dialog, model, pack.description);
    else this.placePackageDescription(dialog, model, pack);
    fitDialogLines(dialog, model);
    this.drawDialogItem(chosen()?.itemCode ?? pack.itemCode);
  }

  /** The description's lines as far apart as its place above the options allows; more lines than fit there scroll. */
  private placeDescription(dialog: RmlDocument, model: RmlModel, description: string): void {
    const update = dialog.update;
    model.__update = () => {
      const { lines, px } = fitDescription(description, DESCRIPTION);
      const count = lines.length;
      model.description_lines = lines;
      update();
      const step = Math.max(Math.min(DESCRIPTION.line, DESCRIPTION.height / Math.max(count, 1)), px * LINE_HEIGHT / fittedPanelScale(640, 480));
      const area = dialog.$('#igs_description');
      if (area) Object.assign(area.style, { height: `${DESCRIPTION.height}px`, overflow: step * count > DESCRIPTION.height + 0.5 ? 'hidden auto' : 'hidden', pointerEvents: 'auto' });
      for (const line of dialog.root.querySelectorAll<HTMLElement>('.igs-description-line')) {
        line.style.height = `${step}px`;
        line.style.setProperty('--igs-line-px', String(px));
      }
    };
    dialog.update = model.__update;
  }

  /** The one-price window's description: its lines end inside their box, on a phone too, and as many as possible are seen. */
  private placePackageDescription(dialog: RmlDocument, model: RmlModel, { name, description }: ShopPackage): void {
    const update = dialog.update;
    model.__update = () => {
      const { lines, px } = fitDescription(description, PACKAGE_DESCRIPTION);
      model.description_lines = lines.map((text) => ({ text }));
      update();
      const scale = fittedPanelScale(640, 480), { height, line } = PACKAGE_DESCRIPTION;
      const step = Math.max(Math.min(line, height / Math.max(lines.length, 1)) * scale, px * LINE_HEIGHT);
      const area = dialog.$('#igs_package_info');
      if (area) area.style.fontSize = `${px}px`;
      placePackageName(dialog, name, scale);
      const price = dialog.$('#igs_price');
      if (price) { price.classList.add('sharp-middle'); price.style.top = '231.5px'; } // the middle of its art, at every letter size
      for (const row of dialog.root.querySelectorAll<HTMLElement>('.igs-line')) Object.assign(row.style, { height: `${step}px`, lineHeight: `${step}px` });
    };
    dialog.update = model.__update;
  }

  /** Opens one of the shop's dialogs over it; null when it was closed or another one asked for while it loaded. */
  private async openDialog(name: string, model: RmlModel): Promise<RmlDocument | null> {
    this.cancelChoice();
    const turn = this.dialogTurn;
    const dialog = await openDocument(name, model, { parent: document.body });
    if (turn !== this.dialogTurn || !this.doc) { dialog.close(); return null; }
    dismissConfirm(BUTTON_NOTICE); // one that came while it loaded
    this.dialog = dialog;
    dialog.host.style.zIndex = '46';
    Object.assign(dialog.root.style, { position: 'fixed', left: '0', top: '0', width: '100%', height: '100%' });
    dialog.root.addEventListener('pointerdown', (event) => event.stopPropagation());
    return dialog;
  }

  private drawDialogItem(code: number): void {
    const box = this.dialog?.$('#igs_item_box');
    if (!box) return;
    box.replaceChildren();
    const item = itemOfCode(code);
    if (!item) return;
    const canvas = document.createElement('canvas');
    const scale = uiScale();
    canvas.width = Math.round(96 * scale); canvas.height = Math.round(60 * scale);
    Object.assign(canvas.style, { width: '100%', height: '100%' });
    box.append(canvas);
    void drawItem(canvas, item);
  }

  private placeDialog(): void {
    if (!this.dialog) return;
    const scale = fittedPanelScale(640, 480);
    this.dialog.setScale(scale);
    const stage = this.dialog.$('#stage');
    // .stage centres the cash shop's 640 x 480 at the UI scale (base.rcss), as the shop itself is.
    stage?.style.setProperty('--ui-scale', String(scale));
    this.dialog.update();
  }

  /** Ends what the player was about to buy, give or use: the dialog, open or still loading, its question and the notice. */
  private cancelChoice(): void {
    this.closeDialog();
    dismissConfirm(QUESTION);
    dismissConfirm(BUTTON_NOTICE);
  }

  private closeDialog(): void {
    this.dialogTurn++;
    this.dialog?.close();
    this.dialog = null;
  }

  // ShowIGSBuyConfirmDialog: the item, price and duration; OK sends CashShopItemBuyRequest.
  private async confirmBuy(pack: ShopPackage, { priceSeq, itemCode, cashType, name, price, period }: BuyOption): Promise<void> {
    const ok = await this.confirmWithItem(IGS_TEXT.purchaseConfirmation, [{ text: IGS_TEXT.wishToBuy }, { text: format(IGS_TEXT.item, name), bold: true },
      { text: format(IGS_TEXT.price, price), bold: true }, { text: format(IGS_TEXT.durationS, period), bold: true }, { text: IGS_TEXT.noReturn }], -1);
    if (!ok) return;
    this.send('CashShopItemBuyRequest', { PackageMainIndex: pack.seq, Category: pack.displaySeq, ProductMainIndex: priceSeq, ItemIndex: itemCode & 0xffff, CoinIndex: cashType, MileageFlag: 0 });
  }

  // CMsgBoxIGSSendGift (igs_send_gift.rml): the recipient and a message; OK checks the recipient, closes the
  // box and asks (ShowIGSSendGiftConfirmDialog), then CashShopItemGiftRequest.
  private async sendGift(pack: ShopPackage, { priceSeq, itemCode, cashType, name, price, period }: BuyOption): Promise<void> {
    const scale = uiScale();
    const model: RmlModel = {
      text_px: this.model.text_px, title: IGS_TEXT.sendGift, recipient_label: IGS_TEXT.recipient, message_label: IGS_TEXT.message,
      item_lines: [format(IGS_TEXT.item, local(name)), format(IGS_TEXT.price, price), format(IGS_TEXT.durationS, period)],
      notice_lines: wrapToWidth(local(IGS_TEXT.giftConfirm), 170 * scale), // DivideStringByPixel at IGS_TEXT_NOTICE_WIDTH
      recipient: '', message: '', debug_lines: [],
      buttons: [{ label: 'OK', enabled: true }, { label: IGS_TEXT.cancel, enabled: true }],
      igs_dialog_button: (i: number) => {
        const dialog = this.dialog;
        const recipient = (dialog?.$<HTMLInputElement>('#igs_gift_id')?.value ?? String(model.recipient)).trim().slice(0, 10);
        const text = (dialog?.$<HTMLTextAreaElement>('#igs_gift_message')?.value ?? String(model.message)).slice(0, 199);
        this.options.click?.();
        this.closeDialog();
        if (i !== 0) return;
        if (!recipient) { void messageInGame(IGS_TEXT.error, IGS_TEXT.noRecipientId); return; }
        if (recipient.toLowerCase() === this.options.heroName.toLowerCase()) { void messageInGame(IGS_TEXT.error, IGS_TEXT.giftToSelf); return; }
        void this.confirmWithItem(IGS_TEXT.giftConfirmation, [{ text: IGS_TEXT.wishToGift }, { text: format(IGS_TEXT.item, name), bold: true },
          { text: format(IGS_TEXT.price, price), bold: true }, { text: format(IGS_TEXT.durationS, period), bold: true }, { text: IGS_TEXT.noReturn }], -1).then((ok) => {
          if (!ok) return;
          this.send('CashShopItemGiftRequest', { PackageMainIndex: pack.seq, Category: pack.displaySeq, ProductMainIndex: priceSeq, ItemIndex: itemCode & 0xffff,
            CoinIndex: cashType, MileageFlag: 0, GiftReceiverName: recipient, GiftText: text });
        });
      },
    };
    const dialog = await this.openDialog('igs_send_gift', model);
    if (!dialog) return;
    // Typing goes into the fields, not to the game's hotkeys; Tab moves between them (ChangeInputBoxFocus).
    const id = dialog.$<HTMLInputElement>('#igs_gift_id');
    const message = dialog.$<HTMLTextAreaElement>('#igs_gift_message');
    message?.setAttribute('maxlength', '199');
    id?.setAttribute('autocomplete', 'off');
    for (const field of [id, message] as (HTMLElement | null)[]) {
      field?.addEventListener('keydown', (event: KeyboardEvent) => {
        event.stopPropagation();
        if (event.key === 'Tab') { event.preventDefault(); (field === id ? message : id)?.focus(); }
      });
    }
    this.placeDialog();
    fitDialogLines(dialog, model);
    // The recipient's label ends where its field starts (the long English label ran under the field).
    const fitLines = model.__update;
    model.__update = () => {
      fitLines?.();
      const label = dialog.$('#igs_recipient_label');
      if (label && id) fitElementLine(label, id.getBoundingClientRect().left - label.getBoundingClientRect().left - 4);
    };
    dialog.update = model.__update;
    model.__update();
    id?.focus();
  }

  // ---------- the gift, coins and refresh buttons, the banner ----------

  /**
   * The gift button: on, the next package chosen is given instead of bought; pressed again, off. A dialog or question of
   * the other mode ends, also one still loading: a purchase must not go on in gift mode, nor a gift after it.
   */
  private toggleGiftMode(): void {
    this.cancelChoice();
    if (this.giftMode) { this.endGiftMode(); return; }
    this.giftMode = true;
    this.sync();
    this.notice(IGS_TEXT.sendGift, IGS_TEXT.choosePackage);
  }

  private endGiftMode(): void {
    this.giftMode = false;
    dismissConfirm(BUTTON_NOTICE);
    this.sync();
  }

  /** The gift of a package: its gift window, or first its price options. One that can't be given says so. */
  private async openGiftFor(pack: ShopPackage): Promise<void> {
    if (!this.script) return;
    if (pack.giftFlag !== GIFT_ENABLED) { this.cancelChoice(); this.notice(IGS_TEXT.error, IGS_TEXT.notGiftable); return; }
    if (pack.priceCount > 1) {
      const options = this.buyOptions(pack);
      if (options.length === 0) { this.notice(IGS_TEXT.giftFailed, IGS_TEXT.notAvailable); return; }
      await this.openBuyDialog(pack, options, true);
      return;
    }
    if (pack.priceCount === 1 || (pack.priceCount <= 0 && pack.price > 0)) {
      if (!this.serverPrices.sells(pack, 0)) { this.notice(IGS_TEXT.giftFailed, IGS_TEXT.notAvailable); return; }
      this.endGiftMode();
      await this.sendGift(pack, this.singleOption(pack));
      return;
    }
    this.notice(IGS_TEXT.giftFailed, IGS_TEXT.notAvailable);
  }

  /** The host's top-up page. Opened within the click itself, or the browser would block it as a pop-up. */
  private openTopUpPage(): void {
    if (this.paymentsEnabled) window.open(appendSeasonToUrl('/topup.html', this.options.realm?.()), '_blank', 'noopener');
  }

  private openBannerLink(): void {
    // Checked again as it is opened: only ever a page of the host's own website.
    const path = this.bannerLink ? sanitizeHostBannerLink(appendSeasonToUrl(this.bannerLink, this.options.realm?.())) : '';
    if (path) window.open(path, '_blank', 'noopener');
  }

  private refreshBalance(): void {
    if (this.refreshTimer !== null) return;
    this.refreshTimer = window.setTimeout(() => { this.refreshTimer = null; this.sync(); }, REFRESH_LOCK_MS);
    this.requestPoints();
    this.refreshAskedAt = performance.now();
    this.sync();
  }

  /** Asks for the coins. Their answer is then no longer the refresh button's (refreshBalance marks its own). */
  private requestPoints(): void {
    this.refreshAskedAt = null;
    this.send('CashShopPointInfoRequest');
  }

  /** The points came: "Balance updated" when the refresh button asked for them just now and no other box is open. */
  private tellRefreshed(): void {
    const asked = this.refreshAskedAt;
    this.refreshAskedAt = null;
    if (asked === null || performance.now() - asked > REFRESH_ANSWER_MS || !this.doc || this.dialog || confirmOpen()) return;
    this.notice(IGS_TEXT.update, IGS_TEXT.balanceUpdated);
  }

  /** An OK box of the shop's buttons: one at a time, gone when the player opens a dialog or closes the shop. */
  private notice(title: string, text: string): void {
    dismissConfirm(BUTTON_NOTICE);
    void showConfirm({ title, lines: [text], tag: BUTTON_NOTICE });
  }

  // ---------- the window's model ----------

  private sync(): void {
    if (!this.doc) return;
    const m = this.model;
    m.character_name = this.options.heroName;
    m.gift_mode = this.giftMode;
    m.buy_label = this.giftMode ? IGS_TEXT.gift : IGS_TEXT.buy;
    m.charge_shown = this.paymentsEnabled;
    m.refresh_locked = this.refreshTimer !== null;
    m.wallet = [
      { label: IGS_TEXT.myWCoin, value: convertGold(this.coins.wCoinC) },
      { label: IGS_TEXT.myWCoinP, value: convertGold(this.coins.wCoinP) },
      { label: IGS_TEXT.goblinPoints, value: convertGold(this.coins.goblinPoints, 1) },
    ];
    m.zones = radio(this.zones.map((z) => z.name), this.zoneIndex);
    m.categories = radio(this.categories.map((c) => c.name), this.categoryIndex);
    const shown = this.displayPackages;
    m.packages = Array.from({ length: PACKAGES_PER_PAGE }, (_, i) => {
      const pack = shown[i];
      return pack ? { name: pack.name, price: this.priceOf(pack).price, shown: true } : { name: '', price: '', shown: false };
    });
    m.page = String(this.page);
    m.total_pages = String(this.totalPages);
    m.storage_tabs = radio([this.wordFor(IGS_TEXT.storage, IGS_TEXT.storageShort, 42, false), this.wordFor(IGS_TEXT.giftInventory, IGS_TEXT.giftsShort, 42, false)], this.storageBox);
    m.duration_label = this.wordFor(IGS_TEXT.duration, IGS_TEXT.durationShort, 34, true);
    m.storage_rows = this.storageItems.map((item, i) => ({ name: item.count > 1 ? `${itemName(item)}(${item.count})` : itemName(item), period: item.period, selected: i === this.selectedRow }));
    m.storage_page = String(this.storagePage);
    m.storage_total_pages = String(this.storageTotalPages);
    m.__update?.();
    this.drawPackages(shown);
  }

  // RenderItems: each shown package's item in its card.
  private drawPackages(shown: ShopPackage[]): void {
    const boxes = [...(this.doc?.root.querySelectorAll<HTMLElement>('.igs-package-item') ?? [])];
    const scale = uiScale();
    boxes.forEach((box, i) => {
      const pack = shown[i];
      const code = this.packageItemCode(pack);
      const signature = `${code}:${scale}`;
      if (box.dataset.drawn === signature) {
        this.updateSaleBadge(box, pack);
        return;
      }
      box.dataset.drawn = signature;
      box.replaceChildren();
      this.updateSaleBadge(box, pack);
      const item = itemOfCode(code);
      if (!item) return;
      const canvas = document.createElement('canvas');
      canvas.width = Math.round(108 * scale); canvas.height = Math.round(58 * scale);
      Object.assign(canvas.style, { width: '100%', height: '100%' });
      box.append(canvas);
      this.canvases.push(canvas);
      void drawItem(canvas, item);
    });
  }

  // ---------- packets (D2) ----------

  handle(bytes: Uint8Array): void {
    if (bytes[0] === 0xc2 && bytes[3] === 0xf5 && bytes[4] === 0x88 && bytes.length >= 7) { this.takeSaleTimers(bytes); return; }
    if (bytes[0] === 0xc2 && bytes[3] === 0xd2 && bytes[4] === 0x16 && bytes.length >= 15) { this.takeServerPrices(read<ServerPriceList>('ServerToClient', 'CashShopPricesExtended', bytes)); return; }
    if (bytes[0] !== 0xc1 || bytes[2] !== 0xd2) return;
    const sub = bytes[3];
    const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
    if (sub === 0x0c && bytes.length >= 10) {
      // CashShopScriptVersion: the shop can open (ShopOpenUnLock). The server sends it on entering the world only when
      // this season has a cash shop: its buttons show from now on.
      this.serverPrices.clear();
      this.scriptVersion = { zone: view.getUint16(4, true), year: view.getUint16(6, true), id: view.getUint16(8, true) };
      if (!this.available) return; // the realm's features say off; if they change, main.ts shows the buttons
      document.body.classList.remove(NO_CASH_SHOP_CLASS);
      this.options.onAvailable?.();
    } else if (sub === 0x02) {
      // CashShopOpenStateResponse: the points, the storage's first page, and the window.
      if (u(bytes, 4) === 0) { this.openingDone(false); return; }
      if (!this.available) { this.send('CashShopOpenState', { IsClosed: true }); this.openingDone(false); return; }
      if (this.doc || this.showing) return;
      this.requestPoints();
      this.requestStorage(1);
      void this.show();
    } else if (sub === 0x01 && bytes.length >= 45) {
      const p = read<{ WCoinC: number; WCoinP: number; GoblinPoints: number }>('ServerToClient', 'CashShopPointInfo', bytes);
      this.coins = { wCoinC: p.WCoinC, wCoinP: p.WCoinP, goblinPoints: p.GoblinPoints };
      this.sync();
      this.tellRefreshed();
    } else if (sub === 0x03) {
      this.buyResult(u(bytes, 4));
    } else if (sub === 0x04) {
      this.giftResult(u(bytes, 4));
    } else if (sub === 0x06 && bytes.length >= 12) {
      this.initStorage(view.getUint16(4, true), view.getUint16(6, true), view.getUint16(10, true), view.getUint16(8, true));
    } else if ((sub === 0x0d || sub === 0x0e) && bytes.length >= 33) {
      if (!this.scriptVersion) return;
      const gift = sub === 0x0e;
      const p = gift ? read<{ SenderName: string; Message: string }>('ServerToClient', 'CashShopGiftStorageItem', bytes) : null;
      this.addStorageItem({
        storageSeq: view.getUint32(4, true), storageItemSeq: view.getUint32(8, true), groupCode: view.getUint32(12, true),
        productSeq: view.getUint32(16, true), priceSeq: view.getUint32(20, true), cashPoint: view.getFloat64(24, true),
        type: String.fromCharCode(u(bytes, 32)), sender: p?.SenderName ?? '', message: p?.Message ?? '',
      });
    } else if (sub === 0x0b) {
      this.useResult(u(bytes, 4));
    }
  }

  // The server sends C2 F5 88 right after CashShopPricesExtended with seconds remaining per package (0 = no end).
  // Track with monotonic performance.now() so a wrong player clock cannot skew the countdown.
  private takeSaleTimers(bytes: Uint8Array): void {
    const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
    const count = view.getUint16(5, true);
    const now = performance.now();
    this.saleEndsAtMs.clear();
    for (let i = 0; i < count; i++) {
      const offset = 7 + i * 8;
      if (offset + 8 > bytes.length) break;
      const packageSeq = view.getUint32(offset, true);
      const secondsLeft = view.getUint32(offset + 4, true);
      if (secondsLeft > 0) {
        this.saleEndsAtMs.set(packageSeq, now + secondsLeft * 1000);
      }
    }
    this.ensureSaleCountdownTimer();
    this.sync();
  }

  private ensureSaleCountdownTimer(): void {
    if (this.saleEndsAtMs.size === 0 || !this.doc) {
      if (this.saleCountdownTimer !== null) {
        window.clearInterval(this.saleCountdownTimer);
        this.saleCountdownTimer = null;
      }
      return;
    }
    if (this.saleCountdownTimer === null) {
      this.saleCountdownTimer = window.setInterval(() => {
        if (!this.doc || this.saleEndsAtMs.size === 0) {
          this.ensureSaleCountdownTimer();
          return;
        }
        const shown = this.displayPackages;
        const boxes = [...(this.doc.root.querySelectorAll<HTMLElement>('.igs-package-item') ?? [])];
        boxes.forEach((box, i) => this.updateSaleBadge(box, shown[i]));
      }, 1000);
    }
  }

  private updateSaleBadge(box: HTMLElement, pack: ShopPackage | undefined): void {
    const card = box.closest<HTMLElement>('.igs-package') ?? box;
    const existing = card.querySelector<HTMLElement>('.igs-sale-countdown');
    const endsAt = pack ? this.saleEndsAtMs.get(pack.seq) : undefined;
    if (!pack || endsAt === undefined) {
      existing?.remove();
      return;
    }
    const label = formatSaleRemaining(endsAt - performance.now());
    const line = existing ?? document.createElement('div');
    line.className = 'igs-sale-countdown';
    line.textContent = label;
    if (!existing) {
      Object.assign(line.style, {
        position: 'absolute',
        left: '105px',
        top: '96px',
        width: '104px',
        height: '11px',
        lineHeight: '11px',
        fontSize: '9px',
        textAlign: 'center',
        whiteSpace: 'nowrap',
        overflow: 'hidden',
        color: '#ffd166',
        pointerEvents: 'none',
        zIndex: '2',
      });
      card.append(line);
    }
  }

  // The server takes the new prices for a purchase only after this answer, so what still shows an old one ends before.
  private takeServerPrices(part: ServerPriceList): void {
    if (!this.serverPrices.add(part)) return;
    this.cancelChoice();
    this.page = Math.min(this.page, this.totalPages); // fewer packages may be for sale now
    this.sync();
    this.send('CashShopPricesShownExtended', { ListNumber: part.ListNumber });
  }

  // ReceiveIGS_BuyItem.
  private buyResult(result: number): void {
    const failed = (text: string) => { void messageInGame(IGS_TEXT.purchaseFailed, text); };
    switch (result) {
      case 0xfe: failed(IGS_TEXT.dbFailed); break;
      case 0xff: failed(IGS_TEXT.dbError); break;
      case 0:
        void messageInGame(IGS_TEXT.purchaseCompleted, IGS_TEXT.purchaseMade);
        this.requestPoints();
        if (this.storageBox === 0) this.requestStorage(1);
        break;
      case 1: failed(IGS_TEXT.notEnoughCoins); break;
      case 2: failed(IGS_TEXT.storageFull); break;
      case 3: failed(IGS_TEXT.soldOut); break;
      case 4: failed(IGS_TEXT.notAvailable); break;
      case 5: failed(IGS_TEXT.noLonger); break;
      case 6: failed(IGS_TEXT.cannotBuy); break;
      case 7: failed(IGS_TEXT.eventItems); break;
      case 8: failed(IGS_TEXT.eventLimit); break;
      case 9: failed(IGS_TEXT.wrongCoin); break;
      default: void messageInGame(IGS_TEXT.error2, IGS_TEXT.unknown);
    }
  }

  // ReceiveIGS_SendItemGift.
  private giftResult(result: number): void {
    const failed = (text: string) => { void messageInGame(IGS_TEXT.giftFailed, text); };
    switch (result) {
      case 0xfe: failed(IGS_TEXT.dbFailed); break;
      case 0xff: failed(IGS_TEXT.dbError); break;
      case 0: void messageInGame(IGS_TEXT.giftDelivered, IGS_TEXT.giftDone); this.requestPoints(); break;
      case 1: failed(IGS_TEXT.notEnoughCash); break;
      case 2: failed(IGS_TEXT.recipientFull); break;
      case 3: failed(IGS_TEXT.noRecipient); break;
      case 4: failed(IGS_TEXT.soldOut); break;
      case 5: failed(IGS_TEXT.noLonger); break;
      case 6: void messageInGame(IGS_TEXT.error2, IGS_TEXT.noLonger); break;
      case 7: failed(IGS_TEXT.notGiftable); break;
      case 10: failed(IGS_TEXT.wrongCoin); break;
      default: void messageInGame(IGS_TEXT.error2, IGS_TEXT.unknown);
    }
  }

  // ReceiveIGS_UseStorageItem.
  private useResult(result: number): void {
    const failed = (text: string) => { void messageInGame(IGS_TEXT.failedToUse, text); };
    switch (result) {
      case 0xfe: failed(IGS_TEXT.dbAccess); break;
      case 0xff: failed(IGS_TEXT.anError); break;
      case 0: void messageInGame(IGS_TEXT.itemUsed, IGS_TEXT.hasBeenUsed); this.refreshStorage(); break;
      case 1: failed(IGS_TEXT.storageMissing); break;
      case 2: failed(IGS_TEXT.pcCafe); break;
      case 3: failed(IGS_TEXT.colorPlan); break;
      case 4: failed(IGS_TEXT.fixedPlan); break;
      case 21: failed(IGS_TEXT.inventoryFull); break;
      case 22: failed(IGS_TEXT.cannotUse); break;
      case 24: failed(IGS_TEXT.conflicting); break;
      default: void messageInGame(IGS_TEXT.error2, IGS_TEXT.unknown);
    }
  }
}

export function formatSaleRemaining(remainingMs: number): string {
  const isVi = currentLanguage() === 'vi';
  const totalSeconds = Math.max(0, Math.ceil(remainingMs / 1000));
  if (totalSeconds === 0) return isVi ? 'Hết hạn' : 'Sale ended';
  const days = Math.floor(totalSeconds / 86400);
  const hours = Math.floor((totalSeconds % 86400) / 3600);
  const minutes = Math.floor((totalSeconds % 3600) / 60);
  const seconds = totalSeconds % 60;
  if (days > 0) return isVi ? `Còn ${days}n ${hours}g` : `${days}d ${hours}h left`;
  if (hours > 0) return isVi ? `Còn ${hours}g ${minutes}p` : `${hours}h ${minutes}m left`;
  if (minutes > 0) return isVi ? `Còn ${minutes}p ${seconds}s` : `${minutes}m ${seconds}s left`;
  return isVi ? `Còn ${seconds}s` : `${seconds}s left`;
}
