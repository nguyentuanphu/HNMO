import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, '..');

class FakeDomNode {
  constructor(tag) {
    this.tagName = tag.toUpperCase();
    this.children = [];
    this.style = {};
    this.dataset = {};
    this.attributes = new Map();
    this.listeners = new Map();
    this.className = '';
    this.textContent = '';
    this.id = '';
    this.type = '';
    this.disabled = false;
    this.hidden = false;
    this.scope = '';
    this.href = '';
  }
  setAttribute(k, v) { this.attributes.set(k, String(v)); }
  getAttribute(k) { return this.attributes.get(k) ?? null; }
  append(...nodes) {
    for (const n of nodes) {
      this.children.push(typeof n === 'string' ? { tagName: '#text', textContent: n, children: [], attributes: new Map(), listeners: new Map() } : n);
    }
  }
  replaceChildren(...nodes) {
    this.children = [];
    this.append(...nodes);
  }
  addEventListener(type, fn) {
    if (!this.listeners.has(type)) this.listeners.set(type, []);
    this.listeners.get(type).push(fn);
  }
  async clickAsync() {
    for (const fn of this.listeners.get('click') ?? []) await fn({ target: this });
  }
  collectText() {
    let out = this.textContent ? [this.textContent] : [];
    for (const c of this.children) {
      if (typeof c.collectText === 'function') out = out.concat(c.collectText());
      else if (c.textContent) out.push(c.textContent);
    }
    return out.join(' ');
  }
  findAll(pred) {
    const out = [];
    const walk = (n) => {
      if (pred(n)) out.push(n);
      for (const c of n.children ?? []) walk(c);
    };
    walk(this);
    return out;
  }
}

function setupEnv() {
  const prevDoc = globalThis.document;
  const prevStorage = globalThis.localStorage;
  const storage = new Map();
  let storageReads = 0;
  let storageWrites = 0;
  globalThis.localStorage = {
    getItem: (k) => { storageReads++; return storage.has(k) ? storage.get(k) : null; },
    setItem: (k, v) => { storageWrites++; storage.set(k, String(v)); },
    removeItem: (k) => { storage.delete(k); },
  };
  globalThis.document = {
    createElement: (tag) => new FakeDomNode(tag),
  };
  return {
    storage,
    getStorageReads: () => storageReads,
    getStorageWrites: () => storageWrites,
    restore() {
      globalThis.document = prevDoc;
      globalThis.localStorage = prevStorage;
    },
  };
}

