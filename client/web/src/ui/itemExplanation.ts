// Web counterpart to CItemExplanationWindow (item_explanation.rml) and CSetItemExplanation
// (set_item_explanation.rml). Opened 1:1 from chat via `/<item name>` or `/<ancient set name>`
// (ZzzInterface.cpp:2672-2694, CSItemOption.cpp:1170-1187) through the game's own RML documents
// (openDocument), matching ItemExplanationWindow.cpp:155-216 and ZzzInventory.cpp:705-769.

import { currentLanguage, translate } from '../i18n.js';
import { allItemDefinitions, localizedItemName, type ItemDefinition } from '../game/items.js';
import { explanationClassLines, itemCombatValues, listLoadedAncientSets, type ItemCombatValues } from '../game/itemTooltip.js';
import type { Item } from '../game/inventory.js';
import { openDocument, type RmlDocument, type RmlModel } from './rml.js';

export interface ItemExplanationEntry {
  kind: 'item';
  group: number;
  number: number;
  definition: ItemDefinition;
  displayName: string;
}

export type SetOptionLine = string | { text: string; color: 'blue' | 'green' | 'yellow' };

export interface SetExplanationEntry {
  kind: 'set';
  index: number;
  name: string;
  optionCount: number;
  options?: readonly SetOptionLine[];
}

export type ExplanationMatch = ItemExplanationEntry | SetExplanationEntry;

export interface ItemInfoHeroStats {
  level: number;
  strength: number;
  dexterity: number;
  energy: number;
  vitality: number;
  leadership: number;
  classIndex: number;
  classLevel?: number;
}

export interface ItemHelpLine {
  text: string;
  color: string;
  bold: boolean;
  spacer: string;
}

export interface ItemHelpCell {
  text: string;
  can_equip: boolean;
}

export interface ItemHelpColumn {
  heading: string;
  cells: ItemHelpCell[];
}

export interface ItemExplanationModel {
  text_px: number;
  bold_text_px: number;
  line_height: number;
  bold_line_height: number;
  lines: ItemHelpLine[];
  columns: ItemHelpColumn[];
  tail_lines: ItemHelpLine[];
}

export interface SetItemExplanationModel {
  text_px: number;
  bold_text_px: number;
  line_height: number;
  bold_line_height: number;
  lines: ItemHelpLine[];
  tail_lines: ItemHelpLine[];
}

const BLANK_HALF_LINE: ItemHelpLine = { text: '', color: 'white', bold: false, spacer: 'half' };

const DEFAULT_HERO: ItemInfoHeroStats = {
  level: 0,
  strength: 0,
  dexterity: 0,
  energy: 0,
  vitality: 0,
  leadership: 0,
  classIndex: 0,
  classLevel: 1,
};

function label(key: string): string {
  return translate(key) ?? key;
}

function normalizeCommand(raw: string): string | null {
  const trimmed = raw.trim();
  if (!trimmed.startsWith('/') || trimmed.length < 2) return null;
  return trimmed.slice(1).trim().toLowerCase();
}

export function isSupportedExplanationGroup(group: number): boolean {
  // Mirrors ItemExplanationWindow.cpp:100-104 (weapons, staves, shields, armor sets, etc.).
  return group >= 0 && group <= 15 && group !== 12 && group !== 13 && group !== 14;
}

export function magicColumnKind(
  group: number,
  number: number,
  weaponKind?: string | null,
): 'curse' | 'pet_attack' | 'magic' {
  // Mirrors ZzzInventory.cpp:707-718 (GetItemInfoMagicColumn).
  if (weaponKind === 'book' || (group === 5 && number >= 21 && number <= 23)) {
    return 'curse';
  }
  if (weaponKind === 'scepter' || (group === 2 && ((number >= 8 && number <= 15) || number === 17 || number === 18))) {
    return 'pet_attack';
  }
  return 'magic';
}

export function canEquipItemInfoRow(stats: ItemCombatValues, hero: ItemInfoHeroStats): boolean {
  // Mirrors ZzzInventory.cpp:721-726 (CanEquipItemInfoRow).
  return stats.require.strength <= hero.strength
    && stats.require.dexterity <= hero.dexterity
    && stats.require.energy <= hero.energy
    && stats.require.vitality <= hero.vitality
    && stats.require.leadership <= hero.leadership
    && stats.require.level <= hero.level;
}

