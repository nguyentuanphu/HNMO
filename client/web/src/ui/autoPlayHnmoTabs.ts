// Unified 1-Page 6-Section Autoplay Settings UI mounted inside Window 1 (mu_helper_config)
// without modifying shared desktop RML/RCSS files in client/src/bin/Data/Interface/RmlUi/.

import { currentLanguage } from '../i18n.js';
import { currentSeason } from '../dataRoot.js';
import { normalizeExtraItems, PetAttackMode, SkillActivation, type AutoPlayConfig } from '../game/autoPlayConfig.js';
import { defaultExtrasSettings, type AutoPlayExtras, type AutoPlayExtrasSettings, type UltimateFeatureKey, type UltimatePreset } from '../game/autoPlayExtras.js';
import type { AutoPlayPrefsClient, AutoPlayPrefSwitchKey } from '../game/autoPlayPrefs.js';
import type { TargetPriority } from '../game/autoPlay.js';
import { skillIconSprite, skillInfo } from '../game/skills.js';
import { gameArtStyle } from './gameArt.js';
import { fitOverflowingLines } from './nativeText.js';
import {
  isMuHelperFeatureAllowed,
  isMuHelperFeatureVipLocked,
  muHelperFeatureRequiredVipLevel,
  realmFeatures,
  type MuHelperFeatureKey,
} from '../game/seasonNineClient.js';
import { applyDecorator } from './rml.js';

export type AutoPlaySectionId = 'combat' | 'buffs' | 'recovery' | 'loot' | 'patrol' | 'stats';

export interface ClassFeatureFlags {
  skill3: boolean;
  combo: boolean;
  pet: boolean;
  party: boolean;
  autoHeal: boolean;
  drainLife: boolean;
}

export interface AutoPlayHnmoTabsHost {
  config?: () => AutoPlayConfig;
  selectedSkills?: () => readonly number[];
  features?: ClassFeatureFlags;
  extras: AutoPlayExtras;
  prefs?: AutoPlayPrefsClient;
  mapName: (map: number) => string;
  isActive?: () => boolean;
  onToggleActive?: () => void;
  onSelectTab: (tab: number) => void;
  onOpenSkillPicker?: (slot: number) => void;
  onClearSkillSlot?: (slot: number) => void;
  onResetAll?: () => void;
  onAutoPickSkills?: () => boolean;
  onGoToTown?: () => void;
  onMessage?: (text: string) => void;
  onDraftChange?: () => void;
}

const tx = (en: string, vi: string): string => (currentLanguage() === 'vi' ? vi : en);

export function formatDuration(ms: number): string {
  const totalSec = Math.floor(ms / 1000);
  const h = Math.floor(totalSec / 3600);
  const m = Math.floor((totalSec % 3600) / 60);
  const s = totalSec % 60;
  return `${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}`;
}

export function perHour(value: number, elapsedMs: number): number {
  if (elapsedMs < 5000) return 0;
  return Math.round((value * 3_600_000) / elapsedMs);
}

const escapeHtml = (value: string): string =>
  value.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');

const PRE_BITS = SkillActivation.ON_MOBS_NEARBY | SkillActivation.ON_MOBS_ATTACKING;
const SUB_BITS = [
  SkillActivation.ON_MORE_THAN_TWO_MOBS,
  SkillActivation.ON_MORE_THAN_THREE_MOBS,
  SkillActivation.ON_MORE_THAN_FOUR_MOBS,
  SkillActivation.ON_MORE_THAN_FIVE_MOBS,
] as const;
const SUB_MASK = SUB_BITS.reduce((a, b) => a | b, 0);

