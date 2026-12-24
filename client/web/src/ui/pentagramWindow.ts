// HNMO Season 9 pentagram window (Ctrl+P): the worn pentagram with its element and errtel slots, the pentagrams and
// errtels of the bag, wearing and taking off, putting errtels in and taking them out, and the errtel mixes.
// Uses F5 5B (HnmoPentagramCommand) and F5 5C (HnmoPentagramState); elemental hits come as F5 5D (HnmoElementalHit).
// The desktop client has no pentagram window, so this follows the web game's HNMO panels (see jewelBankWindow.ts).

import { currentLanguage, onLanguageChange } from '../i18n.js';
import { read } from '../net/packets.js';
import { elementName, encodePentagramCommand, PentagramCardSession, extractCard, hasMixDetails, levelUpCard, optionText, rankUpCard, setPentagramState, type MixCard, type PentagramErrtel, type PentagramState } from '../game/pentagram.js';
import { createHnmoPanel, type HnmoPanel } from './hnmoPanel.js';
import { refusedInArena } from './serverAnswer.js';

export interface PentagramWindowOptions {
  /** Sends a finished packet (the pentagram command is built by `encodePentagramCommand`). */
  sendBytes: (bytes: Uint8Array) => void;
  message: (text: string) => void;
  /** Tells the server that the NPC's dialog is closed (CloseNpcRequest). */
  closeNpc: () => void;
  /** Shows the elemental damage of a hit above its target. */
  elementalHit: (targetId: number, damage: number, element: number) => void;
}

const SUBCODE_STATE = 0x5c;
const SUBCODE_HIT = 0x5d;
const CMD = { Request: 1, Wear: 2, TakeOff: 3, Attach: 4, Remove: 5, LevelUp: 6, RankUp: 7 } as const;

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
    default: return '';
  }
}

export class PentagramWindow {
  private readonly panel: HnmoPanel;
  private state: PentagramState | null = null;
  /** The mix or extraction the player is looking at, not yet confirmed. */
  private readonly cards = new PentagramCardSession();
  /** Set when the server answered no state to the request: it doesn't know the pentagram window. */
  private unsupported = false;
  /** Whether an NPC opened the window: its dialog on the server ends with the window. */
  private openedByNpc = false;
  private waitTimer: ReturnType<typeof setTimeout> | null = null;

  constructor(private readonly options: PentagramWindowOptions) {
    // A page restored from the BFCache is a connection that no longer exists: nothing shown may be confirmed.
    window.addEventListener('pageshow', (event) => { if ((event as PageTransitionEvent).persisted) this.reset(); });
    window.addEventListener('hnmo-connection-closed', () => { this.reset(); });
    this.panel = createHnmoPanel('hnmo-pentagram-panel', tx('Pentagram (Ctrl+P)', 'Ngũ Hành (Ctrl+P)'), () => this.endNpcDialog());
    onLanguageChange(() => {
      this.panel.setTitle(tx('Pentagram (Ctrl+P)', 'Ngũ Hành (Ctrl+P)'));
      if (this.panel.isOpen()) this.render();
    });
  }

  public isOpen(): boolean {
    return this.panel.isOpen();
  }

  public open(): void {
    if (refusedInArena()) return;
    this.panel.open();
    this.send(CMD.Request);
    this.render();
    // A server that sends no pentagram state (an older one) is told to the player instead of "Loading…" for ever.
    this.clearWait();
    if (!this.state) {
      this.waitTimer = setTimeout(() => {
        this.waitTimer = null;
        if (!this.state) {
          this.unsupported = true;
          if (this.panel.isOpen()) this.render();
        }
      }, 6000);
    }
  }

  public close(): void {
    this.cards.clear();
    this.clearWait();
    this.panel.close();
  }

  /** The window is gone (its own button and Escape close the panel, too): the NPC's dialog ends. */
  private endNpcDialog(): void {
    if (!this.openedByNpc) return;
    this.openedByNpc = false;
    this.options.closeNpc();
  }

