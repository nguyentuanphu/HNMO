// Web counterpart to CItemExplanationWindow (item_explanation.rml) and CSetItemExplanation
// (set_item_explanation.rml). Opened 1:1 from chat via `/<item name>` or `/<ancient set name>`
// (ZzzInterface.cpp:2672-2694, CSItemOption.cpp:1170-1187). Closed with Escape, F1, or ×.

import { currentLanguage } from '../i18n.js';
import { allItemDefinitions, localizedItemName, type ItemDefinition } from '../game/items.js';
import { itemCombatValues, listLoadedAncientSets } from '../game/itemTooltip.js';
import type { Item } from '../game/inventory.js';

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

const CLASS_LABELS_EN = ['Dark Wizard', 'Dark Knight', 'Fairy Elf', 'Magic Gladiator', 'Dark Lord', 'Summoner', 'Rage Fighter'];
const CLASS_LABELS_VI = ['Phù thủy', 'Chiến binh', 'Tiên nữ', 'Đấu sĩ phép', 'Chúa tể', 'Triệu hồi sư', 'Thiết binh'];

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
  private readonly root: HTMLDivElement;
  private readonly box: HTMLDivElement;
  private readonly keyHandler: (event: KeyboardEvent) => void;
  private current: ExplanationMatch | null = null;
  private heroClassIndex = 0;

  constructor(parent: HTMLElement = document.body) {
    this.root = document.createElement('div');
    this.root.id = 'hnmo-item-explanation';
    this.root.setAttribute('role', 'dialog');
    this.root.setAttribute('aria-modal', 'false');
    Object.assign(this.root.style, {
      position: 'fixed',
      inset: '0',
      display: 'none',
      alignItems: 'center',
      justifyContent: 'center',
      pointerEvents: 'none',
      zIndex: '1200',
    });

    this.box = document.createElement('div');
    this.box.id = 'tip_box';
    Object.assign(this.box.style, {
      pointerEvents: 'auto',
      maxWidth: 'min(92vw, 560px)',
      maxHeight: '80vh',
      overflow: 'auto',
      padding: '12px 16px',
      border: '1px solid #d6b66e',
      borderRadius: '6px',
      background: 'rgba(10, 12, 18, 0.94)',
      color: '#f2f2f2',
      font: '12px/1.45 Tahoma, Arial, sans-serif',
      boxShadow: '0 10px 28px rgba(0, 0, 0, 0.55)',
      textAlign: 'center',
    });

    this.root.appendChild(this.box);
    parent.appendChild(this.root);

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
    return this.current !== null && this.root.style.display !== 'none';
  }

  setHeroClass(classIndex: number): void {
    this.heroClassIndex = classIndex;
    if (this.isOpen && this.current) this.render(this.current);
  }

  /** Returns true when chat text matched an item (`/<item>`) or ancient set (`/<set>`). */
  command(text: string): boolean {
    const itemMatch = findItemExplanationByCommand(text, allItemDefinitions());
    if (itemMatch) {
      this.show(itemMatch);
      return true;
    }
    const setMatch = findSetExplanationByCommand(text, listLoadedAncientSets());
    if (setMatch) {
      this.show(setMatch);
      return true;
    }
    return false;
  }

  show(entry: ExplanationMatch): void {
    this.current = entry;
    this.root.style.display = 'flex';
    this.render(entry);
  }

  close(): void {
    this.current = null;
    this.root.style.display = 'none';
    this.box.replaceChildren();
  }

  dispose(): void {
    window.removeEventListener('keydown', this.keyHandler, true);
    this.root.remove();
  }

  private render(entry: ExplanationMatch): void {
    const isVi = currentLanguage() === 'vi';
    this.box.replaceChildren();

    const closeBtn = document.createElement('button');
    closeBtn.type = 'button';
    closeBtn.textContent = '×';
    closeBtn.setAttribute('aria-label', isVi ? 'Đóng' : 'Close');
    Object.assign(closeBtn.style, {
      float: 'right',
      minWidth: '28px',
      minHeight: '28px',
      border: '1px solid #4a5162',
      borderRadius: '4px',
      background: 'transparent',
      color: '#d6b66e',
      cursor: 'pointer',
      fontSize: '16px',
      lineHeight: '1',
    });
    closeBtn.addEventListener('click', () => this.close());
    this.box.appendChild(closeBtn);

    if (entry.kind === 'set') {
      const head = document.createElement('div');
      head.style.cssText = 'color:#69a9ff;font-weight:bold;margin-bottom:4px;';
      head.textContent = isVi ? 'Thông tin bộ thần' : 'Ancient set info';
      const title = document.createElement('div');
      title.style.cssText = 'color:#ffffff;font-weight:bold;font-size:13px;margin-bottom:8px;';
      title.textContent = entry.name;
      const meta = document.createElement('div');
      meta.style.cssText = 'color:#e6d090;';
      meta.textContent = isVi
        ? `Số dòng tùy chọn của bộ: ${entry.optionCount}`
        : `Set option count: ${entry.optionCount}`;
      const hint = document.createElement('div');
      hint.style.cssText = 'color:#9aa3b2;margin-top:8px;font-size:11px;';
      hint.textContent = isVi ? 'Nhấn Esc hoặc F1 để đóng.' : 'Press Esc or F1 to close.';
      this.box.append(head, title, meta, hint);
      return;
    }

    const head = document.createElement('div');
    head.style.cssText = 'color:#69a9ff;font-weight:bold;margin-bottom:2px;';
    head.textContent = isVi ? 'Thông tin vật phẩm' : 'Item info';
    const title = document.createElement('div');
    title.style.cssText = 'color:#ffffff;font-weight:bold;font-size:13px;margin-bottom:8px;';
    title.textContent = localizedItemName(entry.definition, currentLanguage()) || entry.displayName;
    this.box.append(head, title);

    const maxLevel = entry.group === 15 ? 0 : 15;
    let classes: readonly number[] = [];
    if (maxLevel > 0) {
      const table = document.createElement('table');
      table.style.cssText = 'width:100%;border-collapse:collapse;margin:6px 0 10px;font-size:11px;';
      const thead = document.createElement('thead');
      const hr = document.createElement('tr');
      const cols = isVi
        ? ['Cấp', 'Công', 'Thủ', 'Cấp YC', 'SM', 'NN', 'NL']
        : ['Lv', 'Dmg', 'Def', 'Req Lv', 'Str', 'Agi', 'Ene'];
      for (const c of cols) {
        const th = document.createElement('th');
        th.textContent = c;
        th.style.cssText = 'padding:2px 5px;border-bottom:1px solid #3c4352;color:#d6b66e;';
        hr.appendChild(th);
      }
      thead.appendChild(hr);
      table.appendChild(thead);

      const tbody = document.createElement('tbody');
      for (let lv = 0; lv <= maxLevel; lv++) {
        const stats = itemCombatValues(makeDummyItem(entry, lv), lv);
        if (lv === 0) classes = stats.classes;
        const tr = document.createElement('tr');
        const vals = [
          `+${lv}`,
          stats.damageMax > 0 ? `${stats.damageMin}~${stats.damageMax}` : '-',
          stats.defense > 0 ? `${stats.defense}` : '-',
          stats.require.level > 0 ? `${stats.require.level}` : '-',
          stats.require.strength > 0 ? `${stats.require.strength}` : '-',
          stats.require.dexterity > 0 ? `${stats.require.dexterity}` : '-',
          stats.require.energy > 0 ? `${stats.require.energy}` : '-',
        ];
        for (const v of vals) {
          const td = document.createElement('td');
          td.textContent = v;
          td.style.cssText = 'padding:2px 5px;border-bottom:1px solid rgba(255,255,255,0.06);';
          tr.appendChild(td);
        }
        tbody.appendChild(tr);
      }
      table.appendChild(tbody);
      this.box.appendChild(table);
    }

    const classesWrap = document.createElement('div');
    classesWrap.style.cssText = 'display:grid;gap:2px;margin-top:6px;';
    const labels = isVi ? CLASS_LABELS_VI : CLASS_LABELS_EN;
    classes.forEach((tier, i) => {
      if (tier <= 0) return;
      const line = document.createElement('div');
      line.textContent = labels[i] ?? `Class ${i}`;
      line.style.color = i === this.heroClassIndex ? '#ffffff' : '#ff4d4d';
      classesWrap.appendChild(line);
    });
    const hint = document.createElement('div');
    hint.style.cssText = 'color:#9aa3b2;margin-top:8px;font-size:11px;';
    hint.textContent = isVi ? 'Nhấn Esc hoặc F1 để đóng.' : 'Press Esc or F1 to close.';
    this.box.append(classesWrap, hint);
  }
}
