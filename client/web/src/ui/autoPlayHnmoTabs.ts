// Auto Play 5-tab unified window: Chiến đấu, Hồi phục, Nhặt đồ, Nâng cao, Mẫu lưu.
// Drawn by us, approved by the owner: steel and blue for Season 6.3 and Arena, bronze and red for Season 9, gold-bronze and
// dark red for Classic.

import { currentLanguage } from '../i18n.js';
import { currentSeason } from '../dataRoot.js';
import { normalizeExtraItems, PetAttackMode, SkillActivation, type AutoPlayConfig } from '../game/autoPlayConfig.js';
import { defaultExtrasSettings, type AutoPlayExtras, type AutoPlayExtrasSettings, type UltimateFeatureKey, type UltimatePreset } from '../game/autoPlayExtras.js';
import { AUTO_PLAY_SPLIT_KEYS, type AutoPlayPrefsClient, type AutoPlayPrefsState, type AutoPlayPrefSwitchKey, type AutoPlaySplit } from '../game/autoPlayPrefs.js';
import type { TargetPriority } from '../game/autoPlay.js';
import { skillIconSprite, skillInfo } from '../game/skills.js';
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
export type AutoPlayTabId = 0 | 1 | 2 | 3 | 4;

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
  isActive?: () => boolean;
  /** Optional explicit host permission check for /offlevel (Auto Play after leaving). */
  offLevelAllowed?: () => boolean;
  /** Sends /offlevel after confirming with the player (same flow as desktop MuHelperConfigWindow.cpp:677). */
  onSendOffLevel?: () => void;
  /** Applies the staged AutoPlayConfig into the running AutoPlay immediately (matching desktop ApplyConfig). */
  onApplyConfig?: () => void;
  onToggleActive?: () => void;
  mapName: (map: number) => string;
  onSelectTab?: (tab: number) => void;
  onOpenSkillPicker?: (slot: number) => void;
  onClearSkillSlot?: (slot: number) => void;
  /** Fills empty attack skill 1 / buff 1 directly on the staged config without saving or messaging. */
  onFillEmptyPresetSlots?: (cfg: AutoPlayConfig) => void;
  onAutoPickSkills?: () => void;
  onResetAll?: () => void;
  onGoToTown?: () => void;
  onClose?: () => void;
  onSave?: () => void;
  onMessage?: (msg: string) => void;
  onDraftChange?: () => void;
}

/** Applies the MU Helper half of a quick preset, matching desktop MuHelperConfigWindow.cpp:592-675 line for line. */
export function applyMuHelperPresetConfig(
  cfg: AutoPlayConfig,
  preset: Exclude<UltimatePreset, 'custom'>,
  features: ClassFeatureFlags | undefined,
  isClassic: boolean,
): void {
  const comboAllowed = !!features?.combo && !isClassic;
  cfg.huntingRange = 6;
  cfg.obtainingRange = 8;
  cfg.useHealPotion = true;
  cfg.potionThreshold = 60;
  cfg.fallbackBasicAttack = true;
  cfg.useCombo = false;

  switch (preset) {
    case 'balanced':
      cfg.pickAllItems = true;
      cfg.pickSelectItems = false;
      break;
    case 'partyBuff':
      cfg.supportParty = !!features?.party;
      cfg.autoHealParty = !!features?.autoHeal;
      cfg.healPartyThreshold = features?.autoHeal ? 60 : 0;
      cfg.buffDuration = true;
      cfg.buffDurationParty = !!features?.party;
      cfg.buffCastInterval = 15;
      cfg.potionThreshold = 70;
      cfg.pickAllItems = false;
      cfg.pickSelectItems = true;
      cfg.pickJewel = true;
      cfg.pickZen = true;
      break;
    case 'bossHunt':
      cfg.longRangeCounterAttack = true;
      cfg.useSelfDefense = true;
      cfg.potionThreshold = 70;
      cfg.repairItem = true;
      cfg.pickAllItems = false;
      cfg.pickSelectItems = true;
      cfg.pickJewel = true;
      cfg.pickExcellent = true;
      cfg.pickAncient = !isClassic;
      if (comboAllowed && cfg.skills[0] > 0 && cfg.skills[1] > 0 && cfg.skills[2] > 0) {
        cfg.useCombo = true;
      }
      break;
    case 'afkFarm':
      cfg.returnToOriginalPosition = true;
      cfg.maxSecondsAway = 10;
      cfg.repairItem = true;
      cfg.pickAllItems = true;
      cfg.pickSelectItems = false;
      break;
  }
}

export function formatDuration(ms: number): string {
  const totalSec = Math.max(0, Math.floor(ms / 1000));
  const h = Math.floor(totalSec / 3600);
  const m = Math.floor((totalSec % 3600) / 60);
  const s = totalSec % 60;
  return `${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}`;
}

export function perHour(value: number, elapsedMs: number): number {
  if (elapsedMs <= 0) return 0;
  return Math.round((value * 3600000) / elapsedMs);
}

const tx = (en: string, vi: string): string => (currentLanguage() === 'vi' ? vi : en);

function escapeHtml(value: string): string {
  return value.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
}

const PRE_BITS = SkillActivation.ON_MOBS_NEARBY | SkillActivation.ON_MOBS_ATTACKING;
const SUB_BITS = [
  SkillActivation.ON_MORE_THAN_TWO_MOBS,
  SkillActivation.ON_MORE_THAN_THREE_MOBS,
  SkillActivation.ON_MORE_THAN_FOUR_MOBS,
  SkillActivation.ON_MORE_THAN_FIVE_MOBS,
] as const;
const SUB_MASK = SUB_BITS.reduce((a, b) => a | b, 0);

