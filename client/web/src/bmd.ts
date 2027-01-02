// Turns parsed BMD models into three.js geometry and materials.
// Bone math follows the client: each key's rotation is an Euler angle in radians
// turned into a quaternion as in AngleQuaternion (Core/Math), which matches
// three.js' 'ZYX' Euler order; a bone's matrix is its parent's times its own.

import * as THREE from 'three';
import { KTX2Loader } from 'three/examples/jsm/loaders/KTX2Loader.js';
import { parseBMD, decodeTGA } from './formats.js';
import { getTextureQuality } from './ui/settingsWindow.js';
import type { BMDModel, BMDMesh, BMDBoneFrames } from './formats.js';
import { currentSeason, onSeasonChange, seasonDataUrl } from './dataRoot.js';
import { trackLoad } from './loadProgress.js';
import { recordMissingAsset } from './render/missingAssets.js';

const ALPHA_TEST = 0.25;

export interface Ktx2TextureLoader {
  loadAsync(url: string): Promise<THREE.Texture>;
  dispose(): void;
}

const fileCache = new Map<string, Promise<Uint8Array>>();
const textureCache = new Map<string, Promise<THREE.Texture | null>>();
let ktx2Loader: Ktx2TextureLoader | null = null;
let dataBasePrefix = '';

/**
 * Sets an optional URL prefix for `/data/...` asset fetches (used when embedding the
 * renderer outside the web client's origin/root, such as `/world-editor` in AdminPanel).
 */
export function setDataBaseUrl(prefix: string): void {
  dataBasePrefix = prefix.replace(/\/+$/, '');
  fileCache.clear();
  textureCache.clear();
  modelCache.clear();
}

/** Resolves a `/data/...` asset URL: the season of the world being played, then the configured base prefix. */
export function resolveDataUrl(url: string): string {
  if (!url.startsWith('/data/')) return url;
  const seasonal = seasonDataUrl(url);
  return dataBasePrefix ? `${dataBasePrefix}${seasonal}` : seasonal;
}

// Another season's files have the same names: nothing loaded for one is shown in the other.
onSeasonChange(() => {
  fileCache.clear();
  textureCache.clear();
  modelCache.clear();
});

/** Initializes the KTX2 GPU-compressed texture transcoder for the active WebGL renderer. */
export function setKtx2Renderer(renderer: THREE.WebGLRenderer): void {
  ktx2Loader?.dispose();
  ktx2Loader = new KTX2Loader().setTranscoderPath('/vendor/basis/').detectSupport(renderer);
}

/** Ensures a KTX2 transcoder is initialized when an auxiliary renderer creates textures before the main loop. */
export function ensureKtx2Renderer(renderer: THREE.WebGLRenderer): void {
  if (!ktx2Loader) setKtx2Renderer(renderer);
}

/** Overrides the KTX2 loader (or resets cached asset manifest/textures) for automated tests. */
export function setKtx2LoaderForTests(loader: Ktx2TextureLoader | null): void {
  ktx2Loader = loader;
  manifestPromise = null;
  fileCache.clear();
  textureCache.clear();
}

/** Clears the decoded texture cache (for example after changing texture quality). */
export function clearTextureCache(): void {
  textureCache.clear();
}

export async function fetchBytes(url: string): Promise<Uint8Array> {
  const resolved = resolveDataUrl(url);
  if (!fileCache.has(resolved)) {
    // Counted for the loading bars (loadProgress.ts): once per file, from its start until it is in.
    const pending = trackLoad(fetch(resolved).then(async (response) => {
      if (!response.ok) throw new Error(`${response.status} ${resolved}`);
      return new Uint8Array(await response.arrayBuffer());
    }));
    pending.catch(() => fileCache.delete(resolved)); // a failed fetch may be tried again
    fileCache.set(resolved, pending);
  }
  return fileCache.get(resolved)!;
}

// Parsed once per file: every player shares player.bmd (3 MB, ~25 ms to parse), so parsing it for each
// character that came into view froze the game for a moment (the hero stopped mid-walk). Nothing
// changes a parsed model; the geometry built from it is each character's own.
const modelCache = new Map<string, Promise<BMDModel>>();

export function loadModel(dir: string, fileName: string): Promise<BMDModel> {
  const url = `/data/${dir}/${fileName}`;
  let model = modelCache.get(url);
  if (!model) {
    model = fetchBytes(url).then(parseBMD);
    model.catch(() => modelCache.delete(url)); // a failed load may be tried again
    modelCache.set(url, model);
  }
  return model;
}

