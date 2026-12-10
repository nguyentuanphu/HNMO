// Debug-only live render sweep for #506 section D: audits every item in both seasons (inventory icon pixels,
// ground/worn 3D model meshes & textures, level variants like 13/20 +0 vs +1) and every character class (1st/2nd/3rd
// class body sets, front/back, unequipped & starter gear), and draws contact sheets for visual inspection.

import * as THREE from 'three';
import { setKtx2Renderer, clearTextureCache } from '../bmd.js';
import { setSeason, type SeasonKey } from '../dataRoot.js';
import { createItemModel, createPlayerCharacter, setPlayerAnimationSpeeds } from '../game/characters.js';
import type { Item } from '../game/inventory.js';
import { allItemDefinitions, itemModel, loadItemCatalog } from '../game/items.js';
import { loadGlowColors } from '../game/itemGlow.js';
import { loadTooltipData } from '../game/itemTooltip.js';
import { loadMonsterCatalog } from '../game/monsterData.js';
import { loadSkillData } from '../game/skills.js';
import { drawItem } from '../ui/itemIcons.js';

export interface ItemAuditEntry {
  group: number;
  number: number;
  level: number;
  name: string;
  hasModel: boolean;
  iconOk: boolean;
  iconPixels: number;
  meshes: number;
  visibleMeshes: number;
  untextured: number;
  warnings: string[];
  error: string | null;
}

export interface ClassAuditEntry {
  bodySet: number;
  label: string;
  gear: 'unequipped' | 'starter';
  meshes: number;
  visibleMeshes: number;
  untextured: number;
  warnings: string[];
  error: string | null;
}

let sharedRenderer: THREE.WebGLRenderer | null = null;

function ensureRenderer(canvas?: HTMLCanvasElement): THREE.WebGLRenderer {
  if (!sharedRenderer) {
    const target = canvas ?? document.createElement('canvas');
    sharedRenderer = new THREE.WebGLRenderer({ canvas: target, antialias: true, alpha: false, preserveDrawingBuffer: true });
    sharedRenderer.setSize(target.width || 1280, target.height || 720, false);
    setKtx2Renderer(sharedRenderer);
  }
  return sharedRenderer;
}

export async function ready(season: SeasonKey = 's6', useMainCanvas = true): Promise<void> {
  clearTextureCache();
  setSeason(season);
  ensureRenderer(useMainCanvas ? (document.getElementById('c') as HTMLCanvasElement | undefined) : undefined);
  setPlayerAnimationSpeeds(0, 0);
  await Promise.all([
    loadItemCatalog(),
    loadGlowColors(),
    loadTooltipData().catch(() => null),
    loadMonsterCatalog().catch(() => null),
    loadSkillData().catch(() => null),
  ]);
}

function makeItem(group: number, number: number, level = 0, excellent = 0, ancientSet = 0): Item {
  return {
    group, number, level, durability: 1, luck: false, skill: false, guardian: false,
    optionLevel: 0, optionType: 0, excellent, ancientSet, ancientBonus: 0,
    harmony: 0, sockets: [], socketBonus: 0xff, length: 12, width: 1, height: 1,
  };
}

function countCanvasPixels(canvas: HTMLCanvasElement): number {
  const ctx = canvas.getContext('2d');
  if (!ctx) return 0;
  const data = ctx.getImageData(0, 0, canvas.width, canvas.height).data;
  let count = 0;
  for (let i = 3; i < data.length; i += 4) {
    if (data[i] > 8) count++;
  }
  return count;
}

function inspectObjectMeshes(root: THREE.Object3D): { meshes: number; visibleMeshes: number; untextured: number } {
  let meshes = 0;
  let visibleMeshes = 0;
  let untextured = 0;
  root.traverse((obj) => {
    if (!(obj instanceof THREE.Mesh)) return;
    meshes++;
    const mats = Array.isArray(obj.material) ? obj.material : [obj.material];
    const isDrawn = obj.visible && mats.some((m) => m && m.visible !== false);
    if (isDrawn) visibleMeshes++;
    const hasMap = mats.some((m) => m && ((m instanceof THREE.ShaderMaterial) || ('map' in m && Boolean((m as THREE.MeshBasicMaterial).map))));
    if (isDrawn && !hasMap) untextured++;
  });
  return { meshes, visibleMeshes, untextured };
}

