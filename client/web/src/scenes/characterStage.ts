// The character choice as a 3D stage, as the desktop's CharacterScene draws it (PARITY.md section 1): world 74 (files of
// World75/Object75; in a Season 9 realm that season's own scene, World94/Object94), a fixed camera, up to five characters standing on the scene's five places in their stand pose,
// a click picks one (white light, two turning aurora rings on the ground, the click sound), a double click or Enter
// enters the game. The values are the desktop's: CameraConfig.h ForCharacterScene and DefaultCamera::UpdateFrustum
// (camera), WSclient.cpp ReceiveCharacterList (places), CharacterScene.cpp PlaceCharactersForDraw and
// RenderSelectedCharacterEffects (light and rings), ZzzCharacter.cpp CreateHero (scale) and SoundEvents.json
// (characterSelected -> SOUND_CLICK01).

import * as THREE from 'three';
import { loadWorldData, createWorld, type World, type WorldData } from '../world.js';
import { createPlayerCharacter, type Character } from '../game/characters.js';
import { loadTexture } from '../bmd.js';
import { sampleHeight } from '../terrain.js';
import { loadItemCatalog, type EquipmentAppearance } from '../game/items.js';
import { loadGlowColors } from '../game/itemGlow.js';
import { stageInfo } from '../ui/characterLabel.js';
import type { SeasonKey } from '../dataRoot.js';

/** Horizontal FOV (degrees) matching vertical `vFovDegrees` on the 4:3 reference (DefaultCamera.cpp VFovToHFov). */
export function horizontalFov(vFovDegrees: number): number {
  return (2 * Math.atan(Math.tan((vFovDegrees * Math.PI) / 360) * (4 / 3)) * 180) / Math.PI;
}

/** The world the scene loads (WD_74NEW_CHARACTER_SCENE; its files are World75 and Object75). */
export const STAGE_MAP = 74;

/** Season 9 character select map (filesFolder(93) = 94, World94 / Object94). */
export const S9_STAGE_MAP = 93;

/** Fixed character yaws across both Season 6.3 and Season 9 pedestals (slot 0 left -> slot 4 right). */
export const STAGE_FIXED_YAWS: readonly [number, number, number, number, number] = [115, 90, 75, 60, 35];

/** Where the five characters stand (world units) and which way they face (degrees, the desktop's Angle[2]). */
export const STAGE_SLOTS: readonly { x: number; y: number; angle: number }[] = [
  { x: 8008, y: 18885, angle: 115 },
  { x: 7986, y: 19145, angle: 90 },
  { x: 8046, y: 19400, angle: 75 },
  { x: 8133, y: 19645, angle: 60 },
  { x: 8282, y: 19845, angle: 35 },
];

/** Where the five characters stand on Season 9's World94 pedestals with fixed yaws [115, 90, 75, 60, 35]. */
export const S9_STAGE_SLOTS: readonly { x: number; y: number; angle: number }[] = [
  { x: 13379, y: 11958, angle: STAGE_FIXED_YAWS[0] },
  { x: 13367, y: 12229, angle: STAGE_FIXED_YAWS[1] },
  { x: 13384, y: 12503, angle: STAGE_FIXED_YAWS[2] },
  { x: 13468, y: 12764, angle: STAGE_FIXED_YAWS[3] },
  { x: 13566, y: 13018, angle: STAGE_FIXED_YAWS[4] },
];

/** The characters' height in the scene (CharacterScene forces it every frame). */
export const STAGE_HEIGHT = 163;

/** Season 9 character select heights: 169.5 default, or 194.5 for a rider of a Dinorant, so that its feet stand on the ground. */
export const S9_STAGE_HEIGHT = 169.5;
export const S9_STAGE_DINORANT_HEIGHT = 194.5;

/** The camera of the scene (CameraConfig.h ForCharacterScene): place, angles in degrees, horizontal FOV, planes, fog. */
export const STAGE_CAMERA = {
  position: [9758.93, 18913.11, 675.5] as const,
  angle: [-84.5, 0, -75] as const,
  hFov: 40,
  near: 20,
  far: 4100,
  fogNear: 4100,
  fogFar: 5125,
};