const HNMO_TABS_CSS = `
#panel:not(.hnmo-onepage-panel) .sharp-text,
#panel:not(.hnmo-onepage-panel) .checkbox-label,
#panel:not(.hnmo-onepage-panel) [id$="_label"] {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
#panel #cb_orig_position .checkbox-label { max-width: calc(70px * var(--root-scale, 1)); }
#panel:not(.hnmo-onepage-panel) #basic_skill_label { max-width: calc(38px * var(--root-scale, 1)); }
#panel:not(.hnmo-onepage-panel) #activation1_label { left: 61px; max-width: calc(70px * var(--root-scale, 1)); }
#panel:not(.hnmo-onepage-panel) #tab_0_label,
#panel:not(.hnmo-onepage-panel) #tab_1_label,
#panel:not(.hnmo-onepage-panel) #tab_2_label { padding: 0 2px; box-sizing: border-box; }
#panel #btn_init_label, #panel #btn_save_label { padding: 0 4px; box-sizing: border-box; white-space: nowrap; }
/* These words are drawn at the screen's own size: they shrink towards the corner which holds them. */
#panel.hnmo-onepage-panel > #btn_init_label { transform-origin: left bottom; }
#panel.hnmo-onepage-panel > #btn_save_label { transform-origin: right bottom; }
#panel.hnmo-onepage-panel:not(.s9-frame) {
  width: 280px !important;
  height: 429px !important;
  overflow: hidden !important;
}
#panel.hnmo-onepage-panel:not(.s9-frame) #title {
  left: 24px !important;
  width: calc(100% - 48px) !important;
  text-align: center !important;
}
#panel.hnmo-onepage-panel:not(.s9-frame) #btn_exit { left: auto !important; right: 11px !important; top: 8px !important; }
#panel.hnmo-onepage-panel:not(.s9-frame) #frame_corner_close { left: auto !important; right: 4px !important; top: 4px !important; }
#panel.hnmo-onepage-panel:not(.s9-frame) > #btn_init,
#panel.hnmo-onepage-panel:not(.s9-frame) > #btn_init_label { left: 16px !important; top: auto !important; bottom: 8px !important; width: 112px !important; }
#panel.hnmo-onepage-panel:not(.s9-frame) > #btn_save,
#panel.hnmo-onepage-panel:not(.s9-frame) > #btn_save_label { left: auto !important; right: 16px !important; top: auto !important; bottom: 8px !important; width: 112px !important; }
#panel.hnmo-onepage-panel:not(.s9-frame) > #btn_init_label,
#panel.hnmo-onepage-panel:not(.s9-frame) > #btn_save_label {
  width: calc(112px * var(--root-scale, 1)) !important;
  --fit-w: 104px;
  overflow: visible !important;
  text-overflow: clip !important;
}
#panel.s9-frame.hnmo-onepage-panel {
  overflow: hidden !important;
}
#panel.s9-frame.hnmo-onepage-panel > #btn_init,
#panel.s9-frame.hnmo-onepage-panel > #btn_init_label {
  left: 46px !important; top: 589px !important; width: 110px !important; height: 35px !important; line-height: 35px !important;
}
#panel.s9-frame.hnmo-onepage-panel > #btn_save,
#panel.s9-frame.hnmo-onepage-panel > #btn_save_label {
  left: 171px !important; top: 589px !important; width: 110px !important; height: 35px !important; line-height: 35px !important;
}
#panel.s9-frame.hnmo-onepage-panel > #btn_init_label,
#panel.s9-frame.hnmo-onepage-panel > #btn_save_label {
  width: calc(110px * var(--root-scale, 1)) !important;
  --fit-w: 102px;
  overflow: visible !important;
  text-overflow: clip !important;
  transform-origin: left top !important;
}
#panel.hnmo-onepage-panel #mhc_main {
  position: absolute !important;
  left: 16px !important;
  right: 16px !important;
  top: auto !important;
  bottom: 8px !important;
  width: auto !important;
  height: auto !important;
  z-index: 4;
  pointer-events: none;
}
#panel.hnmo-onepage-panel #mhc_footer {
  margin: 0 !important;
  justify-content: space-between;
  pointer-events: auto;
}
#panel.hnmo-onepage-panel #mhc_footer .mhc-btn {
  flex: 0 0 110px;
  margin-left: 0 !important;
}
#panel.hnmo-onepage-panel #tab_0,
#panel.hnmo-onepage-panel #tab_1,
#panel.hnmo-onepage-panel #tab_2,
#panel.hnmo-onepage-panel #tab_3,
#panel.hnmo-onepage-panel #tab_4,
#panel.hnmo-onepage-panel #tab_0_label,
#panel.hnmo-onepage-panel #tab_1_label,
#panel.hnmo-onepage-panel #tab_2_label,
#panel.hnmo-onepage-panel #tab_3_label,
#panel.hnmo-onepage-panel #tab_4_label,
#panel.hnmo-onepage-panel .mhc-tab,
#panel.hnmo-onepage-panel #mhc_tabs,
#panel.hnmo-onepage-panel #mhc_sticky_top,
#panel.hnmo-onepage-panel #mhc_body,
#panel.hnmo-onepage-panel .mhc-page,
#panel.hnmo-onepage-panel #box_extension,
#panel.hnmo-onepage-panel #extension_used,
#panel.hnmo-onepage-panel #extension_none,
#panel.hnmo-onepage-panel #hnmo_page_extras,
#panel.hnmo-onepage-panel #hnmo_page_ultimate { display: none !important; }
#panel.hnmo-onepage-panel .hnmo-sec.collapsed { display: block !important; }

.hnmo-onepage {
  position: absolute;
  left: 10px;
  right: 10px;
  top: 28px;
  bottom: 38px;
  display: flex;
  flex-direction: column;
  gap: 4px;
  font: 10px/1.3 system-ui, -apple-system, "Segoe UI", sans-serif;
  pointer-events: auto;
  z-index: 4;
}
#panel.s9-frame.hnmo-onepage-panel .hnmo-onepage {
  left: 24px;
  right: 23px;
  top: 84px;
  bottom: 58px;
  font-size: 11px;
}
.hnmo-ap-sticky { flex: 0 0 auto; display: grid; gap: 4px; padding: 5px 6px 7px; }
.hnmo-ap-top { display: flex; align-items: center; justify-content: space-between; gap: 4px; }
.hnmo-ap-status-wrap { display: flex; align-items: center; gap: 4px; min-width: 0; }
.hnmo-pill { font-size: 10px; font-weight: 700; white-space: nowrap; }
.hnmo-tier { font-size: 9px; font-weight: 600; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.hnmo-presets-bar { display: grid; grid-template-columns: repeat(4, 1fr); gap: 3px; }
.hnmo-btn, .hnmo-preset-btn, .hnmo-seg, .hnmo-step-btn {
  box-sizing: border-box; height: 23px; padding: 0; border: 0 solid transparent; border-width: 0 6px; background: none;
  font: inherit; font-size: 9px; font-weight: 600; line-height: 23px; text-align: center; white-space: nowrap; cursor: pointer; pointer-events: auto;
}

.hnmo-ap-scroll {
  flex: 1 1 auto;
  min-height: 0;
  overflow-y: auto;
  overflow-x: hidden;
  display: flex;
  flex-direction: column;
  gap: 5px;
  padding-right: 2px;
  padding-bottom: 8px;
}
.hnmo-sec { overflow: hidden; flex: 0 0 auto; }
.hnmo-sec-head {
  width: 100%; box-sizing: border-box; display: flex; align-items: center; justify-content: space-between;
  padding: 5px 7px 7px; border: 0; background: none; font-size: 10px; font-weight: 700; cursor: pointer; text-align: left; pointer-events: auto;
}
.hnmo-sec-body { padding: 6px; display: flex; flex-direction: column; gap: 5px; }
.hnmo-sec.collapsed .hnmo-sec-body { display: none; }

.hnmo-col { display: flex; flex-direction: column; gap: 4px; width: 100%; box-sizing: border-box; }
.hnmo-row { display: flex; align-items: center; justify-content: space-between; gap: 5px; width: 100%; min-width: 0; pointer-events: auto; }
.hnmo-row.clickable { cursor: pointer; }
.hnmo-row.disabled { opacity: 0.72; cursor: not-allowed; }
.hnmo-label { flex: 1 1 auto; min-width: 0; white-space: normal; word-break: break-word; }
.hnmo-onepage .checkbox-box { width: 13px; height: 13px; flex: 0 0 auto; cursor: pointer; }
.hnmo-num, .hnmo-text, .hnmo-sel {
  box-sizing: border-box; height: 23px; padding: 0 7px; border: 0; background: none; font-size: 9.5px; appearance: none; pointer-events: auto;
}
.hnmo-num { width: 44px; flex: 0 0 auto; text-align: right; }
.hnmo-text { flex: 1 1 auto; min-width: 0; }
.hnmo-sel { width: 100%; }
.hnmo-stepper { display: inline-flex; align-items: center; gap: 4px; }
.hnmo-step-btn { width: 26px; }
.hnmo-step-val { min-width: 18px; text-align: center; font-weight: 700; }

.hnmo-slots-row { display: grid; grid-template-columns: repeat(3, 1fr); gap: 4px; }
.hnmo-slot-card { display: flex; flex-direction: column; align-items: center; gap: 2px; padding: 3px; }
.hnmo-slot-title { font-size: 8.5px; text-align: center; }
.hnmo-slot-btn-wrap { position: relative; }
.hnmo-slot-btn {
  width: 32px; height: 38px; border: 0; background: none; cursor: pointer; display: grid; place-items: center; padding: 0; pointer-events: auto;
}
.hnmo-slot-ico { display: block; width: 20px; height: 28px; pointer-events: none; }
.hnmo-slot-clr {
  position: absolute; top: -5px; right: -7px; width: 15px; height: 15px; border: 0; background: none;
  font-size: 12px; font-weight: 700; line-height: 15px; padding: 0; cursor: pointer; text-align: center; pointer-events: auto;
}
.hnmo-subbox { padding: 2px 0 7px 8px; display: grid; gap: 4px; }
.hnmo-foot { padding-bottom: 7px; }
.hnmo-segs { display: flex; flex-wrap: wrap; gap: 3px; }

.hnmo-badge { margin-left: 4px; font-size: 8px; font-weight: 700; }
.hnmo-seg { min-width: 34px; }
.hnmo-col > .hnmo-btn { align-self: flex-start; }
.hnmo-check { width: 15px; height: 15px; flex: 0 0 auto; margin: 0; appearance: none; cursor: inherit; }
:is(.hnmo-btn, .hnmo-preset-btn):disabled { opacity: 0.5; cursor: not-allowed; }
.hnmo-stats-grid { display: grid; grid-template-columns: repeat(2, 1fr); gap: 3px; }
.hnmo-stat-row { display: flex; flex-direction: column; gap: 1px; padding: 3px 5px; font-size: 8.8px; }
.hnmo-extra-chip { display: flex; justify-content: space-between; align-items: center; padding: 2px 5px; font-size: 9px; }
.hnmo-extra-chip button { all: unset; cursor: pointer; padding: 0 3px; pointer-events: auto; }
`;

/** The game's pictures and colours for the page: the same as in HNMO's other windows (gameArt.ts). */
const HNMO_TABS_LOOK = `
.hnmo-onepage { color: token(text-primary); }
.hnmo-ap-sticky, .hnmo-sec, .hnmo-foot, .hnmo-subbox { decorator: image(hnmo-line repeat-x left bottom); }
.hnmo-pill-on { color: token(text-success); }
.hnmo-pill-off, .hnmo-badge-off, .hnmo-slot-title, .hnmo-stat-row span { color: token(text-muted); }
.hnmo-tier, .hnmo-sec-head, .hnmo-step-val, .hnmo-badge { color: token(accent-gold); }
.hnmo-btn, .hnmo-preset-btn, .hnmo-seg, .hnmo-step-btn { color: token(text-primary); decorator: ninepatch(hnmo-btn-idle, hnmo-btn-idle-in); border-image-width: 0 14px; border-width: 0 6px; }
:is(.hnmo-btn, .hnmo-preset-btn, .hnmo-seg, .hnmo-step-btn):hover:not(:disabled) { decorator: ninepatch(hnmo-btn-hover, hnmo-btn-hover-in); border-image-width: 0 14px; border-width: 0 6px; }
:is(.hnmo-btn, .hnmo-preset-btn, .hnmo-seg, .hnmo-step-btn):active:not(:disabled) { decorator: ninepatch(hnmo-btn-pressed, hnmo-btn-pressed-in); border-image-width: 0 14px; border-width: 0 6px; }
:is(.hnmo-preset-btn, .hnmo-seg).active { color: token(accent-gold); decorator: ninepatch(hnmo-btn-pressed, hnmo-btn-pressed-in); border-image-width: 0 14px; border-width: 0 6px; }
.hnmo-btn.start { color: token(text-success); }
.hnmo-btn.danger, .hnmo-slot-clr, .hnmo-extra-chip button { color: token(text-error); }
.hnmo-num, .hnmo-text, .hnmo-sel { color: token(text-input); decorator: tiled-horizontal(hnmo-field-l, hnmo-field-m, hnmo-field-r); }
.hnmo-sel option { color: #000000; }
.hnmo-check { decorator: image(hnmo-check-off no-repeat center center); }
.hnmo-check:checked { decorator: image(hnmo-check-on no-repeat center center); }
.hnmo-slot-btn { decorator: tiled-box(hnmo-area-tl, hnmo-area-t, hnmo-area-tr, hnmo-area-l, hnmo-back, hnmo-area-r, hnmo-area-bl, hnmo-area-b, hnmo-area-br); }
.hnmo-ap-scroll::-webkit-scrollbar { width: 15px; }
.hnmo-ap-scroll::-webkit-scrollbar-track { decorator: image(hnmo-scroll-track repeat-y center top); }
.hnmo-ap-scroll::-webkit-scrollbar-thumb { min-height: 30px; decorator: image(hnmo-scroll-thumb no-repeat center center); }
`;

