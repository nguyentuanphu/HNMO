import { currentLanguage, onLanguageChange } from '../i18n.js';
import { currentSeason } from '../dataRoot.js';
import { ensureGameArt } from './gameArt.js';
import { drawItem } from './itemIcons.js';
import type { Item } from '../game/inventory.js';
import { liveItemIconUrl } from './liveItemArt.js';
import { APPROVED_PANEL_GROUND, resolveWindowLookSeason, SHARED_WINDOW_ART } from './windowLook.js';
import {
  decodeEventInventoryPacket,
  encodeEventInventoryPacket,
  type EventInventoryEntryView,
  type EventInventoryState,
} from './eventInventoryProtocol.js';

export interface PickedInventoryItem {
  storage: number;
  slot: number;
}

export interface EventInventoryOptions {
  language?: () => 'en' | 'vi';
  send: (packet: Uint8Array) => void;
  onClose?: () => void;
  onAvailabilityChange?: () => void;
  getPickedItem?: () => PickedInventoryItem | null;
  clearPickedItem?: () => void;
  inventoryStorageId?: number;
  getBagRect?: () => DOMRect | null;
}

const STYLE_ID = 'hnmo-event-inventory-style';

function ensureStyles(): void {
  if (document.getElementById(STYLE_ID)) {
    return;
  }
  const style = document.createElement('style');
  style.id = STYLE_ID;
  style.textContent = `
    .hnmo-ei-panel {
      position: fixed;
      right: 16px;
      bottom: calc(64px + env(safe-area-inset-bottom, 0px));
      width: min(376px, calc(100vw - 24px));
      max-height: min(82dvh, 560px);
      display: flex;
      flex-direction: column;
      gap: 8px;
      padding: 12px 20px 16px 20px;
      z-index: 420;
      overflow-y: auto;
      background-color: transparent;
      background-size: 100% 100%;
      background-repeat: no-repeat;
      box-sizing: border-box;
    }
    .hnmo-ei-panel::before {
      content: '';
      position: absolute;
      inset: 22px 12px 10px 12px;
      ${APPROVED_PANEL_GROUND}
      box-shadow: 0 6px 24px rgba(0, 0, 0, 0.78);
      z-index: -1;
      pointer-events: none;
    }
    .hnmo-ei-header {
      position: relative;
      display: flex;
      align-items: center;
      justify-content: center;
      min-height: 36px;
      padding: 4px 44px;
      background-size: 100% 100%;
      background-repeat: no-repeat;
      box-sizing: border-box;
    }
    .hnmo-ei-title {
      font-weight: 700;
      font-size: 14px;
      text-align: center;
      line-height: 1.25;
      color: #f3e0b8;
      text-shadow: 0 1px 2px #000;
    }
    .hnmo-ei-close {
      position: absolute;
      right: 6px;
      top: 50%;
      transform: translateY(-50%);
      min-width: 28px;
      min-height: 28px;
      padding: 0;
      line-height: 1;
    }
    .hnmo-ei-msg {
      font-size: 12px;
      line-height: 1.35;
    }
    .hnmo-ei-hint {
      font-size: 11px;
      opacity: 0.85;
    }
    .hnmo-ei-grid {
      display: grid;
      grid-template-columns: repeat(8, minmax(0, 1fr));
      gap: 4px;
    }
    .hnmo-ei-slot {
      position: relative;
      width: 100%;
      min-width: 0;
      min-height: 36px;
      aspect-ratio: 1 / 1;
      display: flex;
      align-items: center;
      justify-content: center;
      font-size: 11px;
      padding: 2px;
      color: #f3e0b8;
      cursor: default;
      overflow: hidden;
      background-size: 100% 100%;
      background-repeat: no-repeat;
      box-sizing: border-box;
    }
    .hnmo-ei-slot.occupied:hover {
      filter: brightness(1.35);
    }
    .hnmo-ei-slot.occupied,
    .hnmo-ei-slot.can-drop {
      cursor: pointer;
    }
    .hnmo-ei-slot img,
    .hnmo-ei-slot canvas {
      width: 90%;
      height: 90%;
      object-fit: contain;
      display: block;
      pointer-events: none;
    }
    .hnmo-ei-lvl {
      position: absolute;
      right: 2px;
      bottom: 1px;
      font-size: 10px;
      font-weight: 700;
      pointer-events: none;
    }
    .hnmo-ei-detail {
      display: flex;
      flex-direction: column;
      gap: 6px;
      padding: 8px;
    }
    .hnmo-ei-actions {
      display: flex;
      gap: 8px;
      align-items: center;
      flex-wrap: wrap;
    }
    .hnmo-ei-btn {
      min-height: 40px;
      padding: 0 12px;
    }
    @media (max-width: 720px), (max-height: 450px) {
      .hnmo-ei-panel {
        bottom: calc(8px + env(safe-area-inset-bottom, 0px));
        max-height: calc(100dvh - 16px);
        padding: 10px 20px 14px 20px;
        gap: 6px;
      }
      .hnmo-ei-slot {
        min-height: 30px;
      }
      .hnmo-ei-btn {
        min-height: 34px;
      }
      .hnmo-ei-close {
        min-width: 26px;
        min-height: 26px;
      }
    }
  `;
  document.head.appendChild(style);
}