/** Season 9 character select camera (DefaultCharacterScenePose, World94 Camera_Angle_Position.bmd). */
export const S9_STAGE_CAMERA = {
  position: [15215.088867, 12186.536133, 495.500061] as const,
  angle: [-84.5, 0, -80] as const,
  hFov: horizontalFov(35),
  near: 20,
  far: 4100,
  fogNear: 4100,
  fogFar: 5125,
};

/** Whether it rides a Dinorant (group 13, number 3), the mount whose feet hang below its own origin. */
export function ridesDinorant(equipment?: EquipmentAppearance): boolean {
  return equipment?.pet?.group === 13 && equipment.pet.number === 3;
}

/** Character Z height for the active stage season and equipment. */
export function stageHeightFor(season: SeasonKey, equipment?: EquipmentAppearance): number {
  if (season === 's9') {
    return ridesDinorant(equipment) ? S9_STAGE_DINORANT_HEIGHT : S9_STAGE_HEIGHT;
  }
  return STAGE_HEIGHT;
}

export function stageSpec(season: SeasonKey) {
  if (season === 's9') {
    return {
      mapNumber: S9_STAGE_MAP,
      slots: S9_STAGE_SLOTS,
      baseHeight: S9_STAGE_HEIGHT,
      camera: S9_STAGE_CAMERA,
    };
  }
  return {
    mapNumber: STAGE_MAP,
    slots: STAGE_SLOTS,
    baseHeight: STAGE_HEIGHT,
    camera: STAGE_CAMERA,
  };
}

/**
 * The view direction and up vector of desktop camera angles (DefaultCamera::UpdateFrustum: R = Ry(A1)·Rx(A0)·Rz(A2),
 * forward = Rᵀ·(0,0,-1), up = Rᵀ·(0,1,0)), in game coordinates (x east, y north, z up).
 */
export function cameraBasis(angleDegrees: readonly [number, number, number]): { forward: [number, number, number]; up: [number, number, number] } {
  const [a0, a1, a2] = angleDegrees.map((a) => (a * Math.PI) / 180);
  const s0 = Math.sin(a0), c0 = Math.cos(a0), s1 = Math.sin(a1), c1 = Math.cos(a1), s2 = Math.sin(a2), c2 = Math.cos(a2);
  const norm = (v: [number, number, number]): [number, number, number] => { const l = Math.hypot(...v) || 1; return [v[0] / l, v[1] / l, v[2] / l]; };
  return {
    forward: norm([s1 * c2 - c1 * s0 * s2, -(s1 * s2 + c1 * s0 * c2), -c1 * c0]),
    up: norm([c0 * s2, c0 * c2, -s0]),
  };
}

/** The vertical FOV of a horizontal one (CameraConfig.h HFovToVFov: always on the 4:3 reference). */
export function verticalFov(hFovDegrees: number): number {
  return (2 * Math.atan(Math.tan((hFovDegrees * Math.PI) / 360) / (4 / 3)) * 180) / Math.PI;
}

/**
 * The scene's vertical FOV on a screen of this aspect: the 4:3 reference's (verticalFov), and on a screen narrower
 * than 4:3 (a phone held upright) wide enough to keep the reference's 40° across, so the five places stay in view.
 */
export function stageVerticalFov(aspect: number, hFovDegrees = STAGE_CAMERA.hFov): number {
  if (!(aspect > 0) || aspect >= 4 / 3) return verticalFov(hFovDegrees);
  return (2 * Math.atan(Math.tan((hFovDegrees * Math.PI) / 360) / aspect) * 180) / Math.PI;
}

/**
 * On portrait viewports (aspect < 1), aims the camera horizontally at the midpoint of the active character(s)
 * so a single character (slot 0) is centered in the frame instead of pinned near the left edge.
 */
