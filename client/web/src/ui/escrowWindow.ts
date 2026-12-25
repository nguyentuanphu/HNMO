// HNMO In-Game Escrow Contracts window (Shift+F6, /contract, or the phone menu).
// Uses F5 4C (HnmoEscrowCommand) and F5 4D (HnmoEscrowState).

import { coinName } from '../coinNames.js';
import { currentLanguage, onLanguageChange } from '../i18n.js';
import { read, type PacketValues } from '../net/packets.js';
import { buildVietQrPayload, renderVietQrSvgDataUrl } from '../vietqr.js';
import { createHnmoPanel, type HnmoPanel } from './hnmoPanel.js';
import { loadingLine, refusedInArena } from './serverAnswer.js';

export interface EscrowHostVndDto {
  sellerBankBin?: string;
  sellerBankName?: string;
  sellerBankAccountNumber?: string;
  sellerBankAccountName?: string;
  hostBankBin: string;
  hostBankName: string;
  hostBankAccountNumber: string;
  hostBankAccountName: string;
  paymentReference: string;
  paymentDeadlineSydney?: string;
  payoutDueAtSydney?: string;
  payoutStatus: string;
  hostFeeVnd: number;
  netSellerPayoutVnd: number;
  disputeReason?: string;
}

export interface EscrowDirectVndDto {
  bankBin: string;
  bankName: string;
  bankAccountNumber: string;
  bankAccountName: string;
  paymentReference: string;
  webhookSecret?: string;
  webhookVerified?: boolean;
  sellerBondCurrency?: number | string;
  sellerBondCoins: number;
  serviceFeeCoins: number;
  paymentDeadlineSydney?: string;
  extendedOnce?: boolean;
  buyerNote?: string;
  receiptMime?: string;
  receiptBase64?: string;
  disputeReason?: string;
}

export interface EscrowItemDto {
  group: number;
  number: number;
  level: number;
  durability: number;
  skill: boolean;
  luck: boolean;
  optionLevel: number;
  excellentOptions: number;
  nameEn: string;
  nameVi: string;
  originSummary: string;
}

export interface EscrowJewelLineDto {
  jewelKey: string;
  quantity: number;
}

export interface EscrowContractDto {
  contractId: string;
  mode: string;
  status: number | string;
  createdAtSydney: string;
  expiresAtSydney: string;
  sellerLogin: string;
  sellerCharacter: string;
  targetBuyer: string;
  acceptedByLogin?: string;
  acceptedByCharacter?: string;
  items: EscrowItemDto[];
  escrowedZen: number;
  escrowedJewels: EscrowJewelLineDto[];
  priceCurrency: number | string;
  priceAmount: number;
  feePayer: number | string;
  feeAmount: number;
  buyerTotalDebit: number;
  netSellerProceeds: number;
  frozenByAdmin: boolean;
  adminReason: string;
  directVnd?: EscrowDirectVndDto | null;
  hostVnd?: EscrowHostVndDto | null;
}

/** A reservation of the player whose time ran out; a dispute is still possible until the given time. */
export interface EscrowLapsedReservationDto {
  contractId: string;
  sellerCharacter: string;
  priceAmount: number;
  paymentReference: string;
  disputeUntilSydney: string;
  isNoted: boolean;
}

export interface EscrowBagItemDto {
  slot: number;
  nameEn: string;
  nameVi: string;
  level: number;
  durability: number;
}

export interface EscrowOwedDto {
  deliveryId: string;
  contractId: string;
  reasonEn: string;
  reasonVi: string;
  zen: number;
  items: EscrowItemDto[];
  jewels: EscrowJewelLineDto[];
}

export interface EscrowReputationDto {
  loginName: string;
  completed: number;
  cancelled: number;
  disputesLost: number;
  score: number;
}

export interface EscrowStatePayload {
  enabled: boolean;
  accountLogin: string;
  characterName: string;
  prefillTarget: string;
  requiresPin: boolean;
  feePercent: number;
  minFee: number;
  maxFee: number;
  feePayer: string;
  allowedCurrencies: string[];
  highValueCoins: number;
  highValueZen: number;
  highValueJewels: number;
  cooldownHours: number;
  directVndEnabled?: boolean;
  directVndPaymentWindowMinutes?: number;
  directVndExtendMinutes?: number;
  directVndServiceFeeCurrency?: string;
  directVndServiceFeeCoins?: number;
  directVndServiceFeePercent?: number;
  directVndFeePayer?: string;
  directVndMaxSellerBondCoins?: number;
  directVndMaxReceiptBytes?: number;
  hostVndEnabled?: boolean;
  hostVndFeePercent?: number;
  hostVndMinFeeVnd?: number;
  hostVndMaxFeeVnd?: number;
  hostVndPaymentWindowMinutes?: number;
  hostVndPayoutDays?: number;
  hostVndDisputeWindowHours?: number;
  tradeCreditEnabled?: boolean;
  tradeCreditVndPerUnit?: number;
  tradeCreditToCoinRate?: number;
  tradeCreditHoldHours?: number;
  tradeCreditFeePercent?: number;
  tradeCreditMinFeeUnits?: number;
  tradeCreditAccount?: {
    spendableUnits: number;
    generalUnits: number;
    eligibleCashOutUnits: number;
    lockedCashOutUnits: number;
    bankLocked: boolean;
    verifiedBankName: string;
    verifiedBankAccountNumber: string;
    verifiedBankAccountName: string;
  };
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
    feeUnits?: number;
    netUnits: number;
    netVnd: number;
    status: string;
    payoutReference?: string;
  }>;
  reputation: EscrowReputationDto;
  bagItems: EscrowBagItemDto[];
  jewelBalances: Record<string, number>;
  openContracts: EscrowContractDto[];
  lapsedReservations?: EscrowLapsedReservationDto[];
  historyContracts: EscrowContractDto[];
  owedDeliveries: EscrowOwedDto[];
  openWindow?: boolean;
  noticeEn?: string | null;
  noticeVi?: string | null;
  isError?: boolean;
}

export interface EscrowFeePreview {
  totalFee: number;
  sellerFee: number;
  buyerFee: number;
  buyerTotalDebit: number;
  netSellerProceeds: number;
}

const CURRENCY_BY_INDEX = [
  'Zen', 'WCoinC', 'WCoinP', 'GoblinPoints',
  'JewelBless', 'JewelSoul', 'JewelChaos', 'JewelCreation', 'JewelLife', 'TradeCredit',
] as const;

const STATUS_BY_INDEX = [
  'Open', 'Completed', 'Cancelled', 'Expired', 'Frozen',
  'ReservedForPayment', 'BuyerMarkedPaid', 'Disputed',
] as const;

const BANK_PRESETS: ReadonlyArray<{ bin: string; name: string }> = [
  { bin: '970436', name: 'Vietcombank' },
  { bin: '970407', name: 'Techcombank' },
  { bin: '970422', name: 'MB Bank' },
  { bin: '970416', name: 'ACB' },
  { bin: '970418', name: 'BIDV' },
  { bin: '970415', name: 'VietinBank' },
  { bin: '970432', name: 'VPBank' },
  { bin: '970423', name: 'TPBank' },
];

export function currencyLabel(raw: number | string): string {
  if (typeof raw === 'number') return coinName(CURRENCY_BY_INDEX[raw] ?? String(raw));
  return coinName(raw);
}

export function statusLabel(raw: number | string): string {
  if (typeof raw === 'number') return STATUS_BY_INDEX[raw] ?? String(raw);
  return raw;
}

export function computeEscrowFee(
  priceAmount: number,
  feePercent: number,
  minFee: number,
  maxFee: number,
  feePayer: string,
): EscrowFeePreview {
  if (priceAmount <= 0 || feePercent <= 0) {
    return { totalFee: 0, sellerFee: 0, buyerFee: 0, buyerTotalDebit: priceAmount, netSellerProceeds: priceAmount };
  }
  const pct = Math.min(25, Math.max(0, feePercent));
  let raw = Math.round(priceAmount * (pct / 100));
  if (raw < minFee) raw = minFee;
  if (maxFee > 0 && raw > maxFee) raw = maxFee;
  const totalFee = Math.max(0, Math.min(raw, priceAmount));
  if (feePayer === 'Buyer') {
    return { totalFee, sellerFee: 0, buyerFee: totalFee, buyerTotalDebit: priceAmount + totalFee, netSellerProceeds: priceAmount };
  }
  if (feePayer === 'Split') {
    const buyerFee = Math.floor(totalFee / 2);
    const sellerFee = totalFee - buyerFee;
    return {
      totalFee,
      sellerFee,
      buyerFee,
      buyerTotalDebit: priceAmount + buyerFee,
      netSellerProceeds: Math.max(0, priceAmount - sellerFee),
    };
  }
  return {
    totalFee,
    sellerFee: totalFee,
    buyerFee: 0,
    buyerTotalDebit: priceAmount,
    netSellerProceeds: Math.max(0, priceAmount - totalFee),
  };
}

