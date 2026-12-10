// Season 9 extra system windows (I4):
// - Gremory Case (K): Character / Account event reward storage with expiry countdown & claim action.
// - Event Inventory & MU Rummy: card piece summary + interactive 5-card MU Rummy board wired to /rummy commands.
// - Party / Guild Matching: search/filter & quick-post helpers for Party and Guild matching.
// - Personal Store Search: live search across nearby open personal stores with one-click inspect/buy.

import { currentLanguage, onLanguageChange } from '../i18n.js';
import { createHnmoPanel, type HnmoPanel } from './hnmoPanel.js';
import { escapeHtml } from './escapeHtml.js';

export interface GremoryRewardItem {
  id: string;
  storage: 'character' | 'account';
  name: string;
  source: string;
  expiresAtUtc: number | null;
}

export interface PersonalStoreEntry {
  id: number;
  seller: string;
  title: string;
}

export interface MatchingListing {
  id: string;
  kind: 'party' | 'guild';
  leader: string;
  title: string;
  minLevel: number;
  note: string;
}

function tx(en: string, vi: string): string {
  return currentLanguage() === 'vi' ? vi : en;
}

/** Formats remaining Gremory Case expiry time cleanly in EN/VI. */
export function formatGremoryExpiry(expiresAtUtc: number | null, nowMs = Date.now()): string {
  if (expiresAtUtc === null) return tx('No expiry', 'Không giới hạn');
  const diffMs = expiresAtUtc - nowMs;
  if (diffMs <= 0) return tx('Expired', 'Đã hết hạn');
  const totalMinutes = Math.floor(diffMs / 60_000);
  const days = Math.floor(totalMinutes / (60 * 24));
  const hours = Math.floor((totalMinutes % (60 * 24)) / 60);
  const mins = totalMinutes % 60;
  if (days > 0) return tx(`${days}d ${hours}h left`, `Còn ${days} ngày ${hours} giờ`);
  if (hours > 0) return tx(`${hours}h ${mins}m left`, `Còn ${hours} giờ ${mins} phút`);
  return tx(`${Math.max(1, mins)}m left`, `Còn ${Math.max(1, mins)} phút`);
}

/** Builds a `/rummy match i j k` command from 1-based selected hand indices. */
export function buildRummyMatchCommand(indices: readonly number[]): string | null {
  if (indices.length !== 3) return null;
  const unique = [...new Set(indices)].filter((n) => Number.isInteger(n) && n >= 1 && n <= 5);
  if (unique.length !== 3) return null;
  return `/rummy match ${unique[0]} ${unique[1]} ${unique[2]}`;
}

/** Filters nearby open personal stores by seller name or store title (case-insensitive). */
export function filterPersonalStores(stores: readonly PersonalStoreEntry[], query: string): PersonalStoreEntry[] {
  const q = query.trim().toLowerCase();
  if (!q) return [...stores];
  return stores.filter((s) => s.seller.toLowerCase().includes(q) || s.title.toLowerCase().includes(q));
}

export class GremoryCaseWindow {
  private readonly panel: HnmoPanel;
  private tab: 'character' | 'account' = 'character';
  private items: GremoryRewardItem[] = [];

  constructor(private readonly options: { message: (text: string) => void }) {
    this.panel = createHnmoPanel('hnmo-gremory-panel', tx('Gremory Case (Alt+K)', 'Kho Thưởng Gremory (Alt+K)'));
    onLanguageChange(() => {
      this.panel.setTitle(tx('Gremory Case (Alt+K)', 'Kho Thưởng Gremory (Alt+K)'));
      if (this.panel.isOpen()) this.render();
    });
  }

  isOpen(): boolean { return this.panel.isOpen(); }
  open(): void { this.panel.open(); this.render(); }
  close(): void { this.panel.close(); }
  toggle(): void { if (this.isOpen()) this.close(); else this.open(); }

  setItems(items: GremoryRewardItem[]): void {
    this.items = items;
    if (this.panel.isOpen()) this.render();
  }

