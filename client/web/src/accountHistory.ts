import { coinName } from './coinNames.js';
import { getHostTimeZone } from './hostTimeZone.js';
import { coinRewardsShown } from './ui/coinRewards.js';

export type HistoryCategory = 'market' | 'jewels' | 'ledger';

export interface MarketItemView {
  nameEn?: string;
  nameVi?: string;
  level?: number;
  NameEn?: string;
  NameVi?: string;
  Level?: number;
}

export interface MarketListingView {
  id: string;
  sellerName?: string;
  isMine?: boolean;
  currency?: string;
  price?: number;
  listedAt?: number | string;
  expiresAt?: number | string;
  item?: MarketItemView;
}

export interface MarketDeliveryView {
  id?: string;
  reason?: string;
  nameEn?: string;
  nameVi?: string;
  level?: number;
  Id?: string;
  Reason?: string;
  NameEn?: string;
  NameVi?: string;
  Level?: number;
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
  };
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
  };
}

export interface AccountLedgerEntry {
  id: string;
  coinType: string;
  amount: number;
  reason?: string | null;
  createdAt: string;
  pending: boolean;
  purchase?: { nameEn?: string; nameVi?: string; giftRecipient?: string | null } | null;
  balanceChange?: { action: string; otherCharacter: string | null } | null;
  vipPurchase?: { nameEn?: string; nameVi?: string; days: number } | null;
  vipDaily?: { nameEn?: string; nameVi?: string } | null;
  vipRemoved?: boolean;
  giftBox?: { titleEn?: string; titleVi?: string } | null;
}

export interface AccountBankRequestEntry {
  id: string;
  code: string;
  amountVnd: number;
  coins: number;
  status: string;
  createdUtc: string;
  expiresUtc: string;
  doneUtc: string | null;
}

export interface TransactionHistoryOptions {
  language: () => 'en' | 'vi';
  loginName: () => string;
  request: <T>(path: string, body?: Readonly<Record<string, unknown>>) => Promise<T>;
  /** Returns the authenticated overview snapshot's Coin ledger entries (`/api/website/account/overview`). */
  accountHistory: () => readonly AccountLedgerEntry[];
  /** Optional authenticated bank transfer request rows from overview snapshot. */
  accountBankRequests?: () => readonly AccountBankRequestEntry[];
  /** Optional check controlling whether the Coins/VIP/Purchases ledger tab is shown (defaults to Cash Shop active). */
  showCoinLedger?: () => boolean;
}

function asList<T>(value: readonly T[] | null | undefined): readonly T[] {
  return Array.isArray(value) ? value : [];
}