// Texture scripts in the file name (TextureScript.cpp): the letters after the first
// "_" can be R (bright), H (hidden mesh), S (stream mesh) and N (no blending).
// Hair is drawn as hair, not bright, like the client's IsHair textures.
interface TextureKind {
  isTga: boolean;
  additive: boolean;
  hidden: boolean;
}

const SCRIPT_TOKEN_RE = /^(?:[RHSN]|DC|DT)+$/;

function textureKind(name: string): TextureKind {
  const lower = name.toLowerCase();
  const isTga = lower.endsWith('.tga');
  if (lower === 'mu_rgb_lights.jpg') {
    return { isTga, additive: true, hidden: false };
  }
  const underscore = name.indexOf('_');
  const rawScript = underscore < 0 ? '' : name.slice(underscore + 1, underscore + 5).split('.')[0];
  const script = SCRIPT_TOKEN_RE.test(rawScript) ? rawScript : '';
  const isHair = lower.startsWith('hair');
  return {
    isTga,
    additive: script.includes('R') && !script.includes('N') && !isHair,
    hidden: script.includes('H'),
  };
}

async function decodeTexture(url: string, isTga: boolean): Promise<THREE.Texture> {
  const bytes = await fetchBytes(url);
  if (isTga) {
    const { width, height, pixels } = decodeTGA(bytes);
    const texture = new THREE.DataTexture(pixels, width, height, THREE.RGBAFormat);
    texture.needsUpdate = true;
    return texture;
  }
  const bitmap = await createImageBitmap(new Blob([bytes], { type: 'image/jpeg' }));
  const texture = new THREE.Texture(bitmap);
  texture.flipY = false;
  texture.needsUpdate = true;
  return texture;
}

async function tryLoadKtx2(url: string): Promise<THREE.Texture | null> {
  if (!ktx2Loader) return null;
  const ktx2Url = url.replace(/\.(ozj|ozt|ozp|jpe?g|tga|png)$/i, '.ktx2');
  if (ktx2Url === url) return null;
  try {
    const response = await trackLoad(fetch(resolveDataUrl(ktx2Url)));
    if (!response.ok) return null;
    const blobUrl = URL.createObjectURL(await response.blob());
    try {
      const texture = await ktx2Loader.loadAsync(blobUrl);
      texture.wrapS = texture.wrapT = THREE.RepeatWrapping;
      texture.flipY = false;
      texture.needsUpdate = true;
      return texture;
    } finally {
      URL.revokeObjectURL(blobUrl);
    }
  } catch {
    return null;
  }
}

function loadTextureFrom(dir: string, name: string): Promise<THREE.Texture | null> {
  const url = `/data/${dir}/${name}`;
  const quality = getTextureQuality();
  const cacheKey = `${quality}:${url}`;
  if (!textureCache.has(cacheKey)) {
    const { isTga } = textureKind(name);
    const season = currentSeason(); // the season of the call: it may change while the manifest loads
    const load = (async (): Promise<THREE.Texture | null> => {
      if (quality === 'compressed' && !sharesItsKtx2(await loadAssetManifest(), dir, name, season)) {
        const ktx2 = await tryLoadKtx2(url);
        if (ktx2) return ktx2;
      }
      try {
        const texture = await decodeTexture(url, isTga);
        texture.wrapS = texture.wrapT = THREE.RepeatWrapping;
        texture.generateMipmaps = true;
        texture.minFilter = THREE.LinearMipmapLinearFilter;
        texture.magFilter = THREE.LinearFilter;
        return texture;
      } catch (err) {
        if (quality !== 'compressed') {
          const ktx2 = await tryLoadKtx2(url);
          if (ktx2) return ktx2;
        }
        throw err;
      }
    })().catch(() => null);
    textureCache.set(cacheKey, load);
  }
  return textureCache.get(cacheKey)!;
}

let manifestPromise: Promise<Set<string> | null> | null = null;

