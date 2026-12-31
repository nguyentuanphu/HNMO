// NPC Buy-Back overlay for Web client (0xF5 0x7B request -> C2 F5 7C JSON state).
// Shown only while an NPC merchant shop is open and the server has Buy-Back enabled with entries.

import { currentLanguage, onLanguageChange } from '../i18n.js';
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

export class NpcBuyBackPanel {
  private readonly options: NpcBuyBackPanelOptions;
  private state: NpcBuyBackState | null = null;
  private shopOpen = false;
  private expanded = true;
  private root: HTMLDivElement | null = null;

  constructor(options: NpcBuyBackPanelOptions) {
    this.options = options;
    if (typeof window !== 'undefined') {
      onLanguageChange(() => this.render());
    }
  }

  onShopOpen(): void {
    this.shopOpen = true;
    this.requestList();
    this.render();
  }

  onShopClose(): void {
    this.shopOpen = false;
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
    this.root?.remove();
    this.root = null;
  }

  private render(): void {
    if (typeof document === 'undefined') return;
    const entries = this.state?.entries ?? [];
    if (!this.shopOpen || !this.state?.enabled || entries.length === 0) {
      if (this.root) this.root.style.display = 'none';
      return;
    }

    if (!this.root) {
      const el = document.createElement('div');
      el.className = 'hnmo-npc-buyback';
      Object.assign(el.style, {
        position: 'fixed',
        left: '16px',
        top: '96px',
        zIndex: '35',
        width: '290px',
        maxHeight: '360px',
        overflowY: 'auto',
        background: 'rgba(18, 18, 26, 0.94)',
        border: '1px solid rgba(212, 175, 55, 0.55)',
        borderRadius: '6px',
        color: '#f2e8cf',
        fontFamily: 'system-ui, -apple-system, sans-serif',
        fontSize: '12px',
        padding: '8px',
        boxShadow: '0 8px 24px rgba(0, 0, 0, 0.55)',
        pointerEvents: 'auto',
      });
      el.addEventListener('pointerdown', (e) => e.stopPropagation());
      document.body.append(el);
      this.root = el;
    }

    const vi = currentLanguage() === 'vi';
    const tx = (en: string, v: string) => (vi ? v : en);
    this.root.style.display = 'block';
    this.root.replaceChildren();

    const header = document.createElement('div');
    Object.assign(header.style, {
      display: 'flex',
      justifyContent: 'space-between',
      alignItems: 'center',
      marginBottom: this.expanded ? '6px' : '0',
      cursor: 'pointer',
      fontWeight: '600',
      color: '#f4d37a',
    });
    const title = document.createElement('span');
    title.textContent = tx(`NPC Buy-Back (${entries.length})`, `Mua lại NPC (${entries.length})`);
    const toggleBtn = document.createElement('button');
    toggleBtn.type = 'button';
    toggleBtn.textContent = this.expanded ? '−' : '+';
    Object.assign(toggleBtn.style, {
      background: 'transparent',
      border: '1px solid rgba(212, 175, 55, 0.4)',
      color: '#f4d37a',
      borderRadius: '4px',
      padding: '0 6px',
      cursor: 'pointer',
    });
    header.addEventListener('click', () => {
      this.expanded = !this.expanded;
      this.render();
    });
    header.append(title, toggleBtn);
    this.root.append(header);

    if (!this.expanded) return;

    const leaveNote = document.createElement('div');
    Object.assign(leaveNote.style, {
      color: '#a99f89',
      fontSize: '10px',
      marginBottom: '6px',
    });
    leaveNote.textContent = tx(
      'The list is emptied when you leave the game.',
      'Danh sách sẽ được xóa khi bạn rời khỏi game.',
    );
    this.root.append(leaveNote);

    for (const entry of entries) {
      const row = document.createElement('div');
      Object.assign(row.style, {
        display: 'flex',
        justifyContent: 'space-between',
        alignItems: 'center',
        gap: '8px',
        padding: '5px 0',
        borderTop: '1px solid rgba(255, 255, 255, 0.08)',
      });

      const info = document.createElement('div');
      info.style.minWidth = '0';
      const localized = this.options.itemName?.(entry.itemGroup, entry.itemNumber);
      const baseName = localized && localized.length > 0 ? localized : entry.itemName;
      const tags: string[] = [];
      if (entry.level > 0) tags.push(`+${entry.level}`);
      if (entry.isExcellent) tags.push('Exc');
      if (entry.isAncient) tags.push('Anc');
      if (entry.hasSkill) tags.push('Skill');

      const nameLine = document.createElement('div');
      nameLine.style.fontWeight = '600';
      nameLine.style.whiteSpace = 'nowrap';
      nameLine.style.overflow = 'hidden';
      nameLine.style.textOverflow = 'ellipsis';
      nameLine.textContent = tags.length > 0 ? `${baseName} ${tags.join(' ')}` : baseName;

      const metaLine = document.createElement('div');
      metaLine.style.color = '#c7beaa';
      metaLine.style.fontSize = '11px';
      const mins = Math.max(0, Math.floor(entry.expiresInSeconds / 60));
      const secs = Math.max(0, entry.expiresInSeconds % 60);
      metaLine.textContent = `${entry.buyBackZenCost.toLocaleString(vi ? 'vi-VN' : 'en-AU')} Zen · ${mins}m${secs.toString().padStart(2, '0')}s`;
      info.append(nameLine, metaLine);

      const buyBtn = document.createElement('button');
      buyBtn.type = 'button';
      buyBtn.textContent = tx('Buy Back', 'Mua lại');
      Object.assign(buyBtn.style, {
        flexShrink: '0',
        background: '#8f6920',
        color: '#fff',
        border: '1px solid #d4af37',
        borderRadius: '4px',
        padding: '4px 8px',
        cursor: 'pointer',
        fontSize: '11px',
      });
      buyBtn.addEventListener('click', () => this.buyBack(entry.entryId));

      row.append(info, buyBtn);
      this.root.append(row);
    }
  }
}
