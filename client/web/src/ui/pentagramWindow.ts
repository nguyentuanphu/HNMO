// HNMO Season 9 pentagram window (Ctrl+P) as the game's own one (Interface/GFx/Pentagram.ozg): the disc with the worn
// pentagram in the middle and its five places for errtels, their pictures, and below it what they do and the elements.
// A click on a free place puts an errtel in (the one on the cursor, or one chosen from the bag), a click on an errtel
// takes it out. The mixes, the level up and the rank up are in the mixing window (pentagramMixWindow.ts).
// Uses F5 5B (HnmoPentagramCommand) and F5 5C (HnmoPentagramState); elemental hits come as F5 5D (HnmoElementalHit).

import { currentLanguage, onLanguageChange } from '../i18n.js';
import { read } from '../net/packets.js';
import { bonusAgainst, elementName, elementsByStrength, encodePentagramCommand, PentagramCardSession, extractCard, hasMixDetails, optionText, pentagramTooltipTexts, setOptionText, setPentagramState, type MixCard, type PentagramBagItem, type PentagramState } from '../game/pentagram.js';
import type { Inventory } from '../game/inventory.js';
import { Storage } from '../game/inventory.js';
import { itemName } from '../game/items.js';
import { dismissConfirm, showConfirm } from './gameDialogs.js';
import { drawItem } from './itemIcons.js';
import type { ItemWindows } from './itemWindows.js';
import { FONT_FAMILY, getUiScalePercent } from './nativeText.js';
import { errtelLabel, pagedMenu, PentagramMixWindow, pictureItem } from './pentagramMixWindow.js';
import { setPicture } from './seasonNinePictures.js';
import { refusedInArena } from './serverAnswer.js';

export interface PentagramWindowOptions {
  /** Sends a finished packet (the pentagram command is built by `encodePentagramCommand`). */
  sendBytes: (bytes: Uint8Array) => void;
  message: (text: string) => void;
  /** Shows the elemental damage of a hit above its target. */
  elementalHit: (targetId: number, damage: number, element: number) => void;
  inventory: Inventory;
  itemWindows: ItemWindows;
}

const SUBCODE_STATE = 0x5c;
const SUBCODE_HIT = 0x5d;
const CMD = { Request: 1, Wear: 2, TakeOff: 3, Attach: 4 } as const;

function tx(en: string, vi: string): string {
  return currentLanguage() === 'vi' ? vi : en;
}

/** The player's text for a server result ("" for none). */
export function pentagramResultText(result: string | null | undefined): string {
  switch (result) {
    case 'Ok': return tx('Done.', 'Đã xong.');
    case 'Disabled': return tx('The pentagram system is off.', 'Hệ thống ngũ hành đang tắt.');
    case 'InvalidItem': return tx('That item can\'t be used here.', 'Không dùng được vật phẩm này.');
    case 'Occupied': return tx('That slot is already taken.', 'Ô này đã có đồ.');
    case 'Empty': return tx('Nothing is there.', 'Ô này đang trống.');
    case 'ElementMismatch': return tx('The element (or rank) doesn\'t match.', 'Nguyên tố (hoặc bậc) không khớp.');
    case 'BagFull': return tx('Make room in your bag first.', 'Hãy dọn chỗ trong túi đồ trước.');
    case 'SaveFailed': return tx('It couldn\'t be saved; nothing changed. Please try again.', 'Không lưu được, chưa có gì thay đổi. Vui lòng thử lại.');
    case 'WrongPlace': return tx('Do this at the pentagram NPC (or in a safe zone).', 'Hãy làm ở NPC ngũ hành (hoặc trong vùng an toàn).');
    case 'NotEnoughZen': return tx('Not enough Zen.', 'Không đủ Zen.');
    case 'MaximumReached': return tx('It is already at its highest level or rank.', 'Đã đạt cấp hoặc bậc cao nhất.');
    case 'Failed': return tx('The mix failed.', 'Ghép thất bại.');
    case 'Broken': return tx('The errtel broke while being taken out.', 'Errtel đã vỡ khi tháo ra.');
    case 'TermsChanged': return tx('The price, chance, place or items changed since you looked. Nothing was done; check the details again.', 'Giá, tỉ lệ, địa điểm hoặc vật phẩm đã thay đổi từ lúc bạn xem. Chưa làm gì; hãy xem lại chi tiết.');
    case 'MissingMaterials': return tx('A material is missing (or locked). Nothing was taken.', 'Thiếu vật liệu (hoặc vật liệu đang bị khóa). Chưa mất gì.');
    case 'Busy': return tx('Close the trade or mix window first.', 'Hãy đóng cửa sổ giao dịch hoặc ghép đồ trước.');
    case 'ErrtelsInside': return tx('Take all Errtels out of the pentagram first.', 'Hãy tháo hết Errtel ra khỏi ngũ hành trước.');
    default: return '';
  }
}

