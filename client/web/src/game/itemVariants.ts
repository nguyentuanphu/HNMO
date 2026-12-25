// Items whose picture depends on their level or on where they are drawn, ported from the desktop:
// FindInventoryModel, GetInventoryAnchor and the display tables of Render/Items/ItemDisplay.cpp (a window), DrawnModel in
// Engine/Object/ItemDropModel.cpp (the ground), GetLevel in Render/Items/ItemGlow.cpp (the level the model glows like),
// ApplyEventModelEffect in Engine/Object/ZzzObject.cpp (their looks) and the files of OpenItemEffectModels in
// Engine/Object/ZzzOpenData.cpp. An item which isn't in these lists is drawn with its own model at every level.

import type { ItemPlace } from './itemLooks.js';
import type { GroundDisplay, InventoryDisplay, ItemGlowData, ItemModelSource } from './items.js';

type Vec3 = [number, number, number];
type Look = ItemModelSource['look'];

/** A model which only level variants use (the desktop's MODEL_EVENT + n). */
interface VariantModel {
  file: string;
  /** The folder of its textures, when it isn't "Item". */
  textures?: string;
  /** In a window; the values left out are the defaults of every item. */
  offset?: [number, number];
  rotation?: Vec3;
  scale?: number;
  /** On the ground; the desktop's defaults are 0, 0, -45 and 0.8. */
  groundRotation?: Vec3;
  groundScale?: number;
  /** The level it glows like (GetLevel); without it the item's own. */
  glowLevel?: (level: number) => number;
  /** A mesh the reflections leave out (NoneBlendMesh). */
  noReflection?: number;
  look?: (level: number) => Look | undefined;
  /** At this level only its look is drawn: no glow of the level or of the excellent options comes over it. */
  drawnByLook?: (level: number) => boolean;
}

const GROUND_SCALE = 0.8;
const PLAIN = () => 0;
const BRIGHT = () => 8;

/** A box in a tint of its own under two moving reflections (Box of Luck +14 and +15). */
const reflectingBox = (texture: Vec3, reflection: Vec3): Look => ({
  layers: [
    { kind: 'texture', light: texture },
    { kind: 'reflection', motion: 'slowDrift', light: reflection },
    { kind: 'reflection', motion: 'stillShine', light: reflection },
  ],
});

const MODELS = {
  event0: { file: 'Event02.bmd', rotation: [180, 0, 0], glowLevel: BRIGHT },
  event1: { file: 'Event03.bmd', rotation: [90, 0, 0], glowLevel: BRIGHT },
  event4: { file: 'MagicBox02.bmd', groundRotation: [90, 0, -45], glowLevel: PLAIN },
  event5: {
    file: 'MagicBox03.bmd', rotation: [270, 180, 0], groundRotation: [90, 0, -45], glowLevel: PLAIN,
    look: (level) => (level === 14 ? reflectingBox([0.2, 0.3, 0.5], [0.1, 0.3, 1])
      : level === 15 ? reflectingBox([0.5, 0.3, 0.2], [1, 0.3, 0.1]) : undefined),
    drawnByLook: (level) => level === 14 || level === 15,
  },
  event6: {
    file: 'MagicBox05.bmd', rotation: [270, 90, 0], scale: 0.0039, glowLevel: (level) => (level === 13 ? 13 : 9),
    look: (level) => (level === 13
      ? { layers: [{ kind: 'flatColor', light: [0.4, 0.6, 1] }, { kind: 'reflection', motion: 'slowDrift' }] } : undefined),
    drawnByLook: (level) => level === 13,
  },
  event7: { file: 'Beer02.bmd', rotation: [270, 0, 0], groundRotation: [0, 0, 45], glowLevel: PLAIN },
  event8: { file: 'MagicBox06.bmd', scale: 0.0015, groundRotation: [270, 0, 45], glowLevel: PLAIN },
  event9: { file: 'MagicBox07.bmd', scale: 0.0019, groundRotation: [270, 0, 45], glowLevel: BRIGHT, noReflection: 1 },
  event10: { file: 'MagicBox08.bmd', scale: 0.001, groundRotation: [0, 0, -45], groundScale: 0.2, glowLevel: (level) => (level - 8) * 2 + 1 },
  event11: {
    file: 'EventBloodCastle03.bmd', rotation: [-90, -20, -20], scale: 0.0015, groundRotation: [115, 75, 8], groundScale: 0.4,
    glowLevel: (level) => level - 1,
    look: () => ({
      layers: [
        { kind: 'texture', light: [0.9, 0.9, 0.9] },
        { kind: 'reflection', motion: 'slowDrift', texture: 'Effect/bab2.jpg', opacity: 0.5 },
      ],
    }),
    drawnByLook: () => true,
  },
  event12: { file: 'QuestItem3rd00.bmd', rotation: [250, 140, 0], scale: 0.0012, groundRotation: [160, -183, 198], groundScale: 0.38, glowLevel: PLAIN },
  event13: {
    file: 'QuestItem3rd01.bmd', groundRotation: [160, -183, 198], groundScale: 0.54, glowLevel: PLAIN,
    // Its first mesh scrolls (StreamMesh): once through the texture in four seconds.
    look: () => ({
      layers: [
        { kind: 'texture', meshes: [0], scrollV: { shape: 'ramp', from: 0, to: -1, seconds: 4 } },
        { kind: 'texture', meshes: { allBut: [0] } },
      ],
    }),
  },
  event14: {
    file: 'RingOfLordEvent00.bmd', rotation: [255, 160, 0], scale: 0.0028, glowLevel: (level) => level + 7,
    look: (level) => (level === 2
      ? { layers: [{ kind: 'texture', light: [0.3, 0.8, 1] }, { kind: 'reflection', motion: 'slowDrift', light: [1, 0.8, 0.3] }] } : undefined),
    drawnByLook: (level) => level === 2,
  },
  event15: { file: 'MagicRing00.bmd', rotation: [270, 0, 0], scale: 0.0023, glowLevel: BRIGHT },
  event16: { file: 'DarkLordSleeve.bmd', rotation: [-90, 0, 0], scale: 0.002, groundRotation: [0, 0, 45], groundScale: 0.5, glowLevel: PLAIN },
  event18: { file: 'LifestoneItem.bmd', textures: 'Monster', look: () => ({ glowMesh: 1 }) },
  event21: { file: 'p03box.bmd', offset: [0, 0.08], rotation: [0, -10, 0], scale: 0.002, groundRotation: [0, 0, 90], groundScale: 0.7 },
  event22: { file: 'obox02.bmd', offset: [0, 0.06], rotation: [0, -10, 0], scale: 0.002, groundRotation: [0, 0, 90], groundScale: 0.7 },
  event23: { file: 'blue01.bmd', offset: [0, 0.06], rotation: [0, -10, 0], scale: 0.002, groundRotation: [0, 0, 90], groundScale: 0.7 },
} satisfies Record<string, VariantModel>;

