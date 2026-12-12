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

/**
 * C2 F5 62 is also the skill cooldown snapshot (`{"c":[...]}`). Only a JSON object
 * with an "ok" field is the Gremory list; anything else belongs to another reader.
 */
export function isGremoryListJson(data: unknown): boolean {
  return typeof data === 'object' && data !== null && !Array.isArray(data) && 'ok' in data;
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

/** A listing as the server sends it (F5 68). */
export interface MatchingListing {
  id: number;
  leader: string;
  title: string;
  minLevel: number;
  maxLevel: number;
  members: number;
  /** The party size of the server (config); absent from older servers. */
  maxMembers?: number;
  guild: string | null;
  mine: boolean;
}

/** An applicant of the own listing (F5 68). */
export interface MatchingApplicant {
  name: string;
  level: number;
  class: string | null;
}

/** The matching board's state for this player (F5 68). */
export interface MatchingState {
  kind: 'party' | 'guild';
  action: string;
  ok: boolean;
  error: string | null;
  message: string | null;
  listings: MatchingListing[];
  myListingId: number | null;
  myApplication: number | null;
  applicants: MatchingApplicant[];
}

/** One item for sale found on the server (F5 6B). */
export interface StoreSearchHit {
  seller: string;
  sellerId: number;
  store: string;
  map: number;
  mapName: string;
  x: number;
  y: number;
  name: string;
  level: number;
  excellent: boolean;
  price: number;
  currency: string;
}

/** Builds a matching command (F5 67): JSON of at most 250 bytes; the texts are cut to 40 characters. */
export function matchingCommand(fields: { action: string; kind: 'party' | 'guild'; q?: string; title?: string; minLevel?: number; maxLevel?: number; id?: number; name?: string }): string {
  const cut = (text: string | undefined) => (text === undefined ? undefined : Array.from(text.trim()).slice(0, 40).join(''));
  const json = JSON.stringify({ ...fields, q: cut(fields.q), title: cut(fields.title) });
  return new TextEncoder().encode(json).length <= 250 ? json : JSON.stringify({ action: fields.action, kind: fields.kind });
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
  private claimTimer: ReturnType<typeof setTimeout> | null = null;
  private status = '';
  private keepClaimError = false;

  constructor(private readonly options: { message: (text: string) => void; send: SendPacket; claimTimeoutMs?: number }) {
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
    // A fresh list settles any claim still waiting: the row is gone or claimable again.
    this.endClaim();
    // A refresh the player asks for drops a refusal kept from an earlier claim.
    this.keepClaimError = false;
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
      // The cooldown snapshot shares this code: leave it to the skills reader.
      if (!isGremoryListJson(data)) return false;
      this.loading = false;
      if (data.ok === true && Array.isArray(data.rewards)) {
        // The server sends a fresh list right after a refused claim: keep the refusal shown.
        if (!this.keepClaimError) this.status = '';
        this.keepClaimError = false;
        this.setItems(gremoryItemsFromServer(data.rewards as GremoryServerReward[], currentLanguage() === 'vi'));
      } else {
        this.keepClaimError = false;
        this.status = typeof data.message === 'string' ? data.message : tx('The Gremory Case could not be loaded.', 'Không thể tải Kho Thưởng Gremory.');
        this.render();
      }
    } else if (sub === 0x64) {
      const id = typeof data.id === 'string' ? data.id : '';
      const message = typeof data.message === 'string' ? data.message : '';
      if (this.claiming === id) this.endClaim();
      if (data.ok === true) {
        // Only the server's acknowledgement removes the row.
        this.items = this.items.filter((entry) => entry.id !== id);
        this.status = '';
        this.keepClaimError = false;
      } else {
        this.status = message;
        this.keepClaimError = message !== '';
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
    this.keepClaimError = false;
    // No answer in time (a lost packet): the buttons come back and the list is asked again.
    this.claimTimer = setTimeout(() => {
      this.claimTimer = null;
      if (!this.claiming) return;
      const text = tx('No answer from the server. Check the list and try again.', 'Máy chủ không trả lời. Hãy xem lại danh sách và thử lại.');
      this.options.message(text);
      this.refresh();
      this.status = text;
      if (this.panel.isOpen()) this.render();
    }, this.options.claimTimeoutMs ?? 10_000);
    this.options.send('HnmoGremoryCaseClaim', { RewardId: id, AuthCode: item.auth >>> 0 });
    this.render();
  }

  private endClaim(): void {
    this.claiming = null;
    if (this.claimTimer !== null) {
      clearTimeout(this.claimTimer);
      this.claimTimer = null;
    }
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
  private state: MatchingState | null = null;
  private status = '';

  constructor(private readonly options: { level: () => number; message: (text: string) => void; send: SendPacket }) {
    this.panel = createHnmoPanel('hnmo-matching-panel', tx('Party / Guild Matching', 'Tìm Nhóm / Bang Hội'));
    onLanguageChange(() => {
      this.panel.setTitle(tx('Party / Guild Matching', 'Tìm Nhóm / Bang Hội'));
      if (this.panel.isOpen()) this.render();
    });
  }

  isOpen(): boolean { return this.panel.isOpen(); }
  open(): void { this.panel.open(); this.command('list', { q: this.query }); this.render(); }
  close(): void { this.panel.close(); }
  toggle(): void { if (this.isOpen()) this.close(); else this.open(); }

  /** F5 68 (state) and F5 69 (notice). Returns whether the packet was one of them. */
  handle(bytes: Uint8Array): boolean {
    if (bytes.length < 5 || bytes[0] !== 0xc2 || bytes[3] !== 0xf5 || (bytes[4] !== 0x68 && bytes[4] !== 0x69)) return false;
    const parsed = read('ServerToClient', bytes[4] === 0x68 ? 'HnmoMatchingState' : 'HnmoMatchingNotice', bytes);
    let data: Record<string, unknown>;
    try {
      data = JSON.parse(typeof parsed.Json === 'string' ? parsed.Json : '') as Record<string, unknown>;
    } catch {
      return true;
    }
    if (bytes[4] === 0x68) {
      const state = data as unknown as MatchingState;
      if (state.kind !== this.tab) return true;
      this.state = state;
      this.status = state.ok ? '' : state.message ?? '';
      if (state.ok && state.action === 'post') this.options.message(tx('Your listing is on the board.', 'Tin của bạn đã được đăng.'));
      if (!state.ok && state.message) this.options.message(state.message);
    } else {
      if (typeof data.message === 'string') this.options.message(data.message);
      if (this.panel.isOpen()) this.command('list', { q: this.query });
    }
    if (this.panel.isOpen()) this.render();
    return true;
  }

  private command(action: string, extra: { q?: string; title?: string; minLevel?: number; maxLevel?: number; id?: number; name?: string } = {}): void {
    this.options.send('HnmoMatchingCommand', { Json: matchingCommand({ action, kind: this.tab, ...extra }) });
  }

  private render(): void {
    const body = this.panel.body;
    const state = this.state?.kind === this.tab ? this.state : null;
    const level = Math.max(1, this.options.level());
    body.innerHTML = `
      <div style="display:flex;gap:8px;margin-bottom:10px;">
        <button type="button" class="hnmo-match-tab" data-tab="party">${escapeHtml(tx('Party Matching', 'Tìm Nhóm'))}</button>
        <button type="button" class="hnmo-match-tab" data-tab="guild">${escapeHtml(tx('Guild Matching', 'Tìm Bang Hội'))}</button>
      </div>
      <div style="display:flex;gap:6px;margin-bottom:8px;">
        <input id="hnmo-match-query" type="text" maxlength="40" value="${escapeHtml(this.query)}" placeholder="${escapeHtml(tx('Search title, leader or guild...', 'Tìm theo tiêu đề, chủ phòng hoặc bang...'))}" style="flex:1;padding:4px 8px;background:#16120b;color:#ffe9a8;border:1px solid #6d5528;" />
        <button type="button" id="hnmo-match-search" style="padding:4px 10px;border:1px solid #8a6a30;background:#3a2b12;color:#ffe9a8;cursor:pointer;">${escapeHtml(tx('Search', 'Tìm'))}</button>
      </div>
      <div id="hnmo-match-own" style="padding:6px 8px;border:1px solid #6d5528;margin-bottom:8px;"></div>
      <div id="hnmo-match-status" style="margin:0 0 8px;color:#ff9a7a;"></div>
      <div id="hnmo-match-list"></div>
    `;
    body.querySelector<HTMLElement>('#hnmo-match-status')!.textContent = this.status;
    body.querySelectorAll<HTMLButtonElement>('.hnmo-match-tab').forEach((btn) => {
      const active = btn.dataset.tab === this.tab;
      btn.style.cssText = `padding:4px 10px;border:1px solid ${active ? '#f0d27a' : '#6d5528'};background:${active ? '#4a3817' : 'rgba(0,0,0,0.4)'};color:#ffe9a8;cursor:pointer;`;
      btn.onclick = () => {
        this.tab = btn.dataset.tab === 'guild' ? 'guild' : 'party';
        this.state = null;
        this.status = '';
        this.command('list', { q: this.query });
        this.render();
      };
    });
    const input = body.querySelector<HTMLInputElement>('#hnmo-match-query')!;
    input.oninput = () => { this.query = input.value; };
    input.onkeydown = (event) => { if (event.key === 'Enter') this.command('list', { q: this.query }); };
    body.querySelector<HTMLButtonElement>('#hnmo-match-search')!.onclick = () => this.command('list', { q: this.query });

    const own = body.querySelector<HTMLElement>('#hnmo-match-own')!;
    if (state?.myListingId) {
      own.innerHTML = `<div style="margin-bottom:6px;">${escapeHtml(tx('Your listing is on the board. Requests to join:', 'Tin của bạn đang được đăng. Yêu cầu tham gia:'))}</div><div id="hnmo-match-applicants"></div>`;
      const remove = button(tx('Remove my listing', 'Gỡ tin của tôi'), 'hnmo-match-remove');
      remove.onclick = () => this.command('remove');
      own.append(remove);
      const applicants = own.querySelector<HTMLElement>('#hnmo-match-applicants')!;
      if (state.applicants.length === 0) applicants.textContent = tx('No requests yet.', 'Chưa có yêu cầu nào.');
      for (const applicant of state.applicants) {
        const row = document.createElement('div');
        row.className = 'hnmo-match-applicant';
        row.dataset.name = applicant.name;
        row.style.cssText = 'display:flex;justify-content:space-between;align-items:center;margin-bottom:4px;';
        const label = document.createElement('span');
        label.textContent = `${applicant.name} · Lv ${applicant.level}${applicant.class ? ` · ${applicant.class}` : ''}`;
        const accept = button(tx('Accept', 'Nhận'), '');
        accept.onclick = () => this.command('accept', { name: applicant.name });
        const reject = button(tx('Decline', 'Từ chối'), '');
        reject.onclick = () => this.command('reject', { name: applicant.name });
        const actions = document.createElement('span');
        actions.append(accept, reject);
        row.append(label, actions);
        applicants.append(row);
      }
    } else {
      own.innerHTML = `
        <div style="display:flex;gap:6px;flex-wrap:wrap;align-items:center;">
          <input id="hnmo-match-title" type="text" maxlength="40" placeholder="${escapeHtml(tx('Title of your listing', 'Tiêu đề tin của bạn'))}" style="flex:1;min-width:140px;padding:4px 8px;background:#16120b;color:#ffe9a8;border:1px solid #6d5528;" />
          <label>${escapeHtml(tx('Level', 'Cấp'))} <input id="hnmo-match-min" type="number" min="1" max="1000" value="${Math.max(1, level - 50)}" style="width:60px;" /></label>
          <label>- <input id="hnmo-match-max" type="number" min="1" max="1000" value="${level + 50}" style="width:60px;" /></label>
        </div>`;
      const post = button(tx('Post My Listing', 'Đăng Tin'), 'hnmo-match-post');
      post.onclick = () => {
        const title = own.querySelector<HTMLInputElement>('#hnmo-match-title')!.value;
        const minLevel = Number(own.querySelector<HTMLInputElement>('#hnmo-match-min')!.value) || 1;
        const maxLevel = Number(own.querySelector<HTMLInputElement>('#hnmo-match-max')!.value) || 1000;
        // The listing counts as posted only when the server's state says so.
        this.command('post', { title, minLevel, maxLevel });
      };
      own.append(post);
    }

    const list = body.querySelector<HTMLElement>('#hnmo-match-list')!;
    const listings = state?.listings ?? [];
    if (!state) {
      list.innerHTML = `<div style="padding:10px;opacity:0.8;">${escapeHtml(tx('Loading...', 'Đang tải...'))}</div>`;
      return;
    }
    if (listings.length === 0) {
      list.innerHTML = `<div style="padding:10px;border:1px dashed #6d5528;opacity:0.8;">${escapeHtml(tx('No matching listings found.', 'Chưa có tin tuyển nào phù hợp.'))}</div>`;
      return;
    }
    for (const item of listings) {
      const row = document.createElement('div');
      row.className = 'hnmo-match-row';
      row.dataset.listingId = String(item.id);
      row.style.cssText = 'display:flex;justify-content:space-between;align-items:center;padding:6px 8px;border:1px solid #59441e;margin-bottom:6px;';
      const info = document.createElement('div');
      const title = document.createElement('strong');
      title.textContent = item.title;
      const detail = document.createElement('div');
      detail.style.cssText = 'font-size:12px;opacity:0.8;';
      detail.textContent = `${item.guild ? `${item.guild} · ` : ''}${item.leader} · Lv ${item.minLevel}-${item.maxLevel}${this.tab === 'party' ? ` · ${item.members}${item.maxMembers ? `/${item.maxMembers}` : ''}` : ''}`;
      info.append(title, detail);
      row.append(info);
      if (item.mine) {
        const mine = document.createElement('span');
        mine.textContent = tx('Yours', 'Của bạn');
        row.append(mine);
      } else if (state.myApplication === item.id) {
        const cancel = button(tx('Cancel request', 'Hủy yêu cầu'), '');
        cancel.onclick = () => this.command('cancel');
        row.append(cancel);
      } else {
        const join = button(tx('Ask to join', 'Xin tham gia'), '');
        join.className = 'hnmo-match-join';
        join.onclick = () => this.command('join', { id: item.id });
        row.append(join);
      }
      list.append(row);
    }
  }
}

function button(text: string, id: string): HTMLButtonElement {
  const element = document.createElement('button');
  element.type = 'button';
  if (id) element.id = id;
  element.textContent = text;
  element.style.cssText = 'margin-left:4px;padding:3px 10px;border:1px solid #8a6a30;background:#3a2b12;color:#ffe9a8;cursor:pointer;';
  return element;
}

export class StoreSearchWindow {
  private readonly panel: HnmoPanel;
  private query = '';
  private hits: StoreSearchHit[] = [];
  private total = 0;
  private searched = false;
  private status = '';

  constructor(private readonly options: {
    nearbyStores: () => PersonalStoreEntry[];
    openStore: (playerId: number) => void;
    send: SendPacket;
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

  /** F5 6B (search result). Returns whether the packet was it. */
  handle(bytes: Uint8Array): boolean {
    if (bytes.length < 5 || bytes[0] !== 0xc2 || bytes[3] !== 0xf5 || bytes[4] !== 0x6b) return false;
    const parsed = read('ServerToClient', 'HnmoStoreSearchResult', bytes);
    try {
      const data = JSON.parse(typeof parsed.Json === 'string' ? parsed.Json : '') as { ok: boolean; message: string | null; total: number; results: StoreSearchHit[] };
      this.searched = true;
      this.hits = data.ok && Array.isArray(data.results) ? data.results : [];
      this.total = data.ok ? data.total : 0;
      this.status = data.ok ? '' : data.message ?? '';
    } catch {
      return true;
    }
    if (this.panel.isOpen()) this.render();
    return true;
  }

  private search(): void {
    const query = Array.from(this.query.trim()).slice(0, 40).join('');
    if (Array.from(query).length < 2) {
      this.status = tx('Type at least 2 characters.', 'Nhập ít nhất 2 ký tự.');
      this.render();
      return;
    }
    this.options.send('HnmoStoreSearchRequest', { Query: query });
  }

  private render(): void {
    const body = this.panel.body;
    body.innerHTML = `
      <div style="display:flex;gap:6px;margin-bottom:10px;">
        <input id="hnmo-store-query" type="text" maxlength="40" value="${escapeHtml(this.query)}" placeholder="${escapeHtml(tx('Item name, e.g. Jewel of Bless', 'Tên vật phẩm, ví dụ Ngọc Ước Nguyện'))}" style="flex:1;padding:4px 8px;background:#16120b;color:#ffe9a8;border:1px solid #6d5528;" />
        <button type="button" id="hnmo-store-refresh" style="padding:4px 10px;border:1px solid #8a6a30;background:#3a2b12;color:#ffe9a8;cursor:pointer;">${escapeHtml(tx('Search', 'Tìm'))}</button>
      </div>
      <div id="hnmo-store-status" style="margin:0 0 8px;color:#ff9a7a;"></div>
      <div id="hnmo-store-results"></div>
    `;
    body.querySelector<HTMLElement>('#hnmo-store-status')!.textContent = this.status;
    const input = body.querySelector<HTMLInputElement>('#hnmo-store-query')!;
    input.oninput = () => { this.query = input.value; };
    input.onkeydown = (event) => { if (event.key === 'Enter') this.search(); };
    body.querySelector<HTMLButtonElement>('#hnmo-store-refresh')!.onclick = () => this.search();
    const container = body.querySelector<HTMLElement>('#hnmo-store-results')!;
    if (!this.searched) {
      container.innerHTML = `<div style="padding:10px;opacity:0.8;">${escapeHtml(tx(
        'Search every open personal store on this server by item name. To buy, walk to the store.',
        'Tìm vật phẩm trong mọi cửa hàng cá nhân đang mở trên máy chủ. Muốn mua, hãy đi đến cửa hàng.',
      ))}</div>`;
      return;
    }
    if (this.hits.length === 0) {
      container.innerHTML = `<div style="padding:10px;border:1px dashed #6d5528;opacity:0.8;">${escapeHtml(tx('No open store sells that item.', 'Không có cửa hàng nào đang bán vật phẩm này.'))}</div>`;
      return;
    }
    if (this.total > this.hits.length) {
      const more = document.createElement('div');
      more.style.cssText = 'font-size:12px;opacity:0.8;margin-bottom:6px;';
      more.textContent = tx(`Showing ${this.hits.length} of ${this.total}. Search more exactly to see the rest.`, `Hiện ${this.hits.length}/${this.total}. Hãy tìm cụ thể hơn để xem thêm.`);
      container.append(more);
    }
    const nearby = new Set(this.options.nearbyStores().map((store) => store.id));
    for (const hit of this.hits) {
      const row = document.createElement('div');
      row.className = 'hnmo-store-hit';
      row.style.cssText = 'display:flex;justify-content:space-between;align-items:center;padding:6px 8px;border:1px solid #59441e;margin-bottom:6px;';
      const info = document.createElement('div');
      const name = document.createElement('strong');
      name.textContent = `${hit.name} · ${hit.price.toLocaleString()} ${hit.currency}`;
      if (hit.excellent) name.style.color = '#7cfc7c';
      const where = document.createElement('div');
      where.style.cssText = 'font-size:12px;opacity:0.8;';
      where.textContent = `${hit.seller}${hit.store ? ` · ${hit.store}` : ''} · ${hit.mapName} (${hit.x}, ${hit.y})`;
      info.append(name, where);
      row.append(info);
      if (nearby.has(hit.sellerId)) {
        const open = button(tx('Inspect', 'Xem Hàng'), '');
        open.onclick = () => { this.options.openStore(hit.sellerId); };
        row.append(open);
      } else {
        const walk = document.createElement('span');
        walk.style.cssText = 'font-size:12px;opacity:0.8;';
        walk.textContent = tx('Walk there to buy', 'Đi đến để mua');
        row.append(walk);
      }
      container.append(row);
    }
  }
}
