// Web counterpart to CItemExplanationWindow (item_explanation.rml) and CSetItemExplanation
// (set_item_explanation.rml). Opened 1:1 from chat via `/<item name>` or `/<ancient set name>`
// (ZzzInterface.cpp:2672-2694, CSItemOption.cpp:1170-1187) through the game's own RML documents
// (openDocument), matching the installed game's rows and closing on Escape or F1.

import { currentLanguage } from '../i18n.js';
import { allItemDefinitions, localizedItemName, type ItemDefinition } from '../game/items.js';
import { explanationClassLines, itemCombatValues, listLoadedAncientSets } from '../game/itemTooltip.js';
import type { Item } from '../game/inventory.js';
import { openDocument, type RmlDocument, type RmlModel } from './rml.js';

export interface ItemExplanationEntry {
  kind: 'item';
  group: number;
  number: number;
  definition: ItemDefinition;
  displayName: string;
}

export interface SetExplanationEntry {
  kind: 'set';
  index: number;
  name: string;
  optionCount: number;
}

export type ExplanationMatch = ItemExplanationEntry | SetExplanationEntry;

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

function normalizeCommand(raw: string): string | null {
  const trimmed = raw.trim();
  if (!trimmed.startsWith('/') || trimmed.length < 2) return null;
  return trimmed.slice(1).trim().toLowerCase();
}

export function isSupportedExplanationGroup(group: number): boolean {
  // Mirrors ItemExplanationWindow.cpp:100-104 (weapons, staves, shields, armor sets, etc.).
  return group >= 0 && group <= 15 && group !== 12 && group !== 13 && group !== 14;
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
  sets: readonly { index: number; name: string; optionCount: number }[],
): SetExplanationEntry | null {
  const needle = normalizeCommand(text);
  if (!needle) return null;
  for (const set of sets) {
    if (set.name && set.name.trim().toLowerCase() === needle) {
      return { kind: 'set', index: set.index, name: set.name, optionCount: set.optionCount };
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
  private heroClassIndex = 0;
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

  constructor(private readonly parent: HTMLElement = document.body) {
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
    this.heroClassIndex = classIndex;
    if (this.current) void this.show(this.current);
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
      if (this.current !== entry) return;
      doc.update();
      doc.host.hidden = false;
    } else {
      if (this.itemDoc) this.itemDoc.host.hidden = true;
      this.fillSetModel(entry);
      const doc = await this.ensureSetDoc();
      if (this.current !== entry) return;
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
    this.setModel.lines = [
      BLANK_HALF_LINE,
      { text: isVi ? 'Thông tin bộ thần' : 'Ancient set info', color: 'blue', bold: true, spacer: '' },
      { text: entry.name, color: 'white', bold: true, spacer: '' },
      BLANK_HALF_LINE,
      {
        text: isVi ? `Số dòng tùy chọn của bộ: ${entry.optionCount}` : `Set option count: ${entry.optionCount}`,
        color: 'yellow',
        bold: false,
        spacer: '',
      },
    ];
    this.setModel.tail_lines = [BLANK_HALF_LINE];
  }

  private fillItemModel(entry: ItemExplanationEntry): void {
    const isVi = currentLanguage() === 'vi';
    const itemName = localizedItemName(entry.definition, currentLanguage()) || entry.displayName;
    this.itemModel.lines = [
      BLANK_HALF_LINE,
      { text: isVi ? 'Thông tin vật phẩm' : 'Item info', color: 'blue', bold: true, spacer: '' },
      { text: itemName, color: 'white', bold: true, spacer: '' },
      BLANK_HALF_LINE,
    ];

    const maxLevel = entry.group === 15 ? 0 : 15;
    const headings = isVi
      ? ['Cấp', 'Công', 'Thủ', 'Cấp YC', 'SM', 'NN', 'NL']
      : ['Lv', 'Dmg', 'Def', 'Req Lv', 'Str', 'Agi', 'Ene'];
    const columns: ItemHelpColumn[] = maxLevel > 0 ? headings.map((heading) => ({ heading, cells: [] })) : [];

    let classes: readonly number[] = [];
    for (let lv = 0; lv <= maxLevel; lv++) {
      const stats = itemCombatValues(makeDummyItem(entry, lv), lv);
      if (lv === 0) classes = stats.classes;
      if (maxLevel === 0) break;
      const canEquip = true;
      const values = [
        `+${lv}`,
        stats.damageMax > 0 ? `${stats.damageMin}~${stats.damageMax}` : '-',
        stats.defense > 0 ? `${stats.defense}` : '-',
        stats.require.level > 0 ? `${stats.require.level}` : '-',
        stats.require.strength > 0 ? `${stats.require.strength}` : '-',
        stats.require.dexterity > 0 ? `${stats.require.dexterity}` : '-',
        stats.require.energy > 0 ? `${stats.require.energy}` : '-',
      ];
      values.forEach((text, idx) => {
        columns[idx]!.cells.push({ text, can_equip: canEquip });
      });
    }

    this.itemModel.columns = columns;
    this.itemModel.tail_lines = [
      ...explanationClassLines(classes, this.heroClassIndex).map((line) => ({
        text: line.text,
        color: line.color,
        bold: false,
        spacer: '',
      })),
      BLANK_HALF_LINE,
    ];
  }
}