const HNMO_TABS_CSS = `
#panel.hnmo-onepage-panel {
  width: 360px !important;
  height: 429px !important;
  padding: 0 !important;
  margin: 0 !important;
  background: none !important;
  decorator: none !important;
  border: none !important;
  box-shadow: none !important;
  overflow: hidden !important;
}
#panel.hnmo-onepage-panel > :not(#hnmo_autoplay_onepage) {
  display: none !important;
}
.hnmo-onepage {
  --ap-metal: linear-gradient(135deg, #f4f7fa 0%, #7e8a97 22%, #4a545f 55%, #9fabb6 100%);
  --ap-line: #7d8995;
  --ap-line-soft: #566270;
  --ap-ground: linear-gradient(180deg, #1c232b 0%, #14181d 100%);
  --ap-header-bg: linear-gradient(180deg, #33485c 0%, #1a2733 100%);
  --ap-tab-active-bg: linear-gradient(180deg, #16222e 0%, #2f6596 100%);
  --ap-btn-bg: linear-gradient(180deg, #4d83b3 0%, #2b5f90 100%);
  --ap-accent: #2f6a9e;
  --ap-accent-bright: #6fb4ee;
  --ap-text: #ffffff;
  --ap-muted: #d3dae1;
  --ap-gold: #ffffff;
  position: relative;
  width: 100%;
  height: 100%;
  display: flex;
  flex-direction: column;
  box-sizing: border-box;
  padding: 5px;
  background: var(--ap-ground) padding-box, var(--ap-metal) border-box;
  border: 2px solid transparent;
  outline: 2px solid #0b0a09;
  outline-offset: -5px;
  color: var(--ap-text);
  font-family: 'Segoe UI', Tahoma, Arial, sans-serif;
  font-size: 12px;
  line-height: 1.3;
  user-select: none;
  overflow: hidden;
}
.hnmo-onepage::after {
  content: '';
  position: absolute;
  inset: 4px;
  border: 1px solid var(--ap-line-soft);
  pointer-events: none;
}
.hnmo-onepage.hnmo-theme-red {
  --ap-metal: linear-gradient(135deg, #f3ddc9 0%, #a5764d 22%, #4e3322 55%, #a87b50 100%);
  --ap-line: #a67a4f;
  --ap-line-soft: #6d5038;
  --ap-ground: linear-gradient(180deg, #1f1411 0%, #15100d 100%);
  --ap-header-bg: linear-gradient(180deg, #7a1a10 0%, #3a0d08 100%);
  --ap-tab-active-bg: linear-gradient(180deg, #1c0f0b 0%, #7c2c17 100%);
  --ap-btn-bg: linear-gradient(180deg, #d0593a 0%, #a83617 100%);
  --ap-accent: #b23f1e;
  --ap-accent-bright: #ff7c47;
  --ap-muted: #e4dbd2;
}
.hnmo-onepage.hnmo-theme-classic {
  --ap-metal: linear-gradient(135deg, #f6efdf 0%, #a89264 22%, #4d4230 55%, #a48d5c 100%);
  --ap-line: #a8905c;
  --ap-line-soft: #6f6144;
  --ap-ground: linear-gradient(180deg, #1e1913 0%, #15120e 100%);
  --ap-header-bg: linear-gradient(180deg, #5c2420 0%, #2c1411 100%);
  --ap-tab-active-bg: linear-gradient(180deg, #1c1310 0%, #722420 100%);
  --ap-btn-bg: linear-gradient(180deg, #c04b44 0%, #952822 100%);
  --ap-accent: #9f2a24;
  --ap-accent-bright: #ee5a4b;
}
.hnmo-ap-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 5px;
  padding: 6px 6px 6px 10px;
  background: var(--ap-header-bg);
  border-bottom: 1px solid var(--ap-line);
  flex: 0 0 auto;
}
.hnmo-ap-title {
  font-family: Georgia, 'Times New Roman', serif;
  font-size: 16px;
  font-weight: 700;
  color: #ffffff;
  text-shadow: 1px 1px 0 #000000, 0 0 3px #000000;
  white-space: nowrap;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
}
.hnmo-ap-head-right {
  display: flex;
  align-items: center;
  gap: 5px;
  flex: 0 0 auto;
}
.hnmo-ap-status {
  font-size: 11px;
  font-weight: 600;
  color: #ffffff;
  white-space: nowrap;
}
.hnmo-ap-status.on {
  color: #8ef06a;
}
.hnmo-ap-run-btn {
  border: 1px solid var(--ap-line);
  border-radius: 0 !important;
  background: var(--ap-btn-bg);
  color: #ffffff;
  font-size: 11.5px;
  font-weight: 700;
  padding: 4px 9px;
  cursor: pointer;
  white-space: nowrap;
}
.hnmo-ap-close-btn {
  border: none;
  background: transparent;
  color: #ffffff;
  font-size: 18px;
  font-weight: 700;
  line-height: 1;
  padding: 2px 4px;
  flex: 0 0 auto;
  cursor: pointer;
}
.hnmo-ap-close-btn:hover { color: #ffffff; }
.hnmo-ap-tabs {
  display: flex;
  align-items: stretch;
  border-bottom: 1px solid var(--ap-line);
  flex: 0 0 auto;
}
.hnmo-ap-tab {
  flex: 1 1 0;
  border: none;
  border-radius: 0 !important;
  border-bottom: 3px solid transparent;
  background: transparent;
  color: #ffffff;
  font-size: 11.5px;
  font-weight: 600;
  padding: 7px 2px 5px;
  cursor: pointer;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
  text-align: center;
}
.hnmo-ap-tab:hover { color: #ffffff; }
.hnmo-ap-tab.active {
  background: var(--ap-tab-active-bg);
  color: #ffffff;
  font-weight: 700;
  border-bottom-color: var(--ap-accent-bright);
}
.hnmo-ap-scroll {
  flex: 1 1 auto;
  min-height: 0;
  overflow-y: auto;
  overflow-x: hidden;
  padding: 6px 12px 8px;
  display: flex;
  flex-direction: column;
  gap: 5px;
}
.hnmo-ap-scroll::-webkit-scrollbar { width: 6px; }
.hnmo-ap-scroll::-webkit-scrollbar-track { background: #0c0b0a; }
.hnmo-ap-scroll::-webkit-scrollbar-thumb { background: var(--ap-line); }
.hnmo-sec-title {
  border-left: 3px solid var(--ap-accent-bright);
  padding-left: 7px;
  font-size: 12.5px;
  font-weight: 700;
  color: #ffffff;
  margin: 2px 0;
}
.hnmo-col { display: flex; flex-direction: column; gap: 6px; }
.hnmo-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  min-height: 24px;
}
.hnmo-row.clickable { cursor: pointer; }
.hnmo-row.disabled { opacity: 0.45; cursor: not-allowed; }
.hnmo-lbl-wrap {
  display: flex;
  flex-direction: column;
  gap: 1px;
  min-width: 0;
  flex: 1 1 auto;
}
.hnmo-label {
  font-size: 12px;
  font-weight: 700;
  color: var(--ap-text);
  word-break: break-word;
}
.hnmo-sublabel {
  font-size: 10.5px;
  color: var(--ap-muted);
}
.hnmo-switch {
  position: relative;
  width: 36px;
  height: 19px;
  border-radius: 999px;
  background: #2b2622;
  border: 1px solid #8b857c;
  flex: 0 0 auto;
  transition: background 0.12s, border-color 0.12s;
  box-sizing: border-box;
}
.hnmo-switch::after {
  content: '';
  position: absolute;
  top: 2px;
  left: 2px;
  width: 13px;
  height: 13px;
  border-radius: 50%;
  background: #c9c0b3;
  transition: transform 0.12s, background 0.12s;
}
.hnmo-switch.on {
  background: var(--ap-accent);
  border-color: var(--ap-accent-bright);
}
.hnmo-switch.on::after {
  transform: translateX(17px);
  background: #ffffff;
}
.hnmo-slots-4 {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 6px;
}
.hnmo-slots-3 {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 6px;
}
.hnmo-slot-card {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 4px;
}
.hnmo-slot-card.disabled { opacity: 0.45; }
.hnmo-slot-btn-wrap { position: relative; width: 42px; height: 42px; }
.hnmo-slot-btn {
  width: 42px;
  height: 42px;
  display: flex;
  align-items: center;
  justify-content: center;
  background: #0a0908;
  border: 1px solid var(--ap-line);
  border-radius: 0 !important;
  color: #ffffff;
  font-size: 18px;
  font-weight: 400;
  cursor: pointer;
  padding: 0;
}
.hnmo-slot-btn:hover:not(:disabled) { border-color: var(--ap-accent-bright); }
.hnmo-slot-ico {
  width: 25px;
  height: 35px;
  background-size: contain;
  background-repeat: no-repeat;
  background-position: center;
  display: flex;
  align-items: center;
  justify-content: center;
}
.hnmo-slot-plus {
  font-size: 18px;
  color: #e5ecf4;
  line-height: 1;
}
.hnmo-slot-title {
  font-size: 10px;
  color: var(--ap-muted);
  text-align: center;
  line-height: 1.15;
}
.hnmo-slot-clr {
  position: absolute;
  top: -4px;
  right: -4px;
  width: 15px;
  height: 15px;
  border-radius: 50%;
  border: 1px solid #ef4444;
  background: #7f1d1d;
  color: #ffffff;
  font-size: 10px;
  line-height: 1;
  padding: 0;
  cursor: pointer;
}
#hnmo_autoplay_onepage .hnmo-btn, #hnmo_autoplay_onepage .hnmo-preset-btn, #hnmo_autoplay_onepage .hnmo-seg {
  border: 1px solid var(--ap-line);
  border-radius: 0 !important;
  background: #16130f;
  color: var(--ap-text);
  font-size: 11px;
  font-weight: 600;
  padding: 5px 9px;
  cursor: pointer;
}
.hnmo-btn:hover:not(:disabled), .hnmo-preset-btn:hover:not(:disabled), .hnmo-seg:hover:not(:disabled) {
  border-color: var(--ap-accent-bright);
}
:is(.hnmo-btn, .hnmo-preset-btn, .hnmo-seg).active {
  background: var(--ap-accent);
  border-color: var(--ap-accent-bright);
  color: #ffffff;
}
:is(.hnmo-btn, .hnmo-preset-btn, .hnmo-seg, .hnmo-step-btn):disabled {
  opacity: 0.45;
  cursor: not-allowed;
}
.hnmo-btn-full { width: 100%; text-align: center; }
.hnmo-stepper {
  display: inline-flex;
  align-items: center;
  background: #0a0908;
  border: 1px solid var(--ap-line);
  border-radius: 0 !important;
  overflow: hidden;
}
.hnmo-step-btn {
  width: 26px;
  height: 22px;
  border: none;
  background: transparent;
  color: var(--ap-gold);
  font-size: 14px;
  font-weight: 700;
  cursor: pointer;
  padding: 0;
}
.hnmo-step-val {
  min-width: 38px;
  text-align: center;
  font-size: 11px;
  font-weight: 700;
  color: #ffffff;
}
.hnmo-num, .hnmo-text, .hnmo-sel {
  background: #070b10;
  border: 1px solid var(--ap-line);
  border-radius: 0 !important;
  color: #ffffff;
  font-size: 11.5px;
  padding: 3px 6px;
  box-sizing: border-box;
}
.hnmo-num { width: 54px; text-align: center; }
.hnmo-text { flex: 1 1 auto; min-width: 0; }
.hnmo-sel { width: 100%; }
.hnmo-grid-2 {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 6px 10px;
}
.hnmo-subbox {
  background: rgba(255, 255, 255, 0.025);
  border: 1px solid var(--ap-line-soft);
  padding: 6px 8px;
  display: flex;
  flex-direction: column;
  gap: 5px;
}
.hnmo-segs { display: flex; flex-wrap: wrap; gap: 4px; }
.hnmo-seg { padding: 3px 7px; font-size: 10.5px; }
.hnmo-col[data-ap-section="loot"] { gap: 4px; }
.hnmo-extra-list {
  min-height: 36px;
  max-height: 96px;
  overflow-y: auto;
  background: #070b10;
  border: 1px solid var(--ap-line-soft);
  padding: 3px 4px;
  display: flex;
  flex-direction: column;
  gap: 2px;
}
.hnmo-extra-chip {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: 2px 6px;
  background: #16130f;
  font-size: 11px;
}
.hnmo-extra-chip button {
  all: unset;
  cursor: pointer;
  color: #f87171;
  font-weight: 700;
  padding: 0 3px;
}
.hnmo-stats-list {
  display: flex;
  flex-direction: column;
  gap: 4px;
}
.hnmo-stat-line {
  display: flex;
  justify-content: space-between;
  align-items: center;
  font-size: 11.5px;
}
.hnmo-stat-line span { color: var(--ap-text); }
.hnmo-stat-line b { color: #ffffff; font-weight: 700; }
.hnmo-btn-left { align-self: flex-start; }
.hnmo-onepage button, .hnmo-onepage input, .hnmo-onepage select { font-family: inherit; }
.hnmo-badge {
  white-space: nowrap;
  margin-left: 5px;
  font-size: 9px;
  font-weight: 700;
  padding: 1px 4px;
  background: rgba(230, 193, 90, 0.16);
  color: var(--ap-gold);
}
.hnmo-badge-off { background: rgba(148, 163, 184, 0.16); color: #94a3b8; }
.hnmo-ap-foot {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  padding: 8px 12px;
  border-top: 1px solid var(--ap-line);
  flex: 0 0 auto;
}
.hnmo-ap-hint {
  font-size: 10px;
  color: var(--ap-muted);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}
.hnmo-ap-foot-btns {
  display: flex;
  align-items: center;
  gap: 6px;
  flex: 0 0 auto;
}
.hnmo-ap-btn-ghost {
  border: 1px solid var(--ap-line);
  border-radius: 0 !important;
  background: #16130f;
  color: var(--ap-text);
  font-size: 11.5px;
  font-weight: 600;
  padding: 4px 12px;
  cursor: pointer;
}
.hnmo-ap-btn-primary {
  border: 1px solid var(--ap-line);
  border-radius: 0 !important;
  background: var(--ap-btn-bg);
  color: #ffffff;
  font-size: 12px;
  font-weight: 700;
  padding: 5px 14px;
  cursor: pointer;
}
.hnmo-ap-btn-ghost:hover, .hnmo-ap-btn-primary:hover { filter: brightness(1.1); }
.hnmo-divider {
  border-top: 1px solid var(--ap-line-soft);
  margin: 4px 0;
}
.hnmo-split {
  display: flex;
  gap: 6px;
}
.hnmo-split label { flex: 1 1 0; min-width: 0; display: flex; flex-direction: column; gap: 2px; white-space: nowrap; }
.hnmo-split .hnmo-num { width: 100%; }
.hnmo-sublabel.hnmo-warn { color: #ffc46b; }
.hnmo-check-hidden {
  position: absolute;
  opacity: 0;
  width: 0;
  height: 0;
  pointer-events: none;
}
`;

