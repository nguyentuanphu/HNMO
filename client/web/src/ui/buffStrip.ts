// The buff strip (CBuffStrip, buff_strip.rml): the hero's buffs and debuffs as icons, a tooltip with
// the name and description on hover, and a right click that offers to cancel the buffs a skill gave.

import { openDocument, type RmlDocument, type RmlModel } from './rml.js';
import { buffDefinition, buffStripOrder } from '../game/buffs.js';
import type { TooltipLine } from '../game/itemTooltip.js';
import { hudScale } from './nativeText.js';
import { currentLanguage } from '../i18n.js';

interface StripModel extends RmlModel {
  buffs: { decorator: string }[];
  buff_cancel: (index: number) => void;
  buff_hover: (index: number) => void;
  buff_leave: () => void;
}

// BuildIconDecorator (BuffIconTile.h): the icon the buff's definition names, else its number's tile in three pictures of 80.
export function iconDecorator(shown: number): string {
  const named = buffDefinition(shown)?.icon;
  if (named) return `image(${named})`;
  const index = Math.min(Math.max(shown - 1, 0), 239);
  return `image(atlas${Math.floor(index / 80) + 1}-${index % 80})`;
}

export class BuffStrip {
  private doc: RmlDocument | null = null;
  private shown: number[] = [];
  private hovered: Element | null = null;
  private readonly model: StripModel;

  constructor(private readonly actions: {
    active: () => number[];
    /** Seconds left of a buff, null when unknown. */
    secondsLeft: (buff: number) => number | null;
    tooltip: (lines: TooltipLine[] | null, box: DOMRect | null) => void;
    cancel: (skill: number, name: string) => void;
    skillName: (skill: number) => string;
    /** Reference px the windows docked at the right take (the strip centres in the rest). */
    dockedRight?: () => number;
  }) {
    this.model = {
      buffs: [],
      buff_cancel: () => undefined, // the right button is told apart in open()
      buff_hover: (index: number) => this.hover(index),
      buff_leave: () => this.actions.tooltip(null, null),
    };
    window.addEventListener('resize', () => this.place());
  }

  private closed = false;

  async open(parent: HTMLElement = document.body): Promise<void> {
    this.closed = false;
    const doc = await openDocument('buff_strip', this.model, { parent });
    if (this.closed) { doc.close(); return; }
    this.doc = doc;
    this.doc.host.style.zIndex = '22';
    this.doc.root.addEventListener('mouseover', (event) => { this.hovered = event.target instanceof Element ? event.target.closest('.buff-slot') : null; }, true);
    this.doc.root.addEventListener('contextmenu', (event) => event.preventDefault());
    this.doc.root.addEventListener('mouseup', (event) => {
      if (event.button !== 2 || !(event.target instanceof Element)) return;
      const slot = event.target.closest('.buff-slot');
      if (slot) this.cancel([...slot.parentElement!.querySelectorAll('.buff-slot')].indexOf(slot));
    });
    const panel = this.doc.$('#panel');
    if (panel) panel.style.pointerEvents = 'auto';
    window.addEventListener('hnmo-hud-tools-toggle', () => this.place());
    this.place();
    this.refresh();
  }

  close(): void {
    this.closed = true;
    this.doc?.close();
    this.doc = null;
  }

  place(): void {
    if (!this.doc) return;
    const scale = hudScale();
    this.doc.setScale(scale);
    const width = window.innerWidth / scale;
    const toolsDrawer = document.querySelector<HTMLElement>('.hud-tools.expanded .hud-tools-items');
    const drawerBottom = toolsDrawer ? toolsDrawer.getBoundingClientRect().bottom : 0;
    const topOffset = drawerBottom > 0 ? Math.max(0, Math.round(drawerBottom + 6)) : 0;
    Object.assign(this.doc.root.style, { width: `${width}px`, height: `${window.innerHeight / scale}px`, transform: `translateY(${topOffset}px) scale(${scale})`, transformOrigin: 'left top', pointerEvents: 'none' });
    // The theme centres the strip between the world's left and right edges (the docks leave the rest).
    this.doc.root.style.setProperty('--world-left', '0px');
    this.doc.root.style.setProperty('--world-right', `${width - (this.actions.dockedRight?.() ?? 0)}px`);
    this.doc.root.style.setProperty('--hud-scale', '1');
    this.doc.root.style.setProperty('--board-scale', String(scale));
  }

  refresh(): void {
    if (!this.doc) return;
    this.shown = buffStripOrder(this.actions.active());
    this.model.buffs = this.shown.map((buff) => ({ decorator: iconDecorator(buff) }));
    this.doc.update();
  }

  // The tooltip (RenderBuffTooltip): the name in bold blue, then the description.
  private hover(index: number): void {
    const buff = this.shown[index];
    const definition = buff === undefined ? null : buffDefinition(buff);
    if (!definition) { this.actions.tooltip(null, null); return; }
    const line = (text: string, color: string, bold = false): TooltipLine => ({ text, color, bold, background: null, spacer: false });
    const language = currentLanguage();
    const lines = [line(definition.displayName?.[language] ?? definition.displayName?.en ?? definition.name, 'blue', true)];
    for (const text of (definition.description?.[language] ?? definition.description?.en ?? '').split('\n')) if (text) lines.push(line(text, 'white'));
    // g_BuffStringTime: the time left, in purple.
    const left = this.actions.secondsLeft(buff);
    if (left !== null) {
      const h = Math.floor(left / 3600), m = Math.floor((left % 3600) / 60), sec = left % 60;
      const text = h > 0 ? `${h} hour ${m} min ${sec} sec` : m > 0 ? `${m} min ${sec} sec` : `${sec} sec`;
      lines.push(line(`Duration period: ${text}`, 'purple'));
    }
    this.actions.tooltip(lines, this.hovered?.getBoundingClientRect() ?? null);
  }

  // OnBuffRightClick: buffs a skill gave can be cancelled (MagicEffectCancelRequest) after asking.
  private cancel(index: number): void {
    const buff = this.shown[index];
    const skill = buff === undefined ? 0 : buffDefinition(buff)?.cancelSkill ?? 0;
    if (skill) this.actions.cancel(skill, this.actions.skillName(skill));
  }
}