export interface EscrowWindowOptions {
  send: (packetName: string, fields: PacketValues) => void;
  message: (text: string) => void;
}

type EscrowTab = 'open' | 'create' | 'history';

/** The command is a packet of at most 255 bytes; five of them come before the text. */
const MAX_COMMAND_BYTES = 250;

/** The text of a command without its empty fields: the server reads a missing field as empty, 0 or false. */
export function escrowCommandJson(payload: Record<string, unknown>): string {
  return JSON.stringify(Object.fromEntries(Object.entries(payload).filter(([, value]) =>
    value !== '' && value !== 0 && value !== false && value !== null && value !== undefined && !(Array.isArray(value) && value.length === 0))));
}

export class EscrowWindow {
  private readonly panel: HnmoPanel;
  private state: EscrowStatePayload | null = null;
  private activeTab: EscrowTab = 'open';
  private showHelp = false;
  private targetPrefill = '';
  private selectedSlots = new Set<number>();
  private escrowedZenInput = '0';
  private escrowedJewelKey = 'JewelBless';
  private escrowedJewelQtyInput = '0';
  private priceCurrency = 'WCoinC';
  private priceAmountInput = '100';
  private deadlineHoursInput = '24';
  private pinInput = '';
  private confirmHighValue = false;
  private filterText = '';
  private createMode: 'InGame' | 'DirectVnd' | 'HostVnd' = 'InGame';
  private bankBin = '970436';
  private bankName = 'Vietcombank';
  private bankAccountNumber = '';
  private bankAccountName = '';
  private sellerBondInput = '0';
  private webhookSecretInput = '';
  private disputeReasonInput = '';
  private pendingReceiptMime = '';
  private pendingReceiptBase64 = '';
  private tcUnitsInput = '10';
  private actionInFlight = false;
  private actionLockTimer: number | null = null;
  private pendingRequestIds = new Map<string, string>();

  constructor(private readonly options: EscrowWindowOptions) {
    this.panel = createHnmoPanel('hnmo-escrow-panel', this.t('Escrow Contracts (Shift+F6)', 'Hợp đồng Ký gửi (Shift+F6)'));
    this.panel.panel.style.maxWidth = '760px';
    onLanguageChange(() => {
      this.panel.setTitle(this.t('Escrow Contracts (Shift+F6)', 'Hợp đồng Ký gửi (Shift+F6)'));
      if (this.panel.isOpen()) this.render();
    });
  }

  get isOpen(): boolean {
    return this.panel.isOpen();
  }

  open(tab: EscrowTab = 'open'): void {
    if (refusedInArena()) return;
    this.activeTab = tab;
    this.panel.open();
    this.requestState();
    this.render();
  }

  openForTarget(characterName: string): void {
    this.targetPrefill = characterName.trim();
    this.open('create');
  }

  close(): void {
    this.panel.close();
  }

  toggle(): void {
    if (this.isOpen) this.close();
    else this.open('open');
  }

  requestState(): void {
    this.options.send('HnmoEscrowCommand', { Action: 0, Payload: '{}' });
  }

  handlePacket(bytes: Uint8Array): boolean {
    if (bytes.length < 5 || bytes[0] !== 0xc2 || bytes[3] !== 0xf5 || bytes[4] !== 0x4d) return false;
    const parsed = read('ServerToClient', 'HnmoEscrowState', bytes);
    const raw = typeof parsed.Json === 'string' ? parsed.Json : '';
    if (!raw) return false;
    try {
      const next = JSON.parse(raw) as EscrowStatePayload;
      this.unlockActionLock();
      if (!next.isError) {
        this.pendingRequestIds.clear();
      }
      this.state = next;
      if (typeof document !== 'undefined' && document.body?.classList) {
        document.body.classList.toggle('hnmo-no-escrow', !next.enabled);
      }
      if (next.prefillTarget && next.prefillTarget.trim().length > 0) {
        this.targetPrefill = next.prefillTarget.trim();
        this.activeTab = 'create';
      }
      if (next.allowedCurrencies?.length && !next.allowedCurrencies.includes(this.priceCurrency)) {
        this.priceCurrency = next.allowedCurrencies[0];
      }
      const msg = this.t(next.noticeEn ?? '', next.noticeVi ?? '');
      if (msg) {
        this.options.message(msg);
      }
      if (!this.panel.isOpen() && (next.openWindow || msg)) {
        this.panel.open();
      }
      if (this.panel.isOpen()) {
        this.render();
      }
    } catch {
      // Ignore malformed JSON.
    }
    return true;
  }

  private isVi(): boolean {
    return currentLanguage() === 'vi';
  }

  private t(en: string, vi: string): string {
    return this.isVi() ? vi : en;
  }

  private nextClientRequestId(key: string): string {
    const existing = this.pendingRequestIds.get(key);
    if (existing) return existing;
    const created = typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function'
      ? crypto.randomUUID().replace(/-/g, '')
      : `req-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 10)}`;
    this.pendingRequestIds.set(key, created);
    return created;
  }

  private unlockActionLock(): void {
    this.actionInFlight = false;
    if (this.actionLockTimer !== null) {
      window.clearTimeout(this.actionLockTimer);
      this.actionLockTimer = null;
    }
  }

  private sendAction(action: number, payload: Record<string, unknown>): void {
    if (action !== 0) {
      if (this.actionInFlight) return;
      if ((action === 1 || action === 2 || action === 5 || action === 11) && typeof payload.clientRequestId !== 'string') {
        const key = `${action}:${String(payload.contractId ?? this.createMode)}:${String(payload.priceAmount ?? '')}:${String(payload.targetBuyer ?? '')}`;
        payload = { ...payload, clientRequestId: this.nextClientRequestId(key) };
      }
    }
    const json = escrowCommandJson(payload);
    if (new TextEncoder().encode(json).length > MAX_COMMAND_BYTES) {
      if (action === 8 && payload.receiptBase64) {
        // A picture never fits. The payer decides whether to go on without it.
        this.pendingReceiptMime = '';
        this.pendingReceiptBase64 = '';
        this.options.message(this.t(
          "Not sent: the receipt picture can't be sent from the game. Press I've Paid again to send without it, and keep the picture.",
          'Chưa gửi được: game không gửi được ảnh biên lai. Bấm lại "Tôi đã chuyển khoản" để gửi không kèm ảnh, và hãy giữ lại ảnh.',
        ));
        return;
      }
      this.options.message(this.t(
        'Not sent: the texts are too long together. Please shorten them, for example the names.',
        'Chưa gửi được: các nội dung nhập cộng lại quá dài. Hãy viết ngắn hơn, ví dụ phần tên.',
      ));
      return;
    }
    if (action !== 0) {
      this.actionInFlight = true;
      if (this.actionLockTimer !== null) {
        window.clearTimeout(this.actionLockTimer);
      }
      this.actionLockTimer = window.setTimeout(() => {
        this.actionInFlight = false;
        this.actionLockTimer = null;
        if (this.panel.isOpen()) this.render();
      }, 8000);
      if (this.panel.isOpen()) this.render();
    }
    this.options.send('HnmoEscrowCommand', { Action: action, Payload: json });
  }

