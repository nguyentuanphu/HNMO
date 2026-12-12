// Season 9 extra system windows (I4):
// - Gremory Case (K): Character / Account event reward storage with expiry countdown & claim action.
// - Event Inventory & MU Rummy: card piece summary + interactive 5-card MU Rummy board wired to /rummy commands.
// - Party / Guild Matching: search/filter & quick-post helpers for Party and Guild matching.
// - Personal Store Search: live search across nearby open personal stores with one-click inspect/buy.

import { currentLanguage, onLanguageChange } from '../i18n.js';
import { createHnmoPanel, type HnmoPanel } from './hnmoPanel.js';
import { escapeHtml } from './escapeHtml.js';
import { read, type PacketValues } from '../net/packets.js';

export interface GremoryRewardItem {
  /** The reward's id: 32 hex digits (F5 62 "id"). */
  id: string;
  /** The reward's auth code, sent back with a claim. */
  auth: number;
  storage: 'character' | 'account';
  name: string;
  source: string;
  expiresAtUtc: number | null;
  level?: number;
  bound?: boolean;
}

/** One reward as the server lists it (F5 62). */
export interface GremoryServerReward {
  id: string;
  auth: number;
  storage: string;
  name: string;
  sourceEn: string;
  sourceVi: string;
  level: number;
  bound: boolean;
  expiresAtUtc: number | null;
}

/** Turns the reward id's 32 hex digits into the 16 bytes of the claim (F5 63), in written order. */
export function gremoryIdBytes(id: string): Uint8Array | null {
  if (!/^[0-9a-fA-F]{32}$/.test(id)) return null;
  const bytes = new Uint8Array(16);
  for (let i = 0; i < 16; i++) bytes[i] = parseInt(id.slice(i * 2, i * 2 + 2), 16);
  return bytes;
}