/**
 * Server-backed Item Market and Jewel Bank activity widget using `/portal/market/account`,
 * `/portal/jewel-bank/account`, and overview Coin ledger entries.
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

  constructor(private readonly options: TransactionHistoryOptions) {
    this.root.id = 'accountTransactionHistory';
  }

  private get vi(): boolean {
    return this.options.language() === 'vi';
  }

  private t(en: string, vi: string): string {
    return this.vi ? vi : en;
  }

  private dateHeader(): string {
    const tz = getHostTimeZone();
    return this.t(`Date (${tz})`, `Thời gian (${tz})`);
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

  private isCoinLedgerVisible(): boolean {
    return this.options.showCoinLedger ? this.options.showCoinLedger() : coinRewardsShown();
  }

  async open(category?: HistoryCategory): Promise<void> {
    const requested = category ?? this.category;
    this.category = requested === 'ledger' && !this.isCoinLedgerVisible() ? 'market' : requested;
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
          this.market = await this.options.request<MarketAccountPayload>('/portal/market/account', {});
          this.marketError = false;
        } catch {
          this.marketError = true;
        }
      } else if (this.category === 'jewels') {
        try {
          this.jewels = await this.options.request<JewelBankAccountPayload>('/portal/jewel-bank/account', {});
          this.jewelsError = false;
        } catch {
          this.jewelsError = true;
        }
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
      await this.options.request('/portal/market/cancel', { listingId });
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
    const extraRows: HTMLTableRowElement[] = [];
    rows.forEach((row, rowIndex) => {
      const tr = this.node('tr');
      row.forEach((cell, colIndex) => {
        const td = this.node('td', cell);
        if (headers[colIndex]) td.dataset.label = headers[colIndex];
        tr.append(td);
      });
      if (rowIndex >= 5) {
        tr.hidden = true;
        extraRows.push(tr);
      }
      tbody.append(tr);
    });
    table.append(thead, tbody);
    wrap.append(table);
    if (extraRows.length > 0) {
      let expanded = false;
      const label = () => expanded ? this.t('Show less', 'Thu gọn') : this.t('See more', 'Xem thêm');
      const btn = this.node('button', label(), 'table-more');
      btn.type = 'button';
      btn.title = label();
      btn.addEventListener('click', () => {
        expanded = !expanded;
        for (const r of extraRows) r.hidden = !expanded;
        const next = label();
        btn.textContent = next;
        btn.title = next;
      });
      wrap.append(btn);
    }
    return wrap;
  }

  private render(): void {
    this.root.replaceChildren();
    const tabs = this.node('div', '', 'account-history-tabs');
    tabs.id = 'accountHistoryTabs';
    tabs.setAttribute('role', 'tablist');
    tabs.setAttribute('aria-label', this.t('Transaction history categories', 'Danh mục lịch sử giao dịch'));

    const showLedger = this.isCoinLedgerVisible();
    if (!showLedger && this.category === 'ledger') {
      this.category = 'market';
    }

    const defs: { id: HistoryCategory; en: string; vi: string }[] = [
      { id: 'market', en: 'Item Market (Listings & Coins)', vi: 'Chợ Vật Phẩm (Đang treo & Coin)' },
      { id: 'jewels', en: 'Jewel Bank', vi: 'Ngân Hàng Ngọc' },
    ];
    if (showLedger) {
      defs.push({ id: 'ledger', en: 'Coins, VIP & Purchases', vi: 'Coin, VIP & Mua sắm' });
    }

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
    else if (showLedger) this.renderLedger(panel);
    else this.renderMarket(panel);

    this.root.append(panel);
  }

  private renderMarket(panel: HTMLElement): void {
    const ledger = asList(this.options.accountHistory());
    const state = this.market?.state;
    if (this.marketError) {
      panel.append(this.node('p', this.t('Item Market state is currently unavailable.', 'Trạng thái chợ hiện chưa thể truy cập.')));
    } else if (state?.enabled === false || this.market?.enabled === false) {
      panel.append(this.node('p', this.t('Item Market website view is turned off on this server.', 'Mục Chợ vật phẩm trên web đang tắt ở server này.')));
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
        const item = l.item;
        const nameEn = item?.NameEn ?? item?.nameEn;
        const nameVi = item?.NameVi ?? item?.nameVi;
        const level = item?.Level ?? item?.level ?? 0;
        const name = (this.vi ? nameVi || nameEn : nameEn || nameVi) || l.id;
        const lvl = level > 0 ? ` +${level}` : '';
        row.append(this.node('span', `${name}${lvl} — ${this.fmtNumber(l.price)} ${coinName(l.currency ?? 'Zen')} · ${this.fmtTime(l.expiresAt)}`));
        const cancelBtn = this.node('button', this.t('Cancel', 'Hủy'), 'secondary');
        cancelBtn.type = 'button';
        cancelBtn.addEventListener('click', () => { void this.cancelListing(l.id); });
        row.append(cancelBtn);
        panel.append(row);
      }
    }

    const coinRows = ledger
      .filter((c) => c.balanceChange?.action && ['MarketPurchase', 'MarketSale', 'MarketAccess'].includes(c.balanceChange.action))
      .map((c) => [
        this.fmtTime(c.createdAt),
        c.balanceChange!.action === 'MarketPurchase' ? this.t('Coin purchase', 'Mua bằng Coin')
          : c.balanceChange!.action === 'MarketSale' ? this.t('Coin sale', 'Bán nhận Coin')
            : this.t('Market access fee', 'Phí mở quyền chợ'),
        `${c.amount > 0 ? '+' : ''}${this.fmtNumber(c.amount)} ${coinName(c.coinType)}`,
        c.pending ? this.t('Pending', 'Đang chờ') : this.t('Recorded', 'Đã ghi nhận'),
      ]);

    panel.append(this.node('h3', this.t('Coin market ledger', 'Giao dịch Chợ bằng Coin')));
    if (!coinRows.length) {
      panel.append(this.node('p', this.t('No Coin market transactions recorded on this page yet.', 'Chưa có giao dịch Chợ bằng Coin nào trên trang này.')));
    } else {
      panel.append(this.renderTable([
        this.dateHeader(),
        this.t('Action', 'Hoạt động'),
        this.t('Amount', 'Số lượng'),
        this.t('Status', 'Trạng thái'),
      ], coinRows));
    }
  }

  private renderJewels(panel: HTMLElement): void {
    const ledger = asList(this.options.accountHistory());
    const state = this.jewels?.state;
    if (this.jewelsError) {
      panel.append(this.node('p', this.t('Jewel Bank is currently unavailable.', 'Ngân hàng Ngọc hiện chưa thể truy cập.')));
    } else if (state?.enabled === false || this.jewels?.enabled === false) {
      panel.append(this.node('p', this.t('Jewel Bank website view is turned off on this server.', 'Ngân hàng Ngọc trên web đang tắt ở server này.')));
    }

    const jewelBalances = asList(state?.jewels);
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

    const pendingWithdrawals = asList(state?.pending);
    if (pendingWithdrawals.length > 0) {
      panel.append(this.node('p', `${this.t('Waiting in-game claim', 'Đang chờ nhận trong game')}: ${pendingWithdrawals.map((p) => `${p.key} ×${p.quantity}`).join(', ')}`));
    }

    const clearMasterCoinRows = ledger
      .filter((c) => c.balanceChange?.action === 'ClearMaster')
      .map((c) => [
        this.fmtTime(c.createdAt),
        this.t('Clear master skill points', 'Tẩy điểm Master'),
        `${this.fmtNumber(Math.abs(c.amount))} ${coinName(c.coinType)}`,
        c.pending ? this.t('Pending', 'Đang chờ') : this.t('Recorded', 'Đã ghi nhận'),
      ]);

    panel.append(this.node('h3', this.t('Master reset Coin history', 'Lịch sử tẩy điểm Master bằng Coin')));
    if (!clearMasterCoinRows.length) {
      panel.append(this.node('p', this.t('No Coin-paid master resets recorded on this page yet.', 'Chưa có lượt tẩy điểm Master bằng Coin nào trên trang này.')));
    } else {
      panel.append(this.renderTable([
        this.dateHeader(),
        this.t('Action', 'Hoạt động'),
        this.t('Amount', 'Số lượng'),
        this.t('Status', 'Trạng thái'),
      ], clearMasterCoinRows));
    }
  }

  private describeLedgerEntry(entry: AccountLedgerEntry): string {
    if (entry.vipPurchase) {
      const name = (this.vi ? entry.vipPurchase.nameVi || entry.vipPurchase.nameEn : entry.vipPurchase.nameEn || entry.vipPurchase.nameVi) || 'VIP';
      return this.t(`VIP purchase: ${name} (${entry.vipPurchase.days}d)`, `Mua VIP: ${name} (${entry.vipPurchase.days} ngày)`);
    }
    if (entry.vipDaily) {
      const name = (this.vi ? entry.vipDaily.nameVi || entry.vipDaily.nameEn : entry.vipDaily.nameEn || entry.vipDaily.nameVi) || 'VIP';
      return this.t(`VIP daily claim: ${name}`, `Nhận quà VIP hằng ngày: ${name}`);
    }
    if (entry.vipRemoved) {
      return this.t('VIP membership ended', 'Kết thúc gói VIP');
    }
    if (entry.purchase) {
      const item = (this.vi ? entry.purchase.nameVi || entry.purchase.nameEn : entry.purchase.nameEn || entry.purchase.nameVi) || this.t('Shop item', 'Vật phẩm cửa hàng');
      return entry.purchase.giftRecipient
        ? this.t(`Shop gift to ${entry.purchase.giftRecipient}: ${item}`, `Tặng ${entry.purchase.giftRecipient}: ${item}`)
        : this.t(`Shop purchase: ${item}`, `Mua cửa hàng: ${item}`);
    }
    if (entry.giftBox) {
      const title = (this.vi ? entry.giftBox.titleVi || entry.giftBox.titleEn : entry.giftBox.titleEn || entry.giftBox.titleVi) || this.t('Mailbox reward', 'Quà hộp thư');
      return this.t(`Reward claim: ${title}`, `Nhận hộp quà: ${title}`);
    }
    if (entry.balanceChange?.action) {
      const action = entry.balanceChange.action;
      const other = entry.balanceChange.otherCharacter;
      const map: Readonly<Record<string, readonly [string, string]>> = {
        MarketPurchase: ['Market purchase', 'Mua từ Chợ'],
        MarketSale: ['Market sale', 'Bán trên Chợ'],
        PackageBonus: ['Bonus of a cash shop package', 'Điểm tặng kèm gói Cash Shop'],
        MarketAccess: ['Market access fee', 'Phí mở quyền Chợ'],
        ClearMaster: ['Clear master skill points', 'Tẩy điểm Master'],
        Trade: ['Player Coin trade', 'Giao dịch Coin người chơi'],
        Escrow: ['Escrow contract', 'Hợp đồng ký gửi'],
      };
      const pair = map[action];
      const base = pair ? this.t(pair[0], pair[1]) : action;
      return other ? `${base} (${other})` : base;
    }
    return entry.reason?.trim() || this.t('Coin balance activity', 'Biến động số dư Coin');
  }

  private renderLedger(panel: HTMLElement): void {
    const ledger = asList(this.options.accountHistory());
    const bankRequests = asList(this.options.accountBankRequests?.());
    panel.append(this.node('h3', this.t('Account Coin, VIP & Shop History', 'Lịch sử Coin, VIP & Mua sắm')));
    if (!ledger.length) {
      panel.append(this.node('p', this.t('No Coin, VIP, or shop transactions recorded on this page yet.', 'Chưa có giao dịch Coin, VIP hay mua sắm nào trên trang này.')));
    } else {
      const rows = ledger.map((entry) => [
        this.fmtTime(entry.createdAt),
        this.describeLedgerEntry(entry),
        `${entry.amount > 0 ? '+' : ''}${this.fmtNumber(entry.amount)} ${coinName(entry.coinType)}`,
        entry.pending ? this.t('Pending', 'Đang chờ') : this.t('Recorded', 'Đã ghi nhận'),
      ]);
      panel.append(this.renderTable([
        this.dateHeader(),
        this.t('Activity', 'Hoạt động'),
        this.t('Amount', 'Số lượng'),
        this.t('Status', 'Trạng thái'),
      ], rows));
    }

    if (bankRequests.length > 0) {
      panel.append(this.node('h3', this.t('Bank Transfer Requests', 'Yêu cầu chuyển khoản ngân hàng')));
      const bankRows = bankRequests.map((r) => [
        this.fmtTime(r.createdUtc),
        r.code,
        `${this.fmtNumber(r.amountVnd)} VND -> ${this.fmtNumber(r.coins)} WCoin`,
        r.status === 'Credited' ? this.t('Credited', 'Đã cộng')
          : r.status === 'Rejected' ? this.t('Rejected', 'Từ chối')
            : this.t('Pending', 'Đang chờ'),
      ]);
      panel.append(this.renderTable([
        this.dateHeader(),
        this.t('Code', 'Mã chuyển khoản'),
        this.t('Amount', 'Số tiền / Coin'),
        this.t('Status', 'Trạng thái'),
      ], bankRows));
    }
  }
}
