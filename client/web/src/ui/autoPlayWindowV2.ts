// Approved HNMO 1.1.0 Auto Play Window (game-pictures/ui-110-autoplay-approved/auto2.html).
// This is the ONLY self-drawn window allowed by the owner. All other windows keep native MU art.
// Uses existing AutoPlayConfig + AutoPlayExtras actions (no duplicate action layer).

import type { AutoPlayConfig } from '../game/autoPlayConfig.js';
import type { AutoPlayExtrasSettings, UltimateAutoPlayPolicy } from '../game/autoPlayExtras.js';
import type { SeasonKey } from '../dataRoot.js';

export type AutoPlayV2Locale = 'en' | 'vi';
export type AutoPlayV2TabId = 'combat' | 'recovery' | 'pickup' | 'advanced' | 'presets';
export type AutoPlayV2PaletteKey = 's6' | 's9' | 'classic';

export interface AutoPlayV2Palette {
  key: AutoPlayV2PaletteKey;
  edge: string;
  edge2: string;
  ink: string;
  dim: string;
  acc: string;
  fill: string;
  fill2: string;
  head1: string;
  head2: string;
  on: string;
}

/** Exact owner-approved palettes from game-pictures/ui-110-windows-approved/auto-play.html. */
export const AUTO_PLAY_V2_PALETTES: Record<AutoPlayV2PaletteKey, AutoPlayV2Palette> = {
  s6: {
    key: 's6',
    edge: '#8d9397',
    edge2: '#3a3f42',
    ink: '#eef0f1',
    dim: '#e2e5e7',
    acc: '#6db7ee',
    fill: '#15171a',
    fill2: '#1f2326',
    head1: '#33475a',
    head2: '#141d26',
    on: '#2f6390',
  },
  s9: {
    key: 's9',
    edge: '#8a6538',
    edge2: '#3d2817',
    ink: '#ffffff',
    dim: '#e2e5e7',
    acc: '#ff7a4a',
    fill: '#15100d',
    fill2: '#211812',
    head1: '#6e1a12',
    head2: '#320b08',
    on: '#a8391b',
  },
  classic: {
    key: 'classic',
    edge: '#a48b5c',
    edge2: '#4a3d26',
    ink: '#ffffff',
    dim: '#e6e9ea',
    acc: '#d9543f',
    fill: '#141210',
    fill2: '#26221e',
    head1: '#5b2320',
    head2: '#240a08',
    on: '#a02a1e',
  },
};

/** Arena follows the season its client uses; unknown values default to s6. */
export function resolveAutoPlayPalette(season: SeasonKey | 'arena' | string | undefined): AutoPlayV2Palette {
  if (season === 's9') return AUTO_PLAY_V2_PALETTES.s9;
  if (season === 'classic') return AUTO_PLAY_V2_PALETTES.classic;
  return AUTO_PLAY_V2_PALETTES.s6;
}

/** Returns true only when the server policy opens the Advanced tab for this host. */
export function isAdvancedTabOpen(policy: UltimateAutoPlayPolicy | null | undefined): boolean {
  if (!policy || !policy.enabled) return false;
  const f = policy.features;
  return Boolean(
    f.extrasTown?.allowed
    || f.manaSdPotions?.allowed
    || f.jewelDeposit?.allowed
    || f.survival?.allowed
    || f.bossFocus?.allowed
    || f.patrol?.allowed,
  );
}

export interface AutoPlayV2TabDef {
  id: AutoPlayV2TabId;
  label: string;
}