export function portraitLookTarget(
  cameraPos: readonly [number, number, number],
  forward: readonly [number, number, number],
  aspect: number,
  points: readonly { x: number; y: number; z: number }[],
): [number, number, number] {
  const [cx, cy, cz] = cameraPos;
  const fallback: [number, number, number] = [cx + forward[0], cy + forward[1], cz + forward[2]];
  if (!(aspect > 0) || aspect >= 1 || points.length === 0) return fallback;
  let sumX = 0, sumY = 0, sumZ = 0;
  for (const p of points) { sumX += p.x; sumY += p.y; sumZ += p.z; }
  const mx = sumX / points.length - cx;
  const my = sumY / points.length - cy;
  const mz = sumZ / points.length - cz;
  const dist = Math.hypot(mx, my, mz);
  if (!(dist > 0)) return fallback;
  // Keep the desktop vertical pitch (forward[2]) and aim horizontally toward the midpoint.
  const horiz = Math.hypot(mx, my) || 1;
  const pitchHoriz = Math.hypot(forward[0], forward[1]) || 1;
  return [cx + (mx / horiz) * pitchHoriz, cy + (my / horiz) * pitchHoriz, cz + forward[2]];
}

/** The light of a character: the scene's base light, plus white for the picked one (PlaceCharactersForDraw). */
export function stageLight(selected: boolean): number {
  return selected ? 1 : 0.45;
}

/** The brightness of the rings under the picked character at a time in ms (sin(t·0.0015)·0.3 + 0.5). */
export function ringBrightness(timeMs: number): number {
  return Math.sin(timeMs * 0.0015) * 0.3 + 0.5;
}

/** One character of the account's list. */
export interface StageCharacter {
  slot: number;
  name: string;
  classIndex: number;
  /** Shown on the label over the character. */
  level?: number;
  /** The class's name on the label. */
  className?: string;
  equipment?: EquipmentAppearance;
}

/** Assigns a unique pedestal index per character: keeps its own slot when free, else picks the next free pedestal. */
export function assignStagePlaces(
  list: readonly { slot: number; name: string }[],
  placeCount: number,
): Map<string, number> {
  const used = new Set<number>();
  const placed = new Map<string, number>();
  // First pass: characters whose server SlotIndex is valid and unclaimed keep their exact pedestal.
  for (const c of list) {
    if (c.slot >= 0 && c.slot < placeCount && !used.has(c.slot)) {
      used.add(c.slot);
      placed.set(c.name, c.slot);
    }
  }
  // Second pass: duplicate or out-of-range SlotIndex characters take the next free pedestal.
  for (const c of list) {
    if (placed.has(c.name)) continue;
    let free = -1;
    for (let i = 0; i < placeCount; i++) {
      if (!used.has(i)) { free = i; break; }
    }
    if (free >= 0) {
      used.add(free);
      placed.set(c.name, free);
    }
  }
  return placed;
}

interface StageEntry {
  slot: number;
  placeSlot: number;
  name: string;
  character: Character;
  /** The name, level and class over the character (an HTML label that follows it). */
  label: HTMLDivElement | null;
}

export interface CharacterStageOptions {
  /** The group in game coordinates (main.ts root). */
  root: THREE.Group;
  camera: THREE.PerspectiveCamera;
  canvas: HTMLCanvasElement;
  /** A character was picked (a click). */
  onSelect?: (slot: number, name: string) => void;
  /** The picked character is to enter the game (a double click, or Enter). */
  onEnter?: (slot: number, name: string) => void;
  /** The pick changed, by a click or by the game (the window's buttons follow it). */
  onSelectionChange?: (slot: number | null, name?: string | null) => void;
  /** Where the labels over the characters go (none without it). */
  labelParent?: HTMLElement;
  /** Plays a sound of the game's list (SOUND_CLICK01). */
  playSound?: (name: string) => void;
  /** Realm season ('s9' uses World94 pedestals & heights; 's6'/'classic' use World75). */
  season?: SeasonKey;
}

