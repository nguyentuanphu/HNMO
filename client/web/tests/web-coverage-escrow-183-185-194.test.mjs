// Functional tests for web coverage items 183, 185, and 194 (escrowWindow.ts money/packet behavior):
// - 183: renderOpenTab (sums, Cancel Contract Action 3, DirectVnd Action 6/7, HostVnd Action 12)
// - 185: renderCreateTab (fee/buyerTotal/netProceeds preview, Create Action 1 / 5 / 11)
// - 194: renderHistoryTab (owed deliveries jewel sum, Claim All Owed Action 4, Verify & Lock Bank Action 13)
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));

class FakeElement {
  constructor(tag) {
    this.tagName = tag.toUpperCase();
    this.children = [];
    this.style = { cssText: '' };
    this.listeners = new Map();
    this.attributes = new Map();
    this.disabled = false;
    this.checked = false;
    this.hidden = false;
    this.value = '';
    this.textContent = '';
    this.id = '';
    this.className = '';
    this.classList = { add: (...names) => { this.className = [this.className, ...names].join(' ').trim(); }, toggle() {} };
    this.type = '';
    this.title = '';
  }
  setAttribute(k, v) { this.attributes.set(k, String(v)); }
  append(...nodes) {
    for (const n of nodes) {
      this.children.push(typeof n === 'string' ? { textContent: n, children: [], listeners: new Map() } : n);
    }
  }
  appendChild(n) { this.children.push(n); return n; }
  replaceChildren(...nodes) { this.children = []; this.append(...nodes); }
  addEventListener(type, fn) {
    if (!this.listeners.has(type)) this.listeners.set(type, []);
    this.listeners.get(type).push(fn);
  }
  click() {
    if (this.disabled) return;
    for (const fn of this.listeners.get('click') ?? []) fn({ target: this });
  }
  dispatch(type) {
    for (const fn of this.listeners.get(type) ?? []) fn({ target: this });
  }
  findAll(pred) {
    const out = [];
    const walk = (el) => {
      if (el && pred(el)) out.push(el);
      for (const c of el?.children ?? []) walk(c);
    };
    walk(this);
    return out;
  }
  findButtons(label) {
    return this.findAll((el) => el.tagName === 'BUTTON' && el.textContent === label);
  }
  allText() {
    return this.findAll((el) => typeof el.textContent === 'string' && el.textContent.length > 0)
      .map((el) => el.textContent)
      .join('\n');
  }
}

function installFakeDom() {
  const prevDoc = globalThis.document;
  const prevWin = globalThis.window;
  const prevNav = globalThis.navigator;
  const body = new FakeElement('body');
  const head = new FakeElement('head');
  const byId = new Map();
  globalThis.document = {
    body,
    head,
    getElementById: (id) => byId.get(id) ?? null,
    createElement: (tag) => {
      const el = new FakeElement(tag);
      return new Proxy(el, {
        set(target, prop, value) {
          target[prop] = value;
          if (prop === 'id' && value) byId.set(value, target);
          return true;
        },
      });
    },
    createTextNode: (text) => ({ textContent: text, children: [], listeners: new Map() }),
  };
  globalThis.window = {
    setTimeout: (...args) => globalThis.setTimeout(...args),
    clearTimeout: (...args) => globalThis.clearTimeout(...args),
    addEventListener: () => undefined,
  };
  if (!globalThis.navigator) {
    Object.defineProperty(globalThis, 'navigator', { value: { language: 'en-US' }, configurable: true });
  }
  return () => {
    globalThis.document = prevDoc;
    globalThis.window = prevWin;
    if (prevNav === undefined) delete globalThis.navigator;
  };
}

const restoreInit = installFakeDom();
const packets = await import(pathToFileURL(path.resolve(__dirname, '../public/js/net/packets.js')).href);
const { EscrowWindow } = await import(pathToFileURL(path.resolve(__dirname, '../public/js/ui/escrowWindow.js')).href);
restoreInit();

function statePacket(payload) {
  return packets.write('ServerToClient', 'HnmoEscrowState', { Json: JSON.stringify(payload) });
}

