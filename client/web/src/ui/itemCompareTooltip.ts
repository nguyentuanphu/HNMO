import { itemDefinition, itemName } from '../game/items.js';
import { itemCombatValues, type TooltipCharacter, type TooltipLine } from '../game/itemTooltip.js';
import { Storage, type Inventory, type Item } from '../game/inventory.js';
import {
  compareGearStats,
  type GearCompareSlot,
  type GearStatsSnapshot,
  type UxLocale,
} from './uxTransmogDropAndClassic15.js';

const EQUIPMENT_SLOT_END = 12; // Slots 0..11 are worn equipment in Storage.INVENTORY.

const SLOT_MAP: Readonly<Record<string, { compareSlot: GearCompareSlot; invSlots: readonly number[] }>> = {
  mainHand: { compareSlot: 'weaponMain', invSlots: [0] },
  rightHand: { compareSlot: 'weaponMain', invSlots: [0] },
  offHand: { compareSlot: 'weaponOff', invSlots: [1] },
  leftHand: { compareSlot: 'weaponOff', invSlots: [1] },
  helm: { compareSlot: 'helm', invSlots: [2] },
  armor: { compareSlot: 'armor', invSlots: [3] },
  pants: { compareSlot: 'pants', invSlots: [4] },
  gloves: { compareSlot: 'gloves', invSlots: [5] },
  boots: { compareSlot: 'boots', invSlots: [6] },
  wings: { compareSlot: 'wings', invSlots: [7] },
  wing: { compareSlot: 'wings', invSlots: [7] },
  cape: { compareSlot: 'cape', invSlots: [7] },
  pendant: { compareSlot: 'pendant', invSlots: [9] },
  ring: { compareSlot: 'ringLeft', invSlots: [10, 11] },
  ringLeft: { compareSlot: 'ringLeft', invSlots: [10] },
  ringRight: { compareSlot: 'ringRight', invSlots: [11] },
};

function line(text: string, color: TooltipLine['color'], bold = false): TooltipLine {
  return { text, color, bold, spacer: false, background: null };
}

function spacer(): TooltipLine {
  return { text: '', color: 'gray', bold: false, spacer: true, background: null };
}

function itemLabel(item: Item): string {
  const name = itemName(item.group, item.number);
  return item.level > 0 ? `${name} +${item.level}` : name;
}

/**
 * Checks whether `character` can equip `item` based on class and stat requirements known on the client.
 * Returns null when equipable (or when no character snapshot is available), or a localized reason string.
 */
export function equipBlockReason(
  item: Item,
  character: TooltipCharacter | null,
  locale: UxLocale,
): string | null {
  if (!character) return null;
  const heroLevel = character.level ?? 1;
  const values = itemCombatValues(item, heroLevel);
  const classIndex = character.classIndex;
  if (classIndex !== undefined) {
    const needed = values.classes[classIndex] ?? 0;
    const step = character.classLevel ?? 1;
    if (needed === 0 || needed > step) {
      return locale === 'vi' ? 'Không thể mặc: sai hệ phái' : 'Cannot equip: class cannot wear';
    }
  }

  const missing: string[] = [];
  const req = values.require;
  if (req.level > 0 && character.level !== undefined && character.level < req.level) {
    missing.push(locale === 'vi' ? `Cấp ${req.level}` : `Lv ${req.level}`);
  }
  if (req.strength > 0 && character.strength !== undefined && character.strength < req.strength) {
    missing.push(locale === 'vi' ? `SM ${req.strength}` : `Str ${req.strength}`);
  }
  if (req.dexterity > 0 && character.agility !== undefined && character.agility < req.dexterity) {
    missing.push(locale === 'vi' ? `NN ${req.dexterity}` : `Agi ${req.dexterity}`);
  }
  if (req.vitality > 0 && character.vitality !== undefined && character.vitality < req.vitality) {
    missing.push(locale === 'vi' ? `Thể ${req.vitality}` : `Vit ${req.vitality}`);
  }
  if (req.energy > 0 && character.energy !== undefined && character.energy < req.energy) {
    missing.push(locale === 'vi' ? `NL ${req.energy}` : `Ene ${req.energy}`);
  }
  if (req.leadership > 0 && character.leadership !== undefined && character.leadership < req.leadership) {
    missing.push(locale === 'vi' ? `ML ${req.leadership}` : `Cmd ${req.leadership}`);
  }

  if (missing.length === 0) return null;
  return locale === 'vi'
    ? `Không thể mặc: thiếu ${missing.join(', ')}`
    : `Cannot equip: requires ${missing.join(', ')}`;
}

