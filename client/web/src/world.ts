// Loads a world: terrain, walkability and the static objects placed on it.
// Lorencia's object types follow the model table of MapManager.cpp (world 0);
// the other worlds name their models Object01.bmd, Object02.bmd, ... by type + 1.

import * as THREE from 'three';
import { parseTerrainMapping, parseTerrainAttributes, parseTerrainHeight, parseWorldObjects } from './formats.js';
import { fetchBytes, loadModel, computeBoneMatrices, buildGeometries, createMaterial } from './bmd.js';
import { createTerrain, loadLightMap, sampleLight } from './terrain.js';
import { recordMissingAsset, setCurrentMapForDiagnostics } from './render/missingAssets.js';
import type { TerrainMapping, WorldObject } from './formats.js';
import type { TerrainFog, TerrainMesh } from './terrain.js';
import { EVENT_MAP_NAMES, KNOWN_MAPS, mapName } from './mapNames.js';
export { KNOWN_MAPS, mapName };

/** Everything loaded for a map before it is built into the scene. */
export interface WorldData {
  mapNumber: number;
  /** The data folder number (WorldN, ObjectN). */
  worldNumber: number;
  dir: string;
  mapping: TerrainMapping;
  /** Walkability flags per cell (TerrainFlag). */
  flags: Uint16Array;
  heights: Float32Array;
  objects: WorldObject[];
  /** The light map: r, g, b per cell. */
  light: Float32Array;
}

export interface World {
  group: THREE.Group;
  terrain: TerrainMesh;
  /** The roofs that fade out while the hero is inside a building, null on maps without them. */
  indoorFade: IndoorFade | null;
}

/**
 * The objects of a map that fade out while the hero stands on a building's floor tile, so the hero is seen
 * inside (ZzzObject.cpp, RenderObject: AlphaTarget 0 when HeroTile is a floor, else 1). By map number.
 */
const INDOOR_FADES: Record<number, { types: number[]; indoors: (tile: number) => boolean }> = {
  0: { types: [125, 126], indoors: (tile) => tile === 4 },                         // Lorencia: MODEL_HOUSE_WALL01 + 4 and + 5, on the wooden floor
  2: { types: [81, 82, 96, 98, 99], indoors: (tile) => tile === 3 || tile >= 10 }, // Devias
};

/**
 * The objects of a map the desktop never draws (CreateObject sets HiddenMesh -2): markers it keeps only for what they
 * do, e.g. Lorencia's pose boxes (where a character sits) and its light posts (where fire is drawn). Drawn, they were
 * the black slabs over Lorencia's buildings. By map number (ZzzObject.cpp, CreateObject and RenderObject).
 */
