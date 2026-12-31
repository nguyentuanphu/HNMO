// Unit tests of the sweep's classifier (response-evidence.ts). Run: node --test tools/local-checks/npc-sweep/response-evidence.test.mjs
// (Node 22.18+ reads the TypeScript file directly.)
import test from 'node:test';
import assert from 'node:assert/strict';
import { classifyAttempt, classifyDeferred, decodeWire, WINDOW_UI, WINDOW_NOT_SUPPORTED, WANDERING_NPCS, CLIENT_DIALOG_NPCS } from './response-evidence.ts';

const ID = 0x01f4;     // the target's runtime id (500)
const OTHER = 0x01f5;  // a same-type NPC next to it
const TYPE = 371;

const target = (extra = {}) => ({ season: 'S6', map: 0, instance: null, spawnKey: `0:${TYPE}:140,125`, x: 140, y: 125, npcType: TYPE, runtimeId: ID, name: 'Leo the Helper', ...extra });
const baseline = (extra = {}) => ({ seq: 100, gen: 2, mapNumber: 0, heroCell: { x: 140, y: 125 }, worldReady: true, staleUi: [], ...extra });
const pick = (extra = {}) => ({ clicked: true, pickedId: ID, pickedKind: 'npc', pickedNpcType: TYPE, inView: true, ...extra });

let seq = 100;
const frame = (dir, bytes, extra = {}) => ({ dir, seq: ++seq, gen: 2, bytes, ...extra });
const talk = (id = ID, extra = {}) => frame('tx', [0xc3, 5, 0x30, id >> 8, id & 0xff], extra);
const ascii = (s) => [...Buffer.from(s, 'utf8'), 0];
const objectMessage = (id, message, extra = {}) => frame('rx', [0xc1, 6 + message.length, 0x01, (id >> 8) | 0x80, id & 0xff, ...ascii(message)], extra);
const windowAnswer = (kind, extra = {}) => frame('rx', [0xc3, 11, 0x30, kind, 0, 0, 0, 0, 0, 0, 0], extra);
const chat = (message, extra = {}) => frame('rx', [0xc1, 20, 0x00, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, ...ascii(message)], extra);
const mapChanged = (extra = {}) => frame('rx', [0xc3, 15, 0x1c, 0x0f, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], extra);
const event = (extra = {}) => frame('rx', [0xc1, 6, 0xbf, 0x01, 0, 0], extra);

const obs = (wire, extra = {}) => ({
  baseline: baseline(), pick: pick(), path: 'ok', wire, uiAfter: [], chatAfter: [], balloons: [], domBalloonText: null,
  mapAfter: 0, heroCellAfter: { x: 140, y: 126 }, ...extra,
});
const fresh = () => { seq = 100; };
const kinds = (verdict) => verdict.noise.map((n) => n.kind);

test('decodeWire reads the talk request, the object message (id & 0x7fff) and the window answer', () => {
  fresh();
  assert.deepEqual(decodeWire(talk(ID)), { kind: 'talk', npcId: ID });
  assert.deepEqual(decodeWire(objectMessage(ID, 'Hello')), { kind: 'objectMessage', objectId: ID, text: 'Hello' });
  assert.deepEqual(decodeWire(windowAnswer(2)), { kind: 'npcWindow', window: 2 });
  assert.equal(decodeWire(mapChanged()).kind, 'mapChanged');
  assert.deepEqual(decodeWire(chat('Welcome to Lorencia.')), { kind: 'chat', text: 'Welcome to Lorencia.' });
});

test('PASS: baseline, right pick, right request, an ObjectMessage of this NPC, the balloon over it and in the page', () => {
  fresh();
  const wire = [talk(), objectMessage(ID, 'Welcome, traveller.')];
  const v = classifyAttempt(target(), obs(wire, { balloons: [{ id: ID, name: 'Leo', text: 'Welcome, traveller.' }], domBalloonText: 'Welcome, traveller.' }));
  assert.equal(v.class, 'PASS', v.reason);
});

test('PASS: a window answer with the UI of its kind (merchant delay: the request, then 500 ms later the window)', () => {
  fresh();
  const wire = [talk(), windowAnswer(2)];
  assert.deepEqual(WINDOW_UI[2], ['rml-storage']);
  assert.equal(classifyAttempt(target(), obs(wire, { uiAfter: ['rml-storage'] })).class, 'PASS');
});

test('regression: "Welcome to ..." alone is not a reply (Christine 545 was wrongly OK)', () => {
  fresh();
  const wire = [talk(), chat('Welcome to Elbeland.')];
  const v = classifyAttempt(target(), obs(wire, { chatAfter: ['Welcome to Elbeland.'] }));
  assert.equal(v.class, 'NO_CORRELATED_REPLY');
  assert.deepEqual(kinds(v), ['welcome']);
});