export async function auditAllItems(season: SeasonKey = 's6'): Promise<ItemAuditEntry[]> {
  await ready(season);
  const results: ItemAuditEntry[] = [];
  const iconCanvas = document.createElement('canvas');
  iconCanvas.width = 64;
  iconCanvas.height = 64;

  const extraLevels = (group: number, number: number): number[] => {
    if (group === 13 && number === 20) return [0, 1]; // Wizard's Ring vs Ring of Warrior
    if (group === 12 && number === 11) return [0, 1, 2, 3, 4, 5, 6]; // Orb of Summoning
    if (group === 0 && number === 0) return [0, 7, 9, 11, 13]; // Kris glow levels
    return [0];
  };

  for (const { group, definition } of allItemDefinitions()) {
    for (const level of extraLevels(group, definition.number)) {
      const warnings: string[] = [];
      const origWarn = console.warn;
      console.warn = (...args: unknown[]) => { warnings.push(args.map(String).join(' ')); };
      let error: string | null = null;
      let iconOk = false;
      let iconPixels = 0;
      let meshes = 0;
      let visibleMeshes = 0;
      let untextured = 0;
      const modelEntry = itemModel(group, definition.number);
      try {
        const ctx = iconCanvas.getContext('2d');
        ctx?.clearRect(0, 0, iconCanvas.width, iconCanvas.height);
        iconOk = await drawItem(iconCanvas, makeItem(group, definition.number, level));
        iconPixels = countCanvasPixels(iconCanvas);

        const model = await createItemModel({ group, number: definition.number, glowLevel: level }, 'ground');
        if (model) {
          const stats = inspectObjectMeshes(model.group);
          meshes = stats.meshes;
          visibleMeshes = stats.visibleMeshes;
          untextured = stats.untextured;
        }
      } catch (e) {
        error = e instanceof Error ? e.message : String(e);
      } finally {
        console.warn = origWarn;
      }

      results.push({
        group,
        number: definition.number,
        level,
        name: definition.name?.en ?? `${group}/${definition.number}`,
        hasModel: modelEntry !== null,
        iconOk,
        iconPixels,
        meshes,
        visibleMeshes,
        untextured,
        warnings,
        error,
      });
    }
  }
  return results;
}

const CLASS_SETS: Array<{ bodySet: number; label: string; starterRight?: { group: number; number: number }; starterArmor?: number }> = [
  { bodySet: 1, label: 'DW (01)', starterRight: { group: 5, number: 0 }, starterArmor: 2 },
  { bodySet: 2, label: 'DK (02)', starterRight: { group: 0, number: 0 }, starterArmor: 0 },
  { bodySet: 3, label: 'Elf (03)', starterRight: { group: 4, number: 0 }, starterArmor: 10 },
  { bodySet: 4, label: 'MG (04)', starterRight: { group: 0, number: 16 }, starterArmor: 15 },
  { bodySet: 5, label: 'DL (05)', starterRight: { group: 2, number: 8 }, starterArmor: 25 },
  { bodySet: 6, label: 'Summoner (06)', starterRight: { group: 5, number: 14 }, starterArmor: 39 },
  { bodySet: 7, label: 'RF (07)', starterRight: { group: 0, number: 32 }, starterArmor: 59 },
  { bodySet: 201, label: 'SM (201)' },
  { bodySet: 202, label: 'BK (202)' },
  { bodySet: 203, label: 'ME (203)' },
  { bodySet: 206, label: 'BS (206)' },
  { bodySet: 301, label: 'GM (301)' },
  { bodySet: 302, label: 'BM (302)' },
  { bodySet: 303, label: 'HE (303)' },
  { bodySet: 304, label: 'DM (304)' },
  { bodySet: 305, label: 'LE (305)' },
  { bodySet: 306, label: 'DimM (306)' },
  { bodySet: 307, label: 'FM (307)' },
];

export async function auditAllClasses(season: SeasonKey = 's6'): Promise<ClassAuditEntry[]> {
  await ready(season);
  const rows: ClassAuditEntry[] = [];
  for (const cls of CLASS_SETS) {
    for (const gear of ['unequipped', 'starter'] as const) {
      if (gear === 'starter' && cls.bodySet > 7) continue;
      const warnings: string[] = [];
      const origWarn = console.warn;
      console.warn = (...args: unknown[]) => { warnings.push(args.map(String).join(' ')); };
      let error: string | null = null;
      let meshes = 0;
      let visibleMeshes = 0;
      let untextured = 0;
      try {
        const equipment = gear === 'starter'
          ? {
              rightHand: cls.starterRight,
              armor: cls.starterArmor !== undefined ? { group: 8, number: cls.starterArmor } : undefined,
              pants: cls.starterArmor !== undefined ? { group: 9, number: cls.starterArmor } : undefined,
              boots: cls.starterArmor !== undefined ? { group: 11, number: cls.starterArmor } : undefined,
            }
          : undefined;
        const ch = await createPlayerCharacter({
          id: cls.bodySet * 10 + (gear === 'starter' ? 1 : 0),
          name: cls.label,
          bodySet: cls.bodySet,
          equipment,
        });
        const stats = inspectObjectMeshes(ch.group);
        meshes = stats.meshes;
        visibleMeshes = stats.visibleMeshes;
        untextured = stats.untextured;
        ch.release();
      } catch (e) {
        error = e instanceof Error ? e.message : String(e);
      } finally {
        console.warn = origWarn;
      }
      rows.push({ bodySet: cls.bodySet, label: cls.label, gear, meshes, visibleMeshes, untextured, warnings, error });
    }
  }
  return rows;
}