export const HIDDEN_OBJECTS: Record<number, number[]> = hiddenObjects([
  // Each map's CreateObject and its per-frame object code (MoveObject, the maps' Move...Visual and their effect
  // passes) in ZzzObject.cpp and World/GameMaps: the types it sets HiddenMesh -2 for with no condition. They are
  // light, smoke and sound emitters, sitting spots and other markers.
  [[0], [130, 131, 132, 133]],               // Lorencia: MODEL_LIGHT01 to + 2 (their fire is drawn), MODEL_POSE_BOX
  [[1], [39, 40, 51, 52, 60]],               // Dungeon
  [[2], [91, 100]],                          // Devias
  [[3], [38]],                               // Noria
  [[4], [24, 25]],                           // Lost Tower
  [[6], [38]],                               // Arena
  [[7], [22, 39]],                           // Atlans
  [[8], [60, 63, 64, 70, 76, 83]],           // Tarkan
  [[10], range(0, 5)],                       // Icarus
  // Blood Castle: two markers stay hidden until the event's action shows them (PKKey 4), which isn't played here.
  [[...range(11, 17), 52], [9, 10]],
  // Chaos Castle: 6-12 always; 18-35 are hidden from the start and shown only at some castle levels, which aren't
  // played here.
  [[...range(18, 23), 53], [...range(6, 12), ...range(18, 35)]],
  [[...range(24, 29), 36], range(35, 40)],   // Hellas (Kalima)
  // Valley of Loren: always 0, 42, 52-54; the rest as when no siege runs (GMBattleCastle.cpp; type 4 left out, the
  // map's code both hides and shows it every frame).
  [[30], [0, 11, 37, 41, ...range(42, 48), ...range(52, 54), 66, 67, 68, 69, ...range(71, 76), 88]],
  [[31], [1, 3, 42, 44, 45, 53]],            // Land of Trials
  [[33, 54], [56, 57, 58, 59, 60, 62, 63, 67, 70]], // Aida, the character scene
  [[34], [57, 71, 72, 73, 74, 77, 78, 81, 82, 83, 84]], // Crywolf (81, the statue's shine: only while the war runs)
  [[35], [2, 3, 5, 6]],                      // Crywolf's second map
  [[37, 40], [37, 59, 60, 61, 62, 81, 82, 83, 97, 107, 108]], // Kanturu, the GM area
  [[38], [...range(45, 56), 65]],            // Kanturu Relics
  [[39], [1, 11, 32, ...range(45, 53), 57, 58, 70]], // Kanturu's Refinery Tower
  [[41, 42], [2, 3, 5, 6, 58, 59, 60, ...range(85, 93)]], // the third class change quest
  [[...range(45, 50)], range(70, 79)],       // Illusion Temple
  [[51], [0, 54, ...range(58, 62), ...range(133, 147), ...range(149, 155)]], // Elbeland
  [[55], [84, 85, 87, 89]],                  // the login scene
  [[56], [57, 71, 72, 73, 74, 77, 78]],      // Swamp of Calmness
  [[57, 58], [70, 80]],                      // Raklion
  [[62], [26, 27, 28]],                      // Santa's Village
  [[63], range(0, 6)],                       // Vulcanus
  [[64], [34, 35, 36]],                      // the duel arena
  [[65], [70, 80, 99, 101]],                 // Doppelganger
  [[66], [...range(0, 6), 47, 48]],
  [[67], [22, 47, 48]],
  [[68], [37, 47, 48, 59, 60, 61, 62, 81, 82, 83, 97, 107, 108]],
  [[...range(69, 72)], [79, 80, 82, 83, 84, 85, 86, 129, 130, 131, 132]], // Imperial Guardian (maps 69-72)
  [[73, 74], [79, 80, 82, 83, 84, 85, 86, 129, 130, 131]], // Character/Login scenes (maps 73-74): keep type 132 (Object133.bmd)
  [[79], [54, 55, 56, 57, 58, 67]],          // Loren Market
  [[80, 81], [113, 114, 115, 116, 118]],     // Karutan
  // The Season 9 maps (Data_S9; the desktop source here has no case for them): the same kind of markers, each a bare
  // 50-unit cube on a plain texture (BosBB.jpg, runeword_r.jpg, br001.jpg) named for the effect it stands for:
  // 안개박스 fog box, 연기박스 smoke box, 불박스 fire box, 유령박스 ghost box, 물보라 spray, 불기운 heat, 반짝솟음
  // rising sparkles. Drawn, they were the translucent blue cubes of Debenter and the dark boxes over Uruk's portals
  // (2026-12-04). Chaos Castle's and Illusion Temple's own boxes are the rows above. What they give off is drawn by
  // game/markerEffects.ts.
  [[91, 92], [38, 54, 55, 56, 57, 69, 80]], // Acheron
  [[95, 96], range(56, 67)],                 // Debenter
  [[97], range(6, 12)],                      // Chaos Castle Survival (Chaos Castle's files: its cloud boxes)
  [[98, 99], range(70, 79)],                 // Illusion Temple League
  [[100, 101], [27, ...range(87, 94), 105, 106]], // Uruk Mountain
  // The two Season 9 scene folders no game map loads (maps 93 and 94 would: filesFolder): Object94 is the new
  // character scene (cha01-cha05, 13-17: the five places, 50x50x200 boxes; 별똥별 shooting stars 39 and 40; smoke
  // boxes 54-56), Object95 the new login scene (안개박스 fog box 38, 연기박스01 smoke box 54). Hidden in case one is
  // ever shown, as the same kind of markers.
  [[93], [...range(13, 17), 39, 40, ...range(54, 56)]],
  [[94], [38, 54]],
]);

/** The numbers from `first` to `last`. */
function range(first: number, last: number): number[] {
  return Array.from({ length: last - first + 1 }, (_, index) => first + index);
}

/** The hidden types by map number, from (maps, types) rows. */
function hiddenObjects(rows: [number[], number[]][]): Record<number, number[]> {
  const out: Record<number, number[]> = {};
  for (const [maps, types] of rows) for (const map of maps) out[map] = [...new Set([...(out[map] ?? []), ...types])];
  return out;
}

