import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';

function installDomEnv() {
  const prev = {
    document: globalThis.document,
    Element: globalThis.Element,
    Text: globalThis.Text,
    Document: globalThis.Document,
    DocumentFragment: globalThis.DocumentFragment,
    NodeFilter: globalThis.NodeFilter,
    MutationObserver: globalThis.MutationObserver,
    localStorage: globalThis.localStorage,
    fetch: globalThis.fetch,
  };

  class FakeText {
    constructor(data = '') { this.data = data; this.parentElement = null; }
  }
  class FakeElement {
    constructor(tagName) {
      this.tagName = tagName.toUpperCase();
      this.attributes = new Map();
      this.children = [];
      this.parentElement = null;
      this.lang = '';
      this.isConnected = true;
    }
    setAttribute(k, v) { this.attributes.set(k, String(v)); }
    getAttribute(k) { return this.attributes.get(k) ?? null; }
    closest() { return null; }
  }
  class FakeDocument {}
  class FakeDocumentFragment {}
  class FakeMutationObserver { observe() {} disconnect() {} }

  const viJson = readFileSync(new URL('../public/data/lang/vi.json', import.meta.url), 'utf8');
  const storage = new Map();
  globalThis.Element = FakeElement;
  globalThis.Text = FakeText;
  globalThis.Document = FakeDocument;
  globalThis.DocumentFragment = FakeDocumentFragment;
  globalThis.NodeFilter = { SHOW_TEXT: 4, SHOW_ELEMENT: 1 };
  globalThis.MutationObserver = FakeMutationObserver;
  globalThis.localStorage = {
    getItem: (k) => (storage.has(k) ? storage.get(k) : null),
    setItem: (k, v) => storage.set(k, String(v)),
    removeItem: (k) => storage.delete(k),
  };
  globalThis.document = {
    documentElement: new FakeElement('html'),
    body: new FakeElement('body'),
    createTreeWalker: () => ({ nextNode: () => null }),
  };
  globalThis.fetch = async (url) => {
    if (String(url).includes('/data/lang/vi.json')) {
      return { ok: true, json: async () => JSON.parse(viJson) };
    }
    return { ok: false, json: async () => ({}) };
  };

  return () => {
    for (const [key, value] of Object.entries(prev)) globalThis[key] = value;
  };
}

function asciiBytes(text, len) {
  const out = new Uint8Array(len);
  const encoded = new TextEncoder().encode(text);
  out.set(encoded.subarray(0, len));
  return out;
}

