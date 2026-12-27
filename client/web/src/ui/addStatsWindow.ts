// HNMO in-game Bulk Add Stats window (Shift+A / /addstats / docked button beside CharacterWindow C):
// lets players distribute hundreds or thousands of Level-Up Points across STR/AGI/VIT/ENE/(CMD) in one step.

import { BaseClass } from '../game/characterCalc.js';
import type { CharacterStats } from '../game/stats.js';
import { currentLanguage, onLanguageChange } from '../i18n.js';
import type { PacketValues } from '../net/packets.js';
import { createHnmoPanel, type HnmoPanel } from './hnmoPanel.js';
import { findRmlPanel, visibleRmlPanelRects } from './rml.js';

export interface AddStatsRect {
  left: number;
  top: number;
  right: number;
  bottom: number;
  width: number;
  height: number;
}

function rectsOverlap(a: AddStatsRect, b: AddStatsRect): boolean {
  return Math.min(a.right, b.right) - Math.max(a.left, b.left) > 1
    && Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top) > 1;
}

/**
 * Places the `+ Add Stats` dock button relative to Character (`#panel`) without covering
 * Character's title bar / close button, adjacent docked panels (Inventory/Storage), or top HUD.
 */
export function computeAddStatsDockPosition(options: {
  panelRect: AddStatsRect;
  viewport: { width: number; height: number };
  buttonSize: { width: number; height: number };
  neighborRects?: readonly AddStatsRect[];
  hudRects?: readonly AddStatsRect[];
}): { left: number; top: number; insidePanel: boolean } {
  const { panelRect, viewport, buttonSize, neighborRects = [], hudRects = [] } = options;
  const margin = 8;
  const gap = 4;
  const bw = Math.max(40, Math.round(buttonSize.width));
  const bh = Math.max(24, Math.round(buttonSize.height));

  const candidateBox = (l: number, t: number): AddStatsRect => ({
    left: l,
    top: t,
    right: l + bw,
    bottom: t + bh,
    width: bw,
    height: bh,
  });
  const clearOfOthers = (l: number, t: number): boolean => {
    const box = candidateBox(l, t);
    return !neighborRects.some((r) => rectsOverlap(box, r)) && !hudRects.some((r) => rectsOverlap(box, r));
  };
  const clampLeft = (desired: number) =>
    Math.max(margin, Math.min(viewport.width - bw - margin, Math.round(desired)));
  const alignedInsidePanel = (): number => {
    const rightAligned = panelRect.right - bw - margin;
    if (panelRect.width >= bw + margin) {
      return Math.max(Math.round(panelRect.left + 4), Math.min(Math.round(panelRect.right - bw - 4), clampLeft(rightAligned)));
    }
    return clampLeft(rightAligned);
  };

  // 1. Above Character when top space exists (e.g. 1920x1080, S9 framed top, centered portrait).
  if (panelRect.top >= bh + gap) {
    const left = alignedInsidePanel();
    const top = Math.max(4, Math.round(panelRect.top - bh - gap));
    if (clearOfOthers(left, top)) {
      return { left, top, insidePanel: false };
    }
  }

  // 2. Below Character when bottom space is clear of bottom HUD (or immediately below an overlapping bar such as VaultPages).
  if (viewport.height - panelRect.bottom >= bh + gap + 64) {
    const left = alignedInsidePanel();
    const top = Math.round(panelRect.bottom + gap);
    if (clearOfOthers(left, top)) {
      return { left, top, insidePanel: false };
    }
    const candidateBoxAtTop = candidateBox(left, top);
    const blockingBottom = neighborRects
      .filter((r) => rectsOverlap(candidateBoxAtTop, r))
      .reduce((maxB, r) => Math.max(maxB, r.bottom), top);
    const shiftedTop = Math.round(blockingBottom + gap);
    if (viewport.height - shiftedTop >= bh + 64 && clearOfOthers(left, shiftedTop)) {
      return { left, top: shiftedTop, insidePanel: false };
    }
  }

  // 3. Immediately left of Character's points summary band when Inventory/Storage are not beside it.
  const leftSide = Math.round(panelRect.left - bw - margin);
  if (leftSide >= margin) {
    const sideTop = Math.max(58, Math.round(panelRect.top + Math.min(92, panelRect.height * 0.135)));
    if (sideTop + bh <= viewport.height - margin && clearOfOthers(leftSide, sideTop)) {
      return { left: leftSide, top: sideTop, insidePanel: false };
    }
  }

  // 4. Tightly docked stack filling full height (e.g. 1280x720 or 844x390 with Storage + Inventory + Character):
  // stay strictly inside Character's column below its header/Level lines so Inventory and Character's title remain clear.
  const insideWidthLimit = Math.max(40, Math.floor(panelRect.width - 12));
  const finalWidth = Math.min(bw, insideWidthLimit);
  const insideLeft = panelRect.width >= finalWidth + 12
    ? Math.max(Math.round(panelRect.left + 6), Math.round(panelRect.right - finalWidth - 6))
    : Math.max(Math.round(panelRect.left + 4), Math.round(panelRect.right - finalWidth - 4));
  const belowHeaderTop = Math.round(panelRect.top + Math.max(48, panelRect.height * 0.205));
  return {
    left: insideLeft,
    top: Math.max(4, Math.min(viewport.height - bh - margin, belowHeaderTop)),
    insidePanel: true,
  };
}