test('regression: a warp, an event packet, background chat and an old window prove nothing', () => {
  fresh();
  const wire = [talk(), mapChanged(), event(), chat('someone: hi')];
  const v = classifyAttempt(target(), obs(wire, { uiAfter: ['rml-my_inventory'] }));
  assert.equal(v.class, 'NO_CORRELATED_REPLY');
  assert.deepEqual(kinds(v).sort(), ['background chat', 'event', 'warp']);
});

test('regression: an old window left open at the baseline is a probe error, not a window of this NPC', () => {
  fresh();
  const v = classifyAttempt(target(), obs([talk(), windowAnswer(2)], { baseline: baseline({ staleUi: ['rml-storage'] }), uiAfter: ['rml-storage'] }));
  assert.equal(v.class, 'PROBE_ERROR');
  assert.match(v.reason, /still open/);
});

test('regression: the same window open before the click and after it is not new (no baseline staleness hidden by the filter)', () => {
  fresh();
  // The baseline was clean; the NPC's window answer came and the UI shows the old kind only -> wrong UI kind, not PASS.
  const v = classifyAttempt(target(), obs([talk(), windowAnswer(2)], { uiAfter: ['rml-mix_inventory'] }));
  assert.equal(v.class, 'RENDERING');
  assert.match(v.reason, /expected rml-storage/);
});

test('regression: the same-type NPC next to it answers (wrong object id) -> no correlated reply', () => {
  fresh();
  const wire = [talk(), objectMessage(OTHER, 'I am the neighbour.')];
  const v = classifyAttempt(target(), obs(wire, { balloons: [{ id: OTHER, name: 'Leo', text: 'I am the neighbour.' }] }));
  assert.equal(v.class, 'NO_CORRELATED_REPLY');
  assert.deepEqual(kinds(v), ['objectMessage']);
});

test('regression: the click picked the same-type neighbour -> HITBOX', () => {
  fresh();
  const v = classifyAttempt(target(), obs([talk(OTHER), objectMessage(OTHER, 'Hi')], { pick: pick({ pickedId: OTHER }) }));
  assert.equal(v.class, 'HITBOX');
  assert.match(v.reason, new RegExp(`#${OTHER}`));
});

test('regression: the click picked a monster or nothing -> HITBOX', () => {
  fresh();
  assert.equal(classifyAttempt(target(), obs([], { pick: pick({ pickedId: null, pickedKind: null, pickedNpcType: null }) })).class, 'HITBOX');
  assert.equal(classifyAttempt(target(), obs([], { pick: pick({ pickedKind: 'monster' }) })).class, 'HITBOX');
  assert.equal(classifyAttempt(target(), obs([], { pick: { clicked: false, pickedId: null, pickedKind: null, pickedNpcType: null, inView: false, reason: 'off_camera' } })).class, 'HITBOX');
});

test('PACKET_SEND: no request, or a request for another NPC id', () => {
  fresh();
  assert.equal(classifyAttempt(target(), obs([])).class, 'PACKET_SEND');
  fresh();
  const v = classifyAttempt(target(), obs([talk(OTHER)]));
  assert.equal(v.class, 'PACKET_SEND');
  assert.match(v.reason, new RegExp(String(OTHER)));
});

test('PATHFINDING: the walk timed out and nothing was sent', () => {
  fresh();
  assert.equal(classifyAttempt(target(), obs([], { path: 'timeout' })).class, 'PATHFINDING');
});

test('regression: a late window answer before this probe\'s request cannot be attributed -> PROBE_ERROR', () => {
  fresh();
  const wire = [windowAnswer(3), talk(), chat('x')];
  const v = classifyAttempt(target(), obs(wire));
  assert.equal(v.class, 'PROBE_ERROR');
  assert.match(v.reason, /late reply/);
});

test('regression: requests to two NPCs in one window -> PROBE_ERROR (the answer has no id to attribute it)', () => {
  fresh();
  const v = classifyAttempt(target(), obs([talk(OTHER), talk(), windowAnswer(2)], { uiAfter: ['rml-storage'] }));
  assert.equal(v.class, 'PROBE_ERROR');
});

test('regression: a reconnect after the baseline (a new connection generation) -> PROBE_ERROR', () => {
  fresh();
  const v = classifyAttempt(target(), obs([talk(), objectMessage(ID, 'Hi', { gen: 3 })]));
  assert.equal(v.class, 'PROBE_ERROR');
  assert.match(v.reason, /reconnect/);
});

