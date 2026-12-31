// NPC Buy-Back overlay for Web client (0xF5 0x7B request -> C2 F5 7C JSON state).
// Shown only while an NPC merchant shop is open and the server has Buy-Back enabled with entries.
// Uses the game's own frames and buttons from gameArt.ts (Season 6.3, Season 9, and Classic).

import { currentLanguage, onLanguageChange } from '../i18n.js';
import { ensureGameArt } from './gameArt.js';
import {
  decodeNpcBuyBackPacket,
  encodeNpcBuyBackPacket,
  type NpcBuyBackEntryView,
  type NpcBuyBackState,
} from './npcBuyBackProtocol.js';

export { decodeNpcBuyBackPacket, encodeNpcBuyBackPacket, type NpcBuyBackEntryView, type NpcBuyBackState };

export interface NpcBuyBackPanelOptions {
  sendBytes: (bytes: Uint8Array) => void;
  message: (text: string) => void;
  itemName?: (group: number, number: number) => string;
}

const BUYBACK_LAYOUT_CSS = `
.hnmo-npc-buyback {
  position: fixed;
  left: 12px;
  top: 96px;
  z-index: 35;
  width: 290px;
  max-height: 360px;
  background-color: #17130e;
}
.hnmo-npc-buyback .hnmo-buyback-note {
  font-size: 11px;
  margin: 0 0 2px;
}
.hnmo-npc-buyback .hnmo-buyback-row {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 8px;
}
.hnmo-npc-buyback .hnmo-buyback-info {
  flex: 1 1 auto;
  min-width: 0;
  cursor: pointer;
}
.hnmo-npc-buyback .hnmo-buyback-name {
  font-weight: 600;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}
.hnmo-npc-buyback .hnmo-buyback-name--expanded {
  white-space: normal;
  overflow-wrap: anywhere;
}
.hnmo-npc-buyback .hnmo-buyback-meta {
  font-size: 11px;
}
.hnmo-npc-buyback .hnmo-buyback-btn {
  flex-shrink: 0;
  padding: 0 10px;
}
@media (max-width: 480px), (pointer: coarse) {
  .hnmo-npc-buyback {
    left: 8px;
    right: 8px;
    bottom: calc(44px + env(safe-area-inset-bottom, 0px));
    top: auto;
    width: auto;
    max-width: calc(100vw - 16px);
    max-height: 40dvh;
  }
  .hnmo-npc-buyback .hnmo-buyback-btn {
    min-height: 44px;
    min-width: 44px;
    line-height: 1.2;
    padding: 4px 12px;
    display: inline-flex;
    align-items: center;
    justify-content: center;
  }
  .hnmo-npc-buyback .hnmo-panel-close {
    width: 44px;
    height: 44px;
  }
}
`;

let layoutInstalled = false;

function ensureBuyBackLayout(): void {
  ensureGameArt();
  if (layoutInstalled || typeof document === 'undefined' || !document.head || typeof document.head.append !== 'function') {
    return;
  }
  layoutInstalled = true;
  const style = document.createElement('style');
  style.textContent = BUYBACK_LAYOUT_CSS;
  document.head.append(style);
}

export class NpcBuyBackPanel {
  private readonly options: NpcBuyBackPanelOptions;
  private state: NpcBuyBackState | null = null;
  private shopOpen = false;
  private expanded = true;
  private expandedEntryId: string | null = null;
  private root: HTMLDivElement | null = null;
  private readonly stopLanguageListener: (() => void) | null = null;

  constructor(options: NpcBuyBackPanelOptions) {
    this.options = options;
    if (typeof window !== 'undefined') {
      this.stopLanguageListener = onLanguageChange(() => this.render());
    }
  }

  onShopOpen(): void {
    this.shopOpen = true;
    this.requestList();
    this.render();
  }

  onShopClose(): void {
    this.shopOpen = false;
    this.expandedEntryId = null;
    this.render();
  }

  requestList(): void {
    this.options.sendBytes(encodeNpcBuyBackPacket({ action: 'list' }));
  }

  buyBack(entryId: string): void {
    this.options.sendBytes(encodeNpcBuyBackPacket({ action: 'buyback', entryId }));
  }

  handlePacket(bytes: Uint8Array): boolean {
    const decoded = decodeNpcBuyBackPacket(bytes);
    if (!decoded) return false;
    this.state = decoded;
    if (decoded.status && decoded.status !== 'List') {
      const vi = currentLanguage() === 'vi';
      const notice = (vi ? decoded.messageVi : decoded.messageEn) ?? decoded.messageEn ?? decoded.messageVi;
      if (notice) this.options.message(notice);
    }
    this.render();
    return true;
  }

