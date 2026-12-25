// HNMO Combining Leftovers & Surplus Material Exchange window (F10 or Exchange NPC):
// lets players upgrade leftover Kundun boxes using jewels + Zen and trade surplus materials via F5 40 / F5 41.

import { currentLanguage, onLanguageChange } from '../i18n.js';
import { read, type PacketValues } from '../net/packets.js';
import { createHnmoPanel, type HnmoPanel } from './hnmoPanel.js';
import { escapeHtml } from './escapeHtml.js';
import { refusedInArena } from './serverAnswer.js';

export interface LeftoverIngredientState {
  group: number;
  number: number;
  exactLevel: number;
  count: number;
  nameEn: string;
  nameVi: string;
  have: number;
}

export interface LeftoverRecipeState {
  id: string;
  nameEn: string;
  nameVi: string;
  enabled: boolean;
  successRatePercent: number;
  zenCost: number;
  outputGroup: number;
  outputNumber: number;
  outputLevel: number;
  requiredStageBoxLevel: number;
  blockedBySeasonStage: boolean;
  blockedByAdminCap?: boolean;
  /** '', 'recipeDisabled', 'adminCap' or 'seasonCap' (same for every player). */
  lockReason?: string;
  /** lockReason, else 'zen', 'materials' or 'other' for this player; '' when the recipe can be combined. */
  playerBlockReason?: string;
  canCombine: boolean;
  inputs: LeftoverIngredientState[];
}

export interface LeftoverOfferState {
  id: string;
  nameEn: string;
  nameVi: string;
  enabled: boolean;
  inputCount: number;
  have: number;
  rewardCoins: number;
  rewardCoinType: string;
  rewardZen: number;
  rewardItemCount: number;
  canExchange: boolean;
}

export interface LeftoversStatePayload {
  v: number;
  enabled: boolean;
  exchangeNpcNumber: number;
  effectiveMaxBoxLevel: number;
  configuredMaxBoxLevel?: number;
  seasonMaxBoxLevel?: number;
  zen?: number | null;
  notice?: { status: string; messageEn: string; messageVi: string } | null;
  recipes: LeftoverRecipeState[];
  offers: LeftoverOfferState[];
}

const SUBCODE_STATE = 0x41;

function isVi(): boolean {
  return currentLanguage() === 'vi';
}

function tx(en: string, vi: string): string {
  return isVi() ? vi : en;
}

export class LeftoversWindow {
  private readonly panel: HnmoPanel;
  private state: LeftoversStatePayload | null = null;
  private activeTab: 'combine' | 'exchange' = 'combine';
  private loadTimedOut = false;
  private loadTimer: ReturnType<typeof setTimeout> | null = null;

  constructor(private readonly send: (name: string, fields: PacketValues) => void) {
    this.panel = createHnmoPanel('hnmo-leftovers-panel', tx('Combining Leftovers & Exchange (F10)', 'Đổi Đồ Dư & Nâng Hộp (F10)'));
    onLanguageChange(() => {
      this.panel.setTitle(tx('Combining Leftovers & Exchange (F10)', 'Đổi Đồ Dư & Nâng Hộp (F10)'));
      if (this.panel.isOpen()) this.render();
    });
  }

  public isOpen(): boolean {
    return this.panel.isOpen();
  }

  public open(): void {
    if (refusedInArena()) return;
    this.panel.setTitle(tx('Combining Leftovers & Exchange (F10)', 'Đổi Đồ Dư & Nâng Hộp (F10)'));
    this.panel.open();
    this.requestState();
    this.render();
  }

  public close(): void {
    this.panel.close();
  }

  public toggle(): void {
    if (this.panel.isOpen()) this.close();
    else this.open();
  }

  public requestState(): void {
    this.loadTimedOut = false;
    if (this.loadTimer) clearTimeout(this.loadTimer);
    this.loadTimer = setTimeout(() => {
      this.loadTimer = null;
      if (!this.state) {
        this.loadTimedOut = true;
        if (this.panel.isOpen()) this.render();
      }
    }, 5000);
    this.send('HnmoLeftoversCommand', { Action: 0, Id: '' });
  }