  private render(): void {
    const root = this.panel.body;
    root.replaceChildren();

    const s = this.state;
    const topBar = document.createElement('div');
    topBar.style.cssText = 'display:flex;flex-wrap:wrap;gap:6px;align-items:center;justify-content:space-between;margin-bottom:8px;';

    const tabs = document.createElement('div');
    tabs.style.cssText = 'display:flex;gap:6px;';
    const mkTab = (id: EscrowTab, en: string, vi: string) => {
      const b = document.createElement('button');
      b.type = 'button';
      b.className = 'hnmo-btn';
      b.textContent = this.t(en, vi);
      b.style.cssText = `padding:4px 10px;border-radius:5px;border:1px solid #8a6a30;cursor:pointer;font:inherit;background:${this.activeTab === id ? '#8a6a30' : '#1b2030'};color:${this.activeTab === id ? '#111' : '#e6e8ef'};font-weight:${this.activeTab === id ? '700' : '400'};`;
      b.addEventListener('click', () => {
        this.activeTab = id;
        this.render();
      });
      return b;
    };
    tabs.append(
      mkTab('open', `Open Offers (${s?.openContracts?.length ?? 0})`, `Hợp đồng mở (${s?.openContracts?.length ?? 0})`),
      mkTab('create', 'Create Contract', 'Tạo hợp đồng'),
      mkTab('history', `History & Owed (${s?.owedDeliveries?.length ?? 0})`, `Lịch sử & Chờ nhận (${s?.owedDeliveries?.length ?? 0})`),
    );

    const actions = document.createElement('div');
    actions.style.cssText = 'display:flex;gap:6px;align-items:center;';
    if (s?.reputation) {
      const rep = document.createElement('span');
      rep.title = this.t('Your escrow reputation score (completed / cancelled / lost disputes)', 'Điểm uy tín hợp đồng của bạn');
      rep.style.cssText = 'font-size:12px;color:#f1cf7a;border:1px solid #5c4820;padding:2px 7px;border-radius:4px;';
      rep.textContent = `${this.t('Rep', 'Uy tín')}: ${s.reputation.score}`;
      actions.append(rep);
    }
    const refreshBtn = document.createElement('button');
    refreshBtn.type = 'button';
    refreshBtn.className = 'hnmo-btn';
    refreshBtn.textContent = this.t('Refresh', 'Làm mới');
    refreshBtn.title = this.t('Reload live contract state', 'Tải lại danh sách hợp đồng');
    refreshBtn.style.cssText = 'padding:4px 9px;border-radius:5px;border:1px solid #555;background:#1e2433;color:#e6e8ef;cursor:pointer;font:inherit;';
    refreshBtn.addEventListener('click', () => this.requestState());

    const helpBtn = document.createElement('button');
    helpBtn.type = 'button';
    helpBtn.className = 'hnmo-btn';
    helpBtn.id = 'escrow-in-game-help-btn';
    helpBtn.textContent = '?';
    helpBtn.title = this.t('How Escrow Contracts work', 'Hướng dẫn Hợp đồng Ký gửi');
    helpBtn.style.cssText = 'padding:4px 8px;border-radius:5px;border:1px solid #4895ef;background:#172236;color:#9cc9ff;cursor:pointer;font:inherit;font-weight:700;';
    helpBtn.addEventListener('click', () => {
      this.showHelp = !this.showHelp;
      this.render();
    });

    actions.append(refreshBtn, helpBtn);
    topBar.append(tabs, actions);
    root.append(topBar);

    if (this.showHelp) {
      const help = document.createElement('div');
      help.id = 'escrow-in-game-help';
      help.style.cssText = 'background:#162338;border:1px solid #3c6ea8;border-radius:6px;padding:8px 10px;margin-bottom:8px;font-size:12px;color:#cde4ff;';
      help.textContent = this.t(
        'Open with Shift+F6, /contract, or 📜 in the phone menu. Goods lock safely in escrow; buyer payment and item delivery swap atomically. Cancel or expired items arrive under History & Owed.',
        'Mở bằng Shift+F6, /contract, hoặc 📜 trong menu điện thoại. Đồ được khóa an toàn; thanh toán và giao đồ hoàn tất nguyên tử. Đồ hủy/hết hạn nhận tại Lịch sử & Chờ nhận.',
      );
      root.append(help);
    }

    if (s?.noticeEn || s?.noticeVi) {
      const notice = document.createElement('div');
      notice.style.cssText = `padding:6px 10px;border-radius:5px;margin-bottom:8px;font-size:12px;border:1px solid ${s.isError ? '#a83838' : '#358856'};background:${s.isError ? '#2d1518' : '#142a1e'};color:${s.isError ? '#ffb4b4' : '#b7f5d0'};`;
      notice.textContent = this.t(s.noticeEn ?? '', s.noticeVi ?? '');
      root.append(notice);
    }

    if (!s) {
      const loading = document.createElement('p');
      loading.textContent = this.t('Loading contracts...', 'Đang tải hợp đồng...');
      root.append(loadingLine(loading));
      return;
    }

    if (!s.enabled) {
      const off = document.createElement('p');
      off.textContent = this.t('Escrow contracts are disabled on this server.', 'Hợp đồng ký gửi đang tạm tắt trên máy chủ.');
      root.append(off);
      return;
    }

    if (this.activeTab === 'open') {
      this.renderOpenTab(root, s);
    } else if (this.activeTab === 'create') {
      this.renderCreateTab(root, s);
    } else {
      this.renderHistoryTab(root, s);
    }
  }

