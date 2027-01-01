// The bottom HUD's menu window (CWindowMenu, window_menu.rml, U / #btn_window) and the
// system menu (CSysMenuWin, sys_menu.rml, System (Esc) / Escape).
import { openDocument, prepareDocument, type RmlDocument, type RmlModel } from './rml.js';
import { currentSeason } from '../dataRoot.js';
import { applyApprovedWindowLook } from './windowLook.js';
import { hudScale, nativeTextPx, typographyScale } from './nativeText.js';
import { keepTypingInside } from './guildWindows.js';
import { currentLanguage, onLanguageChange } from '../i18n.js';

interface WindowMenuRow {
  label: string;
  index: number;
}

interface WindowMenuModel extends RmlModel {
  text_px: number;
  compact: boolean;
  rows: WindowMenuRow[];
  windowmenu_select: (index: number) => void;
}

// WindowMenu.cpp kMenuLabels (in order 0..5).
const MENU_LABELS = [
  'System (Esc)',
  'Help (F1)',
  'Guild (G)',
  'Move (M)',
  'Map (Tab)',
  'Gens Info (B)',
] as const;

export interface WindowMenuOptions {
  click?: () => void;
  onToggle?: (open: boolean) => void;
  onSystem: () => void;
  onHelp: () => void;
  onGuild: () => void;
  onMove: () => void;
  onMap: () => void;
  onGens: () => void;
}

/** CWindowMenu (window_menu.rml), opened by #btn_window on the bottom HUD or by U. */
export class WindowMenu {
  private doc: RmlDocument | null = null;
  private opening: Promise<void> | null = null;
  private readonly model: WindowMenuModel;
  private readonly onResize = () => this.place();
  private readonly onKeyDown = (event: KeyboardEvent) => {
    if (event.key === 'Escape' && this.isOpen) {
      this.close();
      this.options.click?.();
    }
  };

  constructor(private readonly options: WindowMenuOptions) {
    this.model = {
      text_px: nativeTextPx(),
      compact: false,
      rows: MENU_LABELS.map((label, index) => ({ label, index })),
      windowmenu_select: (index) => this.select(index),
    };
    prepareDocument('window_menu').catch((error: unknown) => console.warn('Interface', error));
    window.addEventListener('resize', this.onResize);
    window.addEventListener('keydown', this.onKeyDown);
  }

  private showGens = true;

  setShowGens(show: boolean): void {
    if (this.showGens === show) return;
    this.showGens = show;
    const labels = show ? MENU_LABELS : MENU_LABELS.slice(0, 5);
    this.model.compact = !show;
    this.model.rows = labels.map((label, index) => ({ label, index }));
    this.doc?.update();
  }

  get isOpen(): boolean {
    return this.doc !== null;
  }

  async toggle(): Promise<void> {
    this.options.click?.();
    if (this.isOpen) this.close();
    else await this.open();
  }

  async open(): Promise<void> {
    if (this.doc) return;
    this.opening ??= this.load().finally(() => { this.opening = null; });
    await this.opening;
  }

  close(): void {
    if (!this.doc) return;
    this.doc.close();
    this.doc = null;
    this.options.onToggle?.(false);
  }

  private async load(): Promise<void> {
    this.model.text_px = nativeTextPx();
    const doc = await openDocument('window_menu', this.model, { parent: document.body, scale: hudScale() });
    if (this.doc) { doc.close(); return; }
    this.doc = doc;
    applyApprovedWindowLook(doc, 'menu', currentSeason());
    Object.assign(doc.host.style, {
      position: 'fixed', left: '0', top: '0', width: '100%', height: '100%', pointerEvents: 'none', zIndex: '80',
    });
    const panel = doc.$('#panel');
    if (panel) {
      panel.style.pointerEvents = 'auto';
      panel.addEventListener('pointerdown', (event) => event.stopPropagation());
    }
    for (const row of doc.root.querySelectorAll('.menu-row')) {
      (row as HTMLElement).style.pointerEvents = 'auto';
    }
    this.place();
    this.options.onToggle?.(true);
  }