  dispose(): void {
    this.stopLanguageListener?.();
    this.expandedEntryId = null;
    this.root?.remove();
    this.root = null;
  }

  private render(): void {
    if (typeof document === 'undefined') return;
    const entries = this.state?.entries ?? [];
    if (!this.shopOpen || !this.state?.enabled || entries.length === 0) {
      if (this.root) this.root.hidden = true;
      return;
    }

    ensureBuyBackLayout();

    if (!this.root) {
      const el = document.createElement('div');
      el.className = 'hnmo-panel hnmo-npc-buyback';
      el.addEventListener('pointerdown', (e) => e.stopPropagation());
      document.body.append(el);
      this.root = el;
    }

    const vi = currentLanguage() === 'vi';
    const tx = (en: string, v: string) => (vi ? v : en);
    this.root.hidden = false;
    this.root.replaceChildren();

    const head = document.createElement('div');
    head.className = 'hnmo-panel-head';

    const title = document.createElement('h3');
    title.className = 'hnmo-panel-title';
    title.textContent = tx(`NPC Buy-Back (${entries.length})`, `Mua lại NPC (${entries.length})`);

    const toggleBtn = document.createElement('button');
    toggleBtn.type = 'button';
    toggleBtn.className = 'hnmo-panel-close';
    toggleBtn.setAttribute('aria-label', this.expanded ? tx('Collapse', 'Thu gọn') : tx('Expand', 'Mở rộng'));
    toggleBtn.setAttribute('aria-expanded', this.expanded ? 'true' : 'false');
    toggleBtn.addEventListener('click', () => {
      this.expanded = !this.expanded;
      this.render();
    });

    head.append(title, toggleBtn);
    this.root.append(head);

    if (!this.expanded) return;

    const body = document.createElement('div');
    body.className = 'hnmo-panel-body';

    const leaveNote = document.createElement('div');
    leaveNote.className = 'hnmo-muted hnmo-buyback-note';
    leaveNote.textContent = tx(
      'The list is emptied when you leave the game.',
      'Danh sách sẽ được xóa khi bạn rời khỏi game.',
    );
    body.append(leaveNote);

    for (const entry of entries) {
      const row = document.createElement('div');
      row.className = 'hnmo-card hnmo-buyback-row';

      const info = document.createElement('div');
      info.className = 'hnmo-buyback-info';
      const localized = this.options.itemName?.(entry.itemGroup, entry.itemNumber);
      const baseName = localized && localized.length > 0 ? localized : entry.itemName;
      const tags: string[] = [];
      if (entry.level > 0) tags.push(`+${entry.level}`);
      if (entry.isExcellent) tags.push('Exc');
      if (entry.isAncient) tags.push('Anc');
      if (entry.hasSkill) tags.push('Skill');
      const fullLabel = tags.length > 0 ? `${baseName} ${tags.join(' ')}` : baseName;

      info.title = fullLabel;
      info.setAttribute('aria-label', fullLabel);
      info.tabIndex = 0;

      const nameLine = document.createElement('div');
      const isExpanded = this.expandedEntryId === entry.entryId;
      nameLine.className = isExpanded ? 'hnmo-buyback-name hnmo-buyback-name--expanded' : 'hnmo-buyback-name';
      nameLine.title = fullLabel;
      nameLine.textContent = fullLabel;

      const toggleName = () => {
        this.expandedEntryId = this.expandedEntryId === entry.entryId ? null : entry.entryId;
        this.render();
      };
      info.addEventListener('click', toggleName);
      info.addEventListener('keydown', (e) => {
        if (e.key === 'Enter' || e.key === ' ') {
          e.preventDefault();
          toggleName();
        }
      });

      const metaLine = document.createElement('div');
      metaLine.className = 'hnmo-muted hnmo-buyback-meta';
      const mins = Math.max(0, Math.floor(entry.expiresInSeconds / 60));
      const secs = Math.max(0, entry.expiresInSeconds % 60);
      metaLine.textContent = `${entry.buyBackZenCost.toLocaleString(vi ? 'vi-VN' : 'en-AU')} Zen · ${mins}m${secs.toString().padStart(2, '0')}s`;
      info.append(nameLine, metaLine);

      const buyBtn = document.createElement('button');
      buyBtn.type = 'button';
      buyBtn.className = 'hnmo-btn hnmo-btn-primary hnmo-buyback-btn';
      buyBtn.textContent = tx('Buy Back', 'Mua lại');
      buyBtn.addEventListener('click', () => this.buyBack(entry.entryId));

      row.append(info, buyBtn);
      body.append(row);
    }

    this.root.append(body);
  }
}