export async function renderClassContactSheet(season: SeasonKey = 's6'): Promise<void> {
  await ready(season);
  const canvas = document.getElementById('c') as HTMLCanvasElement;
  const renderer = ensureRenderer(canvas);
  renderer.setSize(1280, 720, false);
  renderer.setClearColor(0x161a24, 1);
  renderer.clear();

  const scene = new THREE.Scene();
  scene.add(new THREE.AmbientLight(0xffffff, 1.3));
  const dir = new THREE.DirectionalLight(0xffffff, 0.9);
  dir.position.set(2, 4, 3);
  scene.add(dir);

  const baseClasses = CLASS_SETS.filter((c) => c.bodySet <= 7);
  const cols = 7;
  const cellW = Math.floor(1280 / cols);
  const cellH = Math.floor(720 / 2);

  const built: Array<{ front: THREE.Object3D; back: THREE.Object3D }> = [];
  for (let i = 0; i < baseClasses.length; i++) {
    const cls = baseClasses[i];
    const chFront = await createPlayerCharacter({ id: i + 1, name: cls.label, bodySet: cls.bodySet });
    const chBack = await createPlayerCharacter({ id: i + 101, name: cls.label, bodySet: cls.bodySet });
    chFront.group.rotation.z = 0;
    chBack.group.rotation.z = Math.PI;
    built.push({ front: chFront.group, back: chBack.group });
  }

  renderer.setScissorTest(true);
  const cam = new THREE.PerspectiveCamera(34, cellW / cellH, 1, 2000);
  cam.up.set(0, 0, 1);
  cam.position.set(0, -340, 95);
  cam.lookAt(0, 0, 90);

  for (let i = 0; i < built.length; i++) {
    for (let row = 0; row < 2; row++) {
      const obj = row === 0 ? built[i].front : built[i].back;
      scene.add(obj);
      const x = i * cellW;
      const y = (1 - row) * cellH;
      renderer.setViewport(x, y, cellW, cellH);
      renderer.setScissor(x, y, cellW, cellH);
      renderer.render(scene, cam);
      scene.remove(obj);
    }
  }
  renderer.setScissorTest(false);
}

export async function renderItemIconContactSheet(group: number, season: SeasonKey = 's6'): Promise<number> {
  await ready(season, false);
  const items = [...allItemDefinitions()].filter((x) => x.group === group);
  const canvas = document.getElementById('c') as HTMLCanvasElement;
  const ctx = canvas.getContext('2d')!;
  ctx.fillStyle = '#141720';
  ctx.fillRect(0, 0, canvas.width, canvas.height);

  const cols = 16;
  const cell = 64;
  const iconCanvas = document.createElement('canvas');
  iconCanvas.width = 56;
  iconCanvas.height = 56;

  let drawn = 0;
  for (let i = 0; i < items.length && i < cols * 11; i++) {
    const { definition } = items[i];
    const col = i % cols;
    const row = Math.floor(i / cols);
    const x = col * cell + 4;
    const y = row * cell + 4;
    ctx.strokeStyle = '#2b3245';
    ctx.strokeRect(col * cell, row * cell, cell, cell);
    const ic = iconCanvas.getContext('2d')!;
    ic.clearRect(0, 0, 56, 56);
    const level = group === 13 && definition.number === 20 ? 1 : 0;
    const ok = await drawItem(iconCanvas, makeItem(group, definition.number, level));
    if (ok) {
      ctx.drawImage(iconCanvas, x, y);
      drawn++;
    }
    ctx.fillStyle = '#9aa8c7';
    ctx.font = '10px monospace';
    ctx.fillText(`${definition.number}`, col * cell + 3, row * cell + 12);
  }
  return drawn;
}