export class AutoPlayHnmoTabs {
  private configRoot: ShadowRoot | HTMLElement | null = null;
  private onePageEl: HTMLElement | null = null;
  private scrollEl: HTMLElement | null = null;
  private panelEl: HTMLElement | null = null;
  private stopPrefs: (() => void) | null = null;

  private draft: AutoPlayExtrasSettings;
  private extraItemInput = '';
  private extraItemError = '';
  private activeTab: AutoPlayTabId = 0;
  /** Shares that don't make 100 yet; only complete ones go to the server. */
  private splitDraft: AutoPlaySplit | null = null;
  private hydratedFromPrefs = false;
  private townTouched = false;
  private readonly touchedOffLevel = new Set<'retreatHpPercent' | 'autoReturnAfterDeath' | 'stopAfterMinutes' | 'autoDepositJewels' | 'useSdPotion'>();
  private pendingSaveBeforeReply = false;

  constructor(private readonly host: AutoPlayHnmoTabsHost) {
    this.draft = this.cloneSettings();
  }

  private cloneSettings(): AutoPlayExtrasSettings {
    return { ...this.host.extras.settings, patrolSpots: [...this.host.extras.settings.patrolSpots] };
  }

  resetDraft(): void {
    this.draft = this.cloneSettings();
  }

  private hydrateFromServerPrefsOnce(): void {
    const prefs = this.host.prefs;
    if (!prefs || !prefs.hasServerReply || this.hydratedFromPrefs) return;
    this.hydratedFromPrefs = true;
    const s = prefs.state;
    const nextDraft: AutoPlayExtrasSettings = { ...this.draft, patrolSpots: [...this.draft.patrolSpots] };
    if (!this.touchedOffLevel.has('retreatHpPercent') && typeof s.retreatBelowHpPercent === 'number') {
      nextDraft.retreatHpPercent = s.retreatBelowHpPercent;
    }
    if (!this.touchedOffLevel.has('autoReturnAfterDeath') && typeof s.returnAfterDeath === 'boolean') {
      nextDraft.autoReturnAfterDeath = s.returnAfterDeath;
    }
    if (!this.touchedOffLevel.has('stopAfterMinutes') && typeof s.autoStopMinutes === 'number') {
      nextDraft.stopAfterMinutes = s.autoStopMinutes;
    }
    if (!this.touchedOffLevel.has('autoDepositJewels') && typeof s.jewelsToVault === 'boolean') {
      nextDraft.autoDepositJewels = s.jewelsToVault;
    }
    if (!this.touchedOffLevel.has('useSdPotion') && typeof s.useSdPotion === 'boolean') {
      nextDraft.useSdPotion = s.useSdPotion;
    }
    if (!this.townTouched && typeof s.townTripForPotionsAndRepair === 'boolean') {
      nextDraft.returnWhenOutOfPotions = s.townTripForPotionsAndRepair;
      nextDraft.returnWhenBagFull = s.townTripForPotionsAndRepair;
      nextDraft.sellJunk = s.townTripForPotionsAndRepair;
    }
    this.draft = nextDraft;
    this.host.extras.save?.({ ...nextDraft, patrolSpots: [...nextDraft.patrolSpots] });
    if (this.pendingSaveBeforeReply) {
      this.pendingSaveBeforeReply = false;
      this.syncOffLevelPrefs();
    }
  }

  private markOffLevelTouched(key: string): void {
    if (key === 'returnWhenOutOfPotions' || key === 'returnWhenBagFull' || key === 'sellJunk') {
      this.townTouched = true;
    } else if (
      key === 'retreatHpPercent'
      || key === 'autoReturnAfterDeath'
      || key === 'stopAfterMinutes'
      || key === 'autoDepositJewels'
      || key === 'useSdPotion'
    ) {
      this.touchedOffLevel.add(key);
    }
  }

  private syncOffLevelPrefs(): void {
    const prefs = this.host.prefs;
    if (!prefs) return;
    if (!prefs.hasServerReply) {
      this.pendingSaveBeforeReply = true;
      return;
    }
    const d = this.draft;
    const fields: Parameters<AutoPlayPrefsClient['syncOffLevelSettings']>[0] = {
      retreatBelowHpPercent: d.retreatHpPercent,
      returnAfterDeath: d.autoReturnAfterDeath,
      autoStopMinutes: d.stopAfterMinutes,
      jewelsToVault: d.autoDepositJewels,
      useSdPotion: d.useSdPotion,
    };
    if (this.townTouched || typeof prefs.state.townTripForPotionsAndRepair === 'boolean') {
      fields.townTripForPotionsAndRepair = Boolean(d.returnWhenOutOfPotions || d.returnWhenBagFull || d.sellJunk);
    }
    prefs.syncOffLevelSettings(fields);
  }

  resetToDefaults(): void {
    this.draft = { ...defaultExtrasSettings(), patrolSpots: [] };
    this.extraItemInput = '';
    this.extraItemError = '';
    if (!this.badge('extrasTown').disabled) this.townTouched = true;
    this.touchedOffLevel.add('retreatHpPercent');
    this.touchedOffLevel.add('autoReturnAfterDeath');
    this.touchedOffLevel.add('stopAfterMinutes');
    this.touchedOffLevel.add('autoDepositJewels');
    this.touchedOffLevel.add('useSdPotion');
    this.render();
  }

  /**
   * "All OFF" beside the presets: turns off what a preset turns on. The player's skills, buffs, range, pick-up choices and
   * patrol spots stay as they are, typed values included; only "Reset" in the foot starts everything again.
   */
  turnExtrasOff(): void {
    this.captureInputs();
    this.draft = { ...defaultExtrasSettings(), patrolSpots: [...this.draft.patrolSpots] };
    if (!this.badge('extrasTown').disabled) this.townTouched = true;
    this.touchedOffLevel.add('retreatHpPercent');
    this.touchedOffLevel.add('autoReturnAfterDeath');
    this.touchedOffLevel.add('stopAfterMinutes');
    this.touchedOffLevel.add('autoDepositJewels');
    this.touchedOffLevel.add('useSdPotion');
    this.render();
  }

  currentDraft(): AutoPlayExtrasSettings {
    this.captureInputs();
    return { ...this.draft, patrolSpots: [...this.draft.patrolSpots] };
  }

  expandForTab(tab: number): void {
    const clamped = Math.max(0, Math.min(4, Math.floor(tab))) as AutoPlayTabId;
    if (this.activeTab !== clamped) {
      this.activeTab = clamped;
      this.render();
    }
  }

  scrollToSection(id: AutoPlaySectionId): void {
    const tabMap: Record<AutoPlaySectionId, AutoPlayTabId> = {
      combat: 0,
      recovery: 1,
      buffs: 1,
      loot: 2,
      patrol: 3,
      stats: 3,
    };
    const targetTab = tabMap[id] ?? 0;
    if (this.activeTab !== targetTab) {
      this.activeTab = targetTab;
      this.render();
    }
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
      configRoot.append(style);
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
    this.hydrateFromServerPrefsOnce();
    this.stopPrefs = this.host.prefs?.onChange(() => {
      this.hydrateFromServerPrefsOnce();
      this.render();
    }) ?? null;
    this.render();
    this.refitFooterLabels();
  }

  unmount(): void {
    this.stopPrefs?.();
    this.stopPrefs = null;
    this.panelEl?.classList.remove('hnmo-onepage-panel');
    this.onePageEl?.remove();
    this.configRoot = this.onePageEl = this.scrollEl = this.panelEl = null;
    this.activeTab = 0;
    this.splitDraft = null;
  }

  syncLabels(): void {}
  syncVisibility(activeTab: number): void {
    this.expandForTab(activeTab);
  }