function loadAssetManifest(): Promise<Set<string> | null> {
  if (!manifestPromise) {
    manifestPromise = (async () => {
      try {
        if (typeof fetch !== 'function') return null;
        // One list for every season: it names the Season 9 pack's files s9/<folder>/<file>.
        const response = await fetch(`${dataBasePrefix}/data/manifest.json`);
        if (!response.ok) return null;
        const doc = await response.json() as { files?: unknown };
        if (!Array.isArray(doc.files)) return null;
        return new Set(doc.files.filter((x): x is string => typeof x === 'string').map((s) => s.toLowerCase()));
      } catch {
        return null;
      }
    })();
  }
  return manifestPromise;
}

const MANIFEST_FALLBACK_EXT: Record<string, string> = { '.jpg': '.ozj', '.jpeg': '.ozj', '.tga': '.ozt', '.png': '.ozp' };

export function manifestHas(manifest: Set<string>, dir: string, name: string): boolean {
  const rel = `${dir}/${name}`.replace(/\\/g, '/').toLowerCase();
  if (manifest.has(rel)) return true;
  const dot = rel.lastIndexOf('.');
  if (dot >= 0) {
    const ext = rel.slice(dot);
    const stem = rel.slice(0, dot);
    const alt = MANIFEST_FALLBACK_EXT[ext];
    if (alt && manifest.has(stem + alt)) return true;
    if ((alt || ext === '.ozj' || ext === '.ozt' || ext === '.ozp') && manifest.has(`${stem}.ktx2`)) return true;
  }
  return false;
}

/** The folders of the maps only Season 9 has: the web server gives them to every season (bridge/SeasonData.cs). */
const SEASON_NINE_MAP_FOLDER = /^(world|object)(83|92|94|95|96|99|101|103)$/i;

/**
 * The places in the manifest where the web server looks for a folder's texture (bridge/SeasonData.cs): the Season 9 pack
 * has most item textures in a Texture/ folder below Item/.
 */
function manifestFolders(dir: string, season: string): string[] {
  // An item which only Season 9 has names the pack's folder itself: s9/Item.
  const inPack = /^s9\//i.test(dir);
  const places = [dir];
  if (!inPack && (season === 's9' || SEASON_NINE_MAP_FOLDER.test(dir))) places.push(`s9/${dir}`);
  const packFolder = places[places.length - 1];
  if (/^s9\/item(\/|$)/i.test(packFolder)) places.push(`${packFolder}/texture`);
  // The pack leaves out files which are the same as the base game's; the server then answers with those.
  if (inPack) places.push(dir.slice('s9/'.length));
  return places;
}

/**
 * The folders to ask for a texture, in their order: those the manifest lists it in, or all of them when it lists none.
 * The manifest names the Season 9 pack's files s9/<folder>/<file>.
 */
export function textureFolders(manifest: Set<string> | null, folders: string[], name: string, season: string): string[] {
  if (!manifest) return folders;
  const listed = folders.filter((dir) => manifestFolders(dir, season).some((place) => manifestHas(manifest, place, name)));
  return listed.length > 0 ? listed : folders;
}

/**
 * Whether another picture has the same name with the other ending: Lorencia's bushes are tree_01.tga, its tree stumps
 * tree_01.jpg. The package has one <name>.ktx2, which is only one of the two, so neither may use it. Season 9 can have
 * one of them in its own pack and the other in the base data.
 */
export function sharesItsKtx2(manifest: Set<string> | null, dir: string, name: string, season: string): boolean {
  if (!manifest) return false;
  const stems = manifestFolders(dir, season)
    .map((place) => `${place}/${name}`.replace(/\\/g, '/').toLowerCase().replace(/\.[^./]*$/, ''));
  const has = (endings: string[]): boolean => stems.some((stem) => endings.some((ending) => manifest.has(stem + ending)));
  return has(['.ozj', '.jpg', '.jpeg']) && has(['.ozt', '.tga']);
}

// A texture comes from the first of the folders that has it (LoadTextureFromFolders).
export async function loadTexture(
  dirs: string | string[],
  name: string,
  diagContext?: { map?: number | null; objectId?: number | null },
): Promise<THREE.Texture | null> {
  const folders = Array.isArray(dirs) ? dirs : [dirs];
  const manifest = await loadAssetManifest();
  for (const dir of textureFolders(manifest, folders, name, currentSeason())) {
    const texture = await loadTextureFrom(dir, name);
    if (texture) return texture;
  }
  const fileLabel = `${folders[0] ?? ''}/${name}`;
  if (recordMissingAsset({ map: diagContext?.map, objectId: diagContext?.objectId, file: fileLabel, kind: 'texture' })) {
    console.warn('Texture missing:', name, 'in', folders.join(', '));
  }
  return null;
}