// The window's size and where its parts stand, in the pixels of the game's own layout.
const SIZE = { width: 327, height: 639 };
/** The layout was drawn for a screen of this height. */
const LAYOUT_HEIGHT = 768;
/** The names of the boxes this window asks with, so closing it closes them. */
const DIALOG = 'pentagram-dialog';
const LIGHT = 11;
/** Each place: the picture of the open place, the round place itself, its item, and its five lights for the rank. */
const PLACES = [
  { open: ['bg_3_5', 174, 81, 106, 85], at: [206, 84], item: [216, 95], light: 'light_green', lights: [[235, 85], [264, 107], [253, 139], [219, 139], [208, 107]] },
  { open: ['bg_3_4', 181, 164, 118, 78], at: [225, 166], item: [236, 178], light: 'light_red', lights: [[254, 168], [283, 190], [272, 222], [238, 222], [227, 190]] },
  { open: ['bg_3_3', 165, 221, 98, 97], at: [188, 242], item: [199, 254], light: 'light_orange', lights: [[217, 244], [245, 266], [235, 298], [201, 298], [190, 266]] },
  { open: ['bg_3_2', 107, 236, 78, 122], at: [111, 282], item: [122, 294], light: 'light_blue', lights: [[140, 284], [169, 306], [158, 338], [124, 338], [113, 306]] },
  { open: ['bg_3_1', 23, 228, 88, 113], at: [27, 265], item: [37, 277], light: 'light_purple', lights: [[56, 267], [85, 289], [74, 321], [40, 321], [29, 289]] },
] as const;
const ELEMENT_PICTURES: Record<number, string> = { 1: 'fire', 2: 'water', 3: 'land', 4: 'wind', 5: 'dark' };
const PLACE_SIZE = [72, 69] as const;
const INFO = { left: 15, top: 378 };

type Box = readonly [left: number, top: number, width: number, height: number];

export class PentagramWindow {
  private host: HTMLElement | null = null;
  private tab: 'info' | 'elements' = 'info';
  private state: PentagramState | null = null;
  /** The mix or extraction the player is looking at, not yet confirmed. */
  private readonly cards = new PentagramCardSession();
  private readonly mixes: PentagramMixWindow;
  /** Set when the server answered no state to the request: it doesn't know the pentagram window. */
  private unsupported = false;
  private waitTimer: ReturnType<typeof setTimeout> | null = null;
  /** Counts the openings, so a box which was asked for by an earlier one does nothing. */
  private session = 0;

  constructor(private readonly options: PentagramWindowOptions) {
    // A page restored from the BFCache is a connection that no longer exists: nothing shown may be confirmed.
    window.addEventListener('pageshow', (event) => { if ((event as PageTransitionEvent).persisted) this.reset(); });
    window.addEventListener('hnmo-connection-closed', () => { this.reset(); });
    window.addEventListener('resize', () => { this.place(); });
    window.addEventListener('keydown', (event) => { if (event.key === 'Escape' && this.isOpen()) this.close(); });
    onLanguageChange(() => { this.render(); this.mixes.refresh(); });
    this.mixes = new PentagramMixWindow({
      itemWindows: options.itemWindows,
      inventory: options.inventory,
      state: () => this.state,
      look: (card) => { this.cards.show(card); },
      confirm: (card) => { this.confirm(card); },
    });
    const placed = options.itemWindows.onPlaced;
    options.itemWindows.onPlaced = () => { placed(); this.place(); };
    const toggled = options.itemWindows.onBagToggle;
    options.itemWindows.onBagToggle = (open) => { toggled(open); this.place(); };
  }

