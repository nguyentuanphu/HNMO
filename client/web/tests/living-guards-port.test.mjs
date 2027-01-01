import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { redactBugReportSecrets } from '../public/js/ui/bugReportWindow.js';
import { Inventory } from '../public/js/game/inventory.js';
import { Connection } from '../public/js/net/connection.js';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const REPO = path.resolve(HERE, '..', '..', '..');

test('redactBugReportSecrets strips Bearer tokens, cookies, secret kv pairs, and emails', () => {
  const raw = 'Authorization: Bearer abc.def.ghi Cookie: sid=123 password=hunter2 token: xyz user@example.com';
  const clean = redactBugReportSecrets(raw);
  assert.doesNotMatch(clean, /abc\.def\.ghi/);
  assert.doesNotMatch(clean, /sid=123/);
  assert.doesNotMatch(clean, /hunter2/);
  assert.doesNotMatch(clean, /xyz/);
  assert.doesNotMatch(clean, /user@example\.com/);
});

test('Inventory.cellsOf accepts every item size in S6.3 and Classic items.csv (including 5x3 wings and 5x2 Satan) and rejects invalid spans', () => {
  const bag = { columns: 8, rows: 8, firstSlot: 12 };
  assert.equal(Inventory.cellsOf(bag, NaN, { width: 1, height: 1 }), null);
  assert.equal(Inventory.cellsOf(bag, 12, { width: 0, height: 1 }), null);
  assert.equal(Inventory.cellsOf(bag, 12, { width: 9, height: 1 }), null);
  assert.equal(Inventory.cellsOf(bag, 12, { width: 1, height: 9 }), null);
  assert.equal(Inventory.cellsOf(bag, 12, { width: 1, height: NaN }), null);

  for (const season of ['s6', 'classic']) {
    const csvPath = path.join(REPO, 'server', 'tests', 'HNMO.Persistence.Initialization.Tests', 'DataTableReference', season, 'items.csv');
    const lines = fs.readFileSync(csvPath, 'utf8').trim().split(/\r?\n/);
    const headers = lines[0].split(',');
    const wIdx = headers.indexOf('Width');
    const hIdx = headers.indexOf('Height');
    assert.ok(wIdx >= 0 && hIdx >= 0, `${season} items.csv has Width/Height columns`);
    const seenSizes = new Set();
    for (const line of lines.slice(1)) {
      const cols = line.split(',');
      const width = Number(cols[wIdx]);
      const height = Number(cols[hIdx]);
      if (!width || !height) continue;
      seenSizes.add(`${width}x${height}`);
      const cells = Inventory.cellsOf(bag, bag.firstSlot, { width, height });
      assert.ok(Array.isArray(cells) && cells.length === width * height, `${season} ${width}x${height} must fit in 8x8 bag`);
    }
    assert.ok(seenSizes.has('5x3'), `${season} items.csv includes 5x3 wings`);
    assert.ok(seenSizes.has('5x2'), `${season} items.csv includes 5x2 Satan`);
  }
});

test('Connection.close keeps onclose so leaving to the server list fires onClose, rejects waiters, and allows logging in again', async () => {
  const prevWs = globalThis.WebSocket;
  const sockets = [];
  globalThis.WebSocket = class FakeWs {
    constructor(url) {
      this.url = url;
      this.readyState = 1;
      sockets.push(this);
      queueMicrotask(() => this.onopen?.());
    }
    send() {}
    close() { this.onclose?.(); }
  };
  try {
    const conn1 = new Connection('ws://127.0.0.1:1', { host: '127.0.0.1', port: 55901 });
    let closedCount = 0;
    conn1.onClose = () => { closedCount += 1; };
    await conn1.open();
    const waiter = conn1.waitFor(0x01, undefined, 5000);
    conn1.close();
    assert.equal(closedCount, 1);
    await assert.rejects(waiter, /closed/i);

    const conn2 = new Connection('ws://127.0.0.1:1', { host: '127.0.0.1', port: 55901 });
    await conn2.open();
    assert.equal(sockets.length, 2);
    conn2.close();
  } finally {
    globalThis.WebSocket = prevWs;
  }
});
