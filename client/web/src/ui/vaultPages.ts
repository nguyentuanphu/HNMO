// HNMO's vault pages: a row of page buttons above the open vault window (an HNMO extra; the desktop has one vault).
// Uses F5 4E (HnmoVaultPageCommand: 0 state, 1 switch page, 2 buy a page) and F5 4F (HnmoVaultPageState, JSON).
// A switch makes the server send the new page's items to the open vault window.

import { read, type PacketValues } from '../net/packets.js';
import { currentLanguage, onLanguageChange } from '../i18n.js';
import { confirmInGame } from './confirmDialog.js';
import { ensureGameArt } from './gameArt.js';
import { isTouchViewport } from './rml.js';
import { syncSeasonNineLook } from './seasonNineLook.js';

/** What the server says about the account's vault pages. */
export interface VaultPageState {
  enabled: boolean;
  /** The page in use, 0-based. */
  active: number;
  /** How many pages the account has (free, VIP and bought). */
  unlocked: number;
  /** The most pages an account can have. */
  max: number;
  /** The price of one more page (0: not for sale). */
  price: number;
  coinType: string;
  balance: number;
  success?: boolean | null;
  message?: string | null;
}

type Send = (name: string, fields: PacketValues) => void;

const COIN_NAMES: Record<string, [string, string]> = {
  WCoinC: ['WCoin (C)', 'WCoin (C)'],
  WCoinP: ['WCoin (P)', 'WCoin (P)'],
  GoblinPoints: ['Goblin Points', 'Điểm Goblin'],
};

export interface VaultPagesBox {
  left: number;
  top: number;
  right: number;
  bottom: number;
  width: number;
  height: number;
}

/** Places the vault pages toolbar beside Storage on wide viewports or horizontally above it when the left margin is tight (portrait phone). */
export function computeVaultPagesPosition(options: {
  anchorRect: VaultPagesBox;
  viewport: { width: number; height: number };
  verticalSize: { width: number; height: number };
  horizontalSize: { width: number; height: number };
  touchHud?: boolean;
}): { left: number; top: number; layout: 'side' | 'above' | 'below' } {
  const { anchorRect, viewport, verticalSize, horizontalSize, touchHud = false } = options;
  const gap = 6;
  const margin = 6;

  // Prefer left of Storage when wide enough (desktop 1280x720+, landscape phone 844x390).
  if (anchorRect.left >= verticalSize.width + gap + margin) {
    const minTop = touchHud ? 56 : margin;
    const rawTop = Math.round(anchorRect.top + Math.min(40, anchorRect.height * 0.08));
    const clampedTop = Math.min(
      Math.max(minTop, rawTop),
      Math.max(margin, viewport.height - verticalSize.height - margin),
    );
    return {
      left: Math.round(anchorRect.left - verticalSize.width - gap),
      top: clampedTop,
      layout: 'side',
    };
  }

  // Portrait phone (390x844): Storage reaches the left edge; sit cleanly above it without overlapping Storage or top HUD.
  if (anchorRect.top >= horizontalSize.height + gap + margin) {
    return {
      left: Math.max(margin, Math.min(viewport.width - horizontalSize.width - margin, Math.round(anchorRect.left))),
      top: Math.max(margin, Math.round(anchorRect.top - horizontalSize.height - gap)),
      layout: 'above',
    };
  }

  if (viewport.height - anchorRect.bottom >= horizontalSize.height + gap + margin) {
    return {
      left: Math.max(margin, Math.min(viewport.width - horizontalSize.width - margin, Math.round(anchorRect.left))),
      top: Math.round(anchorRect.bottom + gap),
      layout: 'below',
    };
  }

  return {
    left: Math.max(margin, Math.round(anchorRect.left + 8)),
    top: Math.max(margin, Math.round(anchorRect.top + 8)),
    layout: 'above',
  };
}

export class VaultPages {
  readonly bar: HTMLDivElement;
  state: VaultPageState | null = null;
  visible = false;
  /** A switch or purchase was sent and not answered yet: the buttons wait. */
  busy = false;

  constructor(private readonly options: {
    send: Send;
    message: (text: string) => void;
    /** Where the vault window is on the screen (null while it isn't shown). */
    anchor: () => DOMRect | null;
    parent?: HTMLElement;
    /** An extra element at the end of the bar (the item stacks button). */
    extra?: HTMLElement;
    /** The page in use changes (a switch was sent, or the server answered with another page): each page has its own zen. */
    pageChanged?: () => void;
    /** Notifies docked controls (e.g. Add Stats button) when the bar moves or hides. */
    onPlaced?: () => void;
  }) {
    ensureGameArt();
    this.bar = document.createElement('div');
    this.bar.className = 'hnmo-vault-pages';
    this.bar.hidden = true;
    this.bar.setAttribute('role', 'toolbar');
    (options.parent ?? document.body).append(this.bar);
    syncSeasonNineLook(this.bar);
    window.addEventListener('resize', () => this.place());
    onLanguageChange(() => {
      if (!this.bar.hidden) this.render();
    });
  }

  private vi(): boolean {
    return currentLanguage() === 'vi';
  }

  /** The vault window opened: ask for the pages. */
  show(): void {
    this.visible = true;
    this.busy = false;
    syncSeasonNineLook(this.bar);
    this.options.send('HnmoVaultPageCommand', { Action: 0, Page: 0 });
    this.render();
  }

  /** The vault window closed. */
  hide(): void {
    this.visible = false;
    this.bar.hidden = true;
    this.options.onPlaced?.();
  }