// Meshes whose texture name starts with "hid" are never drawn (Data::Items::IsHiddenTexture).
const HIDDEN_TEXTURE_PREFIX = 'hid';

/** Whether a mesh with this texture is never drawn (a "hid…" name or the H texture script). */
export function isHiddenTexture(textureName: string): boolean {
  return textureKind(textureName).hidden || textureName.startsWith(HIDDEN_TEXTURE_PREFIX);
}

export interface MaterialOptions {
  /** Draw additively, like a texture whose name asks for it. */
  glow?: boolean;
  /** Optional diagnostics context for missing-texture logging. */
  objectId?: number | null;
}

export async function createMaterial(dir: string | string[], textureName: string, { glow = false, objectId }: MaterialOptions = {}): Promise<THREE.MeshBasicMaterial> {
  const { isTga, additive: additiveByName, hidden } = textureKind(textureName);
  const additive = glow || additiveByName;
  if (hidden || textureName.startsWith(HIDDEN_TEXTURE_PREFIX)) return new THREE.MeshBasicMaterial({ visible: false });
  const map = await loadTexture(dir, textureName, { objectId });
  const material = new THREE.MeshBasicMaterial({ map, color: 0xffffff, side: THREE.DoubleSide });
  if (!map) material.color.set(0x808080);
  if (additive) {
    Object.assign(material, { blending: THREE.AdditiveBlending, transparent: true, depthWrite: false });
  } else if (isTga && textureName.toLowerCase().includes('shadow')) {
    Object.assign(material, { transparent: true, depthWrite: false });
  } else if (isTga) {
    material.alphaTest = ALPHA_TEST;
  }
  return material;
}

// ---------- bones ----------

const tmpQuatA = new THREE.Quaternion();
const tmpQuatB = new THREE.Quaternion();
const tmpEuler = new THREE.Euler(0, 0, 0, 'ZYX');
const tmpPos = new THREE.Vector3();
const tmpPosB = new THREE.Vector3();
const unitScale = new THREE.Vector3(1, 1, 1);

function boneKey(frames: BMDBoneFrames, key: number, outPosition: THREE.Vector3, outQuaternion: THREE.Quaternion): void {
  const i = key * 3;
  outPosition.set(frames.positions[i], frames.positions[i + 1], frames.positions[i + 2]);
  tmpEuler.set(frames.rotations[i], frames.rotations[i + 1], frames.rotations[i + 2], 'ZYX');
  outQuaternion.setFromEuler(tmpEuler);
}

/**
 * The keys an action loops over. The desktop loops a locked action (the walks and runs) over one key less
 * (ZzzBMD.cpp, PlayAnimation: NumAnimationKeys - 1), its last key being where the cycle comes back to.
 */
export function loopKeyCount(model: BMDModel, actionIndex: number): number {
  const action = model.actions[actionIndex] ?? model.actions[0];
  const numKeys = Math.max(1, action?.numKeys || 1);
  return action?.lockPositions && numKeys > 1 ? numKeys - 1 : numKeys;
}

// World matrices of every bone for an action at a (fractional, looping) key.
export function computeBoneMatrices(model: BMDModel, actionIndex: number, time: number, out?: THREE.Matrix4[]): THREE.Matrix4[] {
  const action = model.actions[actionIndex] ? actionIndex : 0;
  const numKeys = Math.max(1, model.actions[action]?.numKeys || 1);
  const loopKeys = loopKeyCount(model, action);
  const locked = model.actions[action]?.lockPositions === true;
  const k0 = Math.floor(time) % loopKeys;
  // A locked action blends its key loopKeys - 1 into its last key (key 0's copy); others wrap round to key 0.
  const k1 = (k0 + 1) % numKeys;
  const t = time - Math.floor(time);
  const matrices = out || model.bones.map(() => new THREE.Matrix4());
  model.bones.forEach((bone, index) => {
    const local = matrices[index];
    if (bone.dummy || !bone.frames[action] || bone.frames[action].positions.length === 0) {
      local.identity();
    } else {
      const frames = bone.frames[action];
      boneKey(frames, k0, tmpPos, tmpQuatA);
      boneKey(frames, k1, tmpPosB, tmpQuatB);
      tmpPos.lerp(tmpPosB, t);
      tmpQuatA.slerp(tmpQuatB, t);
      // A locked root stays on key 0's x and y; only its height moves (ZzzBMD.cpp, Animation: lockedRoot).
      // Following the keys made the body slide away from where the character stands and snap back each loop.
      if (index === 0 && locked) tmpPos.set(frames.positions[0], frames.positions[1], tmpPos.z);
      local.compose(tmpPos, tmpQuatA, unitScale);
    }
    if (bone.parent >= 0 && bone.parent < index) local.premultiply(matrices[bone.parent]);
  });
  return matrices;
}