test('ESC-04: escrowAccount renders contracts, owedDeliveries, frozen badge, and cancels via request helper without ?season= or dark hex leaks', async () => {
  const env = setupEnv();
  try {
    const calls = [];
    const host = new FakeDomNode('div');
    const { mountEscrowContractsSection } = await import('../public/js/escrowAccount.js');
    const handle = mountEscrowContractsSection(host, {
      loginName: '',
      password: 'session',
      request: async (reqPath, body) => {
        calls.push({ reqPath, body });
        if (reqPath === '/portal/escrow/cancel') {
          return { result: 'Ok', messageEn: 'Cancelled contract.', messageVi: 'Đã hủy hợp đồng.' };
        }
        return {
          v: 1,
          enabled: true,
          reputation: { score: 98, completed: 4, cancelled: 1 },
          contracts: [
            { contractId: 'ESC-1', mode: 'DirectVnd', isSeller: true, buyerCharacter: 'KnightX', status: 'Open', priceCurrency: 'VND', priceAmount: 150000, feeAmount: 0, createdAtSydney: '2026-12-16', expiresAtSydney: '2026-12-17', frozenByAdmin: false },
            { contractId: 'ESC-2', mode: 'Coin', isSeller: false, sellerCharacter: 'ElfY', status: 'Frozen', priceCurrency: 'WCoinC', priceAmount: 500, feeAmount: 25, createdAtSydney: '2026-12-16', expiresAtSydney: '2026-12-17', frozenByAdmin: true },
          ],
          owedDeliveries: [
            { contractId: 'ESC-0', reasonEn: 'Seller payout returned', reasonVi: 'Hoàn tiền ký gửi', zen: 500000, itemCount: 2, jewelCount: 3 },
          ],
        };
      },
    });

    await handle.refresh();
    assert.equal(calls[0].reqPath, '/portal/escrow/account');
    const txt = host.collectText();
    assert.match(txt, /ESC-1/);
    assert.match(txt, /ESC-2/);
    assert.match(txt, /Frozen for check|ESC-0/);
    assert.match(txt, /500,000 Zen/);

    const cancelBtns = host.findAll((n) => n.tagName === 'BUTTON' && n.textContent === 'Cancel');
    assert.equal(cancelBtns.length, 1, 'only open non-frozen seller contract gets Cancel button');
    await cancelBtns[0].clickAsync();
    await new Promise((r) => setTimeout(r, 15));
    assert.ok(calls.some((c) => c.reqPath === '/portal/escrow/cancel' && c.body.contractId === 'ESC-1'));
    handle.destroy();

    const src = fs.readFileSync(path.join(webRoot, 'src/escrowAccount.ts'), 'utf8');
    assert.doesNotMatch(src, /#12151f|#f1cf7a|#172236/i);
    assert.doesNotMatch(src, /\?season=/);
  } finally {
    env.restore();
  }
});

test('Transaction History renders only server-backed Market & Jewel Bank tabs, dynamic host timezone headers, and never touches localStorage', async () => {
  const env = setupEnv();
  try {
    const { setHostTimeZone } = await import('../public/js/hostTimeZone.js');
    const historyMod = await import('../public/js/accountHistory.js');
    assert.equal(historyMod.readLocalGiftCodeRecords, undefined);
    assert.equal(historyMod.rememberLocalGiftCodeRecord, undefined);

    setHostTimeZone('Asia/Ho_Chi_Minh');
    const { AccountTransactionHistory } = historyMod;
    const calls = [];
    const widget = new AccountTransactionHistory({
      language: () => 'en',
      loginName: () => 'TestAcc',
      request: async (reqPath, body) => {
        calls.push({ reqPath, body });
        if (reqPath === '/portal/market/account') {
          return {
            v: 1,
            state: {
              enabled: true,
              pendingZen: 1200000,
              deliveries: [{ id: 'd1', nameEn: 'Jewel of Bless' }],
              listings: [{ id: 'L1', isMine: true, currency: 'Zen', price: 900000, expiresAt: Date.UTC(2026, 11, 17), item: { nameEn: 'Dragon Helm', level: 11 } }],
            },
          };
        }
        if (reqPath === '/portal/market/cancel') {
          return { v: 1 };
        }
        if (reqPath === '/portal/jewel-bank/account') {
          return {
            v: 1,
            state: {
              enabled: true,
              jewels: [{ key: 'bless', nameEn: 'Jewel of Bless', balance: 15, boundBalance: 2 }],
              pending: [{ id: 'p1', key: 'soul', quantity: 3 }],
            },
          };
        }
        throw new Error(`Unexpected portal route: ${reqPath}`);
      },
      accountHistory: () => [
        { id: 'm1', coinType: 'WCoinC', amount: -300, createdAt: '2026-12-16T05:00:00Z', pending: false, balanceChange: { action: 'MarketPurchase', otherCharacter: null } },
        { id: 'c1', coinType: 'WCoinC', amount: -200, createdAt: '2026-12-16T02:00:00Z', pending: false, balanceChange: { action: 'ClearMaster', otherCharacter: null } },
      ],
    });

    await widget.open('market');
    const tabButtons = widget.root.findAll((n) => n.tagName === 'BUTTON' && typeof n.dataset.historyTab === 'string');
    assert.deepEqual(tabButtons.map((b) => b.dataset.historyTab), ['market', 'jewels', 'ledger']);

    const marketTxt = widget.root.collectText();
    assert.match(marketTxt, /Dragon Helm \+11/);
    assert.match(marketTxt, /1,200,000/);
    assert.match(marketTxt, /Coin purchase/);
    const marketHeaders = widget.root.findAll((n) => n.tagName === 'TH').map((n) => n.textContent);
    assert.ok(marketHeaders.includes('Date (Asia/Ho_Chi_Minh)'), `expected host timezone header, got ${JSON.stringify(marketHeaders)}`);
    assert.ok(!marketHeaders.includes('Date (Sydney)'));

    const cancelBtn = widget.root.findAll((n) => n.tagName === 'BUTTON' && n.textContent === 'Cancel').pop();
    assert.ok(cancelBtn, 'expected Cancel button for active listing');
    await cancelBtn.clickAsync();

    setHostTimeZone('America/New_York');
    await widget.open('jewels');
    const jewelsTxt = widget.root.collectText();
    assert.match(jewelsTxt, /Jewel of Bless/);
    assert.match(jewelsTxt, /soul ×3/);
    assert.match(jewelsTxt, /Clear master skill points/);
    const jewelHeaders = widget.root.findAll((n) => n.tagName === 'TH').map((n) => n.textContent);
    assert.ok(jewelHeaders.includes('Date (America/New_York)'), `expected updated host timezone header, got ${JSON.stringify(jewelHeaders)}`);

    assert.deepEqual(calls.map((c) => c.reqPath), ['/portal/market/account', '/portal/market/cancel', '/portal/market/account', '/portal/jewel-bank/account']);
    assert.equal(env.getStorageReads(), 0);
    assert.equal(env.getStorageWrites(), 0);
  } finally {
    env.restore();
  }
});

test('Static hygiene: realm switch is hidden, unbacked history fields removed, and account.html untouched', () => {
  const historySrc = fs.readFileSync(path.join(webRoot, 'src/accountHistory.ts'), 'utf8');
  const pageSrc = fs.readFileSync(path.join(webRoot, 'src/accountPage.ts'), 'utf8');
  const textsSrc = fs.readFileSync(path.join(webRoot, 'src/accountPageTexts.ts'), 'utf8');
  const htmlSrc = fs.readFileSync(path.join(webRoot, 'public/account.html'), 'utf8');

  assert.doesNotMatch(historySrc, /Date \(Sydney\)|Thời gian \(Sydney\)/);
  assert.doesNotMatch(historySrc, /localStorage|hnmo\.giftcode\.recent|hnmo\.topup\.tickets/);
  assert.doesNotMatch(historySrc, /topups|giftcodes|marketHistory|jewelBankHistory|topUpHistory|giftCodeHistory|coinHistory/);
  assert.doesNotMatch(pageSrc, /accountCoinRealms|COIN_REALMS|loadRealmCoins|coinRealm|marketHistory|jewelBankHistory|topUpHistory|giftCodeHistory|coinHistory|\?season=/);
  assert.doesNotMatch(textsSrc, /coinRealmLabel|coinRealmS9Unavailable|coinRealmUnavailable|VietQR|Gift Code/);
  assert.doesNotMatch(htmlSrc, /hnmo\.giftcode\.recent/);
  assert.equal(fs.existsSync(path.join(webRoot, 'tests/e2e/account-coin-classic.spec.ts')), false);
});

test('Transaction History renders MarketStateWriter PascalCase item titles and levels cleanly in EN and VI', async () => {
  const env = setupEnv();
  try {
    const { AccountTransactionHistory } = await import('../public/js/accountHistory.js');
    let lang = 'en';
    const widget = new AccountTransactionHistory({
      language: () => lang,
      loginName: () => 'TestAcc',
      request: async (reqPath) => {
        if (reqPath === '/portal/market/account') {
          return {
            v: 1,
            state: {
              enabled: true,
              pendingZen: 0,
              deliveries: [{ Id: 'D-9', Reason: 'Purchased', NameEn: 'Jewel of Soul', NameVi: 'Ngọc Tâm Linh', Level: 0 }],
              listings: [{
                id: 'MKT-PASCAL-1',
                isMine: true,
                currency: 'Zen',
                price: 2500000,
                expiresAt: Date.UTC(2026, 11, 20),
                item: { Group: 0, Number: 19, NameEn: 'Sword of Archangel', NameVi: 'Kiếm Thiên Sứ', Level: 13 },
              }],
            },
          };
        }
        throw new Error(`Unexpected portal route: ${reqPath}`);
      },
      accountHistory: () => [],
    });

    await widget.open('market');
    const enTxt = widget.root.collectText();
    assert.match(enTxt, /Sword of Archangel \+13/);
    assert.doesNotMatch(enTxt, /MKT-PASCAL-1/);

    lang = 'vi';
    widget.refreshLanguage();
    const viTxt = widget.root.collectText();
    assert.match(viTxt, /Kiếm Thiên Sứ \+13/);
    assert.doesNotMatch(viTxt, /MKT-PASCAL-1/);
  } finally {
    env.restore();
  }
});

test('Transaction History ledger tab renders VIP, shop purchases, gifts, Coin trades, and reasons in EN/VI', async () => {
  const env = setupEnv();
  try {
    const { AccountTransactionHistory } = await import('../public/js/accountHistory.js');
    let lang = 'en';
    const entries = [
      { id: '1', coinType: 'WCoinC', amount: -500, reason: null, createdAt: '2026-12-17T08:00:00Z', pending: false, vipPurchase: { nameEn: 'Gold VIP', nameVi: 'VIP Vàng', days: 30 } },
      { id: '2', coinType: 'WCoinP', amount: 15, reason: null, createdAt: '2026-12-17T08:10:00Z', pending: false, vipDaily: { nameEn: 'Gold VIP', nameVi: 'VIP Vàng' } },
      { id: '3', coinType: 'WCoinC', amount: 0, reason: null, createdAt: '2026-12-17T08:20:00Z', pending: false, vipRemoved: true },
      { id: '4', coinType: 'GoblinPoints', amount: -120, reason: null, createdAt: '2026-12-17T08:30:00Z', pending: true, purchase: { nameEn: 'Panda Pet', nameVi: 'Thú Gấu Trúc', giftRecipient: 'ElfMate' } },
      { id: '5', coinType: 'WCoinC', amount: 200, reason: null, createdAt: '2026-12-17T08:40:00Z', pending: false, giftBox: { titleEn: 'Launch Reward', titleVi: 'Quà Khai Trương' } },
      { id: '6', coinType: 'WCoinC', amount: 750, reason: null, createdAt: '2026-12-17T08:50:00Z', pending: false, balanceChange: { action: 'Trade', otherCharacter: 'DKBoss' } },
      { id: '7', coinType: 'WCoinC', amount: -90, reason: null, createdAt: '2026-12-17T08:55:00Z', pending: false, balanceChange: { action: 'Escrow', otherCharacter: 'ElfSeller' } },
      { id: '8', coinType: 'WCoinC', amount: 100, reason: 'Manual host adjustment', createdAt: '2026-12-17T09:00:00Z', pending: false },
    ];
    const widget = new AccountTransactionHistory({
      language: () => lang,
      loginName: () => 'TestAcc',
      request: async () => ({}),
      accountHistory: () => entries,
      accountBankRequests: () => [
        { id: 'b1', code: 'HNMOABC12', amountVnd: 100000, coins: 1000, status: 'Pending', createdUtc: '2026-12-17T09:10:00Z', expiresUtc: '2026-12-17T10:10:00Z', doneUtc: null },
      ],
    });

    await widget.open('ledger');
    const enTxt = widget.root.collectText();
    assert.match(enTxt, /VIP purchase: Gold VIP \(30d\)/);
    assert.match(enTxt, /VIP daily claim: Gold VIP/);
    assert.match(enTxt, /VIP membership ended/);
    assert.match(enTxt, /Shop gift to ElfMate: Panda Pet/);
    assert.match(enTxt, /Reward claim: Launch Reward/);
    assert.match(enTxt, /Player Coin trade \(DKBoss\)/);
    assert.match(enTxt, /Escrow contract \(ElfSeller\)/);
    assert.match(enTxt, /Manual host adjustment/);
    assert.match(enTxt, /HNMOABC12/);

    lang = 'vi';
    widget.refreshLanguage();
    const viTxt = widget.root.collectText();
    assert.match(viTxt, /Mua VIP: VIP Vàng \(30 ngày\)/);
    assert.match(viTxt, /Nhận quà VIP hằng ngày: VIP Vàng/);
    assert.match(viTxt, /Kết thúc gói VIP/);
    assert.match(viTxt, /Tặng ElfMate: Thú Gấu Trúc/);
    assert.match(viTxt, /Nhận hộp quà: Quà Khai Trương/);
    assert.match(viTxt, /Giao dịch Coin người chơi \(DKBoss\)/);
    assert.match(viTxt, /Hợp đồng ký gửi \(ElfSeller\)/);
    assert.match(viTxt, /Yêu cầu chuyển khoản ngân hàng/);
  } finally {
    env.restore();
  }
});

test('Transaction History hides Coins/VIP ledger tab and VND->WCoin bank lines when Cash Shop is off', async () => {
  const env = setupEnv();
  try {
    const { AccountTransactionHistory } = await import('../public/js/accountHistory.js');
    const calls = [];
    let allowLedger = false;
    const widget = new AccountTransactionHistory({
      language: () => 'en',
      loginName: () => 'TestAcc',
      request: async (reqPath) => {
        calls.push(reqPath);
        if (reqPath === '/portal/market/account') {
          return { v: 1, state: { enabled: true, pendingZen: 0, deliveries: [], listings: [] } };
        }
        return {};
      },
      accountHistory: () => [
        { id: '1', coinType: 'WCoinC', amount: -500, reason: null, createdAt: '2026-12-17T08:00:00Z', pending: false, vipPurchase: { nameEn: 'Gold VIP', nameVi: 'VIP Vàng', days: 30 } },
      ],
      accountBankRequests: () => [
        { id: 'b1', code: 'HNMOABC12', amountVnd: 100000, coins: 1000, status: 'Pending', createdUtc: '2026-12-17T09:10:00Z', expiresUtc: '2026-12-17T10:10:00Z', doneUtc: null },
      ],
      showCoinLedger: () => allowLedger,
    });

    await widget.open('ledger');
    const offTabs = widget.root.findAll((n) => n.tagName === 'BUTTON' && typeof n.dataset.historyTab === 'string').map((b) => b.dataset.historyTab);
    assert.deepEqual(offTabs, ['market', 'jewels']);
    const offTxt = widget.root.collectText();
    assert.doesNotMatch(offTxt, /Coins, VIP & Purchases|HNMOABC12|100,000 VND -> 1,000 WCoin/);
    assert.deepEqual(calls, ['/portal/market/account']);

    // Body class hnmo-no-cash-shop also hides the ledger tab via default coinRewardsShown() when no override is supplied.
    globalThis.document.body = {
      classList: { contains: (c) => c === 'hnmo-no-cash-shop' },
    };
    const defaultWidget = new AccountTransactionHistory({
      language: () => 'en',
      loginName: () => 'TestAcc',
      request: async () => ({ v: 1, state: { enabled: true, pendingZen: 0, deliveries: [], listings: [] } }),
      accountHistory: () => [],
      accountBankRequests: () => [
        { id: 'b1', code: 'HNMOABC12', amountVnd: 100000, coins: 1000, status: 'Pending', createdUtc: '2026-12-17T09:10:00Z', expiresUtc: '2026-12-17T10:10:00Z', doneUtc: null },
      ],
    });
    await defaultWidget.open('ledger');
    const defaultOffTabs = defaultWidget.root.findAll((n) => n.tagName === 'BUTTON' && typeof n.dataset.historyTab === 'string').map((b) => b.dataset.historyTab);
    assert.deepEqual(defaultOffTabs, ['market', 'jewels']);

    // Negative control: Cash Shop ON exposes ledger tab cleanly.
    allowLedger = true;
    await widget.open('ledger');
    const onTabs = widget.root.findAll((n) => n.tagName === 'BUTTON' && typeof n.dataset.historyTab === 'string').map((b) => b.dataset.historyTab);
    assert.deepEqual(onTabs, ['market', 'jewels', 'ledger']);
    assert.match(widget.root.collectText(), /HNMOABC12/);
  } finally {
    env.restore();
  }
});

test('escrowAccount renders Trade Credit summary, cash-out requests, and ledger entries', async () => {
  const env = setupEnv();
  try {
    const host = new FakeDomNode('div');
    const { mountEscrowContractsSection } = await import('../public/js/escrowAccount.js');
    const handle = mountEscrowContractsSection(host, {
      loginName: '',
      password: 'session',
      request: async () => ({
        v: 1,
        enabled: true,
        contracts: [],
        owedDeliveries: [],
        tradeCreditEnabled: true,
        tradeCreditAccount: { spendableUnits: 320, eligibleCashOutUnits: 120, lockedCashOutUnits: 40, bankLocked: true },
        tradeCreditCashOuts: [{ requestId: 'TC-REQ1', createdAtUtc: '2026-12-17T01:00:00Z', createdAtSydney: '2026-12-17 12:00', grossUnits: 42, netUnits: 40, netVnd: 40000, status: 'Queued' }],
        tradeCreditLedger: [{ entryId: 'E1', timestampUtc: '2026-12-17T00:30:00Z', timestampSydney: '2026-12-17 11:30', kind: 'CashSaleProceeds', units: 120, note: 'Escrow ESC-9' }],
      }),
    });

    await handle.refresh();
    const txt = host.collectText();
    assert.match(txt, /Trade Credit & Cash-Out History/);
    assert.match(txt, /Beta: Trade Credit and VND cash-out payments are in beta/);
    assert.match(txt, /server host is responsible/);
    assert.doesNotMatch(txt, /stripe/i);
    assert.ok(host.findAll((n) => n.getAttribute?.('data-payments-beta') === 'true').length === 1);
    assert.match(txt, /320/);
    assert.match(txt, /TC-REQ1 \[Queued\]/);
    assert.match(txt, /CashSaleProceeds \(\+120 u\)/);

    const prevFetch = globalThis.fetch;
    const prevText = globalThis.Text;
    const prevElement = globalThis.Element;
    const prevDocument = globalThis.Document;
    const prevFragment = globalThis.DocumentFragment;
    const prevObserver = globalThis.MutationObserver;
    const prevDocBody = globalThis.document.body;
    const prevDocEl = globalThis.document.documentElement;
    const { setLanguage } = await import('../public/js/i18n.js');
    try {
      globalThis.Text = class {};
      globalThis.Element = class {};
      globalThis.Document = class {};
      globalThis.DocumentFragment = class {};
      globalThis.MutationObserver = class { observe() {} };
      globalThis.document.body = {};
      globalThis.document.documentElement = { lang: 'en' };
      globalThis.fetch = async () => ({ ok: true, json: async () => ({ texts: {} }) });
      await setLanguage('vi');
      handle.refreshLanguage();
      const viTxt = host.collectText();
      assert.match(viTxt, /Thử nghiệm \(Beta\): Ví Tín Dụng và rút tiền VND/);
      assert.match(viTxt, /chủ máy chủ/);
      assert.doesNotMatch(viTxt, /stripe/i);
    } finally {
      // Also when a check above fails: the language is shared by all tests of this file.
      try {
        await setLanguage('en');
      } finally {
        globalThis.fetch = prevFetch;
        globalThis.Text = prevText;
        globalThis.Element = prevElement;
        globalThis.Document = prevDocument;
        globalThis.DocumentFragment = prevFragment;
        globalThis.MutationObserver = prevObserver;
        globalThis.document.body = prevDocBody;
        globalThis.document.documentElement = prevDocEl;
      }
    }

    const disabledHost = new FakeDomNode('div');
    const disabledHandle = mountEscrowContractsSection(disabledHost, {
      loginName: '',
      password: 'session',
      request: async () => ({
        v: 1,
        enabled: true,
        contracts: [],
        owedDeliveries: [],
        tradeCreditEnabled: false,
        tradeCreditAccount: { spendableUnits: 320, eligibleCashOutUnits: 120, lockedCashOutUnits: 40, bankLocked: true },
      }),
    });
    await disabledHandle.refresh();
    assert.equal(disabledHost.findAll((n) => n.getAttribute?.('data-payments-beta') === 'true').length, 0);
    disabledHandle.destroy();
    handle.destroy();
  } finally {
    env.restore();
  }
});
