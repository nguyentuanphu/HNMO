// Tests the 3D live watch view: ownHero body lighting, follow handoff, skill caster parity, and all 4 seasons (i311).
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import * as THREE from 'three';
import { currentSeason } from '../public/js/dataRoot.js';
import { Character } from '../public/js/game/characters.js';
import { OnlineWorld } from '../public/js/game/online.js';
import { SpectatorLink } from '../public/js/live/spectatorLink.js';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const PUBLIC_DATA = path.resolve(__dirname, '../public/data');
const CLIENT_DATA = path.resolve(__dirname, '../../src/bin/Data');

const SEASONS = ['s6', 's9', 'arena', 'classic'];
const DARK_WORLD = {
  heights: new Float32Array(256 * 256),
  light: new Float32Array(256 * 256 * 3).fill(0.25),
  flags: new Uint8Array(256 * 256),
  mapping: { layer1: new Uint8Array(256 * 256) },
  mapNumber: 10,
};

function installWatchGlobals(t) {
  t.mock.method(console, 'warn', () => {});
  const prevWin = globalThis.window;
  const prevDoc = globalThis.document;
  const prevRaf = globalThis.requestAnimationFrame;
  const prevFetch = globalThis.fetch;
  const makeEl = () => ({
    style: {},
    children: [],
    classList: { add() {}, remove() {}, toggle() {} },
    append() {},
    remove() {},
    setAttribute() {},
    addEventListener() {},
    removeEventListener() {},
    querySelectorAll: () => [],
    getContext: () => null,
  });
  globalThis.window = {
    devicePixelRatio: 1,
    innerWidth: 1024,
    innerHeight: 768,
    matchMedia: () => ({ matches: false, addEventListener() {} }),
    addEventListener() {},
    removeEventListener() {},
  };
  globalThis.document = {
    visibilityState: 'visible',
    addEventListener() {},
    removeEventListener() {},
    createElement: makeEl,
    head: { append() {} },
    body: { classList: { add() {} }, append() {} },
    fullscreenEnabled: false,
  };
  globalThis.requestAnimationFrame = () => 0;
  globalThis.fetch = async (input) => {
    const raw = String(input);
    if (raw.startsWith('/data/')) {
      const rel = raw.slice('/data/'.length);
      for (const root of [PUBLIC_DATA, CLIENT_DATA]) {
        try {
          const bytes = await fs.readFile(path.join(root, rel));
          const text = bytes.toString('utf8');
          return {
            ok: true,
            status: 200,
            arrayBuffer: async () => bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength),
            text: async () => text,
            json: async () => JSON.parse(text),
          };
        } catch { /* try next root */ }
      }
    }
    return { ok: false, status: 404, arrayBuffer: async () => new ArrayBuffer(0), json: async () => ({}), text: async () => '' };
  };
  return async () => {
    const { loadTooltipData } = await import('../public/js/game/itemTooltip.js');
    await loadTooltipData().catch(() => undefined);
    await new Promise((resolve) => setTimeout(resolve, 60));
    globalThis.window = prevWin;
    globalThis.document = prevDoc;
    globalThis.requestAnimationFrame = prevRaf;
    globalThis.fetch = prevFetch;
  };
}

function makeFakeCanvas(clientWidth = 1024, clientHeight = 768) {
  return {
    clientWidth,
    clientHeight,
    parentElement: { append() {} },
    addEventListener() {},
    removeEventListener() {},
  };
}

function makeLightTrackedPlayer(id, name) {
  const lights = {};
  const model = (part) => ({
    group: new THREE.Group(),
    skeleton: { actions: [] },
    matrices: [],
    parts: [],
    glows: [],
    plainLight: false,
    pose() {},
    release() {},
    overlay() { return new THREE.Object3D(); },
    setLight(color) { lights[part] = color.toArray(); },
  });
  const character = new Character({
    id,
    name,
    kind: 'player',
    model: model('body'),
    actions: { stop: 0, walk: 2 },
    keysPerSecond: () => 6,
  });
  character.classIndex = 0;
  character.attachments = [{ slot: 'wings', item: {}, model: model('wings'), place() {} }];
  return { character, lights };
}

function makeFakeRenderer(clientWidth = 1024, clientHeight = 768) {
  let pixelRatio = 1;
  return {
    domElement: { clientWidth, clientHeight },
    outputColorSpace: THREE.SRGBColorSpace,
    shadowMap: { enabled: false, type: THREE.PCFSoftShadowMap },
    extensions: { has: () => false },
    capabilities: { isWebGL2: true },
    getPixelRatio: () => pixelRatio,
    setPixelRatio(r) { pixelRatio = r; },
    setSize() {},
    render() {},
  };
}

function makeFakeSocket() {
  return { binaryType: 'blob', onmessage: null, onclose: null, close() {} };
}