type StatKey = 'str' | 'agi' | 'vit' | 'ene' | 'cmd';

interface StatFieldDef {
  key: StatKey;
  labelEn: string;
  labelVi: string;
  getCurrent: (stats: CharacterStats) => number;
}

const STAT_DEFS: readonly StatFieldDef[] = [
  { key: 'str', labelEn: 'Strength (STR)', labelVi: 'Sức mạnh (STR)', getCurrent: (s) => s.strength },
  { key: 'agi', labelEn: 'Agility (AGI)', labelVi: 'Nhanh nhẹn (AGI)', getCurrent: (s) => s.agility },
  { key: 'vit', labelEn: 'Vitality (VIT)', labelVi: 'Thể lực (VIT)', getCurrent: (s) => s.vitality },
  { key: 'ene', labelEn: 'Energy (ENE)', labelVi: 'Năng lượng (ENE)', getCurrent: (s) => s.energy },
  { key: 'cmd', labelEn: 'Command (CMD)', labelVi: 'Mệnh Lệnh (CMD)', getCurrent: (s) => s.leadership },
];

function tx(en: string, vi: string): string {
  return currentLanguage() === 'vi' ? vi : en;
}

/** Interactive bulk stat-point distribution modal (Shift+A). */
export class AddStatsWindow {
  private readonly panel: HnmoPanel;
  private readonly dockBtn: HTMLButtonElement;
  private readonly draft: Record<StatKey, number> = { str: 0, agi: 0, vit: 0, ene: 0, cmd: 0 };
  private characterWindowOpen = false;
  private unsubscribeStats: (() => void) | null = null;
  private unsubscribeLang: (() => void) | null = null;
  private readonly onResize = () => { this.place(); };

