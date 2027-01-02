// Market Union Member Julia's docked window (united_market_place.rml, CUnitedMarketPlaceWindow).
// Shows the 7 description lines for either entering Loren Market (from Lorencia) or returning
// to town (when already on map 79, WD_79UNITEDMARKETPLACE), plus the Warp and Exit buttons.

import { translate } from '../i18n.js';
import { dockTop, nativeLineHeightPx, nativeTextPx, uiScale } from './nativeText.js';
import { openDocument, type RmlDocument, type RmlModel } from './rml.js';

export const LOREN_MARKET_MAP_NUMBER = 79; // WD_79UNITEDMARKETPLACE

const t = (english: string): string => translate(english) ?? english;

/** Builds the 7 description slots matching CUnitedMarketPlaceWindow::SyncRmlModel verbatim. */
export function buildJuliaMarketLines(mapNumber: number | null): string[] {
  if (mapNumber === LOREN_MARKET_MAP_NUMBER) {
    return [
      t('Will you be going back to town now?'),
      t('Have another great day'),
      t('and stay positive at all times!'),
      '',
      '',
      '',
      t('Would you like to go to town?'),
    ];
  }
  return [
    t('If you go to the market in Lorencia,'),
    t("you'll find many items you need"),
    t('available for purchase.'),
    t('If you have items you want to sell,'),
    t('you can sell them'),
    t('at the market.'),
    t('Would you like to go to the market?'),
  ];
}

interface JuliaMarketModel extends RmlModel {
  title: string;
  warp_text: string;
  exit_tooltip: string;
  text_px: number;
  bold_text_px: number;
  label_line_px: number;
  warp_locked: boolean;
  lines: string[];
  market_warp: () => void;
  market_exit: () => void;
}

export interface JuliaMarketWindowOptions {
  mapNumber: () => number | null;
  onWarp: () => void;
  onClose: () => void;
  click?: () => void;
  parent?: HTMLElement;
}

export class JuliaMarketWindow {
  private readonly options: JuliaMarketWindowOptions;
  private doc: RmlDocument | null = null;
  private opening: Promise<void> | null = null;
  private openState = false;
  private readonly model: JuliaMarketModel;

  constructor(options: JuliaMarketWindowOptions) {
    this.options = options;
    this.model = {
      title: 'Julia',
      warp_text: 'Warp',
      exit_tooltip: 'Close',
      text_px: 12,
      bold_text_px: 12,
      label_line_px: 14,
      warp_locked: false,
      lines: buildJuliaMarketLines(null),
      market_warp: () => this.warp(),
      market_exit: () => this.close(),
    };
  }

  get isOpen(): boolean {
    return this.openState;
  }

  async open(): Promise<void> {
    this.openState = true;
    this.syncModel();
    if (!this.doc) {
      await (this.opening ??= this.ensureDocument());
    }
    if (!this.doc || !this.openState) return;
    this.place();
    this.doc.host.style.display = '';
    this.doc.update();
  }

  close(): void {
    if (!this.openState) return;
    this.openState = false;
    if (this.doc) this.doc.host.style.display = 'none';
    this.options.click?.();
    this.options.onClose();
  }

  private warp(): void {
    if (!this.openState || this.model.warp_locked) return;
    this.model.warp_locked = true;
    this.options.click?.();
    this.openState = false;
    if (this.doc) this.doc.host.style.display = 'none';
    this.options.onWarp();
  }

  private syncModel(): void {
    this.model.title = t('Julia');
    this.model.warp_text = t('Warp');
    this.model.exit_tooltip = t('Close');
    this.model.text_px = nativeTextPx('normal');
    this.model.bold_text_px = nativeTextPx('normal');
    this.model.label_line_px = nativeLineHeightPx('normal');
    this.model.warp_locked = false;
    this.model.lines = buildJuliaMarketLines(this.options.mapNumber());
  }

  private async ensureDocument(): Promise<void> {
    const doc = await openDocument('united_market_place', this.model, {
      parent: this.options.parent ?? document.body,
      scale: uiScale(),
    }).catch((error: unknown) => {
      console.warn('JuliaMarket', error);
      return null;
    });
    this.opening = null;
    if (!doc) return;
    doc.host.style.zIndex = '30';
    const panel = doc.$('#panel');
    if (panel) {
      panel.style.pointerEvents = 'auto';
      panel.addEventListener('pointerdown', (e) => e.stopPropagation());
    }
    window.addEventListener('keydown', (event) => {
      if (this.openState && event.key === 'Escape') {
        event.preventDefault();
        event.stopImmediatePropagation();
        this.close();
      }
    }, true);
    this.doc = doc;
  }

  private place(): void {
    if (!this.doc) return;
    const panel = this.doc.$('#panel');
    if (!panel) return;
    const scale = uiScale();
    this.doc.setScale(scale);
    const panelW = 190 * scale;
    const panelH = 429 * scale;
    Object.assign(panel.style, {
      position: 'absolute',
      left: `${Math.max(0, window.innerWidth - panelW)}px`,
      top: `${Math.max(0, Math.min(dockTop(), window.innerHeight - panelH))}px`,
      transform: `scale(${scale})`,
      transformOrigin: 'left top',
    });
  }
}