const box = new THREE.Box3();
const corner = new THREE.Vector3();

/** Whether a character of the list wears anything (an item of the character list's appearance). */
export function wearsItems(list: readonly Pick<StageCharacter, 'equipment'>[]): boolean {
  return list.some((c) => Object.values(c.equipment ?? {}).some((item) => !!item));
}

/** What the stage loads before dressing the characters (tests give their own). */
export interface StageLookLoaders {
  items: () => Promise<unknown>;
  glows: () => Promise<unknown>;
}

const DEFAULT_LOOK_LOADERS: StageLookLoaders = { items: loadItemCatalog, glows: loadGlowColors };

/**
 * Loads what dresses the characters of the list: the item catalog of the picked world's season (each worn item's
 * model: armour, weapons, wings) and the glow colours. The game loaded them only when it entered the world, so the
 * stage, which stands the characters before that, found no item model and drew every character in its class's base
 * clothes on its mount (2026-12-04, both seasons). The desktop dresses them from the list's equipment
 * (ReceiveCharacterListExtended: ReadEquipmentExtended). Nothing to load when nobody wears anything; a failed load
 * leaves the base clothes. True when the looks are in.
 */
export async function loadStageLooks(list: readonly Pick<StageCharacter, 'equipment'>[], loaders: StageLookLoaders = DEFAULT_LOOK_LOADERS): Promise<boolean> {
  if (!wearsItems(list)) return false;
  try {
    await Promise.all([loaders.items(), loaders.glows()]);
    return true;
  } catch (error) {
    console.warn('Character stage: the item catalog could not load; the characters stand in their base clothes.', error);
    return false;
  }
}

export class CharacterStage {
  private world: World | null = null;
  private data: WorldData | null = null;
  private readonly entries: StageEntry[] = [];
  private readonly rings: THREE.Mesh[] = [];
  private readonly listeners: [string, EventListener][] = [];
  private selectedNameValue: string | null = null;
  /** The class of a character being created, standing on the first free place. */
  private preview: StageEntry | null = null;
  private previewRequest = 0;
  private hoveredName: string | null = null;
  private time = 0;
  private savedCamera: { fov: number; near: number; far: number } | null = null;
  private disposed = false;

  readonly season: SeasonKey;

  constructor(private readonly options: CharacterStageOptions) {
    this.season = options.season ?? 's6';
  }

  /** The picked character's slot, or null. */
  get selectedSlot(): number | null {
    if (this.selectedNameValue === null) return null;
    return this.entries.find((e) => e.name === this.selectedNameValue)?.slot ?? null;
  }

  /** The picked character's name, or null. */
  get selectedName(): string | null { return this.selectedNameValue; }

  /** The characters standing, by slot. */
  get slots(): number[] { return this.entries.map((e) => e.slot); }

  /**
   * Loads the scene's world and the rings' texture (the world first: the characters stand on it). `onStage` hears each
   * step as it starts (the world's data, its objects, the rings) and `onProgress` how far the objects are (0 to 1).
   */
  async load(onStage?: (step: 'data' | 'objects' | 'rings') => void, onProgress?: (fraction: number) => void): Promise<void> {
    const spec = stageSpec(this.season);
    const fog = { color: new THREE.Color(0x000000), near: spec.camera.fogNear, far: spec.camera.fogFar };
    onStage?.('data');
    const data = await loadWorldData(spec.mapNumber);
    onStage?.('objects');
    const world = await createWorld(data, fog, onProgress);
    onStage?.('rings');
    if (this.disposed) { disposeGroup(world.group); return; }
    this.data = data;
    this.world = world;
    this.options.root.add(world.group);
    const texture = await loadTexture('Skill', 'gmmzine.jpg');
    for (const size of [180, 120]) {
      // RenderTerrainAlphaBitmap(BITMAP_GM_AURORA, x, y, 1.8 / 1.2 cells): drawn bright (added) on the ground.
      // Drawn on the ground like the desktop's terrain bitmap: under the feet, so the legs and anything in front of it
      // hide it (depth test on); pulled a little towards the camera so the ground itself doesn't flicker through it.
      if (!texture) console.warn('Character stage: the rings\' texture (Skill/gmmzine.jpg) is missing.');
      const material = new THREE.MeshBasicMaterial({
        map: texture, transparent: true, blending: THREE.AdditiveBlending, depthWrite: false, depthTest: true, color: 0xffffff,
        polygonOffset: true, polygonOffsetFactor: -4, polygonOffsetUnits: -4,
      });
      const ring = new THREE.Mesh(new THREE.PlaneGeometry(size, size), material);
      ring.visible = false;
      ring.renderOrder = 2;
      ring.name = 'character-stage-ring';
      this.rings.push(ring);
      this.options.root.add(ring);
    }
    this.placeCamera();
    this.listen();
  }