/**
 * Extracts only deterministic combat stats that the web client knows for sure from `itemCombatValues`
 * (damageMin, damageMax, defense), omitting HP/MP or server-configured option bonuses.
 */
function toKnownStatsSnapshot(
  item: Item,
  slot: GearCompareSlot,
  heroLevel: number,
  twoHanded: boolean,
): GearStatsSnapshot {
  const values = itemCombatValues(item, heroLevel);
  return {
    slot,
    name: itemLabel(item),
    isTwoHanded: twoHanded,
    minDamage: values.damageMin > 0 ? values.damageMin : undefined,
    maxDamage: values.damageMax > 0 ? values.damageMax : undefined,
    defense: values.defense > 0 ? values.defense : undefined,
  };
}

export function dropHintTooltipLine(locale: UxLocale): TooltipLine {
  return line(locale === 'vi' ? 'Alt+Nhấp: Xem nguồn rơi' : 'Alt+Click: Where does it drop', 'gray');
}

/**
 * Builds comparison tooltip lines for a hovered wearable item against currently worn gear.
 * Returns [] for already-worn items or non-wearable items (potions, jewels, scrolls, etc.).
 */
export function buildItemComparisonTooltipLines(
  hovered: Item,
  storageKind: number,
  hoverSlot: number,
  inventory: Inventory,
  character: TooltipCharacter | null,
  locale: UxLocale,
): TooltipLine[] {
  if (storageKind === Storage.INVENTORY && hoverSlot >= 0 && hoverSlot < EQUIPMENT_SLOT_END) {
    return [];
  }

  const def = itemDefinition(hovered.group, hovered.number);
  const mapping = def?.slot ? SLOT_MAP[def.slot] : undefined;
  if (!def || !mapping) return [];

  const reason = equipBlockReason(hovered, character, locale);
  if (reason) {
    return [spacer(), line(reason, 'red')];
  }

  const heroLevel = character?.level ?? 1;
  const twoHanded = Boolean(def.twoHanded);
  const hoveredSnap = toKnownStatsSnapshot(hovered, mapping.compareSlot, heroLevel, twoHanded);

  const primaryItem = inventory.items.get(mapping.invSlots[0]) ?? null;
  const secondarySlot = twoHanded && mapping.invSlots[0] === 0 ? 1 : mapping.invSlots[1];
  const secondaryItem = secondarySlot !== undefined ? (inventory.items.get(secondarySlot) ?? null) : null;

  const primarySnap = primaryItem
    ? toKnownStatsSnapshot(primaryItem, mapping.compareSlot, heroLevel, false)
    : null;
  const secondarySnap = secondaryItem
    ? toKnownStatsSnapshot(secondaryItem, twoHanded ? 'weaponOff' : mapping.compareSlot, heroLevel, false)
    : null;

  const result = compareGearStats(hoveredSnap, primarySnap, secondarySnap, locale);
  if (result.lines.length === 0) return [];

  const out: TooltipLine[] = [
    spacer(),
    line(result.comparedLabel, primarySnap || secondarySnap ? 'yellow' : 'gray', true),
  ];
  for (const delta of result.lines) {
    const color: TooltipLine['color'] =
      delta.polarity === 'upgrade' ? 'green' : delta.polarity === 'downgrade' ? 'red' : 'gray';
    out.push(line(`${delta.label}: ${delta.formatted}`, color));
  }
  return out;
}