  public isOpen(): boolean {
    return this.host !== null;
  }

  public open(): void {
    if (refusedInArena()) return;
    this.show();
    this.send(CMD.Request);
    if (!this.state) {
      this.clearWait();
      this.waitTimer = setTimeout(() => {
        this.waitTimer = null;
        if (this.state) return;
        this.unsupported = true;
        this.render();
      }, 5000);
    }
  }

  public close(): void {
    this.session++;
    dismissConfirm(DIALOG);
    if (!this.mixes.isOpen) this.cards.clear();
    this.clearWait();
    this.options.itemWindows.tooltip.hide();
    this.host?.remove();
    this.host = null;
  }

  /** The connection is gone (or the page came back from the BFCache): the state and any card shown are dropped. */
  public reset(): void {
    this.session++;
    this.mixes.close();
    this.cards.reset();
    this.state = null;
    this.unsupported = false;
    this.clearWait();
    this.render();
  }

  /** The card the player is looking at (for tests and the confirmation check). */
  public currentCard(): MixCard | null {
    return this.cards.card;
  }

  private clearWait(): void {
    if (this.waitTimer) clearTimeout(this.waitTimer);
    this.waitTimer = null;
  }

  public toggle(): void {
    if (this.isOpen()) this.close();
    else this.open();
  }

  /** Handles F5 5C and F5 5D; returns whether the packet was one of them. */
  public handle(bytes: Uint8Array): boolean {
    if (bytes.length >= 5 && bytes[0] === 0xc2 && bytes[3] === 0xf5 && bytes[4] === SUBCODE_STATE) {
      const parsed = read('ServerToClient', 'HnmoPentagramState', bytes);
      let next: PentagramState;
      try {
        next = JSON.parse(typeof parsed.Json === 'string' ? parsed.Json : '') as PentagramState;
      } catch {
        return true; // Malformed JSON.
      }

      this.state = next;
      this.unsupported = false;
      this.clearWait();
      setPentagramState(next);
      const text = pentagramResultText(next.result);
      if (text) this.options.message(text);
      // An answer to an action ends the card; a plain refresh keeps it only while its terms are still the same.
      if (this.cards.setState(next, !!next.result) && !this.mixes.isOpen) this.options.message(pentagramResultText('TermsChanged'));
      this.mixes.refresh();
      if (next.open && !this.mixes.isOpen && !refusedInArena()) void this.mixes.open();
      this.render();
      return true;
    }

    if (bytes.length >= 11 && bytes[0] === 0xc1 && bytes[2] === 0xf5 && bytes[3] === SUBCODE_HIT) {
      const parsed = read('ServerToClient', 'HnmoElementalHit', bytes);
      this.options.elementalHit(Number(parsed.TargetId ?? 0), Number(parsed.Damage ?? 0), Number(parsed.Element ?? 0));
      return true;
    }

    return false;
  }

  /** Sends the command of an action; 5 to 8 only with a token (see confirm). Returns whether a packet went out. */
  private send(action: number, slot = 0, index = 0, terms?: number): boolean {
    const bytes = encodePentagramCommand(action, slot, index, terms);
    if (!bytes) return false;
    this.options.sendBytes(bytes);
    return true;
  }

  private confirm(card: MixCard): void {
    // The terms the player saw go with the request: the server refuses it when anything differs.
    const bytes = this.cards.confirm(card);
    if (bytes) this.options.sendBytes(bytes);
    else this.options.message(pentagramResultText('TermsChanged'));
  }

  /** The bag item on the cursor, taken off it; null when there is none. */
  private takePicked(): PentagramBagItem | null {
    const { itemWindows } = this.options;
    const source = itemWindows.picked.source;
    if (!source) return null;
    itemWindows.picked.drop();
    itemWindows.refresh();
    return source.storage === Storage.INVENTORY ? this.state?.items.find((item) => item.slot === source.slot) ?? null : null;
  }