  refreshContent(activeTab: number = this.activeTab): void {
    if (Number.isInteger(activeTab) && activeTab >= 0 && activeTab <= 4) {
      this.activeTab = activeTab as AutoPlayTabId;
    }
    this.render();
    this.refitFooterLabels();
  }

  syncActiveHeader(): void {
    const root = this.onePageEl;
    if (!root) return;
    const active = this.host.isActive?.() ?? false;
    const status = root.querySelector<HTMLElement>('.hnmo-ap-status');
    if (status) {
      status.classList.toggle('on', active);
      status.textContent = active
        ? tx(`Running ${formatDuration(this.host.extras.stats.elapsedMs)}`, `Đang chạy ${formatDuration(this.host.extras.stats.elapsedMs)}`)
        : tx('Off', 'Đang tắt');
    }
    const btn = root.querySelector<HTMLElement>('#uap-quick-toggle');
    if (btn) {
      btn.textContent = active ? tx('Stop', 'Dừng') : tx('Start', 'Chạy');
    }
  }

  refreshStatsOnly(): void {
    this.syncActiveHeader();
    if (!this.onePageEl || this.activeTab !== 3) return;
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
        return { disabled: true, tag: `<span class="hnmo-badge">${tx('VIP 2+', 'VIP CAO')}</span>` };
      }
      return { disabled: true, tag: `<span class="hnmo-badge">${tx('VIP ONLY', 'CHỈ VIP')}</span>` };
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
        return { disabled: true, tag: `<span class="hnmo-badge">${tx('VIP 2+', 'VIP CAO')}</span>` };
      }
      return { disabled: true, tag: `<span class="hnmo-badge">${tx('VIP ONLY', 'CHỈ VIP')}</span>` };
    }
    return { disabled: true, tag: `<span class="hnmo-badge hnmo-badge-off">${tx('ADMIN OFF', 'ĐÃ TẮT')}</span>` };
  }

  render(): void {
    const root = this.onePageEl;
    if (!root) return;
    const prevScroll = this.scrollEl?.scrollTop ?? 0;

    const season = currentSeason();
    root.classList.toggle('hnmo-theme-classic', season === 'classic');
    root.classList.toggle('hnmo-theme-red', season === 's9');
    root.classList.toggle('hnmo-theme-blue', season !== 's9' && season !== 'classic');

    const active = this.host.isActive?.() ?? false;
    const statusText = active
      ? tx(`Running ${formatDuration(this.host.extras.stats.elapsedMs)}`, `Đang chạy ${formatDuration(this.host.extras.stats.elapsedMs)}`)
      : tx('Off', 'Đang tắt');

    const tabs: { id: AutoPlayTabId; label: string }[] = [
      { id: 0, label: tx('Combat', 'Chiến đấu') },
      { id: 1, label: tx('Recovery', 'Hồi phục') },
      { id: 2, label: tx('Loot', 'Nhặt đồ') },
      { id: 3, label: tx('Advanced', 'Nâng cao') },
      { id: 4, label: tx('Presets', 'Mẫu lưu') },
    ];

    let bodyHtml = '';
    if (this.activeTab === 0) bodyHtml = this.renderCombatTab();
    else if (this.activeTab === 1) bodyHtml = this.renderRecoveryTab();
    else if (this.activeTab === 2) bodyHtml = this.renderLootTab();
    else if (this.activeTab === 3) bodyHtml = this.renderAdvancedTab();
    else bodyHtml = this.renderPresetsTab();

    root.innerHTML = `
      <div class="hnmo-ap-header">
        <span class="hnmo-ap-title">${tx('Auto Play', 'Tự động chơi')}</span>
        <div class="hnmo-ap-head-right">
          <span class="hnmo-ap-status${active ? ' on' : ''}">${statusText}</span>
          ${this.host.onToggleActive ? `<button type="button" id="uap-quick-toggle" class="hnmo-ap-run-btn">${active ? tx('Stop', 'Dừng') : tx('Start', 'Chạy')}</button>` : ''}
          <button type="button" id="hnmo-ap-close" class="hnmo-ap-close-btn" title="${tx('Close', 'Đóng')}">×</button>
        </div>
      </div>
      <div class="hnmo-ap-tabs" role="tablist">
        ${tabs.map((t) => `<button type="button" role="tab" aria-selected="${this.activeTab === t.id}" class="hnmo-ap-tab${this.activeTab === t.id ? ' active' : ''}" data-ap-tab="${t.id}">${t.label}</button>`).join('')}
      </div>
      <div class="hnmo-ap-scroll">${bodyHtml}</div>
      <div class="hnmo-ap-foot">
        <span class="hnmo-ap-hint">${tx('Applies to this character', 'Áp dụng cho nhân vật này')}</span>
        <div class="hnmo-ap-foot-btns">
          <button type="button" id="hnmo-ap-reset" class="hnmo-ap-btn-ghost">${tx('Reset', 'Đặt lại')}</button>
          <button type="button" id="hnmo-ap-save" class="hnmo-ap-btn-primary">${tx('Save', 'Lưu')}</button>
        </div>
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
      <div class="hnmo-slot-btn-wrap">
        <button type="button" class="hnmo-slot-btn" data-ap-slot="${slot}" title="${tip}"${disabled ? ' disabled' : ''}>
          <span class="hnmo-slot-ico" data-ap-slot-ico="${skillId}">${skillId > 0 ? '' : '<span class="hnmo-slot-plus">+</span>'}</span>
        </button>
        ${skillId > 0 && !disabled ? `<button type="button" class="hnmo-slot-clr" data-ap-slot-clr="${slot}" title="${tx('Clear', 'Xóa')}">×</button>` : ''}
      </div>
      <div class="hnmo-slot-title">${title}${tag}</div>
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
        <span class="hnmo-label">${label}</span>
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

  private renderCombatTab(): string {
    const cfg = this.host.config?.();
    const sel = this.host.selectedSkills?.() ?? [-1, -1, -1, -1, -1, -1];
    const feat = this.host.features ?? { skill3: true, combo: false, pet: false, party: false, autoHeal: false, drainLife: false };
    const d = this.draft;
    const autoPick = this.badge('autoPickSkills');
    const targ = this.badge('targetPriority');
    const spark = this.badge('sparkleGuide');
    const boss = this.badge('bossFocus');
    const hRange = this.muhBadge('huntingRange');
    const longCounter = this.muhBadge('longRangeCounterAttack');
    const retOrig = this.muhBadge('returnToOriginalPosition');
    const basicSk = this.muhBadge('basicSkill');
    const act1 = this.muhBadge('activationSkill1');
    const act2 = this.muhBadge('activationSkill2');
    const buffsB = this.muhBadge('buffs');
    const comboB = this.muhBadge('combo');
    const ravenB = this.muhBadge('darkRaven');
    const fallB = this.muhBadge('fallbackBasicAttack');
    const selfDef = this.muhBadge('selfDefense');

    const skillsHtml = `
      <div class="hnmo-sec-title">${tx('Skills', 'Kỹ năng')}</div>
      <div class="${feat.skill3 ? 'hnmo-slots-4' : 'hnmo-slots-3'}">
        ${this.renderSlotCard(0, tx('Basic', 'Đánh chính'), Math.max(0, sel[0]), basicSk.disabled, basicSk.tag)}
        ${this.renderSlotCard(1, tx('Skill 1', 'Kỹ năng 1'), Math.max(0, sel[1]), act1.disabled, act1.tag)}
        ${feat.skill3 ? this.renderSlotCard(2, tx('Skill 2', 'Kỹ năng 2'), Math.max(0, sel[2]), act2.disabled, act2.tag) : ''}
        ${this.renderSlotCard(3, tx('Support', 'Hỗ trợ'), Math.max(0, sel[3]), buffsB.disabled, buffsB.tag)}
      </div>
      <button type="button" id="uap-autopick-skills" class="hnmo-btn hnmo-btn-left"${autoPick.disabled ? ' disabled' : ''}>${tx('Auto-Pick Best Skills', 'Tự chọn kỹ năng tốt nhất')}${autoPick.tag}</button>
    `;

    const rangeHtml = cfg ? `
      <div class="hnmo-sec-title">${tx('Range', 'Phạm vi')}</div>
      <div class="hnmo-row${hRange.disabled ? ' disabled' : ''}">
        <span class="hnmo-label">${tx('Hunting range', 'Đánh trong tầm')}${hRange.tag}</span>
        <div class="hnmo-stepper">
          <button type="button" class="hnmo-step-btn" data-cfg-step="hunting:-1"${hRange.disabled ? ' disabled' : ''}>−</button>
          <span class="hnmo-step-val">${cfg.huntingRange} ${tx('tiles', 'ô')}</span>
          <button type="button" class="hnmo-step-btn" data-cfg-step="hunting:1"${hRange.disabled ? ' disabled' : ''}>+</button>
        </div>
      </div>
      ${cfgSwitchRow('returnToOriginalPosition', tx('Return to original spot', 'Về lại chỗ cũ') + retOrig.tag, cfg.returnToOriginalPosition, retOrig.disabled, tx('Return after moving > 8 tiles', 'Quay về sau khi đi xa hơn 8 ô'))}
      ${cfgSwitchRow('longRangeCounterAttack', tx('Long-distance counter attack', 'Đánh trả quái tầm xa') + longCounter.tag, cfg.longRangeCounterAttack, longCounter.disabled)}
      <div class="hnmo-divider"></div>
      ${feat.pet ? `${cfgSwitchRow('useDarkRaven', tx('Use pet', 'Dùng thú cưng') + ravenB.tag, cfg.useDarkRaven, ravenB.disabled, tx('Attack alongside owner', 'Tự đánh cùng chủ'))}
        <div class="hnmo-segs">
          <button type="button" class="hnmo-seg${cfg.darkRavenMode === PetAttackMode.CEASE ? ' active' : ''}" data-cfg-raven="${PetAttackMode.CEASE}"${ravenB.disabled ? ' disabled' : ''}>${tx('Cease', 'Ngừng')}</button>
          <button type="button" class="hnmo-seg${cfg.darkRavenMode === PetAttackMode.AUTO ? ' active' : ''}" data-cfg-raven="${PetAttackMode.AUTO}"${ravenB.disabled ? ' disabled' : ''}>${tx('Auto', 'Tự động')}</button>
          <button type="button" class="hnmo-seg${cfg.darkRavenMode === PetAttackMode.TOGETHER ? ' active' : ''}" data-cfg-raven="${PetAttackMode.TOGETHER}"${ravenB.disabled ? ' disabled' : ''}>${tx('Together', 'Cùng đánh')}</button>
        </div>` : ''}
      ${cfgSwitchRow('useSelfDefense', tx('Self-defense counterattack', 'Tự vệ khi bị người chơi đánh') + selfDef.tag, cfg.useSelfDefense, selfDef.disabled)}
      ${feat.combo && currentSeason() !== 'classic' ? cfgSwitchRow('useCombo', tx('Combo', 'Combo') + comboB.tag, cfg.useCombo, comboB.disabled) : ''}
      ${cfgSwitchRow('fallbackBasicAttack', tx('Basic attack fallback', 'Đánh thường dự phòng') + fallB.tag, cfg.fallbackBasicAttack, fallB.disabled)}
      <div class="hnmo-divider"></div>
      <label class="hnmo-row${retOrig.disabled ? ' disabled' : ''}">
        <span class="hnmo-lbl-wrap">
          <span class="hnmo-label">${tx('Return after (s)', 'Về chỗ cũ sau (s)')}</span>
          <span class="hnmo-sublabel">${tx('0 = immediately', '0 = về ngay')}</span>
        </span>
        <input type="number" class="hnmo-num" data-cfg-num="maxSecondsAway" min="0" max="999" value="${cfg.maxSecondsAway}"${retOrig.disabled ? ' disabled' : ''}/>
      </label>
      <div class="hnmo-col" style="gap:3px">
        <span class="hnmo-label">${tx('Target priority', 'Ưu tiên mục tiêu')}${targ.tag}</span>
        <select id="uap-target-priority" class="hnmo-sel"${targ.disabled ? ' disabled' : ''}>
          <option value="nearest"${d.targetPriority === 'nearest' ? ' selected' : ''}>${tx('Nearest monster', 'Quái gần nhất')}</option>
          <option value="aggroFirst"${d.targetPriority === 'aggroFirst' ? ' selected' : ''}>${tx('Aggro / attacking me first', 'Quái đang đánh mình trước')}</option>
          <option value="lowestHp"${d.targetPriority === 'lowestHp' ? ' selected' : ''}>${tx('Lowest HP first', 'Quái ít máu nhất trước')}</option>
        </select>
      </div>
      ${uapSwitchRow('sparkleGuide', tx('3D Sparkle Trail & Ring', 'Vệt sáng 3D & Vòng phạm vi') + spark.tag, d.sparkleGuide, spark.disabled)}
      ${uapSwitchRow('bossFocus', tx('World Boss Sparkle Guide', 'Dẫn đường Boss thế giới') + boss.tag, d.bossFocus, boss.disabled)}
      ${this.renderSkillCondBlock(1, tx('Skill 1 rule', 'Quy tắc KN 1'), cfg, act1.disabled)}
      ${feat.skill3 ? this.renderSkillCondBlock(2, tx('Skill 2 rule', 'Quy tắc KN 2'), cfg, act2.disabled) : ''}
    ` : '';

    return `<div class="hnmo-col" data-ap-section="combat">${skillsHtml}<div class="hnmo-divider"></div>${rangeHtml}</div>`;
  }

  private renderRecoveryTab(): string {
    const cfg = this.host.config?.();
    const sel = this.host.selectedSkills?.() ?? [-1, -1, -1, -1, -1, -1];
    const feat = this.host.features ?? { skill3: true, combo: false, pet: false, party: false, autoHeal: false, drainLife: false };
    const d = this.draft;
    const pot = this.badge('manaSdPotions');
    const surv = this.badge('survival');
    const town = this.badge('extrasTown');
    const healPot = this.muhBadge('autoHealPotion');
    const healSk = this.muhBadge('autoHealSkill');
    const drainB = this.muhBadge('drainLife');
    const buffsB = this.muhBadge('buffs');
    const partySup = this.muhBadge('partySupport');
    const partyHeal = this.muhBadge('partyHeal');

    return `<div class="hnmo-col" data-ap-section="recovery">
      <div class="hnmo-sec-title">${tx('Recovery & Survival', 'Hồi phục & Sinh tồn')}</div>
      ${cfg ? `
        ${cfgSwitchRow('useHealPotion', tx('Potion', 'Thuốc') + healPot.tag, cfg.useHealPotion, healPot.disabled)}
        <label class="hnmo-row${healPot.disabled ? ' disabled' : ''}"><span class="hnmo-label">${tx('Drink HP below (%)', 'Uống máu khi còn dưới (%)')}</span><input type="number" class="hnmo-num" data-cfg-num="potionThreshold" min="0" max="100" step="10" value="${cfg.potionThreshold}"${healPot.disabled ? ' disabled' : ''}/></label>
        ${feat.autoHeal ? `${cfgSwitchRow('autoHeal', tx('Auto heal skill', 'Kỹ năng tự hồi máu') + healSk.tag, cfg.autoHeal, healSk.disabled)}
          <label class="hnmo-row${healSk.disabled ? ' disabled' : ''}"><span class="hnmo-label">${tx('Heal skill HP <= (%)', 'Hồi máu khi HP <= (%)')}</span><input type="number" class="hnmo-num" data-cfg-num="healThreshold" min="0" max="100" step="10" value="${cfg.healThreshold}"${healSk.disabled ? ' disabled' : ''}/></label>` : ''}
        ${feat.drainLife ? `${cfgSwitchRow('useDrainLife', tx('Drain life skill', 'Hút sinh lực') + drainB.tag, cfg.useDrainLife, drainB.disabled)}
          <label class="hnmo-row${drainB.disabled ? ' disabled' : ''}"><span class="hnmo-label">${tx('Drain life HP <= (%)', 'Hút sinh lực HP <= (%)')}</span><input type="number" class="hnmo-num" data-cfg-num="healThreshold" min="0" max="100" step="10" value="${cfg.healThreshold}"${drainB.disabled ? ' disabled' : ''}/></label>` : ''}
      ` : ''}
      ${uapSwitchRow('useManaPotion', tx('Auto-drink Mana Potion', 'Tự uống Bình Mana') + pot.tag, d.useManaPotion, pot.disabled)}
      ${uapNumberRow('manaThreshold', tx('Drink mana below (%)', 'Uống mana khi còn dưới (%)'), d.manaThreshold, 0, 99, pot.disabled)}
      ${uapNumberRow('manaPotionsToBuy', tx('Mana potions to buy', 'Số Bình Mana cần mua'), d.manaPotionsToBuy, 0, 255, pot.disabled)}
      ${currentSeason() === 'classic' ? '' : uapSwitchRow('useSdPotion', tx('Auto-drink SD Potion', 'Tự uống Bình SD') + pot.tag, d.useSdPotion, pot.disabled)}
      ${currentSeason() === 'classic' ? '' : uapNumberRow('sdThreshold', tx('Drink SD below (%)', 'Uống SD khi còn dưới (%)'), d.sdThreshold, 0, 99, pot.disabled)}
      ${extrasSwitchRow('returnWhenOutOfPotions', tx('Back to town when out of HP potions', 'Về thành khi hết Bình Máu') + town.tag, d.returnWhenOutOfPotions, town.disabled)}
      ${extrasNumberRow('potionsToBuy', tx('Healing potions to buy', 'Số Bình Máu cần mua'), d.potionsToBuy, 0, 255, town.disabled)}
      ${uapNumberRow('retreatHpPercent', tx('Retreat when HP below (%)', 'Về thành khi máu dưới (%)') + surv.tag, d.retreatHpPercent, 0, 90, surv.disabled)}
      ${uapSwitchRow('autoReturnAfterDeath', tx('Auto-return after death', 'Tự quay lại sau khi chết') + surv.tag, d.autoReturnAfterDeath, surv.disabled)}
      <div class="hnmo-divider"></div>
      <div class="hnmo-sec-title" data-ap-section="buffs">${tx('Support & Party', 'Hỗ trợ & Nhóm')}</div>
      ${cfg ? `
        ${cfgSwitchRow('buffDuration', tx('Keep buffs', 'Giữ buff') + buffsB.tag, cfg.buffDuration, buffsB.disabled)}
        <div class="hnmo-slots-3">
          ${this.renderSlotCard(3, tx('Buff 1', 'Buff 1'), Math.max(0, sel[3]), buffsB.disabled)}
          ${this.renderSlotCard(4, tx('Buff 2', 'Buff 2'), Math.max(0, sel[4]), buffsB.disabled)}
          ${this.renderSlotCard(5, tx('Buff 3', 'Buff 3'), Math.max(0, sel[5]), buffsB.disabled)}
        </div>
        ${feat.party ? `
          ${cfgSwitchRow('supportParty', tx('Party support', 'Hỗ trợ tổ đội') + partySup.tag, cfg.supportParty, partySup.disabled)}
          ${feat.autoHeal ? cfgSwitchRow('autoHealParty', tx('Preference of party heal', 'Ưu tiên hồi máu đội') + partyHeal.tag, cfg.autoHealParty, partyHeal.disabled) : ''}
          ${feat.autoHeal ? `<label class="hnmo-row${partyHeal.disabled ? ' disabled' : ''}"><span class="hnmo-label">${tx('Party heal HP <= (%)', 'Hồi máu đội HP <= (%)')}</span><input type="number" class="hnmo-num" data-cfg-num="healPartyThreshold" min="0" max="100" step="10" value="${cfg.healPartyThreshold}"${partyHeal.disabled ? ' disabled' : ''}/></label>` : ''}
          ${cfgSwitchRow('buffDurationParty', tx('Buff all party members', 'Buff cho cả tổ đội') + partySup.tag, cfg.buffDurationParty, partySup.disabled)}
          <label class="hnmo-row${buffsB.disabled ? ' disabled' : ''}"><span class="hnmo-label">${tx('Buff cast interval (s)', 'Giãn cách buff (giây)')}</span><input type="number" class="hnmo-num" data-cfg-num="buffCastInterval" min="0" max="999" value="${cfg.buffCastInterval}"${buffsB.disabled ? ' disabled' : ''}/></label>
        ` : ''}
      ` : ''}
    </div>`;
  }

  private renderLootTab(): string {
    const cfg = this.host.config?.();
    const d = this.draft;
    const jwl = this.badge('jewelDeposit');
    const targ = this.badge('targetPriority');
    const town = this.badge('extrasTown');
    const oRange = this.muhBadge('obtainRange');
    const repB = this.muhBadge('autoRepair');
    const pickAllB = this.muhBadge('pickAllItems');
    const pickSelB = this.muhBadge('pickSelectItems');
    const pJewel = this.muhBadge('pickJewel');
    const pZen = this.muhBadge('pickZen');
    const pEx = this.muhBadge('pickExcellent');
    const pAnc = this.muhBadge('pickAncient');
    const pExtra = this.muhBadge('pickExtraItems');

    return `<div class="hnmo-col" data-ap-section="loot">
      <div class="hnmo-sec-title">${tx('Loot & Repair', 'Nhặt đồ & Sửa')}</div>
      ${cfg ? `
        <div class="hnmo-row${oRange.disabled ? ' disabled' : ''}">
          <span class="hnmo-label">${tx('Range', 'Tầm')}${oRange.tag}</span>
          <div class="hnmo-stepper">
            <button type="button" class="hnmo-step-btn" data-cfg-step="obtaining:-1"${oRange.disabled ? ' disabled' : ''}>−</button>
            <span class="hnmo-step-val">${cfg.obtainingRange} ${tx('tiles', 'ô')}</span>
            <button type="button" class="hnmo-step-btn" data-cfg-step="obtaining:1"${oRange.disabled ? ' disabled' : ''}>+</button>
          </div>
        </div>
        ${cfgSwitchRow('repairItem', tx('Repair item', 'Sửa đồ') + repB.tag, cfg.repairItem, repB.disabled)}
        ${cfgSwitchRow('pickAllItems', tx('Pick all nearby items', 'Nhặt mọi đồ gần') + pickAllB.tag, cfg.pickAllItems, pickAllB.disabled)}
        ${cfgSwitchRow('pickSelectItems', tx('Pick selected items', 'Nhặt đồ đã chọn') + pickSelB.tag, cfg.pickSelectItems, pickSelB.disabled)}
        <div class="hnmo-grid-2">
          ${cfgSwitchRow('pickJewel', tx('Jewel', 'Ngọc') + pJewel.tag, cfg.pickJewel, pJewel.disabled)}
          ${currentSeason() === 'classic' ? '' : cfgSwitchRow('pickAncient', tx('Ancient / Set', 'Đồ bộ thần') + pAnc.tag, cfg.pickAncient, pAnc.disabled)}
          ${cfgSwitchRow('pickZen', tx('Zen', 'Zen') + pZen.tag, cfg.pickZen, pZen.disabled)}
          ${cfgSwitchRow('pickExcellent', tx('Excellent', 'Đồ hoàn hảo') + pEx.tag, cfg.pickExcellent, pEx.disabled)}
        </div>
        ${cfgSwitchRow('pickExtraItems', tx('Add extra item', 'Thêm vật phẩm') + ` (${cfg.extraItems.length}/12)` + pExtra.tag, cfg.pickExtraItems, pExtra.disabled)}
        <div class="hnmo-row${pExtra.disabled ? ' disabled' : ''}">
          <input type="text" id="hnmo-extra-item-input" class="hnmo-text" maxlength="50" placeholder="${tx('Item name...', 'Tên vật phẩm...')}" value="${escapeHtml(this.extraItemInput)}"${pExtra.disabled ? ' disabled' : ''}/>
          <button type="button" id="hnmo-extra-add" class="hnmo-btn"${pExtra.disabled ? ' disabled' : ''}>${tx('Add', 'Thêm')}</button>
        </div>
        ${this.extraItemError ? `<div class="hnmo-sublabel" id="hnmo-extra-item-error" style="color:#ff8080">${escapeHtml(this.extraItemError)}</div>` : ''}
        <div class="hnmo-extra-list">
          ${cfg.extraItems.map((name, i) => `<div class="hnmo-extra-chip"><span>${escapeHtml(name)}</span><button type="button" data-cfg-del-item="${i}"${pExtra.disabled ? ' disabled' : ''}>×</button></div>`).join('')}
        </div>
      ` : ''}
      ${uapSwitchRow('autoDepositJewels', tx('Auto-deposit Jewels (Shift+B; /offlevel: safe zone only)', 'Tự gửi Ngọc (Shift+B; /offlevel: chỉ ở khu an toàn)') + jwl.tag, d.autoDepositJewels, jwl.disabled)}
      ${uapSwitchRow('prioritizeRareDrops', tx('Prioritize Rare Drops', 'Ưu tiên nhặt đồ hiếm') + targ.tag, d.prioritizeRareDrops, targ.disabled)}
      ${extrasSwitchRow('returnWhenBagFull', tx('Back to town when bag is full', 'Về thành khi túi đồ đầy') + town.tag, d.returnWhenBagFull, town.disabled)}
      ${extrasSwitchRow('sellJunk', tx('Sell junk in town', 'Bán đồ rác ở thành') + town.tag, d.sellJunk, town.disabled)}
    </div>`;
  }

  private renderAdvancedTab(): string {
    const d = this.draft;
    const stopT = this.badge('stopTimer');
    const town = this.badge('extrasTown');
    const alrt = this.badge('alerts');
    const pat = this.badge('patrol');
    const p = this.host.prefs?.state;
    const offLevelAllowed = Boolean(this.host.extras?.policy?.enabled) && this.host.offLevelAllowed?.() === true;
    const townTrip = d.returnWhenOutOfPotions || d.returnWhenBagFull || d.sellJunk;
    const retreatPct = d.retreatHpPercent > 0 ? d.retreatHpPercent : 25;

    const spotsHtml = d.patrolSpots.length === 0
      ? `<span class="hnmo-sublabel">${tx('No patrol spots saved.', 'Chưa lưu điểm tuần tra.')}</span>`
      : d.patrolSpots.map((s, idx) => `<div class="hnmo-sublabel">#${idx + 1} ${this.host.mapName(s.map)} (${s.x}, ${s.y})</div>`).join('');

    return `<div class="hnmo-col">
      <div class="hnmo-sec-title">${tx('Character Self-Care', 'Tự lo cho nhân vật')}</div>
      ${p?.allowAutoReset ? prefSwitchRow('autoReset', tx('Auto reset', 'Tự reset'), p.autoReset, tx('When the level and the cost for it are there', 'Khi đủ cấp và đủ chi phí')) : ''}
      ${p?.allowAutoReset ? `<label class="hnmo-row"><span class="hnmo-lbl-wrap"><span class="hnmo-label">${p.autoResetStopAt > 0 ? tx(`Stops at reset ${p.autoResetStopAt}`, `Dừng ở lần reset ${p.autoResetStopAt}`) : tx('Stops at reset (0 = no limit)', 'Dừng ở lần reset (0 = không giới hạn)')}</span></span><input type="number" class="hnmo-num" data-pref-num="autoResetStopAt" min="0" max="999999" value="${p.autoResetStopAt}"/></label>` : ''}
      ${p?.allowAutoStat ? prefSwitchRow('autoStatEnabled', tx('Auto add stats', 'Tự cộng điểm'), p.autoStatEnabled, p.autoStatEnabled ? '' : tx('You choose how the points are split', 'Mình chọn tỉ lệ chia điểm')) : ''}
      ${p?.allowAutoStat && p.autoStatEnabled ? this.renderSplitHtml(p) : ''}
      ${p?.allowAutoMapProgression ? prefSwitchRow('autoMapProgression', tx('Auto change map by level', 'Tự đổi map theo cấp'), p.autoMapProgression) : ''}
      <div class="hnmo-row${town.disabled ? ' disabled' : ' clickable'}" id="uap-town-trip">
        <span class="hnmo-lbl-wrap">
          <span class="hnmo-label">${tx('Trips to town for potions and repairs, sell junk', 'Về làng mua thuốc, sửa và bán đồ')}${town.tag}</span>
          <span class="hnmo-sublabel">${tx('Never sells jewels, excellent items or items from +7', 'Không bao giờ bán ngọc, đồ excellent, đồ từ +7')}</span>
        </span>
        ${switchPill(townTrip)}
      </div>
      ${extrasNumberRow('stopAfterMinutes', tx('Stop after (minutes, 0 = off)', 'Tự dừng sau (phút, 0 = tắt)') + stopT.tag, d.stopAfterMinutes, 0, 1440, stopT.disabled)}
      <button type="button" id="uap-go-town" class="hnmo-btn hnmo-btn-full"${town.disabled ? ' disabled' : ''}>${tx('Trip to Town Now', 'Về thành ngay')}${town.tag}</button>
      <div class="hnmo-sublabel">${tx('Returns to Potion Girl in Lorencia then comes back.', 'Về chỗ bán Bình Máu ở Lorencia rồi quay lại.')}</div>

      <div class="hnmo-divider"></div>
      <div class="hnmo-sec-title" data-ap-section="patrol">${tx('Safety & Events', 'An toàn và sự kiện')}</div>
      ${p?.allowAutoJoinEvents ? prefSwitchRow('autoJoinEvents', tx('Auto join events', 'Tự vào sự kiện'), p.autoJoinEvents, currentSeason() === 'classic' ? 'Blood Castle, Devil Square' : 'Blood Castle, Devil Square, Chaos Castle') : ''}
      ${p?.allowAntiPkRetreat ? prefSwitchRow('antiPkRetreat', tx('Get away from players who attack me', 'Tránh người chơi đang đánh mình'), p.antiPkRetreat, tx(`Retreat when HP falls below ${retreatPct}%`, `Rút về khi máu còn dưới ${retreatPct}%`)) : ''}
      ${p?.allowAfkSummary ? prefSwitchRow('afkSummary', tx('Summary when I come back', 'Tổng kết khi quay lại'), p.afkSummary, tx('Levels, Zen, rare items, deaths', 'Cấp, Zen, đồ hiếm, số lần chết')) : ''}
      ${extrasSwitchRow('alertOnDeath', tx('Alert when character dies', 'Báo khi nhân vật chết') + alrt.tag, Boolean(d.alertOnDeath), alrt.disabled)}
      ${extrasSwitchRow('alertOnBagFull', tx('Alert when bag is full', 'Báo khi túi đồ đầy') + alrt.tag, Boolean(d.alertOnBagFull), alrt.disabled)}
      ${uapSwitchRow('patrolEnabled', tx('Multi-spot patrol', 'Tuần tra nhiều điểm') + pat.tag, d.patrolEnabled, pat.disabled)}
      ${uapNumberRow('patrolIdleSeconds', tx('Switch spot idle (s)', 'Đổi điểm sau (giây)'), d.patrolIdleSeconds, 0, 120, pat.disabled)}
      <div id="uap-spots-list">${spotsHtml}</div>
      <div class="hnmo-row">
        <button type="button" id="uap-add-spot" class="hnmo-btn"${pat.disabled ? ' disabled' : ''}>${tx('+ Add Spot', '+ Lưu điểm')}</button>
        <button type="button" id="uap-clear-spots" class="hnmo-btn"${pat.disabled ? ' disabled' : ''}>${tx('Clear', 'Xóa điểm')}</button>
      </div>

      ${offLevelAllowed ? `<div class="hnmo-divider"></div>
      <div class="hnmo-sec-title" data-ap-section="offline">${tx('Auto Play after you leave the game', 'Tự động chơi khi đã thoát game')}</div>
      <div class="hnmo-sublabel">${tx(
        'Keep Auto Play running after you close the game. Your hunting skills, potions, buffs, item pickup, and return-to-spot settings stay active.',
        'Tiếp tục Tự động chơi sau khi thoát game. Kỹ năng săn quái, uống thuốc, buff, nhặt đồ và về chỗ cũ vẫn tiếp tục hoạt động.',
      )}</div>
      <button type="button" id="uap-offlevel-btn" class="hnmo-btn hnmo-btn-full">${tx('Auto Play after you leave the game', 'Tự động chơi khi đã thoát game')}</button>` : ''}

      <div class="hnmo-divider"></div>
      <div class="hnmo-sec-title" data-ap-section="stats">${tx('Statistics', 'Thống kê')}</div>
      <div id="uap-stats-body" class="hnmo-stats-list">${this.renderStatsHtml()}</div>
      <button type="button" id="uap-reset-stats" class="hnmo-btn hnmo-btn-full">${tx('Reset Stats', 'Đặt lại thống kê')}</button>
    </div>`;
  }

  private renderSplitHtml(state: Readonly<AutoPlayPrefsState>): string {
    const split = this.splitDraft ?? state;
    const labels = [tx('Str', 'Sức mạnh'), tx('Agi', 'Nhanh nhẹn'), tx('Vit', 'Thể lực'), tx('Ene', 'Năng lượng'), tx('Cmd', 'Thống lĩnh')];
    const keys = AUTO_PLAY_SPLIT_KEYS.filter((key) => key !== 'cmdPercent' || split.cmdPercent > 0 || this.host.features?.pet);
    const total = keys.reduce((sum, key) => sum + split[key], 0);
    return `<div class="hnmo-split">
      ${keys.map((key) => `<label><span class="hnmo-sublabel">${labels[AUTO_PLAY_SPLIT_KEYS.indexOf(key)]}</span><input type="text" inputmode="numeric" maxlength="3" class="hnmo-num" data-pref-split="${key}" value="${split[key]}"/></label>`).join('')}
    </div>
    <div class="hnmo-sublabel${total === 100 ? '' : ' hnmo-warn'}" id="uap-split-total">${total === 100
      ? tx('Shares in percent, 100 together', 'Tỉ lệ phần trăm, cộng lại đủ 100')
      : tx(`The shares have to make 100, now ${total}. Not saved yet.`, `Cộng lại phải đủ 100, đang là ${total}. Chưa lưu.`)}</div>`;
  }

  private renderPresetsTab(): string {
    const cfg = this.host.config?.();
    const d = this.draft;
    const pres = this.badge('presetsStats');
    const frB = this.muhBadge('autoAcceptFriend');
    const guB = this.muhBadge('autoAcceptGuild');

    const presetBtn = (id: Exclude<UltimatePreset, 'custom'>, label: string) =>
      `<button type="button" class="hnmo-preset-btn${d.preset === id ? ' active' : ''}" data-uap-preset="${id}"${pres.disabled ? ' disabled' : ''}>${label}</button>`;

    return `<div class="hnmo-col">
      <div class="hnmo-sec-title">${tx('Presets', 'Mẫu lưu')}</div>
      ${cfg ? `
        ${cfgSwitchRow('autoAcceptFriend', tx('Auto accept - Friend', 'Tự nhận lời - Bạn bè') + frB.tag, cfg.autoAcceptFriend, frB.disabled)}
        ${cfgSwitchRow('autoAcceptGuild', tx('Auto accept - Guild member', 'Tự nhận lời - Người cùng hội') + guB.tag, cfg.autoAcceptGuild, guB.disabled)}
      ` : ''}
      <div class="hnmo-grid-2" style="margin-top:4px">
        ${presetBtn('balanced', tx('Solo training', 'Tập luyện một mình'))}
        ${presetBtn('partyBuff', tx('Party buff', 'Buff tổ đội'))}
        ${presetBtn('bossHunt', tx('Boss hunt', 'Săn Boss'))}
        ${presetBtn('afkFarm', tx('AFK farm', 'Cày AFK'))}
        <button type="button" id="uap-reset-all" class="hnmo-preset-btn">${tx('All off', 'Tắt hết')}</button>
      </div>
    </div>`;
  }

  private renderStatsHtml(): string {
    const s = this.host.extras.stats;
    const row = (label: string, val: string) => `<div class="hnmo-stat-line"><span>${label}</span><b>${val}</b></div>`;
    return `
      ${row(tx('Session time', 'Thời gian chạy'), formatDuration(s.elapsedMs))}
      ${row(tx('Kills (/h)', 'Quái hạ'), `${s.kills.toLocaleString()} (${perHour(s.kills, s.elapsedMs).toLocaleString()}/h)`)}
      ${row(tx('EXP gained', 'EXP nhận được'), `${s.expGained.toLocaleString()} (${perHour(s.expGained, s.elapsedMs).toLocaleString()}/h)`)}
      ${row(tx('Zen gained', 'Zen nhận được'), s.zenGained.toLocaleString())}
      ${row(tx('Town trips', 'Số lần về thành'), s.townTrips.toLocaleString())}
    `;
  }

  private populateSkillIcons(root: HTMLElement): void {
    for (const ico of root.querySelectorAll<HTMLElement>('[data-ap-slot-ico]')) {
      const skillId = Number(ico.dataset.apSlotIco || 0);
      if (skillId <= 0) continue;
      const sprite = skillIconSprite(skillId, true);
      if (sprite) applyDecorator(ico, `image(${sprite})`);
    }
  }

  private bindEvents(root: HTMLElement): void {
    for (const tabBtn of root.querySelectorAll<HTMLButtonElement>('[data-ap-tab]')) {
      tabBtn.addEventListener('click', () => {
        this.captureInputs();
        const tab = Number(tabBtn.dataset.apTab) as AutoPlayTabId;
        this.activeTab = tab;
        this.host.onSelectTab?.(tab);
        this.render();
      });
    }
    root.querySelector('#uap-quick-toggle')?.addEventListener('click', () => {
      this.host.onToggleActive?.();
      this.render();
    });
    root.querySelector('#hnmo-ap-close')?.addEventListener('click', () => {
      if (this.host.onClose) this.host.onClose();
      else this.configRoot?.querySelector<HTMLElement>('#btn_exit')?.click();
    });
    root.querySelector('#hnmo-ap-reset')?.addEventListener('click', () => {
      this.host.onResetAll?.();
      this.render();
    });
    root.querySelector('#hnmo-ap-save')?.addEventListener('click', () => {
      this.captureInputs();
      this.syncOffLevelPrefs();
      if (this.host.onSave) this.host.onSave();
      else this.configRoot?.querySelector<HTMLElement>('#btn_save')?.click();
    });

    for (const btn of root.querySelectorAll<HTMLButtonElement>('[data-uap-preset]')) {
      btn.addEventListener('click', () => {
        this.captureInputs();
        const preset = btn.dataset.uapPreset as Exclude<UltimatePreset, 'custom'>;
        const cfg = this.host.config?.();
        if (cfg) {
          if (cfg.skills[0] <= 0 || cfg.buffs[0] <= 0) {
            this.host.onFillEmptyPresetSlots?.(cfg);
          }
          applyMuHelperPresetConfig(cfg, preset, this.host.features, currentSeason() === 'classic');
          this.host.onApplyConfig?.();
        }
        const applied = this.host.extras.applyPreset(preset);
        this.draft = { ...applied, patrolSpots: [...applied.patrolSpots] };
        if (!this.badge('extrasTown').disabled) this.townTouched = true;
        this.touchedOffLevel.add('retreatHpPercent');
        this.touchedOffLevel.add('autoReturnAfterDeath');
        this.touchedOffLevel.add('stopAfterMinutes');
        this.touchedOffLevel.add('autoDepositJewels');
        this.touchedOffLevel.add('useSdPotion');
        this.render();
        this.host.onMessage?.(tx(`Autoplay preset applied: ${preset}.`, `Đã áp dụng chế độ Autoplay: ${preset}.`));
      });
    }
    root.querySelector('#uap-reset-all')?.addEventListener('click', () => this.turnExtrasOff());
    root.querySelector('#uap-offlevel-btn')?.addEventListener('click', () => {
      this.captureInputs();
      this.syncOffLevelPrefs();
      this.host.onSendOffLevel?.();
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

    for (const input of root.querySelectorAll<HTMLInputElement>('input[data-pref-num="autoResetStopAt"]')) {
      input.addEventListener('change', () => {
        const prefs = this.host.prefs;
        if (!prefs) return;
        this.captureInputs();
        prefs.setAutoResetStopAt(Math.max(0, Math.min(999999, Math.floor(Number(input.value) || 0))));
      });
    }

    for (const input of root.querySelectorAll<HTMLInputElement>('input[data-pref-split]')) {
      input.addEventListener('input', () => { input.value = input.value.replace(/\D/g, ''); });
      input.addEventListener('change', () => {
        const prefs = this.host.prefs;
        if (!prefs) return;
        const { strPercent, agiPercent, vitPercent, enePercent, cmdPercent } = this.splitDraft ?? prefs.state;
        const split: AutoPlaySplit = { strPercent, agiPercent, vitPercent, enePercent, cmdPercent };
        split[input.dataset.prefSplit as keyof AutoPlaySplit] = Math.min(100, Number(input.value) || 0);
        const isComplete = AUTO_PLAY_SPLIT_KEYS.reduce((sum, key) => sum + split[key], 0) === 100;
        this.captureInputs();
        this.splitDraft = isComplete ? null : split;
        if (isComplete) prefs.setSplit(split);
        else this.render();
      });
    }
    root.querySelector('#uap-town-trip')?.addEventListener('click', () => {
      if (this.badge('extrasTown').disabled) return;
      this.captureInputs();
      const d = this.draft;
      const next = !(d.returnWhenOutOfPotions || d.returnWhenBagFull || d.sellJunk);
      d.returnWhenOutOfPotions = d.returnWhenBagFull = d.sellJunk = next;
      this.townTouched = true;
      const cfg = this.host.config?.();
      if (cfg && !this.muhBadge('autoRepair').disabled) cfg.repairItem = next;
      d.preset = 'custom';
      this.render();
      this.host.onDraftChange?.();
    });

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
          const next = !cfg[key];
          (cfg as unknown as Record<string, unknown>)[key] = next;
          if (key === 'pickAllItems' && next) cfg.pickSelectItems = false;
          if (key === 'pickSelectItems' && next) cfg.pickAllItems = false;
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
        if (cfg.extraItems.length >= 12) {
          this.extraItemError = tx('Maximum 12 extra items reached.', 'Đã đạt tối đa 12 vật phẩm.');
          this.render();
          return;
        }
        if (new TextEncoder().encode(name).length > 14) {
          this.extraItemError = tx(
            'Type a shorter part of the name, e.g. Harmony.',
            'Hãy gõ ngắn hơn, chỉ cần một phần tên, ví dụ Harmony.',
          );
          this.render();
          return;
        }
        this.extraItemError = '';
        cfg.extraItems = normalizeExtraItems([...cfg.extraItems, name]);
        this.extraItemInput = '';
        this.render();
        root.querySelector<HTMLElement>('.hnmo-extra-list')?.scrollIntoView?.({ block: 'nearest' });
      });
      for (const btn of root.querySelectorAll<HTMLButtonElement>('[data-cfg-del-item]')) {
        btn.addEventListener('click', () => {
          if (btn.disabled) return;
          this.captureInputs();
          cfg.extraItems.splice(Number(btn.dataset.cfgDelItem), 1);
          this.extraItemError = '';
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
        this.markOffLevelTouched(key);
        this.draft.preset = 'custom';
        this.render();
        this.host.onDraftChange?.();
      });
    }
    for (const input of root.querySelectorAll<HTMLInputElement>('input[data-extras-num]')) {
      input.addEventListener('input', () => { input.value = input.value.replace(/\D/g, ''); });
      input.addEventListener('change', () => {
        this.captureInputs();
        this.markOffLevelTouched(input.dataset.extrasNum ?? '');
        this.draft.preset = 'custom';
        this.host.onDraftChange?.();
      });
    }
    for (const input of root.querySelectorAll<HTMLInputElement>('input[data-uap-key]')) {
      input.addEventListener('input', () => {
        if (input.type !== 'checkbox') input.value = input.value.replace(/\D/g, '');
      });
      input.addEventListener('change', () => {
        this.captureInputs();
        this.markOffLevelTouched(input.dataset.uapKey ?? '');
        this.draft.preset = 'custom';
        if (input.type === 'checkbox') this.render();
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

function switchPill(checked: boolean): string {
  return `<span class="hnmo-switch${checked ? ' on' : ''}" aria-hidden="true"></span>`;
}

function prefSwitchRow(key: AutoPlayPrefSwitchKey, label: string, checked: boolean, sublabel = ''): string {
  return `<div class="hnmo-row clickable" data-pref-toggle="${key}">
    <span class="hnmo-lbl-wrap">
      <span class="hnmo-label">${label}</span>
      ${sublabel ? `<span class="hnmo-sublabel">${sublabel}</span>` : ''}
    </span>
    ${switchPill(checked)}
  </div>`;
}

function cfgSwitchRow(key: keyof AutoPlayConfig, label: string, checked: boolean, disabled = false, sublabel = ''): string {
  return `<div class="hnmo-row${disabled ? ' disabled' : ' clickable'}" data-cfg-toggle="${key}">
    <span class="hnmo-lbl-wrap">
      <span class="hnmo-label">${label}</span>
      ${sublabel ? `<span class="hnmo-sublabel">${sublabel}</span>` : ''}
    </span>
    ${switchPill(checked)}
  </div>`;
}

function extrasSwitchRow(key: string, label: string, checked: boolean, disabled: boolean): string {
  return `<div class="hnmo-row${disabled ? ' disabled' : ' clickable'}" data-extras-toggle="${key}">
    <span class="hnmo-label">${label}</span>
    ${switchPill(checked)}
  </div>`;
}

function extrasNumberRow(key: string, label: string, value: number, min: number, max: number, disabled: boolean): string {
  return `<label class="hnmo-row${disabled ? ' disabled' : ''}">
    <span class="hnmo-label">${label}</span>
    <input type="text" class="hnmo-num" data-extras-num="${key}" data-min="${min}" data-max="${max}" value="${value}" maxlength="${String(max).length}"${disabled ? ' disabled' : ''}/>
  </label>`;
}

function uapSwitchRow(key: string, label: string, checked: boolean, disabled: boolean): string {
  return `<label class="hnmo-row${disabled ? ' disabled' : ' clickable'}">
    <span class="hnmo-label">${label}</span>
    <input type="checkbox" data-uap-key="${key}"${checked ? ' checked' : ''}${disabled ? ' disabled' : ''} class="hnmo-check-hidden"/>
    ${switchPill(checked)}
  </label>`;
}

function uapNumberRow(key: string, label: string, value: number, min: number, max: number, disabled: boolean): string {
  return `<label class="hnmo-row${disabled ? ' disabled' : ''}">
    <span class="hnmo-label">${label}</span>
    <input type="number" class="hnmo-num" data-uap-key="${key}" value="${value}" min="${min}" max="${max}"${disabled ? ' disabled' : ''}/>
  </label>`;
}