  private place(): void {
    if (!this.doc) return;
    const scale = hudScale();
    this.doc.setScale(scale);
    this.model.text_px = nativeTextPx();
    Object.assign(this.doc.root.style, {
      width: `${window.innerWidth}px`, height: `${window.innerHeight}px`, pointerEvents: 'none',
    });
    this.doc.root.style.setProperty('--hud-scale', String(scale));
    this.doc.root.style.setProperty('--board-scale', '1');
    this.doc.update();
    const fitLabels = () => {
      if (!this.doc) return;
      const basePx = nativeTextPx();
      for (const label of this.doc.root.querySelectorAll('.menu-label')) {
        const el = label as HTMLElement;
        const row = el.closest('.menu-row') as HTMLElement | null;
        if (!row) continue;
        el.style.fontSize = `${basePx}px`;
        const avail = Math.max(24, row.getBoundingClientRect().width - 14);
        const range = typeof document.createRange === 'function' ? document.createRange() : null;
        if (range) range.selectNodeContents(el);
        const measured = range ? range.getBoundingClientRect().width : el.scrollWidth;
        const used = Math.max(el.scrollWidth, measured);
        if (used > avail) {
          const nextPx = Math.max(8, Math.floor((basePx * avail) / used * 10) / 10);
          el.style.fontSize = `${nextPx}px`;
        }
      }
    };
    fitLabels();
    if (typeof requestAnimationFrame === 'function') requestAnimationFrame(fitLabels);
    const panel = this.doc.$('#panel');
    if (panel) {
      panel.style.transform = '';
      const rect = panel.getBoundingClientRect();
      const maxRight = window.innerWidth - 4;
      if (rect.width > 0 && rect.right > maxRight) {
        panel.style.transform = `translateX(${Math.round((maxRight - rect.right) / scale)}px)`;
      }
    }
  }

  private select(index: number): void {
    this.options.click?.();
    this.close();
    switch (index) {
      case 0: this.options.onSystem(); break;
      case 1: this.options.onHelp(); break;
      case 2: this.options.onGuild(); break;
      case 3: this.options.onMove(); break;
      case 4: this.options.onMap(); break;
      case 5: if (this.showGens) this.options.onGens(); break;
      default:
    }
  }
}

interface SysMenuModel extends RmlModel {
  select_server_hidden: boolean;
  system_menu_label: string;
  exit_game_label: string;
  select_server_label: string;
  option_label: string;
  close_label: string;
  sysmenu_exit_game_click: () => void;
  sysmenu_select_server_click: () => void;
  sysmenu_option_click: () => void;
  sysmenu_close_click: () => void;
}

export interface SysMenuOptions {
  click?: () => void;
  onExitGame: () => void;
  onSelectServer?: () => void;
  onSwitchCharacter?: () => void;
  onOptions: () => void;
  onToggleLanguage?: () => void;
  onReportBug?: () => void;
  onEventInventory?: () => void;
  isEventInventoryAvailable?: () => boolean;
}

/** CSysMenuWin (sys_menu.rml), opened from WindowMenu's "System (Esc)" or by pressing Escape when no other window is open. */
export class SysMenu {
  private doc: RmlDocument | null = null;
  private opening: Promise<void> | null = null;
  private readonly model: SysMenuModel;
  private readonly onResize = () => this.place();
  private stopLanguageListener: (() => void) | null = null;