export function getAutoPlayV2Labels(locale: AutoPlayV2Locale) {
  if (locale === 'vi') {
    return {
      title: 'Tự động chơi',
      running: 'Đang chạy',
      stopped: 'Đang tắt',
      start: 'Chạy',
      stop: 'Dừng',
      close: 'Đóng',
      reset: 'Đặt lại',
      save: 'Lưu',
      footerNote: 'Áp dụng cho nhân vật này',
      tabs: {
        combat: 'Chiến đấu',
        recovery: 'Hồi phục',
        pickup: 'Nhặt đồ',
        advanced: 'Nâng cao',
        presets: 'Mẫu lưu',
      } as Record<AutoPlayV2TabId, string>,
      combat: {
        skillsHeading: 'Kỹ năng',
        slotMain: 'Đánh chính',
        slotSkill1: 'Kỹ năng 1',
        slotSkill2: 'Kỹ năng 2',
        slotBuff: 'Hỗ trợ',
        autoPickBest: 'Tự chọn kỹ năng tốt nhất',
        rangeHeading: 'Phạm vi',
        huntingRange: 'Đánh trong tầm',
        tilesUnit: 'ô',
        returnHome: 'Về lại chỗ cũ',
        returnHomeSub: (sec: number) => `Quay về sau ${sec} giây rời vị trí`,
        longRangeCounter: 'Đánh trả quái tầm xa',
        usePet: 'Dùng thú cưng',
        usePetSub: 'Tự đánh cùng chủ',
        attackBackPlayer: 'Tự vệ khi bị người chơi đánh',
      },
    };
  }
  return {
    title: 'Auto Play',
    running: 'Running',
    stopped: 'Stopped',
    start: 'Start',
    stop: 'Stop',
    close: 'Close',
    reset: 'Reset',
    save: 'Save',
    footerNote: 'Applies to this character',
    tabs: {
      combat: 'Combat',
      recovery: 'Recovery',
      pickup: 'Pick up',
      advanced: 'Advanced',
      presets: 'Saved sets',
    } as Record<AutoPlayV2TabId, string>,
    combat: {
      skillsHeading: 'Skills',
      slotMain: 'Main',
      slotSkill1: 'Skill 1',
      slotSkill2: 'Skill 2',
      slotBuff: 'Buff',
      autoPickBest: 'Auto-pick best skill',
      rangeHeading: 'Range',
      huntingRange: 'Hunting range',
      tilesUnit: 'tiles',
      returnHome: 'Return to spot',
      returnHomeSub: (sec: number) => `Return after ${sec} seconds away`,
      longRangeCounter: 'Counter ranged monsters',
      usePet: 'Use pet',
      usePetSub: 'Attacks together with owner',
      attackBackPlayer: 'Defend against players',
    },
  };
}

export function visibleTabs(
  locale: AutoPlayV2Locale,
  policy: UltimateAutoPlayPolicy | null | undefined,
): AutoPlayV2TabDef[] {
  const L = getAutoPlayV2Labels(locale);
  const tabs: AutoPlayV2TabDef[] = [
    { id: 'combat', label: L.tabs.combat },
    { id: 'recovery', label: L.tabs.recovery },
    { id: 'pickup', label: L.tabs.pickup },
  ];
  if (isAdvancedTabOpen(policy)) {
    tabs.push({ id: 'advanced', label: L.tabs.advanced });
  }
  tabs.push({ id: 'presets', label: L.tabs.presets });
  return tabs;
}

export interface AutoPlayV2CombatSkillSlot {
  slotIndex: number; // 0 = Main, 1 = Skill 1, 2 = Skill 2, 3 = Buff
  label: string;
  skillId: number;
  iconUrl: string | null;
}

export interface AutoPlayWindowV2Options {
  parent?: HTMLElement;
  locale: () => AutoPlayV2Locale;
  season: () => SeasonKey | 'arena';
  policy: () => UltimateAutoPlayPolicy | null;
  running: () => boolean;
  elapsedText: () => string;
  config: () => AutoPlayConfig;
  extras: () => AutoPlayExtrasSettings;
  skillSlots: () => AutoPlayV2CombatSkillSlot[];
  showPetOption?: () => boolean;
  canAutoPickSkills?: () => boolean;
  onToggleRun: () => void;
  onPickSkillSlot?: (slotIndex: number) => void;
  onAutoPickBestSkills?: () => void;
  onReset: () => void;
  onSave: () => void;
  onClose?: () => void;
  onConfigChange?: (patch: Partial<AutoPlayConfig>) => void;
  onExtrasChange?: (patch: Partial<AutoPlayExtrasSettings>) => void;
}

const STYLE_ID = 'hnmo-autoplay-v2-style';