  constructor(
    private readonly stats: CharacterStats,
    private readonly classIndex: number,
    private readonly send: (name: string, fields: PacketValues) => void,
    private readonly message: (text: string) => void,
  ) {
    this.panel = createHnmoPanel('hnmo-add-stats-panel', tx('Add Stats (Shift+A)', 'Cộng Điểm Tiềm Năng (Shift+A)'));
    this.dockBtn = document.createElement('button');
    this.dockBtn.type = 'button';
    this.dockBtn.id = 'hnmo-add-stats-dock-btn';
    this.dockBtn.className = 'hnmo-btn hnmo-dock';
    Object.assign(this.dockBtn.style, {
      position: 'fixed',
      left: '0px',
      right: 'auto',
      top: '12px',
      zIndex: '62',
      display: 'none',
    });
    this.dockBtn.addEventListener('click', () => this.open());
    document.body.appendChild(this.dockBtn);

    this.unsubscribeStats = this.stats.onChange(() => {
      this.updateDockButton();
      if (this.panel.isOpen()) this.render();
    });
    this.unsubscribeLang = onLanguageChange(() => {
      this.panel.setTitle(tx('Add Stats (Shift+A)', 'Cộng Điểm Tiềm Năng (Shift+A)'));
      this.updateDockButton();
      if (this.panel.isOpen()) this.render();
    });
    window.addEventListener?.('resize', this.onResize);
    this.updateDockButton();
  }

  /** Updates dock button visibility when CharacterWindow (C) opens or closes. */
  setCharacterWindowOpen(open: boolean): void {
    this.characterWindowOpen = open;
    this.updateDockButton();
  }

  /** Repositions the quick-add dock button beside or over CharacterWindow when visible. */
  place(): void {
    if (!this.characterWindowOpen || this.stats.levelUpPoints <= 0) return;
    this.repositionDockButton();
  }

  /** Opens the Add Stats modal. */
  open(): void {
    this.panel.open();
    this.render();
  }

  /** Closes the Add Stats modal. */
  close(): void {
    this.panel.close();
  }

  /** Toggles the Add Stats modal. */
  toggle(): void {
    if (this.panel.isOpen()) this.close();
    else this.open();
  }

  /** Cleans up DOM button and listeners if torn down. */
  dispose(): void {
    this.unsubscribeStats?.();
    this.unsubscribeStats = null;
    this.unsubscribeLang?.();
    this.unsubscribeLang = null;
    window.removeEventListener?.('resize', this.onResize);
    this.dockBtn.remove();
    this.panel.close();
  }

  private visibleTouchHudRects(): AddStatsRect[] {
    if (typeof document.getElementById !== 'function') return [];
    const rects: AddStatsRect[] = [];
    for (const id of ['touchBar', 'mobileMenuBtn']) {
      const el = document.getElementById(id);
      if (!el || el.hidden || el.style?.display === 'none') continue;
      const r = el.getBoundingClientRect?.();
      if (r && r.width >= 5 && r.height >= 5) rects.push(r);
    }
    return rects;
  }

  private visibleFloatingNeighbors(): AddStatsRect[] {
    const rects = visibleRmlPanelRects('.rml-character_info');
    if (typeof document.querySelectorAll !== 'function') return rects;
    for (const el of document.querySelectorAll<HTMLElement>('.hnmo-vault-pages')) {
      if (el.hidden || el.style?.display === 'none') continue;
      const cs = typeof getComputedStyle === 'function' ? getComputedStyle(el) : null;
      if (cs && (cs.display === 'none' || cs.visibility === 'hidden')) continue;
      const r = el.getBoundingClientRect?.();
      if (r && r.width >= 5 && r.height >= 5) rects.push(r);
    }
    return rects;
  }