  constructor(private readonly options: SysMenuOptions) {
    const vi = currentLanguage() === 'vi';
    this.model = {
      select_server_hidden: !options.onSelectServer,
      system_menu_label: vi ? 'Hệ thống' : 'System',
      exit_game_label: vi ? 'Thoát game' : 'Exit Game',
      select_server_label: vi ? 'Đổi server' : 'Select Server',
      option_label: vi ? 'Cài đặt' : 'Options',
      close_label: vi ? 'Đóng' : 'Close',
      sysmenu_exit_game_click: () => { this.options.click?.(); this.close(); this.options.onExitGame(); },
      sysmenu_select_server_click: () => { this.options.click?.(); this.close(); this.options.onSelectServer?.(); },
      sysmenu_option_click: () => { this.options.click?.(); this.close(); this.options.onOptions(); },
      sysmenu_close_click: () => { this.options.click?.(); this.close(); },
    };
    prepareDocument('sys_menu').catch((error: unknown) => console.warn('Interface', error));
    window.addEventListener('resize', this.onResize);
  }

  private syncLabels(): void {
    const vi = currentLanguage() === 'vi';
    this.model.system_menu_label = vi ? 'Hệ thống' : 'System';
    this.model.exit_game_label = vi ? 'Thoát game' : 'Exit Game';
    this.model.select_server_label = vi ? 'Đổi server' : 'Select Server';
    this.model.option_label = vi ? 'Cài đặt' : 'Options';
    this.model.close_label = vi ? 'Đóng' : 'Close';
    const doc = this.doc;
    if (doc) {
      const sw = doc.$('#btn_switch_character');
      if (sw) sw.textContent = vi ? 'Đổi nhân vật' : 'Switch Character';
      const lang = doc.$('#btn_language');
      if (lang) lang.textContent = vi ? 'Ngôn ngữ: VN' : 'Language: EN';
      const bug = doc.$('#btn_report_bug');
      if (bug) bug.textContent = vi ? 'Báo lỗi' : 'Report a Bug';
    }
    doc?.update();
  }

  private showGens = true;

  setShowGens(show: boolean): void {
    if (this.showGens === show) return;
    this.showGens = show;
    const labels = show ? MENU_LABELS : MENU_LABELS.slice(0, 5);
    this.model.compact = !show;
    this.model.rows = labels.map((label, index) => ({ label, index }));
    this.doc?.update();
  }

  get isOpen(): boolean {
    return this.doc !== null;
  }

  async toggle(): Promise<void> {
    this.options.click?.();
    if (this.isOpen) this.close();
    else await this.open();
  }

  async open(): Promise<void> {
    if (this.doc) return;
    this.opening ??= this.load().finally(() => { this.opening = null; });
    await this.opening;
  }

  close(): void {
    this.stopLanguageListener?.();
    this.stopLanguageListener = null;
    if (!this.doc) return;
    this.doc.close();
    this.doc = null;
  }

  destroy(): void {
    this.close();
    window.removeEventListener('resize', this.onResize);
  }

  private async load(): Promise<void> {
    const doc = await openDocument('sys_menu', this.model, { parent: document.body });
    if (this.doc) { doc.close(); return; }
    this.doc = doc;
    applyApprovedWindowLook(doc, 'menu', currentSeason());
    this.stopLanguageListener?.();
    this.stopLanguageListener = onLanguageChange(() => this.syncLabels());
    Object.assign(doc.host.style, {
      position: 'fixed', left: '0', top: '0', width: '100%', height: '100%', pointerEvents: 'none', zIndex: '92',
    });
    const backdrop = doc.$('#backdrop');
    if (backdrop) {
      backdrop.style.pointerEvents = 'auto';
      backdrop.addEventListener('pointerdown', (event) => event.stopPropagation());
    }
    const panel = doc.$('#panel');
    if (panel) {
      panel.style.pointerEvents = 'auto';
      panel.addEventListener('pointerdown', (event) => event.stopPropagation());
      this.appendExtraButtons(panel);
    }
    keepTypingInside(doc.host);
    this.syncLabels();
    this.place();
  }