export class EventInventoryPanel {
  private readonly root: HTMLDivElement;
  private readonly headerEl: HTMLDivElement;
  private readonly titleEl: HTMLDivElement;
  private readonly msgEl: HTMLDivElement;
  private readonly hintEl: HTMLDivElement;
  private readonly gridEl: HTMLDivElement;
  private readonly detailEl: HTMLDivElement;
  private readonly detailNameEl: HTMLDivElement;
  private readonly withdrawBtn: HTMLButtonElement;
  private readonly closeBtn: HTMLButtonElement;
  private readonly stopLanguageListener: () => void;
  private readonly onResize: () => void;
  private state: EventInventoryState = { enabled: false, capacity: 32, entries: [] };
  private selected: EventInventoryEntryView | null = null;
  private pending = false;
  private pendingTimer: ReturnType<typeof setTimeout> | undefined;
  private localError: { en: string; vi: string } | null = null;
  private disposed = false;

  constructor(private readonly options: EventInventoryOptions) {
    ensureGameArt();
    ensureStyles();

    this.root = document.createElement('div');
    this.root.className = 'hnmo-panel hnmo-ei-panel';
    this.root.hidden = true;

    this.headerEl = document.createElement('div');
    this.headerEl.className = 'hnmo-ei-header';
    this.titleEl = document.createElement('div');
    this.titleEl.className = 'hnmo-ei-title';
    this.closeBtn = document.createElement('button');
    this.closeBtn.type = 'button';
    this.closeBtn.className = 'hnmo-btn hnmo-ei-btn hnmo-ei-close';
    this.closeBtn.textContent = '×';
    this.closeBtn.addEventListener('click', () => this.hide());
    this.headerEl.append(this.titleEl, this.closeBtn);

    this.msgEl = document.createElement('div');
    this.msgEl.className = 'hnmo-ei-msg';
    this.hintEl = document.createElement('div');
    this.hintEl.className = 'hnmo-ei-hint';

    this.gridEl = document.createElement('div');
    this.gridEl.className = 'hnmo-ei-grid';
    this.gridEl.addEventListener('pointerup', () => this.tryDepositPicked());

    this.detailEl = document.createElement('div');
    this.detailEl.className = 'hnmo-card hnmo-ei-detail';
    this.detailEl.hidden = true;
    this.detailNameEl = document.createElement('div');
    const actions = document.createElement('div');
    actions.className = 'hnmo-ei-actions';
    this.withdrawBtn = document.createElement('button');
    this.withdrawBtn.type = 'button';
    this.withdrawBtn.className = 'hnmo-btn hnmo-ei-btn';
    this.withdrawBtn.addEventListener('click', () => {
      if (this.selected && !this.pending) {
        this.requestWithdraw(this.selected.entryId);
      }
    });
    actions.append(this.withdrawBtn);
    this.detailEl.append(this.detailNameEl, actions);

    this.root.append(this.headerEl, this.msgEl, this.hintEl, this.gridEl, this.detailEl);
    this.root.addEventListener('pointerdown', (e) => e.stopPropagation());
    document.body.appendChild(this.root);

    this.stopLanguageListener = onLanguageChange(() => this.render());
    this.onResize = () => { if (this.isOpen) this.positionPanel(); };
    window.addEventListener('resize', this.onResize);
    this.render();
  }

  public get isOpen(): boolean {
    return !this.root.hidden;
  }

  public isAvailable(): boolean {
    return this.state.enabled || this.state.entries.length > 0;
  }

  public requestList(): void {
    if (this.disposed) return;
    this.options.send(encodeEventInventoryPacket({ action: 'list' }));
  }

  public show(): void {
    if (this.disposed) return;
    this.root.hidden = false;
    this.requestList();
    this.render();
  }

  public hide(): void {
    this.root.hidden = true;
    this.selected = null;
    this.localError = null;
    this.renderDetail();
    this.options.onClose?.();
  }

  public toggle(): void {
    if (this.isOpen) this.hide();
    else this.show();
  }