  private renderOpenTab(root: HTMLElement, s: EscrowStatePayload): void {
    const controls = document.createElement('div');
    controls.style.cssText = 'display:flex;flex-wrap:wrap;gap:8px;align-items:center;margin-bottom:8px;';

    const filter = document.createElement('input');
    filter.type = 'text';
    filter.value = this.filterText;
    filter.placeholder = this.t('Search seller, item, ID...', 'Tìm người bán, món đồ, mã...');
    filter.title = this.t('Filter open contracts', 'Lọc danh sách hợp đồng');
    filter.style.cssText = 'flex:1;min-width:160px;padding:5px 8px;border-radius:4px;border:1px solid #444;background:#10131e;color:#fff;';
    filter.addEventListener('input', () => {
      this.filterText = filter.value;
      this.render();
    });

    const hvLabel = document.createElement('label');
    hvLabel.style.cssText = 'display:flex;align-items:center;gap:4px;font-size:12px;cursor:pointer;';
    hvLabel.title = this.t('Confirm high-value contracts before accepting', 'Xác nhận chấp nhận hợp đồng giá trị lớn');
    const hvCb = document.createElement('input');
    hvCb.type = 'checkbox';
    hvCb.checked = this.confirmHighValue;
    hvCb.addEventListener('change', () => { this.confirmHighValue = hvCb.checked; });
    hvLabel.append(hvCb, document.createTextNode(this.t('Confirm high value', 'Xác nhận giá lớn')));

    controls.append(filter, hvLabel);

    if (s.requiresPin) {
      const pin = document.createElement('input');
      pin.type = 'password';
      pin.maxLength = 4;
      pin.value = this.pinInput;
      pin.placeholder = 'PIN';
      pin.title = this.t('4-digit second password required for contracts', 'Mật khẩu cấp 2 (4 chữ số)');
      pin.style.cssText = 'width:76px;padding:5px 8px;border-radius:4px;border:1px solid #8a6a30;background:#10131e;color:#fff;';
      pin.addEventListener('input', () => { this.pinInput = pin.value; });
      controls.append(pin);
    }

    root.append(controls);
    for (const r of s.lapsedReservations ?? []) root.append(this.lapsedReservationCard(r));

    const q = this.filterText.trim().toLowerCase();
    const list = (s.openContracts ?? []).filter((c) => {
      if (!q) return true;
      return c.contractId.toLowerCase().includes(q)
        || c.sellerCharacter.toLowerCase().includes(q)
        || c.items.some((i) => i.nameEn.toLowerCase().includes(q) || i.nameVi.toLowerCase().includes(q));
    });

    if (list.length === 0) {
      const empty = document.createElement('p');
      empty.style.color = '#9ca3af';
      empty.textContent = this.t('No matching open escrow contracts.', 'Không có hợp đồng ký gửi nào đang mở.');
      root.append(empty);
      return;
    }

    for (const c of list) {
      const card = document.createElement('div');
      card.style.cssText = 'border:1px solid #3f3828;border-radius:6px;padding:8px 10px;margin-bottom:8px;background:#121622;';
      const st = statusLabel(c.status);
      const isDirect = c.mode === 'DirectVnd' && !!c.directVnd;
      const isHost = c.mode === 'HostVnd' && !!c.hostVnd;
      const cur = isDirect || isHost ? 'VND' : currencyLabel(c.priceCurrency);
      const goodsParts: string[] = [];
      for (const it of c.items) {
        const nm = `${this.t(it.nameEn, it.nameVi)} +${it.level}${it.luck ? ' Luck' : ''}${it.skill ? ' Skill' : ''}`;
        goodsParts.push(nm);
      }
      if (c.escrowedZen > 0) goodsParts.push(`${c.escrowedZen.toLocaleString()} Zen`);
      for (const j of c.escrowedJewels) goodsParts.push(`${j.quantity}x ${j.jewelKey}`);

      const header = document.createElement('div');
      header.style.cssText = 'display:flex;justify-content:space-between;align-items:center;gap:8px;margin-bottom:4px;';
      const title = document.createElement('strong');
      title.style.color = '#f1cf7a';
      const tag = isDirect ? ' [P2P VND]' : isHost ? ' [Host VND]' : '';
      title.textContent = `${c.contractId}${tag} • ${c.sellerCharacter}${c.targetBuyer ? ` -> ${c.targetBuyer}` : ''} [${st}]`;
      const exp = document.createElement('span');
      exp.style.cssText = 'font-size:11px;color:#9ca3af;';
      exp.textContent = isDirect && c.directVnd?.paymentDeadlineSydney
        ? `${this.t('Pay by', 'Hạn CK')}: ${c.directVnd.paymentDeadlineSydney}`
        : isHost && c.hostVnd?.paymentDeadlineSydney
          ? `${this.t('Pay Host by', 'Hạn CK chủ')}: ${c.hostVnd.paymentDeadlineSydney}`
          : c.expiresAtSydney;
      header.append(title, exp);

      const goods = document.createElement('div');
      goods.style.cssText = 'font-size:12px;margin-bottom:4px;';
      goods.textContent = `${this.t('Goods', 'Hàng')}: ${goodsParts.join(' | ')}`;
      if (c.items.length > 0) {
        goods.title = c.items.map((i) => `${this.t(i.nameEn, i.nameVi)}: ${i.originSummary}`).join('\n');
      }

      card.append(header, goods);

      if (isDirect && c.directVnd && st !== 'Open') {
        const dv = c.directVnd;
        const payBox = document.createElement('div');
        payBox.style.cssText = 'display:flex;gap:10px;align-items:center;flex-wrap:wrap;margin:6px 0;padding:6px 8px;border:1px dashed #6b5528;border-radius:5px;background:#171820;font-size:12px;';
        if (dv.bankBin && dv.bankAccountNumber && st === 'ReservedForPayment') {
          const qrPayload = buildVietQrPayload({
            bin: dv.bankBin,
            account: dv.bankAccountNumber,
            accountName: dv.bankAccountName,
            amount: c.priceAmount,
            message: dv.paymentReference,
          });
          const img = document.createElement('img');
          img.src = renderVietQrSvgDataUrl(qrPayload);
          img.alt = 'VietQR';
          img.style.cssText = 'width:110px;height:110px;border-radius:4px;background:#fff;padding:4px;';
          payBox.append(img);
        }
        const infoDiv = document.createElement('div');
        infoDiv.style.cssText = 'display:grid;gap:2px;';
        if (dv.bankAccountNumber) {
          const bLine = document.createElement('div');
          bLine.textContent = `${dv.bankName} (${dv.bankBin}): ${dv.bankAccountNumber} — ${dv.bankAccountName}`;
          infoDiv.append(bLine);
        }
        const rLine = document.createElement('div');
        rLine.textContent = `${this.t('Transfer Ref', 'Nội dung CK')}: ${dv.paymentReference || 'Locked until accepted'}${dv.sellerBondCoins > 0 ? ` | ${this.t('Seller Bond', 'Cọc')}: ${dv.sellerBondCoins}` : ''}`;
        infoDiv.append(rLine);
        if (st === 'ReservedForPayment') infoDiv.append(this.createTransferTimeNote());
        if (dv.receiptBase64 && dv.receiptMime) {
          const rImg = document.createElement('img');
          rImg.src = `data:${dv.receiptMime};base64,${dv.receiptBase64}`;
          rImg.alt = 'Receipt';
          rImg.style.cssText = 'max-height:90px;max-width:160px;border-radius:4px;border:1px solid #555;margin-top:4px;';
          infoDiv.append(rImg);
        }
        payBox.append(infoDiv);
        card.append(payBox);
      } else if (isHost && c.hostVnd && st === 'ReservedForPayment') {
        const hv = c.hostVnd;
        const payBox = document.createElement('div');
        payBox.style.cssText = 'display:flex;gap:10px;align-items:center;flex-wrap:wrap;margin:6px 0;padding:6px 8px;border:1px dashed #6b5528;border-radius:5px;background:#171820;font-size:12px;';
        if (hv.hostBankBin && hv.hostBankAccountNumber) {
          const qrPayload = buildVietQrPayload({
            bin: hv.hostBankBin,
            account: hv.hostBankAccountNumber,
            accountName: hv.hostBankAccountName,
            amount: c.priceAmount,
            message: hv.paymentReference,
          });
          const img = document.createElement('img');
          img.src = renderVietQrSvgDataUrl(qrPayload);
          img.alt = 'Host VietQR';
          img.style.cssText = 'width:110px;height:110px;border-radius:4px;background:#fff;padding:4px;';
          payBox.append(img);
        }
        const infoDiv = document.createElement('div');
        infoDiv.textContent = `${this.t('Host Bank', 'TK Chủ server')}: ${hv.hostBankName} ${hv.hostBankAccountNumber} (${hv.hostBankAccountName}) | ${this.t('Ref', 'ND')}: ${hv.paymentReference}`;
        infoDiv.append(this.createTransferTimeNote());
        payBox.append(infoDiv);
        card.append(payBox);
      }

      const footer = document.createElement('div');
      footer.style.cssText = 'display:flex;justify-content:space-between;align-items:center;gap:8px;flex-wrap:wrap;';
      const price = document.createElement('span');
      price.style.cssText = 'font-size:12px;color:#b7f5d0;';
      price.textContent = isDirect
        ? `${this.t('Price', 'Giá')}: ${c.priceAmount.toLocaleString()} VND | ${this.t('Service Fee', 'Phí DV')}: ${c.buyerTotalDebit} ${currencyLabel(c.priceCurrency)}${(c.directVnd?.sellerBondCoins ?? 0) > 0 ? ` | ${this.t('Bond', 'Cọc')}: ${c.directVnd?.sellerBondCoins}` : ''}`
        : isHost
          ? `${this.t('Price', 'Giá')}: ${c.priceAmount.toLocaleString()} VND | ${this.t('Host Fee', 'Phí hệ thống')}: ${(c.hostVnd?.hostFeeVnd ?? 0).toLocaleString()} VND`
          : `${this.t('Price', 'Giá')}: ${c.priceAmount.toLocaleString()} ${cur} | ${this.t('Buyer pays', 'Người mua trả')}: ${c.buyerTotalDebit.toLocaleString()} ${cur} (${this.t('fee', 'phí')} ${c.feeAmount.toLocaleString()})`;

      const btns = document.createElement('div');
      btns.style.cssText = 'display:flex;gap:6px;flex-wrap:wrap;align-items:center;';
      const isMine = !!c.sellerLogin && !!s.accountLogin && c.sellerLogin.toLowerCase() === s.accountLogin.toLowerCase();
      if (isHost) {
        if (isMine && st === 'Open') {
          const cancelBtn = document.createElement('button');
          cancelBtn.type = 'button';
          cancelBtn.className = 'hnmo-btn';
          cancelBtn.textContent = this.t('Cancel Contract', 'Hủy hợp đồng');
          cancelBtn.style.cssText = 'padding:4px 10px;border-radius:4px;border:1px solid #b44;background:#441818;color:#ffd0d0;cursor:pointer;font:inherit;';
          cancelBtn.addEventListener('click', () => this.sendAction(3, { contractId: c.contractId }));
          btns.append(cancelBtn);
        } else if (!isMine && st === 'Open') {
          const resBtn = document.createElement('button');
          resBtn.type = 'button';
          resBtn.className = 'hnmo-btn';
          resBtn.textContent = this.t('Buy via Host VietQR', 'Mua qua VietQR Chủ');
          resBtn.style.cssText = 'padding:4px 10px;border-radius:4px;border:1px solid #358856;background:#194d2f;color:#e6fff0;cursor:pointer;font:inherit;font-weight:600;';
          resBtn.addEventListener('click', () => this.sendAction(12, { contractId: c.contractId, pin: this.pinInput }));
          btns.append(resBtn);
        } else if (st === 'ReservedForPayment') {
          btns.append(this.createDisputeControl(c.contractId, 'Host VND dispute', 'Dispute', 'Khiếu nại'));
        }
      } else if (isDirect) {
        if (isMine && st === 'Open') {
          const cancelBtn = document.createElement('button');
          cancelBtn.type = 'button';
          cancelBtn.className = 'hnmo-btn';
          cancelBtn.textContent = this.t('Cancel Contract', 'Hủy hợp đồng');
          cancelBtn.style.cssText = 'padding:4px 10px;border-radius:4px;border:1px solid #b44;background:#441818;color:#ffd0d0;cursor:pointer;font:inherit;';
          cancelBtn.addEventListener('click', () => this.sendAction(3, { contractId: c.contractId }));
          btns.append(cancelBtn);
        } else if (!isMine && st === 'Open') {
          const resBtn = document.createElement('button');
          resBtn.type = 'button';
          resBtn.className = 'hnmo-btn';
          resBtn.textContent = this.t('Accept & Show Seller VietQR', 'Nhận & Xem VietQR người bán');
          resBtn.style.cssText = 'padding:4px 10px;border-radius:4px;border:1px solid #358856;background:#194d2f;color:#e6fff0;cursor:pointer;font:inherit;font-weight:600;';
          resBtn.addEventListener('click', () => this.sendAction(6, { contractId: c.contractId, pin: this.pinInput }));
          btns.append(resBtn);
        } else if (!isMine && st === 'ReservedForPayment') {
          const extBtn = document.createElement('button');
          extBtn.type = 'button';
          extBtn.className = 'hnmo-btn';
          extBtn.disabled = !!c.directVnd?.extendedOnce;
          extBtn.textContent = this.t('Extend Once', 'Gia hạn 1 lần');
          extBtn.style.cssText = 'padding:4px 8px;border-radius:4px;border:1px solid #888;background:#1b2030;color:#fff;cursor:pointer;font:inherit;';
          extBtn.addEventListener('click', () => this.sendAction(7, { contractId: c.contractId }));

          const fileInp = document.createElement('input');
          fileInp.type = 'file';
          fileInp.accept = 'image/png,image/jpeg,image/webp';
          fileInp.title = this.t('Optional transfer receipt image (PNG/JPG/WEBP)', 'Ảnh biên lai chuyển khoản (tùy chọn)');
          fileInp.style.cssText = 'max-width:155px;font-size:11px;';
          fileInp.addEventListener('change', () => {
            const file = fileInp.files?.[0];
            if (!file) return;
            const maxBytes = s.directVndMaxReceiptBytes ?? 524288;
            if (file.size > maxBytes) {
              this.options.message(this.t('Receipt image exceeds size limit.', 'Ảnh biên lai vượt quá dung lượng cho phép.'));
              fileInp.value = '';
              return;
            }
            const reader = new FileReader();
            reader.onload = () => {
              const res = typeof reader.result === 'string' ? reader.result : '';
              this.pendingReceiptMime = file.type;
              this.pendingReceiptBase64 = res;
            };
            reader.readAsDataURL(file);
          });

          const paidBtn = document.createElement('button');
          paidBtn.type = 'button';
          paidBtn.className = 'hnmo-btn';
          paidBtn.textContent = this.t("I've Paid", 'Tôi đã chuyển khoản');
          paidBtn.style.cssText = 'padding:4px 10px;border-radius:4px;border:1px solid #358856;background:#194d2f;color:#e6fff0;cursor:pointer;font:inherit;font-weight:600;';
          paidBtn.addEventListener('click', () => {
            this.sendAction(8, {
              contractId: c.contractId,
              receiptMime: this.pendingReceiptMime,
              receiptBase64: this.pendingReceiptBase64,
            });
          });
          btns.append(extBtn, fileInp, paidBtn);
        } else if (isMine && (st === 'ReservedForPayment' || st === 'BuyerMarkedPaid')) {
          const confirmBtn = document.createElement('button');
          confirmBtn.type = 'button';
          confirmBtn.className = 'hnmo-btn';
          confirmBtn.textContent = this.t('Money Received — Release', 'Đã nhận tiền — Giao đồ');
          confirmBtn.style.cssText = 'padding:4px 10px;border-radius:4px;border:1px solid #358856;background:#194d2f;color:#e6fff0;cursor:pointer;font:inherit;font-weight:600;';
          confirmBtn.addEventListener('click', () => this.sendAction(9, { contractId: c.contractId }));
          btns.append(confirmBtn);
        }

        if (st === 'ReservedForPayment' || st === 'BuyerMarkedPaid') {
          btns.append(this.createDisputeControl(c.contractId, 'Participant dispute', 'Dispute', 'Tranh chấp'));
        }
      } else if (isMine) {
        const cancelBtn = document.createElement('button');
        cancelBtn.type = 'button';
        cancelBtn.className = 'hnmo-btn';
        cancelBtn.textContent = this.t('Cancel Contract', 'Hủy hợp đồng');
        cancelBtn.title = this.t('Cancel this open contract and reclaim escrowed goods', 'Hủy hợp đồng để nhận lại đồ');
        cancelBtn.disabled = this.actionInFlight || c.frozenByAdmin || st === 'Frozen';
        cancelBtn.style.cssText = 'padding:4px 10px;border-radius:4px;border:1px solid #b44;background:#441818;color:#ffd0d0;cursor:pointer;font:inherit;';
        cancelBtn.addEventListener('click', () => this.sendAction(3, { contractId: c.contractId }));
        btns.append(cancelBtn);
      } else {
        const buyBtn = document.createElement('button');
        buyBtn.type = 'button';
        buyBtn.className = 'hnmo-btn';
        buyBtn.textContent = this.t('Accept & Pay', 'Chấp nhận & Trả');
        buyBtn.title = this.t('Pay asking price + fee share and receive contract goods atomically', 'Thanh toán giá hợp đồng và nhận đồ ngay');
        buyBtn.disabled = this.actionInFlight || c.frozenByAdmin || st === 'Frozen';
        buyBtn.style.cssText = 'padding:4px 10px;border-radius:4px;border:1px solid #358856;background:#194d2f;color:#e6fff0;cursor:pointer;font:inherit;font-weight:600;';
        buyBtn.addEventListener('click', () => {
          this.sendAction(2, {
            contractId: c.contractId,
            confirmHighValue: this.confirmHighValue,
            pin: this.pinInput,
          });
        });
        btns.append(buyBtn);
      }

      footer.append(price, btns);
      card.append(footer);
      root.append(card);
    }
  }