test('cursor: frames at or before the baseline are ignored (a talk and a reply of an earlier probe)', () => {
  fresh();
  const old = [talk(ID, { seq: 90 }), objectMessage(ID, 'Old', { seq: 91 })];
  const v = classifyAttempt(target(), obs(old, { balloons: [{ id: ID, name: 'Leo', text: 'Old' }], domBalloonText: 'Old' }));
  assert.equal(v.class, 'PACKET_SEND');
});

test('probe errors: no baseline, baseline before the world was ready, wrong map, observer lost, NPC not found', () => {
  fresh();
  assert.equal(classifyAttempt(target(), obs([], { baseline: null })).class, 'PROBE_ERROR');
  assert.equal(classifyAttempt(target(), obs([], { baseline: baseline({ worldReady: false }) })).class, 'PROBE_ERROR');
  assert.equal(classifyAttempt(target(), obs([], { baseline: baseline({ mapNumber: 3 }) })).class, 'PROBE_ERROR');
  assert.equal(classifyAttempt(target(), obs([], { observerLost: true })).class, 'PROBE_ERROR');
  assert.equal(classifyAttempt(target({ runtimeId: null }), obs([])).class, 'PROBE_ERROR');
});

test('regression: the balloon over the wrong speaker, or with other text, or missing in the page -> RENDERING', () => {
  fresh();
  const wire = [talk(), objectMessage(ID, 'Hello there')];
  const wrongSpeaker = classifyAttempt(target(), obs(wire, { balloons: [{ id: OTHER, name: 'Leo', text: 'Hello there' }], domBalloonText: 'Hello there' }));
  assert.equal(wrongSpeaker.class, 'RENDERING');
  assert.match(wrongSpeaker.reason, /not the speaker/);
  assert.equal(classifyAttempt(target(), obs(wire, { balloons: [{ id: ID, name: 'Leo', text: 'Something else' }] })).class, 'RENDERING');
  assert.equal(classifyAttempt(target(), obs(wire, { balloons: [{ id: ID, name: 'Leo', text: 'Hello there' }], domBalloonText: null })).class, 'RENDERING', 'in view: the page must show it');
  assert.equal(classifyAttempt(target(), obs(wire, { balloons: [{ id: ID, name: 'Leo', text: 'Hello there' }], domBalloonText: 'Hello there' })).class, 'PASS');
  // Out of view: the balloon list is enough, the page has no label to read.
  assert.equal(classifyAttempt(target(), obs(wire, { pick: pick({ inView: false }), balloons: [{ id: ID, name: 'Leo', text: 'Hello there' }] })).class, 'PASS');
});

test('regression: the right packet but no UI, or the UI of another kind -> RENDERING; a kind with no expectation -> UNIMPLEMENTED', () => {
  fresh();
  assert.equal(classifyAttempt(target(), obs([talk(), windowAnswer(2)])).class, 'RENDERING');
  fresh();
  assert.equal(classifyAttempt(target(), obs([talk(), windowAnswer(2)], { uiAfter: ['rml-blood_castle_enter'] })).class, 'RENDERING');
  fresh();
  assert.equal(classifyAttempt(target(), obs([talk(), windowAnswer(5)])).class, 'UNIMPLEMENTED');
  fresh();
  assert.equal(classifyAttempt(target({ expectedUi: ['rml-my_shop'] }), obs([talk(), windowAnswer(5)], { uiAfter: ['rml-my_shop'] })).class, 'PASS');
});

test('UNIMPLEMENTED: the server says it is not implemented; EXPECTED_REFUSAL: the refusal this NPC gives on purpose', () => {
  fresh();
  const v = classifyAttempt(target(), obs([talk(), chat('Talking to Delgado is not implemented yet.')], { chatAfter: ['Talking to Delgado is not implemented yet.'] }));
  assert.equal(v.class, 'UNIMPLEMENTED');
  fresh();
  const vNew = classifyAttempt(target(), obs([talk(), chat('This NPC has nothing to say right now.')], { chatAfter: ['This NPC has nothing to say right now.'] }));
  assert.equal(vNew.class, 'UNIMPLEMENTED');
  fresh();
  const r = classifyAttempt(target({ expectedRefusal: /level should be at least/i }), obs([talk(), chat('Your level should be at least level 6')], { chatAfter: ['Your level should be at least level 6'] }));
  assert.equal(r.class, 'EXPECTED_REFUSAL');
  fresh();
  assert.equal(classifyAttempt(target(), obs([talk(), chat('Your level should be at least level 6')], { chatAfter: ['Your level should be at least level 6'] })).class, 'NO_CORRELATED_REPLY', 'a refusal nobody expected is not an answer');
});