export class AutoPlayHnmoTabs {
  private configRoot: ShadowRoot | HTMLElement | null = null;
  private onePageEl: HTMLElement | null = null;
  private scrollEl: HTMLElement | null = null;
  private panelEl: HTMLElement | null = null;
  private stopPrefs: (() => void) | null = null;

  private draft: AutoPlayExtrasSettings;
  private extraItemInput = '';
  private openSections = new Set<AutoPlaySectionId>(['combat']);

  constructor(private readonly host: AutoPlayHnmoTabsHost) {
    this.draft = this.cloneSettings();
  }

  private cloneSettings(): AutoPlayExtrasSettings {
    return { ...this.host.extras.settings, patrolSpots: [...this.host.extras.settings.patrolSpots] };
  }

  resetDraft(): void {
    this.draft = this.cloneSettings();
  }

  resetToDefaults(): void {
    this.draft = { ...defaultExtrasSettings(), patrolSpots: [] };
    this.extraItemInput = '';
    this.render();
  }

  currentDraft(): AutoPlayExtrasSettings {
    this.captureInputs();
    return { ...this.draft, patrolSpots: [...this.draft.patrolSpots] };
  }

  expandForTab(tab: number): void {
    if (tab === 3) {
      this.openSections.add('recovery');
      this.openSections.add('stats');
      this.render();
      this.scrollToSection('recovery');
    } else if (tab === 4) {
      this.openSections.add('loot');
      this.render();
      this.scrollToSection('loot');
    } else {
      this.openSections.add('combat');
      this.render();
      this.scrollToSection('combat');
    }
  }

  scrollToSection(id: AutoPlaySectionId): void {
    const sec = this.scrollEl?.querySelector<HTMLElement>(`[data-ap-section="${id}"]`);
    sec?.scrollIntoView({ block: 'nearest' });
  }

  private refitFooterLabels(): void {
    const root = this.configRoot;
    if (!root) return;
    fitOverflowingLines(root);
    requestAnimationFrame(() => {
      if (this.configRoot === root && this.panelEl?.isConnected) fitOverflowingLines(root);
    });
  }

  mount(configRoot: ShadowRoot | HTMLElement): void {
    const panel = configRoot.querySelector<HTMLElement>('#panel');
    if (!panel) return;
    this.configRoot = configRoot;
    this.panelEl = panel;
    panel.classList.add('hnmo-onepage-panel');

    if (!configRoot.querySelector('#hnmo-helper-style')) {
      const style = document.createElement('style');
      style.id = 'hnmo-helper-style';
      style.textContent = HNMO_TABS_CSS;
      configRoot.append(style, gameArtStyle(HNMO_TABS_LOOK));
    }

    let onePage = panel.querySelector<HTMLElement>('#hnmo_autoplay_onepage');
    if (!onePage) {
      onePage = document.createElement('div');
      onePage.id = 'hnmo_autoplay_onepage';
      onePage.className = 'hnmo-onepage';
      onePage.addEventListener('wheel', (e) => e.stopPropagation());
      panel.append(onePage);
    }
    this.onePageEl = onePage;
    this.stopPrefs?.();
    this.stopPrefs = this.host.prefs?.onChange(() => this.render()) ?? null;
    this.render();
    this.refitFooterLabels();
  }

  unmount(): void {
    this.stopPrefs?.();
    this.stopPrefs = null;
    this.panelEl?.classList.remove('hnmo-onepage-panel');
    this.onePageEl?.remove();
    this.configRoot = this.onePageEl = this.scrollEl = this.panelEl = null;
    this.openSections = new Set<AutoPlaySectionId>(['combat']);
  }

  syncLabels(): void {}
  syncVisibility(_activeTab: number): void {}

  refreshContent(_activeTab = 0): void {
    this.render();
    this.refitFooterLabels();
  }

  syncActiveHeader(): void {
    const root = this.onePageEl;
    if (!root) return;
    const active = this.host.isActive?.() ?? false;
    const pill = root.querySelector<HTMLElement>('.hnmo-pill');
    if (pill) {
      pill.classList.toggle('hnmo-pill-on', active);
      pill.classList.toggle('hnmo-pill-off', !active);
      pill.textContent = active ? tx('ON', 'BẬT') : tx('OFF', 'TẮT');
    }
    const btn = root.querySelector<HTMLElement>('#uap-quick-toggle');
    if (btn) {
      btn.classList.toggle('danger', active);
      btn.classList.toggle('start', !active);
      btn.textContent = active ? tx('Stop', 'Dừng') : tx('Start', 'Chạy');
    }
  }

  refreshStatsOnly(): void {
    this.syncActiveHeader();
    if (!this.onePageEl || !this.openSections.has('stats')) return;
    const body = this.onePageEl.querySelector<HTMLElement>('#uap-stats-body');
    if (body) body.innerHTML = this.renderStatsHtml();
  }

  captureInputs(): void {
    const root = this.onePageEl;
    if (!root) return;
    const cfg = this.host.config?.();
    if (cfg) {
      for (const input of root.querySelectorAll<HTMLInputElement>('input[data-cfg-num]')) {
        if (input.disabled) continue;
        const key = input.dataset.cfgNum!;
        const min = Number(input.min || 0);
        const max = Number(input.max || 999);
        const val = Math.min(max, Math.max(min, Math.floor(Number(input.value) || 0)));
        if (key === 'maxSecondsAway') cfg.maxSecondsAway = val;
        else if (key === 'skillInterval1') cfg.skillIntervals[1] = val;
        else if (key === 'skillInterval2') cfg.skillIntervals[2] = val;
        else if (key === 'buffCastInterval') cfg.buffCastInterval = val;
        else if (key === 'potionThreshold') cfg.potionThreshold = val;
        else if (key === 'healThreshold') cfg.healThreshold = val;
        else if (key === 'healPartyThreshold') cfg.healPartyThreshold = val;
      }
    }
    const extraDraftInput = root.querySelector<HTMLInputElement>('#hnmo-extra-item-input');
    if (extraDraftInput && !extraDraftInput.disabled) this.extraItemInput = extraDraftInput.value;

    const d = this.draft as unknown as Record<string, unknown>;
    for (const input of root.querySelectorAll<HTMLInputElement>('input[data-uap-key]')) {
      if (input.disabled) continue;
      const key = input.dataset.uapKey!;
      if (input.type === 'checkbox') d[key] = input.checked;
      else {
        const min = Number(input.min || 0);
        const max = Number(input.max || 9999);
        d[key] = Math.min(max, Math.max(min, Math.floor(Number(input.value) || 0)));
      }
    }
    for (const input of root.querySelectorAll<HTMLInputElement>('input[data-extras-num]')) {
      if (input.disabled) continue;
      const key = input.dataset.extrasNum!;
      const min = Number(input.dataset.min ?? 0);
      const max = Number(input.dataset.max ?? 9999);
      d[key] = Math.min(max, Math.max(min, Math.floor(Number(input.value) || 0)));
    }
    const sel = root.querySelector<HTMLSelectElement>('#uap-target-priority');
    if (sel && !sel.disabled) this.draft.targetPriority = sel.value as TargetPriority;
  }

  private badge(key: UltimateFeatureKey): { disabled: boolean; tag: string } {
    if (!this.host.extras.policy.enabled) {
      return { disabled: true, tag: `<span class="hnmo-badge hnmo-badge-off">${tx('OFF', 'TẮT')}</span>` };
    }
    if (this.host.extras.isFeatureAllowed(key)) return { disabled: false, tag: '' };
    if (this.host.extras.isFeatureVipLocked(key)) {
      const req = this.host.extras.featureRequiredVipLevel(key);
      if (req >= 2) {
        return { disabled: true, tag: `<span class="hnmo-badge hnmo-badge-hvip">${tx('VIP 2+', 'VIP CAO')}</span>` };
      }
      return { disabled: true, tag: `<span class="hnmo-badge hnmo-badge-vip">${tx('VIP ONLY', 'CHỈ VIP')}</span>` };
    }
    return { disabled: true, tag: `<span class="hnmo-badge hnmo-badge-off">${tx('ADMIN OFF', 'ĐÃ TẮT')}</span>` };
  }

  private muhBadge(key: MuHelperFeatureKey): { disabled: boolean; tag: string } {
    const policy = realmFeatures().muHelperPolicy;
    if (policy && !policy.enabled) {
      return { disabled: true, tag: `<span class="hnmo-badge hnmo-badge-off">${tx('OFF', 'TẮT')}</span>` };
    }
    if (isMuHelperFeatureAllowed(key)) return { disabled: false, tag: '' };
    if (isMuHelperFeatureVipLocked(key)) {
      const req = muHelperFeatureRequiredVipLevel(key);
      if (req >= 2) {
        return { disabled: true, tag: `<span class="hnmo-badge hnmo-badge-hvip">${tx('VIP 2+', 'VIP CAO')}</span>` };
      }
      return { disabled: true, tag: `<span class="hnmo-badge hnmo-badge-vip">${tx('VIP ONLY', 'CHỈ VIP')}</span>` };
    }
    return { disabled: true, tag: `<span class="hnmo-badge hnmo-badge-off">${tx('ADMIN OFF', 'ĐÃ TẮT')}</span>` };
  }