export interface IndoorFade {
  meshes: THREE.InstancedMesh[];
  indoors: (tile: number) => boolean;
  alpha: number;
}

/** The desktop eases an object's alpha 10% of the way to its target per frame at 25 frames a second (Alpha, ZzzAI.cpp). */
const FADE_STEPS_PER_SECOND = 25;
const FADE_STEP = 0.1;

/** Fades the roofs out while the hero stands on the floor tile `tile` inside a building, and back in outside. */
export function updateIndoorFade(fade: IndoorFade, tile: number, dt: number): void {
  const target = fade.indoors(tile) ? 0 : 1;
  if (fade.alpha === target) return;
  fade.alpha += (target - fade.alpha) * (1 - Math.pow(1 - FADE_STEP, dt * FADE_STEPS_PER_SECOND));
  if (Math.abs(target - fade.alpha) < 0.01) fade.alpha = target;
  for (const mesh of fade.meshes) {
    const material = mesh.material as THREE.MeshBasicMaterial;
    const base = mesh.userData.baseLook as { transparent: boolean; depthWrite: boolean; opacity: number };
    const solid = fade.alpha >= 1;
    material.transparent = solid ? base.transparent : true;
    material.depthWrite = solid ? base.depthWrite : false;
    material.opacity = base.opacity * fade.alpha;
    material.needsUpdate = true;
    mesh.visible = fade.alpha >= 0.01;
  }
}

const LORENCIA_MODELS: [name: string, firstType: number, count: number][] = [
  ['Tree', 0, 13], ['Grass', 20, 8], ['Stone', 30, 5], ['StoneStatue', 40, 3], ['SteelStatue', 43, 1],
  ['Tomb', 44, 3], ['FireLight', 50, 2], ['Bonfire', 52, 1], ['DoungeonGate', 55, 1], ['MerchantAnimal', 56, 2],
  ['TreasureDrum', 58, 1], ['TreasureChest', 59, 1], ['Ship', 60, 1], ['SteelWall', 65, 3], ['SteelDoor', 68, 1],
  ['StoneWall', 69, 6], ['StoneMuWall', 75, 4], ['Bridge', 80, 1], ['Fence', 81, 4], ['BridgeStone', 85, 1],
  ['StreetLight', 90, 1], ['Cannon', 91, 3], ['Curtain', 95, 1], ['Sign', 96, 2], ['Carriage', 98, 4],
  ['Straw', 102, 2], ['Waterspout', 105, 1], ['Well', 106, 4], ['Hanging', 110, 1], ['Stair', 111, 1],
  ['House', 115, 5], ['Tent', 120, 1], ['HouseWall', 121, 6], ['HouseEtc', 127, 3], ['Light', 130, 3],
  ['PoseBox', 133, 1], ['Furniture', 140, 7], ['Candle', 150, 1], ['Beer', 151, 3],
];

const MAX_WORLD_OBJECTS = 160;
const DEGREES = Math.PI / 180;

function modelFileName(name: string, number: number): string {
  return `${name}${String(number).padStart(2, '0')}.bmd`;
}

export function worldModelFiles(worldNumber: number): Map<number, string> {
  const files = new Map<number, string>();
  if (worldNumber === 1) {
    for (const [name, firstType, count] of LORENCIA_MODELS) {
      for (let i = 0; i < count; i++) files.set(firstType + i, modelFileName(name, i + 1));
    }
  } else {
    for (let type = 0; type < MAX_WORLD_OBJECTS; type++) files.set(type, modelFileName('Object', type + 1));
  }
  return files;
}

// The data folder a server map loads from (CMapManager::GetFilesFolder): events with
// several maps share one folder.
const SHARED_FOLDERS = [
  { maps: [11, 12, 13, 14, 15, 16, 17, 52], folder: 12 }, // Blood Castle
  { maps: [18, 19, 20, 21, 22, 23, 53, 97], folder: 19 }, // Chaos Castle & Chaos Castle Survival
  { maps: [24, 25, 26, 27, 28, 29, 36], folder: 25 },     // Kalima
  { maps: [45, 46, 47, 48, 49, 50], folder: 47 },         // Illusion Temple
  { maps: [9, 32], folder: 10 },                          // Devil Square (32 is the second one, GetLoadedWorld)
  { maps: [91, 92], folder: 92 },                         // Acheron & Acheron (Arca War)
  { maps: [95, 96], folder: 96 },                         // Debenter & Debenter (Arca War)
  { maps: [98, 99], folder: 99 },                         // Illusion Temple League 1 & 2
  { maps: [100, 101], folder: 101 },                      // Uruk Mountain & Uruk Mountain (Arca War)
];

