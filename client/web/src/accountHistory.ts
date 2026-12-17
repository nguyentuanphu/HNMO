import { getHostTimeZone } from './hostTimeZone.js';

export type HistoryCategory = 'market' | 'jewels' | 'topups' | 'giftcodes';

export interface MarketListingView {
  id: string;
  sellerName?: string;
  isMine?: boolean;
  currency?: string;
  price?: number;
  listedAt?: number | string;
  expiresAt?: number | string;
  item?: { nameEn?: string; nameVi?: string; level?: number };
}

export interface MarketDeliveryView {
  id?: string;
  reason?: string;
  nameEn?: string;
  nameVi?: string;
  level?: number;
}

export interface MarketHistoryEntry {
  timestampUtc?: string;
  createdAt?: string;
  action?: string;
  kind?: string;
  currency?: string;
  amount?: number;
  price?: number;
  itemNameEn?: string;
  itemNameVi?: string;
  itemSummary?: string;
  level?: number;
  status?: string;
  details?: string;
}

export interface MarketAccountPayload {
  v?: number;
  enabled?: boolean;
  error?: string;
  state?: {
    enabled?: boolean;
    listings?: readonly MarketListingView[];
    deliveries?: readonly MarketDeliveryView[];
    pendingZen?: number;
    history?: readonly MarketHistoryEntry[];
    auditLog?: readonly MarketHistoryEntry[];
  };
  history?: readonly MarketHistoryEntry[];
  coins?: { wCoinC: number; wCoinP: number; goblinPoints: number };
}

export interface JewelBankOperationView {
  id?: string;
  kind?: string;
  action?: string;
  jewelKey?: string;
  jewelNameEn?: string;
  jewelNameVi?: string;
  quantity?: number;
  count?: number;
  zenFee?: number;
  character?: string;
  createdAt?: string;
  timestampUtc?: string;
  completedAt?: string;
  pending?: boolean;
  status?: string;
}

export interface JewelBankAccountPayload {
  v?: number;
  enabled?: boolean;
  error?: string;
  state?: {
    enabled?: boolean;
    allowWebsite?: boolean;
    jewels?: readonly { key: string; nameEn?: string; nameVi?: string; balance?: number; boundBalance?: number; enabled?: boolean }[];
    pending?: readonly { id: string; key: string; quantity: number }[];
    history?: readonly JewelBankOperationView[];
    operations?: readonly JewelBankOperationView[];
  };
  history?: readonly JewelBankOperationView[];
  operations?: readonly JewelBankOperationView[];
}

export interface TopUpHistoryRecord {
  code?: string;
  id?: string;
  account?: string;
  amount?: number;
  coins?: number;
  bank?: string;
  status?: string;
  created?: string;
  createdAt?: string;
  source?: string;
}

export interface GiftCodeHistoryRecord {
  code?: string;
  character?: string;
  rewardText?: string;
  reward?: { coins?: number; coinType?: string; zen?: number; items?: readonly { name?: string; group?: number; number?: number; level?: number; count?: number }[] };
  redeemedAt?: string | number;
  createdAt?: string | number;
  status?: string;
}

export interface CoinMarketOrClearEntry {
  id: string;
  coinType: string;
  amount: number;
  createdAt: string;
  pending: boolean;
  balanceChange?: { action: string; otherCharacter: string | null } | null;
}

export interface TransactionHistoryOptions {
  language: () => 'en' | 'vi';
  loginName: () => string;
  season?: () => string;
  request: <T>(path: string, body?: Readonly<Record<string, unknown>>) => Promise<T>;
  /** Returns overview history entries for fallback coin market / clearMaster rows, plus any G8 enriched arrays. */
  overviewExtra: () => {
    coinHistory?: readonly CoinMarketOrClearEntry[];
    marketHistory?: readonly MarketHistoryEntry[];
    jewelBankHistory?: readonly JewelBankOperationView[];
    topUpHistory?: readonly TopUpHistoryRecord[];
    giftCodeHistory?: readonly GiftCodeHistoryRecord[];
  };
  /** Optional status fetch override for testing; defaults to window.fetch. */
  fetchFn?: typeof fetch;
}