  /** Appends Switch Character, Language (EN/VN), and Report a Bug using the exact native .btn rows inside sys_menu. */
  private appendExtraButtons(panel: HTMLElement): void {
    const extras: { id: string; label: string; onClick: () => void; closeFirst?: boolean }[] = [];
    const vi = currentLanguage() === 'vi';
    if (this.options.onSwitchCharacter) {
      extras.push({ id: 'btn_switch_character', label: vi ? 'Đổi nhân vật' : 'Switch Character', onClick: () => this.options.onSwitchCharacter?.(), closeFirst: true });
    }
    if (this.options.onEventInventory && this.options.isEventInventoryAvailable?.()) {
      extras.push({ id: 'btn_event_inventory', label: vi ? 'Túi đồ sự kiện' : 'Event Inventory', onClick: () => this.options.onEventInventory?.(), closeFirst: true });
    }
    if (this.options.onToggleLanguage) {
      extras.push({ id: 'btn_language', label: vi ? 'Ngôn ngữ: VN' : 'Language: EN', onClick: () => this.options.onToggleLanguage?.(), closeFirst: false });
    }
    if (this.options.onReportBug) {
      extras.push({ id: 'btn_report_bug', label: vi ? 'Báo lỗi' : 'Report a Bug', onClick: () => this.options.onReportBug?.(), closeFirst: true });
    }
    if (extras.length === 0) return;

    const btnExit = panel.querySelector<HTMLElement>('#btn_exit_game');
    const btnServer = panel.querySelector<HTMLElement>('#btn_select_server');
    const btnOption = panel.querySelector<HTMLElement>('#btn_option');
    const btnClose = panel.querySelector<HTMLElement>('#btn_close');
    const topCap = panel.querySelector<HTMLElement>('.panel-cap-top');
    const isClassic = !!topCap && getComputedStyle(topCap).display === 'none';
    const ordered: HTMLElement[] = [];
    const push = (el: HTMLElement | null) => {
      if (!el || el.classList.contains('hidden')) return;
      ordered.push(el);
    };
    const makeBtn = (item: { id: string; label: string; onClick: () => void; closeFirst?: boolean }) => {
      const el = document.createElement('div');
      el.id = item.id;
      el.className = 'btn text-fit';
      el.textContent = item.label;
      el.addEventListener('click', () => { this.options.click?.(); if (item.closeFirst) this.close(); item.onClick(); });
      panel.append(el);
      push(el);
    };
    push(btnExit);
    push(btnServer);
    for (const item of extras) {
      if (item.id === 'btn_switch_character') makeBtn(item);
    }
    push(btnOption);
    for (const item of extras) {
      if (item.id !== 'btn_switch_character') makeBtn(item);
    }
    push(btnClose);
    if (isClassic) {
      const framed = panel.classList.contains('hnmo-approved-panel');
      const padX = framed ? 18 : 0;
      const padY = framed ? 20 : 0;
      if (framed) {
        panel.style.width = 'calc(156 * var(--px))';
        panel.style.marginLeft = 'calc(-78 * var(--px))';
      }
      ordered.forEach((el, i) => {
        el.style.left = `calc(${padX} * var(--px))`;
        el.style.width = 'calc(120 * var(--px))';
        el.style.top = `calc(${padY + i * 30} * var(--px))`;
        el.style.bottom = 'auto';
      });
      panel.style.height = `calc(${padY * 2 + (ordered.length - 1) * 30 + 22} * var(--px))`;
    } else {
      let topRem = 33;
      for (const el of ordered) {
        el.style.left = 'calc(42 * var(--rml-rem))';
        el.style.top = `calc(${topRem} * var(--rml-rem))`;
        el.style.bottom = 'auto';
        topRem += 34;
      }
      panel.style.height = `calc(${topRem + 18} * var(--rml-rem))`;
    }
  }

  private place(): void {
    if (!this.doc) return;
    // scene-window-scale sets 1rem = 1 original px * typographyScale(); labels stay at nativeTextPx().
    const rem = `${typographyScale().toFixed(3)}px`;
    this.doc.setScale(1);
    this.doc.root.style.setProperty('--rml-rem', rem);
    const panel = this.doc.$('#panel');
    if (panel) {
      panel.style.setProperty('--rml-rem', rem);
      panel.style.fontSize = `${nativeTextPx()}px`;
    }
    this.doc.update();
  }
}