  private renderCreateTab(root: HTMLElement, s: EscrowStatePayload): void {
    const form = document.createElement('div');
    form.style.cssText = 'display:grid;gap:8px;';

    if (s.directVndEnabled || s.hostVndEnabled) {
      const modeRow = document.createElement('div');
      modeRow.style.cssText = 'display:flex;gap:8px;align-items:center;flex-wrap:wrap;';
      const mBtn = (mode: 'InGame' | 'DirectVnd' | 'HostVnd', en: string, vi: string) => {
        const b = document.createElement('button');
        b.type = 'button';
        b.className = 'hnmo-btn';
        b.textContent = this.t(en, vi);
        b.style.cssText = `padding:3px 10px;border-radius:4px;border:1px solid #6b5528;cursor:pointer;font:inherit;background:${this.createMode === mode ? '#8a6a30' : '#181c2b'};color:${this.createMode === mode ? '#111' : '#fff'};font-weight:${this.createMode === mode ? '700' : '400'};`;
        b.addEventListener('click', () => { this.createMode = mode; this.render(); });
        return b;
      };
      modeRow.append(mBtn('InGame', 'In-Game Currencies', 'Tiền tệ trong game'));
      if (s.directVndEnabled) modeRow.append(mBtn('DirectVnd', 'Direct P2P (VND VietQR)', 'VND P2P trực tiếp'));
      if (s.hostVndEnabled) modeRow.append(mBtn('HostVnd', 'Host-Mediated (VND)', 'VND qua chủ server'));
      form.append(modeRow);
    } else {
      this.createMode = 'InGame';
    }

    const bagHeader = document.createElement('div');
    bagHeader.style.cssText = 'font-size:12px;font-weight:600;color:#f1cf7a;';
    bagHeader.textContent = this.t('1. Select bag items to escrow (optional):', '1. Chọn vật phẩm trong túi để ký gửi (tùy chọn):');
    form.append(bagHeader);

    const bagGrid = document.createElement('div');
    bagGrid.style.cssText = 'display:flex;flex-wrap:wrap;gap:6px;max-height:110px;overflow-y:auto;padding:6px;border:1px solid #333;border-radius:5px;background:#0e111b;';
    if (!s.bagItems || s.bagItems.length === 0) {
      bagGrid.textContent = this.t('No bag items available.', 'Không có vật phẩm nào trong túi.');
    } else {
      for (const item of s.bagItems) {
        const lbl = document.createElement('label');
        lbl.style.cssText = 'display:flex;align-items:center;gap:4px;padding:3px 7px;border:1px solid #444;border-radius:4px;font-size:12px;cursor:pointer;background:#191e2e;';
        const cb = document.createElement('input');
        cb.type = 'checkbox';
        cb.checked = this.selectedSlots.has(item.slot);
        cb.addEventListener('change', () => {
          if (cb.checked) this.selectedSlots.add(item.slot);
          else this.selectedSlots.delete(item.slot);
        });
        lbl.append(cb, document.createTextNode(`${this.t(item.nameEn, item.nameVi)} +${item.level}`));
        bagGrid.append(lbl);
      }
    }
    form.append(bagGrid);

    const row2 = document.createElement('div');
    row2.style.cssText = 'display:grid;grid-template-columns:repeat(auto-fit,minmax(160px,1fr));gap:8px;';

    const zenWrap = this.labeledInput(
      this.t('Escrow Zen', 'Zen ký gửi'),
      this.escrowedZenInput,
      'number',
      (v) => { this.escrowedZenInput = v; },
      this.t('Optional Zen placed into escrow', 'Số Zen đưa vào ký gửi'),
    );

    const jewelWrap = document.createElement('div');
    const jLbl = document.createElement('div');
    jLbl.style.cssText = 'font-size:11px;color:#ccc;margin-bottom:2px;';
    jLbl.textContent = this.t('Escrow Jewel Bank', 'Ngọc từ Ngân hàng');
    const jRow = document.createElement('div');
    jRow.style.cssText = 'display:flex;gap:4px;';
    const jSel = document.createElement('select');
    jSel.style.cssText = 'flex:1;padding:4px;border-radius:4px;border:1px solid #444;background:#10131e;color:#fff;';
    for (const k of ['JewelBless', 'JewelSoul', 'JewelChaos', 'JewelCreation', 'JewelLife']) {
      const opt = document.createElement('option');
      opt.value = k;
      const bal = s.jewelBalances?.[k] ?? 0;
      opt.textContent = `${k} (${bal})`;
      opt.selected = this.escrowedJewelKey === k;
      jSel.append(opt);
    }
    jSel.addEventListener('change', () => { this.escrowedJewelKey = jSel.value; });
    const jQty = document.createElement('input');
    jQty.type = 'number';
    jQty.min = '0';
    jQty.value = this.escrowedJewelQtyInput;
    jQty.style.cssText = 'width:68px;padding:4px;border-radius:4px;border:1px solid #444;background:#10131e;color:#fff;';
    jQty.addEventListener('input', () => { this.escrowedJewelQtyInput = jQty.value; });
    jRow.append(jSel, jQty);
    jewelWrap.append(jLbl, jRow);

    const targetWrap = this.labeledInput(
      this.t('Target Buyer (blank = Open)', 'Người mua chỉ định (trống = Mở)'),
      this.targetPrefill,
      'text',
      (v) => { this.targetPrefill = v; },
      this.t('Optional account login or character name', 'Tên tài khoản hoặc nhân vật người mua'),
    );

    row2.append(zenWrap, jewelWrap, targetWrap);
    form.append(row2);

    const row3 = document.createElement('div');
    row3.style.cssText = 'display:grid;grid-template-columns:repeat(auto-fit,minmax(140px,1fr));gap:8px;align-items:end;';

    if (this.createMode === 'DirectVnd' || this.createMode === 'HostVnd') {
      const vndWrap = this.labeledInput(
        this.t('Asking Price (VND)', 'Giá bán (VNĐ)'),
        this.priceAmountInput,
        'number',
        (v) => { this.priceAmountInput = v; },
        this.t('VND price for this contract', 'Số tiền VNĐ của hợp đồng'),
      );
      row3.append(vndWrap);
      if (this.createMode === 'DirectVnd') {
        const bondWrap = this.labeledInput(
          this.t(`Seller Bond (${currencyLabel(s.directVndServiceFeeCurrency ?? 'WCoinC')})`, `Cọc người bán (${currencyLabel(s.directVndServiceFeeCurrency ?? 'WCoinC')})`),
          this.sellerBondInput,
          'number',
          (v) => { this.sellerBondInput = v; },
          this.t('Optional coin bond forfeited if buyer wins dispute', 'Tiền cọc tự chọn (mất nếu thua tranh chấp)'),
        );
        row3.append(bondWrap);
      }
    } else {
      const curWrap = document.createElement('div');
      const cLbl = document.createElement('div');
      cLbl.style.cssText = 'font-size:11px;color:#ccc;margin-bottom:2px;';
      cLbl.textContent = this.t('Asking Currency', 'Loại tiền yêu cầu');
      const cSel = document.createElement('select');
      cSel.style.cssText = 'width:100%;padding:5px;border-radius:4px;border:1px solid #444;background:#10131e;color:#fff;';
      for (const c of s.allowedCurrencies ?? ['WCoinC', 'Zen']) {
        const opt = document.createElement('option');
        opt.value = c;
        opt.textContent = currencyLabel(c);
        opt.selected = this.priceCurrency === c;
        cSel.append(opt);
      }
      cSel.addEventListener('change', () => { this.priceCurrency = cSel.value; this.render(); });
      curWrap.append(cLbl, cSel);

      const amtWrap = this.labeledInput(
        this.t('Asking Amount', 'Số tiền yêu cầu'),
        this.priceAmountInput,
        'number',
        (v) => { this.priceAmountInput = v; },
        this.t('Contract price paid by buyer', 'Giá người mua cần trả'),
      );
      row3.append(curWrap, amtWrap);
    }

    const dlWrap = this.labeledInput(
      this.t('Deadline (hours)', 'Hạn hợp đồng (giờ)'),
      this.deadlineHoursInput,
      'number',
      (v) => { this.deadlineHoursInput = v; },
      this.t('Hours before unaccepted contract auto-returns', 'Số giờ tự hoàn hàng nếu chưa có người nhận'),
    );

    row3.append(dlWrap);

    if (s.requiresPin) {
      const pinWrap = this.labeledInput(
        this.t('2nd Password (PIN)', 'Mật khẩu cấp 2'),
        this.pinInput,
        'password',
        (v) => { this.pinInput = v; },
        this.t('4-digit account safety PIN', 'Mật khẩu cấp 2 gồm 4 chữ số'),
      );
      row3.append(pinWrap);
    }
    form.append(row3);

    if (this.createMode === 'DirectVnd' || this.createMode === 'HostVnd') {
      const bankRow = document.createElement('div');
      bankRow.style.cssText = 'display:grid;grid-template-columns:repeat(auto-fit,minmax(140px,1fr));gap:8px;align-items:end;padding:6px;border:1px solid #353024;border-radius:5px;';
      const bankSelWrap = document.createElement('div');
      const bLbl = document.createElement('div');
      bLbl.style.cssText = 'font-size:11px;color:#ccc;margin-bottom:2px;';
      bLbl.textContent = this.t('Seller Bank (hidden until accepted)', 'Ngân hàng (ẩn tới khi chốt)');
      const bSel = document.createElement('select');
      bSel.style.cssText = 'width:100%;padding:5px;border-radius:4px;border:1px solid #444;background:#10131e;color:#fff;';
      for (const b of BANK_PRESETS) {
        const opt = document.createElement('option');
        opt.value = b.bin;
        opt.textContent = `${b.name} (${b.bin})`;
        opt.selected = this.bankBin === b.bin;
        bSel.append(opt);
      }
      bSel.addEventListener('change', () => {
        this.bankBin = bSel.value;
        this.bankName = BANK_PRESETS.find((x) => x.bin === bSel.value)?.name ?? 'Bank';
      });
      bankSelWrap.append(bLbl, bSel);

      const acctWrap = this.labeledInput(
        this.t('Account Number', 'Số tài khoản'),
        this.bankAccountNumber,
        'text',
        (v) => { this.bankAccountNumber = v; },
        this.t('Hidden from buyer until they accept the contract', 'Chỉ hiện cho người mua sau khi họ nhấn nhận hợp đồng'),
      );
      const nameWrap = this.labeledInput(
        this.t('Account Holder', 'Tên chủ TK'),
        this.bankAccountName,
        'text',
        (v) => { this.bankAccountName = v; },
        this.t('Bank account holder name', 'Tên chủ tài khoản ngân hàng'),
      );
      const whWrap = this.labeledInput(
        this.t('Webhook Secret (optional)', 'Khóa Webhook HMAC (tùy chọn)'),
        this.webhookSecretInput,
        'password',
        (v) => { this.webhookSecretInput = v; },
        this.t('Optional HMAC-SHA256 secret for automatic confirmation webhook', 'Khóa bí mật HMAC để tự động nhả đồ qua webhook'),
      );
      bankRow.append(bankSelWrap, acctWrap, nameWrap);
      if (this.createMode === 'DirectVnd') bankRow.append(whWrap);
      form.append(bankRow);
    }

    const feePreview = computeEscrowFee(
      Math.max(0, Number.parseInt(this.priceAmountInput || '0', 10) || 0),
      s.feePercent,
      s.minFee,
      s.maxFee,
      s.feePayer,
    );
    const feeBox = document.createElement('div');
    feeBox.style.cssText = 'font-size:12px;color:#f1cf7a;padding:6px 8px;border:1px dashed #6b5528;border-radius:5px;background:#151412;';
    feeBox.textContent = this.t(
      `Fee (${s.feePercent}%, paid by ${s.feePayer}): ${feePreview.totalFee.toLocaleString()} ${currencyLabel(this.priceCurrency)} | Buyer pays: ${feePreview.buyerTotalDebit.toLocaleString()} | You receive: ${feePreview.netSellerProceeds.toLocaleString()}`,
      `Phí (${s.feePercent}%, bên trả: ${s.feePayer}): ${feePreview.totalFee.toLocaleString()} ${currencyLabel(this.priceCurrency)} | Người mua trả: ${feePreview.buyerTotalDebit.toLocaleString()} | Thực nhận: ${feePreview.netSellerProceeds.toLocaleString()}`,
    );
    form.append(feeBox);

    const bottomRow = document.createElement('div');
    bottomRow.style.cssText = 'display:flex;justify-content:space-between;align-items:center;gap:8px;flex-wrap:wrap;';
    const hvLabel = document.createElement('label');
    hvLabel.style.cssText = 'display:flex;align-items:center;gap:5px;font-size:12px;cursor:pointer;';
    const hvCb = document.createElement('input');
    hvCb.type = 'checkbox';
    hvCb.checked = this.confirmHighValue;
    hvCb.addEventListener('change', () => { this.confirmHighValue = hvCb.checked; });
    hvLabel.append(hvCb, document.createTextNode(this.t('Confirm high-value escrow contract', 'Xác nhận hợp đồng giá trị cao')));

    const submit = document.createElement('button');
    submit.type = 'button';
    submit.className = 'hnmo-btn';
    submit.textContent = this.t('Lock Goods & Create Contract', 'Khóa đồ & Tạo hợp đồng');
    submit.title = this.t('Move selected goods atomically into escrow', 'Chuyển đồ vào trạng thái ký gửi nguyên tử');
    submit.disabled = this.actionInFlight;
    submit.style.cssText = 'padding:6px 14px;border-radius:5px;border:1px solid #c9a24a;background:#8a6a30;color:#111;font-weight:700;cursor:pointer;font:inherit;';
    submit.addEventListener('click', () => {
      if (this.createMode === 'DirectVnd' || this.createMode === 'HostVnd') {
        this.sendAction(this.createMode === 'HostVnd' ? 11 : 5, {
          slots: [...this.selectedSlots],
          escrowedZen: Math.max(0, Number.parseInt(this.escrowedZenInput || '0', 10) || 0),
          escrowedJewelKey: this.escrowedJewelKey,
          escrowedJewelQty: Math.max(0, Number.parseInt(this.escrowedJewelQtyInput || '0', 10) || 0),
          targetBuyer: this.targetPrefill.trim(),
          priceAmount: Math.max(0, Number.parseInt(this.priceAmountInput || '0', 10) || 0),
          deadlineHours: Math.max(1, Number.parseInt(this.deadlineHoursInput || '24', 10) || 24),
          confirmHighValue: this.confirmHighValue,
          pin: this.pinInput,
          bankBin: this.bankBin,
          bankName: this.bankName,
          bankAccountNumber: this.bankAccountNumber.trim(),
          bankAccountName: this.bankAccountName.trim(),
          sellerBondCoins: Math.max(0, Number.parseInt(this.sellerBondInput || '0', 10) || 0),
          webhookSecret: this.webhookSecretInput,
        });
        return;
      }
      this.sendAction(1, {
        slots: [...this.selectedSlots],
        escrowedZen: Math.max(0, Number.parseInt(this.escrowedZenInput || '0', 10) || 0),
        escrowedJewelKey: this.escrowedJewelKey,
        escrowedJewelQty: Math.max(0, Number.parseInt(this.escrowedJewelQtyInput || '0', 10) || 0),
        targetBuyer: this.targetPrefill.trim(),
        priceCurrency: this.priceCurrency,
        priceAmount: Math.max(0, Number.parseInt(this.priceAmountInput || '0', 10) || 0),
        deadlineHours: Math.max(1, Number.parseInt(this.deadlineHoursInput || '24', 10) || 24),
        confirmHighValue: this.confirmHighValue,
        pin: this.pinInput,
      });
    });

    bottomRow.append(hvLabel, submit);
    form.append(bottomRow);
    root.append(form);
  }