  render(): void {
    const root = this.onePageEl;
    if (!root) return;
    const prevScroll = this.scrollEl?.scrollTop ?? 0;

    const p = this.host.extras.policy;
    const vipLevel = p.vipLevel ?? (p.isVip ? 1 : 0);
    const tierLabel = !p.enabled
      ? tx('Disabled by admin', 'Quản trị đã tắt')
      : vipLevel >= 2
        ? tx(`VIP Lv${vipLevel}`, `VIP Cấp ${vipLevel}`)
        : vipLevel >= 1
          ? tx('VIP (Lv1)', 'VIP (Cấp 1)')
          : tx('Free tier', 'Miễn phí');

    const active = this.host.isActive?.() ?? false;
    const pres = this.badge('presetsStats');
    const d = this.draft;

    const presetBtn = (id: Exclude<UltimatePreset, 'custom'>, label: string) =>
      `<button type="button" class="hnmo-preset-btn${d.preset === id ? ' active' : ''}" data-uap-preset="${id}"${pres.disabled ? ' disabled' : ''}>${label}</button>`;

    const sectionHtml = (id: AutoPlaySectionId, title: string, body: string) => {
      const open = this.openSections.has(id);
      return `<div class="hnmo-sec${open ? '' : ' collapsed'}" data-ap-section="${id}">
        <button type="button" class="hnmo-sec-head" data-ap-toggle-sec="${id}">
          <span>${title}</span>
          <span>${open ? '▾' : '▸'}</span>
        </button>
        <div class="hnmo-sec-body">${body}</div>
      </div>`;
    };

    root.innerHTML = `
      <div class="hnmo-ap-sticky">
        <div class="hnmo-ap-top">
          <div class="hnmo-ap-status-wrap">
            <span class="hnmo-pill ${active ? 'hnmo-pill-on' : 'hnmo-pill-off'}">${active ? tx('ON', 'BẬT') : tx('OFF', 'TẮT')}</span>
            <span class="hnmo-tier">${tierLabel}</span>
          </div>
          ${this.host.onToggleActive ? `<button type="button" id="uap-quick-toggle" class="hnmo-btn ${active ? 'danger' : 'start'}">${active ? tx('Stop', 'Dừng') : tx('Start', 'Chạy')}</button>` : ''}
        </div>
        <div class="hnmo-presets-bar">
          ${presetBtn('balanced', tx('Balanced', 'Cân bằng'))}
          ${presetBtn('afkFarm', tx('AFK Farm', 'Cày AFK'))}
          ${presetBtn('bossHunt', tx('Boss Hunt', 'Săn Boss'))}
          <button type="button" id="uap-reset-all" class="hnmo-preset-btn">${tx('All OFF', 'Tắt hết')}</button>
        </div>
      </div>
      <div class="hnmo-ap-scroll">
        ${sectionHtml('combat', tx('1. Combat & Skills', '1. Chiến đấu & Kỹ năng'), this.renderCombatSection())}
        ${sectionHtml('buffs', tx('2. Buffs & Party', '2. Buff & Tổ đội'), this.renderBuffsSection())}
        ${sectionHtml('recovery', tx('3. Recovery & Survival', '3. Hồi phục & Sinh tồn'), this.renderRecoverySection())}
        ${sectionHtml('loot', tx('4. Loot, Repair & Town', '4. Nhặt đồ, Sửa & Về thành'), this.renderLootSection())}
        ${sectionHtml('patrol', tx('5. Patrol & Social', '5. Tuần tra & Cộng đồng'), this.renderPatrolSection())}
        ${sectionHtml('stats', tx('6. Live HUD & Stats', '6. HUD nổi & Thống kê'), this.renderStatsSection())}
      </div>`;

    this.scrollEl = root.querySelector('.hnmo-ap-scroll');
    if (this.scrollEl) this.scrollEl.scrollTop = prevScroll;
    this.populateSkillIcons(root);
    this.bindEvents(root);
  }

  private renderSlotCard(slot: number, title: string, skillId: number, disabled = false, tag = ''): string {
    const info = skillId > 0 ? skillInfo(skillId) : null;
    const tip = escapeHtml(info?.name || (skillId > 0 ? `Skill #${skillId}` : title));
    return `<div class="hnmo-slot-card${disabled ? ' disabled' : ''}">
      <div class="hnmo-slot-title">${title}${tag}</div>
      <div class="hnmo-slot-btn-wrap">
        <button type="button" class="hnmo-slot-btn" data-ap-slot="${slot}" title="${tip}"${disabled ? ' disabled' : ''}>
          <span class="hnmo-slot-ico" data-ap-slot-ico="${skillId}"></span>
        </button>
        ${skillId > 0 && !disabled ? `<button type="button" class="hnmo-slot-clr" data-ap-slot-clr="${slot}" title="${tx('Clear', 'Xóa')}">×</button>` : ''}
      </div>
    </div>`;
  }

  private renderSkillCondBlock(index: 1 | 2, label: string, cfg: AutoPlayConfig, disabled = false): string {
    const bits = cfg.skillConditions[index];
    const delayOn = (bits & SkillActivation.ON_TIMER) !== 0;
    const condOn = (bits & SkillActivation.ON_CONDITION) !== 0;
    const preAtk = (bits & SkillActivation.ON_MOBS_ATTACKING) !== 0;
    const subIdx = Math.max(0, SUB_BITS.findIndex((b) => (bits & b) !== 0));
    return `<div class="hnmo-subbox${disabled ? ' disabled' : ''}">
      <div class="hnmo-row">
        <span class="hnmo-label" style="font-weight:600">${label}</span>
        <div class="hnmo-segs">
          <button type="button" class="hnmo-seg${!delayOn && !condOn ? ' active' : ''}" data-ap-skmode="${index}:none"${disabled ? ' disabled' : ''}>${tx('Off', 'Tắt')}</button>
          <button type="button" class="hnmo-seg${delayOn ? ' active' : ''}" data-ap-skmode="${index}:delay"${disabled ? ' disabled' : ''}>${tx('Delay', 'Hẹn giờ')}</button>
          <button type="button" class="hnmo-seg${condOn ? ' active' : ''}" data-ap-skmode="${index}:cond"${disabled ? ' disabled' : ''}>${tx('Condition', 'Điều kiện')}</button>
        </div>
      </div>
      ${delayOn ? `<label class="hnmo-row${disabled ? ' disabled' : ''}"><span class="hnmo-label">${tx('Interval (s)', 'Giãn cách (giây)')}</span><input type="number" class="hnmo-num" data-cfg-num="skillInterval${index}" min="0" max="999" value="${cfg.skillIntervals[index]}"${disabled ? ' disabled' : ''}/></label>` : ''}
      ${condOn ? `<div class="hnmo-segs">
        <button type="button" class="hnmo-seg${!preAtk ? ' active' : ''}" data-ap-skpre="${index}:0"${disabled ? ' disabled' : ''}>${tx('In range', 'Trong tầm')}</button>
        <button type="button" class="hnmo-seg${preAtk ? ' active' : ''}" data-ap-skpre="${index}:1"${disabled ? ' disabled' : ''}>${tx('Attacking me', 'Đang đánh mình')}</button>
      </div>
      <div class="hnmo-segs">
        ${['>2', '>3', '>4', '>5'].map((txt, sIdx) => `<button type="button" class="hnmo-seg${subIdx === sIdx ? ' active' : ''}" data-ap-sksub="${index}:${sIdx}"${disabled ? ' disabled' : ''}>${txt} ${tx('mobs', 'quái')}</button>`).join('')}
      </div>` : ''}
    </div>`;
  }