export function filesFolder(mapNumber: number): number {
  return SHARED_FOLDERS.find((entry) => entry.maps.includes(mapNumber))?.folder ?? mapNumber + 1;
}

export const ALL_MAP_NUMBERS = [
  ...new Set([
    ...KNOWN_MAPS,
    ...SHARED_FOLDERS.flatMap((entry) => entry.maps),
    ...EVENT_MAP_NAMES.flatMap((entry) => entry.maps),
  ]),
].sort((a, b) => a - b);

export async function loadWorldData(mapNumber: number): Promise<WorldData> {
  const worldNumber = filesFolder(mapNumber);
  const dir = `World${worldNumber}`;
  const [mapBytes, attBytes, objBytes, heightBytes, light] = await Promise.all([
    fetchBytes(`/data/${dir}/EncTerrain${worldNumber}.map`),
    fetchBytes(`/data/${dir}/EncTerrain${worldNumber}.att`),
    fetchBytes(`/data/${dir}/EncTerrain${worldNumber}.obj`),
    fetchBytes(`/data/${dir}/TerrainHeight.OZB`),
    loadLightMap(`${dir}/TerrainLight.jpg`),
  ]);
  return {
    mapNumber,
    worldNumber,
    dir,
    mapping: parseTerrainMapping(mapBytes),
    flags: parseTerrainAttributes(attBytes),
    heights: parseTerrainHeight(heightBytes),
    objects: parseWorldObjects(objBytes).objects,
    light,
  };
}

/** An object's matrix in the world. */
export function objectMatrix(object: WorldObject): THREE.Matrix4 {
  const [x, y, z] = object.position;
  const rotation = new THREE.Euler(object.angle[0] * DEGREES, object.angle[1] * DEGREES, object.angle[2] * DEGREES, 'ZYX');
  return new THREE.Matrix4().compose(
    new THREE.Vector3(x, y, z),
    new THREE.Quaternion().setFromEuler(rotation),
    new THREE.Vector3(object.scale, object.scale, object.scale),
  );
}

/**
 * The folders a world object's textures are looked for in: its own, then those of the models the desktop loads first. It
 * keeps every loaded texture by name, so an object finds one its own folder lacks: the weapons and shields on display
 * (Devias's racks, Object3: sword14, hound_shield1, shield05, ...) in Item, the armoured statues of map 102 in Player and
 * NPC, the bones in the grass (Object35 and others: bons) in Monster. Drawn without, they were grey (map check
 * 2026-11-20, i385).
 */
export function objectTextureFolders(objectDir: string): string[] {
  return [objectDir, 'Item', 'Player', 'NPC', 'Monster', 'Skill'];
}

/** The bones of a map's object types in the pose the world draws them (their first), for the lights that sit on them. */
export async function restingBones(data: Pick<WorldData, 'worldNumber' | 'dir'>, types: readonly number[]): Promise<Map<number, THREE.Matrix4[]>> {
  const files = worldModelFiles(data.worldNumber);
  const bones = new Map<number, THREE.Matrix4[]>();
  await Promise.all(types.map(async (type) => {
    const file = files.get(type);
    if (!file) return;
    // A missing model is told by the world's own building.
    const model = await loadModel(`Object${data.worldNumber}`, file).catch(() => null);
    if (model) bones.set(type, computeBoneMatrices(model, 0, 0));
  }));
  return bones;
}