  private async clickMiddle(): Promise<void> {
    const state = this.state;
    if (!state?.enabled) return;
    const holding = this.options.itemWindows.picked.source !== null;
    const held = this.takePicked();
    if (state.worn) {
      if (holding) this.options.message(pentagramResultText('Occupied'));
      else this.send(CMD.TakeOff);
      return;
    }

    if (holding) {
      if (held?.errtels) this.send(CMD.Wear, held.slot);
      else this.options.message(pentagramResultText('InvalidItem'));
      return;
    }

    const items = state.items.filter((item) => item.errtels);
    const item = await this.chooseItem(items, tx('Wear a pentagram', 'Đeo ngũ hành'), (entry) => tx(`Pentagram (${elementName(entry.element)})`, `Ngũ hành (${elementName(entry.element)})`), tx('There is no pentagram in your bag.', 'Trong túi không có ngũ hành.'));
    if (item) this.send(CMD.Wear, item.slot);
  }

  private async clickPlace(index: number): Promise<void> {
    const state = this.state;
    const worn = state?.worn;
    if (!state || !worn || index >= worn.usable) return;
    const holding = this.options.itemWindows.picked.source !== null;
    const held = this.takePicked();
    if (worn.errtels[index]) {
      if (holding) this.options.message(pentagramResultText('Occupied'));
      else await this.askTakeOut(state, index);
      return;
    }

    if (holding) {
      if (!held?.errtel) this.options.message(pentagramResultText('InvalidItem'));
      else if (held.element !== worn.element) this.options.message(pentagramResultText('ElementMismatch'));
      else this.send(CMD.Attach, held.slot, index);
      return;
    }

    const items = state.items.filter((item) => item.errtel && item.element === worn.element);
    const item = await this.chooseItem(items, tx('Put an Errtel in', 'Gắn Errtel'), errtelLabel, tx(`There is no Errtel of the element ${elementName(worn.element)} in your bag.`, `Trong túi không có Errtel hệ ${elementName(worn.element)}.`));
    if (item) this.send(CMD.Attach, item.slot, index);
  }

  private async chooseItem(items: PentagramBagItem[], title: string, label: (item: PentagramBagItem) => string, none: string): Promise<PentagramBagItem | null> {
    if (items.length === 0) {
      await showConfirm({ tag: DIALOG, lines: [none] });
      return null;
    }

    const session = this.session;
    const index = await pagedMenu(title, items.map(label), DIALOG);
    return index !== null && session === this.session ? items[index] ?? null : null;
  }

  private async askTakeOut(state: PentagramState, index: number): Promise<void> {
    const card = hasMixDetails(state) ? extractCard(state, index) : null;
    if (!card) return;
    const session = this.session;
    this.cards.show(card);
    const answer = await showConfirm({
      tag: DIALOG, title: card.title, severity: 'warning', showCancel: true, item: pictureItem(12, state.worn?.errtels[index]?.number ?? 0),
      lines: [...card.lines.slice(0, 4).map((entry) => `${entry.label}: ${entry.text}`), ...(card.warning ? [{ text: card.warning, bold: true }] : [])],
      primaryLabel: tx('OK', 'Đồng ý'), cancelLabel: tx('Cancel', 'Hủy'),
    });
    if (session !== this.session) return;
    if (answer.button === 'primary') this.confirm(card);
    else this.cards.clear();
  }

  private show(): void {
    if (!this.host) {
      const host = document.createElement('div');
      // The class the game's windows have: a click with an item on the cursor doesn't drop it on the ground here.
      host.className = 'rml-document hnmo-pentagram-window';
      host.setAttribute('role', 'dialog');
      Object.assign(host.style, {
        position: 'fixed', zIndex: '27', width: `${SIZE.width}px`, height: `${SIZE.height}px`, transformOrigin: 'left top',
        color: '#e6dcc8', font: `12px ${FONT_FAMILY}, sans-serif`, userSelect: 'none', touchAction: 'manipulation',
      });
      host.addEventListener('pointerdown', (event) => { event.stopPropagation(); });
      host.addEventListener('contextmenu', (event) => { event.preventDefault(); });
      this.host = host;
      this.options.itemWindows.parent.append(host);
    }

    this.place();
    this.render();
  }