  private renderCombatSection(): string {
    const cfg = this.host.config?.();
    const sel = this.host.selectedSkills?.() ?? [-1, -1, -1, -1, -1, -1];
    const feat = this.host.features ?? { skill3: true, combo: false, pet: false, party: false, autoHeal: false, drainLife: false };
    const d = this.draft;
    const spark = this.badge('sparkleGuide');
    const boss = this.badge('bossFocus');
    const targ = this.badge('targetPriority');
    const autoPick = this.badge('autoPickSkills');
    const hRange = this.muhBadge('huntingRange');
    const longCounter = this.muhBadge('longRangeCounterAttack');
    const retOrig = this.muhBadge('returnToOriginalPosition');
    const basicSk = this.muhBadge('basicSkill');
    const act1 = this.muhBadge('activationSkill1');
    const act2 = this.muhBadge('activationSkill2');
    const comboB = this.muhBadge('combo');
    const ravenB = this.muhBadge('darkRaven');
    const fallB = this.muhBadge('fallbackBasicAttack');
    const selfDef = this.muhBadge('selfDefense');

    const cfgPart = cfg ? `
      <div class="hnmo-row${hRange.disabled ? ' disabled' : ''}">
        <span class="hnmo-label">${tx('Hunting range', 'Phạm vi đánh')}${hRange.tag}</span>
        <div class="hnmo-stepper">
          <button type="button" class="hnmo-step-btn" data-cfg-step="hunting:-1"${hRange.disabled ? ' disabled' : ''}>−</button>
          <span class="hnmo-step-val">${cfg.huntingRange}</span>
          <button type="button" class="hnmo-step-btn" data-cfg-step="hunting:1"${hRange.disabled ? ' disabled' : ''}>+</button>
        </div>
      </div>
      ${cfgCheckbox('longRangeCounterAttack', tx('Long-distance counter attack', 'Đánh trả tầm xa') + longCounter.tag, cfg.longRangeCounterAttack, longCounter.disabled)}
      <div class="hnmo-row${retOrig.disabled ? ' disabled' : ''}">
        <div class="hnmo-row${retOrig.disabled ? ' disabled' : ' clickable'}" style="flex:1" data-cfg-toggle="returnToOriginalPosition">
          <div class="checkbox-box${cfg.returnToOriginalPosition ? ' checked' : ''}"></div>
          <span class="hnmo-label">${tx('Return to original spot (s)', 'Về vị trí ban đầu (giây)')}${retOrig.tag}</span>
        </div>
        <input type="number" class="hnmo-num" data-cfg-num="maxSecondsAway" min="0" max="999" value="${cfg.maxSecondsAway}"${retOrig.disabled ? ' disabled' : ''}/>
      </div>
      <div class="hnmo-slots-row">
        ${this.renderSlotCard(0, tx('Basic', 'Cơ bản'), Math.max(0, sel[0]), basicSk.disabled, basicSk.tag)}
        ${this.renderSlotCard(1, tx('Skill 1', 'Kỹ năng 1'), Math.max(0, sel[1]), act1.disabled, act1.tag)}
        ${feat.skill3 ? this.renderSlotCard(2, tx('Skill 2', 'Kỹ năng 2'), Math.max(0, sel[2]), act2.disabled, act2.tag) : ''}
      </div>
      ${this.renderSkillCondBlock(1, tx('Skill 1 rule', 'Quy tắc KN 1'), cfg, act1.disabled)}
      ${feat.skill3 ? this.renderSkillCondBlock(2, tx('Skill 2 rule', 'Quy tắc KN 2'), cfg, act2.disabled) : ''}
      ${feat.combo ? cfgCheckbox('useCombo', tx('Combo skill', 'Dùng Combo') + comboB.tag, cfg.useCombo, comboB.disabled) : ''}
      ${feat.pet ? `${cfgCheckbox('useDarkRaven', tx('Use Dark Spirits', 'Dùng Quạ Tinh') + ravenB.tag, cfg.useDarkRaven, ravenB.disabled)}
        <div class="hnmo-segs">
          <button type="button" class="hnmo-seg${cfg.darkRavenMode === PetAttackMode.CEASE ? ' active' : ''}" data-cfg-raven="${PetAttackMode.CEASE}"${ravenB.disabled ? ' disabled' : ''}>${tx('Cease', 'Ngừng')}</button>
          <button type="button" class="hnmo-seg${cfg.darkRavenMode === PetAttackMode.AUTO ? ' active' : ''}" data-cfg-raven="${PetAttackMode.AUTO}"${ravenB.disabled ? ' disabled' : ''}>${tx('Auto', 'Tự động')}</button>
          <button type="button" class="hnmo-seg${cfg.darkRavenMode === PetAttackMode.TOGETHER ? ' active' : ''}" data-cfg-raven="${PetAttackMode.TOGETHER}"${ravenB.disabled ? ' disabled' : ''}>${tx('Together', 'Cùng đánh')}</button>
        </div>` : ''}
      ${cfgCheckbox('fallbackBasicAttack', tx('Basic attack fallback', 'Đánh thường dự phòng') + fallB.tag, cfg.fallbackBasicAttack, fallB.disabled)}
      ${cfgCheckbox('useSelfDefense', tx('PVP counterattack', 'Phản kích PVP') + selfDef.tag, cfg.useSelfDefense, selfDef.disabled)}
    ` : '';

    return `<div class="hnmo-col">
      ${cfgPart}
      <button type="button" id="uap-autopick-skills" class="hnmo-btn"${autoPick.disabled ? ' disabled' : ''}>${tx('Auto-Pick Best Skills', 'Tự chọn Skill tối ưu')}${autoPick.tag}</button>
      <div class="hnmo-col" style="gap:2px">
        <span class="hnmo-label">${tx('Target priority', 'Ưu tiên mục tiêu')}${targ.tag}</span>
        <select id="uap-target-priority" class="hnmo-sel"${targ.disabled ? ' disabled' : ''}>
          <option value="nearest"${d.targetPriority === 'nearest' ? ' selected' : ''}>${tx('Nearest monster', 'Quái gần nhất')}</option>
          <option value="aggroFirst"${d.targetPriority === 'aggroFirst' ? ' selected' : ''}>${tx('Aggro / attacking me first', 'Quái đang đánh mình trước')}</option>
          <option value="lowestHp"${d.targetPriority === 'lowestHp' ? ' selected' : ''}>${tx('Lowest HP first', 'Quái ít máu nhất trước')}</option>
        </select>
      </div>
      ${uapCheckboxRow('sparkleGuide', tx('3D Sparkle Trail & Ring', 'Vệt sáng 3D & Vòng phạm vi') + spark.tag, d.sparkleGuide, spark.disabled)}
      ${uapCheckboxRow('bossFocus', tx('World Boss Sparkle Guide', 'Dẫn đường Boss thế giới') + boss.tag, d.bossFocus, boss.disabled)}
    </div>`;
  }

  private renderBuffsSection(): string {
    const cfg = this.host.config?.();
    const sel = this.host.selectedSkills?.() ?? [-1, -1, -1, -1, -1, -1];
    const feat = this.host.features ?? { skill3: true, combo: false, pet: false, party: false, autoHeal: false, drainLife: false };
    if (!cfg) return `<div class="hnmo-col"><span>-</span></div>`;
    const buffsB = this.muhBadge('buffs');
    const partySup = this.muhBadge('partySupport');
    const partyHeal = this.muhBadge('partyHeal');
    return `<div class="hnmo-col">
      ${cfgCheckbox('buffDuration', tx('Buff duration', 'Tự buff theo thời gian') + buffsB.tag, cfg.buffDuration, buffsB.disabled)}
      <div class="hnmo-slots-row">
        ${this.renderSlotCard(3, tx('Buff 1', 'Buff 1'), Math.max(0, sel[3]), buffsB.disabled)}
        ${this.renderSlotCard(4, tx('Buff 2', 'Buff 2'), Math.max(0, sel[4]), buffsB.disabled)}
        ${this.renderSlotCard(5, tx('Buff 3', 'Buff 3'), Math.max(0, sel[5]), buffsB.disabled)}
      </div>
      ${feat.party ? `
        ${cfgCheckbox('supportParty', tx('Party support', 'Hỗ trợ tổ đội') + partySup.tag, cfg.supportParty, partySup.disabled)}
        ${feat.autoHeal ? cfgCheckbox('autoHealParty', tx('Preference of party heal', 'Ưu tiên hồi máu đội') + partyHeal.tag, cfg.autoHealParty, partyHeal.disabled) : ''}
        ${feat.autoHeal ? `<label class="hnmo-row${partyHeal.disabled ? ' disabled' : ''}"><span class="hnmo-label">${tx('Party heal HP <= (%)', 'Hồi máu đội HP <= (%)')}</span><input type="number" class="hnmo-num" data-cfg-num="healPartyThreshold" min="0" max="100" step="10" value="${cfg.healPartyThreshold}"${partyHeal.disabled ? ' disabled' : ''}/></label>` : ''}
        ${cfgCheckbox('buffDurationParty', tx('Buff all party members', 'Buff cho cả tổ đội') + partySup.tag, cfg.buffDurationParty, partySup.disabled)}
        <label class="hnmo-row${buffsB.disabled ? ' disabled' : ''}"><span class="hnmo-label">${tx('Buff cast interval (s)', 'Giãn cách buff (giây)')}</span><input type="number" class="hnmo-num" data-cfg-num="buffCastInterval" min="0" max="999" value="${cfg.buffCastInterval}"${buffsB.disabled ? ' disabled' : ''}/></label>
      ` : ''}
    </div>`;
  }