  /** Shows the account's characters on their places (the ones already standing are kept). */
  async setCharacters(list: readonly StageCharacter[]): Promise<void> {
    // Their armour, weapons and wings are the item catalog's models: loaded first (loadStageLooks).
    await loadStageLooks(list);
    if (this.disposed) return;
    const spec = stageSpec(this.season);
    const placeMap = assignStagePlaces(list, spec.slots.length);
    const wanted = new Set(list.map((c) => c.name));
    for (const entry of [...this.entries]) {
      const wantPlace = placeMap.get(entry.name);
      if (!wanted.has(entry.name) || wantPlace === undefined || entry.placeSlot !== wantPlace) {
        this.removeEntry(entry);
      }
    }
    await Promise.all(list.filter((c) => !this.entries.some((e) => e.name === c.name)).map(async (c) => {
      const placeSlot = placeMap.get(c.name);
      if (placeSlot === undefined) return;
      const entry = await this.standOn(c.slot, placeSlot, c.name, c.classIndex, c.equipment, stageInfo(c.level, c.className));
      if (!entry) return;
      entry.label?.setAttribute('data-slot', String(c.slot));
      entry.label?.setAttribute('data-name', c.name);
      this.entries.push(entry);
    }));
    if (this.selectedNameValue !== null && !this.entries.some((e) => e.name === this.selectedNameValue)) this.selectByName(null);
    else this.refreshLights();
  }

  /**
   * The class a new character will have, standing on the first free place in full light (the desktop's CharMakeWin
   * shows the class's model; here it stands where the character will stand). Null takes it away.
   */
  async showPreview(classIndex: number | null, className = ''): Promise<void> {
    const request = ++this.previewRequest;
    if (this.preview) { this.removeEntry(this.preview); this.preview = null; }
    if (classIndex === null) return;
    const spec = stageSpec(this.season);
    const slot = spec.slots.findIndex((_, index) => !this.entries.some((e) => e.placeSlot === index));
    if (slot < 0) return;
    const entry = await this.standOn(slot, slot, 'new', classIndex, undefined, stageInfo(undefined, className));
    if (!entry) return;
    if (request !== this.previewRequest) { this.removeEntry(entry); return; }
    entry.character.bodyTint?.setScalar(1);
    entry.label?.classList.add('preview');
    entry.label?.setAttribute('data-preview', '1');
    const nameLine = entry.label?.querySelector('b');
    if (nameLine) nameLine.textContent = '✦';
    this.preview = entry;
  }

  /** The class shown for a new character, or null. */
  get previewClass(): number | null { return this.preview?.character.classIndex ?? null; }