const LOCAL_GIFTCODE_PREFIX = 'hnmo.giftcode.recent.';
const TOPUP_TICKETS_KEY = 'hnmo.topup.tickets';

function asList<T>(value: readonly T[] | null | undefined): readonly T[] {
  return Array.isArray(value) ? value : [];
}

export function readLocalGiftCodeRecords(account: string): GiftCodeHistoryRecord[] {
  const key = account.trim().toUpperCase();
  if (!key || typeof localStorage === 'undefined') return [];
  try {
    const raw = JSON.parse(localStorage.getItem(`${LOCAL_GIFTCODE_PREFIX}${key}`) ?? '[]') as unknown;
    return Array.isArray(raw) ? raw.filter((item): item is GiftCodeHistoryRecord => Boolean(item && typeof item === 'object')) : [];
  } catch {
    return [];
  }
}

export function rememberLocalGiftCodeRecord(account: string, entry: GiftCodeHistoryRecord): void {
  const key = account.trim().toUpperCase();
  if (!key || typeof localStorage === 'undefined') return;
  try {
    const existing = readLocalGiftCodeRecords(key);
    const next = [entry, ...existing].slice(0, 20);
    localStorage.setItem(`${LOCAL_GIFTCODE_PREFIX}${key}`, JSON.stringify(next));
  } catch {
    /* optional storage */
  }
}

function readTopUpTickets(): string[] {
  if (typeof localStorage === 'undefined') return [];
  try {
    const raw = JSON.parse(localStorage.getItem(TOPUP_TICKETS_KEY) ?? '[]') as unknown;
    return Array.isArray(raw) ? raw.filter((x): x is string => typeof x === 'string' && /^[A-Za-z0-9]{16,100}$/.test(x)).slice(-10) : [];
  } catch {
    return [];
  }
}

/**
 * Unified player transaction history widget (ItemMarket Zen/Coin, Jewel Bank AssetOperation,
 * VietQR BankTopUps, and Gift Code claims). Uses existing /portal/* and /topup/status endpoints
 * safely without firing unmapped routes, while surfacing enriched G8 arrays automatically.
 */
export class AccountTransactionHistory {
  readonly root = document.createElement('div');
  private category: HistoryCategory = 'market';
  private busy = false;
  private statusText = '';
  private generation = 0;

  private market: MarketAccountPayload | null = null;
  private marketError = false;
  private jewels: JewelBankAccountPayload | null = null;
  private jewelsError = false;
  private topUps: TopUpHistoryRecord[] = [];
  private topUpsLoaded = false;
  private giftCodes: GiftCodeHistoryRecord[] = [];
  private giftCodesLoaded = false;

  constructor(private readonly options: TransactionHistoryOptions) {
    this.root.id = 'accountTransactionHistory';
  }

  private get vi(): boolean {
    return this.options.language() === 'vi';
  }

  private t(en: string, vi: string): string {
    return this.vi ? vi : en;
  }

  private fmtNumber(n: number | undefined): string {
    return Number(n ?? 0).toLocaleString(this.vi ? 'vi-VN' : 'en-AU');
  }

  private fmtTime(value: string | number | undefined): string {
    if (value === undefined || value === null || value === '') return '—';
    const d = typeof value === 'number' ? new Date(value) : new Date(value);
    if (!Number.isFinite(d.getTime())) return String(value);
    return new Intl.DateTimeFormat(this.vi ? 'vi-VN' : 'en-AU', {
      timeZone: getHostTimeZone(),
      dateStyle: 'medium',
      timeStyle: 'short',
      hourCycle: 'h23',
    }).format(d);
  }

  private endpoint(path: string): string {
    const season = this.options.season?.() ?? 's6';
    if (!season || season === 's6') return path;
    const sep = path.includes('?') ? '&' : '?';
    return `${path}${sep}season=${encodeURIComponent(season)}`;
  }

  async open(category?: HistoryCategory): Promise<void> {
    if (category) this.category = category;
    await this.loadActive();
  }

  reset(): void {
    this.generation++;
    this.busy = false;
    this.statusText = '';
    this.market = null;
    this.marketError = false;
    this.jewels = null;
    this.jewelsError = false;
    this.topUps = [];
    this.topUpsLoaded = false;
    this.giftCodes = [];
    this.giftCodesLoaded = false;
    this.root.replaceChildren();
  }