  private renderHistoryTab(root: HTMLElement, s: EscrowStatePayload): void {
    const owedHdr = document.createElement('div');
    owedHdr.style.cssText = 'display:flex;justify-content:space-between;align-items:center;margin-bottom:6px;';
    const owedTitle = document.createElement('strong');
    owedTitle.style.color = '#f1cf7a';
    owedTitle.textContent = `${this.t('Owed Deliveries', 'Quà chờ nhận')} (${s.owedDeliveries?.length ?? 0})`;
    const claimBtn = document.createElement('button');
    claimBtn.type = 'button';
    claimBtn.className = 'hnmo-btn';
    claimBtn.textContent = this.t('Claim All Owed', 'Nhận tất cả');
    claimBtn.title = this.t('Deliver owed items, Zen, and jewels into your bag / Jewel Bank', 'Nhận lại đồ, Zen và Ngọc vào túi/ngân hàng');
    claimBtn.disabled = this.actionInFlight || !s.owedDeliveries || s.owedDeliveries.length === 0;
    claimBtn.style.cssText = 'padding:4px 10px;border-radius:4px;border:1px solid #358856;background:#194d2f;color:#e6fff0;cursor:pointer;font:inherit;';
    claimBtn.addEventListener('click', () => this.sendAction(4, {}));
    owedHdr.append(owedTitle, claimBtn);
    root.append(owedHdr);

    if (s.owedDeliveries && s.owedDeliveries.length > 0) {
      for (const o of s.owedDeliveries) {
        const line = document.createElement('div');
        line.style.cssText = 'font-size:12px;padding:5px 8px;border:1px solid #2e4a38;border-radius:4px;margin-bottom:4px;background:#111d17;';
        line.textContent = `${this.t(o.reasonEn, o.reasonVi)} — ${o.items.length} item(s), ${o.zen.toLocaleString()} Zen, ${o.jewels.reduce((n, j) => n + j.quantity, 0)} jewel(s)`;
        root.append(line);
      }
    }

    if (s.tradeCreditEnabled && s.tradeCreditAccount) {
      const tc = s.tradeCreditAccount;
      const tcBox = document.createElement('div');
      tcBox.style.cssText = 'border:1px solid #6b5528;border-radius:6px;padding:8px 10px;margin:8px 0;background:#161926;display:grid;gap:6px;';
      const tcTitle = document.createElement('strong');
      tcTitle.style.color = '#f1cf7a';
      tcTitle.textContent = this.t(
        `Trade Credit Wallet — Spendable: ${tc.spendableUnits} (Eligible Cash-Out after ${s.tradeCreditHoldHours ?? 72}h: ${tc.eligibleCashOutUnits}, Pending: ${tc.lockedCashOutUnits})`,
        `Ví Tín Dụng — Khả dụng: ${tc.spendableUnits} (Được rút sau ${s.tradeCreditHoldHours ?? 72}h: ${tc.eligibleCashOutUnits}, Chờ chi: ${tc.lockedCashOutUnits})`,
      );
      tcBox.append(tcTitle);

      if (!tc.bankLocked) {
        const bRow = document.createElement('div');
        bRow.style.cssText = 'display:grid;grid-template-columns:repeat(auto-fit,minmax(120px,1fr));gap:6px;align-items:end;';
        const bAcct = this.labeledInput(this.t('Verified Bank Acct (locked once saved)', 'STK nhận rút tiền (khóa cố định)'), this.bankAccountNumber, 'text', (v) => { this.bankAccountNumber = v; }, '');
        const bName = this.labeledInput(this.t('Account Holder', 'Tên chủ TK'), this.bankAccountName, 'text', (v) => { this.bankAccountName = v; }, '');
        const saveBankBtn = document.createElement('button');
        saveBankBtn.type = 'button';
        saveBankBtn.className = 'hnmo-btn';
        saveBankBtn.textContent = this.t('Verify & Lock Bank', 'Lưu & Khóa Ngân hàng');
        saveBankBtn.style.cssText = 'padding:5px 10px;border-radius:4px;border:1px solid #8a6a30;background:#2e2412;color:#f1cf7a;cursor:pointer;font:inherit;';
        saveBankBtn.addEventListener('click', () => {
          this.sendAction(13, {
            bankBin: this.bankBin,
            bankName: this.bankName,
            bankAccountNumber: this.bankAccountNumber.trim(),
            bankAccountName: this.bankAccountName.trim(),
          });
        });
        bRow.append(bAcct, bName, saveBankBtn);
        tcBox.append(bRow);
      } else {
        const bLocked = document.createElement('div');
        bLocked.style.cssText = 'font-size:12px;color:#b7f5d0;';
        bLocked.textContent = `${this.t('Verified Bank (Locked)', 'Ngân hàng đã khóa')}: ${tc.verifiedBankName} ${tc.verifiedBankAccountNumber} — ${tc.verifiedBankAccountName}`;
        tcBox.append(bLocked);
      }

      const actRow = document.createElement('div');
      actRow.style.cssText = 'display:flex;gap:8px;align-items:center;flex-wrap:wrap;';
      const amtIn = document.createElement('input');
      amtIn.type = 'number';
      amtIn.min = '1';
      amtIn.value = this.tcUnitsInput;
      amtIn.style.cssText = 'width:90px;padding:4px 6px;border-radius:4px;border:1px solid #444;background:#10131e;color:#fff;';
      amtIn.addEventListener('input', () => { this.tcUnitsInput = amtIn.value; });

      const convBtn = document.createElement('button');
      convBtn.type = 'button';
      convBtn.className = 'hnmo-btn';
      convBtn.textContent = this.t(`Convert to ${coinName('WCoinC')} (1->${s.tradeCreditToCoinRate ?? 1})`, `Đổi sang ${coinName('WCoinC')} (1->${s.tradeCreditToCoinRate ?? 1})`);
      convBtn.style.cssText = 'padding:4px 10px;border-radius:4px;border:1px solid #4895ef;background:#172236;color:#cde4ff;cursor:pointer;font:inherit;';
      convBtn.addEventListener('click', () => this.sendAction(14, { units: Math.max(1, Number.parseInt(this.tcUnitsInput || '0', 10) || 0), pin: this.pinInput }));

      const cashBtn = document.createElement('button');
      cashBtn.type = 'button';
      cashBtn.className = 'hnmo-btn';
      cashBtn.textContent = this.t('Cash Out Proceeds (VND)', 'Rút tiền bán đồ (VNĐ)');
      cashBtn.style.cssText = 'padding:4px 10px;border-radius:4px;border:1px solid #358856;background:#194d2f;color:#e6fff0;cursor:pointer;font:inherit;';
      cashBtn.addEventListener('click', () => this.sendAction(15, { units: Math.max(1, Number.parseInt(this.tcUnitsInput || '0', 10) || 0), pin: this.pinInput }));

      actRow.append(amtIn, convBtn, cashBtn);
      tcBox.append(actRow);

      if (s.tradeCreditCashOuts && s.tradeCreditCashOuts.length > 0) {
        const coHdr = document.createElement('div');
        coHdr.style.cssText = 'font-size:11px;color:#cde4ff;font-weight:700;margin-top:4px;';
        coHdr.textContent = this.t('Cash-Out Requests', 'Yêu cầu rút tiền');
        tcBox.append(coHdr);
        for (const req of s.tradeCreditCashOuts.slice(0, 5)) {
          const rLine = document.createElement('div');
          rLine.style.cssText = 'font-size:11px;color:#d6dce8;';
          rLine.textContent = `${req.requestId} [${req.status}] — ${req.netUnits} u (${req.netVnd.toLocaleString()} VND) · ${req.createdAtSydney || req.createdAtUtc}${req.payoutReference ? ` (${req.payoutReference})` : ''}`;
          tcBox.append(rLine);
        }
      }

      if (s.tradeCreditLedger && s.tradeCreditLedger.length > 0) {
        const lgHdr = document.createElement('div');
        lgHdr.style.cssText = 'font-size:11px;color:#f1cf7a;font-weight:700;margin-top:4px;';
        lgHdr.textContent = this.t('Recent Trade Credit Activity', 'Lịch sử Ví Tín Dụng gần đây');
        tcBox.append(lgHdr);
        for (const entry of s.tradeCreditLedger.slice(0, 8)) {
          const lLine = document.createElement('div');
          lLine.style.cssText = 'font-size:11px;color:#c2c9d6;';
          const sign = entry.units > 0 ? `+${entry.units}` : String(entry.units);
          lLine.textContent = `${entry.kind} (${sign} u) — ${entry.note || entry.reference || entry.entryId} · ${entry.timestampSydney || entry.timestampUtc}`;
          tcBox.append(lLine);
        }
      }

      root.append(tcBox);
    }

    const histTitle = document.createElement('strong');
    histTitle.style.cssText = 'display:block;color:#f1cf7a;margin:10px 0 6px;';
    histTitle.textContent = this.t('Recent Closed Contracts', 'Lịch sử hợp đồng gần đây');
    root.append(histTitle);

    if (!s.historyContracts || s.historyContracts.length === 0) {
      const empty = document.createElement('p');
      empty.style.color = '#9ca3af';
      empty.textContent = this.t('No completed or cancelled contracts yet.', 'Chưa có hợp đồng lịch sử.');
      root.append(empty);
      return;
    }

    for (const c of s.historyContracts) {
      const row = document.createElement('div');
      row.style.cssText = 'font-size:12px;padding:5px 8px;border:1px solid #333;border-radius:4px;margin-bottom:4px;background:#121622;';
      row.textContent = `${c.contractId} [${statusLabel(c.status)}] — ${c.sellerCharacter} -> ${c.acceptedByCharacter || c.targetBuyer || 'Open'} — ${c.priceAmount.toLocaleString()} ${currencyLabel(c.priceCurrency)}`;
      root.append(row);
    }
  }