  // The server doesn't answer a request above its rate limit: the window asks for the list again instead of staying locked.
  private waitForAnswer(): void {
    this.stopWaiting();
    this.pending = true;
    this.pendingTimer = setTimeout(() => {
      this.stopWaiting();
      if (this.disposed) return;
      this.options.send(encodeEventInventoryPacket({ action: 'list' }));
      this.renderDetail();
    }, 6000);
  }

  private stopWaiting(): void {
    this.pending = false;
    clearTimeout(this.pendingTimer);
    this.pendingTimer = undefined;
  }

  public depositFromMainBag(mainBagSlot: number, targetSlot?: number): void {
    if (this.disposed || this.pending) return;
    this.waitForAnswer();
    this.localError = null;
    this.renderDetail();
    this.options.send(
      encodeEventInventoryPacket(
        typeof targetSlot === 'number'
          ? { action: 'deposit', mainBagSlot, slot: targetSlot }
          : { action: 'deposit', mainBagSlot },
      ),
    );
  }

  private requestWithdraw(entryId: string): void {
    if (this.disposed || this.pending) return;
    this.waitForAnswer();
    this.localError = null;
    this.renderDetail();
    this.options.send(encodeEventInventoryPacket({ action: 'withdraw', entryId }));
  }

  private getPickedMainBagSlot(): number | null {
    const picked = this.options.getPickedItem?.();
    const invId = this.options.inventoryStorageId ?? 0;
    if (!picked || picked.storage !== invId) return null;
    return picked.slot;
  }

  private tryDepositPicked(targetSlot?: number): boolean {
    if (this.disposed || this.pending) return false;
    const bagSlot = this.getPickedMainBagSlot();
    if (bagSlot === null) return false;
    if (!this.state.enabled) {
      this.localError = { en: 'Event Inventory is currently turned off.', vi: 'Túi đồ sự kiện hiện đang tắt.' };
      this.render();
      return false;
    }
    if (this.state.entries.length >= this.state.capacity) {
      this.localError = { en: `Event Inventory is full (${this.state.capacity}/${this.state.capacity}).`, vi: `Túi đồ sự kiện đã đầy (${this.state.capacity}/${this.state.capacity}).` };
      this.render();
      return false;
    }
    if (typeof targetSlot === 'number' && this.state.entries.some((e) => e.slot === targetSlot)) {
      this.localError = { en: 'That Event Inventory slot is occupied.', vi: 'Ô Túi đồ sự kiện này đã có vật phẩm.' };
      this.render();
      return false;
    }
    this.depositFromMainBag(bagSlot, targetSlot);
    this.options.clearPickedItem?.();
    return true;
  }

  public handlePacket(bytes: Uint8Array): boolean {
    const decoded = decodeEventInventoryPacket(bytes);
    if (!decoded) {
      return false;
    }
    const prevAvail = this.isAvailable();
    this.stopWaiting();
    this.localError = null;
    this.state = decoded;
    if (this.selected) {
      this.selected = this.state.entries.find((e) => e.entryId === this.selected!.entryId) ?? null;
    }
    if (prevAvail !== this.isAvailable()) {
      this.options.onAvailabilityChange?.();
    }
    this.render();
    return true;
  }

  public dispose(): void {
    this.disposed = true;
    this.stopWaiting();
    window.removeEventListener('resize', this.onResize);
    this.stopLanguageListener();
    this.root.remove();
  }

  private positionPanel(): void {
    const bagRect = this.options.getBagRect?.() ?? null;
    const compact = window.innerWidth <= 720 || window.innerHeight <= 450;
    const edgePad = compact ? 8 : 16;
    if (bagRect && bagRect.width > 0) {
      const gap = compact ? 8 : 12;
      const rightPx = Math.max(edgePad, Math.round(window.innerWidth - bagRect.left + gap));
      const availWidth = Math.max(200, Math.floor(bagRect.left - gap - edgePad));
      this.root.style.left = 'auto';
      this.root.style.right = `${rightPx}px`;
      this.root.style.width = `${Math.min(376, availWidth)}px`;
    } else {
      this.root.style.left = 'auto';
      this.root.style.right = `${edgePad}px`;
      this.root.style.width = `${Math.min(376, Math.max(200, window.innerWidth - edgePad * 2))}px`;
    }
  }

  private resolveLang(): 'en' | 'vi' {
    if (this.options.language) return this.options.language();
    return currentLanguage() === 'vi' ? 'vi' : 'en';
  }

