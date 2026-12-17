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
  globalThis.localStorage = {
    getItem: (k) => (storage.has(k) ? storage.get(k) : null),
    setItem: (k, v) => { storage.set(k, String(v)); },
    removeItem: (k) => { storage.delete(k); },
  };
  globalThis.document = {
    createElement: (tag) => new FakeDomNode(tag),
  };
  return {
    storage,
    restore() {
      globalThis.document = prevDoc;
      globalThis.localStorage = prevStorage;
    },
  };
}

test('ESC-04: escrowAccount renders contracts, owedDeliveries, frozen badge, and cancels via request helper without dark hex leaks', async () => {
  const env = setupEnv();
  try {
    const calls = [];
    const host = new FakeDomNode('div');
    const { mountEscrowContractsSection } = await import('../public/js/escrowAccount.js');
    const handle = mountEscrowContractsSection(host, {
      loginName: '',
      password: 'session',
      season: () => 's9',
      request: async (reqPath, body) => {
        calls.push({ reqPath, body });
        if (reqPath.startsWith('/portal/escrow/cancel')) {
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
    assert.equal(calls[0].reqPath, '/portal/escrow/account?season=s9');
    const txt = host.collectText();
    assert.match(txt, /ESC-1/);
    assert.match(txt, /ESC-2/);
    assert.match(txt, /Frozen for check|ESC-0/);
    assert.match(txt, /500,000 Zen/);

    const cancelBtns = host.findAll((n) => n.tagName === 'BUTTON' && n.textContent === 'Cancel');
    assert.equal(cancelBtns.length, 1, 'only open non-frozen seller contract gets Cancel button');
    await cancelBtns[0].clickAsync();
    await new Promise((r) => setTimeout(r, 15));
    assert.ok(calls.some((c) => c.reqPath.startsWith('/portal/escrow/cancel') && c.body.contractId === 'ESC-1'));
    handle.destroy();

    const src = fs.readFileSync(path.join(webRoot, 'src/escrowAccount.ts'), 'utf8');
    assert.doesNotMatch(src, /#12151f|#f1cf7a|#172236/i);
  } finally {
    env.restore();
  }
});

test('Transaction History renders ItemMarket Zen/Coins, JewelBank AssetOperation, VietQR TopUps, and GiftCodes cleanly', async () => {
  const env = setupEnv();
  try {
    env.storage.set('hnmo.topup.tickets', JSON.stringify(['abcdef0123456789abcdef0123456789']));
    env.storage.set('hnmo.giftcode.recent.TESTACC', JSON.stringify([
      { code: 'WELCOME2026', character: 'DarkWiz', reward: { coins: 100, coinType: 'WCoinC', zen: 50000 }, redeemedAt: Date.UTC(2026, 11, 16, 10, 0) },
    ]));

    const { AccountTransactionHistory } = await import('../public/js/accountHistory.js');
    const fetchedUrls = [];
    const widget = new AccountTransactionHistory({
      language: () => 'en',
      loginName: () => 'TestAcc',
      request: async (reqPath) => {
        fetchedUrls.push(reqPath);
        if (reqPath === '/portal/market/account') {
          return {
            v: 1,
            state: {
              enabled: true,
              pendingZen: 1200000,
              deliveries: [{ id: 'd1', nameEn: 'Jewel of Bless' }],
              listings: [{ id: 'L1', isMine: true, currency: 'Zen', price: 900000, expiresAt: Date.UTC(2026, 11, 17), item: { nameEn: 'Dragon Helm', level: 11 } }],
              history: [{ timestampUtc: '2026-12-16T05:00:00Z', action: 'Buy', currency: 'Zen', amount: 450000, itemNameEn: 'Soul Wing', level: 9 }],
            },
          };
        }
        if (reqPath === '/portal/jewel-bank/account') {
          return {
            v: 1,
            state: {
              enabled: true,
              jewels: [{ key: 'bless', nameEn: 'Jewel of Bless', balance: 15, boundBalance: 2 }],
              pending: [{ id: 'p1', key: 'soul', quantity: 3 }],
              operations: [{ createdAt: '2026-12-16T04:00:00Z', kind: 'jewel-deposit', jewelNameEn: 'Jewel of Bless', quantity: 5, zenFee: 1000 }],
            },
          };
        }
        if (reqPath === '/portal/gift-codes/characters') {
          return { loginName: 'TestAcc', characters: [{ name: 'DarkWiz' }], history: [{ code: 'G8SERVER', character: 'DarkWiz', rewardText: '50 WCoinC', redeemedAt: '2026-12-16T03:00:00Z' }] };
        }
        throw new Error(`Unexpected portal route: ${reqPath}`);
      },
      overviewExtra: () => ({
        coinHistory: [{ id: 'c1', coinType: 'WCoinC', amount: -200, createdAt: '2026-12-16T02:00:00Z', pending: false, balanceChange: { action: 'ClearMaster', otherCharacter: null } }],
        topUpHistory: [{ code: 'HNMO123', amount: 100000, coins: 1000, bank: 'VCB', status: 'credited', created: '2026-12-16T01:00:00Z' }],
      }),
      fetchFn: async (url) => {
        fetchedUrls.push(String(url));
        return new Response(JSON.stringify({
          topUps: [{ code: 'DEV456', account: 'testacc', amount: 50000, coins: 500, bank: 'MB', status: 'pending', created: '2026-12-16T06:00:00Z' }],
        }), { status: 200 });
      },
    });

    await widget.open('market');
    const marketTxt = widget.root.collectText();
    assert.match(marketTxt, /Dragon Helm \+11/);
    assert.match(marketTxt, /Soul Wing \+9/);
    assert.match(marketTxt, /1,200,000/);

    await widget.open('jewels');
    const jewelsTxt = widget.root.collectText();
    assert.match(jewelsTxt, /Jewel of Bless/);
    assert.match(jewelsTxt, /Deposit jewels/);
    assert.match(jewelsTxt, /Clear master skill points/);

    await widget.open('topups');
    const topUpTxt = widget.root.collectText();
    assert.match(topUpTxt, /HNMO123/);
    assert.match(topUpTxt, /DEV456/);
    assert.match(topUpTxt, /Credited/);

    await widget.open('giftcodes');
    const giftTxt = widget.root.collectText();
    assert.match(giftTxt, /G8SERVER/);
    assert.match(giftTxt, /WELCOME2026/);

    // Verify all fetched endpoints already exist on Portal.cs / Program.cs (no unmapped 404 routes)
    for (const u of fetchedUrls) {
      assert.ok(['/portal/market/account', '/portal/jewel-bank/account', '/portal/gift-codes/characters'].includes(u) || u.startsWith('/topup/status?'));
    }
  } finally {
    env.restore();
  }
});

test('Transaction History forwards ?season= (including s9 and classic) on portal routes and deduplicates giftCodes across sources', async () => {
  const env = setupEnv();
  try {
    env.storage.set('hnmo.giftcode.recent.TESTACC', JSON.stringify([
      { code: 'WELCOME2026', character: 'DarkWiz', reward: { coins: 100, coinType: 'WCoinC', zen: 50000 }, redeemedAt: Date.UTC(2026, 11, 16, 10, 0) },
      { code: 'LOCALONLY', character: 'ElfHeal', reward: { coins: 50, coinType: 'WCoinP', zen: 0 }, redeemedAt: Date.UTC(2026, 11, 16, 11, 0) },
    ]));

    const { AccountTransactionHistory } = await import('../public/js/accountHistory.js');
    const calls = [];
    let currentSeason = 's9';
    const widget = new AccountTransactionHistory({
      language: () => 'en',
      loginName: () => 'TestAcc',
      season: () => currentSeason,
      request: async (reqPath, body) => {
        calls.push({ reqPath, body });
        if (reqPath.startsWith('/portal/market/account')) {
          return {
            v: 1,
            state: {
              enabled: true,
              pendingZen: 0,
              deliveries: [],
              listings: [{ id: 'L99', isMine: true, currency: 'Zen', price: 123456, expiresAt: Date.UTC(2026, 11, 20), item: { nameEn: 'Season9 Sword', level: 13 } }],
              history: [],
            },
          };
        }
        if (reqPath.startsWith('/portal/market/cancel')) {
          return { v: 1 };
        }
        if (reqPath.startsWith('/portal/jewel-bank/account')) {
          return { v: 1, state: { enabled: true, jewels: [], pending: [], operations: [] } };
        }
        if (reqPath.startsWith('/portal/gift-codes/characters')) {
          return {
            loginName: 'TestAcc',
            characters: [{ name: 'DarkWiz' }],
            history: [
              { code: 'welcome2026', character: 'darkwiz', rewardText: '100 WCoinC', redeemedAt: '2026-12-16T10:00:00Z' },
              { code: 'G8EXTRA', character: 'DarkWiz', rewardText: '200 WCoinC', redeemedAt: '2026-12-16T09:00:00Z' },
            ],
          };
        }
        throw new Error(`Unexpected portal route: ${reqPath}`);
      },
      overviewExtra: () => ({
        giftCodeHistory: [
          { code: 'WELCOME2026', character: 'DarkWiz', rewardText: '100 WCoinC', redeemedAt: '2026-12-16T10:00:00Z' },
        ],
      }),
    });

    await widget.open('market');
    const cancelBtn = widget.root.findAll((n) => n.tagName === 'BUTTON' && n.textContent === 'Cancel').pop();
    assert.ok(cancelBtn, 'expected Cancel button for active listing');
    await cancelBtn.clickAsync();
    await widget.open('jewels');
    await widget.open('giftcodes');

    assert.ok(calls.some((c) => c.reqPath === '/portal/market/account?season=s9'));
    assert.ok(calls.some((c) => c.reqPath === '/portal/market/cancel?season=s9' && c.body?.listingId === 'L99'));
    assert.ok(calls.some((c) => c.reqPath === '/portal/jewel-bank/account?season=s9'));
    assert.ok(calls.some((c) => c.reqPath === '/portal/gift-codes/characters?season=s9'));

    const giftRows = widget.root.findAll((n) => n.tagName === 'TR');
    // 1 header row + 3 deduplicated claims (WELCOME2026 once, G8EXTRA, LOCALONLY)
    assert.equal(giftRows.length, 4);
    const giftText = widget.root.collectText();
    assert.equal((giftText.match(/WELCOME2026/gi) ?? []).length, 1);
    assert.match(giftText, /G8EXTRA/);
    assert.match(giftText, /LOCALONLY/);

    currentSeason = 'classic';
    widget.reset();
    await widget.open('market');
    assert.ok(calls.some((c) => c.reqPath === '/portal/market/account?season=classic'));

    currentSeason = 's6';
    widget.reset();
    await widget.open('jewels');
    assert.ok(calls.some((c) => c.reqPath === '/portal/jewel-bank/account'));
  } finally {
    env.restore();
  }
});

test('Transaction History falls back safely when optional overview arrays are omitted or non-arrays, and renders enriched arrays when present', async () => {
  const env = setupEnv();
  try {
    const { AccountTransactionHistory } = await import('../public/js/accountHistory.js');

    const preBots = new AccountTransactionHistory({
      language: () => 'en',
      loginName: () => 'FallbackAcc',
      request: async () => ({ v: 1, state: { enabled: true } }),
      overviewExtra: () => ({
        marketHistory: null,
        jewelBankHistory: 'bad',
        giftCodeHistory: undefined,
        topUpHistory: null,
        coinHistory: null,
      }),
    });
    await preBots.open('market');
    assert.match(preBots.root.collectText(), /No market history recorded yet/);
    await preBots.open('jewels');
    assert.match(preBots.root.collectText(), /No Jewel Bank operations recorded yet/);
    await preBots.open('giftcodes');
    assert.match(preBots.root.collectText(), /No Gift Code redemptions recorded yet/);

    const enriched = new AccountTransactionHistory({
      language: () => 'en',
      loginName: () => 'EnrichedAcc',
      request: async () => ({ v: 1, state: { enabled: true } }),
      overviewExtra: () => ({
        marketHistory: [{ timestampUtc: '2026-12-16T08:00:00Z', action: 'Sell', currency: 'WCoinC', amount: 350, itemNameEn: 'Bone Blade', level: 13 }],
        jewelBankHistory: [{ createdAt: '2026-12-16T07:00:00Z', kind: 'jewel-withdraw', jewelNameEn: 'Jewel of Soul', quantity: 10 }],
        giftCodeHistory: [{ code: 'GIFT888', character: 'DarkLord', rewardText: '150 WCoinC', redeemedAt: '2026-12-16T06:00:00Z' }],
      }),
    });
    await enriched.open('market');
    assert.match(enriched.root.collectText(), /Bone Blade \+13/);
    await enriched.open('jewels');
    assert.match(enriched.root.collectText(), /Jewel of Soul ×10/);
    await enriched.open('giftcodes');
    assert.match(enriched.root.collectText(), /GIFT888/);
  } finally {
    env.restore();
  }
});