/** Pure builder matching CItemExplanationWindow::BuildLevelsTable (ItemExplanationWindow.cpp:155-216). */
export function buildExplanationColumns(
  group: number,
  number: number,
  perLevel: readonly ItemCombatValues[],
  hero: ItemInfoHeroStats,
  textFn: (key: string) => string = label,
): ItemHelpColumn[] {
  const etc = group === 15;
  const zero = perLevel[0];
  if (!zero) return [];
  const maxLevel = etc ? 0 : perLevel.length - 1;
  const magicCol = magicColumnKind(group, number, zero.weaponKind);
  const canEquip = perLevel.map((s) => canEquipItemInfoRow(s, hero));
  const table: ItemHelpColumn[] = [];

  const pushColumn = (heading: string, fmt: (s: ItemCombatValues, lv: number) => string) => {
    const cells: ItemHelpCell[] = [];
    for (let lv = 0; lv <= maxLevel; lv++) {
      cells.push({ text: fmt(perLevel[lv]!, lv), can_equip: canEquip[lv]! });
    }
    table.push({ heading, cells });
  };

  if (!etc) pushColumn(textFn('LV'), (_, lv) => `+${lv}`);
  if (zero.require.level > 0) pushColumn(textFn('Req LV'), (s) => `${s.require.level}`);
  if (zero.damageMin > 0 && !etc) {
    const withMax = zero.damageMax > 0;
    pushColumn(textFn('ATK Dmg'), (s) => (withMax ? `${s.damageMin}~${s.damageMax}` : `${s.damageMin}~`));
  }
  if (zero.magicPower > 0 && magicCol === 'magic') pushColumn(textFn('WIZ Dmg'), (s) => `${s.magicPower}%`);
  if (zero.magicPower > 0 && magicCol === 'curse') pushColumn(textFn('Curse'), (s) => `${s.magicPower}%`);
  if (zero.magicPower > 0 && magicCol === 'pet_attack') pushColumn(textFn('Attack'), (s) => `${s.magicPower}%`);
  if (zero.defense > 0) pushColumn(textFn('DEF'), (s) => `${s.defense}`);
  if (zero.blockRate > 0) pushColumn(textFn('DEF Rate'), (s) => `${s.blockRate}`);
  if (zero.require.strength > 0) pushColumn(textFn('STR'), (s) => `${s.require.strength}`);
  if (zero.require.dexterity > 0 || group < 15) pushColumn(textFn('AGI'), (s) => `${s.require.dexterity}`);
  if (zero.require.vitality > 0) pushColumn(textFn('STA'), (s) => `${s.require.vitality}`);
  if (zero.require.energy > 0) pushColumn(textFn('ENG'), (s) => `${s.require.energy}`);
  if (zero.require.leadership > 0) pushColumn(textFn('Command'), (s) => `${s.require.leadership}`);

  return table;
}

export function findItemExplanationByCommand(
  text: string,
  items: Iterable<{ group: number; definition: ItemDefinition }>,
): ItemExplanationEntry | null {
  const needle = normalizeCommand(text);
  if (!needle) return null;
  for (const { group, definition } of items) {
    if (!isSupportedExplanationGroup(group)) continue;
    const width = (definition.inventory as { width?: number } | undefined)?.width ?? 0;
    if (width <= 0) continue;
    const enName = localizedItemName(definition, 'en').trim().toLowerCase();
    const viName = localizedItemName(definition, 'vi').trim().toLowerCase();
    if (needle === enName || needle === viName) {
      return {
        kind: 'item',
        group,
        number: definition.number,
        definition,
        displayName: localizedItemName(definition, currentLanguage()),
      };
    }
  }
  return null;
}

export function findSetExplanationByCommand(
  text: string,
  sets: readonly { index: number; name: string; optionCount: number; options?: readonly SetOptionLine[] }[],
): SetExplanationEntry | null {
  const needle = normalizeCommand(text);
  if (!needle) return null;
  for (const set of sets) {
    if (set.name && set.name.trim().toLowerCase() === needle) {
      return { kind: 'set', index: set.index, name: set.name, optionCount: set.optionCount, options: set.options };
    }
  }
  return null;
}

function makeDummyItem(entry: ItemExplanationEntry, level: number): Item {
  return {
    group: entry.group,
    number: entry.number,
    level,
    skill: false,
    luck: false,
    optionLevel: 0,
    optionType: 0,
    durability: 1,
    excellent: 0,
    ancientSet: 0,
    ancientBonus: 0,
    harmonyOption: 0,
    harmonyLevel: 0,
    guardianOption: false,
    sockets: [],
  } as unknown as Item;
}

export class ItemExplanationOverlay {
  private readonly keyHandler: (event: KeyboardEvent) => void;
  private itemDoc: RmlDocument | null = null;
  private setDoc: RmlDocument | null = null;
  private itemOpening: Promise<RmlDocument> | null = null;
  private setOpening: Promise<RmlDocument> | null = null;
  private current: ExplanationMatch | null = null;
  private heroStatsFn: () => ItemInfoHeroStats;
  private readonly itemModel: ItemExplanationModel = {
    text_px: 12,
    bold_text_px: 12,
    line_height: 16,
    bold_line_height: 16,
    lines: [],
    columns: [],
    tail_lines: [],
  };
  private readonly setModel: SetItemExplanationModel = {
    text_px: 12,
    bold_text_px: 12,
    line_height: 16,
    bold_line_height: 16,
    lines: [],
    tail_lines: [],
  };

  constructor(
    private readonly parent: HTMLElement = document.body,
    heroStats?: () => ItemInfoHeroStats,
  ) {
    this.heroStatsFn = heroStats ?? (() => DEFAULT_HERO);
    this.keyHandler = (event: KeyboardEvent) => {
      if (!this.isOpen) return;
      if (event.key === 'Escape' || event.key === 'F1') {
        event.preventDefault();
        event.stopPropagation();
        this.close();
      }
    };
    window.addEventListener('keydown', this.keyHandler, true);
  }