  refreshLanguage(): void {
    if (this.options.loginName()) this.render();
  }

  private async loadActive(): Promise<void> {
    const token = ++this.generation;
    this.busy = true;
    this.statusText = '';
    this.render();
    try {
      if (this.category === 'market') {
        try {
          this.market = await this.options.request<MarketAccountPayload>(this.endpoint('/portal/market/account'), {});
          this.marketError = false;
        } catch {
          this.marketError = true;
        }
      } else if (this.category === 'jewels') {
        try {
          this.jewels = await this.options.request<JewelBankAccountPayload>(this.endpoint('/portal/jewel-bank/account'), {});
          this.jewelsError = false;
        } catch {
          this.jewelsError = true;
        }
      } else if (this.category === 'topups') {
        const ticketList = readTopUpTickets();
        const serverRows = asList(this.options.overviewExtra().topUpHistory);
        let deviceRows: TopUpHistoryRecord[] = [];
        if (ticketList.length > 0 && typeof (this.options.fetchFn ?? fetch) === 'function') {
          try {
            const doFetch = this.options.fetchFn ?? fetch;
            const res = await doFetch(`/topup/status?t=${encodeURIComponent(ticketList.join(','))}`, { cache: 'no-store' });
            if (res.ok) {
              const payload = await res.json() as { topUps?: unknown };
              if (Array.isArray(payload.topUps)) {
                const login = this.options.loginName().trim().toLowerCase();
                deviceRows = payload.topUps.filter((row): row is TopUpHistoryRecord => {
                  if (!row || typeof row !== 'object') return false;
                  const acct = String((row as TopUpHistoryRecord).account ?? '').trim().toLowerCase();
                  return !login || !acct || acct === login;
                });
              }
            }
          } catch {
            /* keep server rows when local status probe is offline */
          }
        }
        const byCode = new Map<string, TopUpHistoryRecord>();
        for (const r of [...serverRows, ...deviceRows]) {
          const id = r.code || r.id || `${r.amount ?? 0}-${r.created ?? r.createdAt ?? ''}`;
          if (!byCode.has(id)) byCode.set(id, r);
        }
        this.topUps = [...byCode.values()];
        this.topUpsLoaded = true;
      } else if (this.category === 'giftcodes') {
        const extra = asList(this.options.overviewExtra().giftCodeHistory);
        let apiRows: GiftCodeHistoryRecord[] = [];
        try {
          const res = await this.options.request<{ history?: GiftCodeHistoryRecord[]; recent?: GiftCodeHistoryRecord[]; claims?: GiftCodeHistoryRecord[] }>(this.endpoint('/portal/gift-codes/characters'), {});
          apiRows = [...asList(res.history), ...asList(res.recent), ...asList(res.claims)];
        } catch {
          /* Gift codes may be disabled or game offline */
        }
        const localRows = readLocalGiftCodeRecords(this.options.loginName());
        const byClaim = new Map<string, GiftCodeHistoryRecord>();
        for (const g of [...extra, ...apiRows, ...localRows]) {
          const rawTs = g.redeemedAt ?? g.createdAt ?? '';
          const normTs = typeof rawTs === 'number'
            ? Math.floor(rawTs / 60_000)
            : (() => {
                const ms = Date.parse(String(rawTs));
                return Number.isFinite(ms) ? Math.floor(ms / 60_000) : String(rawTs);
              })();
          const claimKey = `${String(g.code ?? '').trim().toUpperCase()}|${String(g.character ?? '').trim().toLowerCase()}|${normTs}`;
          if (!byClaim.has(claimKey)) byClaim.set(claimKey, g);
        }
        this.giftCodes = [...byClaim.values()];
        this.giftCodesLoaded = true;
      }
    } finally {
      if (token === this.generation) {
        this.busy = false;
        this.render();
      }
    }
  }

  private async cancelListing(listingId: string): Promise<void> {
    if (this.busy) return;
    this.busy = true;
    this.render();
    try {
      await this.options.request(this.endpoint('/portal/market/cancel'), { listingId });
      this.statusText = this.t('Market listing cancelled; item queued to in-game delivery.', 'Đã hủy treo đồ; vật phẩm chờ nhận khi vào game.');
    } catch {
      this.statusText = this.t('Could not cancel listing right now.', 'Hiện chưa thể hủy tin rao này.');
    } finally {
      this.busy = false;
    }
    await this.loadActive();
  }

