import { ensureGameArt } from './gameArt.js';
import {
  decodeEventInventoryPacket,
  encodeEventInventoryPacket,
  type EventInventoryEntryView,
  type EventInventoryState,
} from './eventInventoryProtocol.js';

export interface EventInventoryOptions {
  language: () => 'en' | 'vi';
  send: (packet: Uint8Array) => void;
  onClose?: () => void;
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
      width: min(360px, calc(100vw - 24px));
      max-height: min(76vh, 560px);
      display: flex;
      flex-direction: column;
      gap: 8px;
      padding: 12px;
      z-index: 420;
    }
    .hnmo-ei-header {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 8px;
    }
    .hnmo-ei-title {
      font-weight: 700;
      font-size: 14px;
    }
    .hnmo-ei-msg {
      font-size: 12px;
      min-height: 16px;
    }
    .hnmo-ei-grid {
      display: grid;
      grid-template-columns: repeat(8, minmax(0, 1fr));
      gap: 4px;
    }
    .hnmo-ei-slot {
      min-height: 44px;
      display: flex;
      align-items: center;
      justify-content: center;
      font-size: 11px;
      padding: 2px;
      cursor: default;
      text-overflow: ellipsis;
      overflow: hidden;
      white-space: nowrap;
    }
    .hnmo-ei-slot.occupied {
      cursor: pointer;
      font-weight: 700;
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
    }
    .hnmo-ei-btn {
      min-height: 44px;
      padding: 0 12px;
    }
    @media (max-width: 480px) {
      .hnmo-ei-panel {
        left: 12px;
        right: 12px;
        bottom: calc(44px + env(safe-area-inset-bottom, 0px));
        width: auto;
      }
    }
  `;
  document.head.appendChild(style);
}

export class EventInventoryPanel {
  private readonly root: HTMLDivElement;
  private readonly titleEl: HTMLDivElement;
  private readonly msgEl: HTMLDivElement;
  private readonly gridEl: HTMLDivElement;
  private readonly detailEl: HTMLDivElement;
  private readonly detailNameEl: HTMLDivElement;
  private readonly withdrawBtn: HTMLButtonElement;
  private readonly closeBtn: HTMLButtonElement;
  private state: EventInventoryState = { enabled: false, capacity: 32, entries: [] };
  private selected: EventInventoryEntryView | null = null;
  private disposed = false;

  constructor(private readonly options: EventInventoryOptions) {
    ensureGameArt();
    ensureStyles();

    this.root = document.createElement('div');
    this.root.className = 'hnmo-panel hnmo-ei-panel';
    this.root.hidden = true;

    const header = document.createElement('div');
    header.className = 'hnmo-ei-header';
    this.titleEl = document.createElement('div');
    this.titleEl.className = 'hnmo-ei-title';
    this.closeBtn = document.createElement('button');
    this.closeBtn.type = 'button';
    this.closeBtn.className = 'hnmo-btn hnmo-ei-btn';
    this.closeBtn.textContent = '×';
    this.closeBtn.addEventListener('click', () => this.hide());
    header.append(this.titleEl, this.closeBtn);

    this.msgEl = document.createElement('div');
    this.msgEl.className = 'hnmo-ei-msg';

    this.gridEl = document.createElement('div');
    this.gridEl.className = 'hnmo-ei-grid';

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
      if (this.selected) {
        this.options.send(encodeEventInventoryPacket({ action: 'withdraw', entryId: this.selected.entryId }));
      }
    });
    actions.append(this.withdrawBtn);
    this.detailEl.append(this.detailNameEl, actions);

    this.root.append(header, this.msgEl, this.gridEl, this.detailEl);
    document.body.appendChild(this.root);
    this.render();
  }

  public show(): void {
    if (this.disposed) {
      return;
    }
    this.root.hidden = false;
    this.options.send(encodeEventInventoryPacket({ action: 'list' }));
    this.render();
  }

  public hide(): void {
    this.root.hidden = true;
    this.options.onClose?.();
  }

  public handlePacket(bytes: Uint8Array): boolean {
    const decoded = decodeEventInventoryPacket(bytes);
    if (!decoded) {
      return false;
    }
    this.state = decoded;
    if (this.selected) {
      this.selected = this.state.entries.find((e) => e.entryId === this.selected!.entryId) ?? null;
    }
    this.render();
    return true;
  }

  public dispose(): void {
    this.disposed = true;
    this.root.remove();
  }

  private render(): void {
    const vi = this.options.language() === 'vi';
    this.titleEl.textContent = vi
      ? `Túi đồ sự kiện (${this.state.entries.length}/${this.state.capacity})`
      : `Event Inventory (${this.state.entries.length}/${this.state.capacity})`;
    this.closeBtn.setAttribute('aria-label', vi ? 'Đóng' : 'Close');
    this.withdrawBtn.textContent = vi ? 'Lấy về túi chính' : 'Withdraw to bag';

    const statusMsg = vi ? this.state.messageVi : this.state.messageEn;
    if (statusMsg) {
      this.msgEl.textContent = statusMsg;
    } else if (!this.state.enabled) {
      this.msgEl.textContent = vi
        ? 'Túi đồ sự kiện đang tắt. Bạn vẫn có thể lấy vật phẩm đã lưu.'
        : 'Event Inventory is off. You can still withdraw stored items.';
    } else {
      this.msgEl.textContent = '';
    }

    const bySlot = new Map<number, EventInventoryEntryView>();
    for (const entry of this.state.entries) {
      bySlot.set(entry.slot, entry);
    }

    this.gridEl.textContent = '';
    for (let slot = 0; slot < this.state.capacity; slot += 1) {
      const entry = bySlot.get(slot);
      const cell = document.createElement('button');
      cell.type = 'button';
      cell.className = entry ? 'hnmo-btn hnmo-ei-slot occupied' : 'hnmo-card hnmo-ei-slot';
      cell.textContent = entry ? (entry.level > 0 ? `+${entry.level}` : '•') : '';
      if (entry) {
        const fullLabel = entry.level > 0 ? `${entry.itemName} +${entry.level}` : entry.itemName;
        cell.title = fullLabel;
        cell.setAttribute('aria-label', fullLabel);
        cell.addEventListener('click', () => {
          this.selected = entry;
          this.render();
        });
      } else {
        cell.disabled = true;
      }
      this.gridEl.appendChild(cell);
    }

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