test('DEFERRED_INSTANCE: instance NPCs are not probed', () => {
  assert.equal(classifyDeferred(target({ instance: 'Blood Castle 1' })).class, 'DEFERRED_INSTANCE');
  assert.equal(classifyDeferred(target({ deferredInstance: true })).class, 'DEFERRED_INSTANCE');
  assert.equal(classifyDeferred(target()), null);
  assert.equal(classifyAttempt(target({ instance: 'x' }), obs([])).class, 'DEFERRED_INSTANCE');
});

test('transition: needs a server MapChanged after the request, a map that differs from the baseline, and the right cell', () => {
  fresh();
  const gate = target({ expectedTransition: { toMap: 39, toCell: { x: 100, y: 100 }, tolerance: 3 } });
  const ok = classifyAttempt(gate, obs([talk(), mapChanged()], { mapAfter: 39, heroCellAfter: { x: 101, y: 99 } }));
  assert.equal(ok.class, 'PASS', ok.reason);
  fresh();
  assert.equal(classifyAttempt(gate, obs([talk(), mapChanged()], { mapAfter: 39, heroCellAfter: { x: 10, y: 10 } })).class, 'NO_CORRELATED_REPLY', 'wrong cell');
  fresh();
  assert.equal(classifyAttempt(gate, obs([talk(), mapChanged()], { mapAfter: 12 })).class, 'NO_CORRELATED_REPLY', 'wrong map');
});

test('regression: a transition the test set up itself (baseline already on the target map, or the warp came before the request) is no proof', () => {
  fresh();
  const gate = target({ map: 39, expectedTransition: { toMap: 39 } });
  const setup = classifyAttempt(gate, obs([talk(), mapChanged()], { baseline: baseline({ mapNumber: 39 }), mapAfter: 39 }));
  assert.equal(setup.class, 'PROBE_ERROR');
  fresh();
  const early = target({ expectedTransition: { toMap: 39 } });
  // /move before the baseline: its MapChanged is behind the cursor, so no server warp follows the request.
  const frames = [mapChanged({ seq: 95 }), talk(), objectMessage(ID, 'Hmm')];
  const v = classifyAttempt(early, obs(frames, { mapAfter: 39, balloons: [{ id: ID, name: 'G', text: 'Hmm' }], domBalloonText: 'Hmm' }));
  assert.equal(v.class, 'PASS', 'a talk that only shows a dialog is a dialog; the warp is judged when it comes');
  fresh();
  const none = classifyAttempt(early, obs([mapChanged({ seq: 95 }), talk()], { mapAfter: 39 }));
  assert.equal(none.class, 'NO_CORRELATED_REPLY', 'the map changed before the baseline, and nothing after the request moved the hero');
});

test('the Kanturu dialog: a D1 00 answer needs the expected UI', () => {
  fresh();
  const gateway = target({ npcType: 367, expectedUi: ['rml-kanturu_enter'] });
  const wire = [talk(), frame('rx', [0xc1, 12, 0xd1, 0x00, 4, 1, 1, 0, 0, 0, 0, 0])];
  assert.equal(classifyAttempt(gateway, obs(wire, { pick: pick({ pickedNpcType: 367 }), uiAfter: ['rml-kanturu_enter'] })).class, 'PASS');
  fresh();
  const none = classifyAttempt(gateway, obs([talk(), frame('rx', [0xc1, 12, 0xd1, 0x00, 4, 1, 1, 0, 0, 0, 0, 0])], { pick: pick({ pickedNpcType: 367 }), uiAfter: [] }));
  assert.equal(none.class, 'RENDERING');
});

test('window kinds: the shop is rml-npc_shop (the bag beside it is not the answer), not the player store purchase_shop', () => {
  fresh();
  const shop = classifyAttempt(target(), obs([talk(), windowAnswer(0)], { uiAfter: ['rml-my_inventory', 'rml-npc_shop'] }));
  assert.equal(shop.class, 'PASS', shop.reason);
  fresh();
  assert.equal(classifyAttempt(target(), obs([talk(), windowAnswer(1)], { uiAfter: ['rml-my_inventory', 'rml-npc_shop'] })).class, 'PASS');
  fresh();
  const bagOnly = classifyAttempt(target(), obs([talk(), windowAnswer(0)], { uiAfter: ['rml-my_inventory'] }));
  assert.equal(bagOnly.class, 'RENDERING');
  assert.match(bagOnly.reason, /rml-npc_shop/);
  fresh();
  assert.equal(classifyAttempt(target(), obs([talk(), windowAnswer(0)], { uiAfter: ['rml-my_inventory', 'rml-purchase_shop'] })).class, 'RENDERING');
});