  /** Left of the docked panels while there is room, else in the middle; never larger than the screen. */
  private place(): void {
    if (!this.host) return;
    const { innerWidth: width, innerHeight: height } = window;
    const wanted = Math.max(height / LAYOUT_HEIGHT, 0.9) * getUiScalePercent() / 100;
    const scale = Math.min(wanted, width / SIZE.width, height / SIZE.height);
    const { bag, extension, vault, shop, trade, docked } = this.options.itemWindows;
    const panels = [bag, extension, vault, shop, trade, ...docked.map((entry) => entry.window)].filter((entry) => entry.isOpen);
    const beside = Math.min(...panels.map((entry) => entry.panel.getBoundingClientRect().left)) - SIZE.width * scale;
    const left = panels.length > 0 && beside >= 0 ? beside : (width - SIZE.width * scale) / 2;
    Object.assign(this.host.style, { left: `${left}px`, top: `${Math.max(0, (height - SIZE.height * scale) / 2)}px`, transform: `scale(${scale})` });
  }

  private part(box: Box, picture?: string): HTMLDivElement {
    const element = document.createElement('div');
    this.lay(element, box);
    element.style.pointerEvents = 'none';
    if (picture) setPicture(element, picture);
    this.host!.append(element);
    return element;
  }

  private lay(element: HTMLElement, [left, top, width, height]: Box): void {
    Object.assign(element.style, { position: 'absolute', left: `${left}px`, top: `${top}px`, width: `${width}px`, height: `${height}px` });
  }

  private text(box: Box, text: string, style: Partial<CSSStyleDeclaration> = {}): HTMLDivElement {
    const element = this.part(box);
    element.textContent = text;
    Object.assign(element.style, { textAlign: 'center', whiteSpace: 'nowrap', textShadow: '1px 1px 1px #000' }, style);
    return element;
  }

  private button(box: Box, name: string, label: string, onClick: () => void): HTMLButtonElement {
    const button = document.createElement('button');
    this.lay(button, box);
    button.type = 'button';
    button.dataset.part = name;
    button.setAttribute('aria-label', label);
    Object.assign(button.style, { margin: '0', padding: '0', border: '0', background: 'none', color: 'inherit', font: 'inherit', cursor: 'pointer' });
    button.addEventListener('click', onClick);
    this.host!.append(button);
    return button;
  }

  /** A button with the game's picture, which has its own look under the mouse. */
  private pictureButton(box: Box, name: string, label: string, pictures: readonly [string, string], onClick: () => void): HTMLButtonElement {
    const button = this.button(box, name, label, onClick);
    setPicture(button, pictures[0]);
    for (const type of ['pointerenter', 'focus']) button.addEventListener(type, () => { setPicture(button, pictures[1]); });
    for (const type of ['pointerleave', 'blur']) button.addEventListener(type, () => { setPicture(button, pictures[0]); });
    return button;
  }

  /** The picture of an item in a square of the window. */
  private itemPicture([left, top, size]: readonly [number, number, number], number: number): void {
    const item = pictureItem(12, number);
    const cell = size / Math.max(item.width, item.height);
    const canvas = document.createElement('canvas');
    this.lay(canvas, [left + (size - item.width * cell) / 2, top + (size - item.height * cell) / 2, item.width * cell, item.height * cell]);
    canvas.style.pointerEvents = 'none';
    canvas.width = Math.round(item.width * cell * 2);
    canvas.height = Math.round(item.height * cell * 2);
    this.host!.append(canvas);
    void drawItem(canvas, item, { pixelsPerReference: canvas.width / (item.width * 20) }).catch((error: unknown) => { console.warn('Interface', error); });
  }

  /** The item's tooltip while the pointer is on it. */
  private explain(button: HTMLElement, number: number, lines: { text: string; color: string }[]): void {
    const { tooltip, picked } = this.options.itemWindows;
    button.addEventListener('pointerenter', () => {
      if (!picked.source) void tooltip.show(pictureItem(12, number), button.getBoundingClientRect(), lines as Parameters<typeof tooltip.show>[2]);
    });
    button.addEventListener('pointerleave', () => { tooltip.hide(); });
  }

