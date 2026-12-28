import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const webPublic = path.resolve(here, '../public');
const mod = (rel) => import(pathToFileURL(path.resolve(webPublic, 'js', rel)).href);

if (!globalThis.Text) {
  globalThis.Text = class Text {
    constructor(data = '') { this.data = String(data); }
  };
}
if (!globalThis.window) {
  globalThis.window = {
    devicePixelRatio: 1,
    innerWidth: 1280,
    innerHeight: 720,
    addEventListener() {},
    removeEventListener() {},
  };
}
if (!globalThis.document) {
  globalThis.document = {
    createElement: (tag) => {
      if (tag === 'canvas') {
        return { getContext: () => ({ measureText: (s) => ({ width: String(s).length * 10 }) }) };
      }
      return { tagName: tag.toUpperCase(), style: {}, classList: { toggle() {} }, addEventListener() {} };
    },
    createTextNode: (t) => new globalThis.Text(t),
    addEventListener() {},
  };
}
if (!globalThis.getComputedStyle) {
  globalThis.getComputedStyle = () => ({
    fontStyle: 'normal',
    fontWeight: '400',
    fontSize: '12px',
    fontFamily: 'sans-serif',
  });
}

// #101: guildWindows.ts :: selectTab
test('#101 GuildWindow selectTab switches tabs, requests members/alliances once, and refreshes', async () => {
  const { GuildInfoWindow } = await mod('ui/guildWindows.js');
  let listCalls = 0;
  let allianceCalls = 0;
  let refreshCalls = 0;
  const win = Object.create(GuildInfoWindow.prototype);
  win.tab = 0;
  win.unionRequested = false;
  win.options = {
    guild: {
      heroMark: { allianceName: 'Allies' },
      requestList() { listCalls++; },
      requestAlliances() { allianceCalls++; },
    },
  };
  win.refresh = () => { refreshCalls++; };

  win.selectTab(1); // Tab.MEMBERS
  assert.equal(win.tab, 1);
  assert.equal(listCalls, 1);
  assert.equal(refreshCalls, 1);

  win.selectTab(2); // Tab.UNION
  assert.equal(win.tab, 2);
  assert.equal(allianceCalls, 1);
  assert.equal(win.unionRequested, true);
  assert.equal(refreshCalls, 2);

  win.selectTab(2); // second visit does not re-request alliances
  assert.equal(allianceCalls, 1);
  assert.equal(refreshCalls, 3);
});

// #102: world.ts :: indoors (via updateIndoorFade)
test('#102 world updateIndoorFade fades meshes out indoors and restores base look outdoors', async () => {
  const { updateIndoorFade } = await mod('world.js');
  const mesh = {
    visible: true,
    material: { transparent: false, depthWrite: true, opacity: 1, needsUpdate: false },
    userData: { baseLook: { transparent: false, depthWrite: true, opacity: 1 } },
  };
  const fade = { meshes: [mesh], indoors: (tile) => tile === 4, alpha: 1 };

  for (let i = 0; i < 60; i++) updateIndoorFade(fade, 4, 0.1);
  assert.equal(fade.alpha, 0);
  assert.equal(mesh.visible, false);
  assert.equal(mesh.material.transparent, true);
  assert.equal(mesh.material.depthWrite, false);

  for (let i = 0; i < 60; i++) updateIndoorFade(fade, 0, 0.1);
  assert.equal(fade.alpha, 1);
  assert.equal(mesh.visible, true);
  assert.equal(mesh.material.transparent, false);
  assert.equal(mesh.material.depthWrite, true);
  assert.equal(mesh.material.opacity, 1);
});

