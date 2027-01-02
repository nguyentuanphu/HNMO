// Tests client-side EscrowWindow double-click locking, stable clientRequestId retries, and timeout recovery.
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
  findButtons(label) {
    const out = [];
    const walk = (el) => {
      if (el?.tagName === 'BUTTON' && el.textContent === label) out.push(el);
      for (const c of el?.children ?? []) walk(c);
    };
    walk(this);
    return out;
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
  const winListeners = new Map();
  globalThis.window = {
    setTimeout: (...args) => globalThis.setTimeout(...args),
    clearTimeout: (...args) => globalThis.clearTimeout(...args),
    addEventListener: (t, fn) => {
      if (!winListeners.has(t)) winListeners.set(t, []);
      winListeners.get(t).push(fn);
    },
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

const restore = installFakeDom();
const packets = await import(pathToFileURL(path.resolve(__dirname, '../public/js/net/packets.js')).href);
const { EscrowWindow } = await import(pathToFileURL(path.resolve(__dirname, '../public/js/ui/escrowWindow.js')).href);
restore();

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
    reputation: { loginName: 'buyer1', completed: 0, cancelled: 0, disputesLost: 0, score: 100 },
    bagItems: [],
    jewelBalances: { JewelBless: 100 },
    openContracts: [
      {
        contractId: 'ESC-1',
        mode: 'InGame',
        status: 'Open',
        createdAtSydney: '2026-12-08 00:00',
        expiresAtSydney: '2026-12-09 00:00',
        sellerLogin: '',
        sellerCharacter: 'SellerHero',
        targetBuyer: '',
        items: [],
        escrowedZen: 0,
        escrowedJewels: [{ jewelKey: 'JewelBless', quantity: 10 }],
        priceCurrency: 'WCoinC',
        priceAmount: 100,
        feePayer: 'Buyer',
        feeAmount: 10,
        buyerTotalDebit: 110,
        netSellerProceeds: 100,
        frozenByAdmin: false,
        adminReason: '',
      },
    ],
    historyContracts: [],
    owedDeliveries: [],
    ...extra,
  };
}

test('EscrowWindow locks double-clicks, preserves clientRequestId on error retry, and unlocks cleanly', (t) => {
  t.mock.timers.enable({ apis: ['setTimeout'] });
  const undoDom = installFakeDom();
  try {
    const sent = [];
    const messages = [];
    const win = new EscrowWindow({
      send: (name, fields) => sent.push({ name, action: fields.Action, payload: JSON.parse(fields.Payload) }),
      message: (msg) => messages.push(msg),
    });

    win.open('open');
    win.handlePacket(statePacket(baseState()));
    sent.length = 0;

    // Rapid double click on Accept & Pay sends only one F5 4C Action=2 with clientRequestId.
    const acceptBtns = win.panel.body.findButtons('Accept & Pay');
    assert.equal(acceptBtns.length, 1);
    acceptBtns[0].click();
    acceptBtns[0].click();
    assert.equal(sent.length, 1, 'second rapid click must be ignored while in-flight');
    const firstReqId = sent[0].payload.clientRequestId;
    assert.ok(typeof firstReqId === 'string' && firstReqId.length > 0);
    // Re-rendered button is also disabled while in-flight.
    assert.equal(win.panel.body.findButtons('Accept & Pay')[0].disabled, true);

    // Server returns a transient error -> unlocks button, next retry keeps exact same clientRequestId.
    win.handlePacket(statePacket(baseState({ isError: true, noticeEn: 'Try again later.' })));
    const retryBtns = win.panel.body.findButtons('Accept & Pay');
    assert.equal(retryBtns[0].disabled, false);
    retryBtns[0].click();
    assert.equal(sent.length, 2);
    assert.equal(sent[1].payload.clientRequestId, firstReqId, 'retry after error must reuse clientRequestId');

    // Timeout fallback unlocks cleanly if packet is dropped before arriving.
    t.mock.timers.tick(8000);
    assert.equal(win.panel.body.findButtons('Accept & Pay')[0].disabled, false);

    // Non-error state clears pending request IDs so next click gets a fresh id.
    win.handlePacket(statePacket(baseState({ isError: false, noticeEn: 'Completed.' })));
    win.panel.body.findButtons('Accept & Pay')[0].click();
    assert.equal(sent.length, 3);
    assert.notEqual(sent[2].payload.clientRequestId, firstReqId);
  } finally {
    undoDom();
  }
});

test('EscrowWindow opens on openWindow=true (/contract) without notice, and stays closed when openWindow=false', () => {
  const undoDom = installFakeDom();
  try {
    const sent = [];
    const win = new EscrowWindow({
      send: (name, fields) => sent.push({ name, action: fields.Action, payload: JSON.parse(fields.Payload) }),
      message: () => {},
    });

    assert.equal(win.panel.isOpen(), false);

    // Passive / delayed state snapshot after closing must NOT re-open the panel.
    win.handlePacket(statePacket(baseState({ openWindow: false })));
    assert.equal(win.panel.isOpen(), false);
    assert.equal(sent.length, 0);

    // /contract sends HnmoEscrowState with openWindow=true and no notice -> opens panel cleanly.
    win.handlePacket(statePacket(baseState({ openWindow: true, prefillTarget: 'BuyerHero' })));
    assert.equal(win.panel.isOpen(), true);
  } finally {
    undoDom();
  }
});