// One instanced mesh per model mesh, so the 2,000+ objects of a map draw in a few hundred calls.
async function buildObjectType(mapNumber: number, objectId: number, objectDir: string, fileName: string, placements: WorldObject[], light: Float32Array): Promise<THREE.InstancedMesh[]> {
  let model;
  try {
    model = await loadModel(objectDir, fileName);
  } catch (error) {
    const file = `${objectDir}/${fileName}`;
    if (recordMissingAsset({ map: mapNumber, objectId, file, kind: 'model' })) {
      console.warn('Model missing:', file, (error as Error).message);
    }
    return [];
  }
  const parts = buildGeometries(model, computeBoneMatrices(model, 0, 0));
  const color = new THREE.Color();
  return Promise.all(parts.map(async (part) => {
    const material = await createMaterial(objectTextureFolders(objectDir), part.textureName, { objectId });
    const mesh = new THREE.InstancedMesh(part.geometry, material, placements.length);
    placements.forEach((object, index) => {
      mesh.setMatrixAt(index, objectMatrix(object));
      sampleLight(light, object.position[0], object.position[1], color);
      color.setRGB(Math.max(color.r, 0.22), Math.max(color.g, 0.22), Math.max(color.b, 0.22));
      mesh.setColorAt(index, color);
    });
    mesh.computeBoundingSphere();
    mesh.userData.model = fileName;
    return mesh;
  }));
}

/** The map's objects that are drawn, by type: those with a model, less the ones the desktop never draws. */
export function drawnObjects(data: Pick<WorldData, 'worldNumber' | 'mapNumber' | 'objects'>): Map<number, WorldObject[]> {
  const files = worldModelFiles(data.worldNumber);
  const byType = new Map<number, WorldObject[]>();
  const hidden = HIDDEN_OBJECTS[data.mapNumber] as number[] | undefined;
  for (const object of data.objects) {
    if (!files.has(object.type) || hidden?.includes(object.type)) continue;
    if (!byType.has(object.type)) byType.set(object.type, []);
    byType.get(object.type)!.push(object);
  }
  return byType;
}

/** Illusion Temple's maps (45-50) and Season 9's Illusion Temple League (98, 99): their floors float over the void. */
export const ILLUSION_TEMPLE_MAPS: readonly number[] = [45, 46, 47, 48, 49, 50, 98, 99];

/** The terrain tile drawn as a hole on a map (createTerrain's holeTile), or -1: Illusion Temple's tile 4. */
export function terrainHoleTile(mapNumber: number): number {
  return ILLUSION_TEMPLE_MAPS.includes(mapNumber) ? 4 : -1;
}

const ICARUS = 10;

/** Whether a map's ground is drawn: not in Icarus, where the ways float in the sky (MainScene.cpp, WD_10HEAVEN). */
export function drawsGround(mapNumber: number): boolean {
  return mapNumber !== ICARUS;
}

/** The colour behind a map (SceneManager.cpp SetWorldClearColor): Icarus's blue, elsewhere the web's own dark one. */
export function skyColor(mapNumber: number): THREE.Color {
  return mapNumber === ICARUS ? new THREE.Color(3 / 256, 25 / 256, 44 / 256) : new THREE.Color(0x0a0d14);
}

export async function createWorld(data: WorldData, fog: TerrainFog, onProgress?: (progress: number) => void): Promise<World> {
  setCurrentMapForDiagnostics(data.mapNumber);
  const group = new THREE.Group();
  const terrain = await createTerrain({
    worldDir: data.dir, heights: data.heights, mapping: data.mapping, light: data.light, fog, holeTile: terrainHoleTile(data.mapNumber),
  });
  group.add(terrain);

  const files = worldModelFiles(data.worldNumber);
  const byType = drawnObjects(data);
  const objectDir = `Object${data.worldNumber}`;
  const fadeRule = INDOOR_FADES[data.mapNumber] as (typeof INDOOR_FADES)[number] | undefined;
  const indoorFade: IndoorFade | null = fadeRule ? { meshes: [], indoors: fadeRule.indoors, alpha: 1 } : null;
  let done = 0;
  await Promise.all([...byType].map(async ([type, placements]) => {
    const meshes = await buildObjectType(data.mapNumber, type, objectDir, files.get(type)!, placements, data.light);
    meshes.forEach((mesh) => group.add(mesh));
    if (indoorFade && fadeRule?.types.includes(type)) {
      for (const mesh of meshes) {
        // Each roof mesh has its own material (createMaterial makes one per part), so fading it touches nothing else.
        const material = mesh.material as THREE.MeshBasicMaterial;
        mesh.userData.baseLook = { transparent: material.transparent, depthWrite: material.depthWrite, opacity: material.opacity };
        indoorFade.meshes.push(mesh);
      }
    }
    onProgress?.(++done / byType.size);
  }));
  return { group, terrain, indoorFade: indoorFade && indoorFade.meshes.length ? indoorFade : null };
}