  /** A character on a place of the scene, with its label (not yet in the list). */
  private async standOn(slot: number, placeSlot: number, name: string, classIndex: number, equipment: EquipmentAppearance | undefined, info: Text[]): Promise<StageEntry | null> {
    const spec = stageSpec(this.season);
    const place = spec.slots[placeSlot];
    if (!place) return null;
    const character = await createPlayerCharacter({ id: 0x7f00 + placeSlot, name, bodySet: classIndex + 1, equipment });
    if (this.disposed) return null;
    character.position.set(place.x, place.y);
    character.cell = { x: Math.floor(place.x / 100), y: Math.floor(place.y / 100) };
    character.angle = (place.angle * Math.PI) / 180;
    character.fixedAngle = character.angle;
    character.fixedHeight = stageHeightFor(this.season, equipment);
    // CreateHero: 1.2, a Rage Fighter 1.35.
    character.group.scale.setScalar(classIndex === 6 ? 1.35 : 1.2);
    character.bodyTint = new THREE.Color().setScalar(stageLight(false));
    character.group.name = `character-stage-${placeSlot}`;
    let label: HTMLDivElement | null = null;
    if (this.options.labelParent) {
      // Name, level and class over the character (owner 2026-11-28: on each character, not in a box).
      label = document.createElement('div');
      label.className = 'stage-label';
      const nameLine = document.createElement('b');
      nameLine.textContent = name;
      const infoLine = document.createElement('small');
      infoLine.append(...info);
      label.append(nameLine, infoLine);
      label.style.visibility = 'hidden';
      this.options.labelParent.append(label);
    }
    this.options.root.add(character.group);
    return { slot, placeSlot, name, character, label };
  }

  /** Picks a character by unique name (null: none), with the click sound when asked. */
  selectByName(name: string | null, sound = false): void {
    const entry = name !== null ? this.entries.find((e) => e.name === name) : undefined;
    if (name !== null && !entry) return;
    this.selectedNameValue = name;
    this.refreshLights();
    this.options.onSelectionChange?.(entry?.slot ?? null, name);
    if (sound && name !== null) this.options.playSound?.('SOUND_CLICK01');
  }

  /** Picks a character by slot (null: none), with the click sound when asked. */
  select(slot: number | null, sound = false): void {
    if (slot === null) { this.selectByName(null, sound); return; }
    const entry = this.entries.find((e) => e.slot === slot);
    if (!entry) return;
    this.selectByName(entry.name, sound);
  }

  /** The character under a point of the page, or null (the nearest one to the camera wins). */
  characterAt(clientX: number, clientY: number): { slot: number; name: string } | null {
    const rect = this.options.canvas.getBoundingClientRect();
    let best: { slot: number; name: string; distance: number } | null = null;
    for (const entry of this.entries) {
      entry.character.pickBounds(box);
      if (box.isEmpty()) continue;
      let left = Infinity, right = -Infinity, top = Infinity, bottom = -Infinity, behind = false;
      for (let i = 0; i < 8; i++) {
        corner.set(i & 1 ? box.max.x : box.min.x, i & 2 ? box.max.y : box.min.y, i & 4 ? box.max.z : box.min.z).project(this.options.camera);
        if (corner.z < -1 || corner.z > 1) { behind = true; break; }
        const x = rect.left + ((corner.x + 1) / 2) * rect.width, y = rect.top + ((1 - corner.y) / 2) * rect.height;
        left = Math.min(left, x); right = Math.max(right, x); top = Math.min(top, y); bottom = Math.max(bottom, y);
      }
      if (behind || clientX < left || clientX > right || clientY < top || clientY > bottom) continue;
      const distance = this.options.camera.position.distanceTo(entry.character.group.getWorldPosition(corner));
      if (!best || distance < best.distance) best = { slot: entry.slot, name: entry.name, distance };
    }
    return best ? { slot: best.slot, name: best.name } : null;
  }

  /** The slot of the character under a point of the page, or null (the nearest one to the camera wins). */
  slotAt(clientX: number, clientY: number): number | null {
    return this.characterAt(clientX, clientY)?.slot ?? null;
  }