test('A contract with five items, a price and a buyer fits into the packet, without its empty fields', (t) => {
  t.mock.timers.enable({ apis: ['setTimeout'] });
  const undoDom = installFakeDom();
  try {
    const sent = [];
    const win = new EscrowWindow({ send: (name, fields) => sent.push({ name, fields }), message: () => {} });
    win.open('create');
    win.handlePacket(statePacket(baseState()));
    sent.length = 0;
    win.selectedSlots = new Set([71, 72, 73, 74, 75]);
    win.targetPrefill = 'BuyerHero1';
    win.priceAmountInput = '2000000000';
    win.pinInput = '1234567890';
    win.confirmHighValue = true;
    win.render();
    win.panel.body.findButtons('Lock Goods & Create Safe Trade')[0].click();
    assert.equal(sent.length, 1);
    const bytes = packets.write('ClientToServer', sent[0].name, sent[0].fields);
    assert.ok(bytes.length <= 255, `${bytes.length} bytes`);
    assert.equal(bytes[1], bytes.length);
    const payload = JSON.parse(packets.read('ClientToServer', sent[0].name, bytes).Payload);
    assert.deepEqual(payload.slots, [71, 72, 73, 74, 75]);
    assert.equal(payload.priceAmount, 2000000000);
    assert.equal(payload.targetBuyer, 'BuyerHero1');
    assert.equal(payload.pin, '1234567890');
    assert.equal(payload.confirmHighValue, true);
    assert.ok(!('escrowedZen' in payload) && !('escrowedJewelQty' in payload));
  } finally {
    undoDom();
  }
});

test('A command which is too long is not sent, says so, and leaves the buttons usable', (t) => {
  t.mock.timers.enable({ apis: ['setTimeout'] });
  const undoDom = installFakeDom();
  try {
    const sent = [];
    const messages = [];
    const win = new EscrowWindow({ send: (name, fields) => sent.push({ name, fields }), message: (m) => messages.push(m) });
    win.open('create');
    win.handlePacket(statePacket(baseState()));
    sent.length = 0;
    win.priceAmountInput = '100';
    // 90 letters, but 270 bytes.
    win.targetPrefill = 'ệ'.repeat(90);
    win.render();
    win.panel.body.findButtons('Lock Goods & Create Safe Trade')[0].click();
    assert.equal(sent.length, 0);
    assert.match(messages.at(-1), /too long/);
    assert.equal(win.panel.body.findButtons('Lock Goods & Create Safe Trade')[0].disabled, false);

    // A receipt picture never fits: it's dropped with a message, and the next press goes out without it.
    win.pendingReceiptMime = 'image/png';
    win.pendingReceiptBase64 = 'A'.repeat(5000);
    const pay = () => win.sendAction(8, { contractId: 'ESC-1', receiptMime: win.pendingReceiptMime, receiptBase64: win.pendingReceiptBase64 });
    pay();
    assert.equal(sent.length, 0);
    assert.match(messages.at(-1), /receipt picture/);
    pay();
    assert.deepEqual(JSON.parse(sent[0].fields.Payload), { contractId: 'ESC-1' });

    // Rendered DirectVnd flow: when an oversized receipt is rejected on send, fileBtn label reverts immediately via render().
    win.unlockActionLock();
    sent.length = 0;
    const direct = {
      ...baseState().openContracts[0],
      contractId: 'C-DIRECT-TOO-LONG',
      mode: 'DirectVnd',
      status: 'ReservedForPayment',
      directVnd: { bankBin: '', bankName: 'Bank', bankAccountNumber: '', bankAccountName: '', paymentReference: 'HNMO-TL', sellerBondCoins: 0, serviceFeeCoins: 0, paymentDeadlineSydney: '2026-12-26 10:00' },
    };
    win.open('open');
    win.handlePacket(statePacket(baseState({ openContracts: [direct] })));
    sent.length = 0;
    win.pendingReceiptName = 'receipt.png';
    win.pendingReceiptMime = 'image/png';
    win.pendingReceiptBase64 = 'A'.repeat(5000);
    win.render();
    assert.equal(win.panel.body.findButtons('Receipt: receipt.png').length, 1);
    win.panel.body.findButtons("I've Paid")[0].click();
    assert.equal(sent.length, 0);
    assert.match(messages.at(-1), /receipt picture/);
    assert.equal(win.panel.body.findButtons('Receipt: receipt.png').length, 0);
    assert.equal(win.panel.body.findButtons('Attach Receipt').length, 1);
    win.panel.body.findButtons("I've Paid")[0].click();
    assert.equal(sent.length, 1);
    assert.deepEqual(JSON.parse(sent[0].fields.Payload), { contractId: 'C-DIRECT-TOO-LONG' });
  } finally {
    undoDom();
  }
});

