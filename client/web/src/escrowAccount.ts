// Standalone mountable Account-Page Escrow Contracts section (ROADMAP 16.1 + 16.3).
// Does not modify the core account HTML shell; callers mount via mountEscrowContractsSection(el, options).

import { coinName } from './coinNames.js';
import { currentLanguage, onLanguageChange } from './i18n.js';

export interface EscrowAccountMountOptions {
  loginName: string;
  password: string;
  baseUrl?: string;
  /** Optional authenticated request helper (e.g. accountPage session transport). */
  request?: <T>(path: string, body?: Readonly<Record<string, unknown>>) => Promise<T>;
}

export interface EscrowAccountHandle {
  refresh(): Promise<void>;
  reset(): void;
  refreshLanguage(): void;
  destroy(): void;
}

interface AccountEscrowResponse {
  v: number;
  enabled: boolean;
  reputation?: { score: number; completed: number; cancelled: number };
  contracts?: Array<{
    contractId: string;
    mode?: string;
    sellerCharacter?: string;
    buyerCharacter?: string;
    isSeller: boolean;
    status: string;
    priceCurrency: string;
    priceAmount: number;
    feeAmount: number;
    createdAtSydney: string;
    expiresAtSydney: string;
    frozenByAdmin: boolean;
  }>;
  owedDeliveries?: Array<{ deliveryId?: string; contractId: string; reasonEn: string; reasonVi: string; zen: number; itemCount: number; jewelCount: number }>;
  tradeCreditEnabled?: boolean;
  tradeCreditAccount?: {
    spendableUnits: number;
    eligibleCashOutUnits: number;
    lockedCashOutUnits: number;
    bankLocked: boolean;
    verifiedBankName?: string;
    verifiedBankAccountNumber?: string;
  } | null;
  tradeCreditLedger?: Array<{
    entryId: string;
    timestampUtc: string;
    timestampSydney?: string;
    kind: string;
    units: number;
    vndAmount?: number;
    reference?: string;
    note?: string;
  }>;
  tradeCreditCashOuts?: Array<{
    requestId: string;
    createdAtUtc: string;
    createdAtSydney?: string;
    grossUnits: number;
    netUnits: number;
    netVnd: number;
    status: string;
    payoutReference?: string;
  }>;
  error?: string;
}