  private lapsedReservationCard(r: EscrowLapsedReservationDto): HTMLElement {
    const card = document.createElement('div');
    card.className = 'hnmo-escrow-lapsed';
    card.style.cssText = 'border:1px solid #c97a2b;border-radius:6px;padding:8px 10px;margin-bottom:8px;background:#121622;font-size:12px;';
    const text = document.createElement('div');
    text.style.marginBottom = '4px';
    const price = r.priceAmount.toLocaleString();
    text.textContent = r.isNoted
      ? this.t(
        `${r.contractId} (${r.sellerCharacter}, ${price} VND): your dispute is noted, an admin will review it. Transfer text: ${r.paymentReference}`,
        `${r.contractId} (${r.sellerCharacter}, ${price} VND): đã ghi nhận tranh chấp của bạn, QTV sẽ xem xét. Nội dung chuyển khoản: ${r.paymentReference}`)
      : this.t(
        `Your time to pay ${r.contractId} (${r.sellerCharacter}, ${price} VND) is over. If you sent the money with the text ${r.paymentReference}, open a dispute before ${r.disputeUntilSydney}.`,
        `Đã hết thời gian trả tiền cho ${r.contractId} (${r.sellerCharacter}, ${price} VND). Nếu bạn đã chuyển tiền với nội dung ${r.paymentReference}, hãy mở tranh chấp trước ${r.disputeUntilSydney}.`);
    card.append(text);
    if (!r.isNoted) card.append(this.createDisputeControl(r.contractId, 'Money sent, reservation ended', 'Dispute', 'Tranh chấp'));
    return card;
  }