  private renderRecoverySection(): string {
    const cfg = this.host.config?.();
    const feat = this.host.features ?? { skill3: true, combo: false, pet: false, party: false, autoHeal: false, drainLife: false };
    const d = this.draft;
    const pot = this.badge('manaSdPotions');
    const surv = this.badge('survival');
    const alrt = this.badge('alerts');
    const healPot = this.muhBadge('autoHealPotion');
    const healSk = this.muhBadge('autoHealSkill');
    const drainB = this.muhBadge('drainLife');
    return `<div class="hnmo-col">
      ${cfg ? `
        ${cfgCheckbox('useHealPotion', tx('Auto heal potion', 'Tự uống bình máu') + healPot.tag, cfg.useHealPotion, healPot.disabled)}
        <label class="hnmo-row${healPot.disabled ? ' disabled' : ''}"><span class="hnmo-label">${tx('Heal potion HP <= (%)', 'Uống máu khi HP <= (%)')}</span><input type="number" class="hnmo-num" data-cfg-num="potionThreshold" min="0" max="100" step="10" value="${cfg.potionThreshold}"${healPot.disabled ? ' disabled' : ''}/></label>
        ${feat.autoHeal ? `${cfgCheckbox('autoHeal', tx('Auto heal skill', 'Kỹ năng tự hồi máu') + healSk.tag, cfg.autoHeal, healSk.disabled)}
          <label class="hnmo-row${healSk.disabled ? ' disabled' : ''}"><span class="hnmo-label">${tx('Heal skill HP <= (%)', 'Hồi máu khi HP <= (%)')}</span><input type="number" class="hnmo-num" data-cfg-num="healThreshold" min="0" max="100" step="10" value="${cfg.healThreshold}"${healSk.disabled ? ' disabled' : ''}/></label>` : ''}
        ${feat.drainLife ? `${cfgCheckbox('useDrainLife', tx('Drain life skill', 'Hút sinh lực') + drainB.tag, cfg.useDrainLife, drainB.disabled)}
          <label class="hnmo-row${drainB.disabled ? ' disabled' : ''}"><span class="hnmo-label">${tx('Drain life HP <= (%)', 'Hút sinh lực HP <= (%)')}</span><input type="number" class="hnmo-num" data-cfg-num="healThreshold" min="0" max="100" step="10" value="${cfg.healThreshold}"${drainB.disabled ? ' disabled' : ''}/></label>` : ''}
      ` : ''}
      ${uapCheckboxRow('useManaPotion', tx('Auto-drink Mana Potion', 'Tự uống bình Mana') + pot.tag, d.useManaPotion, pot.disabled)}
      ${uapNumberRow('manaThreshold', tx('Mana threshold MP <= (%)', 'Uống Mana khi MP <= (%)'), d.manaThreshold, 0, 99, pot.disabled)}
      ${uapNumberRow('manaPotionsToBuy', tx('Mana potions to buy', 'Số bình Mana mua'), d.manaPotionsToBuy, 0, 255, pot.disabled)}
      ${uapCheckboxRow('useSdPotion', tx('Auto-drink SD Potion', 'Tự uống bình SD') + pot.tag, d.useSdPotion, pot.disabled)}
      ${uapNumberRow('sdThreshold', tx('SD threshold SD <= (%)', 'Uống SD khi SD <= (%)'), d.sdThreshold, 0, 99, pot.disabled)}
      ${uapNumberRow('retreatHpPercent', tx('Emergency retreat HP <= %', 'Chạy về thành HP <= %') + surv.tag, d.retreatHpPercent, 0, 90, surv.disabled)}
      ${uapCheckboxRow('autoReturnAfterDeath', tx('Auto-return after death', 'Tự quay lại sau khi chết') + surv.tag, d.autoReturnAfterDeath, surv.disabled)}
      ${extrasCheckboxRow('alertOnDeath', tx('Alert when character dies', 'Cảnh báo khi nhân vật chết') + alrt.tag, Boolean(d.alertOnDeath), alrt.disabled)}
      ${extrasCheckboxRow('alertOnBagFull', tx('Alert when bag is full', 'Cảnh báo khi túi đồ đầy') + alrt.tag, Boolean(d.alertOnBagFull), alrt.disabled)}
    </div>`;
  }

  private renderLootSection(): string {
    const cfg = this.host.config?.();
    const d = this.draft;
    const town = this.badge('extrasTown');
    const jwl = this.badge('jewelDeposit');
    const targ = this.badge('targetPriority');
    const stopT = this.badge('stopTimer');
    const oRange = this.muhBadge('obtainRange');
    const repB = this.muhBadge('autoRepair');
    const pickAllB = this.muhBadge('pickAllItems');
    const pickSelB = this.muhBadge('pickSelectItems');
    const pJewel = this.muhBadge('pickJewel');
    const pZen = this.muhBadge('pickZen');
    const pEx = this.muhBadge('pickExcellent');
    const pAnc = this.muhBadge('pickAncient');
    const pExtra = this.muhBadge('pickExtraItems');

    const cfgPart = cfg ? `
      <div class="hnmo-row${oRange.disabled ? ' disabled' : ''}">
        <span class="hnmo-label">${tx('Obtaining range', 'Phạm vi nhặt đồ')}${oRange.tag}</span>
        <div class="hnmo-stepper">
          <button type="button" class="hnmo-step-btn" data-cfg-step="obtaining:-1"${oRange.disabled ? ' disabled' : ''}>−</button>
          <span class="hnmo-step-val">${cfg.obtainingRange}</span>
          <button type="button" class="hnmo-step-btn" data-cfg-step="obtaining:1"${oRange.disabled ? ' disabled' : ''}>+</button>
        </div>
      </div>
      ${cfgCheckbox('repairItem', tx('Repair item automatically', 'Tự động sửa đồ') + repB.tag, cfg.repairItem, repB.disabled)}
      <div class="hnmo-row">
        <span class="hnmo-label">${tx('Pick-up mode', 'Chế độ nhặt')}</span>
        <div class="hnmo-segs">
          <button type="button" class="hnmo-seg${!cfg.pickAllItems && !cfg.pickSelectItems ? ' active' : ''}" data-cfg-pick="off">${tx('Off', 'Tắt')}</button>
          <button type="button" class="hnmo-seg${cfg.pickSelectItems ? ' active' : ''}" data-cfg-pick="select"${pickSelB.disabled ? ' disabled' : ''}>${tx('Selected', 'Đã chọn')}${pickSelB.tag}</button>
          <button type="button" class="hnmo-seg${cfg.pickAllItems ? ' active' : ''}" data-cfg-pick="all"${pickAllB.disabled ? ' disabled' : ''}>${tx('All', 'Tất cả')}${pickAllB.tag}</button>
        </div>
      </div>
      ${cfgCheckbox('pickJewel', tx('Jewel / Gem', 'Ngọc / Đá quý') + pJewel.tag, cfg.pickJewel, pJewel.disabled)}
      ${cfgCheckbox('pickZen', tx('Zen', 'Zen') + pZen.tag, cfg.pickZen, pZen.disabled)}
      ${cfgCheckbox('pickExcellent', tx('Excellent item', 'Đồ Hoàn Hảo') + pEx.tag, cfg.pickExcellent, pEx.disabled)}
      ${currentSeason() === 'classic' ? '' : cfgCheckbox('pickAncient', tx('Set / Ancient item', 'Đồ Thần / Set') + pAnc.tag, cfg.pickAncient, pAnc.disabled)}
      ${cfgCheckbox('pickExtraItems', tx('Pick extra items by name', 'Nhặt thêm vật phẩm theo tên') + pExtra.tag, cfg.pickExtraItems, pExtra.disabled)}
      <div class="hnmo-row${pExtra.disabled ? ' disabled' : ''}">
        <input type="text" id="hnmo-extra-item-input" class="hnmo-text" maxlength="50" placeholder="${tx('Item name...', 'Tên vật phẩm...')}" value="${escapeHtml(this.extraItemInput)}"${pExtra.disabled ? ' disabled' : ''}/>
        <button type="button" id="hnmo-extra-add" class="hnmo-btn"${pExtra.disabled ? ' disabled' : ''}>${tx('Add', 'Thêm')}</button>
      </div>
      ${cfg.extraItems.length ? `<div class="hnmo-col">${cfg.extraItems.map((name, i) => `<div class="hnmo-extra-chip"><span>${escapeHtml(name)}</span><button type="button" data-cfg-del-item="${i}"${pExtra.disabled ? ' disabled' : ''}>×</button></div>`).join('')}</div>` : ''}
    ` : '';

    return `<div class="hnmo-col">
      ${cfgPart}
      ${uapCheckboxRow('autoDepositJewels', tx('Auto-deposit Jewels (Shift+B)', 'Tự gửi Ngọc (Shift+B)') + jwl.tag, d.autoDepositJewels, jwl.disabled)}
      ${uapCheckboxRow('prioritizeRareDrops', tx('Prioritize Rare Drops', 'Ưu tiên nhặt đồ hiếm') + targ.tag, d.prioritizeRareDrops, targ.disabled)}
      <div class="hnmo-col">
        ${extrasCheckboxRow('returnWhenBagFull', tx('Back to town when bag is full', 'Về thành khi túi đồ đầy') + town.tag, d.returnWhenBagFull, town.disabled)}
        ${extrasCheckboxRow('returnWhenOutOfPotions', tx('Back to town when potions run out', 'Về thành khi hết bình máu') + town.tag, d.returnWhenOutOfPotions, town.disabled)}
        ${extrasNumberRow('potionsToBuy', tx('Healing potions to buy', 'Số bình máu cần mua'), d.potionsToBuy, 0, 255, town.disabled)}
        ${extrasCheckboxRow('sellJunk', tx('Sell junk in town', 'Bán đồ rác ở thành') + town.tag, d.sellJunk, town.disabled)}
        ${extrasNumberRow('stopAfterMinutes', tx('Stop after (minutes, 0 = never)', 'Tự dừng sau (phút, 0 = tắt)') + stopT.tag, d.stopAfterMinutes, 0, 1440, stopT.disabled)}
        <button type="button" id="uap-go-town" class="hnmo-btn"${town.disabled ? ' disabled' : ''}>${tx('Trip to Town Now', 'Về thành ngay')}${town.tag}</button>
      </div>
    </div>`;
  }