  /** The connection is gone (or the page came back from the BFCache): the state and any card shown are dropped. */
  public reset(): void {
    this.cards.reset();
    this.openedByNpc = false;
    this.state = null;
    this.unsupported = false;
    this.clearWait();
    if (this.panel.isOpen()) this.render();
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
    if (this.panel.isOpen()) this.close();
    else this.open();
  }

  /** Handles F5 5C and F5 5D; returns whether the packet was one of them. */
  public handle(bytes: Uint8Array): boolean {
    if (bytes.length >= 5 && bytes[0] === 0xc2 && bytes[3] === 0xf5 && bytes[4] === SUBCODE_STATE) {
      const parsed = read('ServerToClient', 'HnmoPentagramState', bytes);
      const json = typeof parsed.Json === 'string' ? parsed.Json : '';
      try {
        const next = JSON.parse(json) as PentagramState;
        this.state = next;
        this.unsupported = false;
        this.clearWait();
        setPentagramState(next);
        const text = pentagramResultText(next.result);
        if (text) this.options.message(text);
        // An answer to an action ends the card; a plain refresh keeps it only while its terms are still the same.
        if (this.cards.setState(next, !!next.result)) this.options.message(pentagramResultText('TermsChanged'));
        if (next.open) {
          this.openedByNpc = true;
          this.panel.open();
        }

        if (this.panel.isOpen()) this.render();
      } catch {
        // Ignore malformed JSON.
      }

      return true;
    }

    if (bytes.length >= 11 && bytes[0] === 0xc1 && bytes[2] === 0xf5 && bytes[3] === SUBCODE_HIT) {
      const parsed = read('ServerToClient', 'HnmoElementalHit', bytes);
      this.options.elementalHit(Number(parsed.TargetId ?? 0), Number(parsed.Damage ?? 0), Number(parsed.Element ?? 0));
      return true;
    }

    return false;
  }

  /** Sends the command of an action; 5 to 7 only with a token (see confirm). Returns whether a packet went out. */
  private send(action: number, slot = 0, index = 0, terms?: number): boolean {
    const bytes = encodePentagramCommand(action, slot, index, terms);
    if (!bytes) return false;
    this.options.sendBytes(bytes);
    return true;
  }

  private showCard(card: MixCard | null): void {
    this.cards.show(card);
    this.render();
  }

  private confirm(card: MixCard): void {
    // The terms the player saw go with the request: the server refuses it when anything differs.
    const bytes = this.cards.confirm(card);
    if (bytes) this.options.sendBytes(bytes);
    else this.options.message(pentagramResultText('TermsChanged'));
    this.render();
  }

  private renderCard(card: MixCard): HTMLElement {
    const box = document.createElement('div');
    box.className = 'hnmo-card';
    const head = document.createElement('h4');
    head.textContent = card.title;
    box.append(head);
    for (const line of card.lines) {
      const p = document.createElement('div');
      const label = document.createElement('b');
      label.textContent = `${line.label}: `;
      p.append(label, document.createTextNode(line.text));
      box.append(p);
    }

    if (card.warning) {
      const warning = document.createElement('div');
      warning.style.color = '#ffb347';
      warning.style.fontWeight = '700';
      warning.textContent = `⚠ ${card.warning}`;
      box.append(warning);
    }

    const confirm = this.button(tx('Confirm', 'Xác nhận'), () => this.confirm(card));
    confirm.classList.add('hnmo-btn-primary');
    box.append(this.row('', confirm, this.button(tx('Cancel', 'Hủy'), () => this.showCard(null))));
    return box;
  }

  private button(text: string, onClick: () => void): HTMLButtonElement {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'hnmo-btn';
    b.textContent = text;
    b.addEventListener('click', onClick);
    return b;
  }