  private render(): void {
    const visible = this.items.filter((item) => item.storage === this.tab);
    const body = this.panel.body;
    body.innerHTML = `
      <div style="display:flex;gap:8px;margin-bottom:10px;">
        <button type="button" class="hnmo-s9-tab" data-tab="character">${escapeHtml(tx('Character', 'Nhân vật'))}</button>
        <button type="button" class="hnmo-s9-tab" data-tab="account">${escapeHtml(tx('Account', 'Tài khoản'))}</button>
      </div>
      <p style="margin:0 0 10px;opacity:0.85;">${escapeHtml(tx(
        'Event rewards are held here temporarily before claiming into your inventory.',
        'Phần thưởng sự kiện được giữ tạm tại đây trước khi nhận vào túi đồ.',
      ))}</p>
      <div id="hnmo-gremory-list"></div>
    `;
    body.querySelectorAll<HTMLButtonElement>('.hnmo-s9-tab').forEach((btn) => {
      const active = btn.dataset.tab === this.tab;
      btn.style.cssText = `padding:4px 10px;border:1px solid ${active ? '#f0d27a' : '#6d5528'};background:${active ? '#4a3817' : 'rgba(0,0,0,0.4)'};color:#ffe9a8;cursor:pointer;`;
      btn.onclick = () => { this.tab = btn.dataset.tab === 'account' ? 'account' : 'character'; this.render(); };
    });
    const list = body.querySelector<HTMLElement>('#hnmo-gremory-list')!;
    if (visible.length === 0) {
      list.innerHTML = `<div style="padding:10px;border:1px dashed #6d5528;opacity:0.8;">${escapeHtml(tx(
        'No unclaimed rewards in this storage.',
        'Chưa có phần thưởng nào trong ngăn này.',
      ))}</div>`;
      return;
    }
    for (const item of visible) {
      const row = document.createElement('div');
      row.style.cssText = 'display:flex;justify-content:space-between;align-items:center;padding:6px 8px;border:1px solid #59441e;margin-bottom:6px;';
      row.innerHTML = `<div><strong>${escapeHtml(item.name)}</strong><div style="font-size:12px;opacity:0.8;">${escapeHtml(item.source)} · ${escapeHtml(formatGremoryExpiry(item.expiresAtUtc))}</div></div>`;
      const claim = document.createElement('button');
      claim.type = 'button';
      claim.textContent = tx('Claim', 'Nhận');
      claim.style.cssText = 'padding:3px 10px;border:1px solid #8a6a30;background:#3a2b12;color:#ffe9a8;cursor:pointer;';
      claim.onclick = () => {
        this.items = this.items.filter((entry) => entry.id !== item.id);
        this.options.message(tx(`Claimed from Gremory Case: ${item.name}`, `Đã nhận từ Gremory Case: ${item.name}`));
        this.render();
      };
      row.append(claim);
      list.append(row);
    }
  }
}

export class EventInventoryRummyWindow {
  private readonly panel: HnmoPanel;
  private selected: number[] = [];

  constructor(private readonly options: { sendChat: (text: string) => void }) {
    this.panel = createHnmoPanel('hnmo-rummy-panel', tx('Event Inventory & MU Rummy', 'Túi Sự Kiện & MU Rummy'));
    onLanguageChange(() => {
      this.panel.setTitle(tx('Event Inventory & MU Rummy', 'Túi Sự Kiện & MU Rummy'));
      if (this.panel.isOpen()) this.render();
    });
  }

  isOpen(): boolean { return this.panel.isOpen(); }
  open(): void { this.panel.open(); this.render(); }
  close(): void { this.panel.close(); }
  toggle(): void { if (this.isOpen()) this.close(); else this.open(); }

