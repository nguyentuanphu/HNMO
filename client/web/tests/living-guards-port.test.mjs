import assert from 'node:assert/strict';
import test from 'node:test';
import { redactBugReportSecrets } from '../public/js/ui/bugReportWindow.js';
import { Inventory } from '../public/js/game/inventory.js';
import { Connection } from '../public/js/net/connection.js';

test('redactBugReportSecrets strips Bearer tokens, cookies, secret kv pairs, and emails', () => {
  const raw = 'Authorization: Bearer abc.def.ghi Cookie: sid=123 password=hunter2 token: xyz user@example.com';
  const clean = redactBugReportSecrets(raw);
  assert.doesNotMatch(clean, /abc\.def\.ghi/);
  assert.doesNotMatch(clean, /sid=123/);
  assert.doesNotMatch(clean, /hunter2/);
  assert.doesNotMatch(clean, /xyz/);
  assert.doesNotMatch(clean, /user@example\.com/);
});

test('Inventory.cellsOf rejects non-integer slots and invalid item spans', () => {
  const grid = { columns: 8, rows: 8, firstSlot: 12 };
  assert.equal(Inventory.cellsOf(grid, NaN, { width: 1, height: 1 }), null);
  assert.equal(Inventory.cellsOf(grid, 12, { width: 0, height: 1 }), null);
  assert.equal(Inventory.cellsOf(grid, 12, { width: 5, height: 1 }), null);
  assert.equal(Inventory.cellsOf(grid, 12, { width: 1, height: NaN }), null);
  assert.deepEqual(Inventory.cellsOf(grid, 12, { width: 2, height: 2 }), [12, 13, 20, 21]);
});

test('Connection.close detaches socket event handlers before closing', () => {
  const conn = new Connection('ws://127.0.0.1:1', { host: '127.0.0.1', port: 55901 });
  let closed = false;
  const fakeSocket = {
    onopen: () => {},
    onerror: () => {},
    onmessage: () => {},
    onclose: () => {},
    close: () => { closed = true; },
  };
  conn.socket = fakeSocket;
  conn.close();
  assert.equal(closed, true);
  assert.equal(fakeSocket.onopen, null);
  assert.equal(fakeSocket.onerror, null);
  assert.equal(fakeSocket.onmessage, null);
  assert.equal(fakeSocket.onclose, null);
});