  private node<K extends keyof HTMLElementTagNameMap>(tag: K, text = '', className = ''): HTMLElementTagNameMap[K] {
    const el = document.createElement(tag);
    if (text) el.textContent = text;
    if (className) el.className = className;
    return el;
  }

  private renderTable(headers: readonly string[], rows: readonly (readonly string[])[]): HTMLElement {
    const wrap = this.node('div', '', 'account-scroll');
    const table = this.node('table');
    const thead = this.node('thead');
    const headRow = this.node('tr');
    for (const h of headers) {
      const th = this.node('th', h);
      th.scope = 'col';
      headRow.append(th);
    }
    thead.append(headRow);
    const tbody = this.node('tbody');
    for (const row of rows) {
      const tr = this.node('tr');
      for (const cell of row) tr.append(this.node('td', cell));
      tbody.append(tr);
    }
    table.append(thead, tbody);
    wrap.append(table);
    return wrap;
  }

  private render(): void {
    this.root.replaceChildren();
    const tabs = this.node('div', '', 'account-history-tabs');
    tabs.id = 'accountHistoryTabs';
    tabs.setAttribute('role', 'tablist');
    tabs.setAttribute('aria-label', this.t('Transaction history categories', 'Danh mục lịch sử giao dịch'));

    const defs: readonly { id: HistoryCategory; en: string; vi: string }[] = [
      { id: 'market', en: 'Item Market (Zen & Coins)', vi: 'Chợ Vật Phẩm (Zen & Coin)' },
      { id: 'jewels', en: 'Jewel Bank', vi: 'Ngân Hàng Ngọc' },
      { id: 'topups', en: 'VietQR Top-Ups', vi: 'Nạp VietQR' },
      { id: 'giftcodes', en: 'Gift Codes', vi: 'Gift Code' },
    ];

    for (const def of defs) {
      const btn = this.node('button', this.t(def.en, def.vi));
      btn.type = 'button';
      btn.dataset.historyTab = def.id;
      btn.setAttribute('role', 'tab');
      btn.setAttribute('aria-selected', String(this.category === def.id));
      btn.setAttribute('aria-pressed', String(this.category === def.id));
      btn.addEventListener('click', () => {
        if (this.category !== def.id) {
          this.category = def.id;
          void this.loadActive();
        }
      });
      tabs.append(btn);
    }

    const refreshBtn = this.node('button', this.t('Refresh', 'Làm mới'), 'secondary');
    refreshBtn.type = 'button';
    refreshBtn.disabled = this.busy;
    refreshBtn.addEventListener('click', () => { void this.loadActive(); });
    tabs.append(refreshBtn);

    this.root.append(tabs);

    if (this.statusText) {
      const notice = this.node('p', this.statusText, 'account-history-status');
      notice.setAttribute('role', 'status');
      this.root.append(notice);
    }

    const panel = this.node('div', '', 'account-subpanel');
    panel.dataset.historyPanel = this.category;

    if (this.busy) {
      panel.append(this.node('p', this.t('Loading history…', 'Đang tải lịch sử…')));
      this.root.append(panel);
      return;
    }

    if (this.category === 'market') this.renderMarket(panel);
    else if (this.category === 'jewels') this.renderJewels(panel);
    else if (this.category === 'topups') this.renderTopUps(panel);
    else this.renderGiftCodes(panel);

    this.root.append(panel);
  }