  public handle(bytes: Uint8Array): boolean {
    if (bytes.length < 5 || bytes[0] !== 0xC2 || bytes[3] !== 0xF5 || bytes[4] !== SUBCODE_STATE) {
      return false;
    }

    const parsed = read('ServerToClient', 'HnmoLeftoversState', bytes);
    const json = typeof parsed.Json === 'string' ? parsed.Json : '';
    if (!json) return true;
    try {
      this.state = JSON.parse(json) as LeftoversStatePayload;
      this.loadTimedOut = false;
      if (this.loadTimer) { clearTimeout(this.loadTimer); this.loadTimer = null; }
      if (!this.panel.isOpen()) {
        this.panel.open();
      }
      this.render();
    } catch {
      // Ignore malformed payload.
    }
    return true;
  }

  private render(): void {
    const body = this.panel.body;
    body.innerHTML = '';

    if (!this.state) {
      const p = document.createElement('div');
      p.className = 'hnmo-muted';
      p.textContent = this.loadTimedOut
        ? tx('Combining Leftovers is currently unavailable or turned off.', 'Tính năng Đổi đồ dư hiện không khả dụng hoặc đang tắt.')
        : tx('Loading recipes & exchange offers...', 'Đang tải công thức ghép & gói đổi...');
      body.appendChild(p);
      return;
    }

    if (!this.state.enabled) {
      const p = document.createElement('div');
      p.className = 'hnmo-muted';
      p.textContent = tx('Combining Leftovers is turned off by the server admin.', 'Tính năng Đổi đồ dư đang tắt.');
      body.appendChild(p);
      return;
    }

    const top = document.createElement('div');
    top.style.display = 'flex';
    top.style.justifyContent = 'space-between';
    top.style.alignItems = 'center';
    top.style.flexWrap = 'wrap';
    top.style.gap = '8px';

    const tabs = document.createElement('div');
    tabs.style.display = 'flex';
    tabs.style.gap = '6px';
    const mkTab = (key: 'combine' | 'exchange', label: string) => {
      const b = document.createElement('button');
      b.type = 'button';
      b.textContent = label;
      b.className = 'hnmo-panel-close';
      b.style.width = 'auto';
      b.style.padding = '0 10px';
      b.style.background = this.activeTab === key ? '#6e5225' : '#2d2316';
      b.onclick = () => { this.activeTab = key; this.render(); };
      return b;
    };
    tabs.append(
      mkTab('combine', tx('Box Upgrade', 'Nâng cấp Hộp')),
      mkTab('exchange', tx('Surplus Exchange', 'Đổi nguyên liệu dư')),
    );

    const meta = document.createElement('span');
    meta.className = 'hnmo-badge';
    meta.textContent = tx(`Box cap now: +${this.state.effectiveMaxBoxLevel}`, `Giới hạn Hộp hiện tại: +${this.state.effectiveMaxBoxLevel}`);
    const parts: string[] = [];
    if (typeof this.state.configuredMaxBoxLevel === 'number') parts.push(tx(`Admin cap +${this.state.configuredMaxBoxLevel}`, `Giới hạn Admin +${this.state.configuredMaxBoxLevel}`));
    if (typeof this.state.seasonMaxBoxLevel === 'number') {
      parts.push(this.state.seasonMaxBoxLevel > 0
        ? tx(`Season cap +${this.state.seasonMaxBoxLevel}`, `Giới hạn mùa +${this.state.seasonMaxBoxLevel}`)
        : tx('No season cap', 'Mùa không giới hạn'));
    }
    meta.title = parts.join(' · ');
    const refresh = document.createElement('button');
    refresh.type = 'button';
    refresh.id = 'hnmo-leftovers-refresh';
    refresh.className = 'hnmo-panel-close';
    refresh.style.width = 'auto';
    refresh.style.padding = '0 10px';
    refresh.textContent = tx('Update recipes', 'Cập nhật công thức');
    refresh.onclick = () => this.requestState();
    top.append(tabs, meta, refresh);
    body.appendChild(top);

    if (this.state.notice) {
      const note = document.createElement('div');
      note.className = 'hnmo-card';
      note.style.borderColor = this.state.notice.status === 'ok' ? '#4d7c3f' : '#945238';
      note.textContent = isVi() ? this.state.notice.messageVi : this.state.notice.messageEn;
      body.appendChild(note);
    }

    if (this.activeTab === 'combine') {
      for (const r of this.state.recipes) {
        const card = document.createElement('div');
        card.className = 'hnmo-card';
        const left = document.createElement('div');
        const title = document.createElement('div');
        title.innerHTML = `<strong>${escapeHtml(isVi() ? r.nameVi : r.nameEn)}</strong> <span class="hnmo-badge">${Number(r.successRatePercent)}%</span>`;
        const sub = document.createElement('div');
        sub.className = 'hnmo-muted';
        const ingText = r.inputs.map((i) => `${isVi() ? i.nameVi : i.nameEn} (${i.have}/${i.count})`).join(' · ');
        const zenHave = typeof this.state.zen === 'number' ? `${this.state.zen.toLocaleString()}/` : '';
        sub.textContent = `${ingText} · ${zenHave}${r.zenCost.toLocaleString()} Zen`;
        left.append(title, sub);
        const reason = r.playerBlockReason ?? (r.canCombine ? '' : r.blockedBySeasonStage ? 'seasonCap' : '');
        const reasonText = this.reasonText(r, reason);
        if (reasonText) {
          const b = document.createElement('div');
          b.className = 'hnmo-muted hnmo-lock-reason';
          b.dataset.reason = reason;
          b.style.color = '#e79e72';
          b.textContent = reasonText;
          left.appendChild(b);
        }

        const btn = document.createElement('button');
        btn.type = 'button';
        btn.className = 'hnmo-panel-close';
        btn.style.width = 'auto';
        btn.style.padding = '0 12px';
        btn.disabled = !r.canCombine || !r.enabled;
        btn.style.opacity = r.canCombine && r.enabled ? '1' : '0.45';
        btn.textContent = tx('Combine', 'Ghép');
        btn.onclick = () => this.send('HnmoLeftoversCommand', { Action: 1, Id: r.id });

        card.append(left, btn);
        body.appendChild(card);
      }
    } else {
      for (const o of this.state.offers.filter((x) => x.enabled)) {
        const card = document.createElement('div');
        card.className = 'hnmo-card';
        const left = document.createElement('div');
        const title = document.createElement('div');
        title.innerHTML = `<strong>${escapeHtml(isVi() ? o.nameVi : o.nameEn)}</strong>`;
        const sub = document.createElement('div');
        sub.className = 'hnmo-muted';
        sub.textContent = tx(`In bag: ${o.have}/${o.inputCount}`, `Trong túi: ${o.have}/${o.inputCount}`);
        left.append(title, sub);

        const btn = document.createElement('button');
        btn.type = 'button';
        btn.className = 'hnmo-panel-close';
        btn.style.width = 'auto';
        btn.style.padding = '0 12px';
        btn.disabled = !o.canExchange;
        btn.style.opacity = o.canExchange ? '1' : '0.45';
        btn.textContent = tx('Exchange', 'Đổi');
        btn.onclick = () => this.send('HnmoLeftoversCommand', { Action: 2, Id: o.id });

        card.append(left, btn);
        body.appendChild(card);
      }
    }
  }

  private reasonText(r: LeftoverRecipeState, reason: string): string {
    switch (reason) {
      case 'recipeDisabled':
        return tx('Recipe disabled by the server admin', 'Công thức đang bị quản trị tắt');
      case 'adminCap':
        return tx(`Admin cap: box +${r.requiredStageBoxLevel} is not allowed (cap +${this.state?.configuredMaxBoxLevel ?? '?'})`, `Giới hạn Admin: chưa cho phép Hộp +${r.requiredStageBoxLevel} (tối đa +${this.state?.configuredMaxBoxLevel ?? '?'})`);
      case 'seasonCap':
        return tx(`Locked until Season Box +${r.requiredStageBoxLevel} opens`, `Khóa tới mốc Hộp +${r.requiredStageBoxLevel} của mùa`);
      case 'zen':
        return tx('Not enough Zen', 'Không đủ Zen');
      case 'materials':
        return tx('Missing materials', 'Thiếu nguyên liệu');
      case 'other':
        return tx('Cannot combine right now', 'Hiện chưa thể ghép');
      default:
        return '';
    }
  }
}