function baseState(extra = {}) {
  return {
    enabled: true,
    accountLogin: 'buyer1',
    characterName: 'BuyerHero',
    prefillTarget: '',
    requiresPin: false,
    feePercent: 10,
    minFee: 1,
    maxFee: 0,
    feePayer: 'Buyer',
    allowedCurrencies: ['WCoinC', 'JewelBless'],
    highValueCoins: 100000,
    highValueZen: 100000000,
    highValueJewels: 1000,
    cooldownHours: 0,
    directVndEnabled: true,
    hostVndEnabled: true,
    tradeCreditEnabled: true,
    tradeCreditHoldHours: 72,
    tradeCreditAccount: { spendableUnits: 500, eligibleCashOutUnits: 200, lockedCashOutUnits: 100, bankLocked: false },
    escrowableItems: [{ slot: 12, name: 'Kris +9', level: 9, group: 0, number: 0, locked: false }],
    openContracts: [],
    myHistory: [],
    owedDeliveries: [],
    ...extra,
  };
}

test('183: renderOpenTab shows exact price/fee/total sums and buttons send Actions 3, 6, 7, 12', (t) => {
  t.mock.timers.enable({ apis: ['setTimeout'] });
  const restore = installFakeDom();
  try {
    const sent = [];
    const messages = [];
    const win = new EscrowWindow({
      send: (name, fields) => sent.push({ name, Action: fields.Action, ...(fields.Payload ? JSON.parse(fields.Payload) : {}) }),
      message: (m) => messages.push(m),
    });
    win.open('open');

    win.handlePacket(statePacket(baseState({
      openContracts: [
        {
          contractId: 'c-coin-mine',
          status: 'Open',
          sellerLogin: 'buyer1',
          sellerName: 'BuyerHero',
          priceCurrency: 'WCoinC',
          priceAmount: 1000,
          feeAmount: 100,
          buyerTotalDebit: 1100,
          items: [{ name: 'Sword', level: 9 }],
          escrowedZen: 5000,
          escrowedJewels: [],
        },
        {
          contractId: 'c-direct-open',
          status: 'Open',
          mode: 'DirectVnd',
          sellerLogin: 'seller2',
          sellerName: 'SellerTwo',
          priceCurrency: 'Vnd',
          priceAmount: 200000,
          feeAmount: 20000,
          buyerTotalDebit: 50,
          items: [],
          escrowedZen: 0,
          escrowedJewels: [],
          directVnd: { sellerBondCoins: 100 },
        },
        {
          contractId: 'c-direct-res',
          status: 'ReservedForPayment',
          mode: 'DirectVnd',
          sellerLogin: 'seller2',
          sellerName: 'SellerTwo',
          priceCurrency: 'Vnd',
          priceAmount: 200000,
          feeAmount: 20000,
          buyerTotalDebit: 50,
          items: [],
          escrowedZen: 0,
          escrowedJewels: [],
          directVnd: { extendedOnce: false, bankBin: '970415', bankName: 'VietinBank', bankAccountNumber: '1234', bankAccountName: 'NGUYEN A', paymentReference: 'REF1' },
        },
        {
          contractId: 'c-host-open',
          status: 'Open',
          mode: 'HostVnd',
          sellerLogin: 'seller3',
          sellerName: 'SellerThree',
          priceCurrency: 'Vnd',
          priceAmount: 300000,
          feeAmount: 0,
          buyerTotalDebit: 0,
          items: [],
          escrowedZen: 0,
          escrowedJewels: [],
          hostVnd: { hostFeeVnd: 15000 },
        },
      ],
    })));

    const txt = win.panel.body.allText();
    assert.match(txt, /Price: 1,000 .*Buyer pays: 1,100 .*\(fee 100\)/);
    assert.match(txt, /Price: 200,000 VND \| Service Fee: 50/);
    assert.match(txt, /Price: 300,000 VND \| Host Fee: 15,000 VND/);

    win.panel.body.findButtons('Cancel Safe Trade')[0].click();
    assert.equal(sent[sent.length - 1].Action, 3);
    assert.equal(sent[sent.length - 1].contractId, 'c-coin-mine');

    win.actionInFlight = false;
    win.panel.body.findButtons('Accept & Show Seller VietQR')[0].click();
    assert.equal(sent[sent.length - 1].Action, 6);
    assert.equal(sent[sent.length - 1].contractId, 'c-direct-open');

    win.actionInFlight = false;
    win.panel.body.findButtons('Extend Once')[0].click();
    assert.equal(sent[sent.length - 1].Action, 7);
    assert.equal(sent[sent.length - 1].contractId, 'c-direct-res');

    win.actionInFlight = false;
    win.panel.body.findButtons('Buy via Host VietQR')[0].click();
    assert.equal(sent[sent.length - 1].Action, 12);
    assert.equal(sent[sent.length - 1].contractId, 'c-host-open');
  } finally {
    restore();
  }
});