  private renderMarket(panel: HTMLElement): void {
    const extra = this.options.overviewExtra();
    const overviewMarket = asList(extra.marketHistory);
    const overviewCoins = asList(extra.coinHistory);
    const state = this.market?.state;
    if (this.marketError && overviewMarket.length === 0) {
      panel.append(this.node('p', this.t('Market history is currently unavailable.', 'Lịch sử chợ hiện chưa thể truy cập.')));
    } else if (state?.enabled === false || this.market?.enabled === false) {
      panel.append(this.node('p', this.t('Item Market website view is turned off on this realm.', 'Mục Chợ vật phẩm trên web đang tắt ở máy chủ này.')));
    }

    const pendingZen = state?.pendingZen ?? 0;
    const deliveries = asList(state?.deliveries);
    if (pendingZen > 0 || deliveries.length > 0) {
      const summary = this.node('p', `${this.t('Pending Zen', 'Zen chờ nhận')}: ${this.fmtNumber(pendingZen)} · ${this.t('Pending deliveries', 'Vật phẩm chờ nhận')}: ${deliveries.length}`);
      panel.append(summary);
    }

    const mine = asList(state?.listings).filter((l) => l.isMine);
    panel.append(this.node('h3', this.t('My active market listings', 'Đồ tôi đang treo bán')));
    if (!mine.length) {
      panel.append(this.node('p', this.t('No active listings.', 'Hiện không có món nào đang treo bán.')));
    } else {
      for (const l of mine) {
        const row = this.node('div', '', 'account-history-row');
        const name = (this.vi ? l.item?.nameVi || l.item?.nameEn : l.item?.nameEn) || l.id;
        const lvl = (l.item?.level ?? 0) > 0 ? ` +${l.item?.level}` : '';
        row.append(this.node('span', `${name}${lvl} — ${this.fmtNumber(l.price)} ${l.currency ?? 'Zen'} · ${this.fmtTime(l.expiresAt)}`));
        const cancelBtn = this.node('button', this.t('Cancel', 'Hủy'), 'secondary');
        cancelBtn.type = 'button';
        cancelBtn.addEventListener('click', () => { void this.cancelListing(l.id); });
        row.append(cancelBtn);
        panel.append(row);
      }
    }

    panel.append(this.node('h3', this.t('Item Market history (Zen & Coins)', 'Lịch sử Chợ Vật Phẩm (Zen & Coin)')));
    const serverEntries = [
      ...overviewMarket,
      ...asList(this.market?.history),
      ...asList(state?.history),
      ...asList(state?.auditLog),
    ];
    const coinRows = overviewCoins
      .filter((c) => c.balanceChange?.action && ['MarketPurchase', 'MarketSale', 'MarketAccess'].includes(c.balanceChange.action))
      .map((c) => [
        this.fmtTime(c.createdAt),
        c.balanceChange!.action === 'MarketPurchase' ? this.t('Coin purchase', 'Mua bằng Coin')
          : c.balanceChange!.action === 'MarketSale' ? this.t('Coin sale', 'Bán nhận Coin')
            : this.t('Market access fee', 'Phí mở quyền chợ'),
        '—',
        `${c.amount > 0 ? '+' : ''}${this.fmtNumber(c.amount)} ${c.coinType}`,
        c.pending ? this.t('Pending', 'Đang chờ') : this.t('Recorded', 'Đã ghi nhận'),
      ]);

    const rows = [
      ...serverEntries.map((e) => {
        const item = (this.vi ? e.itemNameVi || e.itemNameEn : e.itemNameEn) || e.itemSummary || e.details || '—';
        const lvl = (e.level ?? 0) > 0 ? ` +${e.level}` : '';
        const amt = e.amount ?? e.price;
        return [
          this.fmtTime(e.timestampUtc ?? e.createdAt),
          e.action ?? e.kind ?? '—',
          `${item}${lvl}`,
          amt !== undefined ? `${this.fmtNumber(amt)} ${e.currency ?? 'Zen'}` : '—',
          e.status ?? this.t('Recorded', 'Đã ghi nhận'),
        ];
      }),
      ...coinRows,
    ];

    if (!rows.length) {
      panel.append(this.node('p', this.t('No market history recorded yet.', 'Chưa có lịch sử giao dịch chợ nào.')));
    } else {
      panel.append(this.renderTable([
        this.t('Date (Sydney)', 'Thời gian (Sydney)'),
        this.t('Action', 'Hoạt động'),
        this.t('Item', 'Vật phẩm'),
        this.t('Amount', 'Số lượng'),
        this.t('Status', 'Trạng thái'),
      ], rows));
    }
  }