  private render(): void {
    const body = this.panel.body;
    body.innerHTML = `
      <p style="margin:0 0 8px;opacity:0.9;">${escapeHtml(tx(
        'Combine Card Pieces and play MU Rummy directly via the server /rummy commands. Check the chat log for your current hand & score.',
        'Ghép Mảnh Bài và chơi MU Rummy trực tiếp qua lệnh /rummy của máy chủ. Xem nhật ký chat để biết bài trên tay & điểm.',
      ))}</p>
      <div style="display:flex;flex-wrap:wrap;gap:6px;margin-bottom:10px;">
        <button type="button" id="rummy-status">${escapeHtml(tx('Check Status', 'Xem Trạng Thái'))}</button>
        <button type="button" id="rummy-combine">${escapeHtml(tx('Combine Pieces', 'Ghép Mảnh'))}</button>
        <button type="button" id="rummy-start">${escapeHtml(tx('Start Game', 'Bắt Đầu Ván'))}</button>
        <button type="button" id="rummy-finish">${escapeHtml(tx('Finish & Claim', 'Kết Thúc & Nhận'))}</button>
      </div>
      <div style="margin-bottom:6px;font-size:12px;opacity:0.85;">${escapeHtml(tx('Select 3 hand slots (1–5) to match:', 'Chọn 3 ô bài (1–5) để ghép bộ:'))}</div>
      <div id="rummy-slots" style="display:flex;gap:6px;margin-bottom:10px;"></div>
      <button type="button" id="rummy-match">${escapeHtml(tx('Match Selected 3 Cards', 'Ghép 3 Lá Đã Chọn'))}</button>
    `;
    body.querySelectorAll<HTMLButtonElement>('button').forEach((btn) => {
      btn.style.cssText = 'padding:4px 10px;border:1px solid #8a6a30;background:#3a2b12;color:#ffe9a8;cursor:pointer;';
    });
    body.querySelector<HTMLButtonElement>('#rummy-status')!.onclick = () => this.options.sendChat('/rummy status');
    body.querySelector<HTMLButtonElement>('#rummy-combine')!.onclick = () => this.options.sendChat('/rummy combine');
    body.querySelector<HTMLButtonElement>('#rummy-start')!.onclick = () => this.options.sendChat('/rummy start');
    body.querySelector<HTMLButtonElement>('#rummy-finish')!.onclick = () => this.options.sendChat('/rummy finish');
    const slots = body.querySelector<HTMLElement>('#rummy-slots')!;
    for (let i = 1; i <= 5; i++) {
      const btn = document.createElement('button');
      btn.type = 'button';
      const active = this.selected.includes(i);
      btn.textContent = `#${i}`;
      btn.style.cssText = `padding:6px 12px;border:1px solid ${active ? '#f0d27a' : '#6d5528'};background:${active ? '#5b4318' : 'rgba(0,0,0,0.4)'};color:#ffe9a8;cursor:pointer;`;
      btn.onclick = () => {
        if (this.selected.includes(i)) this.selected = this.selected.filter((n) => n !== i);
        else if (this.selected.length < 3) this.selected = [...this.selected, i];
        this.render();
      };
      slots.append(btn);
    }
    const matchBtn = body.querySelector<HTMLButtonElement>('#rummy-match')!;
    const cmd = buildRummyMatchCommand(this.selected);
    matchBtn.disabled = cmd === null;
    matchBtn.style.opacity = cmd === null ? '0.5' : '1';
    matchBtn.onclick = () => {
      const next = buildRummyMatchCommand(this.selected);
      if (!next) return;
      this.options.sendChat(next);
      this.selected = [];
      this.render();
    };
  }
}

export class MatchingWindow {
  private readonly panel: HnmoPanel;
  private tab: 'party' | 'guild' = 'party';
  private query = '';
  private listings: MatchingListing[] = [];

  constructor(private readonly options: { heroName: () => string; level: () => number; message: (text: string) => void }) {
    this.panel = createHnmoPanel('hnmo-matching-panel', tx('Party / Guild Matching', 'Tìm Nhóm / Bang Hội'));
    onLanguageChange(() => {
      this.panel.setTitle(tx('Party / Guild Matching', 'Tìm Nhóm / Bang Hội'));
      if (this.panel.isOpen()) this.render();
    });
  }

