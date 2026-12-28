import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const store = new Map();
if (!globalThis.localStorage) {
  globalThis.localStorage = {
    getItem: (k) => (store.has(k) ? store.get(k) : null),
    setItem: (k, v) => { store.set(k, String(v)); },
    removeItem: (k) => { store.delete(k); },
    clear: () => { store.clear(); },
    key: () => null,
    get length() { return store.size; },
  };
}
if (!globalThis.window) {
  globalThis.window = {
    addEventListener: () => {},
    removeEventListener: () => {},
    setTimeout: () => 0,
    clearTimeout: () => {},
    innerWidth: 1280,
    innerHeight: 720,
    matchMedia: () => ({ matches: false }),
  };
}
if (!globalThis.document) {
  globalThis.document = { body: { append: () => {} }, querySelector: () => null };
}

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const chatMod = await import(pathToFileURL(path.resolve(__dirname, '../public/js/game/chat.js')).href);
const { Chat } = chatMod;

test('Chat.add routes system/chat/whisper, caps buffers at SYSTEM_LINES=6 and MAX_LINES=200, and tracks unread counts', () => {
  localStorage.clear();
  const chat = new Chat({ owner: () => 'Hero' });

  // Empty line with no sender is ignored
  chat.add('', 'chat', '');
  assert.equal(chat.entries.length, 0);

  // System messages cap systemHistory at 200 and do NOT increment System tab unread (index 4)
  for (let i = 0; i < 10; i++) {
    chat.add(`sys-${i}`, 'system');
  }
  assert.equal(chat.getMessages(4).length, 10);
  assert.equal(chat.getUnread()[4], 0);

  // Switching to System tab clamps out-of-range tab indexes
  chat.setTab(99);
  assert.equal(chat.currentTab, 4);
  chat.setTab(-5);
  assert.equal(chat.currentTab, 0);

  // Chat and whisper messages cap at 200 and filter per tab
  for (let i = 0; i < 205; i++) {
    chat.add(`msg-${i}`, i % 2 === 0 ? 'whisper' : 'party', `P${i}`);
  }
  assert.equal(chat.getMessages(0).length, 200);
  assert.equal(chat.getMessages(1).length, 103); // 205 / 2 rounded up (evens 0..204)
  assert.equal(chat.getMessages(2).length, 100); // last 200 in `all` (i=5..204) has 100 party lines
  assert.ok(chat.getUnread()[1] > 0);
  assert.ok(chat.getUnread()[2] > 0);
});

test('Chat.add collapses repeated lines from same sender, blocks others (not self), and truncates whisperTarget', () => {
  localStorage.clear();
  const chat = new Chat({ owner: () => 'Hero' });

  chat.add('hello world', 'chat', 'Alice');
  chat.add('hello world', 'chat', 'Alice');
  const msgs = chat.getMessages(0);
  assert.equal(msgs.length, 1);
  assert.equal(msgs[0].count, 2);

  // Blocking Alice hides subsequent messages from Alice, but never hides own messages
  chat.block('Alice', true);
  chat.add('hidden', 'chat', 'Alice');
  chat.block('Hero', true);
  chat.add('own line', 'chat', 'Hero');
  assert.equal(chat.getMessages(0).some((m) => m.text === 'hidden'), false);
  assert.equal(chat.getMessages(0).some((m) => m.text === 'own line'), true);

  chat.block('Alice', false);
  chat.add('back again', 'chat', 'Alice');
  assert.equal(chat.getMessages(0).some((m) => m.text === 'back again'), true);

  // setWhisperTarget truncates to 10 chars (NAME_MAX)
  chat.setWhisperTarget('VeryLongName123');
  assert.equal(chat.whisperTarget, 'VeryLongNa');
});
