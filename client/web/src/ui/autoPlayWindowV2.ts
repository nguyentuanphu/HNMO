// Approved HNMO 1.1.0 Auto Play Window (game-pictures/ui-110-autoplay-approved/auto2.html).
// This is the ONLY self-drawn window allowed by the owner. All other windows keep native MU art.
// Uses existing AutoPlayConfig + AutoPlayExtras actions (no duplicate action layer).

import type { AutoPlayConfig } from '../game/autoPlayConfig.js';
import type { AutoPlayExtrasSettings, UltimateAutoPlayPolicy, UltimatePreset } from '../game/autoPlayExtras.js';
import {
  DEFAULT_SMART_LOOT_FILTER,
  getClassPresetsForSeason,
  getLootFilterTogglesForSeason,
  lootFilterStorageKey,
  parseLootFilter,
  serializeLootFilter,
  type MuClassCode,
  type SmartLootFilter,
} from './autoPlayPresetsAndLoot.js';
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
      recovery: {
        heading: 'Hồi phục và hỗ trợ',
        useHealPotion: 'Tự uống bình máu',
        healPotionSub: 'Dùng khi máu thấp hơn ngưỡng',
        autoHeal: 'Tự hồi máu (Elf)',
        autoHealParty: 'Tự hồi máu tổ đội (Elf)',
        buffDuration: 'Duy trì buff',
        buffDurationParty: 'Duy trì buff tổ đội',
        repairItem: 'Tự sửa trang bị',
        useManaPotion: 'Tự uống bình mana',
        useSdPotion: 'Tự uống bình SD',
        thresholdLabel: 'Ngưỡng',
      },
      pickup: {
        heading: 'Nhặt đồ',
        obtainingRange: 'Phạm vi nhặt đồ',
        tilesUnit: 'ô',
        pickAll: 'Nhặt tất cả vật phẩm',
        pickAllNote: 'Đang bật nhặt tất cả — các bộ lọc riêng bên dưới tạm tắt.',
        pickSelect: 'Chỉ nhặt nhóm đã chọn',
        pickJewel: 'Nhặt ngọc',
        pickZen: 'Nhặt Zen',
        pickAncient: 'Nhặt đồ thần (Ancient)',
        pickExcellent: 'Nhặt đồ hoàn hảo (Excellent)',
        pickExtra: 'Nhặt theo danh sách thêm',
        extraPlaceholder: 'Tên vật phẩm (vd: Chaos)',
        extraAdd: 'Thêm',
        prioritizeRare: 'Ưu tiên nhặt đồ hiếm',
      },
      advanced: {
        headingTown: 'Về làng và túi đồ',
        headingSafety: 'An toàn và thời gian',
        returnBagFull: 'Về làng khi túi đồ đầy',
        returnOutPotions: 'Về làng khi hết bình máu',
        potionsToBuy: 'Số bình máu mua mỗi lần',
        sellJunk: 'Tự bán đồ rác',
        sellJunkSub: 'Không bao giờ bán ngọc, đồ excellent, đồ từ +7',
        depositJewels: 'Tự cất ngọc vào Ngân hàng Ngọc',
        bossFocus: 'Ưu tiên đánh Boss',
        retreatHp: 'Rút lui khi máu dưới',
        autoReturnDeath: 'Tự quay lại bãi sau khi chết',
        alertDeath: 'Báo khi nhân vật chết',
        alertBagFull: 'Báo khi túi đồ đầy',
        stopAfter: 'Tự dừng sau',
        minutesUnit: 'phút',
        neverLabel: 'Không',
        autoAcceptFriend: 'Tự chấp nhận kết bạn',
        autoAcceptGuild: 'Tự chấp nhận vào bang',
      },
      presets: {
        heading: 'Chọn mẫu thiết lập',
        byClassHeading: 'Mẫu theo lớp nhân vật',
        balanced: 'Cân bằng',
        balancedSub: 'Tự về làng, cất ngọc, ưu tiên đồ hiếm',
        afkFarm: 'Treo bãi lâu dài',
        afkFarmSub: 'Tập trung farm ổn định, tự mua thuốc',
        bossHunt: 'Săn Boss',
        bossHuntSub: 'Ưu tiên Boss và đồ giá trị cao',
        custom: 'Tùy chỉnh',
        customSub: 'Giữ thiết lập riêng của bạn',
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
      presets: 'Presets',
    } as Record<AutoPlayV2TabId, string>,
    combat: {
      skillsHeading: 'Skills',
      slotMain: 'Main',
      slotSkill1: 'Skill 1',
      slotSkill2: 'Skill 2',
      slotBuff: 'Buff',
      autoPickBest: 'Auto-pick best skills',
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
    recovery: {
      heading: 'Recovery and support',
      useHealPotion: 'Auto HP potion',
      healPotionSub: 'Drink when HP falls below threshold',
      autoHeal: 'Auto heal (Elf)',
      autoHealParty: 'Auto heal party (Elf)',
      buffDuration: 'Keep buffs active',
      buffDurationParty: 'Keep party buffs active',
      repairItem: 'Auto repair gear',
      useManaPotion: 'Auto mana potion',
      useSdPotion: 'Auto SD potion',
      thresholdLabel: 'Threshold',
    },
    pickup: {
      heading: 'Pick up',
      obtainingRange: 'Pick up range',
      tilesUnit: 'tiles',
      pickAll: 'Pick all items',
      pickAllNote: 'Pick all is on — single filters below are inactive.',
      pickSelect: 'Only selected groups',
      pickJewel: 'Pick jewels',
      pickZen: 'Pick Zen',
      pickAncient: 'Pick Ancient items',
      pickExcellent: 'Pick Excellent items',
      pickExtra: 'Pick custom list',
      extraPlaceholder: 'Item name (e.g. Chaos)',
      extraAdd: 'Add',
      prioritizeRare: 'Prioritize rare drops',
    },
    advanced: {
      headingTown: 'Town and bag',
      headingSafety: 'Safety and timer',
      returnBagFull: 'Return to town when bag is full',
      returnOutPotions: 'Return to town when out of potions',
      potionsToBuy: 'HP potions to buy per trip',
      sellJunk: 'Auto sell junk items',
      sellJunkSub: 'Never sells jewels, excellent, or +7+ items',
      depositJewels: 'Auto deposit jewels to Jewel Bank',
      bossFocus: 'Focus bosses',
      retreatHp: 'Retreat when HP below',
      autoReturnDeath: 'Auto return after death',
      alertDeath: 'Alert on death',
      alertBagFull: 'Alert when bag is full',
      stopAfter: 'Stop after',
      minutesUnit: 'min',
      neverLabel: 'Never',
      autoAcceptFriend: 'Auto accept friend requests',
      autoAcceptGuild: 'Auto accept guild invites',
    },
    presets: {
      heading: 'Choose a preset',
      byClassHeading: 'By class',
      balanced: 'Balanced',
      balancedSub: 'Town trips, jewel bank, rare pickup',
      afkFarm: 'Long AFK farm',
      afkFarmSub: 'Steady farming with auto restock',
      bossHunt: 'Boss hunt',
      bossHuntSub: 'Focus bosses and high-value drops',
      custom: 'Custom',
      customSub: 'Keep your own settings',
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
  spriteName?: string;
}

const SKILL_ATLAS_FILES: Record<string, string> = {
  skill: '/data/Interface/newui_skill.jpg',
  skill2: '/data/Interface/newui_skill2.jpg',
  skill3: '/data/Interface/newui_skill3.jpg',
  command: '/data/Interface/newui_command.jpg',
};

/** Maps a skillIconSprite() name into a real MU atlas inline style preserving 20:28 aspect ratio. */
export function resolveSkillIconStyle(spriteName: string | undefined): string | null {
  if (!spriteName) return null;
  const match = /^skill-icon-(skill|skill2|skill3|command)-(lit|grey)-(\d+)-(\d+)$/.exec(spriteName);
  if (!match) return null;
  const url = SKILL_ATLAS_FILES[match[1]!];
  if (!url) return null;
  const col = Number(match[3]);
  const row = Number(match[4]);
  const scale = 2.1; // 20x28 -> 42x59 inside 64x64 box
  return `display:block;width:${Math.round(20 * scale)}px;height:${Math.round(28 * scale)}px;background-image:url('${url}');background-repeat:no-repeat;background-size:${Math.round(256 * scale)}px ${Math.round(256 * scale)}px;background-position:-${Math.round(col * 20 * scale)}px -${Math.round(row * 28 * scale)}px;image-rendering:pixelated;`;
}

export interface AutoPlayWindowV2Options {
  parent?: HTMLElement;
  locale: () => AutoPlayV2Locale;
  season: () => SeasonKey | 'arena';
  characterName?: () => string;
  policy: () => UltimateAutoPlayPolicy | null;
  running: () => boolean;
  elapsedText: () => string;
  config: () => AutoPlayConfig;
  extras: () => AutoPlayExtrasSettings;
  skillSlots: () => AutoPlayV2CombatSkillSlot[];
  showPetOption?: () => boolean;
  showAutoHealOption?: () => boolean;
  canAutoPickSkills?: () => boolean;
  onToggleRun: () => void;
  onPickSkillSlot?: (slotIndex: number) => void;
  onAutoPickBestSkills?: () => void;
  onReset: () => void;
  onSave: () => void;
  onClose?: () => void;
  onSettingsChange?: (patch: Partial<AutoPlayConfig>) => void;
  onExtrasChange?: (patch: Partial<AutoPlayExtrasSettings>) => void;
  onApplyPreset?: (preset: UltimatePreset) => void;
  onApplyClassPreset?: (classCode: MuClassCode) => void;
}

const STYLE_ID = 'hnmo-autoplay-v2-style';

export const AUTO_PLAY_V2_CSS = `
.ap2-win {
  position: fixed;
  width: 560px;
  max-width: calc(100vw - 16px);
  max-height: min(calc(100vh - 140px), 760px);
  max-height: min(calc(100dvh - 140px), 760px);
  display: flex;
  flex-direction: column;
  overflow: hidden;
  top: 50%;
  left: 50%;
  transform: translate(-50%, -50%);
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
  color: #fff;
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
.ap2-pg { padding: 14px 20px 10px; overflow-y: auto; flex: 1 1 auto; min-height: 0; }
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

  toggle(tab?: AutoPlayV2TabId): void {
    if (this.el && (!tab || this.activeTab === tab)) {
      this.close();
      return;
    }
    this.open(tab);
  }

  refresh(): void {
    if (this.el) this.render();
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
    const ext = this.opts.extras();
    const pol = this.opts.policy();
    const feat = pol?.features ?? {};
    const slots = this.opts.skillSlots();
    const showPet = this.opts.showPetOption?.() ?? false;
    const showAutoHeal = this.opts.showAutoHealOption?.() ?? true;
    const canAutoPick = this.opts.canAutoPickSkills?.() ?? Boolean(this.opts.onAutoPickBestSkills);

    const swRow = (id: string, label: string, on: boolean, sub?: string) => `
      <div class="ap2-row">
        <div class="ap2-l">${esc(label)}${sub ? `<small>${esc(sub)}</small>` : ''}</div>
        <button type="button" class="ap2-sw ${on ? 'on' : ''}" id="${id}" role="switch" aria-checked="${on}"></button>
      </div>`;
    const stRow = (id: string, label: string, valueText: string, sub?: string) => `
      <div class="ap2-row">
        <div class="ap2-l">${esc(label)}${sub ? `<small>${esc(sub)}</small>` : ''}</div>
        <div class="ap2-st">
          <button type="button" id="${id}-dec" aria-label="-">−</button>
          <span>${esc(valueText)}</span>
          <button type="button" id="${id}-inc" aria-label="+">+</button>
        </div>
      </div>`;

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
            ${slots.slice(0, 4).map((slot) => {
              const spriteStyle = resolveSkillIconStyle(slot.spriteName);
              const inner = slot.iconUrl
                ? `<img src="${esc(slot.iconUrl)}" alt="">`
                : spriteStyle
                  ? `<span style="${spriteStyle}"></span>`
                  : '+';
              return `
              <button type="button" class="ap2-sk-item" data-skill-slot="${slot.slotIndex}">
                <span class="ap2-sk-box">${inner}</span>
                ${esc(slot.label)}
              </button>`;
            }).join('')}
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

    const recoveryBody = `
      <h2>${esc(L.recovery.heading)}</h2>
      ${swRow('ap2-sw-hp', L.recovery.useHealPotion, cfg.useHealPotion, L.recovery.healPotionSub)}
      ${stRow('ap2-hp-thr', L.recovery.thresholdLabel, `${cfg.potionThreshold || 50}%`)}
      ${showAutoHeal ? swRow('ap2-sw-autoheal', L.recovery.autoHeal, cfg.autoHeal) : ''}
      ${showAutoHeal ? stRow('ap2-heal-thr', L.recovery.thresholdLabel, `${cfg.healThreshold || 50}%`) : ''}
      ${showAutoHeal ? swRow('ap2-sw-autoheal-party', L.recovery.autoHealParty, cfg.autoHealParty) : ''}
      ${showAutoHeal ? stRow('ap2-healp-thr', L.recovery.thresholdLabel, `${cfg.healPartyThreshold || 50}%`) : ''}
      ${swRow('ap2-sw-buff', L.recovery.buffDuration, cfg.buffDuration)}
      ${swRow('ap2-sw-buff-party', L.recovery.buffDurationParty, cfg.buffDurationParty)}
      ${swRow('ap2-sw-repair', L.recovery.repairItem, cfg.repairItem)}
      ${feat.manaSdPotions?.allowed ? `
        <hr class="ap2-hr">
        ${swRow('ap2-sw-mana', L.recovery.useManaPotion, Boolean(ext.useManaPotion))}
        ${stRow('ap2-mana-thr', L.recovery.thresholdLabel, `${ext.manaThreshold || 30}%`)}
        ${swRow('ap2-sw-sd', L.recovery.useSdPotion, Boolean(ext.useSdPotion))}
        ${stRow('ap2-sd-thr', L.recovery.thresholdLabel, `${ext.sdThreshold || 40}%`)}
      ` : ''}
    `;

    const extraItems = Array.isArray(cfg.extraItems) ? cfg.extraItems : [];
    const pickAllActive = Boolean(cfg.pickAllItems);
    const lootFilter = this.loadSmartLootFilter();
    const lang = locale;
    const lootToggles = getLootFilterTogglesForSeason(lang, this.opts.season());
    const smartLootHeading = lang === 'vi' ? 'Bộ lọc đồ chi tiết' : 'Smart loot filter';
    const minExcLabel = lang === 'vi' ? 'Số dòng Excellent tối thiểu' : 'Min Excellent options';
    const pickupBody = `
      <h2>${esc(L.pickup.heading)}</h2>
      ${stRow('ap2-pick-range', L.pickup.obtainingRange, `${Math.max(1, Math.min(8, cfg.obtainingRange || 8))} ${L.pickup.tilesUnit}`)}
      ${swRow('ap2-sw-pickall', L.pickup.pickAll, cfg.pickAllItems, pickAllActive ? L.pickup.pickAllNote : undefined)}
      <div style="${pickAllActive ? 'opacity:0.45;pointer-events:none;' : ''}" aria-disabled="${pickAllActive ? 'true' : 'false'}">
        ${swRow('ap2-sw-pickselect', L.pickup.pickSelect, cfg.pickSelectItems)}
        ${swRow('ap2-sw-pickjewel', L.pickup.pickJewel, cfg.pickJewel)}
        ${swRow('ap2-sw-pickzen', L.pickup.pickZen, cfg.pickZen)}
        ${swRow('ap2-sw-pickanc', L.pickup.pickAncient, cfg.pickAncient)}
        ${swRow('ap2-sw-pickexc', L.pickup.pickExcellent, cfg.pickExcellent)}
        ${swRow('ap2-sw-pickextra', L.pickup.pickExtra, cfg.pickExtraItems)}
        <div style="display:flex;gap:6px;margin:6px 0;align-items:center;">
          <input id="ap2-extra-input" type="text" maxlength="16" placeholder="${esc(L.pickup.extraPlaceholder)}" style="flex:1;min-width:0;height:34px;padding:0 10px;border:1px solid var(--line);background:rgba(0,0,0,0.45);color:#fff;font-size:14.5px;border-radius:4px;">
          <button type="button" class="ap2-btn" id="ap2-extra-add" style="height:34px;padding:0 12px;">${esc(L.pickup.extraAdd)}</button>
        </div>
        ${extraItems.length ? `<div style="display:flex;flex-wrap:wrap;gap:6px;margin-bottom:6px;">
          ${extraItems.map((item, idx) => `<button type="button" class="ap2-btn" data-extra-del="${idx}" style="height:28px;padding:0 8px;font-size:13px;">${esc(item)} ×</button>`).join('')}
        </div>` : ''}
        <hr class="ap2-hr">
        <h2>${esc(smartLootHeading)}</h2>
        ${lootToggles.map((t) => swRow(`ap2-loot-${t.key}`, t.label, Boolean(lootFilter[t.key]))).join('')}
        ${stRow('ap2-loot-minexc', minExcLabel, `${lootFilter.minExcellentOptions}`)}
      </div>
      ${feat.targetPriority?.allowed ? swRow('ap2-sw-rare', L.pickup.prioritizeRare, Boolean(ext.prioritizeRareDrops)) : ''}
    `;

    const advancedTownRows = [
      feat.extrasTown?.allowed ? swRow('ap2-sw-bagfull', L.advanced.returnBagFull, Boolean(ext.returnWhenBagFull)) : '',
      feat.extrasTown?.allowed ? swRow('ap2-sw-nopot', L.advanced.returnOutPotions, Boolean(ext.returnWhenOutOfPotions)) : '',
      feat.extrasTown?.allowed ? stRow('ap2-pot-buy', L.advanced.potionsToBuy, `${ext.potionsToBuy || 0}`) : '',
      feat.extrasTown?.allowed ? swRow('ap2-sw-selljunk', L.advanced.sellJunk, Boolean(ext.sellJunk), L.advanced.sellJunkSub) : '',
      feat.jewelDeposit?.allowed ? swRow('ap2-sw-deposit', L.advanced.depositJewels, Boolean(ext.autoDepositJewels)) : '',
    ].filter(Boolean).join('');

    const advancedSafetyRows = [
      feat.bossFocus?.allowed ? swRow('ap2-sw-boss', L.advanced.bossFocus, Boolean(ext.bossFocus)) : '',
      feat.survival?.allowed ? stRow('ap2-retreat-hp', L.advanced.retreatHp, `${ext.retreatHpPercent || 0}%`) : '',
      feat.survival?.allowed ? swRow('ap2-sw-return-death', L.advanced.autoReturnDeath, Boolean(ext.autoReturnAfterDeath)) : '',
      feat.alerts?.allowed ? swRow('ap2-sw-alert-death', L.advanced.alertDeath, Boolean(ext.alertOnDeath)) : '',
      feat.alerts?.allowed ? swRow('ap2-sw-alert-bag', L.advanced.alertBagFull, Boolean(ext.alertOnBagFull)) : '',
      feat.stopTimer?.allowed ? stRow('ap2-stop-min', L.advanced.stopAfter, ext.stopAfterMinutes ? `${ext.stopAfterMinutes} ${L.advanced.minutesUnit}` : L.advanced.neverLabel) : '',
      swRow('ap2-sw-accept-friend', L.advanced.autoAcceptFriend, cfg.autoAcceptFriend),
      swRow('ap2-sw-accept-guild', L.advanced.autoAcceptGuild, cfg.autoAcceptGuild),
    ].filter(Boolean).join('');

    const advancedBody = `
      ${advancedTownRows ? `<h2>${esc(L.advanced.headingTown)}</h2>${advancedTownRows}` : ''}
      ${advancedTownRows && advancedSafetyRows ? '<hr class="ap2-hr">' : ''}
      ${advancedSafetyRows ? `<h2>${esc(L.advanced.headingSafety)}</h2>${advancedSafetyRows}` : ''}
    `;

    const presetList: readonly { id: UltimatePreset; label: string; sub: string }[] = [
      { id: 'balanced', label: L.presets.balanced, sub: L.presets.balancedSub },
      { id: 'afkFarm', label: L.presets.afkFarm, sub: L.presets.afkFarmSub },
      { id: 'bossHunt', label: L.presets.bossHunt, sub: L.presets.bossHuntSub },
      { id: 'custom', label: L.presets.custom, sub: L.presets.customSub },
    ];
    const classPresets = getClassPresetsForSeason(this.opts.season());
    const presetsBody = `
      <h2>${esc(L.presets.heading)}</h2>
      <div style="display:grid;gap:8px;">
        ${presetList.map((p) => `
          <button type="button" class="ap2-btn ${ext.preset === p.id ? 'primary' : ''}" data-preset="${p.id}" style="width:100%;height:auto;padding:10px 14px;display:flex;flex-direction:column;align-items:flex-start;justify-content:center;text-align:left;gap:2px;">
            <span style="width:100%;text-align:left;">${esc(p.label)}</span>
            <small style="width:100%;text-align:left;font-size:14.5px;font-weight:500;color:#e2e5e7;">${esc(p.sub)}</small>
          </button>
        `).join('')}
      </div>
      <hr class="ap2-hr">
      <h2>${esc(L.presets.byClassHeading)}</h2>
      <div style="display:grid;gap:6px;">
        ${classPresets.map((cp) => `
          <button type="button" class="ap2-btn" data-class-preset="${cp.classCode}" style="width:100%;height:auto;padding:8px 12px;display:flex;flex-direction:column;align-items:flex-start;justify-content:center;text-align:left;gap:2px;">
            <span style="width:100%;text-align:left;">${esc(lang === 'vi' ? cp.nameVi : cp.nameEn)}</span>
            <small style="width:100%;text-align:left;font-size:13.5px;font-weight:500;color:#e2e5e7;">${esc(cp.primarySkill)} · ${esc(lang === 'vi' ? `Tầm ${cp.huntRange}, HP ${cp.potionHpPercent}%, MP ${cp.potionMpPercent}%` : `Range ${cp.huntRange}, HP ${cp.potionHpPercent}%, MP ${cp.potionMpPercent}%`)}</small>
          </button>
        `).join('')}
      </div>
    `;

    const pageBody = this.activeTab === 'combat'
      ? combatBody
      : this.activeTab === 'recovery'
        ? recoveryBody
        : this.activeTab === 'pickup'
          ? pickupBody
          : this.activeTab === 'advanced'
            ? advancedBody
            : presetsBody;

    this.el.innerHTML = `
      <div class="ap2-hd" id="ap2-drag-handle">
        <h1>${esc(L.title)}</h1>
        <div class="ap2-run">${running ? `<b>${esc(L.running)} ${esc(this.opts.elapsedText())}</b>` : esc(L.stopped)}</div>
        <button type="button" class="ap2-btn primary" id="ap2-run-btn">${esc(running ? L.stop : L.start)}</button>
        <button type="button" class="ap2-close" id="ap2-close-btn" aria-label="${esc(L.close)}">×</button>
      </div>
      <div class="ap2-tabs">${tabBar}</div>
      <div class="ap2-pg">${pageBody}</div>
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
      this.opts.onSettingsChange?.({ huntingRange: Math.max(1, range - 1) });
      this.render();
    });
    this.el.querySelector('#ap2-range-inc')?.addEventListener('click', () => {
      this.opts.onSettingsChange?.({ huntingRange: Math.min(6, range + 1) });
      this.render();
    });
    this.el.querySelector('#ap2-sw-home')?.addEventListener('click', () => {
      this.opts.onSettingsChange?.({ returnToOriginalPosition: !cfg.returnToOriginalPosition });
      this.render();
    });
    this.el.querySelector('#ap2-sw-counter')?.addEventListener('click', () => {
      this.opts.onSettingsChange?.({ longRangeCounterAttack: !cfg.longRangeCounterAttack });
      this.render();
    });
    this.el.querySelector('#ap2-sw-defense')?.addEventListener('click', () => {
      this.opts.onSettingsChange?.({ useSelfDefense: !cfg.useSelfDefense });
      this.render();
    });
    this.el.querySelector('#ap2-sw-pet')?.addEventListener('click', () => {
      this.opts.onSettingsChange?.({ useDarkRaven: !cfg.useDarkRaven });
      this.render();
    });
    const bindCfgToggle = (id: string, key: keyof AutoPlayConfig) => {
      this.el?.querySelector(`#${id}`)?.addEventListener('click', () => {
        this.opts.onSettingsChange?.({ [key]: !cfg[key] } as Partial<AutoPlayConfig>);
        this.render();
      });
    };
    const bindExtToggle = (id: string, key: keyof AutoPlayExtrasSettings) => {
      this.el?.querySelector(`#${id}`)?.addEventListener('click', () => {
        this.opts.onExtrasChange?.({ [key]: !ext[key] } as Partial<AutoPlayExtrasSettings>);
        this.render();
      });
    };
    const bindCfgStep = (id: string, key: 'potionThreshold' | 'healThreshold' | 'healPartyThreshold' | 'obtainingRange', step: number, min: number, max: number, fallback: number) => {
      const cur = (cfg[key] as number) || fallback;
      this.el?.querySelector(`#${id}-dec`)?.addEventListener('click', () => { this.opts.onSettingsChange?.({ [key]: Math.max(min, cur - step) }); this.render(); });
      this.el?.querySelector(`#${id}-inc`)?.addEventListener('click', () => { this.opts.onSettingsChange?.({ [key]: Math.min(max, cur + step) }); this.render(); });
    };
    const bindExtStep = (id: string, key: 'manaThreshold' | 'sdThreshold' | 'potionsToBuy' | 'retreatHpPercent' | 'stopAfterMinutes', step: number, min: number, max: number, fallback: number) => {
      const cur = (ext[key] as number) || fallback;
      this.el?.querySelector(`#${id}-dec`)?.addEventListener('click', () => { this.opts.onExtrasChange?.({ [key]: Math.max(min, cur - step) }); this.render(); });
      this.el?.querySelector(`#${id}-inc`)?.addEventListener('click', () => { this.opts.onExtrasChange?.({ [key]: Math.min(max, cur + step) }); this.render(); });
    };
    bindCfgToggle('ap2-sw-hp', 'useHealPotion');
    bindCfgStep('ap2-hp-thr', 'potionThreshold', 5, 10, 95, 50);
    bindCfgToggle('ap2-sw-autoheal', 'autoHeal');
    bindCfgStep('ap2-heal-thr', 'healThreshold', 5, 10, 95, 50);
    bindCfgToggle('ap2-sw-autoheal-party', 'autoHealParty');
    bindCfgStep('ap2-healp-thr', 'healPartyThreshold', 5, 10, 95, 50);
    bindCfgToggle('ap2-sw-buff', 'buffDuration');
    bindCfgToggle('ap2-sw-buff-party', 'buffDurationParty');
    bindCfgToggle('ap2-sw-repair', 'repairItem');
    bindExtToggle('ap2-sw-mana', 'useManaPotion');
    bindExtStep('ap2-mana-thr', 'manaThreshold', 5, 10, 95, 30);
    bindExtToggle('ap2-sw-sd', 'useSdPotion');
    bindExtStep('ap2-sd-thr', 'sdThreshold', 5, 10, 95, 40);
    bindCfgStep('ap2-pick-range', 'obtainingRange', 1, 1, 8, 8);
    bindCfgToggle('ap2-sw-pickall', 'pickAllItems');
    bindCfgToggle('ap2-sw-pickselect', 'pickSelectItems');
    bindCfgToggle('ap2-sw-pickjewel', 'pickJewel');
    bindCfgToggle('ap2-sw-pickzen', 'pickZen');
    bindCfgToggle('ap2-sw-pickanc', 'pickAncient');
    bindCfgToggle('ap2-sw-pickexc', 'pickExcellent');
    bindCfgToggle('ap2-sw-pickextra', 'pickExtraItems');
    this.el.querySelector('#ap2-extra-add')?.addEventListener('click', () => {
      const input = this.el?.querySelector<HTMLInputElement>('#ap2-extra-input');
      const val = input?.value.trim();
      if (!val || extraItems.includes(val) || extraItems.length >= 12) return;
      this.opts.onSettingsChange?.({ extraItems: [...extraItems, val] });
      this.render();
    });
    this.el.querySelectorAll<HTMLButtonElement>('[data-extra-del]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const idx = Number(btn.dataset.extraDel);
        if (!Number.isInteger(idx)) return;
        this.opts.onSettingsChange?.({ extraItems: extraItems.filter((_, i) => i !== idx) });
        this.render();
      });
    });
    bindExtToggle('ap2-sw-rare', 'prioritizeRareDrops');
    bindExtToggle('ap2-sw-bagfull', 'returnWhenBagFull');
    bindExtToggle('ap2-sw-nopot', 'returnWhenOutOfPotions');
    bindExtStep('ap2-pot-buy', 'potionsToBuy', 10, 0, 200, 0);
    bindExtToggle('ap2-sw-selljunk', 'sellJunk');
    bindExtToggle('ap2-sw-deposit', 'autoDepositJewels');
    bindExtToggle('ap2-sw-boss', 'bossFocus');
    bindExtStep('ap2-retreat-hp', 'retreatHpPercent', 5, 0, 80, 0);
    bindExtToggle('ap2-sw-return-death', 'autoReturnAfterDeath');
    bindExtToggle('ap2-sw-alert-death', 'alertOnDeath');
    bindExtToggle('ap2-sw-alert-bag', 'alertOnBagFull');
    bindExtStep('ap2-stop-min', 'stopAfterMinutes', 15, 0, 480, 0);
    bindCfgToggle('ap2-sw-accept-friend', 'autoAcceptFriend');
    bindCfgToggle('ap2-sw-accept-guild', 'autoAcceptGuild');
    for (const t of lootToggles) {
      this.el.querySelector(`#ap2-loot-${t.key}`)?.addEventListener('click', () => {
        const next: SmartLootFilter = { ...this.loadSmartLootFilter(), [t.key]: !lootFilter[t.key] };
        this.saveSmartLootFilter(next);
        this.render();
      });
    }
    this.el.querySelector('#ap2-loot-minexc-dec')?.addEventListener('click', () => {
      const cur = lootFilter.minExcellentOptions;
      const next = (cur <= 1 ? 1 : cur - 1) as 1 | 2 | 3;
      this.saveSmartLootFilter({ ...this.loadSmartLootFilter(), minExcellentOptions: next });
      this.render();
    });
    this.el.querySelector('#ap2-loot-minexc-inc')?.addEventListener('click', () => {
      const cur = lootFilter.minExcellentOptions;
      const next = (cur >= 3 ? 3 : cur + 1) as 1 | 2 | 3;
      this.saveSmartLootFilter({ ...this.loadSmartLootFilter(), minExcellentOptions: next });
      this.render();
    });
    this.el.querySelectorAll<HTMLButtonElement>('[data-class-preset]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const code = btn.dataset.classPreset as MuClassCode | undefined;
        if (!code) return;
        const cp = classPresets.find((c) => c.classCode === code);
        if (!cp) return;
        if (this.opts.onApplyClassPreset) {
          this.opts.onApplyClassPreset(code);
        } else {
          this.opts.onSettingsChange?.({
            huntingRange: Math.max(1, Math.min(6, cp.huntRange)),
            potionThreshold: cp.potionHpPercent,
          });
          this.opts.onExtrasChange?.({
            manaThreshold: cp.potionMpPercent,
            preset: 'custom',
          });
        }
        this.render();
      });
    });
    this.el.querySelectorAll<HTMLButtonElement>('[data-preset]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const preset = btn.dataset.preset as UltimatePreset | undefined;
        if (preset) { this.opts.onApplyPreset?.(preset); this.render(); }
      });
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

  private loadSmartLootFilter(): SmartLootFilter {
    try {
      const key = lootFilterStorageKey(this.opts.season(), this.opts.characterName?.());
      return parseLootFilter(localStorage.getItem(key));
    } catch {
      return { ...DEFAULT_SMART_LOOT_FILTER };
    }
  }

  private saveSmartLootFilter(filter: SmartLootFilter): void {
    try {
      const key = lootFilterStorageKey(this.opts.season(), this.opts.characterName?.());
      localStorage.setItem(key, serializeLootFilter(filter));
    } catch {
      // ignore storage errors
    }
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