test('185: renderCreateTab computes fee preview sums and sends Actions 1, 5, and 11', (t) => {
  t.mock.timers.enable({ apis: ['setTimeout'] });
  const restore = installFakeDom();
  try {
    const sent = [];
    const messages = [];
    const win = new EscrowWindow({
      send: (name, fields) => sent.push({ name, Action: fields.Action, ...(fields.Payload ? JSON.parse(fields.Payload) : {}) }),
      message: (m) => messages.push(m),
    });
    win.open('create');
    win.priceAmountInput = '1000';
    win.escrowedZenInput = '5000';
    win.confirmHighValue = true;
    win.handlePacket(statePacket(baseState()));
    sent.length = 0;

    const txt = win.panel.body.allText();
    assert.ok(txt.includes('Buyer pays: 1,100 | You receive: 1,000'));

    win.panel.body.findButtons('Lock Goods & Create Safe Trade')[0].click();
    assert.equal(sent[0].Action, 1);
    assert.equal(sent[0].priceAmount, 1000);
    assert.equal(sent[0].escrowedZen, 5000);
    assert.equal(sent[0].confirmHighValue, true);

    win.createMode = 'DirectVnd';
    win.escrowedZenInput = '0';
    win.escrowedJewelKey = '';
    win.bankBin = '';
    win.bankName = 'VCB';
    win.bankAccountNumber = '1234';
    win.bankAccountName = 'A';
    win.handlePacket(statePacket(baseState()));
    win.panel.body.findButtons('Lock Goods & Create Safe Trade')[0].click();
    assert.ok(sent[1], `expected sent[1], messages=${JSON.stringify(messages)}`);
    assert.equal(sent[1].Action, 5);
    assert.equal(sent[1].bankAccountNumber, '1234');

    win.createMode = 'HostVnd';
    win.handlePacket(statePacket(baseState()));
    win.panel.body.findButtons('Lock Goods & Create Safe Trade')[0].click();
    assert.equal(sent[2].Action, 11);
  } finally {
    restore();
  }
});

test('194: renderHistoryTab sums owed jewels and sends Actions 4 and 13', (t) => {
  t.mock.timers.enable({ apis: ['setTimeout'] });
  const restore = installFakeDom();
  try {
    const sent = [];
    const messages = [];
    const win = new EscrowWindow({
      send: (name, fields) => sent.push({ name, Action: fields.Action, ...(fields.Payload ? JSON.parse(fields.Payload) : {}) }),
      message: (m) => messages.push(m),
    });
    win.open('history');
    win.bankAccountNumber = '11223344';
    win.bankAccountName = 'LE C';
    win.handlePacket(statePacket(baseState({
      owedDeliveries: [
        {
          reasonEn: 'Cancelled escrow',
          reasonVi: 'Hợp đồng hủy',
          items: [{ name: 'Kris' }],
          zen: 25000,
          jewels: [{ quantity: 2 }, { quantity: 3 }],
        },
      ],
    })));
    sent.length = 0;

    const txt = win.panel.body.allText();
    assert.ok(txt.includes('1 item(s), 25,000 Zen, 5 jewel(s)'));

    win.panel.body.findButtons('Claim All Owed')[0].click();
    assert.equal(sent[0].Action, 4);

    win.actionInFlight = false;
    win.panel.body.findButtons('Verify & Lock Bank')[0].click();
    assert.equal(sent[1].Action, 13);
    assert.equal(sent[1].bankAccountNumber, '11223344');
    assert.equal(sent[1].bankAccountName, 'LE C');
  } finally {
    restore();
  }
});
