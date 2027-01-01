import test from 'node:test';
import assert from 'node:assert/strict';

globalThis.Text = /** @type {any} */ (class {});
globalThis.Element = /** @type {any} */ (class {});
globalThis.Document = /** @type {any} */ (class {});
globalThis.DocumentFragment = /** @type {any} */ (class {});
globalThis.MutationObserver = /** @type {any} */ (class { observe() {} disconnect() {} });
globalThis.fetch = /** @type {any} */ (async () => ({ ok: true, status: 200, json: async () => ({ texts: {} }) }));
globalThis.document = /** @type {any} */ ({
  querySelectorAll: () => [],
  createTreeWalker: () => ({ nextNode: () => null }),
  documentElement: { lang: 'en' },
});

import {
  AutoPlayPrefsClient,
  decodeAutoPlayPrefsResponse,
  encodeAutoPlayPrefsQuery,
  encodeAutoPlayPrefsSave,
} from '../public/js/game/autoPlayPrefs.js';
import { setLanguage } from '../public/js/i18n.js';

function makeF585(payload) {
  const json = new TextEncoder().encode(JSON.stringify(payload));
  const buf = new Uint8Array(5 + json.length);
  buf[0] = 0xc2;
  buf[1] = (buf.length >> 8) & 0xff;
  buf[2] = buf.length & 0xff;
  buf[3] = 0xf5;
  buf[4] = 0x85;
  buf.set(json, 5);
  return buf;
}

test('autoMapProgression and autoJoinEvents default false and hidden when host disallows', () => {
  const sent = [];
  const client = new AutoPlayPrefsClient((b) => { sent.push(b); });
  assert.equal(client.state.autoMapProgression, false);
  assert.equal(client.state.autoJoinEvents, false);
  assert.equal(client.state.allowAutoMapProgression, false);
  assert.equal(client.state.allowAutoJoinEvents, false);

  client.query();
  assert.equal(sent.length, 1);
  assert.equal(sent[0][3], 0xf5);
  assert.equal(sent[0][4], 0x84);
  assert.deepEqual(JSON.parse(new TextDecoder().decode(sent[0].subarray(5))), { queryOnly: true });
});

test('toggling autoMapProgression/autoJoinEvents sends F5 84 preserving existing prefs', () => {
  const sent = [];
  const client = new AutoPlayPrefsClient((b) => { sent.push(b); });
  client.handlePacket(makeF585({
    ok: true,
    error: null,
    autoStatEnabled: true,
    strPercent: 60,
    agiPercent: 40,
    vitPercent: 0,
    enePercent: 0,
    cmdPercent: 0,
    antiPkRetreat: true,
    autoMapProgression: false,
    autoJoinEvents: false,
    allowAutoMapProgression: true,
    allowAutoJoinEvents: true,
  }));
  assert.equal(client.state.allowAutoMapProgression, true);
  assert.equal(client.state.allowAutoJoinEvents, true);

  client.setSwitch('autoMapProgression', true);
  assert.equal(client.state.autoMapProgression, true);
  const req1 = JSON.parse(new TextDecoder().decode(sent[0].subarray(5)));
  assert.deepEqual(req1, { autoMapProgression: true }, 'only the changed choice is sent; the server keeps the others');
  assert.equal(client.state.strPercent, 60);
  assert.equal(client.state.antiPkRetreat, true);
});

test('a player without a split can switch every choice: no zero shares are sent', () => {
  const sent = [];
  const client = new AutoPlayPrefsClient((b) => { sent.push(b); });
  for (const key of ['autoStatEnabled', 'antiPkRetreat', 'autoMapProgression', 'autoJoinEvents', 'autoReset', 'afkSummary']) {
    client.setSwitch(key, true);
    assert.deepEqual(JSON.parse(new TextDecoder().decode(sent.at(-1).subarray(5))), { [key]: true });
  }
  client.setSplit({ strPercent: 40, agiPercent: 40, vitPercent: 20, enePercent: 0, cmdPercent: 0 });
  assert.deepEqual(JSON.parse(new TextDecoder().decode(sent.at(-1).subarray(5))),
    { strPercent: 40, agiPercent: 40, vitPercent: 20, enePercent: 0, cmdPercent: 0 });
});

test('auto reset and the summary come from the server, with what the host allows', () => {
  const client = new AutoPlayPrefsClient(() => true);
  assert.equal(client.state.afkSummary, true);
  assert.equal(client.state.allowAutoReset, false);
  client.handlePacket(makeF585({ ok: true, autoReset: true, afkSummary: false, allowAutoStat: true, allowAntiPkRetreat: true, allowAutoReset: true, allowAfkSummary: true }));
  assert.equal(client.state.autoReset, true);
  assert.equal(client.state.afkSummary, false);
  for (const key of ['allowAutoStat', 'allowAntiPkRetreat', 'allowAutoReset', 'allowAfkSummary']) assert.equal(client.state[key], true);
});

test('save_failed response reverts switch back and surfaces short EN/VI message', async () => {
  const messages = [];
  const sent = [];
  const client = new AutoPlayPrefsClient((b) => { sent.push(b); }, (msg) => messages.push(msg));
  client.handlePacket(makeF585({
    ok: true,
    autoMapProgression: false,
    autoJoinEvents: false,
    allowAutoMapProgression: true,
    allowAutoJoinEvents: true,
  }));

  await setLanguage('en');
  client.setSwitch('autoJoinEvents', true);
  assert.equal(client.state.autoJoinEvents, true);

  client.handlePacket(makeF585({
    ok: false,
    error: 'save_failed',
    autoMapProgression: false,
    autoJoinEvents: false,
    allowAutoMapProgression: true,
    allowAutoJoinEvents: true,
  }));
  assert.equal(client.state.autoJoinEvents, false);
  assert.equal(messages.length, 1);
  assert.match(messages[0], /Could not save Auto Play choice/i);

  await setLanguage('vi');
  client.setSwitch('autoMapProgression', true);
  client.handlePacket(makeF585({
    ok: false,
    error: 'save_failed',
    autoMapProgression: false,
    autoJoinEvents: false,
  }));
  assert.equal(client.state.autoMapProgression, false);
  assert.match(messages[1], /Không lưu được lựa chọn Auto Play/i);
});

test('encode/decode roundtrip handles trailing NUL bytes gracefully', () => {
  const query = encodeAutoPlayPrefsQuery();
  assert.equal(query[3], 0xf5);
  assert.equal(query[4], 0x84);
  const save = encodeAutoPlayPrefsSave({
    autoStatEnabled: false, strPercent: 0, agiPercent: 0, vitPercent: 0, enePercent: 0, cmdPercent: 0,
    antiPkRetreat: false, autoMapProgression: true, autoJoinEvents: true,
    allowAutoMapProgression: true, allowAutoJoinEvents: true,
  });
  assert.equal(save[4], 0x84);
  const pkt = makeF585({ ok: true, autoMapProgression: true, autoJoinEvents: false });
  const withNul = new Uint8Array(pkt.length + 1);
  withNul.set(pkt);
  const decoded = decodeAutoPlayPrefsResponse(withNul);
  assert.ok(decoded);
  assert.equal(decoded.ok, true);
  assert.equal(decoded.state.autoMapProgression, true);
  assert.equal(decoded.state.autoJoinEvents, false);
});