  private row(text: string, ...buttons: HTMLButtonElement[]): HTMLDivElement {
    const div = document.createElement('div');
    div.className = 'hnmo-row';
    const span = document.createElement('span');
    span.textContent = text;
    div.append(span, ...buttons);
    return div;
  }

  private errtelText(errtel: PentagramErrtel): string {
    return `${elementName(errtel.element)} — ${errtel.options.map(optionText).join(', ')}`;
  }

  private render(): void {
    const body = this.panel.body;
    body.replaceChildren();
    const s = this.state;
    if (!s || !s.enabled) {
      const p = document.createElement('p');
      p.className = 'hnmo-muted';
      p.textContent = !s && this.unsupported
        ? tx('This server does not support the pentagram window yet (no answer). Reload the game page or ask the host to update the server.', 'Máy chủ này chưa hỗ trợ cửa sổ ngũ hành (không có phản hồi). Hãy tải lại trang game hoặc nhờ chủ máy chủ cập nhật.')
        : s ? tx('The pentagram system is off in this realm.', 'Hệ thống ngũ hành đang tắt ở máy chủ này.') : tx('Loading…', 'Đang tải…');
      body.append(p);
      return;
    }

    const worn = s.worn;
    const details = hasMixDetails(s);
    if (!details) {
      const note = document.createElement('p');
      note.className = 'hnmo-muted';
      note.textContent = tx('No details yet: this server does not send the price and chance of mixes, so Level up, Rank up and Take out are hidden.', 'Chưa có chi tiết: máy chủ này chưa gửi giá và tỉ lệ ghép, nên các nút Nâng cấp, Nâng bậc và Tháo đã được ẩn.');
      body.append(note);
    } else if (this.cards.card) {
      body.append(this.renderCard(this.cards.card));
    }

    const title = document.createElement('h4');
    title.textContent = worn
      ? `${tx('Worn pentagram', 'Ngũ hành đang đeo')}: ${elementName(worn.element)}`
      : tx('No pentagram worn', 'Chưa đeo ngũ hành');
    body.append(title);
    if (worn) {
      body.append(this.row('', this.button(tx('Take off', 'Tháo ra'), () => this.send(CMD.TakeOff))));
      for (let i = 0; i < worn.usable; i++) {
        const errtel = worn.errtels[i] ?? null;
        const label = `${tx('Slot', 'Ô')} ${i + 1}: ${errtel ? this.errtelText(errtel) : tx('empty', 'trống')}`;
        const open = details && errtel ? extractCard(s, i) : null;
        body.append(open
          ? this.row(label, this.button(tx('Take out…', 'Tháo…'), () => this.showCard(open)))
          : this.row(label));
      }
    }

    const bagTitle = document.createElement('h4');
    bagTitle.textContent = tx('In the bag', 'Trong túi đồ');
    body.append(bagTitle);
    for (const item of s.items) {
      if (item.errtels) {
        body.append(this.row(`${tx('Pentagram', 'Ngũ hành')} ${elementName(item.element)}`, this.button(tx('Wear', 'Đeo'), () => this.send(CMD.Wear, item.slot))));
        continue;
      }

      if (!item.errtel) continue;
      const buttons: HTMLButtonElement[] = [];
      if (worn && worn.element === item.element) {
        const free = worn.errtels.slice(0, worn.usable).findIndex((errtel) => !errtel);
        if (free >= 0) buttons.push(this.button(tx('Put in', 'Gắn vào'), () => this.send(CMD.Attach, item.slot, free)));
      }

      const levelUp = details ? levelUpCard(s, item) : null;
      if (levelUp) buttons.push(this.button(tx('Level up…', 'Nâng cấp…'), () => this.showCard(levelUp)));
      const rankUp = details ? rankUpCard(s, item) : null;
      if (rankUp) buttons.push(this.button(tx('Rank up…', 'Nâng bậc…'), () => this.showCard(rankUp)));
      body.append(this.row(`Errtel ${this.errtelText(item.errtel)}`, ...buttons));
    }
  }
}