  /** Where a character's chest is on the page (tests click there), or null when it isn't standing or isn't in view. */
  screenPointOf(slot: number): { x: number; y: number } | null {
    const entry = this.entries.find((e) => e.slot === slot);
    if (!entry) return null;
    entry.character.group.updateWorldMatrix(true, false);
    const point = entry.character.group.localToWorld(new THREE.Vector3(0, 0, 110)).project(this.options.camera);
    if (point.z < -1 || point.z > 1) return null;
    const rect = this.options.canvas.getBoundingClientRect();
    return { x: rect.left + ((point.x + 1) / 2) * rect.width, y: rect.top + ((1 - point.y) / 2) * rect.height };
  }

  /** One frame: the characters stand and breathe, the rings turn and glow. */
  update(dt: number): void {
    if (!this.data) return;
    this.time += dt * 1000;
    this.placeCamera();
    const spec = stageSpec(this.season);
    const world = { heights: this.data.heights, flags: this.data.flags, light: this.data.light, mapNumber: spec.mapNumber };
    for (const entry of this.entries) entry.character.update(dt, world);
    this.preview?.character.update(dt, world);
    this.placeLabels();
    const picked = this.entries.find((e) => e.name === this.selectedNameValue);
    const lumi = ringBrightness(this.time);
    this.rings.forEach((ring, index) => {
      ring.visible = !!picked;
      if (!picked) return;
      const ground = this.data ? sampleHeight(this.data.heights, picked.character.position.x, picked.character.position.y) : spec.baseHeight;
      ring.position.set(picked.character.position.x, picked.character.position.y, Math.max(ground, spec.baseHeight) + 2 + index);
      // The big ring turns one way, the small one the other (WorldTime·0.01 degrees).
      ring.rotation.set(0, 0, ((index === 0 ? 1 : -1) * this.time * 0.01 * Math.PI) / 180);
      (ring.material as THREE.MeshBasicMaterial).color.setScalar(lumi);
    });
  }

  /** Puts the world, characters and listeners away and gives the camera back its settings. */
  dispose(): void {
    this.disposed = true;
    for (const [type, listener] of this.listeners) this.options.canvas.removeEventListener(type, listener);
    this.listeners.length = 0;
    for (const entry of [...this.entries]) this.removeEntry(entry);
    if (this.preview) { this.removeEntry(this.preview); this.preview = null; }
    for (const ring of this.rings) {
      this.options.root.remove(ring);
      ring.geometry.dispose();
      (ring.material as THREE.Material).dispose();
    }
    this.rings.length = 0;
    if (this.world) { this.options.root.remove(this.world.group); disposeGroup(this.world.group); }
    this.world = null;
    this.data = null;
    this.options.canvas.style.cursor = '';
    if (this.savedCamera) {
      Object.assign(this.options.camera, this.savedCamera);
      this.options.camera.updateProjectionMatrix();
      this.savedCamera = null;
    }
  }

  private placeCamera(): void {
    const camera = this.options.camera;
    const spec = stageSpec(this.season);
    this.savedCamera ??= { fov: camera.fov, near: camera.near, far: camera.far };
    const fov = stageVerticalFov(camera.aspect, spec.camera.hFov);
    if (camera.fov !== fov || camera.near !== spec.camera.near || camera.far !== spec.camera.far) {
      camera.fov = fov;
      camera.near = spec.camera.near;
      camera.far = spec.camera.far;
      camera.updateProjectionMatrix();
    }
    const { forward, up } = cameraBasis(spec.camera.angle);
    const [x, y, z] = spec.camera.position;
    // Game coordinates (x, y, z up) to the scene's (x, z, -y), as main.ts toScene.
    camera.position.set(x, z, -y);
    camera.up.set(up[0], up[2], -up[1]);
    const active = this.preview ? [...this.entries, this.preview] : this.entries;
    const look = portraitLookTarget(
      spec.camera.position,
      forward,
      camera.aspect,
      active.map((e) => ({ x: e.character.position.x, y: e.character.position.y, z: spec.baseHeight + 100 })),
    );
    camera.lookAt(look[0], look[2], -look[1]);
  }