// ---------- geometry ----------

const TRIANGLE_FAN = [[0, 1, 2], [0, 2, 3]];

/** A mesh expanded to one entry per drawn corner, with each corner's bone and bind pose. */
export interface MeshSkin {
  nodes: Int16Array;
  local: Float32Array;
  normalNodes: Int16Array;
  localNormals: Float32Array;
  uvs: Float32Array;
}

/** One mesh of a model as three.js geometry (see buildGeometries). */
export interface GeometryPart {
  geometry: THREE.BufferGeometry;
  skin: MeshSkin;
  textureName: string;
  meshIndex: number;
}

/** The light multiplier of an item level at a time in seconds. */
export type LightFactor = (seconds: number) => THREE.Color;

/** A drawn part of an AnimatedModel. */
export interface ModelPart extends GeometryPart {
  mesh: THREE.Mesh<THREE.BufferGeometry, THREE.MeshBasicMaterial>;
  lightFactor?: LightFactor | null;
  /** The light its look draws it in (the item's render style), times the model's light. */
  tint?: THREE.Color;
}

/** Extra meshes drawn over a model's parts (game/itemGlow.js), updated every frame. */
export interface ModelGlow {
  meshes: THREE.Mesh[];
  update(seconds: number): void;
}

// Expands a mesh's triangles and quads into flat vertex arrays. Keeps each vertex's
// bone and bind position (and normal), so an animated model can be re-posed every frame.
function expandMesh(mesh: BMDMesh): MeshSkin {
  const nodes: number[] = [];
  const local: number[] = [];
  const normalNodes: number[] = [];
  const localNormals: number[] = [];
  const uvs: number[] = [];
  for (const tri of mesh.triangles) {
    const fans = tri.corners === 4 ? TRIANGLE_FAN : TRIANGLE_FAN.slice(0, 1);
    for (const fan of fans) {
      for (const corner of fan) {
        const vertex = mesh.vertices[tri.vertex[corner]];
        if (!vertex) continue;
        const uv = mesh.texCoords[tri.texCoord[corner]] || [0, 0];
        const normal = mesh.normals[tri.normal[corner]] || { node: vertex.node, normal: [0, 0, 1] };
        nodes.push(vertex.node);
        local.push(vertex.position[0], vertex.position[1], vertex.position[2]);
        normalNodes.push(normal.node);
        localNormals.push(normal.normal[0], normal.normal[1], normal.normal[2]);
        uvs.push(uv[0], uv[1]);
      }
    }
  }
  return {
    nodes: Int16Array.from(nodes), local: Float32Array.from(local),
    normalNodes: Int16Array.from(normalNodes), localNormals: Float32Array.from(localNormals),
    uvs: Float32Array.from(uvs),
  };
}

const tmpVec = new THREE.Vector3();
const tmpNormalMatrix = new THREE.Matrix3();

export function poseVertices(skin: MeshSkin, boneMatrices: THREE.Matrix4[], positions: THREE.TypedArray): void {
  for (let i = 0; i < skin.nodes.length; i++) {
    tmpVec.set(skin.local[i * 3], skin.local[i * 3 + 1], skin.local[i * 3 + 2]);
    const bone = boneMatrices[skin.nodes[i]];
    if (bone) tmpVec.applyMatrix4(bone);
    positions[i * 3] = tmpVec.x;
    positions[i * 3 + 1] = tmpVec.y;
    positions[i * 3 + 2] = tmpVec.z;
  }
}