export const AUTO_PLAY_V2_CSS = `
.ap2-win {
  position: fixed;
  width: 560px;
  max-width: calc(100vw - 16px);
  max-height: calc(100vh - 24px);
  display: flex;
  flex-direction: column;
  top: 120px;
  left: 50%;
  transform: translateX(-50%);
  z-index: 60;
  padding: 7px;
  font-family: "Segoe UI", -apple-system, BlinkMacSystemFont, Tahoma, sans-serif;
  color: #fff;
  background: linear-gradient(color-mix(in srgb, var(--ap2-fill2), transparent 4%), color-mix(in srgb, var(--ap2-fill), transparent 4%) 40%);
  border: 4px solid var(--ap2-edge);
  border-image: linear-gradient(135deg, #fff, var(--ap2-edge) 20%, var(--ap2-edge2) 45%, var(--ap2-edge) 62%, var(--ap2-edge2)) 1;
  outline: 4px solid #0a0908;
  box-shadow: inset 0 0 0 5px #0a0908, inset 0 0 0 6px var(--ap2-edge2), 0 18px 50px #000a;
  box-sizing: border-box;
}
.ap2-win * { box-sizing: border-box; }
.ap2-hd {
  height: 54px;
  padding: 0 8px 0 18px;
  gap: 12px;
  display: flex;
  align-items: center;
  background: linear-gradient(var(--ap2-head1), var(--ap2-head2));
  border-bottom: 1px solid var(--ap2-edge);
  cursor: move;
  user-select: none;
  flex: none;
}
.ap2-hd h1 {
  margin: 0 auto 0 0;
  font: 700 28px/1.1 "Palatino Linotype", Georgia, serif;
  color: #fff;
  -webkit-text-stroke: 4px #000;
  paint-order: stroke fill;
  text-shadow: none;
}
.ap2-run { display: flex; align-items: center; gap: 8px; color: #fff; font-weight: 600; font-size: 17px; white-space: nowrap; }
.ap2-run b { color: #9df08a; font-weight: 700; font-variant-numeric: tabular-nums; }
.ap2-btn {
  height: 38px; padding: 0 18px; display: inline-flex; align-items: center; justify-content: center;
  font-weight: 700; font-size: 17px; border: 1px solid var(--ap2-edge);
  background: linear-gradient(var(--ap2-fill2), #0c0b0a); color: #fff; cursor: pointer; white-space: nowrap;
}
.ap2-btn.primary {
  background: linear-gradient(color-mix(in srgb, var(--ap2-on), #fff 18%), var(--ap2-on));
  border-color: rgba(255, 255, 255, 0.53);
}
.ap2-close {
  width: 36px; height: 36px; display: grid; place-items: center;
  font-size: 24px; font-weight: 700; color: #fff; background: transparent; border: 0; cursor: pointer;
}
.ap2-tabs {
  display: flex; border-bottom: 1px solid var(--ap2-edge); background: rgba(0, 0, 0, 0.38); flex: none;
}
.ap2-tab {
  flex: 1; height: 46px; padding: 0 6px; display: flex; align-items: center; justify-content: center;
  font-size: 17px; font-weight: 600; color: #eef0f1; background: transparent;
  border: 0; border-bottom: 4px solid transparent; cursor: pointer; white-space: nowrap;
}
.ap2-tab.on {
  color: #fff; font-weight: 800;
  background: linear-gradient(transparent, color-mix(in srgb, var(--ap2-on), transparent 35%));
  border-bottom-color: var(--ap2-acc);
}
.ap2-pg { padding: 14px 20px 10px; overflow-y: auto; flex: 1; min-height: 0; }
.ap2-pg h2 { margin: 0 0 8px; font-size: 19px; font-weight: 800; color: #fff; border-left: 4px solid var(--ap2-acc); padding-left: 9px; line-height: 22px; }
.ap2-sk { display: flex; align-items: flex-start; justify-content: space-between; gap: 8px; margin-bottom: 12px; }
.ap2-sk-item { flex: 1; text-align: center; font-size: 16px; font-weight: 600; color: #fff; background: transparent; border: 0; cursor: pointer; padding: 0; }
.ap2-sk-box {
  display: grid; place-items: center; width: 64px; height: 64px; margin: 0 auto 7px;
  border: 2px solid var(--ap2-edge); background: #0b0a09; box-shadow: inset 0 0 14px #000;
  color: #fff; font-size: 32px; font-weight: 400; overflow: hidden;
}
.ap2-sk-box img { width: 100%; height: 100%; object-fit: cover; display: block; }
.ap2-hr { border: 0; border-top: 1px solid var(--ap2-edge); margin: 11px 0; }
.ap2-row { display: flex; align-items: center; min-height: 48px; gap: 14px; font-size: 19px; font-weight: 650; color: #fff; }
.ap2-row .ap2-l { flex: 1; min-width: 0; }
.ap2-row small { display: block; font-size: 15.5px; font-weight: 500; color: #e2e5e7; line-height: 19px; margin-top: 2px; }
.ap2-sw {
  width: 58px; height: 30px; border-radius: 15px; background: #2a2622; border: 1px solid #8c8274;
  position: relative; flex: none; cursor: pointer; padding: 0;
}
.ap2-sw::after {
  content: ""; position: absolute; left: 3px; top: 3px; width: 22px; height: 22px; border-radius: 50%; background: #c9c1b4;
  transition: left 0.12s ease;
}
.ap2-sw.on { background: var(--ap2-on); border-color: var(--ap2-acc); }
.ap2-sw.on::after { left: 31px; background: #fff; }
.ap2-st { display: flex; align-items: center; border: 1px solid var(--ap2-edge2); background: #0b0a09; height: 38px; flex: none; }
.ap2-st button {
  width: 38px; height: 100%; border: 0; background: transparent; color: #fff;
  font-size: 22px; font-weight: 800; cursor: pointer; padding: 0;
}
.ap2-st span { min-width: 78px; text-align: center; font-size: 19px; font-weight: 800; color: #fff; font-variant-numeric: tabular-nums; }
.ap2-ft {
  height: 60px; border-top: 1px solid var(--ap2-edge); padding: 0 14px 0 20px;
  display: flex; align-items: center; justify-content: flex-end; gap: 14px; flex: none;
}
.ap2-ft p { margin: 0 auto 0 0; color: #e2e5e7; font-size: 16px; }
@media (orientation: landscape) and (max-height: 500px) {
  .ap2-win { top: 8px; width: min(760px, calc(100vw - 16px)); max-height: calc(100vh - 16px); }
  .ap2-hd { height: 42px; }
  .ap2-hd h1 { font-size: 22px; -webkit-text-stroke: 3px #000; }
  .ap2-tab { height: 36px; font-size: 15px; }
  .ap2-pg { padding: 8px 14px; }
  .ap2-combat-grid { display: grid; grid-template-columns: 1fr 1fr; gap: 14px; align-items: start; }
  .ap2-combat-grid .ap2-hr { display: none; }
  .ap2-sk-item { font-size: 13.5px; white-space: nowrap; }
  .ap2-sk-box { width: 52px; height: 52px; }
  .ap2-row { min-height: 36px; font-size: 15.5px; }
  .ap2-row small { font-size: 13px; line-height: 15px; }
  .ap2-ft { height: 46px; }
}
`;