  private renderJewels(panel: HTMLElement): void {
    const extra = this.options.overviewExtra();
    const overviewJewels = asList(extra.jewelBankHistory);
    const overviewCoins = asList(extra.coinHistory);
    const state = this.jewels?.state;
    if (this.jewelsError && overviewJewels.length === 0) {
      panel.append(this.node('p', this.t('Jewel Bank is currently unavailable.', 'Ngân hàng Ngọc hiện chưa thể truy cập.')));
    } else if (state?.enabled === false || this.jewels?.enabled === false) {
      panel.append(this.node('p', this.t('Jewel Bank website view is turned off on this realm.', 'Ngân hàng Ngọc trên web đang tắt ở máy chủ này.')));
    }

    const jewelBalances = asList(state?.jewels);
    if (jewelBalances.length > 0) {
      panel.append(this.node('h3', this.t('Jewel balances & pending withdrawals', 'Số dư ngọc & lượt rút chờ nhận')));
      const rows = jewelBalances
        .filter((j) => (j.balance ?? 0) > 0 || (j.boundBalance ?? 0) > 0)
        .map((j) => [
          (this.vi ? j.nameVi || j.nameEn : j.nameEn) || j.key,
          this.fmtNumber(j.balance),
          this.fmtNumber(j.boundBalance),
        ]);
      if (rows.length > 0) {
        panel.append(this.renderTable([
          this.t('Jewel', 'Loại ngọc'),
          this.t('Tradeable', 'Ngọc thường'),
          this.t('Bound', 'Ngọc khóa'),
        ], rows));
      } else {
        panel.append(this.node('p', this.t('No jewels stored in the bank yet.', 'Chưa có ngọc nào trong Ngân hàng Ngọc.')));
      }
    }

    const pendingWithdrawals = asList(state?.pending);
    if (pendingWithdrawals.length > 0) {
      panel.append(this.node('p', `${this.t('Waiting in-game claim', 'Đang chờ nhận trong game')}: ${pendingWithdrawals.map((p) => `${p.key} ×${p.quantity}`).join(', ')}`));
    }

    panel.append(this.node('h3', this.t('Jewel Bank operations & Master reset history', 'Lịch sử giao dịch Ngọc & Tẩy điểm Master')));
    const ops = [
      ...overviewJewels,
      ...asList(this.jewels?.history),
      ...asList(this.jewels?.operations),
      ...asList(state?.history),
      ...asList(state?.operations),
    ];
    const clearMasterCoinRows = overviewCoins
      .filter((c) => c.balanceChange?.action === 'ClearMaster')
      .map((c) => [
        this.fmtTime(c.createdAt),
        this.t('Clear master skill points', 'Tẩy điểm Master'),
        '—',
        `${this.fmtNumber(Math.abs(c.amount))} ${c.coinType}`,
        c.pending ? this.t('Pending', 'Đang chờ') : this.t('Recorded', 'Đã ghi nhận'),
      ]);

    const rows = [
      ...ops.map((op) => {
        const labelMap: Readonly<Record<string, [string, string]>> = {
          'jewel-deposit': ['Deposit jewels', 'Gửi ngọc vào ngân hàng'],
          'jewel-withdraw': ['Withdraw jewels', 'Rút ngọc về túi'],
          'jewel-web-withdraw': ['Website withdrawal', 'Rút ngọc từ website'],
          'jewel-delivery': ['Delivered to bag', 'Đã giao vào túi'],
          'clear-master': ['Clear master skill points', 'Tẩy điểm Master'],
        };
        const rawAction = op.action ?? op.kind ?? 'jewel';
        const pair = labelMap[rawAction];
        const label = pair ? this.t(pair[0], pair[1]) : rawAction;
        const jewelName = (this.vi ? op.jewelNameVi || op.jewelNameEn : op.jewelNameEn) || op.jewelKey || op.character || '—';
        const qty = op.quantity ?? op.count ?? 0;
        const status = op.status ?? (op.pending ? this.t('Pending', 'Đang chờ') : this.t('Recorded', 'Đã ghi nhận'));
        return [
          this.fmtTime(op.createdAt ?? op.timestampUtc ?? op.completedAt),
          label,
          qty > 0 ? `${jewelName} ×${this.fmtNumber(qty)}` : jewelName,
          op.zenFee && op.zenFee > 0 ? `${this.fmtNumber(op.zenFee)} Zen` : '—',
          status,
        ];
      }),
      ...clearMasterCoinRows,
    ];

    if (!rows.length) {
      panel.append(this.node('p', this.t('No Jewel Bank operations recorded yet.', 'Chưa có lịch sử giao dịch Ngân hàng Ngọc.')));
    } else {
      panel.append(this.renderTable([
        this.t('Date (Sydney)', 'Thời gian (Sydney)'),
        this.t('Action', 'Hoạt động'),
        this.t('Jewel / Character', 'Ngọc / Nhân vật'),
        this.t('Fee', 'Phí'),
        this.t('Status', 'Trạng thái'),
      ], rows));
    }
  }