test('loginResultMessage, createCharacter errors, and Messenger notices follow English and Vietnamese account language', async () => {
  const restore = installDomEnv();
  try {
    const i18n = await import('../public/js/i18n.js');
    const session = await import('../public/js/net/session.js');
    const { Messenger } = await import('../public/js/game/messenger.js');
    const { texts: viTexts } = JSON.parse(readFileSync(new URL('../public/data/lang/vi.json', import.meta.url), 'utf8'));

    await i18n.setLanguage('en');
    assert.equal(session.loginResultMessage(0), 'Account or password is incorrect.');
    assert.equal(session.loginResultMessage(2), "That account doesn't exist.");
    assert.equal(session.loginResultMessage(3), 'This account is already logged in.');
    assert.equal(session.loginResultMessage(4), 'The server is full.');
    assert.equal(session.loginResultMessage(5), 'This account is blocked.');
    assert.equal(session.loginResultMessage(6), 'Your client version is too old for this server.');
    assert.equal(session.loginResultMessage(8), 'Too many failed logins. Try again later.');
    assert.equal(session.loginResultMessage(99), 'Login refused (code 99).');

    await i18n.setLanguage('vi');
    assert.equal(session.loginResultMessage(0), viTexts['Account or password is incorrect.']);
    assert.equal(session.loginResultMessage(2), viTexts["That account doesn't exist."]);
    assert.equal(session.loginResultMessage(3), viTexts['This account is already logged in.']);
    assert.equal(session.loginResultMessage(4), viTexts['The server is full.']);
    assert.equal(session.loginResultMessage(5), viTexts['This account is blocked.']);
    assert.equal(session.loginResultMessage(6), viTexts['Your client version is too old for this server.']);
    assert.equal(session.loginResultMessage(8), viTexts['Too many failed logins. Try again later.']);
    assert.equal(session.loginResultMessage(99), 'Từ chối đăng nhập (mã 99).');

    await assert.rejects(
      () => session.createCharacter({ onPacket: () => () => {}, request: async () => ({ Success: false }) }, 'HeroOne', 0),
      /Máy chủ không tạo được nhân vật HeroOne:/,
    );

    let packetHandler = null;
    const messages = [];
    const events = [];
    const messenger = new Messenger(
      { onPacket: (fn) => { packetHandler = fn; return () => {}; }, send: () => {} },
      { message: (text) => messages.push(text), sound: () => {} },
      [],
    );
    messenger.onChange((event) => events.push(event));

    // Trigger friendList with 3 letters (max 50)
    packetHandler(new Uint8Array([0xc2, 0x00, 0x07, 0xc0, 3, 50, 0]));
    // Trigger addFriendResult cases 0x00..0x06
    for (const [code, name] of [[0x00, 'Alice'], [0x01, 'Bob'], [0x03, ''], [0x04, 'Alice'], [0x05, ''], [0x06, 'Carl']]) {
      const pkt = new Uint8Array(15);
      pkt.set([0xc1, 15, 0xc1, code]);
      pkt.set(asciiBytes(name, 10), 4);
      packetHandler(pkt);
    }
    // Trigger delete friend failure (0xc3 result 0) & delete letter failure (0xc8 result 0)
    packetHandler(new Uint8Array([0xc1, 14, 0xc3, 0, ...asciiBytes('Alice', 10)]));
    packetHandler(new Uint8Array([0xc1, 6, 0xc8, 0, 1, 0]));
    // Trigger letter send success (1) and failures (0,2,3,4,6,7)
    for (const code of [1, 0, 2, 3, 4, 6, 7]) {
      packetHandler(new Uint8Array([0xc1, 8, 0xc5, code, 1, 0, 0, 0]));
    }
    // Trigger new letter arrival + full mailbox when maxLetters = 1
    packetHandler(new Uint8Array([0xc2, 0x00, 0x07, 0xc0, 0, 1, 0]));
    const letterPkt = new Uint8Array(107);
    letterPkt.set([0xc3, 107, 0xc6, 0, 0, 0]);
    letterPkt.set(asciiBytes('Alice', 10), 6);
    letterPkt.set(asciiBytes('2026-12-26 10:00:00', 30), 16);
    letterPkt.set(asciiBytes('Hello', 60), 46);
    letterPkt[106] = 2;
    packetHandler(letterPkt);

    assert.equal(messages[0], 'Bạn đang có: 3 thư (tối đa: 50)');
    assert.equal(messages[1], viTexts["The friend's status will be displayed as [Offline] until both parties are registered as friends"]);
    assert.equal(messages[2], 'Phí gửi thư: 1000 Zen');
    assert.equal(messages[3], viTexts['New mail has arrived.']);
    assert.equal(messages[4], viTexts['Your mailbox is full. You must delete letters to receive new ones.']);

    const notices = events.filter((e) => e.kind === 'notice' || e.kind === 'letterFailed').map((e) => e.notice ?? e.text);
    assert.ok(notices.includes(`Alice: ${viTexts['ID does not exist.']}`));
    assert.ok(notices.includes(viTexts['You cannot add more. Please delete to add.']));
    assert.ok(notices.includes(`Alice: ${viTexts['is already registered.']}`));
    assert.ok(notices.includes(viTexts['You cannot register your own ID.']));
    assert.ok(notices.includes(viTexts['The other character must be over level 6.']));
    assert.ok(notices.includes(viTexts["Couldn't delete."]));
    assert.ok(notices.includes(viTexts["Couldn't delete letter."]));
    assert.ok(notices.includes(viTexts['The letter could not be sent. Please try again.']));
    assert.ok(notices.includes(viTexts["The letter can't be sent because the receiver's mail box is full."]));
    assert.ok(notices.includes(viTexts['Either the receiver does not exist or there is no mail box.']));
    assert.ok(notices.includes(viTexts['You cannot send a letter to yourself.']));
    assert.ok(notices.includes(viTexts['You are short of Zen.']));

    await i18n.setLanguage('en');
  } finally {
    restore();
  }
});

test('main.ts localizes welcome, buyFailed, and connecting status notices', async () => {
  const src = readFileSync(new URL('../src/main.ts', import.meta.url), 'utf8');
  assert.equal(src.includes("chat.add(`Welcome to ${mapName(map)}.`, 'system')"), false);
  assert.equal(src.includes("chat.add('You cannot buy this item.', 'system')"), false);
  assert.match(src, /Chào mừng đến/);
  assert.match(src, /localText\('You cannot buy this item\.'\)/);
  assert.match(src, /Đang đăng nhập vào/);

  const { PACKETS } = await import('../public/js/net/packets.generated.js');
  const langPkt = PACKETS.ClientToServer.packets.HnmoAccountLanguage;
  const levelUpPkt = PACKETS.ServerToClient.packets.HnmoLevelUpPoints;
  assert.equal(langPkt.code, 0xf5);
  assert.equal(langPkt.subCode, 0x70);
  assert.notEqual(langPkt.subCode, levelUpPkt.subCode);
});
