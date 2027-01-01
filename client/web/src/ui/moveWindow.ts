// The move window (M, CMoveCommandWindow, move_command.rml): the warp list with each map's level and
// zen; a click on a map the hero may enter warps there (WarpCommandRequest with the server's key).

import { openDocument, type RmlDocument, type RmlModel } from './rml.js';
import { currentSeason } from '../dataRoot.js';
import { applyApprovedWindowLook } from './windowLook.js';
import { realmFeatures } from '../game/seasonNineClient.js';
import { BATTLE_ZONE_WARP_INDEX, canWarp, loadWarps, offeredWarps, warpCost, warpLevel, type Warp, type WarpCheck } from '../game/warps.js';
import { fittedPanelScale, panelTextPx, uiScale } from './nativeText.js';
import { SEASON_NINE_UNIT } from './seasonNineLayout.js';

interface Row { index: number; strife_text: string; map_name: string; req_level: string; req_zen: string; can_move: boolean; level_unmet: boolean; zen_unmet: boolean }
interface MoveModel extends RmlModel {
  text_px: number; title_text: string; head_strife: string; head_map: string; head_level: string; head_zen: string; close_text: string;
  rows: Row[]; movecommand_warp: (index: number) => void; movecommand_close: () => void; movecommand_wheel: () => void;
}

const MOVE_FIX_CSS = `
#panel:not(.s9-frame) { margin-top: 0 !important; }
#panel:not(.s9-frame) #list_box { overflow-y: auto !important; overflow-x: hidden !important; bottom: 34px !important; }
#panel:not(.s9-frame) #close_bar { height: 24px !important; bottom: 4px !important; display: flex !important; align-items: center !important; justify-content: center !important; }
/* In the middle of its bar: the theme's label is 2000px wide with a margin to match, which here pushed it out of the window. */
#panel:not(.s9-frame) #close_label { position: static !important; width: auto !important; margin: 0 !important; transform-origin: center !important; transform: scale(calc(1 / var(--root-scale, 1))) !important; }
/* The first heading ends before the second one at each size of the window. */
#panel #head .col { width: var(--fit-w, auto); overflow: hidden; }
#panel:not(.s9-frame) #head .col { text-align: center; }
#panel #head .col .text-fit { display: block; width: 100%; white-space: nowrap; }
#panel:not(.s9-frame) #head .col-strife { left: 4px !important; transform: none !important; text-align: left !important; --fit-w: 56px; font-size: 0.78em; }
#panel:not(.s9-frame) #head .col-map { left: 40% !important; --fit-w: 44px; }
#panel:not(.s9-frame) #head .col-level { left: 61% !important; --fit-w: 46px; }
#panel:not(.s9-frame) #head .col-zen { left: 85% !important; --fit-w: 40px; }
#panel.s9-frame #head .col-strife { --fit-w: 44px; }
#panel.s9-frame #head .col-map { --fit-w: 58px; }
#panel.s9-frame #head .col-level { --fit-w: 54px; }
#panel.s9-frame #head .col-zen { --fit-w: 46px; }
@media (pointer: coarse) {
  #panel:not(.s9-frame) .mc-row { min-height: calc(32px * var(--root-scale, 1)) !important; display: flex !important; align-items: center !important; }
  #panel:not(.s9-frame) .mc-row .col { top: auto !important; }
}
`;

export class MoveWindow {
  private doc: RmlDocument | null = null;
  private warps: Warp[] = [];
  private readonly model: MoveModel;

  constructor(private readonly actions: { check: () => WarpCheck; warp: (warp: Warp) => void }) {
    this.model = {
      text_px: 12, title_text: 'Move', head_strife: 'Battle Zone', head_map: 'Map', head_level: 'Level', head_zen: 'Zen', close_text: 'Close',
      rows: [],
      movecommand_warp: (index: number) => this.choose(index),
      movecommand_close: () => this.close(),
      movecommand_wheel: () => undefined,
    };
    window.addEventListener('resize', () => this.place());
    window.addEventListener('keydown', (event) => { if (event.key === 'Escape' && this.doc) this.close(); });
  }

  get isOpen(): boolean { return this.doc !== null; }

  async toggle(): Promise<void> {
    if (this.doc) this.close(); else await this.open();
  }

  async open(): Promise<void> {
    if (this.doc) return;
    this.warps = offeredWarps(await loadWarps(), realmFeatures().isClassic);
    this.doc = await openDocument('move_command', this.model, { parent: document.body });
    if (currentSeason() === 'classic') applyApprovedWindowLook(this.doc, 'menu', 'classic');
    this.doc.host.style.zIndex = '40';
    const fixStyle = document.createElement('style');
    fixStyle.textContent = MOVE_FIX_CSS;
    this.doc.host.shadowRoot?.append(fixStyle);
    const panel = this.doc.$('#panel');
    if (panel) panel.style.pointerEvents = 'auto';
    this.place();
    this.refresh();
  }

  close(): void {
    this.doc?.close();
    this.doc = null;
  }

  private place(): void {
    if (!this.doc) return;
    const frame = this.doc.seasonNine;
    const unit = frame ? SEASON_NINE_UNIT : 1;
    const panel = this.doc.$('#panel');
    const baseW = (frame ? frame.width : (panel?.offsetWidth || 230)) * unit;
    const baseH = (frame ? frame.height : (panel?.offsetHeight || 431)) * unit;
    const scale = fittedPanelScale(baseW, baseH, uiScale());
    this.doc.setScale(scale * unit);
    this.model.text_px = panelTextPx(scale, this.doc.root);
    if (panel) {
      const width = baseW * scale;
      const height = baseH * scale;
      Object.assign(panel.style, {
        transform: `scale(${scale * unit})`,
        transformOrigin: 'left top',
        left: `${Math.max(0, Math.round((window.innerWidth - width) / 2))}px`,
        top: `${Math.max(0, Math.round((window.innerHeight - height) / 2))}px`,
      });
    }
    this.doc.update();
  }

  /** The rows as SettingCanMoveMap and the RML model fill them. */
  refresh(): void {
    if (!this.doc) return;
    const check = this.actions.check();
    this.model.rows = this.warps.map((warp) => {
      const level = warpLevel(warp, check.classIndex);
      // The zen the server takes (an outlaw pays more), not the list's base costs.
      const zen = warpCost(warp, check.outlaw);
      return {
        index: warp.index, strife_text: warp.index === BATTLE_ZONE_WARP_INDEX ? '*' : '', map_name: warp.mapName, req_level: String(level), req_zen: String(zen),
        can_move: canWarp(warp, check), level_unmet: level > check.level, zen_unmet: zen > check.money,
      };
    });
    this.doc.update();
  }

  private lastWarpAt = 0;

  private choose(index: number): void {
    const now = Date.now();
    if (now - this.lastWarpAt < 500) return;
    const warp = this.warps.find((w) => w.index === index);
    if (!warp || !canWarp(warp, this.actions.check())) return;
    this.lastWarpAt = now;
    this.actions.warp(warp);
    this.close();
  }
}