  switchTo(page: number): void {
    if (this.busy || !this.state || page === this.state.active || page >= this.state.unlocked) return;
    this.busy = true;
    this.options.pageChanged?.();
    this.options.send('HnmoVaultPageCommand', { Action: 1, Page: page });
    this.render();
  }

  async buy(): Promise<void> {
    const state = this.state;
    if (this.busy || !state || state.price <= 0 || state.unlocked >= state.max) return;
    const [en, vi] = COIN_NAMES[state.coinType] ?? [state.coinType, state.coinType];
    const question = this.vi()
      ? `Mở thêm 1 trang rương với ${state.price.toLocaleString()} ${vi}? (Bạn có ${state.balance.toLocaleString()}.)`
      : `Unlock one more vault page for ${state.price.toLocaleString()} ${en}? (You have ${state.balance.toLocaleString()}.)`;
    if (!(await confirmInGame(question))) return;
    this.busy = true;
    this.options.send('HnmoVaultPageCommand', { Action: 2, Page: 0 });
    this.render();
  }

  /** F5 4F: the pages' state. Returns whether the packet was this one. */
  handle(bytes: Uint8Array): boolean {
    if (bytes.length < 5 || bytes[0] !== 0xc2 || bytes[3] !== 0xf5 || bytes[4] !== 0x4f) return false;
    const parsed = read('ServerToClient', 'HnmoVaultPageState', bytes);
    const raw = typeof parsed.Json === 'string' ? parsed.Json : '';
    const before = this.state?.active;
    try {
      this.state = JSON.parse(raw) as VaultPageState;
    } catch {
      return true;
    }
    if (before !== undefined && before !== this.state.active) this.options.pageChanged?.();
    this.busy = false;
    if (this.state.message) this.options.message(this.state.message);
    this.render();
    return true;
  }

  render(): void {
    const state = this.state;
    if (!this.visible || !state || !state.enabled) {
      this.bar.hidden = true;
      return;
    }
    syncSeasonNineLook(this.bar);
    const vi = this.vi();
    this.bar.replaceChildren();
    const label = document.createElement('span');
    label.className = 'hnmo-vault-pages-label';
    label.textContent = vi ? 'Trang rương' : 'Vault page';
    this.bar.append(label);
    for (let page = 0; page < state.unlocked; page++) {
      const button = document.createElement('button');
      button.type = 'button';
      const active = page === state.active;
      button.className = active ? 'hnmo-tab hnmo-vault-page active' : 'hnmo-tab hnmo-vault-page';
      button.textContent = String(page + 1);
      button.dataset.page = String(page);
      button.setAttribute('aria-pressed', String(active));
      button.title = active ? (vi ? `Trang ${page + 1} (đang mở)` : `Page ${page + 1} (open)`) : (vi ? `Mở trang ${page + 1}` : `Open page ${page + 1}`);
      button.disabled = this.busy || active;
      button.addEventListener('click', () => this.switchTo(page));
      this.bar.append(button);
    }
    if (state.price > 0 && state.unlocked < state.max) {
      const more = document.createElement('button');
      more.type = 'button';
      more.className = 'hnmo-btn hnmo-vault-page-buy';
      more.textContent = '+';
      const [en, viName] = COIN_NAMES[state.coinType] ?? [state.coinType, state.coinType];
      more.title = vi ? `Mở thêm 1 trang: ${state.price.toLocaleString()} ${viName}` : `One more page: ${state.price.toLocaleString()} ${en}`;
      more.setAttribute('aria-label', more.title);
      more.disabled = this.busy;
      more.addEventListener('click', () => { void this.buy(); });
      this.bar.append(more);
    }
    if (this.options.extra) this.bar.append(this.options.extra);
    this.bar.hidden = false;
    this.place();
  }

  /** Beside Storage when room exists on its left, or horizontally above Storage on narrow viewports. */
  place(): void {
    if (this.bar.hidden) return;
    const box = this.options.anchor();
    if (!box) { this.bar.hidden = true; return; }
    this.bar.classList?.remove?.('hnmo-vault-pages--above');
    const verticalWidth = this.bar.offsetWidth || 78;
    const verticalHeight = this.bar.offsetHeight || 150;
    const horizontalEstimate = {
      width: Math.min(window.innerWidth - 12, Math.max(210, verticalWidth * 2.5)),
      height: isTouchViewport() ? 48 : 38,
    };
    const pos = computeVaultPagesPosition({
      anchorRect: box,
      viewport: { width: window.innerWidth, height: window.innerHeight },
      verticalSize: { width: verticalWidth, height: verticalHeight },
      horizontalSize: horizontalEstimate,
      touchHud: isTouchViewport(),
    });
    if (pos.layout !== 'side') {
      this.bar.classList?.add?.('hnmo-vault-pages--above');
      const measuredW = this.bar.offsetWidth || horizontalEstimate.width;
      const measuredH = this.bar.offsetHeight || horizontalEstimate.height;
      const adjusted = computeVaultPagesPosition({
        anchorRect: box,
        viewport: { width: window.innerWidth, height: window.innerHeight },
        verticalSize: { width: verticalWidth, height: verticalHeight },
        horizontalSize: { width: measuredW, height: measuredH },
        touchHud: isTouchViewport(),
      });
      Object.assign(this.bar.style, { left: `${adjusted.left}px`, top: `${adjusted.top}px` });
      this.options.onPlaced?.();
      return;
    }
    Object.assign(this.bar.style, { left: `${pos.left}px`, top: `${pos.top}px` });
    this.options.onPlaced?.();
  }

}