  private refreshLights(): void {
    for (const entry of this.entries) {
      const picked = entry.name === this.selectedNameValue;
      entry.character.bodyTint?.setScalar(stageLight(picked));
      entry.label?.classList.toggle('picked', picked);
    }
  }

  /** The labels follow the characters' heads on the page. */
  private placeLabels(): void {
    const canvasRect = this.options.canvas.getBoundingClientRect();
    const parentRect = this.options.labelParent?.getBoundingClientRect();
    if (!parentRect) return;
    const placed: { label: HTMLDivElement; x: number; y: number; half: number; height: number }[] = [];
    for (const entry of this.preview ? [...this.entries, this.preview] : this.entries) {
      if (!entry.label) continue;
      entry.character.group.updateWorldMatrix(true, false);
      // A little over the head of the scaled body.
      const point = entry.character.group.localToWorld(corner.set(0, 0, 215)).project(this.options.camera);
      const shown = point.z >= -1 && point.z <= 1;
      entry.label.style.visibility = shown ? 'visible' : 'hidden';
      if (!shown) continue;
      // Kept whole on the screen: a label at a narrow screen's edge moves in rather than out.
      const half = entry.label.offsetWidth / 2;
      const across = canvasRect.left + ((point.x + 1) / 2) * canvasRect.width - parentRect.left;
      const x = parentRect.width > 2 * half + 4 ? Math.min(Math.max(across, half + 2), parentRect.width - half - 2) : across;
      const y = canvasRect.top + ((1 - point.y) / 2) * canvasRect.height - parentRect.top;
      placed.push({ label: entry.label, x, y, half, height: entry.label.offsetHeight });
    }
    // Names that would touch (five or more characters on a narrow screen) go up, left to right, until they clear every
    // name already placed. The heads are at different heights on the screen, so this compares the real boxes (not "one
    // row up"): a name lifted one row can still land on a neighbour whose head is a few pixels higher.
    placed.sort((a, b) => a.x - b.x);
    const boxes: { left: number; right: number; top: number; bottom: number }[] = [];
    for (const item of placed) {
      let bottom = item.y;
      for (let pass = 0; pass <= placed.length; pass++) {
        const top = bottom - item.height;
        const hit = boxes.find((b) => b.right + 2 > item.x - item.half && item.x + item.half + 2 > b.left && b.bottom + 2 > top && bottom + 2 > b.top);
        if (!hit) break;
        bottom = hit.top - 2;
      }
      boxes.push({ left: item.x - item.half, right: item.x + item.half, top: bottom - item.height, bottom });
      item.label.style.transform = `translate(${Math.round(item.x)}px, ${Math.round(bottom)}px) translate(-50%, -100%)`;
    }
  }

  private removeEntry(entry: StageEntry): void {
    entry.label?.remove();
    this.options.root.remove(entry.character.group);
    const index = this.entries.indexOf(entry);
    if (index >= 0) this.entries.splice(index, 1);
  }

  private listen(): void {
    const canvas = this.options.canvas;
    const on = (type: string, listener: (event: MouseEvent) => void) => {
      const wrapped = listener as EventListener;
      canvas.addEventListener(type, wrapped);
      this.listeners.push([type, wrapped]);
    };
    on('pointermove', (event) => {
      this.hoveredName = this.characterAt(event.clientX, event.clientY)?.name ?? null;
      canvas.style.cursor = this.hoveredName !== null ? 'pointer' : '';
    });
    on('click', (event) => {
      const hit = this.characterAt(event.clientX, event.clientY);
      if (!hit) return;
      this.selectByName(hit.name, true);
      this.options.onSelect?.(hit.slot, hit.name);
    });
    on('dblclick', (event) => {
      const hit = this.characterAt(event.clientX, event.clientY);
      if (!hit) return;
      this.options.onEnter?.(hit.slot, hit.name);
    });
  }
}

function disposeGroup(group: THREE.Object3D): void {
  group.traverse((object) => {
    const mesh = object as THREE.Mesh;
    mesh.geometry?.dispose();
  });
}