  isOpen(): boolean { return this.panel.isOpen(); }
  open(): void { this.panel.open(); this.render(); }
  close(): void { this.panel.close(); }
  toggle(): void { if (this.isOpen()) this.close(); else this.open(); }

  private render(): void {
    const body = this.panel.body;
    body.innerHTML = `
      <div style="display:flex;gap:8px;margin-bottom:10px;">
        <button type="button" class="hnmo-match-tab" data-tab="party">${escapeHtml(tx('Party Matching', 'Tìm Nhóm'))}</button>
        <button type="button" class="hnmo-match-tab" data-tab="guild">${escapeHtml(tx('Guild Matching', 'Tìm Bang Hội'))}</button>
      </div>
      <div style="display:flex;gap:6px;margin-bottom:10px;">
        <input id="hnmo-match-query" type="text" value="${escapeHtml(this.query)}" placeholder="${escapeHtml(tx('Filter by title or leader...', 'Lọc theo tiêu đề hoặc chủ phòng...'))}" style="flex:1;padding:4px 8px;background:#16120b;color:#ffe9a8;border:1px solid #6d5528;" />
        <button type="button" id="hnmo-match-post" style="padding:4px 10px;border:1px solid #8a6a30;background:#3a2b12;color:#ffe9a8;cursor:pointer;">${escapeHtml(tx('Post My Listing', 'Đăng Tin'))}</button>
      </div>
      <div id="hnmo-match-list"></div>
    `;
    body.querySelectorAll<HTMLButtonElement>('.hnmo-match-tab').forEach((btn) => {
      const active = btn.dataset.tab === this.tab;
      btn.style.cssText = `padding:4px 10px;border:1px solid ${active ? '#f0d27a' : '#6d5528'};background:${active ? '#4a3817' : 'rgba(0,0,0,0.4)'};color:#ffe9a8;cursor:pointer;`;
      btn.onclick = () => { this.tab = btn.dataset.tab === 'guild' ? 'guild' : 'party'; this.render(); };
    });
    const input = body.querySelector<HTMLInputElement>('#hnmo-match-query')!;
    input.oninput = () => { this.query = input.value; this.renderList(body.querySelector('#hnmo-match-list')!); };
    body.querySelector<HTMLButtonElement>('#hnmo-match-post')!.onclick = () => {
      const leader = this.options.heroName() || 'Hero';
      this.listings = [
        {
          id: `${this.tab}-${Date.now()}`,
          kind: this.tab,
          leader,
          title: this.tab === 'party' ? tx('Hunting / Leveling Party', 'Nhóm Train / Săn Boss') : tx('Recruiting Active Members', 'Tuyển Thành Viên'),
          minLevel: Math.max(1, this.options.level()),
          note: tx('Whisper in game to join.', 'Nhắn tin trong game để tham gia.'),
        },
        ...this.listings.filter((entry) => !(entry.kind === this.tab && entry.leader === leader)),
      ];
      this.options.message(tx('Posted matching listing.', 'Đã đăng tin tìm nhóm / bang hội.'));
      this.renderList(body.querySelector('#hnmo-match-list')!);
    };
    this.renderList(body.querySelector('#hnmo-match-list')!);
  }

  private renderList(container: HTMLElement): void {
    const q = this.query.trim().toLowerCase();
    const filtered = this.listings.filter((item) => item.kind === this.tab
      && (!q || item.title.toLowerCase().includes(q) || item.leader.toLowerCase().includes(q)));
    container.innerHTML = '';
    if (filtered.length === 0) {
      container.innerHTML = `<div style="padding:10px;border:1px dashed #6d5528;opacity:0.8;">${escapeHtml(tx(
        'No matching listings found.',
        'Chưa có tin tuyển nào phù hợp.',
      ))}</div>`;
      return;
    }
    for (const item of filtered) {
      const row = document.createElement('div');
      row.style.cssText = 'padding:6px 8px;border:1px solid #59441e;margin-bottom:6px;';
      row.innerHTML = `<strong>${escapeHtml(item.title)}</strong> · ${escapeHtml(item.leader)} (Lv ${item.minLevel})<div style="font-size:12px;opacity:0.8;">${escapeHtml(item.note)}</div>`;
      container.append(row);
    }
  }
}

