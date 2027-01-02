// The quick command menu (quick_command.rml, CQuickCommandWindow): opened beside the pointer
// with Alt + Right-click on a nearby player (< 3 tiles, matching desktop's 300.f world units).
// Rows match QuickCommandWindow.cpp verbatim: Trade, Buy, Party, Follow, Duel, and Inspect Gear
// when equipment inspection is available.

import { currentLanguage, translate } from '../i18n.js';
import { nativeTextPx, typographyScale } from './nativeText.js';
import { openDocument, type RmlDocument, type RmlModel } from './rml.js';

export const QUICK_COMMAND_MAX_TILES = 3; // 300.f world units on desktop (100 units per tile)

export interface QuickCommandTarget {
  id: number;
  name: string;
  cell: { x: number; y: number };
}

export interface QuickCommandActions {
  trade: (target: QuickCommandTarget) => void;
  buy: (target: QuickCommandTarget) => void;
  party: (target: QuickCommandTarget) => void;
  follow: (target: QuickCommandTarget) => void;
  duel: (target: QuickCommandTarget) => void;
  inspect?: (target: QuickCommandTarget) => void;
}

export interface QuickCommandOptions {
  heroCell: () => { x: number; y: number } | null;
  actions: QuickCommandActions;
  canInspect?: () => boolean;
  onDistanceError?: (text: string) => void;
  click?: () => void;
  parent?: HTMLElement;
}

export interface QuickCommandRowEntry {
  label: string;
}

interface QuickCommandModel extends RmlModel {
  text_px: number;
  bold_text_px: number;
  target_name: string;
  rows: QuickCommandRowEntry[];
  quick_command_run: (index: number) => void;
}

const t = (english: string): string => translate(english) ?? english;

/** Builds the ordered quick-command row labels matching CQuickCommandWindow. */
export function buildQuickCommandRows(includeInspect: boolean): QuickCommandRowEntry[] {
  const rows: QuickCommandRowEntry[] = [
    { label: t('Trade') },
    { label: t('Buy') },
    { label: t('Party') },
    { label: t('Follow') },
    { label: t('Duel') },
  ];
  if (includeInspect) {
    rows.push({ label: currentLanguage() === 'vi' ? 'Xem trang bị' : 'Inspect Gear' });
  }
  return rows;
}

/** Distance in map tiles between hero and target. */
export function quickCommandTileDistance(
  hero: { x: number; y: number },
  target: { x: number; y: number },
): number {
  return Math.hypot(target.x - hero.x, target.y - hero.y);
}

export class QuickCommandWindow {
  private readonly options: QuickCommandOptions;
  private doc: RmlDocument | null = null;
  private opening: Promise<void> | null = null;
  private target: QuickCommandTarget | null = null;
  private anchor = { x: 0, y: 0 };
  private readonly model: QuickCommandModel;

  constructor(options: QuickCommandOptions) {
    this.options = options;
    this.model = {
      text_px: 12,
      bold_text_px: 12,
      target_name: '',
      rows: buildQuickCommandRows(false),
      quick_command_run: (index: number) => this.run(index),
    };
  }

  get isOpen(): boolean {
    return this.target !== null;
  }

  /** Opens quick_command.rml beside (clientX, clientY) for target if within 3 tiles. */
  async open(target: QuickCommandTarget, clientX: number, clientY: number): Promise<boolean> {
    const hero = this.options.heroCell();
    if (hero && quickCommandTileDistance(hero, target.cell) >= QUICK_COMMAND_MAX_TILES) {
      this.options.onDistanceError?.(t('It cannot be used due to the distance.'));
      this.close();
      return false;
    }

    this.target = target;
    this.anchor = { x: clientX, y: clientY };
    this.syncModel();

    if (!this.doc) {
      await (this.opening ??= this.ensureDocument());
    }
    if (!this.doc || this.target !== target) return false;

    this.place();
    this.doc.host.style.display = '';
    this.doc.update();
    return true;
  }

  close(): void {
    this.target = null;
    if (this.doc) {
      this.doc.host.style.display = 'none';
    }
  }

  run(index: number): void {
    const target = this.target;
    if (!target) return;
    this.options.click?.();
    const actions = this.options.actions;
    switch (index) {
      case 0: actions.trade(target); break;
      case 1: actions.buy(target); break;
      case 2: actions.party(target); break;
      case 3: actions.follow(target); break;
      case 4: actions.duel(target); break;
      case 5:
        if (this.showInspect()) actions.inspect?.(target);
        break;
      default:
        return;
    }
    this.close();
  }

  private showInspect(): boolean {
    return Boolean(this.options.actions.inspect && (this.options.canInspect?.() ?? true));
  }

  private syncModel(): void {
    this.model.text_px = nativeTextPx('normal');
    this.model.bold_text_px = nativeTextPx('normal');
    this.model.target_name = this.target?.name ?? '';
    this.model.rows = buildQuickCommandRows(this.showInspect());
  }

  private async ensureDocument(): Promise<void> {
    const doc = await openDocument('quick_command', this.model, {
      parent: this.options.parent ?? document.body,
      scale: typographyScale(),
    }).catch((error: unknown) => {
      console.warn('QuickCommand', error);
      return null;
    });
    this.opening = null;
    if (!doc) return;
    doc.host.style.zIndex = '40';
    doc.host.style.pointerEvents = 'none';
    const panel = doc.$('#panel');
    if (panel) {
      panel.style.pointerEvents = 'auto';
      panel.addEventListener('pointerdown', (e) => e.stopPropagation());
      panel.addEventListener('contextmenu', (e) => e.preventDefault());
    }
    window.addEventListener('pointerdown', (event) => {
      if (!this.isOpen) return;
      if (event.composedPath().includes(doc.host)) return;
      this.close();
    });
    window.addEventListener('keydown', (event) => {
      if (this.isOpen && event.key === 'Escape') {
        event.preventDefault();
        event.stopImmediatePropagation();
        this.options.click?.();
        this.close();
      }
    }, true);
    this.doc = doc;
  }

  private place(): void {
    if (!this.doc) return;
    const panel = this.doc.$('#panel');
    if (!panel) return;
    const scale = typographyScale();
    this.doc.setScale(scale);
    const panelW = 112 * scale;
    const panelH = (this.showInspect() ? 159 : 140) * scale;
    // Desktop: 10 units right of pointer and 50 above, clamped inside the viewport.
    const left = Math.max(0, Math.min(this.anchor.x + 10 * scale, window.innerWidth - panelW));
    const top = Math.max(0, Math.min(this.anchor.y - 50 * scale, window.innerHeight - panelH));
    Object.assign(panel.style, {
      position: 'absolute',
      left: `${left}px`,
      top: `${top}px`,
      transform: `scale(${scale})`,
      transformOrigin: 'left top',
    });
  }
}