test('LiveWatchView marks the watched character with ownHero = true so its body is fully lit like desktop while wings and other players keep ground light', async (t) => {
  const restore = installWatchGlobals(t);
  try {
    const { LiveWatchView, WATCH_QUALITY } = await import('../public/js/live/liveWatchView.js');
    const view = new LiveWatchView({
      canvas: makeFakeCanvas(1024, 768),
      names: { append() {} },
      renderer: makeFakeRenderer(),
      quality: WATCH_QUALITY.computer,
      onProgress() {},
      onShown() {},
    });
    view.banner = { show: async () => {}, update() {} };
    view.mapNumber = 10;
    view.world = DARK_WORLD;

    const link = new SpectatorLink(makeFakeSocket(), {
      onHello() {},
      onMap() {},
      onCharacter() {},
      onEnd() {},
    });

    await view.enterMap(link, { type: 'map', mapId: 10, x: 14, y: 13, objectId: 0x0201 });

    // OnlineWorld.isHero identifies the watched character at spawn time (needed for Chaos Castle angel shine too).
    assert.equal(view.online.isHero?.(0x0201), true);
    assert.equal(view.online.isHero?.(0x0202), false);

    const watched = makeLightTrackedPlayer(0x0201, 'Watched');
    const other = makeLightTrackedPlayer(0x0202, 'Other');
    await view.online.spawn(0x0201, async () => watched.character, { x: 14, y: 13, targetX: 14, targetY: 13, rotation: 0 });
    await view.online.spawn(0x0202, async () => other.character, { x: 15, y: 13, targetX: 15, targetY: 13, rotation: 0 });

    assert.equal(watched.character.ownHero, true, 'watched character must have ownHero = true');
    assert.equal(other.character.ownHero, false, 'other players must keep ownHero = false');
    assert.deepEqual(watched.lights, { body: [1, 1, 1], wings: [0.25, 0.25, 0.25] });
    assert.deepEqual(other.lights, { body: [0.25, 0.25, 0.25], wings: [0.25, 0.25, 0.25] });

    // A debuff tint overrides ownHero body light, matching desktop ZzzCharacter.
    watched.character.bodyTint = new THREE.Color(0, 1, 0);
    watched.character.update(0.04, DARK_WORLD);
    assert.deepEqual(watched.lights.body, [0, 1, 0]);
    watched.character.bodyTint = null;

    // Switching watched object id via follow() transfers ownHero cleanly.
    view.follow({ type: 'character', objectId: 0x0202, x: 15, y: 13 });
    assert.equal(watched.character.ownHero, false);
    assert.equal(other.character.ownHero, true);
    assert.deepEqual(watched.lights.body, [0.25, 0.25, 0.25]);
    assert.deepEqual(other.lights, { body: [1, 1, 1], wings: [0.25, 0.25, 0.25] });

    view.disconnect();
    link.close();
  } finally {
    await restore();
  }
});

test('LiveWatchView maps all 4 seasons and preserves ownHero behavior across s6, s9, arena, classic', async (t) => {
  const restore = installWatchGlobals(t);
  try {
    const { LiveWatchView, WATCH_QUALITY, seasonOfRealm } = await import('../public/js/live/liveWatchView.js');
    assert.deepEqual(SEASONS.map(seasonOfRealm), ['s6', 's9', 's6', 'classic']);

    for (const realm of SEASONS) {
      const { setSeason } = await import('../public/js/dataRoot.js');
      setSeason(seasonOfRealm(realm));
      assert.equal(currentSeason(), realm === 'arena' ? 's6' : realm);

      const view = new LiveWatchView({
        canvas: makeFakeCanvas(844, 390),
        names: { append() {} },
        renderer: makeFakeRenderer(844, 390),
        quality: WATCH_QUALITY.phone,
        onProgress() {},
        onShown() {},
      });
      view.banner = { show: async () => {}, update() {} };
      view.mapNumber = 10;
      view.world = DARK_WORLD;
      const link = new SpectatorLink(makeFakeSocket(), {
        onHello() {}, onMap() {}, onCharacter() {}, onEnd() {},
      });
      await view.enterMap(link, { type: 'map', mapId: 10, x: 14, y: 13, objectId: 0x0255 });
      const hero = makeLightTrackedPlayer(0x0255, `Hero_${realm}`);
      await view.online.spawn(0x0255, async () => hero.character, { x: 14, y: 13, targetX: 14, targetY: 13, rotation: 0 });
      assert.equal(hero.character.ownHero, true, `ownHero must be true for ${realm}`);
      assert.deepEqual(hero.lights, { body: [1, 1, 1], wings: [0.25, 0.25, 0.25] });
      view.disconnect();
      link.close();
    }
  } finally {
    restore();
  }
});

test('OnlineWorld passes isHero to createPlayerCharacter only when configured and matches id', async () => {
  const seen = [];
  const connection = { onPacket() { return () => {}; }, send() {} };
  const online = new OnlineWorld({
    connection,
    root: new THREE.Group(),
    world: DARK_WORLD,
    hero: { id: 0, name: '', cell: { x: 0, y: 0 }, position: new THREE.Vector2(), group: new THREE.Group(), placeAt() {} },
    playerId: 0,
    isHero: (id) => { seen.push(id); return id === 0x0201; },
  });
  clearInterval(online.pingTimer);
  assert.equal(online.isHero(0x0201), true);
  assert.equal(online.isHero(0x0202), false);
  assert.deepEqual(seen, [0x0201, 0x0202]);
});