// #103: onboardingWindow.ts :: fill
test('#103 OnboardingWindow fill populates active progress, owed rewards, and done state', async () => {
  const { OnboardingWindow } = await mod('ui/onboardingWindow.js');
  let docUpdates = 0;
  const win = Object.create(OnboardingWindow.prototype);
  win.model = {};
  win.answer = { label: '' };
  win.button = { hidden: true, textContent: '' };
  win.wanted = false;
  win.doc = { update() { docUpdates++; } };
  win.options = {};
  win.stepOf = (id) => (id === 's2' ? { id: 's2', kind: 'kill', optional: true, hintEn: 'Hunt', hintVi: 'Săn', reward: { zen: 100, coins: 0, coinType: 0, items: [] } } : undefined);
  win.stepTitle = (s) => `Step ${s.id}`;
  win.whereText = () => 'Lorencia (10, 20).';
  win.reward = (r) => (r.zen ? `Reward: ${r.zen} Zen` : '');
  win.kitItems = (items) => `${items.length} items`;
  win.state = {
    status: 'active',
    done: 1,
    total: 3,
    current: { id: 's2', value: 2, target: 4, where: { map: 0, x: 10, y: 20 } },
    steps: [{ id: 's1', done: true, skipped: false, optional: false }, { id: 's2', done: false, skipped: false, optional: true }],
    final: { zen: 500, coins: 0, coinType: 0, items: [] },
    owed: [{ kind: 'kit', zen: 250, coins: 0, coinType: 0, items: [{ id: 1 }], buffMinutes: 30 }],
  };

  win.fill();
  assert.equal(win.model.running, true);
  assert.equal(win.model.can_skip_step, true);
  assert.equal(win.model.width, '50%');
  assert.equal(win.model.has_steps, true);
  assert.equal(win.model.has_owed, true);
  assert.match(win.model.owed[0].line, /250 Zen/);
  assert.equal(win.button.hidden, false);
  assert.equal(docUpdates, 1);

  win.state = { status: 'done', done: 3, total: 3, steps: [], final: { zen: 0, coins: 0, coinType: 0, items: [] }, owed: [] };
  win.fill();
  assert.equal(win.model.running, false);
  assert.equal(win.button.hidden, true);
  assert.ok(win.model.status_text.length > 0);
});

// #104: nativeText.ts :: runMarquees
test('#104 nativeText runMarquees truncates overflowing resting text with ellipsis', async () => {
  const { runMarquees } = await mod('ui/nativeText.js');
  const textNode = new globalThis.Text('VeryLongItemNameThatOverflows');
  const el = {
    firstChild: textNode,
    childNodes: [textNode],
    offsetParent: {},
    clientWidth: 80,
    scrollLeft: 0,
    classList: { toggle() {} },
    getBoundingClientRect: () => ({ left: 100, top: 100, right: 180, bottom: 120 }),
  };
  const root = { querySelectorAll: () => [el] };

  const scrolling = runMarquees(root, 1);
  assert.equal(scrolling, false);
  assert.ok(textNode.data.endsWith('..'), `expected ellipsis, got "${textNode.data}"`);
  assert.ok(textNode.data.length < 'VeryLongItemNameThatOverflows'.length);
});

