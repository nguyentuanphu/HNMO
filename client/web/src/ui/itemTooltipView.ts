// The item tooltip of the inventory and vault, as the desktop client shows it: the lines of
// game/itemTooltip.ts in the game's tooltip document (tooltip.rml), centred text in a black box
// centred on the item, below it, or above it when there's no room below (RmlTooltip's Place()).

import { openDocument, type RmlDocument, type RmlModel } from './rml.js';
import { nativeLineHeightPx, nativeTextPx, typographyScale } from './nativeText.js';
import { loadTooltipData, tooltipLines, type TooltipCharacter, type TooltipLine } from '../game/itemTooltip.js';
import type { Item } from '../game/inventory.js';

const PADDING_UNITS = 2;      // RmlTooltip's kNativePaddingUnits, per side
const BORDER_UNITS = 1;       // RmlTooltip's kNativeBorderUnits

interface TooltipRow {
  text: string; bold: boolean; is_half_spacer: boolean; is_full_spacer: boolean;
  color_blue: boolean; color_gray: boolean; color_red: boolean; color_yellow: boolean; color_green: boolean;
  color_purple: boolean; color_redpurple: boolean; color_violet: boolean; color_orange: boolean;
  highlight_darkred: boolean; highlight_darkblue: boolean; highlight_darkyellow: boolean; highlight_greenblue: boolean;
}

interface TooltipModel extends RmlModel {
  pos_x: number;
  pos_y: number;
  center_text: boolean;
  lines: TooltipRow[];
}

export interface ScreenBox { left: number; top: number; width: number; height: number }

function row(line: TooltipLine): TooltipRow {
  const color = line.color.toLowerCase();
  const background = line.background?.toLowerCase() ?? '';
  return {
    text: line.text, bold: line.bold, is_half_spacer: line.spacer, is_full_spacer: false,
    color_blue: color === 'blue', color_gray: color === 'gray', color_red: color === 'red', color_yellow: color === 'yellow',
    color_green: color === 'green', color_purple: color === 'purple', color_redpurple: color === 'redpurple',
    color_violet: color === 'violet', color_orange: color === 'orange',
    highlight_darkred: background === 'darkred', highlight_darkblue: background === 'darkblue',
    highlight_darkyellow: background === 'darkyellow', highlight_greenblue: background === 'greenblue',
  };
}

export class ItemTooltipView {
  private doc: RmlDocument | null = null;
  private opening: Promise<RmlDocument> | null = null;
  private readonly model: TooltipModel = { pos_x: -10000, pos_y: -10000, center_text: true, lines: [] };
  private shownFor: object | null = null;

  constructor(private readonly parent: HTMLElement, private readonly character: () => TooltipCharacter | null) {
    loadTooltipData().catch((error: unknown) => console.warn('Tooltip data', error));
  }

  private async document(): Promise<RmlDocument> {
    if (this.doc) return this.doc;
    this.opening ??= openDocument('tooltip', this.model, { parent: this.parent }).then((doc) => {
      doc.host.style.zIndex = '70';
      const style = document.createElement('style');
      style.textContent = '.tt-line { font-size: inherit !important; }';
      doc.host.shadowRoot?.append(style);
      this.doc = doc;
      return doc;
    });
    return this.opening;
  }

  async show(item: Item, box: ScreenBox, extra: TooltipLine[] = []): Promise<void> {
    this.shownFor = item;
    await Promise.all([this.document(), loadTooltipData()]);
    if (this.shownFor !== item) return;
    await this.showLines([...tooltipLines(item, this.character()), ...extra], box, item);
  }

  /** Shows any tooltip lines (the skill tooltip too), centred on the box: below it, or above without room
   * or when asked (the skill bar's tooltips sit above their slot). */
  async showLines(lines: TooltipLine[], box: ScreenBox, owner: object = lines, { above = false, anchor }: { above?: boolean; anchor?: { x: number; y: number } } = {}): Promise<void> {
    this.shownFor = owner;
    const doc = await this.document();
    if (this.shownFor !== owner) return;
    // ApplyNativeMetrics: the native text size and line height, the frame in typography units.
    const scale = typographyScale();
    const panel = doc.$('#tooltip_panel');
    if (!panel) return;
    const linePx = Math.round(nativeLineHeightPx() / scale) * scale;
    Object.assign(panel.style, {
      fontSize: `${nativeTextPx()}px`,
      width: 'max-content',
      padding: `0 ${PADDING_UNITS * scale}px`,
      border: `${BORDER_UNITS * scale}px solid #000`,
    });
    panel.style.setProperty('--line-px', `${linePx}px`);
    panel.style.setProperty('--bold-line-px', `${linePx}px`);
    this.model.lines = lines.map(row);
    this.model.pos_x = -10000;
    doc.update();
    // Place it once its size is known: centred on the item, below it or, without room, above.
    const size = panel.getBoundingClientRect();
    const margin = 4;
    const minX = window.innerWidth > size.width + margin * 2 ? margin : 0;
    const maxX = Math.max(minX, window.innerWidth - size.width - minX);
    const minY = window.innerHeight > size.height + margin * 2 ? margin : 0;
    const maxY = Math.max(minY, window.innerHeight - size.height - minY);
    if (anchor) {
      // The skill tooltips (MainFrameWindow's Tooltip::Show, AboveLeft, centred): centred on the anchor,
      // growing upward from it; the native box ended a little below its anchor (NativeBoxBottomBelowAnchor:
      // a tenth of a line per line, and a pixel); kept inside the window.
      const rows = lines.filter((line) => !line.spacer).length, spacers = lines.length - rows;
      const bottom = anchor.y + (rows * 0.1 + spacers * 0.05) * nativeLineHeightPx() + 1;
      this.model.pos_x = Math.round(Math.max(minX, Math.min(anchor.x - size.width / 2, maxX)));
      this.model.pos_y = Math.round(Math.max(minY, Math.min(bottom - size.height, maxY)));
      doc.update();
      return;
    }
    const centre = box.left + box.width / 2;
    const below = box.top + box.height;
    const top = !above && below + size.height <= window.innerHeight - minY ? below : Math.max(minY, box.top - size.height);
    this.model.pos_x = Math.round(Math.max(minX, Math.min(centre - size.width / 2, maxX)));
    this.model.pos_y = Math.round(Math.min(top, maxY));
    doc.update();
  }

  hide(): void {
    this.shownFor = null;
    if (!this.doc) return;
    this.model.lines = [];
    this.model.pos_x = -10000;
    this.doc.update();
  }
}