  /** After the deadline the reservation ends and somebody else can buy: only a transfer before it is safe. */
  private createTransferTimeNote(): HTMLElement {
    const note = document.createElement('div');
    note.className = 'escrow-transfer-note';
    note.style.color = '#f1cf7a';
    note.textContent = this.t(
      'A transfer is only safe while the payment time runs. Do not send money after it.',
      'Chỉ chuyển khoản khi còn thời hạn thanh toán. Hết hạn thì đừng chuyển tiền nữa.',
    );
    return note;
  }

  private createDisputeControl(contractId: string, fallbackReason: string, labelEn: string, labelVi: string): HTMLElement {
    const wrap = document.createElement('span');
    wrap.style.cssText = 'display:inline-flex;gap:4px;align-items:center;flex-wrap:wrap;';
    const reasonIn = document.createElement('input');
    reasonIn.type = 'text';
    reasonIn.maxLength = 140;
    reasonIn.value = this.disputeReasonInput;
    reasonIn.placeholder = this.t('Dispute reason (optional)', 'Lý do khiếu nại (tùy chọn)');
    reasonIn.title = this.t('Describe the issue before submitting a dispute', 'Nhập lý do trước khi gửi khiếu nại');
    reasonIn.style.cssText = 'min-width:140px;max-width:210px;padding:4px 7px;border-radius:4px;border:1px solid #8a6a30;background:#10131e;color:#fff;font-size:12px;';
    reasonIn.addEventListener('input', () => { this.disputeReasonInput = reasonIn.value; });

    const dispBtn = document.createElement('button');
    dispBtn.type = 'button';
    dispBtn.className = 'hnmo-btn';
    dispBtn.textContent = this.t(labelEn, labelVi);
    dispBtn.style.cssText = 'padding:4px 8px;border-radius:4px;border:1px solid #c97a2b;background:#3a2410;color:#ffe1b3;cursor:pointer;font:inherit;';
    dispBtn.addEventListener('click', () => {
      this.sendAction(10, { contractId, reason: this.disputeReasonInput.trim() || fallbackReason });
    });
    wrap.append(reasonIn, dispBtn);
    return wrap;
  }

  private labeledInput(
    label: string,
    value: string,
    type: string,
    onChange: (v: string) => void,
    tooltip: string,
  ): HTMLDivElement {
    const wrap = document.createElement('div');
    const lbl = document.createElement('div');
    lbl.style.cssText = 'font-size:11px;color:#ccc;margin-bottom:2px;';
    lbl.textContent = label;
    const inp = document.createElement('input');
    inp.type = type;
    inp.value = value;
    inp.title = tooltip;
    inp.style.cssText = 'width:100%;box-sizing:border-box;padding:5px 8px;border-radius:4px;border:1px solid #444;background:#10131e;color:#fff;';
    inp.addEventListener('input', () => onChange(inp.value));
    wrap.append(lbl, inp);
    return wrap;
  }
}