  private renderTopUps(panel: HTMLElement): void {
    const linkWrap = this.node('p');
    const a = this.node('a', this.t('Open VietQR Top-Up Page →', 'Mở trang Nạp VietQR →'));
    a.href = '/topup.html';
    linkWrap.append(a);
    panel.append(linkWrap);

    if (!this.topUpsLoaded || !this.topUps.length) {
      panel.append(this.node('p', this.t('No VietQR bank transfers recorded on this account or browser yet.', 'Chưa có lệnh nạp VietQR nào trên tài khoản hoặc trình duyệt này.')));
      return;
    }

    const statusLabel = (s: string | undefined): string => {
      switch ((s ?? '').toLowerCase()) {
        case 'credited': return this.t('Credited', 'Đã cộng coin');
        case 'rejected': return this.t('Rejected', 'Không thấy giao dịch');
        case 'expired': return this.t('Expired', 'Hết hạn');
        default: return this.t('Pending', 'Đang chờ xác nhận');
      }
    };

    const rows = this.topUps.map((t) => [
      this.fmtTime(t.created ?? t.createdAt),
      t.code ?? t.id ?? '—',
      t.bank ?? '—',
      `${this.fmtNumber(t.amount)} đ`,
      t.coins !== undefined ? this.fmtNumber(t.coins) : '—',
      statusLabel(t.status),
    ]);

    panel.append(this.renderTable([
      this.t('Date (Sydney)', 'Thời gian (Sydney)'),
      this.t('Code', 'Mã chuyển khoản'),
      this.t('Bank', 'Ngân hàng'),
      this.t('Amount', 'Số tiền'),
      this.t('Coins', 'Coin'),
      this.t('Status', 'Trạng thái'),
    ], rows));
  }

  private renderGiftCodes(panel: HTMLElement): void {
    if (!this.giftCodesLoaded || !this.giftCodes.length) {
      panel.append(this.node('p', this.t('No Gift Code redemptions recorded yet. Redeem codes under Rewards or /code in game.', 'Chưa có lịch sử nhập Gift Code nào. Hãy nhập mã ở mục Phần thưởng hoặc gõ /code trong game.')));
      return;
    }

    const formatReward = (g: GiftCodeHistoryRecord): string => {
      if (g.rewardText) return g.rewardText;
      if (!g.reward) return '—';
      const parts: string[] = [];
      if ((g.reward.coins ?? 0) > 0) parts.push(`${this.fmtNumber(g.reward.coins)} ${g.reward.coinType ?? 'Coins'}`);
      if ((g.reward.zen ?? 0) > 0) parts.push(`${this.fmtNumber(g.reward.zen)} Zen`);
      for (const it of g.reward.items ?? []) parts.push(`${it.name ?? `${it.group ?? 0}/${it.number ?? 0}`}${(it.level ?? 0) > 0 ? ` +${it.level}` : ''} ×${it.count ?? 1}`);
      return parts.join(' + ') || '—';
    };

    const rows = this.giftCodes.map((g) => [
      this.fmtTime(g.redeemedAt ?? g.createdAt),
      g.code ?? '—',
      g.character ?? '—',
      formatReward(g),
      g.status ?? this.t('Claimed', 'Đã nhận'),
    ]);

    panel.append(this.renderTable([
      this.t('Date (Sydney)', 'Thời gian (Sydney)'),
      this.t('Gift code', 'Mã quà tặng'),
      this.t('Character', 'Nhân vật'),
      this.t('Reward', 'Phần thưởng'),
      this.t('Status', 'Trạng thái'),
    ], rows));
  }
}