/** What a level of an item is drawn with: a model above, another item's model, or the item's own. */
interface LevelVariant {
  from: number;
  to: number;
  model?: keyof typeof MODELS;
  /** Another item whose model it shows, at +0, and its scale in a window. */
  item?: { key: string; scale: number };
  /** Where it sits in its box (LevelVariantAnchors); without it the item's own place. */
  anchor?: [number, number];
}

interface ItemVariants {
  levels: LevelVariant[];
  /** A window draws nothing at the levels which aren't listed (the ground draws the item's own model). */
  onlyThese?: boolean;
}

const VARIANTS: Record<string, ItemVariants> = {
  // Weapon of Archangel: the staff, the sword and the crossbow, small.
  '13:19': {
    onlyThese: true,
    levels: [
      { from: 0, to: 0, item: { key: '5:10', scale: 0.001 }, anchor: [0.5, 0.5] },
      { from: 1, to: 1, item: { key: '0:19', scale: 0.001 }, anchor: [0.7, 0.8] },
      { from: 2, to: 2, item: { key: '4:18', scale: 0.0015 }, anchor: [0.7, 0.7] },
    ],
  },
  // Life Stone.
  '13:11': { levels: [{ from: 1, to: 1, model: 'event18', anchor: [0.5, 0.5] }] },
  // Loch's Feather, Monarch's Crest.
  '13:14': { levels: [{ from: 1, to: 1, model: 'event16', anchor: [0.55, 0.85] }] },
  // Wizard's Ring, Ring of Warrior.
  '13:20': {
    onlyThese: true,
    levels: [
      { from: 0, to: 0, model: 'event15', anchor: [0.5, 0.65] },
      { from: 1, to: 3, model: 'event14', anchor: [0.5, 0.8] },
    ],
  },
  // Ale.
  '14:9': { levels: [{ from: 1, to: 1, model: 'event7', anchor: [0.5, 0.8] }] },
  // Box of Luck and the boxes which are levels of it.
  '14:11': {
    levels: [
      { from: 1, to: 1, model: 'event4' },
      { from: 2, to: 2, model: 'event5' },
      { from: 3, to: 3, model: 'event6', anchor: [0.5, 0.5] },
      { from: 5, to: 5, model: 'event8' },
      { from: 6, to: 6, model: 'event9' },
      { from: 8, to: 12, model: 'event10' },
      { from: 13, to: 13, model: 'event6', anchor: [0.5, 0.5] },
      { from: 14, to: 15, model: 'event5', anchor: [0.5, 0.8] },
    ],
  },
  // The event item with two other looks (GetDrawnModel).
  '14:12': { levels: [{ from: 0, to: 0, model: 'event0' }, { from: 2, to: 2, model: 'event1' }] },
  // Rena, Stone.
  '14:21': { levels: [{ from: 1, to: 2, model: 'event11', anchor: [0.4, 0.8] }] },
  // Scroll of Emperor / Ring of Honor and Broken Sword / Dark Stone.
  '14:23': { onlyThese: true, levels: [{ from: 0, to: 0 }, { from: 1, to: 1, model: 'event12' }] },
  '14:24': { onlyThese: true, levels: [{ from: 0, to: 0 }, { from: 1, to: 1, model: 'event13', anchor: [0.5, 0.8] }] },
  // The three chocolate boxes.
  '14:32': { onlyThese: true, levels: [{ from: 0, to: 0 }, { from: 1, to: 1, model: 'event21' }] },
  '14:33': { onlyThese: true, levels: [{ from: 0, to: 0 }, { from: 1, to: 1, model: 'event22' }] },
  '14:34': { onlyThese: true, levels: [{ from: 0, to: 0 }, { from: 1, to: 1, model: 'event23' }] },
};