function ensureStyles(): void {
  if (document.getElementById(STYLE_ID)) return;
  const style = document.createElement('style');
  style.id = STYLE_ID;
  style.textContent = AUTO_PLAY_V2_CSS;
  document.head.append(style);
}

function esc(value: string): string {
  return value.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;').replaceAll('"', '&quot;');
}

export class AutoPlayWindowV2 {
  private el: HTMLDivElement | null = null;
  private activeTab: AutoPlayV2TabId = 'combat';
  private dragOffset: { x: number; y: number } | null = null;

  constructor(private readonly opts: AutoPlayWindowV2Options) {}

  get isOpen(): boolean { return this.el !== null; }

  open(tab?: AutoPlayV2TabId): void {
    if (tab) this.activeTab = tab;
    ensureStyles();
    if (!this.el) {
      this.el = document.createElement('div');
      this.el.className = 'ap2-win';
      this.el.setAttribute('role', 'dialog');
      (this.opts.parent ?? document.body).append(this.el);
      this.attachDrag();
    }
    this.render();
  }

  close(): void {
    this.el?.remove();
    this.el = null;
    this.opts.onClose?.();
  }

  setTab(tab: AutoPlayV2TabId): void {
    this.activeTab = tab;
    if (this.el) this.render();
  }

  render(): void {
    if (!this.el) return;
    const locale = this.opts.locale();
    const L = getAutoPlayV2Labels(locale);
    const pal = resolveAutoPlayPalette(this.opts.season());
    const tabs = visibleTabs(locale, this.opts.policy());
    if (!tabs.some((t) => t.id === this.activeTab)) this.activeTab = 'combat';

    this.el.dataset.seasonPalette = pal.key;
    this.el.style.setProperty('--ap2-edge', pal.edge);
    this.el.style.setProperty('--ap2-edge2', pal.edge2);
    this.el.style.setProperty('--ap2-ink', pal.ink);
    this.el.style.setProperty('--ap2-dim', pal.dim);
    this.el.style.setProperty('--ap2-acc', pal.acc);
    this.el.style.setProperty('--ap2-fill', pal.fill);
    this.el.style.setProperty('--ap2-fill2', pal.fill2);
    this.el.style.setProperty('--ap2-head1', pal.head1);
    this.el.style.setProperty('--ap2-head2', pal.head2);
    this.el.style.setProperty('--ap2-on', pal.on);

    const running = this.opts.running();
    const cfg = this.opts.config();
    const slots = this.opts.skillSlots();
    const showPet = this.opts.showPetOption?.() ?? false;
    const canAutoPick = this.opts.canAutoPickSkills?.() ?? Boolean(this.opts.onAutoPickBestSkills);

    const tabBar = tabs
      .map((t) => `<button type="button" class="ap2-tab ${t.id === this.activeTab ? 'on' : ''}" data-tab="${t.id}">${esc(t.label)}</button>`)
      .join('');

    const range = Math.max(1, Math.min(6, cfg.huntingRange || 6));
    const returnSeconds = Math.max(1, cfg.maxSecondsAway || 10);

    const combatBody = `
      <div class="ap2-combat-grid">
        <div>
          <h2>${esc(L.combat.skillsHeading)}</h2>
          <div class="ap2-sk">
            ${slots.slice(0, 4).map((slot) => `
              <button type="button" class="ap2-sk-item" data-skill-slot="${slot.slotIndex}">
                <span class="ap2-sk-box">${slot.iconUrl ? `<img src="${esc(slot.iconUrl)}" alt="">` : '+'}</span>
                ${esc(slot.label)}
              </button>
            `).join('')}
          </div>
          ${canAutoPick ? `<button type="button" class="ap2-btn" id="ap2-autopick" style="margin-top:8px;">${esc(L.combat.autoPickBest)}</button>` : ''}
        </div>
        <div>
          <hr class="ap2-hr">
          <h2>${esc(L.combat.rangeHeading)}</h2>
          <div class="ap2-row">
            <div class="ap2-l">${esc(L.combat.huntingRange)}</div>
            <div class="ap2-st">
              <button type="button" id="ap2-range-dec" aria-label="-">−</button>
              <span>${range} ${esc(L.combat.tilesUnit)}</span>
              <button type="button" id="ap2-range-inc" aria-label="+">+</button>
            </div>
          </div>
          <div class="ap2-row">
            <div class="ap2-l">${esc(L.combat.returnHome)}<small>${esc(L.combat.returnHomeSub(returnSeconds))}</small></div>
            <button type="button" class="ap2-sw ${cfg.returnToOriginalPosition ? 'on' : ''}" id="ap2-sw-home" role="switch" aria-checked="${cfg.returnToOriginalPosition}"></button>
          </div>
          <div class="ap2-row">
            <div class="ap2-l">${esc(L.combat.longRangeCounter)}</div>
            <button type="button" class="ap2-sw ${cfg.longRangeCounterAttack ? 'on' : ''}" id="ap2-sw-counter" role="switch" aria-checked="${cfg.longRangeCounterAttack}"></button>
          </div>
          <div class="ap2-row">
            <div class="ap2-l">${esc(L.combat.attackBackPlayer)}</div>
            <button type="button" class="ap2-sw ${cfg.useSelfDefense ? 'on' : ''}" id="ap2-sw-defense" role="switch" aria-checked="${cfg.useSelfDefense}"></button>
          </div>
          ${showPet ? `
          <hr class="ap2-hr">
          <div class="ap2-row">
            <div class="ap2-l">${esc(L.combat.usePet)}<small>${esc(L.combat.usePetSub)}</small></div>
            <button type="button" class="ap2-sw ${cfg.useDarkRaven ? 'on' : ''}" id="ap2-sw-pet" role="switch" aria-checked="${cfg.useDarkRaven}"></button>
          </div>` : ''}
        </div>
      </div>
    `;

    this.el.innerHTML = `
      <div class="ap2-hd" id="ap2-drag-handle">
        <h1>${esc(L.title)}</h1>
        <div class="ap2-run">${running ? `<b>${esc(L.running)} ${esc(this.opts.elapsedText())}</b>` : esc(L.stopped)}</div>
        <button type="button" class="ap2-btn primary" id="ap2-run-btn">${esc(running ? L.stop : L.start)}</button>
        <button type="button" class="ap2-close" id="ap2-close-btn" aria-label="${esc(L.close)}">×</button>
      </div>
      <div class="ap2-tabs">${tabBar}</div>
      <div class="ap2-pg">${this.activeTab === 'combat' ? combatBody : `<p style="color:#d9cfbd;font-size:17px;">${esc(L.tabs[this.activeTab])}</p>`}</div>
      <div class="ap2-ft">
        <p>${esc(L.footerNote)}</p>
        <button type="button" class="ap2-btn" id="ap2-reset-btn">${esc(L.reset)}</button>
        <button type="button" class="ap2-btn primary" id="ap2-save-btn">${esc(L.save)}</button>
      </div>
    `;

    this.el.querySelector('#ap2-run-btn')?.addEventListener('click', () => { this.opts.onToggleRun(); this.render(); });
    this.el.querySelector('#ap2-close-btn')?.addEventListener('click', () => this.close());
    this.el.querySelector('#ap2-reset-btn')?.addEventListener('click', () => { this.opts.onReset(); this.render(); });
    this.el.querySelector('#ap2-save-btn')?.addEventListener('click', () => this.opts.onSave());
    this.el.querySelector('#ap2-autopick')?.addEventListener('click', () => { this.opts.onAutoPickBestSkills?.(); this.render(); });
    this.el.querySelector('#ap2-range-dec')?.addEventListener('click', () => {
      this.opts.onConfigChange?.({ huntingRange: Math.max(1, range - 1) });
      this.render();
    });
    this.el.querySelector('#ap2-range-inc')?.addEventListener('click', () => {
      this.opts.onConfigChange?.({ huntingRange: Math.min(6, range + 1) });
      this.render();
    });
    this.el.querySelector('#ap2-sw-home')?.addEventListener('click', () => {
      this.opts.onConfigChange?.({ returnToOriginalPosition: !cfg.returnToOriginalPosition });
      this.render();
    });
    this.el.querySelector('#ap2-sw-counter')?.addEventListener('click', () => {
      this.opts.onConfigChange?.({ longRangeCounterAttack: !cfg.longRangeCounterAttack });
      this.render();
    });
    this.el.querySelector('#ap2-sw-defense')?.addEventListener('click', () => {
      this.opts.onConfigChange?.({ useSelfDefense: !cfg.useSelfDefense });
      this.render();
    });
    this.el.querySelector('#ap2-sw-pet')?.addEventListener('click', () => {
      this.opts.onConfigChange?.({ useDarkRaven: !cfg.useDarkRaven });
      this.render();
    });
    this.el.querySelectorAll<HTMLButtonElement>('[data-skill-slot]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const idx = Number(btn.dataset.skillSlot);
        if (Number.isInteger(idx)) this.opts.onPickSkillSlot?.(idx);
      });
    });
    this.el.querySelectorAll<HTMLButtonElement>('[data-tab]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const id = btn.dataset.tab as AutoPlayV2TabId | undefined;
        if (id) this.setTab(id);
      });
    });
  }

  private attachDrag(): void {
    const onMove = (e: PointerEvent) => {
      if (!this.dragOffset || !this.el) return;
      this.el.style.transform = 'none';
      this.el.style.left = `${Math.max(0, Math.min(window.innerWidth - 100, e.clientX - this.dragOffset.x))}px`;
      this.el.style.top = `${Math.max(0, Math.min(window.innerHeight - 60, e.clientY - this.dragOffset.y))}px`;
    };
    const onUp = () => { this.dragOffset = null; };
    this.el?.addEventListener('pointerdown', (e) => {
      const target = e.target as HTMLElement | null;
      if (!target?.closest('#ap2-drag-handle') || target.closest('button')) return;
      const rect = this.el!.getBoundingClientRect();
      this.dragOffset = { x: e.clientX - rect.left, y: e.clientY - rect.top };
    });
    window.addEventListener('pointermove', onMove);
    window.addEventListener('pointerup', onUp);
  }
}