  private repositionDockButton(): void {
    const panel = findRmlPanel('.rml-character_info');
    const rect = panel?.getBoundingClientRect?.();
    if (!rect || rect.width <= 0) return;

    Object.assign(this.dockBtn.style, {
      maxWidth: '',
      minHeight: '',
      height: '',
      lineHeight: '',
      padding: '',
      fontSize: '',
      overflow: '',
      textOverflow: '',
      whiteSpace: '',
    });
    this.dockBtn.style.removeProperty?.('--hnmo-button-side');

    const measureButton = () => {
      const btnRect = this.dockBtn.getBoundingClientRect?.();
      return {
        width: btnRect && btnRect.width > 0 ? btnRect.width : (this.dockBtn.offsetWidth || 120),
        height: btnRect && btnRect.height > 0 ? btnRect.height : (this.dockBtn.offsetHeight || 28),
      };
    };

    const neighborRects = this.visibleFloatingNeighbors();
    const hudRects = this.visibleTouchHudRects();
    let pos = computeAddStatsDockPosition({
      panelRect: rect,
      viewport: { width: window.innerWidth, height: window.innerHeight },
      buttonSize: measureButton(),
      neighborRects,
      hudRects,
    });
    if (pos.insidePanel && rect.width > 16) {
      const insideMaxW = Math.max(40, Math.floor(rect.width - 12));
      const compact = rect.width < 230;
      Object.assign(this.dockBtn.style, {
        maxWidth: `${insideMaxW}px`,
        boxSizing: 'border-box',
        overflow: 'hidden',
        textOverflow: 'ellipsis',
        whiteSpace: 'nowrap',
        ...(compact
          ? {
              minHeight: '22px',
              height: '22px',
              lineHeight: '20px',
              padding: '0 6px',
              fontSize: '10px',
            }
          : {}),
      });
      if (compact) this.dockBtn.style.setProperty?.('--hnmo-button-side', '6px');
      pos = computeAddStatsDockPosition({
        panelRect: rect,
        viewport: { width: window.innerWidth, height: window.innerHeight },
        buttonSize: measureButton(),
        neighborRects,
        hudRects,
      });
    }
    this.dockBtn.style.left = `${pos.left}px`;
    this.dockBtn.style.right = 'auto';
    this.dockBtn.style.top = `${pos.top}px`;
  }

  private updateDockButton(): void {
    const pts = this.stats.levelUpPoints;
    this.dockBtn.textContent = pts > 0
      ? tx(`+ Add Stats (${pts})`, `+ Cộng điểm (${pts})`)
      : tx('+ Add Stats', '+ Cộng điểm');
    this.dockBtn.title = tx('Open fast multi-point Add Stats window (Shift+A)', 'Mở cửa sổ cộng nhiều điểm nhanh (Shift+A)');
    this.dockBtn.style.display = this.characterWindowOpen && pts > 0 ? 'block' : 'none';
    if (this.characterWindowOpen && pts > 0) {
      this.repositionDockButton();
      requestAnimationFrame?.(() => this.repositionDockButton());
    }
  }

  private plannedTotal(): number {
    return this.draft.str + this.draft.agi + this.draft.vit + this.draft.ene + this.draft.cmd;
  }

  private visibleDefs(): readonly StatFieldDef[] {
    return this.classIndex === BaseClass.DARK_LORD
      ? STAT_DEFS
      : STAT_DEFS.filter((d) => d.key !== 'cmd');
  }

  private addDelta(key: StatKey, delta: number): void {
    const remaining = Math.max(0, this.stats.levelUpPoints - this.plannedTotal());
    const grant = Math.min(Math.max(0, delta), remaining);
    if (grant <= 0) return;
    this.draft[key] += grant;
    this.render();
  }

  private apply(): void {
    const total = this.plannedTotal();
    if (total <= 0) {
      this.message(tx('Enter at least 1 stat point to add.', 'Vui lòng nhập ít nhất 1 điểm để cộng.'));
      return;
    }
    if (total > this.stats.levelUpPoints) {
      this.message(tx('Requested points exceed available Level-Up Points.', 'Tổng điểm vượt quá điểm tiềm năng hiện có.'));
      return;
    }

    const payload = JSON.stringify({
      str: this.draft.str,
      agi: this.draft.agi,
      vit: this.draft.vit,
      ene: this.draft.ene,
      cmd: this.classIndex === BaseClass.DARK_LORD ? this.draft.cmd : 0,
    });
    this.send('HnmoRankingCommand', { Action: 1, Payload: payload });
    this.resetDraft();
  }

  private resetDraft(): void {
    this.draft.str = 0;
    this.draft.agi = 0;
    this.draft.vit = 0;
    this.draft.ene = 0;
    this.draft.cmd = 0;
    if (this.panel.isOpen()) this.render();
  }