export function mountEscrowContractsSection(container: HTMLElement, options: EscrowAccountMountOptions): EscrowAccountHandle {
  const base = options.baseUrl ?? '';
  let destroyed = false;
  let lastData: AccountEscrowResponse | null = null;
  let statusNotice = '';
  let showHelp = false;
  let busy = false;
  let generation = 0;

  const lang = (): 'en' | 'vi' => currentLanguage() === 'vi' ? 'vi' : 'en';
  const t = (en: string, vi: string) => (lang() === 'vi' ? vi : en);
  const fmt = (n: number) => n.toLocaleString(lang() === 'vi' ? 'vi-VN' : 'en-AU');

  function endpoint(action: 'account' | 'cancel'): string {
    return `${base}/portal/escrow/${action}`;
  }

  async function post<T>(action: 'account' | 'cancel', extra: Readonly<Record<string, unknown>> = {}): Promise<T> {
    if (options.request) {
      return await options.request<T>(endpoint(action), extra);
    }
    const res = await fetch(endpoint(action), {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ loginName: options.loginName, password: options.password, ...extra }),
    });
    return await res.json() as T;
  }

  async function refresh(): Promise<void> {
    const token = ++generation;
    try {
      lastData = await post<AccountEscrowResponse>('account');
    } catch {
      if (token !== generation) return;
      lastData = { v: 1, enabled: false, error: 'network' };
    }
    if (!destroyed && token === generation) render();
  }

  async function cancelContract(contractId: string): Promise<void> {
    if (busy) return;
    busy = true;
    render();
    try {
      const data = await post<{ messageEn?: string; messageVi?: string; error?: string }>('cancel', { contractId });
      statusNotice = t(data.messageEn ?? data.error ?? '', data.messageVi ?? data.error ?? '');
    } catch {
      statusNotice = t('Network error while cancelling.', 'Lỗi mạng khi hủy giao dịch bảo đảm.');
    } finally {
      busy = false;
    }
    await refresh();
  }

  function render(): void {
    if (destroyed || typeof document === 'undefined') return;
    container.replaceChildren();
    const wrap = document.createElement('section');
    wrap.className = 'hnmo-escrow-account-section account-subpanel';

    const head = document.createElement('div');
    head.className = 'hnmo-escrow-head';
    const title = document.createElement('h3');
    title.className = 'hnmo-escrow-title';
    const isDesktop = typeof window !== 'undefined' && (window.matchMedia?.('(pointer: fine)').matches ?? false) && !(window.matchMedia?.('(max-width: 820px)').matches ?? false);
    title.textContent = isDesktop
      ? t('Safe trades (Shift+C)', 'Giao dịch bảo đảm (Shift+C)')
      : t('Safe trades', 'Giao dịch bảo đảm');

    const controls = document.createElement('div');
    controls.className = 'account-actions';
    const refreshBtn = document.createElement('button');
    refreshBtn.type = 'button';
    refreshBtn.className = 'secondary';
    refreshBtn.disabled = busy;
    refreshBtn.textContent = t('Refresh', 'Làm mới');
    refreshBtn.addEventListener('click', () => { void refresh(); });

    const helpBtn = document.createElement('button');
    helpBtn.type = 'button';
    helpBtn.className = 'secondary';
    helpBtn.textContent = '?';
    helpBtn.setAttribute('aria-expanded', String(showHelp));
    helpBtn.title = t('Help for safe trades', 'Hướng dẫn mục Giao dịch bảo đảm');
    helpBtn.addEventListener('click', () => {
      showHelp = !showHelp;
      render();
    });
    controls.append(refreshBtn, helpBtn);
    head.append(title, controls);
    wrap.append(head);

    if (showHelp) {
      const help = document.createElement('p');
      help.className = 'hnmo-escrow-help';
      help.textContent = t(
        'View your active safe trades, reputation score, items waiting for pickup, and cancel open trades offline.',
        'Xem giao dịch bảo đảm đang mở, điểm uy tín, vật phẩm chờ nhận và hủy giao dịch ngay cả khi ngoại tuyến.',
      );
      wrap.append(help);
    }

    if (statusNotice) {
      const n = document.createElement('div');
      n.className = 'hnmo-escrow-notice';
      n.setAttribute('role', 'status');
      n.textContent = statusNotice;
      wrap.append(n);
    }

    if (!lastData) {
      const loading = document.createElement('p');
      loading.textContent = t('Loading safe trades…', 'Đang tải giao dịch bảo đảm…');
      wrap.append(loading);
      container.append(wrap);
      return;
    }

    if (lastData.enabled === false) {
      const p = document.createElement('p');
      p.textContent = lastData.error === 'network'
        ? t('Safe trades are currently unavailable.', 'Giao dịch bảo đảm hiện chưa sẵn sàng.')
        : t('Safe trades are currently turned off.', 'Giao dịch bảo đảm hiện chưa bật.');
      wrap.append(p);
      container.append(wrap);
      return;
    }

    if (lastData.reputation) {
      const rep = document.createElement('div');
      rep.className = 'hnmo-escrow-rep';
      rep.textContent = `${t('Reputation', 'Uy tín')}: ${lastData.reputation.score} (${lastData.reputation.completed} ${t('completed', 'hoàn tất')}, ${lastData.reputation.cancelled} ${t('cancelled', 'đã hủy')})`;
      wrap.append(rep);
    }

    const contracts = lastData.contracts ?? [];
    if (!contracts.length) {
      const empty = document.createElement('p');
      empty.textContent = t('No safe trades for this account yet.', 'Tài khoản này chưa có giao dịch bảo đảm nào.');
      wrap.append(empty);
    } else {
      for (const c of contracts) {
        const row = document.createElement('div');
        row.className = 'hnmo-escrow-row';
        const info = document.createElement('span');
        const party = c.isSeller
          ? (c.buyerCharacter ? `${t('Buyer', 'Người mua')}: ${c.buyerCharacter}` : t('Seller', 'Người bán'))
          : (c.sellerCharacter ? `${t('Seller', 'Người bán')}: ${c.sellerCharacter}` : t('Buyer', 'Người mua'));
        const modeTag = c.mode ? ` · ${c.mode}` : '';
        const frozenTag = c.frozenByAdmin ? ` · [${t('Frozen for check', 'Đang tạm khóa')}]` : '';
        info.textContent = `${c.contractId} [${c.status}]${modeTag} — ${fmt(c.priceAmount)} ${coinName(c.priceCurrency)} (${party}) · ${c.expiresAtSydney}${frozenTag}`;
        row.append(info);
        if (c.isSeller && c.status === 'Open' && !c.frozenByAdmin) {
          const cancelBtn = document.createElement('button');
          cancelBtn.type = 'button';
          cancelBtn.className = 'secondary';
          cancelBtn.disabled = busy;
          cancelBtn.textContent = t('Cancel', 'Hủy');
          cancelBtn.addEventListener('click', () => { void cancelContract(c.contractId); });
          row.append(cancelBtn);
        }
        wrap.append(row);
      }
    }

    const owed = lastData.owedDeliveries ?? [];
    if (owed.length > 0) {
      const owedHead = document.createElement('h4');
      owedHead.className = 'hnmo-escrow-owed-title';
      owedHead.textContent = t('Owed Safe Trade Deliveries (delivered when entering the game)', 'Tài sản giao dịch bảo đảm chờ nhận (vào túi khi đăng nhập game)');
      wrap.append(owedHead);
      for (const item of owed) {
        const owedRow = document.createElement('div');
        owedRow.className = 'hnmo-escrow-owed';
        const reason = lang() === 'vi' ? (item.reasonVi || item.reasonEn) : (item.reasonEn || item.reasonVi);
        const parts: string[] = [];
        if (item.zen > 0) parts.push(`${fmt(item.zen)} Zen`);
        if (item.itemCount > 0) parts.push(`${item.itemCount} ${t('item(s)', 'vật phẩm')}`);
        if (item.jewelCount > 0) parts.push(`${item.jewelCount} ${t('jewel(s)', 'ngọc')}`);
        owedRow.textContent = `${item.contractId} — ${reason}${parts.length ? ` (${parts.join(', ')})` : ''}`;
        wrap.append(owedRow);
      }
    }

    if (lastData.tradeCreditEnabled && (lastData.tradeCreditAccount || lastData.tradeCreditLedger?.length || lastData.tradeCreditCashOuts?.length)) {
      const tcHead = document.createElement('h4');
      tcHead.className = 'hnmo-escrow-tc-title';
      tcHead.textContent = t('Trade Credit & Cash-Out History', 'Ví Tín Dụng & Lịch sử rút tiền');
      wrap.append(tcHead);

      const betaNotice = document.createElement('p');
      betaNotice.className = 'hnmo-escrow-notice hnmo-escrow-tc-beta';
      betaNotice.setAttribute('role', 'note');
      betaNotice.setAttribute('data-payments-beta', 'true');
      betaNotice.textContent = t(
        'Beta: Trade Credit and VND cash-out payments are in beta. Please check amounts carefully before using real money; the server host is responsible for all payouts, refunds, and compliance.',
        'Thử nghiệm (Beta): Ví Tín Dụng và rút tiền VND đang ở giai đoạn thử nghiệm (Beta). Vui lòng kiểm tra kỹ số tiền trước khi giao dịch tiền thật; chủ server tự chịu trách nhiệm về mọi khoản chi trả, hoàn tiền và tuân thủ quy định.',
      );
      wrap.append(betaNotice);

      if (lastData.tradeCreditAccount) {
        const tc = lastData.tradeCreditAccount;
        const summary = document.createElement('div');
        summary.className = 'hnmo-escrow-tc-summary';
        summary.textContent = `${t('Spendable', 'Khả dụng')}: ${fmt(tc.spendableUnits)} · ${t('Eligible cash-out', 'Đủ điều kiện rút')}: ${fmt(tc.eligibleCashOutUnits)} · ${t('Pending', 'Chờ chi')}: ${fmt(tc.lockedCashOutUnits)}`;
        wrap.append(summary);
      }

      for (const req of lastData.tradeCreditCashOuts ?? []) {
        const row = document.createElement('div');
        row.className = 'hnmo-escrow-tc-row';
        row.textContent = `${req.requestId} [${req.status}] — ${fmt(req.netUnits)} u (${fmt(req.netVnd)} VND) · ${req.createdAtSydney || req.createdAtUtc}${req.payoutReference ? ` (${req.payoutReference})` : ''}`;
        wrap.append(row);
      }

      for (const entry of lastData.tradeCreditLedger ?? []) {
        const row = document.createElement('div');
        row.className = 'hnmo-escrow-tc-row';
        const sign = entry.units > 0 ? `+${fmt(entry.units)}` : fmt(entry.units);
        row.textContent = `${entry.kind} (${sign} u) — ${entry.note || entry.reference || entry.entryId} · ${entry.timestampSydney || entry.timestampUtc}`;
        wrap.append(row);
      }
    }

    container.append(wrap);
  }

  const unsubscribe = onLanguageChange(() => { if (!destroyed) render(); });
  if (!options.request) void refresh();
  else render();

  return {
    refresh,
    reset: () => {
      generation++;
      lastData = null;
      statusNotice = '';
      busy = false;
      container.replaceChildren();
    },
    refreshLanguage: () => { if (!destroyed) render(); },
    destroy: () => {
      destroyed = true;
      unsubscribe();
    },
  };
}