/** Maps the server's list (F5 62) to window rows. */
export function gremoryItemsFromServer(rewards: readonly GremoryServerReward[], vi: boolean): GremoryRewardItem[] {
  return rewards.map((r) => ({
    id: r.id,
    auth: r.auth,
    storage: r.storage === 'account' ? 'account' : 'character',
    name: r.level > 0 ? `${r.name} +${r.level}` : r.name,
    source: vi ? r.sourceVi : r.sourceEn,
    expiresAtUtc: r.expiresAtUtc,
    level: r.level,
    bound: r.bound,
  }));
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

type SendPacket = (name: string, fields: PacketValues) => void;

export class GremoryCaseWindow {
  private readonly panel: HnmoPanel;
  private tab: 'character' | 'account' = 'character';
  private items: GremoryRewardItem[] = [];
  /** The list hasn't arrived since the window opened. */
  private loading = false;
  /** The reward whose claim was sent and not answered yet. */
  private claiming: string | null = null;
  private status = '';

  constructor(private readonly options: { message: (text: string) => void; send: SendPacket }) {
    this.panel = createHnmoPanel('hnmo-gremory-panel', tx('Gremory Case (Alt+K)', 'Kho Thưởng Gremory (Alt+K)'));
    onLanguageChange(() => {
      this.panel.setTitle(tx('Gremory Case (Alt+K)', 'Kho Thưởng Gremory (Alt+K)'));
      if (this.panel.isOpen()) this.render();
    });
  }

  isOpen(): boolean { return this.panel.isOpen(); }
  open(): void {
    this.panel.open();
    this.refresh();
  }
  close(): void { this.panel.close(); }
  toggle(): void { if (this.isOpen()) this.close(); else this.open(); }

  /** Asks the server for the list (F5 61). */
  refresh(): void {
    this.loading = true;
    this.options.send('HnmoGremoryCaseRequest', {});
    this.render();
  }

  setItems(items: GremoryRewardItem[]): void {
    this.items = items;
    if (this.panel.isOpen()) this.render();
  }

  /** F5 62 (list), F5 64 (claim result), F5 66 (a reward landed). Returns whether the packet was one of them. */
  handle(bytes: Uint8Array): boolean {
    if (bytes.length < 5 || bytes[0] !== 0xc2 || bytes[3] !== 0xf5) return false;
    const sub = bytes[4];
    const name = sub === 0x62 ? 'HnmoGremoryCaseList' : sub === 0x64 ? 'HnmoGremoryCaseClaimResult' : sub === 0x66 ? 'HnmoGremoryCaseNotice' : null;
    if (!name) return false;
    const parsed = read('ServerToClient', name, bytes);
    let data: Record<string, unknown>;
    try {
      data = JSON.parse(typeof parsed.Json === 'string' ? parsed.Json : '') as Record<string, unknown>;
    } catch {
      return true;
    }
    if (sub === 0x62) {
      this.loading = false;
      if (data.ok === true && Array.isArray(data.rewards)) {
        this.status = '';
        this.setItems(gremoryItemsFromServer(data.rewards as GremoryServerReward[], currentLanguage() === 'vi'));
      } else {
        this.status = typeof data.message === 'string' ? data.message : tx('The Gremory Case could not be loaded.', 'Không thể tải Kho Thưởng Gremory.');
        this.render();
      }
    } else if (sub === 0x64) {
      const id = typeof data.id === 'string' ? data.id : '';
      const message = typeof data.message === 'string' ? data.message : '';
      if (this.claiming === id) this.claiming = null;
      if (data.ok === true) {
        // Only the server's acknowledgement removes the row.
        this.items = this.items.filter((entry) => entry.id !== id);
        this.status = '';
      } else {
        this.status = message;
      }
      if (message) this.options.message(message);
      if (this.panel.isOpen()) this.render();
    } else {
      if (typeof data.message === 'string') this.options.message(data.message);
      if (this.panel.isOpen()) this.refresh();
    }
    return true;
  }

  private claim(item: GremoryRewardItem): void {
    if (this.claiming) return;
    const id = gremoryIdBytes(item.id);
    if (!id) return;
    this.claiming = item.id;
    this.status = '';
    this.options.send('HnmoGremoryCaseClaim', { RewardId: id, AuthCode: item.auth >>> 0 });
    this.render();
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
      <div id="hnmo-gremory-status" style="margin:0 0 8px;color:#ff9a7a;"></div>
      <div id="hnmo-gremory-list"></div>
    `;
    body.querySelector<HTMLElement>('#hnmo-gremory-status')!.textContent = this.status;
    body.querySelectorAll<HTMLButtonElement>('.hnmo-s9-tab').forEach((btn) => {
      const active = btn.dataset.tab === this.tab;
      btn.style.cssText = `padding:4px 10px;border:1px solid ${active ? '#f0d27a' : '#6d5528'};background:${active ? '#4a3817' : 'rgba(0,0,0,0.4)'};color:#ffe9a8;cursor:pointer;`;
      btn.onclick = () => { this.tab = btn.dataset.tab === 'account' ? 'account' : 'character'; this.render(); };
    });
    const list = body.querySelector<HTMLElement>('#hnmo-gremory-list')!;
    if (this.loading && this.items.length === 0) {
      list.innerHTML = `<div style="padding:10px;opacity:0.8;">${escapeHtml(tx('Loading...', 'Đang tải...'))}</div>`;
      return;
    }
    if (visible.length === 0) {
      list.innerHTML = `<div style="padding:10px;border:1px dashed #6d5528;opacity:0.8;">${escapeHtml(tx(
        'No unclaimed rewards in this storage.',
        'Chưa có phần thưởng nào trong ngăn này.',
      ))}</div>`;
      return;
    }
    for (const item of visible) {
      const row = document.createElement('div');
      row.className = 'hnmo-gremory-row';
      row.dataset.rewardId = item.id;
      row.style.cssText = 'display:flex;justify-content:space-between;align-items:center;padding:6px 8px;border:1px solid #59441e;margin-bottom:6px;';
      const bound = item.bound ? ` · ${tx('Bound', 'Khoá')}` : '';
      row.innerHTML = `<div><strong>${escapeHtml(item.name)}</strong><div style="font-size:12px;opacity:0.8;">${escapeHtml(item.source)} · ${escapeHtml(formatGremoryExpiry(item.expiresAtUtc))}${escapeHtml(bound)}</div></div>`;
      const claim = document.createElement('button');
      claim.type = 'button';
      claim.className = 'hnmo-gremory-claim';
      const pending = this.claiming === item.id;
      claim.textContent = pending ? tx('Claiming...', 'Đang nhận...') : tx('Claim', 'Nhận');
      claim.disabled = this.claiming !== null;
      claim.style.cssText = `padding:3px 10px;border:1px solid #8a6a30;background:#3a2b12;color:#ffe9a8;cursor:pointer;opacity:${claim.disabled ? '0.6' : '1'};`;
      claim.onclick = () => this.claim(item);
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
        <button type="button" id="hnmo-match-post" disabled title="${escapeHtml(tx('Coming soon', 'Sắp ra mắt'))}" style="padding:4px 10px;border:1px solid #6d5528;background:rgba(0,0,0,0.4);color:#ffe9a8;opacity:0.5;cursor:not-allowed;">${escapeHtml(tx('Post My Listing (coming soon)', 'Đăng Tin (sắp ra mắt)'))}</button>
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
    // The server has no matching listings yet: Post stays disabled ("coming soon") so it can never
    // claim a listing was posted when nobody else can see it.
    const post = body.querySelector<HTMLButtonElement>('#hnmo-match-post')!;
    post.onclick = () => {
      this.options.message(tx('Party / Guild matching is coming soon.', 'Tìm nhóm / bang hội sắp ra mắt.'));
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