  private render(): void {
    const host = this.host;
    if (!host) return;
    const focused = document.activeElement instanceof HTMLElement && host.contains(document.activeElement) ? document.activeElement.dataset.part : undefined;
    this.options.itemWindows.tooltip.hide();
    host.replaceChildren();
    host.setAttribute('aria-label', tx('Pentagram', 'Ngũ hành'));
    this.part([0, 0, 327, 73], 'popup_01_1');
    this.part([3, 73, 321, 180], 'popup_bg01');
    this.part([0, 253, 327, 386], 'popup_bg03');
    this.part([3, 73, 321, 288], 'pentagram_bg_2');
    this.part([76, 132, 111, 111], 'pentagram_bg_3');
    this.part([13, 352, 300, 34], 'war_bg_centerline');
    this.text([40, 44, 230, 18], tx('Pentagram', 'Ngũ hành'), { fontWeight: '700' });
    this.pictureButton([272, 42, 19, 19], 'close', tx('Close', 'Đóng'), ['btn_close01', 'btn_close02'], () => { this.close(); });

    const state = this.state;
    if (!state?.enabled) {
      this.note(!state && this.unsupported
        ? tx('This server does not support the pentagram window yet (no answer). Reload the game page or ask the host to update the server.', 'Máy chủ này chưa hỗ trợ cửa sổ ngũ hành (không có phản hồi). Hãy tải lại trang game hoặc nhờ chủ máy chủ cập nhật.')
        : state ? tx('The pentagram system is off in this realm.', 'Hệ thống ngũ hành đang tắt ở máy chủ này.') : tx('Loading…', 'Đang tải…'));
    } else {
      this.renderDisc(state);
      this.renderInfo(state);
    }

    if (focused) host.querySelector<HTMLElement>(`[data-part="${focused}"]`)?.focus({ preventScroll: true });
  }

  private renderDisc(state: PentagramState): void {
    const worn = state.worn;
    const middle = this.button([94, 150, 75, 75], 'middle', worn ? tx(`${itemName(12, worn.number)}, take off`, `${itemName(12, worn.number)}, tháo ra`) : tx('Wear a pentagram', 'Đeo ngũ hành'), () => { void this.clickMiddle(); });
    if (worn) {
      this.itemPicture([94, 150, 75], worn.number);
      this.explain(middle, worn.number, pentagramTooltipTexts(worn));
    }

    PLACES.forEach((place, index) => {
      // A place which the pentagram doesn't have stays dark, as the disc is painted.
      if (!worn || index >= worn.usable) return;
      const errtel = worn.errtels[index] ?? null;
      const [picture, ...box] = place.open;
      this.part(box, picture);
      const label = errtel
        ? tx(`Place ${index + 1}: ${itemName(12, errtel.number)}, take out`, `Ô ${index + 1}: ${itemName(12, errtel.number)}, tháo ra`)
        : tx(`Place ${index + 1}: put an Errtel in`, `Ô ${index + 1}: gắn Errtel`);
      const button = this.button([...place.at, ...PLACE_SIZE], `place${index}`, label, () => { void this.clickPlace(index); });
      if (!errtel) {
        // With an errtel on the cursor the place says whether it takes it.
        button.addEventListener('pointerenter', () => {
          const source = this.options.itemWindows.picked.source;
          if (!source) return;
          const held = source.storage === Storage.INVENTORY ? state.items.find((item) => item.slot === source.slot) : undefined;
          setPicture(button, held?.errtel && held.element === worn.element ? 'slot_green' : 'slot_red');
        });
        button.addEventListener('pointerleave', () => { delete button.dataset.picture; button.style.backgroundImage = ''; });
        return;
      }

      this.itemPicture([...place.item, 50], errtel.number);
      errtel.options.slice(0, place.lights.length).forEach((_option, rank) => { this.part([...place.lights[rank]!, LIGHT, LIGHT], place.light); });
      this.explain(button, errtel.number, pentagramTooltipTexts({ slot: 0, number: errtel.number, element: errtel.element, errtel }));
    });
  }