// Normals turn with their bone (rotation only), for the chrome glow passes.
export function poseNormals(skin: MeshSkin, boneMatrices: THREE.Matrix4[], normals: THREE.TypedArray): void {
  for (let i = 0; i < skin.normalNodes.length; i++) {
    tmpVec.set(skin.localNormals[i * 3], skin.localNormals[i * 3 + 1], skin.localNormals[i * 3 + 2]);
    const bone = boneMatrices[skin.normalNodes[i]];
    if (bone) tmpVec.applyMatrix3(tmpNormalMatrix.setFromMatrix4(bone));
    normals[i * 3] = tmpVec.x;
    normals[i * 3 + 1] = tmpVec.y;
    normals[i * 3 + 2] = tmpVec.z;
  }
}

// One geometry per mesh of the model, posed with the given bone matrices.
export function buildGeometries(model: BMDModel, boneMatrices: THREE.Matrix4[]): GeometryPart[] {
  return model.meshes.map((mesh, meshIndex) => {
    const skin = expandMesh(mesh);
    const positions = new Float32Array(skin.local.length);
    const normals = new Float32Array(skin.localNormals.length);
    poseVertices(skin, boneMatrices, positions);
    poseNormals(skin, boneMatrices, normals);
    const geometry = new THREE.BufferGeometry();
    geometry.setAttribute('position', new THREE.BufferAttribute(positions, 3));
    geometry.setAttribute('normal', new THREE.BufferAttribute(normals, 3));
    geometry.setAttribute('uv', new THREE.BufferAttribute(skin.uvs, 2));
    geometry.computeBoundingSphere();
    return { geometry, skin, textureName: mesh.textureName, meshIndex };
  });
}

// ---------- shared, GPU-skinned geometry ----------

/**
 * Each mesh of a model as one geometry with its corners in their bone's space and the bone as the skin index: drawn
 * skinned on the GPU, so every character of the model shares it (one upload per model file, kept while the page lives:
 * never disposed when a character leaves).
 */
const sharedGeometryCache = new WeakMap<BMDModel, GeometryPart[]>();

export function sharedGeometries(model: BMDModel): GeometryPart[] {
  let parts = sharedGeometryCache.get(model);
  if (!parts) {
    parts = model.meshes.map((mesh, meshIndex) => {
      const skin = expandMesh(mesh);
      const count = skin.nodes.length;
      const skinIndex = new Uint16Array(count * 4);
      const skinWeight = new Float32Array(count * 4);
      for (let i = 0; i < count; i++) {
        skinIndex[i * 4] = Math.max(0, skin.nodes[i]);
        skinWeight[i * 4] = 1;
      }
      const geometry = new THREE.BufferGeometry();
      geometry.setAttribute('position', new THREE.BufferAttribute(skin.local, 3));
      geometry.setAttribute('normal', new THREE.BufferAttribute(skin.localNormals, 3));
      geometry.setAttribute('uv', new THREE.BufferAttribute(skin.uvs, 2));
      geometry.setAttribute('skinIndex', new THREE.Uint16BufferAttribute(skinIndex, 4));
      geometry.setAttribute('skinWeight', new THREE.BufferAttribute(skinWeight, 4));
      geometry.boundingSphere = new THREE.Sphere(new THREE.Vector3(), 1e6); // never culled, never raycast
      return { geometry, skin, textureName: mesh.textureName, meshIndex };
    });
    sharedGeometryCache.set(model, parts);
  }
  return parts;
}

/**
 * The bones of one character for the skinning shader: its model's matrices (computeBoneMatrices, model space) as
 * they are, without three.js bone objects. Released skeletons are kept by size and given to the next character, so
 * a character that comes into view again makes no new bone texture.
 */
class MatrixSkeleton extends THREE.Skeleton {
  source: THREE.Matrix4[] = [];
  version = 0;
  private copied = -1;

  constructor(count: number) {
    super(Array.from({ length: count }, () => new THREE.Bone()));
  }

  override update(): void {
    if (this.copied === this.version) return;
    this.copied = this.version;
    for (let i = 0; i < this.source.length; i++) this.source[i].toArray(this.boneMatrices, i * 16);
    if (this.boneTexture) this.boneTexture.needsUpdate = true;
  }
}

const skeletonPool = new Map<number, MatrixSkeleton[]>();
const IDENTITY_BIND = new THREE.Matrix4();

function takeSkeleton(count: number, source: THREE.Matrix4[]): MatrixSkeleton {
  const skeleton = skeletonPool.get(count)?.pop() ?? new MatrixSkeleton(count);
  skeleton.source = source;
  skeleton.version++;
  return skeleton;
}