  private render(): void {
    const vi = this.resolveLang() === 'vi';
    const lookSeason = resolveWindowLookSeason(currentSeason());
    const art = SHARED_WINDOW_ART[lookSeason];
    this.root.dataset.seasonLook = lookSeason;
    this.root.style.backgroundImage = `url("${art.frame}")`;
    this.headerEl.style.backgroundImage = `url("${art.header}")`;
    this.positionPanel();

    this.titleEl.textContent = vi
      ? `Túi đồ sự kiện (${this.state.entries.length}/${this.state.capacity})`
      : `Event Inventory (${this.state.entries.length}/${this.state.capacity})`;
    this.closeBtn.setAttribute('aria-label', vi ? 'Đóng' : 'Close');
    this.withdrawBtn.textContent = vi ? 'Lấy về túi chính' : 'Withdraw to bag';
    this.hintEl.textContent = this.state.enabled
      ? (vi
        ? 'Nhấp hoặc kéo vật phẩm từ Túi đồ thả vào ô trống để cất. Chạm ô có đồ để lấy ra.'
        : 'Click or drag an item from your Bag into an empty slot to store it. Click an item to withdraw.')
      : '';

    const statusMsg = this.localError
      ? (vi ? this.localError.vi : this.localError.en)
      : (vi ? this.state.messageVi : this.state.messageEn);
    const isError = Boolean(this.localError)
      || (Boolean(this.state.status) && this.state.status !== 'List' && this.state.status !== 'Deposited' && this.state.status !== 'Withdrawn');
    if (statusMsg) {
      this.msgEl.textContent = statusMsg;
    } else if (!this.state.enabled) {
      this.msgEl.textContent = vi
        ? 'Túi đồ sự kiện đang tắt. Bạn vẫn có thể lấy vật phẩm đã lưu.'
        : 'Event Inventory is off. You can still withdraw stored items.';
    } else {
      this.msgEl.textContent = '';
    }
    this.msgEl.className = isError ? 'hnmo-ei-msg hnmo-err' : 'hnmo-ei-msg';
    this.msgEl.hidden = !this.msgEl.textContent;

    const bySlot = new Map<number, EventInventoryEntryView>();
    for (const entry of this.state.entries) {
      if (entry.slot >= 0 && entry.slot < this.state.capacity) {
        bySlot.set(entry.slot, entry);
      }
    }

    this.gridEl.textContent = '';
    for (let slot = 0; slot < this.state.capacity; slot += 1) {
      const entry = bySlot.get(slot);
      const cell = document.createElement('button');
      cell.type = 'button';
      cell.className = entry ? 'hnmo-ei-slot occupied' : 'hnmo-ei-slot can-drop';
      cell.style.backgroundImage = `url("${art.invCell}")`;
      cell.dataset.eiSlot = String(slot);

      if (entry) {
        const fullLabel = entry.level > 0 ? `${entry.itemName} +${entry.level}` : entry.itemName;
        cell.title = fullLabel;
        cell.setAttribute('aria-label', fullLabel);
        const img = document.createElement('img');
        img.alt = fullLabel;
        img.src = liveItemIconUrl(entry.group, entry.number);
        img.addEventListener('error', () => {
          img.remove();
          const canvas = document.createElement('canvas');
          canvas.width = 40;
          canvas.height = 40;
          cell.prepend(canvas);
          void drawItem(canvas, {
            group: entry.group,
            number: entry.number,
            level: entry.level,
            durability: entry.durability,
          } as Item).then((drawn) => {
            if (!drawn && !this.disposed) {
              canvas.remove();
              const fallback = document.createElement('span');
              fallback.textContent = entry.level > 0 ? `+${entry.level}` : '•';
              cell.prepend(fallback);
            }
          });
        });
        cell.appendChild(img);
        if (entry.level > 0) {
          const lvl = document.createElement('span');
          lvl.className = 'hnmo-ei-lvl';
          lvl.textContent = `+${entry.level}`;
          cell.appendChild(lvl);
        }
        cell.addEventListener('click', () => {
          if (this.getPickedMainBagSlot() !== null) {
            this.tryDepositPicked(slot);
            return;
          }
          this.selected = entry;
          this.renderDetail();
        });
        cell.addEventListener('dblclick', () => {
          this.requestWithdraw(entry.entryId);
        });
      } else {
        cell.setAttribute('aria-label', vi ? `Ô trống ${slot + 1}` : `Empty slot ${slot + 1}`);
        cell.addEventListener('pointerup', (ev) => {
          ev.stopPropagation();
          this.tryDepositPicked(slot);
        });
        cell.addEventListener('click', () => {
          this.tryDepositPicked(slot);
        });
      }
      this.gridEl.appendChild(cell);
    }

    this.renderDetail();
  }

  private renderDetail(): void {
    this.withdrawBtn.disabled = this.pending;
    if (this.selected) {
      const fullLabel = this.selected.level > 0
        ? `${this.selected.itemName} +${this.selected.level}`
        : this.selected.itemName;
      this.detailNameEl.textContent = fullLabel;
      this.detailEl.hidden = false;
    } else {
      this.detailEl.hidden = true;
    }
  }
}