  private renderInfo(state: PentagramState): void {
    const { left, top } = INFO;
    this.part([left, top + 28, 293, 9], 'popup_line_m');
    const tabs = [['info', tx('Effects', 'Hiệu quả'), 14], ['elements', tx('Elements', 'Nguyên tố'), 123]] as const;
    for (const [tab, label, x] of tabs) {
      const chosen = this.tab === tab;
      const button = this.pictureButton([left + x, top, 108, 31], tab, label, [chosen ? 'miniwindow_tap02' : 'miniwindow_tap01', 'miniwindow_tap02'], () => { this.tab = tab; this.render(); });
      button.textContent = label;
      button.setAttribute('aria-pressed', String(chosen));
    }

    if (this.tab === 'elements') this.renderElements(state);
    else this.renderEffects(state);
  }

  private renderEffects(state: PentagramState): void {
    const worn = state.worn;
    const lines = worn ? pentagramLines(worn) : [tx('No pentagram is worn. Click the middle of the disc to wear one.', 'Chưa đeo ngũ hành. Bấm vào giữa vòng tròn để đeo.')];
    const list = this.note(lines.join('\n'), hasMixDetails(state) ? 146 : 180);
    list.dataset.part = 'effects';
    if (!hasMixDetails(state)) return;
    const label = tx('Errtel mixes', 'Ghép Errtel');
    this.pictureButton([110, 582, 108, 31], 'mixes', label, ['miniwindow_tap01', 'miniwindow_tap02'], () => { void this.mixes.open(); }).textContent = label;
  }

  /** The wearer's element among the others: weak against the left ones, strong against the right ones. */
  private renderElements(state: PentagramState): void {
    const worn = state.worn;
    const elements = worn ? elementsByStrength(worn.element) : [];
    if (!worn || elements.length === 0) {
      this.note(tx('No pentagram is worn.', 'Chưa đeo ngũ hành.'));
      return;
    }

    const { left, top } = INFO;
    this.text([left + 13, top + 40, 92, 15], tx('Weak against', 'Yếu trước'), { textAlign: 'left' });
    this.text([left + 114, top + 40, 68, 15], tx('Your own', 'Của bạn'));
    this.text([left + 187, top + 40, 95, 15], tx('Strong against', 'Mạnh trước'), { textAlign: 'right' });
    this.part([left + 14, top + 56, 268, 18], 'colorbar');
    this.part([left + 13, top + 161, 23, 26], 'iconmini_01');
    this.part([left + 13, top + 201, 23, 26], 'iconmini_02');
    elements.forEach((element, i) => {
      const x = left + 43 + i * 49;
      const bonus = bonusAgainst(worn, element);
      this.text([x - 7, top + 86, 48, 15], elementName(element), { fontSize: '11px' });
      this.part([x, top + 105, 34, 34], ELEMENT_PICTURES[element]);
      this.text([x - 7, top + 166, 48, 15], `+${bonus.attack}%`);
      this.text([x - 7, top + 206, 48, 15], `+${bonus.defense}%`);
    });
  }

  /** Text in the lower part of the window; it scrolls when it's long. */
  private note(text: string, height = 180): HTMLDivElement {
    const note = this.text([INFO.left + 14, INFO.top + 42, 268, height], text, { textAlign: 'left', whiteSpace: 'pre-line', overflowY: 'auto', pointerEvents: 'auto', lineHeight: '17px' });
    note.tabIndex = 0;
    note.style.setProperty('scrollbar-width', 'none');
    return note;
  }
}

/** What the worn pentagram and its errtels do, a line for each. */
export function pentagramLines(worn: NonNullable<PentagramState['worn']>): string[] {
  const lines = [`${itemName(12, worn.number)} (${elementName(worn.element)})`];
  for (const option of worn.set ?? []) lines.push(`${tx('Set', 'Bộ')}: ${setOptionText(option, (number) => itemName(12, number))}`);
  worn.errtels.slice(0, worn.usable).forEach((errtel, index) => {
    if (errtel) lines.push(`${index + 1}. ${itemName(12, errtel.number)}`, ...errtel.options.map((option) => `    ${optionText(option)}`));
    else lines.push(`${index + 1}. ${tx('empty', 'trống')}`);
  });
  return lines;
}