export class StoreSearchWindow {
  private readonly panel: HnmoPanel;
  private query = '';

  constructor(private readonly options: {
    nearbyStores: () => PersonalStoreEntry[];
    openStore: (playerId: number) => void;
  }) {
    this.panel = createHnmoPanel('hnmo-store-search-panel', tx('Personal Store Search', 'Tìm Cửa Hàng Cá Nhân'));
    onLanguageChange(() => {
      this.panel.setTitle(tx('Personal Store Search', 'Tìm Cửa Hàng Cá Nhân'));
      if (this.panel.isOpen()) this.render();
    });
  }

  isOpen(): boolean { return this.panel.isOpen(); }
  open(): void { this.panel.open(); this.render(); }
  close(): void { this.panel.close(); }
  toggle(): void { if (this.isOpen()) this.close(); else this.open(); }

  private render(): void {
    const body = this.panel.body;
    body.innerHTML = `
      <div style="display:flex;gap:6px;margin-bottom:10px;">
        <input id="hnmo-store-query" type="text" value="${escapeHtml(this.query)}" placeholder="${escapeHtml(tx('Search store title or seller...', 'Tìm tên cửa hàng hoặc người bán...'))}" style="flex:1;padding:4px 8px;background:#16120b;color:#ffe9a8;border:1px solid #6d5528;" />
        <button type="button" id="hnmo-store-refresh" style="padding:4px 10px;border:1px solid #8a6a30;background:#3a2b12;color:#ffe9a8;cursor:pointer;">${escapeHtml(tx('Refresh', 'Làm Mới'))}</button>
      </div>
      <div id="hnmo-store-results"></div>
    `;
    const input = body.querySelector<HTMLInputElement>('#hnmo-store-query')!;
    input.oninput = () => { this.query = input.value; this.renderResults(body.querySelector('#hnmo-store-results')!); };
    body.querySelector<HTMLButtonElement>('#hnmo-store-refresh')!.onclick = () => this.renderResults(body.querySelector('#hnmo-store-results')!);
    this.renderResults(body.querySelector('#hnmo-store-results')!);
  }

  private renderResults(container: HTMLElement): void {
    const matches = filterPersonalStores(this.options.nearbyStores(), this.query);
    container.innerHTML = '';
    if (matches.length === 0) {
      container.innerHTML = `<div style="padding:10px;border:1px dashed #6d5528;opacity:0.8;">${escapeHtml(tx(
        'No nearby personal stores match your search.',
        'Không có cửa hàng cá nhân nào gần đây khớp tìm kiếm.',
      ))}</div>`;
      return;
    }
    for (const store of matches) {
      const row = document.createElement('div');
      row.style.cssText = 'display:flex;justify-content:space-between;align-items:center;padding:6px 8px;border:1px solid #59441e;margin-bottom:6px;';
      row.innerHTML = `<div><strong>${escapeHtml(store.title)}</strong><div style="font-size:12px;opacity:0.8;">${escapeHtml(store.seller)}</div></div>`;
      const openBtn = document.createElement('button');
      openBtn.type = 'button';
      openBtn.textContent = tx('Inspect', 'Xem Hàng');
      openBtn.style.cssText = 'padding:3px 10px;border:1px solid #8a6a30;background:#3a2b12;color:#ffe9a8;cursor:pointer;';
      openBtn.onclick = () => { this.options.openStore(store.id); };
      row.append(openBtn);
      container.append(row);
    }
  }
}