  private renderPatrolSection(): string {
    const cfg = this.host.config?.();
    const d = this.draft;
    const pat = this.badge('patrol');
    const frB = this.muhBadge('autoAcceptFriend');
    const guB = this.muhBadge('autoAcceptGuild');
    const p = this.host.prefs?.state;
    const prefRow = (key: AutoPlayPrefSwitchKey, label: string, checked: boolean) =>
      `<div class="hnmo-check-row${checked ? ' checked' : ''}" data-pref-toggle="${key}"><span class="hnmo-box">${checked ? '✓' : ''}</span><span class="hnmo-lbl">${label}</span></div>`;
    const spotsHtml = d.patrolSpots.length === 0
      ? `<span class="hnmo-stat-row">${tx('No patrol spots saved.', 'Chưa lưu điểm tuần tra.')}</span>`
      : d.patrolSpots.map((s, idx) => `<div class="hnmo-foot">#${idx + 1} ${this.host.mapName(s.map)} (${s.x}, ${s.y})</div>`).join('');

    return `<div class="hnmo-col">
      ${p?.allowAutoMapProgression ? prefRow('autoMapProgression', tx('Auto map progression', 'Tự chuyển bản đồ'), p.autoMapProgression) : ''}
      ${p?.allowAutoJoinEvents ? prefRow('autoJoinEvents', tx('Auto join events', 'Tự tham gia sự kiện'), p.autoJoinEvents) : ''}
      ${uapCheckboxRow('patrolEnabled', tx('Multi-spot patrol', 'Tuần tra nhiều điểm') + pat.tag, d.patrolEnabled, pat.disabled)}
      ${uapNumberRow('patrolIdleSeconds', tx('Switch spot idle (s)', 'Đổi điểm sau (giây)'), d.patrolIdleSeconds, 0, 120, pat.disabled)}
      <div id="uap-spots-list">${spotsHtml}</div>
      <div class="hnmo-row">
        <button type="button" id="uap-add-spot" class="hnmo-btn"${pat.disabled ? ' disabled' : ''}>${tx('+ Add Spot', '+ Lưu điểm')}</button>
        <button type="button" id="uap-clear-spots" class="hnmo-btn"${pat.disabled ? ' disabled' : ''}>${tx('Clear', 'Xóa điểm')}</button>
      </div>
      ${cfg ? `<div class="hnmo-col">
        ${cfgCheckbox('autoAcceptFriend', tx('Auto accept - Friend', 'Tự đồng ý kết bạn') + frB.tag, cfg.autoAcceptFriend, frB.disabled)}
        ${cfgCheckbox('autoAcceptGuild', tx('Auto accept - Guild member', 'Tự đồng ý vào Bang') + guB.tag, cfg.autoAcceptGuild, guB.disabled)}
      </div>` : ''}
    </div>`;
  }

  private renderStatsSection(): string {
    return `<div class="hnmo-col">
      <div id="uap-stats-body" class="hnmo-stats-grid">${this.renderStatsHtml()}</div>
      <button type="button" id="uap-reset-stats" class="hnmo-btn">${tx('Reset Stats', 'Đặt lại thống kê')}</button>
    </div>`;
  }

  private renderStatsHtml(): string {
    const s = this.host.extras.stats;
    const row = (label: string, val: string) =>
      `<div class="hnmo-stat-row"><span>${label}</span><b>${val}</b></div>`;
    return `
      ${row(tx('Session time', 'Thời gian chạy'), formatDuration(s.elapsedMs))}
      ${row(tx('Kills (/h)', 'Quái hạ (/h)'), `${s.kills.toLocaleString()} (${perHour(s.kills, s.elapsedMs).toLocaleString()}/h)`)}
      ${row(tx('EXP gained', 'EXP nhận'), `${s.expGained.toLocaleString()} (${perHour(s.expGained, s.elapsedMs).toLocaleString()}/h)`)}
      ${row(tx('Zen gained', 'Zen nhận'), s.zenGained.toLocaleString())}
      ${row(tx('Rare drops', 'Đồ hiếm nhặt'), s.rarePickups.toLocaleString())}
      ${row(tx('Potions MP/SD', 'Bình MP/SD'), s.potionsDrunk.toLocaleString())}
      ${row(tx('Jewel deposits', 'Gửi ngọc'), s.jewelDeposits.toLocaleString())}
      ${row(tx('Town trips', 'Về thành'), s.townTrips.toLocaleString())}
    `;
  }

  private populateSkillIcons(root: HTMLElement): void {
    for (const ico of root.querySelectorAll<HTMLElement>('[data-ap-slot-ico]')) {
      const skillId = Number(ico.dataset.apSlotIco || 0);
      const sprite = skillId > 0 ? skillIconSprite(skillId, true) : '';
      applyDecorator(ico, sprite ? `image(${sprite})` : 'none');
    }
  }