// #105: pets.ts :: riderAction
test('#105 Mount riderAction selects flying dinorant actions in Tarkan and ground actions for uniria', async () => {
  const fs = await import('node:fs');
  const dataRoot = path.resolve(here, '../../../client/src/bin/Data');
  const resolveDataFile = (urlPath) => {
    const rel = urlPath.replace(/^\/?data\//, '');
    let cur = dataRoot;
    for (const part of rel.split('/')) {
      if (!part || !fs.existsSync(cur)) return null;
      const match = fs.readdirSync(cur).find((e) => e.toLowerCase() === part.toLowerCase());
      if (!match) return null;
      cur = path.join(cur, match);
    }
    return cur;
  };
  const origFetch = globalThis.fetch;
  globalThis.fetch = async (url) => {
    const clean = String(url).split('?')[0];
    const full = clean.startsWith('/data/') ? resolveDataFile(clean) : null;
    if (!full || !fs.existsSync(full)) return { ok: false, status: 404, arrayBuffer: async () => new ArrayBuffer(0) };
    const buf = fs.readFileSync(full);
    return { ok: true, status: 200, arrayBuffer: async () => buf.buffer.slice(buf.byteOffset, buf.byteOffset + buf.byteLength) };
  };
  try {
    const { createCompanion } = await mod('game/pets.js');
    const { PlayerActions: A } = await mod('game/combatLook.js');
    const TARKAN = 8;

    const dino = await createCompanion('dinorant');
    assert.ok(dino, 'dinorant companion created from disk data');
    dino.riderAction({ action: A.STOP_MALE, mapNumber: TARKAN });
    assert.equal(dino.action, 1);
    assert.equal(dino.velocity, 0.34);

    dino.riderAction({ action: A.WALK_MALE, mapNumber: TARKAN });
    assert.equal(dino.action, 3);

    dino.riderAction({ action: A.SKILL_RIDER, mapNumber: TARKAN });
    assert.equal(dino.action, 7);

    const uniria = await createCompanion('uniria');
    assert.ok(uniria, 'uniria companion created from disk data');
    uniria.riderAction({ action: A.WALK_MALE, mapNumber: TARKAN });
    assert.equal(uniria.action, 2);
    uniria.riderAction({ action: A.ATTACK_FIST, mapNumber: TARKAN });
    assert.equal(uniria.action, 3);
  } finally {
    globalThis.fetch = origFetch;
  }
});

// #106: quests.ts :: setRequestReward
test('#106 QuestLog setRequestReward parses extended quest packet and rejects short buffers', async () => {
  const { QuestLog } = await mod('game/quests.js');
  const qm = Object.create(QuestLog.prototype);
  qm.requestRewards = new Map();

  assert.equal(qm.setRequestReward(new Uint8Array([0xc2, 0, 10])), null);

  const bytes = new Uint8Array(152 + 24);
  const view = new DataView(bytes.buffer);
  bytes[0] = 0xc2;
  bytes[5] = 0; // requestCount
  bytes[6] = 1; // rewardCount
  bytes[7] = 0; // randomCount
  view.setUint16(8, 2, true);  // number
  view.setUint16(10, 1, true); // group
  bytes[152] = 1; // Reward.ZEN
  view.setUint32(152 + 4, 5000, true);

  const index = qm.setRequestReward(bytes);
  assert.ok(index !== null);
  const stored = qm.requestRewards.get(index);
  assert.ok(stored);
  assert.equal(stored.generalRewardCount, 1);
  assert.equal(stored.rewards[0].value, 5000);
});

// #107: duelWindows.ts :: get isOpen
test('#107 duelWindows isOpen reflects current question or open document', async () => {
  const { DuelDialog, DuelScoreHud, DuelWatchWindow, DuelWatchFrame } = await mod('ui/duelWindows.js');

  const dialog = Object.create(DuelDialog.prototype);
  dialog.current = null;
  assert.equal(dialog.isOpen, false);
  dialog.current = { caption: '', lines: [], cancellable: false, bold: [], resolve() {} };
  assert.equal(dialog.isOpen, true);

  for (const Cls of [DuelScoreHud, DuelWatchWindow, DuelWatchFrame]) {
    const win = Object.create(Cls.prototype);
    win.doc = null;
    assert.equal(win.isOpen, false);
    win.doc = {};
    assert.equal(win.isOpen, true);
  }
});

// #108: combatEffects.ts :: addBloodPool
test('#108 DeathEffects addBloodPool creates terrain-lifted blood mesh, updates opacity, and disposes', async () => {
  const { DeathEffects } = await mod('game/combatEffects.js');
  const added = [];
  const pieces = new Set();
  const ce = Object.create(DeathEffects.prototype);
  ce.root = { add: (m) => added.push(m) };
  ce.pieces = pieces;
  ce.options = { heightAt: () => 10 };

  const origFetch = globalThis.fetch;
  globalThis.fetch = async () => ({ ok: false, status: 404, arrayBuffer: async () => new ArrayBuffer(0) });
  try {
    ce.addBloodPool(100, 200, 5, 45, 2);
    assert.equal(added.length, 1);
    assert.equal(pieces.size, 1);
    const pos = added[0].geometry.getAttribute('position');
    assert.ok(pos.getZ(0) > 10, 'blood pool vertices lift above terrain heightAt');

    const [piece] = [...pieces];
    assert.equal(piece.update(1), true);
    assert.equal(piece.update(10000), false);
    let removed = false;
    added[0].removeFromParent = () => { removed = true; };
    piece.dispose();
    assert.equal(removed, true);
  } finally {
    globalThis.fetch = origFetch;
  }
});