  private render(): void {
    const body = this.panel.body;
    body.innerHTML = '';

    const available = Math.max(0, this.stats.levelUpPoints);
    const total = this.plannedTotal();
    const remaining = Math.max(0, available - total);

    const headerCard = document.createElement('div');
    headerCard.className = 'hnmo-card';
    const leftInfo = document.createElement('div');
    leftInfo.innerHTML = `<span>${tx('Available points:', 'Điểm tiềm năng hiện có:')}</span> <strong>${available.toLocaleString()}</strong> · <span class="hnmo-muted">${tx('Remaining:', 'Còn lại:')} <strong>${remaining.toLocaleString()}</strong></span>`;
    headerCard.appendChild(leftInfo);

    const clearBtn = document.createElement('button');
    clearBtn.type = 'button';
    clearBtn.className = 'hnmo-btn';
    clearBtn.textContent = tx('Reset', 'Đặt lại');
    clearBtn.addEventListener('click', () => this.resetDraft());
    headerCard.appendChild(clearBtn);
    body.appendChild(headerCard);

    for (const def of this.visibleDefs()) {
      const current = def.getCurrent(this.stats);
      const pending = this.draft[def.key];

      const row = document.createElement('div');
      row.className = 'hnmo-card';
      row.style.flexWrap = 'wrap';

      const labelBox = document.createElement('div');
      labelBox.style.minWidth = '175px';
      labelBox.innerHTML = `<div><strong>${tx(def.labelEn, def.labelVi)}</strong></div><div class="hnmo-muted">${current.toLocaleString()} → <strong class="hnmo-ok">${(current + pending).toLocaleString()}</strong></div>`;
      row.appendChild(labelBox);

      const controls = document.createElement('div');
      controls.className = 'hnmo-row';

      const input = document.createElement('input');
      input.type = 'number';
      input.min = '0';
      input.max = String(available);
      input.className = 'hnmo-input';
      input.style.width = '88px';
      input.value = String(pending);
      input.addEventListener('change', () => {
        const parsed = Math.max(0, Math.floor(Number(input.value) || 0));
        const otherTotal = this.plannedTotal() - this.draft[def.key];
        const maxForThis = Math.max(0, available - otherTotal);
        this.draft[def.key] = Math.min(parsed, maxForThis);
        this.render();
      });
      controls.appendChild(input);

      for (const step of [10, 100, 500]) {
        const btn = document.createElement('button');
        btn.type = 'button';
        btn.className = 'hnmo-btn';
        btn.textContent = `+${step}`;
        btn.disabled = remaining <= 0;
        btn.addEventListener('click', () => this.addDelta(def.key, step));
        controls.appendChild(btn);
      }

      const maxBtn = document.createElement('button');
      maxBtn.type = 'button';
      maxBtn.className = 'hnmo-btn';
      maxBtn.textContent = tx('Max', 'Tối đa');
      maxBtn.disabled = remaining <= 0;
      maxBtn.addEventListener('click', () => this.addDelta(def.key, remaining));
      controls.appendChild(maxBtn);

      row.appendChild(controls);
      body.appendChild(row);
    }

    const footer = document.createElement('div');
    footer.className = 'hnmo-row';
    footer.style.justifyContent = 'flex-end';

    const applyBtn = document.createElement('button');
    applyBtn.type = 'button';
    applyBtn.id = 'hnmo-add-stats-apply';
    applyBtn.className = 'hnmo-btn';
    applyBtn.textContent = total > 0
      ? tx(`Apply (+${total.toLocaleString()} pts)`, `Cộng ngay (+${total.toLocaleString()} điểm)`)
      : tx('Apply', 'Cộng điểm');
    applyBtn.disabled = total <= 0 || total > available;
    applyBtn.addEventListener('click', () => this.apply());
    footer.appendChild(applyBtn);

    body.appendChild(footer);
  }
}