  get isOpen(): boolean {
    return this.current !== null;
  }

  setHeroClass(classIndex: number): void {
    const prev = this.heroStatsFn;
    this.heroStatsFn = () => ({ ...prev(), classIndex });
    if (this.current) void this.show(this.current);
  }

  setHeroStatsProvider(fn: () => ItemInfoHeroStats): void {
    this.heroStatsFn = fn;
  }

  /** Returns true when chat text matched an item (`/<item>`) or ancient set (`/<set>`). */
  command(text: string): boolean {
    const itemMatch = findItemExplanationByCommand(text, allItemDefinitions());
    if (itemMatch) {
      void this.show(itemMatch);
      return true;
    }
    const setMatch = findSetExplanationByCommand(text, listLoadedAncientSets());
    if (setMatch) {
      void this.show(setMatch);
      return true;
    }
    return false;
  }

  async show(entry: ExplanationMatch): Promise<void> {
    this.current = entry;
    if (entry.kind === 'item') {
      if (this.setDoc) this.setDoc.host.hidden = true;
      this.fillItemModel(entry);
      const doc = await this.ensureItemDoc();
      if (this.current !== entry) {
        doc.host.hidden = true;
        return;
      }
      doc.update();
      doc.host.hidden = false;
    } else {
      if (this.itemDoc) this.itemDoc.host.hidden = true;
      this.fillSetModel(entry);
      const doc = await this.ensureSetDoc();
      if (this.current !== entry) {
        doc.host.hidden = true;
        return;
      }
      doc.update();
      doc.host.hidden = false;
    }
  }

  close(): void {
    this.current = null;
    if (this.itemDoc) this.itemDoc.host.hidden = true;
    if (this.setDoc) this.setDoc.host.hidden = true;
  }

  dispose(): void {
    window.removeEventListener('keydown', this.keyHandler, true);
    this.close();
    this.itemDoc?.close();
    this.setDoc?.close();
    this.itemDoc = null;
    this.setDoc = null;
  }

  private ensureItemDoc(): Promise<RmlDocument> {
    if (this.itemDoc) return Promise.resolve(this.itemDoc);
    this.itemOpening ??= openDocument('item_explanation', this.itemModel as unknown as RmlModel, { parent: this.parent }).then((doc) => {
      this.itemDoc = doc;
      return doc;
    });
    return this.itemOpening;
  }

  private ensureSetDoc(): Promise<RmlDocument> {
    if (this.setDoc) return Promise.resolve(this.setDoc);
    this.setOpening ??= openDocument('set_item_explanation', this.setModel as unknown as RmlModel, { parent: this.parent }).then((doc) => {
      this.setDoc = doc;
      return doc;
    });
    return this.setOpening;
  }

  private fillSetModel(entry: SetExplanationEntry): void {
    const isVi = currentLanguage() === 'vi';
    const lines: ItemHelpLine[] = [
      BLANK_HALF_LINE,
      { text: `${entry.name} ${label('Set')} ${label('Item option info')}`, color: 'yellow', bold: false, spacer: '' },
      BLANK_HALF_LINE,
    ];
    if (entry.options && entry.options.length > 0) {
      for (const opt of entry.options) {
        if (typeof opt === 'string') {
          lines.push({ text: opt, color: 'blue', bold: false, spacer: '' });
        } else {
          lines.push({ text: opt.text, color: opt.color, bold: false, spacer: '' });
        }
      }
    } else {
      lines.push({
        text: isVi ? `Số dòng tùy chọn của bộ: ${entry.optionCount}` : `Set option count: ${entry.optionCount}`,
        color: 'yellow',
        bold: false,
        spacer: '',
      });
    }
    this.setModel.lines = lines;
    this.setModel.tail_lines = [BLANK_HALF_LINE];
  }

  private fillItemModel(entry: ItemExplanationEntry): void {
    const hero = this.heroStatsFn();
    const itemName = localizedItemName(entry.definition, currentLanguage()) || entry.displayName;
    this.itemModel.lines = [
      BLANK_HALF_LINE,
      { text: label('Item info'), color: 'blue', bold: true, spacer: '' },
      { text: itemName, color: 'white', bold: true, spacer: '' },
      BLANK_HALF_LINE,
    ];

    const maxLevel = entry.group === 15 ? 0 : 15;
    const perLevel: ItemCombatValues[] = [];
    for (let lv = 0; lv <= maxLevel; lv++) {
      perLevel.push(itemCombatValues(makeDummyItem(entry, lv), lv));
    }

    this.itemModel.columns = buildExplanationColumns(entry.group, entry.number, perLevel, hero);
    this.itemModel.tail_lines = [
      ...explanationClassLines(perLevel[0]?.classes ?? [], hero.classIndex, hero.classLevel ?? 1).map((line) => ({
        text: line.text,
        color: line.color,
        bold: false,
        spacer: '',
      })),
      BLANK_HALF_LINE,
    ];
  }
}