test('window kind 7 (Trainer 226) opens the mix window; kind 22 (Cherry Blossom) too', () => {
  fresh();
  assert.deepEqual(WINDOW_UI[7], ['rml-mix_inventory']);
  const trainer = classifyAttempt(target({ npcType: 226 }), obs([talk(), windowAnswer(7)], { uiAfter: ['rml-my_inventory', 'rml-mix_inventory'], pick: pick({ pickedNpcType: 226 }) }));
  assert.equal(trainer.class, 'PASS', trainer.reason);
  fresh();
  assert.deepEqual(WINDOW_UI[22], ['rml-mix_inventory']);
  assert.equal(classifyAttempt(target(), obs([talk(), windowAnswer(22)], { uiAfter: ['rml-mix_inventory'] })).class, 'PASS');
  fresh();
  const none = classifyAttempt(target(), obs([talk(), windowAnswer(22)], { uiAfter: [] }));
  assert.equal(none.class, 'RENDERING');
});

test('window kinds that ask first (Lahap 9, Julia 37, the Seed NPCs 23/24) pass with their dialog; the refinery 18 with its warning', () => {
  for (const [kind, ui] of [[9, 'rml-generic_menu_dialog'], [37, 'rml-generic_confirm_dialog'], [23, 'rml-generic_menu_dialog'], [24, 'rml-mix_inventory'], [18, 'rml-generic_confirm_dialog']]) {
    fresh();
    const v = classifyAttempt(target(), obs([talk(), windowAnswer(kind)], { uiAfter: [ui] }));
    assert.equal(v.class, 'PASS', `kind ${kind}: ${v.reason}`);
  }
});

test('window kinds the web does not support (Stat Re-Initializer 25, Lucky Item 38) are UNIMPLEMENTED with the reason, whatever opened', () => {
  for (const kind of Object.keys(WINDOW_NOT_SUPPORTED).map(Number)) {
    fresh();
    const v = classifyAttempt(target(), obs([talk(), windowAnswer(kind)], { uiAfter: ['rml-generic_confirm_dialog'] }));
    assert.equal(v.class, 'UNIMPLEMENTED');
    assert.match(v.reason, /not yet supported/);
  }
  assert.deepEqual(Object.keys(WINDOW_NOT_SUPPORTED).map(Number), [25, 38]);
});

test('wandering merchants out of their window: WANDERING_ABSENT after a confirmed warp, still a probe error without one; normal NPCs stay a probe error', () => {
  fresh();
  const absent = classifyAttempt(target({ npcType: 229, runtimeId: null, wandering: true }), obs([], { baseline: baseline({ worldReady: false }) }));
  assert.equal(absent.class, 'WANDERING_ABSENT', absent.reason);
  fresh();
  assert.equal(classifyAttempt(target({ npcType: 229, runtimeId: null, wandering: true }), obs([], { baseline: null })).class, 'PROBE_ERROR');
  fresh();
  assert.equal(classifyAttempt(target({ runtimeId: null }), obs([], { baseline: baseline({ worldReady: false }) })).class, 'PROBE_ERROR');
  assert.deepEqual([...WANDERING_NPCS].sort((a, b) => a - b), [229, 248, 250, 568]);
});

test('client-side dialog NPCs (Gatekeeper 408, Quarrel 407): the desktop opens its own dialog, the server is silent', () => {
  fresh();
  const gate = { npcType: 408, clientDialog: CLIENT_DIALOG_NPCS[408] };
  const ok = classifyAttempt(target(gate), obs([talk()], { uiAfter: ['rml-generic_confirm_dialog'], pick: pick({ pickedNpcType: 408 }) }));
  assert.equal(ok.class, 'PASS', ok.reason);
  fresh();
  const none = classifyAttempt(target(gate), obs([talk()], { pick: pick({ pickedNpcType: 408 }) }));
  assert.equal(none.class, 'UNIMPLEMENTED');
  assert.match(none.reason, /desktop opens its own dialog/);
  fresh();
  // an old dialog at the baseline is not the answer
  const stale = classifyAttempt(target(gate), obs([talk()], { baseline: baseline({ staleUi: ['rml-generic_confirm_dialog'] }), uiAfter: ['rml-generic_confirm_dialog'], pick: pick({ pickedNpcType: 408 }) }));
  assert.equal(stale.class, 'PROBE_ERROR');
});