function skinnedMesh(geometry: THREE.BufferGeometry, material: THREE.Material, skeleton: MatrixSkeleton): THREE.SkinnedMesh {
  const mesh = new THREE.SkinnedMesh(geometry, material);
  mesh.bindMode = THREE.DetachedBindMode;
  mesh.bind(skeleton, IDENTITY_BIND);
  mesh.frustumCulled = false;
  return mesh;
}

export interface AnimatedModelOptions {
  /** Draw with the model's shared geometries, skinned on the GPU (the parts must come from sharedGeometries). */
  skinned?: boolean;
}

// An animated model whose meshes follow a skeleton (its own, or a shared one such as Player.bmd).
// Glow passes are extra meshes on the same geometry (see game/itemGlow.js).
export class AnimatedModel {
  skeleton: BMDModel;
  group: THREE.Group;
  matrices: THREE.Matrix4[];
  parts: ModelPart[];
  glows: ModelGlow[];
  lightFactor: LightFactor | null;
  /** Drawn in the light it is given, without its parts' level light (a debuff colours the body). */
  plainLight = false;
  /** The GPU skeleton of a skinned model (null: its vertices are posed on the CPU). */
  private gpuSkeleton: MatrixSkeleton | null;

  constructor(skeleton: BMDModel, parts: GeometryPart[], materials: THREE.MeshBasicMaterial[], { skinned = false }: AnimatedModelOptions = {}) {
    this.skeleton = skeleton;
    this.group = new THREE.Group();
    this.matrices = computeBoneMatrices(skeleton, 0, 0);
    this.parts = [];
    this.glows = [];
    this.lightFactor = null; // a function of time giving the light multiplier of the item level
    this.gpuSkeleton = skinned ? takeSkeleton(Math.max(1, skeleton.bones.length), this.matrices) : null;
    parts.forEach((part, index) => {
      const mesh = this.overlay(part.geometry, materials[index]) as THREE.Mesh<THREE.BufferGeometry, THREE.MeshBasicMaterial>;
      this.group.add(mesh);
      this.parts.push({ ...part, mesh });
    });
  }

  /** Whether its meshes are skinned on the GPU with shared geometry. */
  get skinned(): boolean { return this.gpuSkeleton !== null; }

  /** A mesh drawn over a part's geometry that follows the model's bones (a glow pass, a look's second drawing). */
  overlay(geometry: THREE.BufferGeometry, material: THREE.Material): THREE.Mesh {
    const mesh = this.gpuSkeleton ? skinnedMesh(geometry, material, this.gpuSkeleton) : new THREE.Mesh(geometry, material);
    mesh.frustumCulled = false;
    return mesh;
  }

  pose(actionIndex: number, time: number): void {
    computeBoneMatrices(this.skeleton, actionIndex, time, this.matrices);
    if (this.gpuSkeleton) {
      this.gpuSkeleton.version++;
      return;
    }
    const withNormals = this.glows.length > 0;
    for (const part of this.parts) {
      const attribute = part.geometry.getAttribute('position');
      poseVertices(part.skin, this.matrices, attribute.array);
      attribute.needsUpdate = true;
      if (withNormals) {
        const normals = part.geometry.getAttribute('normal');
        poseNormals(part.skin, this.matrices, normals.array);
        normals.needsUpdate = true;
      }
    }
  }

  addGlow(glow: ModelGlow): void {
    this.glows.push(glow);
    for (const mesh of glow.meshes) this.group.add(mesh);
  }

  setLight(color: THREE.Color, seconds = 0): void {
    for (const part of this.parts) {
      if (part.mesh.material.blending === THREE.AdditiveBlending) continue;
      part.mesh.material.color.copy(color);
      if (part.tint) part.mesh.material.color.multiply(part.tint);
      const factor = this.plainLight ? null : part.lightFactor?.(seconds);
      if (factor) part.mesh.material.color.multiply(factor);
    }
    for (const glow of this.glows) glow.update(seconds);
  }

  /**
   * The model left the scene for good: its GPU skeleton goes back to the pool. The shared geometry and the cached
   * textures stay (the next character of the model draws with them).
   */
  release(): void {
    const skeleton = this.gpuSkeleton;
    if (!skeleton) return;
    this.gpuSkeleton = null;
    skeleton.source = [];
    const pool = skeletonPool.get(skeleton.bones.length) ?? [];
    pool.push(skeleton);
    skeletonPool.set(skeleton.bones.length, pool);
  }
}