  private bindEvents(root: HTMLElement): void {
    root.querySelector('#uap-quick-toggle')?.addEventListener('click', () => {
      this.host.onToggleActive?.();
      this.render();
    });
    for (const btn of root.querySelectorAll<HTMLButtonElement>('[data-ap-toggle-sec]')) {
      btn.addEventListener('click', () => {
        this.captureInputs();
        const id = btn.dataset.apToggleSec as AutoPlaySectionId;
        if (this.openSections.has(id)) this.openSections.delete(id);
        else this.openSections.add(id);
        this.render();
      });
    }
    for (const btn of root.querySelectorAll<HTMLButtonElement>('[data-uap-preset]')) {
      btn.addEventListener('click', () => {
        this.captureInputs();
        const preset = btn.dataset.uapPreset as Exclude<UltimatePreset, 'custom'>;
        const applied = this.host.extras.applyPreset(preset);
        this.draft = { ...applied, patrolSpots: [...applied.patrolSpots] };
        this.render();
        this.host.onMessage?.(tx(`Autoplay preset applied: ${preset}.`, `Đã áp dụng chế độ Autoplay: ${preset}.`));
      });
    }
    root.querySelector('#uap-reset-all')?.addEventListener('click', () => {
      this.host.onResetAll?.();
      this.render();
    });

    for (const row of root.querySelectorAll<HTMLElement>('[data-pref-toggle]')) {
      row.addEventListener('click', () => {
        const key = row.dataset.prefToggle as AutoPlayPrefSwitchKey;
        const prefs = this.host.prefs;
        if (!prefs) return;
        this.captureInputs();
        prefs.setSwitch(key, !prefs.state[key]);
      });
    }
    const cfg = this.host.config?.();
    if (cfg) {
      for (const btn of root.querySelectorAll<HTMLButtonElement>('[data-cfg-step]')) {
        btn.addEventListener('click', () => {
          if (btn.disabled) return;
          this.captureInputs();
          const [what, deltaStr] = btn.dataset.cfgStep!.split(':');
          const delta = Number(deltaStr);
          if (what === 'hunting') cfg.huntingRange = Math.max(0, Math.min(6, cfg.huntingRange + delta));
          else cfg.obtainingRange = Math.max(0, Math.min(8, cfg.obtainingRange + delta));
          this.render();
        });
      }
      for (const row of root.querySelectorAll<HTMLElement>('[data-cfg-toggle]')) {
        row.addEventListener('click', () => {
          if (row.classList.contains('disabled')) return;
          this.captureInputs();
          const key = row.dataset.cfgToggle as keyof AutoPlayConfig;
          (cfg as unknown as Record<string, unknown>)[key] = !cfg[key];
          this.render();
        });
      }
      for (const btn of root.querySelectorAll<HTMLButtonElement>('[data-cfg-raven]')) {
        btn.addEventListener('click', () => {
          if (btn.disabled) return;
          this.captureInputs();
          cfg.darkRavenMode = Number(btn.dataset.cfgRaven) || PetAttackMode.CEASE;
          this.render();
        });
      }
      for (const btn of root.querySelectorAll<HTMLButtonElement>('[data-cfg-pick]')) {
        btn.addEventListener('click', () => {
          if (btn.disabled) return;
          this.captureInputs();
          const mode = btn.dataset.cfgPick;
          cfg.pickAllItems = mode === 'all';
          cfg.pickSelectItems = mode === 'select';
          this.render();
        });
      }
      for (const btn of root.querySelectorAll<HTMLButtonElement>('[data-ap-skmode]')) {
        btn.addEventListener('click', () => {
          if (btn.disabled) return;
          this.captureInputs();
          const [idxStr, mode] = btn.dataset.apSkmode!.split(':');
          const idx = Number(idxStr);
          if (mode === 'delay') {
            cfg.skillConditions[idx] = (cfg.skillConditions[idx] & ~SkillActivation.ON_CONDITION) | SkillActivation.ON_TIMER;
          } else if (mode === 'cond') {
            let bits = (cfg.skillConditions[idx] & ~SkillActivation.ON_TIMER) | SkillActivation.ON_CONDITION;
            if ((bits & PRE_BITS) === 0) bits |= SkillActivation.ON_MOBS_NEARBY;
            if ((bits & SUB_MASK) === 0) bits |= SkillActivation.ON_MORE_THAN_TWO_MOBS;
            cfg.skillConditions[idx] = bits;
          } else {
            cfg.skillConditions[idx] &= ~(SkillActivation.ON_TIMER | SkillActivation.ON_CONDITION);
          }
          this.render();
        });
      }
      for (const btn of root.querySelectorAll<HTMLButtonElement>('[data-ap-skpre]')) {
        btn.addEventListener('click', () => {
          if (btn.disabled) return;
          this.captureInputs();
          const [idxStr, preStr] = btn.dataset.apSkpre!.split(':');
          const idx = Number(idxStr);
          cfg.skillConditions[idx] = (cfg.skillConditions[idx] & ~PRE_BITS)
            | (preStr === '0' ? SkillActivation.ON_MOBS_NEARBY : SkillActivation.ON_MOBS_ATTACKING);
          this.render();
        });
      }
      for (const btn of root.querySelectorAll<HTMLButtonElement>('[data-ap-sksub]')) {
        btn.addEventListener('click', () => {
          if (btn.disabled) return;
          this.captureInputs();
          const [idxStr, subStr] = btn.dataset.apSksub!.split(':');
          const idx = Number(idxStr);
          cfg.skillConditions[idx] = (cfg.skillConditions[idx] & ~SUB_MASK) | SUB_BITS[Number(subStr)];
          this.render();
        });
      }
      for (const btn of root.querySelectorAll<HTMLButtonElement>('[data-ap-slot]')) {
        const slot = Number(btn.dataset.apSlot);
        btn.addEventListener('click', () => {
          if (btn.disabled) return;
          this.captureInputs();
          this.host.onOpenSkillPicker?.(slot);
        });
        btn.addEventListener('contextmenu', (e) => {
          e.preventDefault();
          if (btn.disabled) return;
          this.captureInputs();
          this.host.onClearSkillSlot?.(slot);
        });
      }
      for (const btn of root.querySelectorAll<HTMLButtonElement>('[data-ap-slot-clr]')) {
        btn.addEventListener('click', () => {
          if (btn.disabled) return;
          this.captureInputs();
          this.host.onClearSkillSlot?.(Number(btn.dataset.apSlotClr));
        });
      }
      root.querySelector<HTMLButtonElement>('#hnmo-extra-add')?.addEventListener('click', (e) => {
        if ((e.currentTarget as HTMLButtonElement).disabled) return;
        this.captureInputs();
        const name = this.extraItemInput.trim();
        if (!name) return;
        cfg.extraItems = normalizeExtraItems([...cfg.extraItems, name]);
        this.extraItemInput = '';
        this.render();
      });
      for (const btn of root.querySelectorAll<HTMLButtonElement>('[data-cfg-del-item]')) {
        btn.addEventListener('click', () => {
          if (btn.disabled) return;
          this.captureInputs();
          cfg.extraItems.splice(Number(btn.dataset.cfgDelItem), 1);
          this.render();
        });
      }
      for (const input of root.querySelectorAll<HTMLInputElement>('input[data-cfg-num]')) {
        input.addEventListener('change', () => this.captureInputs());
      }
    }

    for (const row of root.querySelectorAll<HTMLElement>('[data-extras-toggle]')) {
      row.addEventListener('click', () => {
        if (row.classList.contains('disabled')) return;
        this.captureInputs();
        const key = row.dataset.extrasToggle as keyof AutoPlayExtrasSettings;
        (this.draft as unknown as Record<string, unknown>)[key] = !this.draft[key];
        this.draft.preset = 'custom';
        this.render();
        this.host.onDraftChange?.();
      });
    }
    for (const input of root.querySelectorAll<HTMLInputElement>('input[data-extras-num]')) {
      input.addEventListener('input', () => { input.value = input.value.replace(/\D/g, ''); });
      input.addEventListener('change', () => { this.captureInputs(); this.draft.preset = 'custom'; this.host.onDraftChange?.(); });
    }
    for (const input of root.querySelectorAll<HTMLInputElement>('input[data-uap-key]')) {
      input.addEventListener('input', () => {
        if (input.type !== 'checkbox') input.value = input.value.replace(/\D/g, '');
      });
      input.addEventListener('change', () => {
        this.captureInputs();
        this.draft.preset = 'custom';
      });
    }
    root.querySelector<HTMLSelectElement>('#uap-target-priority')?.addEventListener('change', () => {
      this.captureInputs();
      this.draft.preset = 'custom';
    });
    root.querySelector('#uap-autopick-skills')?.addEventListener('click', () => {
      if (this.badge('autoPickSkills').disabled) return;
      this.host.onAutoPickSkills?.();
      this.render();
    });
    root.querySelector('#uap-add-spot')?.addEventListener('click', () => {
      if (this.badge('patrol').disabled) return;
      this.captureInputs();
      this.host.extras.save({ ...this.draft, patrolSpots: [...this.draft.patrolSpots] });
      const spot = this.host.extras.addPatrolSpot();
      this.draft.patrolSpots = [...this.host.extras.settings.patrolSpots];
      if (spot) this.host.onMessage?.(tx(`Added patrol spot (${spot.x}, ${spot.y}).`, `Đã lưu điểm tuần tra (${spot.x}, ${spot.y}).`));
      this.render();
    });
    root.querySelector('#uap-clear-spots')?.addEventListener('click', () => {
      if (this.badge('patrol').disabled) return;
      this.captureInputs();
      this.host.extras.clearPatrolSpots();
      this.draft.patrolSpots = [];
      this.render();
    });
    root.querySelector('#uap-reset-stats')?.addEventListener('click', () => {
      this.host.extras.resetStats();
      this.render();
    });
    root.querySelector('#uap-go-town')?.addEventListener('click', () => {
      if (this.badge('extrasTown').disabled) return;
      this.host.extras.goToTown();
      this.host.onGoToTown?.();
    });
  }
}

function cfgCheckbox(key: keyof AutoPlayConfig, label: string, checked: boolean, disabled = false): string {
  return `<div class="hnmo-row${disabled ? ' disabled' : ' clickable'}" data-cfg-toggle="${key}">
    <span class="hnmo-label">${label}</span>
    <div class="checkbox-box${checked ? ' checked' : ''}"></div>
  </div>`;
}

function extrasCheckboxRow(key: string, label: string, checked: boolean, disabled: boolean): string {
  return `<div class="hnmo-row${disabled ? ' disabled' : ' clickable'}" data-extras-toggle="${key}">
    <span class="hnmo-label">${label}</span>
    <div class="checkbox-box${checked ? ' checked' : ''}"></div>
  </div>`;
}

function extrasNumberRow(key: string, label: string, value: number, min: number, max: number, disabled: boolean): string {
  return `<label class="hnmo-row${disabled ? ' disabled' : ''}">
    <span class="hnmo-label">${label}</span>
    <input type="text" class="hnmo-num" data-extras-num="${key}" data-min="${min}" data-max="${max}" value="${value}" maxlength="${String(max).length}"${disabled ? ' disabled' : ''}/>
  </label>`;
}

function uapCheckboxRow(key: string, label: string, checked: boolean, disabled: boolean): string {
  return `<label class="hnmo-row${disabled ? ' disabled' : ' clickable'}">
    <span class="hnmo-label">${label}</span>
    <input type="checkbox" data-uap-key="${key}"${checked ? ' checked' : ''}${disabled ? ' disabled' : ''} class="hnmo-check"/>
  </label>`;
}

function uapNumberRow(key: string, label: string, value: number, min: number, max: number, disabled: boolean): string {
  return `<label class="hnmo-row${disabled ? ' disabled' : ''}">
    <span class="hnmo-label">${label}</span>
    <input type="number" class="hnmo-num" data-uap-key="${key}" value="${value}" min="${min}" max="${max}"${disabled ? ' disabled' : ''}/>
  </label>`;
}