/** The Rage Fighter's armour has models of its own for the windows (ArmorInventoryModels), on the character's skeleton. */
const WINDOW_ARMOR: Record<string, { file: string; look?: Look; glow?: ItemGlowData }> = {
  '8:59': { file: 'Armor_inventory60.bmd' },
  '8:60': { file: 'ArmorMale61_inventory.bmd' },
  '8:61': { file: 'ArmorMale62_inventory.bmd' },
  // Only its first mesh glows, and three times in the metal pass (RenderPhoenixSoulInventoryMesh).
  '8:73': {
    file: 'ArmorMale74_inven.bmd', look: { renderStyle: 'phoenixSoulArmorInventory' },
    glow: { meshes: [0], shineMeshes: [0], excellentMesh: 0, metalDraws: 3 },
  },
};

/** The level a model glows like (GetLevel): the item's, or what its glow data says for that level. */
export function glowLevelOf(glow: ItemGlowData | undefined, level: number): number {
  const levels = glow?.level;
  if (levels === undefined) return level;
  return Array.isArray(levels) ? levels[Math.min(Math.max(level, 0), levels.length - 1)] : levels;
}

function variantSource(name: keyof typeof MODELS, level: number, anchor: [number, number] | undefined, own: ItemModelSource | null): ItemModelSource {
  const model: VariantModel = MODELS[name];
  const alone = model.drawnByLook?.(level) ?? false;
  const inventory: InventoryDisplay = { anchor, offset: model.offset, rotation: model.rotation, scale: model.scale };
  const ground: GroundDisplay = { rotation: model.groundRotation, scale: model.groundScale ?? GROUND_SCALE };
  return {
    dir: 'Item',
    fileName: model.file,
    textureDir: [model.textures ?? 'Item'],
    look: model.look?.(level) ?? {},
    glow: {
      color: own?.glow.color, // only there when the admin panel sets one
      level: alone ? 0 : model.glowLevel?.(level) ?? level,
      ...(alone ? { excellent: false } : {}),
      ...(model.noReflection !== undefined ? { hiddenMesh: model.noReflection, shineHiddenMesh: model.noReflection } : {}),
    },
    inventory,
    ground,
  };
}

/**
 * The model an item is drawn with at its level in a window or on the ground, or null when the desktop draws nothing there.
 * `find` gives an item's own model by "group:number".
 */
export function drawnItemModel(key: string, level: number, place: ItemPlace, find: (key: string) => ItemModelSource | null): ItemModelSource | null {
  const own = find(key);
  if (place === 'worn') return own;
  const armor = place === 'inventory' ? WINDOW_ARMOR[key] : undefined;
  if (armor && own) {
    const { color, shineColor, shineWhite, ancientColor } = own.glow;
    return {
      ...own, dir: 'Player', fileName: armor.file, textureDir: ['Player'], onCharacterSkeleton: true,
      look: armor.look ?? {}, glow: { color, shineColor, shineWhite, ancientColor, ...armor.glow },
    };
  }
  const variants = VARIANTS[key];
  if (!variants) return own;
  const variant = variants.levels.find((entry) => level >= entry.from && level <= entry.to);
  if (!variant) return variants.onlyThese && place === 'inventory' ? null : own;
  const anchor = variant.anchor ?? own?.inventory?.anchor;
  if (variant.model) return variantSource(variant.model, level, anchor, own);
  if (!variant.item) return own;
  const shown = find(variant.item.key);
  if (!shown) return own;
  return {
    ...shown,
    glow: { ...shown.glow, level: glowLevelOf(shown.glow, 0) },
    inventory: { ...shown.inventory, anchor, scale: variant.item.scale },
    // Spears to staffs lie smaller than the other items (ItemObjectAttribute).
    ground: { ...shown.ground, scale: shown.ground?.scale ?? (variant.item.key.startsWith('0:') ? GROUND_SCALE : 0.7) },
  };
}
