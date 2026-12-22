import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import * as THREE from 'three';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, '..');
const repoRoot = path.resolve(webRoot, '../..');

test('#17 mobileHud.ts docks .mh-chat clear of .mh-hero (HP/MP & Safe Zone) on landscape mobile (740x360, 667x375)', () => {
  const src = fs.readFileSync(path.join(webRoot, 'src/ui/mobileHud.ts'), 'utf8');
  assert.match(
    src,
    /@media \(min-width: 520px\) and \(max-height: 520px\) \{\s*\.mh-chat \{[\s\S]*?left:\s*max\(116px,[\s\S]*?bottom:\s*max\(48px,/,
    'landscape mobile media query should dock .mh-chat beside joystick and above ticker',
  );
  assert.match(
    src,
    /\.mh-chat \{[\s\S]*?max-height:\s*calc\(100vh - 134px/,
    '.mh-chat should cap max-height so it cannot overlap the top-left .mh-hero card',
  );
});

test('#18 modern character_info.rcss fits Critical damage rate line without right-edge clipping', () => {
  const rcss = fs.readFileSync(
    path.join(repoRoot, 'client/src/bin/Data/Interface/RmlUi/themes/modern/character_info.rcss'),
    'utf8',
  );
  assert.match(rcss, /\.attr-lines\s*\{\s*position:\s*absolute;\s*left:\s*16px;\s*right:\s*12px;/);
  assert.match(rcss, /\.attr-lines span\s*\{[^}]*font-size:\s*11px;[^}]*overflow:\s*hidden;\s*text-overflow:\s*ellipsis;/);
});

test('#18 AddStatsWindow hides + Add Stats button when levelUpPoints is 0 and shows it when > 0', async () => {
  const { AddStatsWindow } = await import(pathToFileURL(path.join(webRoot, 'public/js/ui/addStatsWindow.js')).href);
  const makeEl = (tag) => {
    const el = {
      tagName: tag.toUpperCase(),
      id: '',
      className: '',
      type: '',
      title: '',
      textContent: '',
      innerHTML: '',
      style: {},
      children: [],
      listeners: {},
      append(...nodes) { this.children.push(...nodes); },
      appendChild(node) { this.children.push(node); return node; },
      addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); },
      remove() {},
      querySelector() { return null; },
      querySelectorAll() { return []; },
      setAttribute() {},
      getBoundingClientRect() { return { left: 0, top: 0, right: 0, bottom: 0, width: 0, height: 0 }; },
    };
    return el;
  };
  const prevDoc = globalThis.document;
  const prevWin = globalThis.window;
  const prevRaf = globalThis.requestAnimationFrame;
  globalThis.document = {
    body: makeEl('body'),
    head: makeEl('head'),
    documentElement: { lang: 'en' },
    createElement: (tag) => makeEl(tag),
    getElementById: () => null,
    querySelector: () => null,
    addEventListener() {},
    removeEventListener() {},
  };
  globalThis.window = { innerWidth: 740, innerHeight: 360, addEventListener() {}, removeEventListener() {} };
  globalThis.requestAnimationFrame = () => 0;

  try {
    let listener = null;
    const stats = {
      levelUpPoints: 0,
      strength: 20,
      agility: 20,
      vitality: 20,
      energy: 20,
      leadership: 0,
      onChange(fn) { listener = fn; return () => { listener = null; }; },
    };
    const win = new AddStatsWindow(stats, 0, () => {}, () => {});
    const dockBtn = globalThis.document.body.children.find((c) => c.id === 'hnmo-add-stats-dock-btn');
    assert.ok(dockBtn, 'dock button should be appended to body');
    win.setCharacterWindowOpen(true);
    assert.equal(dockBtn.style.display, 'none', 'Lv1 with 0 unspent points must hide + Add Stats');

    stats.levelUpPoints = 5;
    listener?.();
    assert.equal(dockBtn.style.display, 'block', 'unspent points > 0 must show + Add Stats');
    assert.equal(dockBtn.textContent, '+ Add Stats (5)');
    win.dispose();
  } finally {
    globalThis.document = prevDoc;
    globalThis.window = prevWin;
    globalThis.requestAnimationFrame = prevRaf;
  }
});

test('#19 miniMapCloseCss guarantees >= 44x44 CSS px touch target across mobile/desktop viewports and legend matches NPC green', async () => {
  const { miniMapCloseCss } = await import(pathToFileURL(path.join(webRoot, 'public/js/ui/miniMap.js')).href);
  for (const [w, h] of [[375, 812], [667, 375], [740, 360], [1280, 720]]) {
    const scaleX = w / 640;
    const scaleY = h / 480;
    const css = miniMapCloseCss({ scaleX, scaleY });
    const widthMatch = css.match(/width:\s*(\d+)px/);
    const heightMatch = css.match(/height:\s*(\d+)px/);
    assert.ok(widthMatch && heightMatch, `expected width/height in ${css}`);
    const renderedW = Number(widthMatch[1]) * scaleX;
    const renderedH = Number(heightMatch[1]) * scaleY;
    assert.ok(renderedW >= 44, `${w}x${h} rendered close width ${renderedW} >= 44`);
    assert.ok(renderedH >= 44, `${w}x${h} rendered close height ${renderedH} >= 44`);
  }

  const miniMapSrc = fs.readFileSync(path.join(webRoot, 'src/ui/miniMap.ts'), 'utf8');
  assert.match(miniMapSrc, /color:#63d488">●<\/b> NPC/);
  assert.match(miniMapSrc, /color:#78d6ff">◆<\/b> (?:Gate|Cổng)/);
});

test('#20 portraitLookTarget centers single slot-0 character on 375x812 and keeps landscape unchanged; main.ts clears bottom frame', async () => {
  const {
    STAGE_CAMERA,
    STAGE_SLOTS,
    STAGE_HEIGHT,
    cameraBasis,
    stageVerticalFov,
    portraitLookTarget,
  } = await import(pathToFileURL(path.join(webRoot, 'public/js/scenes/characterStage.js')).href);

  const aspect = 375 / 812;
  const { forward, up } = cameraBasis(STAGE_CAMERA.angle);
  const slot0 = { x: STAGE_SLOTS[0].x, y: STAGE_SLOTS[0].y, z: STAGE_HEIGHT + 100 };
  const target = portraitLookTarget(STAGE_CAMERA.position, forward, aspect, [slot0]);

  const cam = new THREE.PerspectiveCamera(stageVerticalFov(aspect), aspect, STAGE_CAMERA.near, STAGE_CAMERA.far);
  const [cx, cy, cz] = STAGE_CAMERA.position;
  cam.position.set(cx, cz, -cy);
  cam.up.set(up[0], up[2], -up[1]);
  cam.lookAt(target[0], target[2], -target[1]);
  cam.updateMatrixWorld();

  const projected = new THREE.Vector3(slot0.x, STAGE_HEIGHT, -slot0.y).project(cam);
  const xPx = ((projected.x + 1) / 2) * 375;
  assert.ok(Math.abs(xPx - 187.5) < 5, `slot 0 should be centered on 375px portrait, got xPx=${xPx.toFixed(1)}`);

  // Landscape stays exact desktop STAGE_CAMERA forward.
  const landTarget = portraitLookTarget(STAGE_CAMERA.position, forward, 740 / 360, [slot0]);
  assert.deepEqual(landTarget, [cx + forward[0], cy + forward[1], cz + forward[2]]);

  const mainSrc = fs.readFileSync(path.join(webRoot, 'src/main.ts'), 'utf8');
  assert.match(mainSrc, /bottom:\s*'max\(8px, env\(safe-area-inset-bottom, 0px\)\)'/);
});