test('EscrowWindow lets a buyer dispute a reservation whose time ran out', () => {
  const undoDom = installFakeDom();
  try {
    const sent = [];
    const win = new EscrowWindow({
      send: (name, fields) => sent.push({ name, action: fields.Action, payload: JSON.parse(fields.Payload) }),
      message: () => {},
    });
    win.open('open');
    const lapsed = { contractId: 'C-LAPSED', sellerCharacter: 'SellerDk', priceAmount: 500000, paymentReference: 'HNMO-OLD1', disputeUntilSydney: '2026-12-26 10:00', isNoted: false };
    win.handlePacket(statePacket(baseState({ openContracts: [], lapsedReservations: [lapsed] })));
    sent.length = 0;
    const buttons = win.panel.body.findButtons('Dispute');
    assert.equal(buttons.length, 1);
    buttons[0].click();
    assert.deepEqual(sent.map((s) => [s.action, s.payload.contractId]), [[10, 'C-LAPSED']]);

    // The admin has it: nothing more to press.
    win.handlePacket(statePacket(baseState({ openContracts: [], lapsedReservations: [{ ...lapsed, isNoted: true }] })));
    assert.equal(win.panel.body.findButtons('Dispute').length, 0);
  } finally {
    undoDom();
  }
});

test('EscrowWindow says that a transfer is only safe while the payment time runs', () => {
  const undoDom = installFakeDom();
  try {
    const win = new EscrowWindow({ send: () => {}, message: () => {} });
    win.open('open');
    const contract = baseState().openContracts[0];
    const direct = {
      ...contract, contractId: 'C-DIRECT', mode: 'DirectVnd', status: 'ReservedForPayment',
      directVnd: { bankBin: '', bankName: 'Bank', bankAccountNumber: '', bankAccountName: '', paymentReference: 'HNMO-A', sellerBondCoins: 0, serviceFeeCoins: 0, paymentDeadlineSydney: '2026-12-26 10:00' },
    };
    const host = {
      ...contract, contractId: 'C-HOST', mode: 'HostVnd', status: 'ReservedForPayment',
      hostVnd: { hostBankBin: '', hostBankName: 'Bank', hostBankAccountNumber: '', hostBankAccountName: '', paymentReference: 'HNMO-B', hostFeeVnd: 0, netSellerPayoutVnd: 0, paymentDeadlineSydney: '2026-12-26 10:00' },
    };
    const notes = (element) => [...(element.className === 'escrow-transfer-note' ? [element.textContent] : []), ...(element.children ?? []).flatMap(notes)];
    win.handlePacket(statePacket(baseState({ openContracts: [direct, host] })));
    assert.equal(notes(win.panel.body).length, 2);
    assert.match(notes(win.panel.body)[0], /only safe while the payment time runs/);

    // Paid: nothing more to send.
    win.handlePacket(statePacket(baseState({ openContracts: [{ ...direct, status: 'BuyerMarkedPaid' }] })));
    assert.equal(notes(win.panel.body).length, 0);
  } finally {
    undoDom();
  }
});

test('EscrowWindow hides native file input behind a .hnmo-btn trigger and clears selection when oversized', () => {
  const undoDom = installFakeDom();
  try {
    const messages = [];
    const win = new EscrowWindow({ send: () => {}, message: (m) => messages.push(m) });
    win.open('open');
    const contract = baseState().openContracts[0];
    const direct = {
      ...contract, contractId: 'C-DIRECT-FILE', mode: 'DirectVnd', status: 'ReservedForPayment',
      directVnd: { bankBin: '', bankName: 'Bank', bankAccountNumber: '', bankAccountName: '', paymentReference: 'HNMO-F', sellerBondCoins: 0, serviceFeeCoins: 0, paymentDeadlineSydney: '2026-12-26 10:00' },
    };
    win.handlePacket(statePacket(baseState({ openContracts: [direct], directVndMaxReceiptBytes: 100 })));

    const walk = (el, pred, out = []) => {
      if (pred(el)) out.push(el);
      for (const c of el?.children ?? []) walk(c, pred, out);
      return out;
    };
    const fileInputs = walk(win.panel.body, (el) => el?.tagName === 'INPUT' && el.type === 'file');
    assert.equal(fileInputs.length, 1);
    assert.equal(fileInputs[0].hidden, true);
    const attachButtons = win.panel.body.findButtons('Attach Receipt');
    assert.equal(attachButtons.length, 1);
    assert.match(attachButtons[0].className, /\bhnmo-btn\b/);

    let clicked = false;
    fileInputs[0].click = () => { clicked = true; };
    attachButtons[0].click();
    assert.equal(clicked, true);

    fileInputs[0].files = [{ name: 'big.png', size: 2048, type: 'image/png' }];
    for (const fn of fileInputs[0].listeners.get('change') ?? []) fn({ target: fileInputs[0] });
    assert.match(messages.at(-1), /size limit/i);
    assert.equal(attachButtons[0].textContent, 'Attach Receipt');
  } finally {
    undoDom();
  }
});
