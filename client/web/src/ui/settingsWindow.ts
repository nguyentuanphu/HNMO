// The settings window (O, or the ⚙ button): the desktop's option window (option_window.rml in the
// window_shell frame, COptionWindow) with what the web game can switch. HNMO extras:
//  - Display: render scale (the desktop's resolution row), windowed / full screen, the FPS limit
//    (the desktop's choices), the UI size (the desktop's 75-150 %, plus 175 and 200 % for large screens;
//    never larger than the window fits) and the text size (small / normal / large).
//  - Graphics: a low-spec mode switch, the view distance and skill effects off (render/quality.ts).
//  - Audio: the desktop's sound and music volume bars (levels 0..10, audioSystem) and a mute
//    switch (the same as the ♪ button).
//  - Interface: the FPS counter on / off.
// Rows the web game has nothing for (shadows, tuning, language, ...) are left out. Everything is
// kept in the browser (localStorage 'hnmo.settings'; the volumes in the audio system's own key)
// and applied when the page loads.

import { ensureGameArt, gameArtStyle, gameButtonLook } from './gameArt.js';
import { applyApprovedWindowLook } from './windowLook.js';
import { openDocument, type RmlDocument, type RmlModel } from './rml.js';
import { currentSeason } from '../dataRoot.js';
import { audioSystem, MAX_VOLUME_LEVEL } from '../audio/audioSystem.js';
import { fittedPanelScale, setUiScalePercent, typographyScale } from './nativeText.js';
import { isShortLandscape, SEASON_NINE_UNIT } from './seasonNineLayout.js';
import { setWordFilter, wordFilterOn } from '../game/chatExtras.js';
import { onRealmFeaturesChange, realmFeatures } from '../game/seasonNineClient.js';
import { DEFAULT_CLASSIC_PLUS15_ENABLED, resolveClassicPlus15Effect } from './uxTransmogDropAndClassic15.js';
import {
  applyQuality, availableHdVisualsTiers, BATTERY_SAVER, DEFAULT_QUALITY, FPS_CAPS, HD_VISUALS_TIERS, HUD_MODES, isBatterySaver, isLowSpec, isPerformanceMode,
  LOW_SPEC, PERFORMANCE_MODE, refreshQuality, RENDER_SCALES, setWakeLockEnabled, VIEW_DISTANCES,
  type HudMode, type QualitySettings, type QualityTarget,
} from '../render/quality.js';
import { getHdVisualsTierOptions, type HdVisualsTier } from './hdVisualsProfile.js';
import { currentLanguage } from '../i18n.js';
import {
  canPromptInstall, iosInstallInstructions, isIosSafari, isServiceWorkerSupported,
  isStandalonePwa, onInstallPromptChange, triggerInstallPrompt,
} from './pwaInstall.js';
import { isImeComposing, isPlainKey, isTyping, letterOf } from '../game/windowKeys.js';
import { activeFullscreenElement, addFullscreenChangeListener, isFullscreenSupported, toggleFullscreen } from './fullscreen.js';

const STORAGE_KEY = 'hnmo.settings';
export const TEXT_SCALES = [0.85, 1, 1.2];
const TEXT_SIZE_LABELS = ['Small', 'Normal', 'Large'];
const TEXT_SIZE_LABELS_VI = ['Nhỏ', 'Vừa', 'Lớn'];
/** UIScalePercentChoices, and 175 / 200 % for large screens (an HNMO extra). */
export const UI_SIZES = [75, 80, 90, 100, 125, 150, 175, 200];
/** The HNMO text size dropdown's id among the window's dropdowns. */
const TEXT_SIZE_DROPDOWN = 101;
const VIEW_DISTANCE_LABELS = ['Near', 'Medium', 'Far'];
const VIEW_DISTANCE_LABELS_VI = ['Gần', 'Vừa', 'Xa'];
/** The HNMO view distance dropdown's id among the window's dropdowns (the desktop's go up to 8). */
const VIEW_DISTANCE_DROPDOWN = 100;
const TEXTURE_QUALITY_DROPDOWN = 102;
const HD_VISUALS_DROPDOWN = 105;
const HUD_MODE_DROPDOWN = 103;
const HUD_MODE_LABELS = ['Auto', 'Touch', 'Mouse & keyboard'];
const HUD_MODE_LABELS_VI = ['Tự động', 'Cảm ứng', 'Chuột & bàn phím'];
export type TextureQuality = 'compressed' | 'original';
const TEXTURE_QUALITY_VALUES: readonly TextureQuality[] = ['compressed', 'original'];
const TEXTURE_QUALITY_LABELS = ['Compressed (faster)', 'Original'];
const TEXTURE_QUALITY_LABELS_VI = ['Nén (nhanh hơn)', 'Gốc'];
const TEST_SPEED_DROPDOWN = 104;
const TEST_SPEED_VALUES = [1, 2, 5, 10, 25, 50, 100] as const;
const TEST_SPEED_LABELS_EN = ['Off (1x)', 'x2', 'x5', 'x10', 'x25', 'x50', 'x100'];
const TEST_SPEED_LABELS_VI = ['Tắt (1x)', 'x2', 'x5', 'x10', 'x25', 'x50', 'x100'];
/** How often new maps and the effect system get the view distance / effects switch. */
const REFRESH_MS = 1000;

export interface GameSettings {
  quality: QualitySettings;
  /** Index of TEXT_SCALES. */
  textSize: number;
  /** The UI size in percent (UI_SIZES). */
  uiSize: number;
  showFps: boolean;
  showPing: boolean;
  textureQuality: TextureQuality;
  wakeLock: boolean;
  hudMode: HudMode;
  /** Names of the items and the zen on the ground stay on (the Alt key toggles them too). */
  groundNames: boolean;
  /** Prevents right-drag and touch-rotate from turning the camera yaw. */
  cameraLocked: boolean;
  /** Lightweight per-map weather particles and ambient/fog tint (tracker 67). */
  mapWeather: boolean;
  /** Classic 0.97d +15 transparent / chrome-alpha effect (default OFF). */
  classicPlus15: boolean;
  /** Play sound when receiving a whisper message. */
  whisperSound: boolean;
  /** Translate item names to the active UI language (off = keep English names). */
  translateItemNames: boolean;
  /** Desktop-style scrolling help line across the top of the screen. */
  slideHelp: boolean;
}

const DEFAULT_SETTINGS: GameSettings = {
  quality: { ...DEFAULT_QUALITY },
  textSize: 1,
  uiSize: 100,
  showFps: true,
  showPing: false,
  textureQuality: 'compressed',
  wakeLock: false,
  hudMode: 'auto',
  groundNames: false,
  cameraLocked: false,
  mapWeather: true,
  classicPlus15: DEFAULT_CLASSIC_PLUS15_ENABLED,
  whisperSound: true,
  translateItemNames: true,
  slideHelp: true,
};

function pick<T>(list: readonly T[], value: unknown, fallback: T): T {
  return list.includes(value as T) ? value as T : fallback;
}

export function loadSettings(): GameSettings {
  const settings: GameSettings = { ...DEFAULT_SETTINGS, quality: { ...DEFAULT_QUALITY } };
  try {
    const text = localStorage.getItem(STORAGE_KEY);
    if (text === null) return settings;
    const saved = JSON.parse(text) as {
      quality?: Partial<Record<keyof QualitySettings, unknown>>;
      textSize?: unknown;
      uiSize?: unknown;
      showFps?: unknown;
      showPing?: unknown;
      textureQuality?: unknown;
      wakeLock?: unknown;
      hudMode?: unknown;
      groundNames?: unknown;
      cameraLocked?: unknown;
      mapWeather?: unknown;
      classicPlus15?: unknown;
      whisperSound?: unknown;
      translateItemNames?: unknown;
      slideHelp?: unknown;
    };
    const q = saved.quality ?? {};
    settings.quality = {
      renderScale: pick(RENDER_SCALES, q.renderScale, DEFAULT_QUALITY.renderScale),
      fpsCap: pick(FPS_CAPS, q.fpsCap, DEFAULT_QUALITY.fpsCap),
      viewDistance: pick(VIEW_DISTANCES, q.viewDistance, DEFAULT_QUALITY.viewDistance),
      effects: typeof q.effects === 'boolean' ? q.effects : DEFAULT_QUALITY.effects,
      hideOtherPlayers: typeof q.hideOtherPlayers === 'boolean' ? q.hideOtherPlayers : DEFAULT_QUALITY.hideOtherPlayers,
      hideWingsPets: typeof q.hideWingsPets === 'boolean' ? q.hideWingsPets : DEFAULT_QUALITY.hideWingsPets,
      reducedEffects: typeof q.reducedEffects === 'boolean' ? q.reducedEffects : DEFAULT_QUALITY.reducedEffects,
      hdVisuals: pick(HD_VISUALS_TIERS, q.hdVisuals, DEFAULT_QUALITY.hdVisuals),
    };
    settings.textSize = pick([0, 1, 2], saved.textSize, 1);
    settings.uiSize = pick(UI_SIZES, saved.uiSize, 100);
    if (typeof saved.showFps === 'boolean') settings.showFps = saved.showFps;
    if (typeof saved.showPing === 'boolean') settings.showPing = saved.showPing;
    settings.textureQuality = pick(TEXTURE_QUALITY_VALUES, saved.textureQuality, 'compressed');
    if (typeof saved.wakeLock === 'boolean') settings.wakeLock = saved.wakeLock;
    else settings.wakeLock = typeof window !== 'undefined' && (window.matchMedia?.('(pointer: coarse)').matches ?? false);
    settings.hudMode = pick(HUD_MODES, saved.hudMode, 'auto');
    if (typeof saved.groundNames === 'boolean') settings.groundNames = saved.groundNames;
    if (typeof saved.cameraLocked === 'boolean') settings.cameraLocked = saved.cameraLocked;
    if (typeof saved.mapWeather === 'boolean') settings.mapWeather = saved.mapWeather;
    if (typeof saved.classicPlus15 === 'boolean') settings.classicPlus15 = saved.classicPlus15;
    if (typeof saved.whisperSound === 'boolean') settings.whisperSound = saved.whisperSound;
    if (typeof saved.translateItemNames === 'boolean') settings.translateItemNames = saved.translateItemNames;
    if (typeof saved.slideHelp === 'boolean') settings.slideHelp = saved.slideHelp;
  } catch {
    /* storage unavailable or damaged: defaults */
  }
  return settings;
}

/** Whether camera yaw rotation (right-drag / touch rotate) is locked. */
export function cameraLockedOn(): boolean {
  return loadSettings().cameraLocked;
}

/** Whether per-map weather particles and atmospheric lighting are enabled. */
export function mapWeatherOn(): boolean {
  return loadSettings().mapWeather;
}

/** Whether the Classic 0.97d +15 transparent / chrome-alpha effect is enabled. */
export function classicPlus15On(): boolean {
  return loadSettings().classicPlus15;
}

/** Whether the scrolling help line is enabled. */
export function slideHelpOn(): boolean {
  return loadSettings().slideHelp;
}

/** Whether whisper notification sound is enabled. */
export function whisperSoundOn(): boolean {
  return loadSettings().whisperSound;
}

/** Whether item names are translated into the active UI language. */
export function translateItemNamesOn(): boolean {
  return loadSettings().translateItemNames;
}

/** Returns the active texture quality setting ('compressed' or 'original'). */
export function getTextureQuality(): TextureQuality {
  return loadSettings().textureQuality;
}

function saveSettings(settings: GameSettings): void {
  try {
    localStorage.setItem(STORAGE_KEY, JSON.stringify(settings));
  } catch {
    /* private window */
  }
}

// The page's own text (name labels) follows the text size too; the game's windows, the chat
// among them, read the same variable (ui/rml.ts).
const PAGE_TEXT_CSS = `
#labels .label { font-size: calc(12px * var(--hnmo-text-scale, 1)); }
`;

// Rows this window adds, drawn with the window's own classes.
const EXTRA_CSS = `
#panel { pointer-events: auto; }
.option-row, .option-tab-btn, .option-close-btn, .option-dropdown-option, .option-dropdown-value, .level-gauge-hit { pointer-events: auto; }
.option-dropdown-value { display: flex; align-items: center; line-height: 1.25; min-height: 20px; padding-top: 2px; padding-bottom: 2px; overflow: visible; }
.option-tab-panel { padding-bottom: 32px; scrollbar-width: thin; }
.level-gauge-hit { touch-action: none; }
.hnmo-left-out { display: none !important; }
/* The UI size list (8 sizes) opens upward: it stays below the tabs and scrolls. */
.option-opens-up .option-dropdown-list { max-height: 7.5em; overflow-y: auto; pointer-events: auto; }
`;

interface OptionModel extends RmlModel {
  has_title: boolean; title: string; positioned: boolean; root_x: number; root_y: number;
  active_tab: number; open_dropdown: number;
  [name: string]: unknown;
}

function checkboxRow(label: string, onClick: () => void): { row: HTMLDivElement; box: HTMLDivElement } {
  const row = document.createElement('div');
  row.className = 'option-row option-checkbox-row hnmo-extra';
  const text = document.createElement('span');
  text.className = 'option-row-label';
  text.textContent = label;
  const box = document.createElement('div');
  box.className = 'checkbox-box';
  const tick = document.createElement('div');
  tick.className = 'checkbox-tick';
  box.append(tick);
  row.append(text, box);
  row.addEventListener('click', onClick);
  return { row, box };
}

/** What the window's HNMO buttons start (main.ts). */
export interface SettingsActions {
  /** The "Performance report" button (ui/perfReportWindow.ts). */
  performanceReport?: () => void;
  /** Called when the player changes texture quality (compressed vs original). */
  textureQualityChanged?: (quality: TextureQuality) => void;
  /** Called when the player changes touch HUD layout mode (auto / modern / classic). */
  hudModeChanged?: (mode: HudMode) => void;
  /** Called when the player switches the names of the items and the zen on the ground on or off. */
  groundNamesChanged?: (on: boolean) => void;
  /** Whether those names are on now (the Alt key toggles them too); none: what the settings say. */
  groundNamesState?: () => boolean;
  /** Returns true while the player is in-world and can switch character or server. */
  canSwitchSession?: () => boolean;
  /** Returns to the character selection screen on the current server. */
  switchCharacter?: () => void;
  /** Returns to the server selection screen. */
  switchServer?: () => void;
  /** Called when the player locks or unlocks camera yaw rotation. */
  cameraLockedChanged?: (locked: boolean) => void;
  /** Called when the player toggles per-map weather and atmospheric lighting. */
  mapWeatherChanged?: (on: boolean) => void;
  /** Resets camera yaw and distance to the default view. */
  resetCamera?: () => void;
  /** Host-only Test mode speed state (hidden off-host, off test mode, or on real accounts). */
  testSpeedState?: () => { visible: boolean; speedMultiplier: number; waiting: boolean; fastClickToMove: boolean };
  /** Host-only Test mode speed update request. */
  testSpeedChanged?: (next: { speedMultiplier: number; fastClickToMove: boolean }) => void;
}

export class SettingsWindow {
  private doc: RmlDocument | null = null;
  private opening: Promise<void> | null = null;
  private readonly settings: GameSettings = loadSettings();
  private readonly model: OptionModel;
  private extras: {
    lowSpec?: HTMLDivElement; batterySaver?: HTMLDivElement; wakeLock?: HTMLDivElement; perfMode?: HTMLDivElement; hidePlayers?: HTMLDivElement; hideWingsPets?: HTMLDivElement; reducedEffects?: HTMLDivElement; mapWeather?: HTMLDivElement; classicPlus15?: HTMLDivElement; classicPlus15Row?: HTMLDivElement; groundNames?: HTMLDivElement; cameraLock?: HTMLDivElement;
    mute?: HTMLDivElement; whisperSound?: HTMLDivElement; translateItemNames?: HTMLDivElement; slideHelp?: HTMLDivElement; viewValue?: HTMLDivElement; viewList?: HTMLDivElement; viewOptions: HTMLDivElement[];
    texValue?: HTMLDivElement; texList?: HTMLDivElement; texOptions: HTMLDivElement[];
    hdValue?: HTMLDivElement; hdList?: HTMLDivElement; hdOptions: HTMLDivElement[]; hdTiers: HdVisualsTier[];
    hudValue?: HTMLDivElement; hudList?: HTMLDivElement; hudOptions: HTMLDivElement[];
    textValue?: HTMLDivElement; textList?: HTMLDivElement; textOptions: HTMLDivElement[]; wordFilter?: HTMLDivElement;
    switchCharRow?: HTMLDivElement; switchServerRow?: HTMLDivElement; installAppRow?: HTMLDivElement;
    testSpeedRow?: HTMLDivElement; testSpeedValue?: HTMLDivElement; testSpeedList?: HTMLDivElement; testSpeedOptions: HTMLDivElement[];
    fastClickRow?: HTMLDivElement; fastClickBox?: HTMLDivElement;
  } = { viewOptions: [], texOptions: [], hdOptions: [], hdTiers: ['classic'], hudOptions: [], textOptions: [], testSpeedOptions: [] };
  private toastEl: HTMLDivElement | null = null;
  private toastTimer = 0;
  private stopRealmFeatures: (() => void) | null = null;

  constructor(private readonly target: QualityTarget, private readonly actions: SettingsActions = {}) {
    const close = () => this.close();
    this.model = {
      has_title: false, title: 'Options', positioned: false, root_x: 0, root_y: 0,
      active_tab: 0, open_dropdown: -1,
      tab_display_label: 'Display', tab_graphics_label: 'Graphics', tab_audio_label: 'Audio', tab_gameplay_label: 'Gameplay', tab_interface_label: 'Interface',
      resolution_row_label: 'Render scale', resolution_labels: RENDER_SCALES.map((scale) => `${Math.round(scale * 100)} %`),
      windowed_mode_label: 'Windowed mode', windowed_mode: true,
      fps_cap_row_label: 'FPS limit', fps_cap_labels: FPS_CAPS.map((fps) => (fps > 0 ? `${fps} FPS` : 'Uncapped')),
      ui_scale_row_label: 'UI size', ui_scale_labels: UI_SIZES.map((size) => `${size} %`), ui_scale_tooltip: 'The size of the windows and the HUD; never larger than the window fits',
      section_quality_label: 'Quality', section_effects_label: 'Effects', section_shadows_label: 'Shadows',
      disable_effects_label: 'Disable skill effects',
      sound_volume_label: 'Sound volume', music_volume_label: 'Music volume',
      show_fps_counter_label: 'Show FPS counter',
      show_ping_label: currentLanguage() === 'vi' ? 'Hiện ping' : 'Show ping',
      option_select_tab: (tab: number) => {
        if (tab === 3 && !realmFeatures().muHelper) return;
        this.model.active_tab = tab;
        this.model.open_dropdown = -1;
      },
      option_toggle_dropdown: (id: number) => { this.model.open_dropdown = this.model.open_dropdown === id ? -1 : id; },
      option_dropdown_option_click: (id: number, index: number) => this.choose(id, index),
      option_click_close: close,
      option_toggle_windowed_mode: () => this.toggleFullScreen(),
      option_toggle_disable_effects: () => this.setQuality({ effects: !this.settings.quality.effects }),
      option_toggle_show_fps_counter: () => { this.settings.showFps = !this.settings.showFps; this.applyPage(); saveSettings(this.settings); },
      option_toggle_show_ping: () => { this.settings.showPing = !this.settings.showPing; this.applyPage(); saveSettings(this.settings); window.dispatchEvent(new CustomEvent('hnmo-ping-toggle', { detail: this.settings.showPing })); },
      option_gauge: () => undefined, // the bars take the pointer themselves (see wireGauges)
    };
    this.sync();
    this.applyPage();
    applyQuality(this.target, this.settings.quality);
    setInterval(() => refreshQuality(), REFRESH_MS);
    const style = document.createElement('style');
    style.textContent = PAGE_TEXT_CSS;
    document.head.append(style);

    window.addEventListener('keydown', (event) => {
      if (isImeComposing(event)) return;
      if (event.key === 'Escape' && this.doc) { this.close(); return; }
      if (isTyping(event)) return;
      if (isPlainKey(event, 'O')) { event.preventDefault(); void this.toggle(); return; }
      if (!event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return;
      const key = letterOf(event);
      if (key === 'P') {
        event.preventDefault();
        const enable = !isPerformanceMode(this.settings.quality);
        this.setQuality(enable ? { ...PERFORMANCE_MODE } : { hideOtherPlayers: false, hideWingsPets: false, reducedEffects: false, viewDistance: 1 });
        this.update();
        this.showPerfToast('Performance mode', 'Chế độ mượt', enable);
      } else if (key === 'O') {
        event.preventDefault();
        const enable = !this.settings.quality.hideOtherPlayers;
        this.setQuality({ hideOtherPlayers: enable });
        this.update();
        this.showPerfToast('Hide other players', 'Ẩn người chơi khác', enable);
      } else if (key === 'W') {
        event.preventDefault();
        const enable = !this.settings.quality.hideWingsPets;
        this.setQuality({ hideWingsPets: enable });
        this.update();
        this.showPerfToast('Hide wings & pets', 'Ẩn cánh và thú cưng', enable);
      } else if (key === 'R') {
        event.preventDefault();
        const enable = !this.settings.quality.reducedEffects;
        this.setQuality({ reducedEffects: enable });
        this.update();
        this.showPerfToast('Fewer skill & item effects', 'Giảm hiệu ứng kỹ năng & vật phẩm', enable);
      }
    });
    window.addEventListener('resize', () => this.place());
    addFullscreenChangeListener(() => this.update());
  }

  get isOpen(): boolean { return this.doc !== null; }
  get current(): GameSettings { return { ...this.settings, quality: { ...this.settings.quality } }; }

  async toggle(): Promise<void> {
    if (this.doc) this.close(); else await this.open();
  }

  async open(): Promise<void> {
    if (this.doc) return;
    this.opening ??= this.openDocument().finally(() => { this.opening = null; });
    await this.opening;
  }

  close(): void {
    this.stopRealmFeatures?.();
    this.stopRealmFeatures = null;
    this.doc?.close();
    this.doc = null;
    this.model.open_dropdown = -1;
  }

  refreshTestSpeed(): void {
    this.update();
  }

  private async openDocument(): Promise<void> {
    const doc = await openDocument('option_window', this.model);
    if (currentSeason() === 'classic') applyApprovedWindowLook(doc, 'menu', 'classic');
    doc.host.setAttribute('role', 'dialog');
    doc.host.setAttribute('aria-modal', 'true');
    doc.host.setAttribute('aria-label', currentLanguage() === 'vi' ? 'Cài đặt' : 'Settings');
    Object.assign(doc.host.style, { position: 'fixed', left: '0', top: '0', width: '100%', height: '100%', pointerEvents: 'none', zIndex: '60' });
    const style = document.createElement('style');
    style.textContent = EXTRA_CSS;
    doc.host.shadowRoot?.append(style, gameArtStyle(`${gameButtonLook('.hnmo-perf-button')}
.hnmo-perf-button { border-width: 0 10px; }
.hnmo-community-row a { color: token(accent-gold); }`));
    this.doc = doc;
    this.leaveOut(doc);
    this.addExtras(doc);
    this.wireGauges(doc);
    this.stopRealmFeatures = onRealmFeaturesChange(() => { this.syncGameplayTab(); this.update(); });
    const update = this.model.__update;
    this.model.__update = () => { this.sync(); this.syncGameplayTab(); update?.(); this.refreshExtras(); };
    this.place();
    this.update();
  }

  private syncGameplayTab(): void {
    if (!this.doc) return;
    const allowed = realmFeatures().muHelper;
    const btn = this.doc.root.querySelectorAll<HTMLElement>('.option-tab-btn')[3];
    const panel = this.doc.root.querySelectorAll<HTMLElement>('.option-tab-panel')[3];
    if (btn) btn.style.display = 'none';
    if (panel) panel.style.display = 'none';
    if (!allowed && this.model.active_tab === 3) {
      this.model.active_tab = 0;
    }
  }

  private update(): void {
    this.model.__update?.();
  }

  // The window is laid out in dp: the dp ratio (TypographyScale) sizes it; its rem text is the native size.
  private place(): void {
    const panel = this.doc?.root;
    if (!panel) return;
    const frame = this.doc?.seasonNine;
    if (frame) {
      const shell = this.doc?.$('#opt_shell') ?? panel;
      const box = this.doc?.$('#panel');
      if (box && box !== shell) {
        Object.assign(box.style, {
          position: 'fixed', left: '0', top: '0', width: '100vw', height: '100vh',
          margin: '0', maxWidth: 'none', maxHeight: 'none', transform: 'none', overflow: 'visible',
        });
      }
      if (shell !== panel) {
        Object.assign(panel.style, {
          position: 'fixed', left: '0', top: '0', width: '100vw', height: '100vh',
          margin: '0', maxWidth: 'none', maxHeight: 'none', transform: 'none', overflow: 'visible',
        });
      }
      const unit = frame.canvasDp ? 1 : SEASON_NINE_UNIT;
      const width = frame.width * unit;
      const height = frame.height * unit;
      const scroll = isShortLandscape();
      const availH = Math.max(200, window.innerHeight - 110);
      const scale = scroll ? (frame.canvasDp ? 1 / SEASON_NINE_UNIT : 1 / unit) : Math.min(fittedPanelScale(width, height, typographyScale()), availH / Math.max(1, height));
      const effective = scale * unit;
      this.doc?.setScale(effective);
      Object.assign(shell.style, {
        position: 'absolute',
        left: '50%',
        top: scroll ? '50%' : 'calc(50% - 28px)',
        right: 'auto',
        bottom: 'auto',
        margin: '0',
        maxHeight: scroll ? `${Math.max(200, (window.innerHeight - 20) / effective)}px` : '',
        overflowY: scroll ? 'auto' : '',
        overflowX: scroll ? 'hidden' : '',
        transform: `translate(-50%, -50%) scale(${effective.toFixed(3)})`,
        transformOrigin: 'center center',
      });
      return;
    }
    const scale = fittedPanelScale(440, 310, typographyScale());
    this.doc?.setScale(scale);
    panel.style.transform = `translate(-50%, -50%) scale(${scale.toFixed(3)})`;
  }

  // The model's values from the settings and the audio system.
  private sync(): void {
    const q = this.settings.quality;
    const audio = audioSystem().getSettings();
    const m = this.model;
    const vi = currentLanguage() === 'vi';
    m.tab_display_label = vi ? 'Hiển thị' : 'Display';
    m.tab_graphics_label = vi ? 'Đồ họa' : 'Graphics';
    m.tab_audio_label = vi ? 'Âm thanh' : 'Audio';
    m.tab_gameplay_label = vi ? 'Lối chơi' : 'Gameplay';
    m.tab_interface_label = vi ? 'Giao diện' : 'Interface';
    m.resolution_row_label = vi ? 'Tỉ lệ vẽ' : 'Render scale';
    m.windowed_mode_label = vi ? 'Chế độ cửa sổ' : 'Windowed mode';
    m.fps_cap_row_label = vi ? 'Giới hạn FPS' : 'FPS limit';
    m.ui_scale_row_label = vi ? 'Cỡ giao diện' : 'UI size';
    m.section_quality_label = vi ? 'Chất lượng' : 'Quality';
    m.section_effects_label = vi ? 'Hiệu ứng' : 'Effects';
    m.section_shadows_label = vi ? 'Bóng' : 'Shadows';
    m.disable_effects_label = vi ? 'Tắt hiệu ứng kỹ năng' : 'Disable skill effects';
    m.sound_volume_label = vi ? 'Âm lượng hiệu ứng' : 'Sound volume';
    m.music_volume_label = vi ? 'Âm lượng nhạc nền' : 'Music volume';
    m.show_fps_counter_label = vi ? 'Hiện bộ đếm FPS' : 'Show FPS counter';
    m.show_ping_label = vi ? 'Hiện ping' : 'Show ping';
    m.resolution_index = RENDER_SCALES.indexOf(q.renderScale);
    m.resolution_value_label = (m.resolution_labels as string[])[RENDER_SCALES.indexOf(q.renderScale)];
    m.windowed_mode = !activeFullscreenElement();
    m.fps_cap_index = FPS_CAPS.indexOf(q.fpsCap);
    m.fps_cap_value_label = (m.fps_cap_labels as string[])[FPS_CAPS.indexOf(q.fpsCap)];
    m.ui_scale_index = UI_SIZES.indexOf(this.settings.uiSize);
    m.ui_scale_value_label = `${this.settings.uiSize} %`;
    m.disable_effects = !q.effects;
    m.sound_volume = audio.effectsLevel;
    m.music_volume = audio.musicLevel;
    m.show_fps_counter = this.settings.showFps;
    m.show_ping = this.settings.showPing;
  }

  private choose(id: number, index: number): void {
    this.model.open_dropdown = -1;
    if (id === 0 && index >= 0 && index < RENDER_SCALES.length) this.setQuality({ renderScale: RENDER_SCALES[index] });
    else if (id === 1 && index >= 0 && index < FPS_CAPS.length) this.setQuality({ fpsCap: FPS_CAPS[index] });
    else if (id === 5 && index >= 0 && index < UI_SIZES.length) { this.settings.uiSize = UI_SIZES[index]; this.applyPage(); saveSettings(this.settings); window.dispatchEvent(new Event('resize')); }
    else if (id === TEXT_SIZE_DROPDOWN && index >= 0 && index < TEXT_SCALES.length) { this.settings.textSize = index; this.applyPage(); saveSettings(this.settings); }
    else if (id === VIEW_DISTANCE_DROPDOWN && index >= 0 && index < VIEW_DISTANCES.length) this.setQuality({ viewDistance: VIEW_DISTANCES[index] });
    else if (id === TEXTURE_QUALITY_DROPDOWN && index >= 0 && index < TEXTURE_QUALITY_VALUES.length) {
      this.settings.textureQuality = TEXTURE_QUALITY_VALUES[index];
      saveSettings(this.settings);
      this.actions.textureQualityChanged?.(this.settings.textureQuality);
    } else if (id === HD_VISUALS_DROPDOWN && index >= 0 && index < this.extras.hdTiers.length) {
      this.setQuality({ hdVisuals: this.extras.hdTiers[index] });
    } else if (id === HUD_MODE_DROPDOWN && index >= 0 && index < HUD_MODES.length) {
      this.settings.hudMode = HUD_MODES[index];
      saveSettings(this.settings);
      this.actions.hudModeChanged?.(this.settings.hudMode);
    } else if (id === TEST_SPEED_DROPDOWN && index >= 0 && index < TEST_SPEED_VALUES.length) {
      const current = this.actions.testSpeedState?.();
      this.actions.testSpeedChanged?.({
        speedMultiplier: TEST_SPEED_VALUES[index],
        fastClickToMove: current?.fastClickToMove ?? false,
      });
    }
  }

  setHudMode(mode: HudMode): void {
    this.settings.hudMode = mode;
    saveSettings(this.settings);
    this.actions.hudModeChanged?.(mode);
    this.update();
  }

  /** Switches the names of the items and the zen on the ground on or off, and keeps the choice in the browser. */
  setGroundNames(on: boolean): void {
    this.settings.groundNames = on;
    saveSettings(this.settings);
    this.actions.groundNamesChanged?.(on);
  }

  setWakeLock(enabled: boolean): void {
    this.settings.wakeLock = enabled;
    setWakeLockEnabled(enabled);
    saveSettings(this.settings);
    this.update();
  }

  private preBatterySaverQuality: QualitySettings | null = null;

  setBatterySaver(enabled: boolean): void {
    if (enabled) {
      if (!isBatterySaver(this.settings.quality)) {
        this.preBatterySaverQuality = { ...this.settings.quality };
      }
      this.setQuality({ ...BATTERY_SAVER });
    } else {
      const restore = this.preBatterySaverQuality ?? { ...DEFAULT_QUALITY };
      this.preBatterySaverQuality = null;
      this.setQuality(restore);
    }
    this.update();
  }

  setPerformanceOption(change: Partial<QualitySettings>): void {
    this.setQuality(change);
    this.update();
  }

  private showPerfToast(en: string, vi: string, on: boolean): void {
    if (!this.toastEl) {
      this.toastEl = document.createElement('div');
      this.toastEl.id = 'hnmo-perf-toast';
      this.toastEl.className = 'hnmo-scoreboard';
      ensureGameArt();
      Object.assign(this.toastEl.style, {
        position: 'fixed', top: '48px', left: '50%', transform: 'translateX(-50%)', zIndex: '95',
        pointerEvents: 'none', transition: 'opacity 0.2s',
      });
      document.body.append(this.toastEl);
    }
    const isVi = currentLanguage() === 'vi';
    this.toastEl.textContent = `${isVi ? vi : en}: ${on ? (isVi ? 'BẬT' : 'ON') : (isVi ? 'TẮT' : 'OFF')}`;
    this.toastEl.style.opacity = '1';
    window.clearTimeout(this.toastTimer);
    this.toastTimer = window.setTimeout(() => { if (this.toastEl) this.toastEl.style.opacity = '0'; }, 2200);
  }

  private setQuality(change: Partial<QualitySettings>): void {
    this.settings.quality = { ...this.settings.quality, ...change };
    applyQuality(this.target, this.settings.quality);
    saveSettings(this.settings);
  }

  private applyPage(): void {
    setUiScalePercent(this.settings.uiSize);
    document.documentElement.style.setProperty('--hnmo-text-scale', String(TEXT_SCALES[this.settings.textSize]));
    setWakeLockEnabled(this.settings.wakeLock);
    this.actions.hudModeChanged?.(this.settings.hudMode);
    const fps = document.getElementById('fps');
    if (fps) fps.hidden = !this.settings.showFps;
    const ping = document.getElementById('hnmo_ping');
    if (ping) ping.hidden = !this.settings.showPing;
  }

  private toggleFullScreen(): void {
    void toggleFullscreen().then(() => this.update());
  }

  private setMuted(muted: boolean): void {
    audioSystem().setMuted(muted);
  }

  // Rows and tabs of the desktop window the web game has nothing for.
  private leaveOut(doc: RmlDocument): void {
    const panels = [...doc.root.querySelectorAll<HTMLElement>('.option-tab-panel')];
    const rowOf = (selector: string): Element | null => doc.root.querySelector(selector)?.closest('.option-row') ?? null;
    const keep = new Set<Element | null>([
      rowOf('[data-event-click="option_toggle_dropdown(0)"]'),
      isFullscreenSupported() ? rowOf('[data-event-click="option_toggle_windowed_mode"]') : null,
      rowOf('[data-event-click="option_toggle_dropdown(1)"]'), rowOf('[data-event-click="option_toggle_dropdown(5)"]'),
      rowOf('[data-event-click="option_toggle_disable_effects"]'),
      rowOf('[data-event-mousedown="option_gauge(0)"]'), rowOf('[data-event-mousedown="option_gauge(1)"]'),
      rowOf('[data-event-click="option_toggle_show_fps_counter"]'),
    ]);
    const graphicsSections = panels[1]?.querySelectorAll(':scope > .option-section');
    keep.add(graphicsSections?.[0] ?? null);
    keep.add(graphicsSections?.[1] ?? null);
    for (const panel of panels) {
      for (const child of panel.children) if (!keep.has(child)) child.classList.add('hnmo-left-out');
    }
    const tabBtn = doc.root.querySelectorAll<HTMLElement>('.option-tab-btn')[3];
    tabBtn?.classList.add('hnmo-left-out'); // Gameplay
    // Web has no vsync toggle; option_window.rml renders an empty checkbox row under "Windowed mode" unless hidden.
    doc.root.querySelector<HTMLElement>('[data-event-click="option_toggle_vsync"]')?.classList.add('hnmo-left-out');
    if (tabBtn) tabBtn.style.display = 'none';
    if (panels[3]) panels[3].style.display = 'none';
  }

  private addExtras(doc: RmlDocument): void {
    const panels = [...doc.root.querySelectorAll<HTMLElement>('.option-tab-panel')];
    const graphics = panels[1], audio = panels[2];
    if (graphics) {
      const viGfx = currentLanguage() === 'vi';
      const lowSpec = checkboxRow(viGfx ? 'Chế độ cấu hình yếu' : 'Low-spec mode', () => {
        this.setQuality(isLowSpec(this.settings.quality) ? { ...DEFAULT_QUALITY } : { ...LOW_SPEC });
        this.update();
      });
      lowSpec.row.id = 'hnmo_low_spec';
      const batterySaver = checkboxRow(viGfx ? 'Tiết kiệm pin (30 FPS)' : 'Battery saver (30 FPS)', () => {
        this.setBatterySaver(!isBatterySaver(this.settings.quality));
      });
      batterySaver.row.id = 'hnmo_battery_saver';
      const perfMode = checkboxRow(viGfx ? 'Chế độ mượt (Alt+P)' : 'Performance mode (Alt+P)', () => {
        this.setQuality(isPerformanceMode(this.settings.quality) ? { hideOtherPlayers: false, hideWingsPets: false, reducedEffects: false, viewDistance: 1 } : { ...PERFORMANCE_MODE });
        this.update();
      });
      perfMode.row.id = 'hnmo_perf_mode';
      perfMode.row.title = viGfx
        ? 'Ẩn người chơi khác, cánh, thú cưng và hiệu ứng nặng khi đông người (Alt+P)'
        : 'Hides other players, wings, pets, and heavy effects for crowded events (Alt+P)';
      const hidePlayers = checkboxRow(viGfx ? 'Ẩn người chơi khác (Alt+O)' : 'Hide other players (Alt+O)', () => {
        this.setQuality({ hideOtherPlayers: !this.settings.quality.hideOtherPlayers });
        this.update();
      });
      hidePlayers.row.id = 'hnmo_hide_players';
      const hideWingsPets = checkboxRow(viGfx ? 'Ẩn cánh và thú cưng (Alt+W)' : 'Hide wings and pets (Alt+W)', () => {
        this.setQuality({ hideWingsPets: !this.settings.quality.hideWingsPets });
        this.update();
      });
      hideWingsPets.row.id = 'hnmo_hide_wings_pets';
      const reducedEffects = checkboxRow(viGfx ? 'Giảm hiệu ứng kỹ năng & vật phẩm (Alt+R)' : 'Fewer skill and item effects (Alt+R)', () => {
        this.setQuality({ reducedEffects: !this.settings.quality.reducedEffects });
        this.update();
      });
      reducedEffects.row.id = 'hnmo_reduced_effects';
      const mapWeather = checkboxRow(viGfx ? 'Thời tiết & ánh sáng theo bản đồ' : 'Map weather & lighting', () => {
        this.settings.mapWeather = !this.settings.mapWeather;
        saveSettings(this.settings);
        this.actions.mapWeatherChanged?.(this.settings.mapWeather);
        this.update();
      });
      mapWeather.row.id = 'hnmo_map_weather';
      mapWeather.row.title = viGfx
        ? 'Hiệu ứng tuyết, mưa, đèn lồng và ánh sáng nhẹ theo từng bản đồ (tự giảm trên điện thoại).'
        : 'Lightweight snow, rain, festival lanterns and fog tint per map (auto-reduced on phone/low-spec).';
      const classicPlus15Label = resolveClassicPlus15Effect(null, 15, viGfx ? 'vi' : 'en').label;
      const classicPlus15 = checkboxRow(classicPlus15Label, () => {
        this.settings.classicPlus15 = !this.settings.classicPlus15;
        saveSettings(this.settings);
        this.update();
      });
      classicPlus15.row.id = 'hnmo_classic_plus15';
      classicPlus15.row.title = viGfx
        ? 'Làm mờ trong suốt trang bị +15 trên Classic 0.97d (không đổi chỉ số, giữ nguyên bóng và tên).'
        : 'Renders +15 armor and weapons semi-transparent on Classic 0.97d (zero stat change, keeps shadow and nameplate).';
      classicPlus15.row.hidden = !(realmFeatures().isClassic || currentSeason() === 'classic');
      const groundNames = checkboxRow(viGfx ? 'Hiện tên vật phẩm và zen trên đất (Alt)' : 'Show item and zen names on the ground (Alt)', () => {
        this.setGroundNames(!(this.actions.groundNamesState?.() ?? this.settings.groundNames));
        this.update();
      });
      groundNames.row.id = 'hnmo_ground_names';
      groundNames.row.title = viGfx
        ? 'Hiện tên vật phẩm và zen rơi trên đất. Phím Alt cũng làm tương tự: giữ hoặc nhấn một lần để bật cố định.'
        : 'Shows the names of the items and the zen on the ground. The Alt key does the same: hold it, or press it once to keep them on.';
      // View distance: a dropdown like the window's own.
      const row = document.createElement('div');
      row.className = 'option-row option-select-row hnmo-extra';
      row.id = 'hnmo_view_distance';
      const label = document.createElement('span');
      label.className = 'option-row-label';
      label.textContent = viGfx ? 'Tầm nhìn' : 'View distance';
      const dropdown = document.createElement('div');
      dropdown.className = 'option-dropdown';
      const value = document.createElement('div');
      value.className = 'option-dropdown-value';
      value.addEventListener('click', () => { this.model.open_dropdown = this.model.open_dropdown === VIEW_DISTANCE_DROPDOWN ? -1 : VIEW_DISTANCE_DROPDOWN; this.update(); });
      const list = document.createElement('div');
      list.className = 'option-dropdown-list';
      const options = (viGfx ? VIEW_DISTANCE_LABELS_VI : VIEW_DISTANCE_LABELS).map((text, index) => {
        const option = document.createElement('div');
        option.className = 'option-dropdown-option';
        option.textContent = text;
        option.addEventListener('click', () => { this.choose(VIEW_DISTANCE_DROPDOWN, index); this.update(); });
        return option;
      });
      list.append(...options);
      dropdown.append(value, list);
      row.append(label, dropdown);
      const first = graphics.querySelector(':scope > .option-section');
      if (first) first.after(lowSpec.row, batterySaver.row, perfMode.row, hidePlayers.row, hideWingsPets.row, reducedEffects.row, mapWeather.row, classicPlus15.row, groundNames.row, row);
      else graphics.prepend(lowSpec.row, batterySaver.row, perfMode.row, hidePlayers.row, hideWingsPets.row, reducedEffects.row, mapWeather.row, classicPlus15.row, groundNames.row, row);
      const tex = this.dropdownRow(viGfx ? 'Chất lượng kết cấu' : 'Texture quality', TEXTURE_QUALITY_DROPDOWN, viGfx ? TEXTURE_QUALITY_LABELS_VI : TEXTURE_QUALITY_LABELS);
      tex.row.id = 'hnmo_texture_quality';
      row.after(tex.row);
      const allowedHdTiers = availableHdVisualsTiers(this.target.renderer);
      const allHdOptions = getHdVisualsTierOptions(viGfx ? 'vi' : 'en');
      const hdLabels = allowedHdTiers.map((tier) => allHdOptions.find((o) => o.value === tier)?.label ?? tier);
      const hdRow = this.dropdownRow(viGfx ? 'Đồ họa (Classic / HD)' : 'Visual preset', HD_VISUALS_DROPDOWN, hdLabels);
      hdRow.row.id = 'hnmo_hd_visuals';
      const hdLabel = hdRow.row.querySelector<HTMLElement>('.option-row-label');
      if (hdLabel) hdLabel.id = 'hnmo_hd_visuals_label';
      hdRow.value.setAttribute('role', 'combobox');
      hdRow.value.setAttribute('tabindex', '0');
      hdRow.value.setAttribute('aria-haspopup', 'listbox');
      hdRow.value.setAttribute('aria-controls', 'hnmo_hd_visuals_list');
      hdRow.value.setAttribute('aria-labelledby', 'hnmo_hd_visuals_label');
      hdRow.value.setAttribute('aria-expanded', 'false');
      hdRow.list.id = 'hnmo_hd_visuals_list';
      hdRow.list.setAttribute('role', 'listbox');
      hdRow.list.setAttribute('aria-labelledby', 'hnmo_hd_visuals_label');
      hdRow.options.forEach((opt, idx) => {
        opt.id = `hnmo_hd_visuals_opt_${idx}`;
        opt.setAttribute('role', 'option');
        opt.setAttribute('tabindex', '-1');
      });
      hdRow.value.addEventListener('keydown', (event) => {
        const isOpen = this.model.open_dropdown === HD_VISUALS_DROPDOWN;
        if (event.key === 'Enter' || event.key === ' ') {
          event.preventDefault();
          this.model.open_dropdown = isOpen ? -1 : HD_VISUALS_DROPDOWN;
          this.update();
        } else if (event.key === 'Escape' && isOpen) {
          event.preventDefault();
          event.stopPropagation();
          this.model.open_dropdown = -1;
          this.update();
        } else if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
          event.preventDefault();
          const curIdx = Math.max(0, this.extras.hdTiers.indexOf(this.settings.quality.hdVisuals));
          const nextIdx = (curIdx + (event.key === 'ArrowDown' ? 1 : -1) + this.extras.hdTiers.length) % this.extras.hdTiers.length;
          this.choose(HD_VISUALS_DROPDOWN, nextIdx);
          this.update();
        }
      });
      tex.row.after(hdRow.row);
      // The performance report (Ctrl+Shift+P too): records 15 seconds and shows what the frames cost.
      if (this.actions.performanceReport) {
        const report = document.createElement('div');
        report.className = 'option-row hnmo-extra';
        report.id = 'hnmo_perf_report';
        const reportLabel = document.createElement('span');
        reportLabel.className = 'option-row-label';
        reportLabel.textContent = viGfx ? 'Báo cáo hiệu năng' : 'Performance report';
        const button = document.createElement('div');
        button.className = 'hnmo-perf-button';
        button.textContent = viGfx ? 'Ghi' : 'Record';
        button.title = 'Ctrl+Shift+P';
        button.addEventListener('click', () => this.actions.performanceReport?.());
        report.append(reportLabel, button);
        graphics.append(report);
      }
      this.extras = {
        ...this.extras,
        lowSpec: lowSpec.box, batterySaver: batterySaver.box, perfMode: perfMode.box, hidePlayers: hidePlayers.box,
        hideWingsPets: hideWingsPets.box, reducedEffects: reducedEffects.box, mapWeather: mapWeather.box, classicPlus15: classicPlus15.box, classicPlus15Row: classicPlus15.row, groundNames: groundNames.box,
        viewValue: value, viewList: list, viewOptions: options,
        texValue: tex.value, texList: tex.list, texOptions: tex.options,
        hdValue: hdRow.value, hdList: hdRow.list, hdOptions: hdRow.options, hdTiers: allowedHdTiers,
      };
    }
    const display = panels[0];
    const uiRow = doc.root.querySelector('[data-event-click="option_toggle_dropdown(5)"]')?.closest('.option-row');
    if (display && uiRow) {
      const vi = currentLanguage() === 'vi';
      const { row, value, list, options } = this.dropdownRow(vi ? 'Cỡ chữ' : 'Text size', TEXT_SIZE_DROPDOWN, vi ? TEXT_SIZE_LABELS_VI : TEXT_SIZE_LABELS);
      row.id = 'hnmo_text_size';
      uiRow.after(row);
      const hud = this.dropdownRow(
        vi ? 'Điều khiển' : 'Controls',
        HUD_MODE_DROPDOWN,
        vi ? HUD_MODE_LABELS_VI : HUD_MODE_LABELS,
      );
      hud.row.id = 'hnmo_hud_mode';
      row.after(hud.row);
      const wake = checkboxRow(vi ? 'Giữ sáng màn hình' : 'Keep screen awake', () => {
        this.setWakeLock(!this.settings.wakeLock);
      });
      wake.row.id = 'hnmo_wake_lock';
      hud.row.after(wake.row);
      this.extras = { ...this.extras, textValue: value, textList: list, textOptions: options, hudValue: hud.value, hudList: hud.list, hudOptions: hud.options, wakeLock: wake.box };
    }
    const interfaceTab = panels[4];
    if (interfaceTab) {
      const vi = currentLanguage() === 'vi';
      const filter = checkboxRow(vi ? 'Ẩn từ ngữ thô tục trong chat' : 'Hide rude words in the chat', () => { setWordFilter(!wordFilterOn()); this.update(); });
      filter.row.id = 'hnmo_word_filter';
      const slideHelp = checkboxRow(vi ? 'Dòng hướng dẫn chạy' : 'Slide help', () => {
        this.settings.slideHelp = !this.settings.slideHelp;
        saveSettings(this.settings);
        window.dispatchEvent(new CustomEvent('hnmo-slide-help-changed', { detail: { enabled: this.settings.slideHelp } }));
        this.update();
      });
      slideHelp.row.id = 'hnmo_slide_help';
      interfaceTab.append(filter.row, slideHelp.row);
      this.extras.wordFilter = filter.box;
      this.extras.slideHelp = slideHelp.box;
      if (this.actions.switchCharacter) {
        const row = this.actionRow('hnmo_switch_character', vi ? 'Đổi nhân vật' : 'Switch character', vi ? 'Đổi' : 'Switch', () => {
          this.close();
          this.actions.switchCharacter?.();
        });
        interfaceTab.append(row);
        this.extras.switchCharRow = row;
      }
      if (this.actions.switchServer) {
        const row = this.actionRow('hnmo_switch_server', vi ? 'Đổi server' : 'Switch server', vi ? 'Đổi' : 'Switch', () => {
          this.close();
          this.actions.switchServer?.();
        });
        interfaceTab.append(row);
        this.extras.switchServerRow = row;
      }
      const cameraLock = checkboxRow(vi ? 'Khóa xoay camera' : 'Lock camera', () => {
        this.settings.cameraLocked = !this.settings.cameraLocked;
        saveSettings(this.settings);
        this.actions.cameraLockedChanged?.(this.settings.cameraLocked);
        this.refreshExtras();
      });
      cameraLock.row.id = 'hnmo_lock_camera';
      const resetCameraRow = this.actionRow(
        'hnmo_reset_camera',
        vi ? 'Góc nhìn mặc định (Home)' : 'Default camera view (Home)',
        vi ? 'Đặt lại góc nhìn' : 'Reset camera',
        () => { this.actions.resetCamera?.(); },
      );
      interfaceTab.append(cameraLock.row, resetCameraRow);
      this.extras.cameraLock = cameraLock.box;
      if (this.actions.testSpeedState) {
        const speedRow = this.dropdownRow(
          vi ? 'Tốc độ thử nghiệm' : 'Game speed (Test mode)',
          TEST_SPEED_DROPDOWN,
          vi ? TEST_SPEED_LABELS_VI : TEST_SPEED_LABELS_EN,
        );
        speedRow.row.id = 'hnmo_test_speed';
        const fastClick = checkboxRow(vi ? 'Nhấp chuột di chuyển nhanh (Thử nghiệm)' : 'Fast click-to-move (Test mode)', () => {
          const cur = this.actions.testSpeedState?.();
          this.actions.testSpeedChanged?.({
            speedMultiplier: cur?.speedMultiplier ?? 1,
            fastClickToMove: !(cur?.fastClickToMove ?? false),
          });
        });
        fastClick.row.id = 'hnmo_fast_click_move';
        interfaceTab.append(speedRow.row, fastClick.row);
        this.extras.testSpeedRow = speedRow.row;
        this.extras.testSpeedValue = speedRow.value;
        this.extras.testSpeedList = speedRow.list;
        this.extras.testSpeedOptions = speedRow.options;
        this.extras.fastClickRow = fastClick.row;
        this.extras.fastClickBox = fastClick.box;
      }
      if (isServiceWorkerSupported() && !isStandalonePwa()) {
        const row = this.actionRow(
          'hnmo_pwa_install',
          vi ? 'Cài lên màn hình chính' : 'Install / Add to Home Screen',
          canPromptInstall() ? (vi ? 'Cài' : 'Install') : (vi ? 'Hướng dẫn' : 'How to'),
          () => {
            if (canPromptInstall()) {
              void triggerInstallPrompt().then(() => this.refreshExtras());
            } else if (isIosSafari()) {
              this.showPerfToast(iosInstallInstructions(false), iosInstallInstructions(true), true);
            }
          },
        );
        interfaceTab.append(row);
        this.extras.installAppRow = row;
        onInstallPromptChange(() => this.refreshExtras());
      }
      const linksRow = document.createElement('div');
      linksRow.className = 'option-row hnmo-extra hnmo-community-row';
      linksRow.id = 'hnmo_community_links';
      linksRow.style.cssText = 'justify-content:center;gap:8px;opacity:0.8;margin-top:8px;font-size:12px;';
      const site = document.createElement('a');
      site.href = 'https://hnmo.au';
      site.target = '_blank';
      site.rel = 'noopener noreferrer';
      site.textContent = vi ? 'Trang web HNMO' : 'HNMO website';
      site.title = site.textContent;
      site.setAttribute('aria-label', site.textContent);
      site.style.cssText = 'text-decoration:none;';
      const dot = document.createElement('span');
      dot.textContent = '·';
      dot.setAttribute('aria-hidden', 'true');
      const fb = document.createElement('a');
      fb.href = 'https://www.facebook.com/hnmodevelopments';
      fb.target = '_blank';
      fb.rel = 'noopener noreferrer';
      fb.textContent = 'Facebook';
      fb.title = vi ? 'HNMO trên Facebook' : 'HNMO on Facebook';
      fb.setAttribute('aria-label', fb.title);
      fb.style.cssText = 'text-decoration:none;';
      linksRow.append(site, dot, fb);
      if (currentSeason() === 's9') {
        const s9Open = (eventName: string) => () => { this.close(); window.dispatchEvent(new CustomEvent(eventName)); };
        interfaceTab.append(
          this.actionRow('hnmo_s9_gremory', vi ? 'Kho Thưởng Gremory (Alt+K)' : 'Gremory Case (Alt+K)', vi ? 'Mở' : 'Open', s9Open('hnmo-gremory-open')),
          this.actionRow('hnmo_s9_rummy', vi ? 'Túi Sự Kiện & MU Rummy' : 'Event Inventory & MU Rummy', vi ? 'Mở' : 'Open', s9Open('hnmo-rummy-open')),
          this.actionRow('hnmo_s9_matching', vi ? 'Tìm Nhóm / Bang Hội' : 'Party / Guild Matching', vi ? 'Mở' : 'Open', s9Open('hnmo-matching-open')),
          this.actionRow('hnmo_s9_store_search', vi ? 'Tìm Cửa Hàng Cá Nhân' : 'Personal Store Search', vi ? 'Mở' : 'Open', s9Open('hnmo-store-search-open')),
        );
      }
      interfaceTab.append(
        this.actionRow('hnmo_report_bug', vi ? 'Báo lỗi' : 'Report a bug', vi ? 'Mở' : 'Open', () => {
          this.close();
          window.dispatchEvent(new CustomEvent('hnmo-bug-report-open'));
        }),
      );
      const translateItems = checkboxRow(vi ? 'Dịch tên vật phẩm' : 'Translate item names', () => {
        this.settings.translateItemNames = !this.settings.translateItemNames;
        saveSettings(this.settings);
        this.update();
      });
      translateItems.row.id = 'hnmo_translate_item_names';
      interfaceTab.append(translateItems.row);
      this.extras.translateItemNames = translateItems.box;
      interfaceTab.append(linksRow);
    }
    if (audio) {
      const viAudio = currentLanguage() === 'vi';
      const mute = checkboxRow(viAudio ? 'Tắt toàn bộ âm thanh' : 'Mute all sound', () => { this.setMuted(!audioSystem().getSettings().muted); this.update(); });
      mute.row.id = 'hnmo_mute';
      const whisper = checkboxRow(viAudio ? 'Âm thanh tin nhắn mật' : 'Whisper sound', () => {
        this.settings.whisperSound = !this.settings.whisperSound;
        saveSettings(this.settings);
        this.update();
      });
      whisper.row.id = 'hnmo_whisper_sound';
      audio.append(mute.row, whisper.row);
      this.extras.mute = mute.box;
      this.extras.whisperSound = whisper.box;
    }
  }

  // An action button row like the Performance report row (the HNMO rows).
  private actionRow(id: string, text: string, buttonText: string, onClick: () => void): HTMLDivElement {
    const row = document.createElement('div');
    row.className = 'option-row hnmo-extra';
    row.id = id;
    const label = document.createElement('span');
    label.className = 'option-row-label';
    label.textContent = text;
    const button = document.createElement('div');
    button.className = 'hnmo-perf-button';
    button.textContent = buttonText;
    button.addEventListener('click', onClick);
    row.append(label, button);
    return row;
  }

  // A dropdown row like the window's own (the HNMO rows).
  private dropdownRow(text: string, id: number, labels: string[]): { row: HTMLDivElement; value: HTMLDivElement; list: HTMLDivElement; options: HTMLDivElement[] } {
    const row = document.createElement('div');
    row.className = 'option-row option-select-row hnmo-extra';
    const label = document.createElement('span');
    label.className = 'option-row-label';
    label.textContent = text;
    const dropdown = document.createElement('div');
    dropdown.className = 'option-dropdown';
    const value = document.createElement('div');
    value.className = 'option-dropdown-value';
    value.addEventListener('click', () => { this.model.open_dropdown = this.model.open_dropdown === id ? -1 : id; this.update(); });
    const list = document.createElement('div');
    list.className = 'option-dropdown-list';
    const options = labels.map((name, index) => {
      const option = document.createElement('div');
      option.className = 'option-dropdown-option';
      option.textContent = name;
      option.addEventListener('click', () => { this.choose(id, index); this.update(); });
      return option;
    });
    list.append(...options);
    dropdown.append(value, list);
    row.append(label, dropdown);
    return { row, value, list, options };
  }

  private refreshExtras(): void {
    const { lowSpec, batterySaver, wakeLock, mute, viewValue, viewList, viewOptions, texValue, texList, texOptions, hdValue, hdList, hdOptions, hdTiers, hudValue, hudList, hudOptions, textValue, textList, textOptions, switchCharRow, switchServerRow, installAppRow } = this.extras;
    this.extras.wordFilter?.classList.toggle('checked', wordFilterOn());
    const inWorld = this.actions.canSwitchSession?.() ?? false;
    if (switchCharRow) switchCharRow.style.display = inWorld ? '' : 'none';
    if (switchServerRow) switchServerRow.style.display = inWorld ? '' : 'none';
    const ts = this.actions.testSpeedState?.();
    const showTestSpeed = Boolean(ts?.visible);
    if (this.extras.testSpeedRow) this.extras.testSpeedRow.style.display = showTestSpeed ? '' : 'none';
    if (this.extras.fastClickRow) this.extras.fastClickRow.style.display = showTestSpeed ? '' : 'none';
    if (showTestSpeed && ts) {
      const vi = currentLanguage() === 'vi';
      const labels = vi ? TEST_SPEED_LABELS_VI : TEST_SPEED_LABELS_EN;
      const presetIdx = TEST_SPEED_VALUES.indexOf(ts.speedMultiplier as typeof TEST_SPEED_VALUES[number]);
      if (this.extras.testSpeedValue) {
        const chosen = presetIdx >= 0 ? labels[presetIdx] : `x${ts.speedMultiplier}`;
        this.extras.testSpeedValue.textContent = ts.waiting ? `${chosen} ${vi ? '(đang chờ)' : '(waiting)'}` : chosen;
        this.extras.testSpeedValue.title = ts.waiting
          ? (vi ? 'Có người chơi khác trên bản đồ này: bản đồ đang chạy tốc độ thường.' : 'Another player is on this map: it runs at normal speed.')
          : '';
      }
      this.extras.testSpeedList?.classList.toggle('hidden', this.model.open_dropdown !== TEST_SPEED_DROPDOWN);
      this.extras.testSpeedOptions.forEach((opt, i) => opt.classList.toggle('selected', i === presetIdx));
      this.extras.fastClickBox?.classList.toggle('checked', ts.fastClickToMove);
    }
    if (installAppRow) {
      const showInstall = isServiceWorkerSupported() && !isStandalonePwa() && (canPromptInstall() || isIosSafari());
      installAppRow.style.display = showInstall ? '' : 'none';
      const btn = installAppRow.querySelector<HTMLElement>('.hnmo-perf-button');
      if (btn) {
        const vi = currentLanguage() === 'vi';
        btn.textContent = canPromptInstall() ? (vi ? 'Cài' : 'Install') : (vi ? 'Hướng dẫn' : 'How to');
      }
    }
    const vi = currentLanguage() === 'vi';
    if (textValue) textValue.textContent = (vi ? TEXT_SIZE_LABELS_VI : TEXT_SIZE_LABELS)[this.settings.textSize] ?? '';
    textList?.classList.toggle('hidden', this.model.open_dropdown !== TEXT_SIZE_DROPDOWN);
    textOptions.forEach((option, i) => option.classList.toggle('selected', i === this.settings.textSize));
    const hudIndex = HUD_MODES.indexOf(this.settings.hudMode);
    if (hudValue) hudValue.textContent = (vi ? HUD_MODE_LABELS_VI : HUD_MODE_LABELS)[hudIndex] ?? '';
    hudList?.classList.toggle('hidden', this.model.open_dropdown !== HUD_MODE_DROPDOWN);
    hudOptions.forEach((option, i) => option.classList.toggle('selected', i === hudIndex));
    wakeLock?.classList.toggle('checked', this.settings.wakeLock);
    const q = this.settings.quality;
    lowSpec?.classList.toggle('checked', isLowSpec(q));
    batterySaver?.classList.toggle('checked', isBatterySaver(q));
    this.extras.perfMode?.classList.toggle('checked', isPerformanceMode(q));
    this.extras.hidePlayers?.classList.toggle('checked', q.hideOtherPlayers);
    this.extras.hideWingsPets?.classList.toggle('checked', q.hideWingsPets);
    this.extras.reducedEffects?.classList.toggle('checked', q.reducedEffects);
    this.extras.mapWeather?.classList.toggle('checked', this.settings.mapWeather);
    if (this.extras.classicPlus15Row) this.extras.classicPlus15Row.hidden = !(realmFeatures().isClassic || currentSeason() === 'classic');
    this.extras.classicPlus15?.classList.toggle('checked', this.settings.classicPlus15);
    this.extras.groundNames?.classList.toggle('checked', this.actions.groundNamesState?.() ?? this.settings.groundNames);
    this.extras.slideHelp?.classList.toggle('checked', this.settings.slideHelp);
    this.extras.whisperSound?.classList.toggle('checked', this.settings.whisperSound);
    this.extras.translateItemNames?.classList.toggle('checked', this.settings.translateItemNames);
    this.extras.cameraLock?.classList.toggle('checked', this.settings.cameraLocked);
    mute?.classList.toggle('checked', audioSystem().getSettings().muted);
    const index = VIEW_DISTANCES.indexOf(q.viewDistance);
    if (viewValue) viewValue.textContent = (vi ? VIEW_DISTANCE_LABELS_VI : VIEW_DISTANCE_LABELS)[index] ?? '';
    viewList?.classList.toggle('hidden', this.model.open_dropdown !== VIEW_DISTANCE_DROPDOWN);
    viewOptions.forEach((option, i) => option.classList.toggle('selected', i === index));
    const texIndex = TEXTURE_QUALITY_VALUES.indexOf(this.settings.textureQuality);
    if (texValue) texValue.textContent = (vi ? TEXTURE_QUALITY_LABELS_VI : TEXTURE_QUALITY_LABELS)[texIndex] ?? '';
    texList?.classList.toggle('hidden', this.model.open_dropdown !== TEXTURE_QUALITY_DROPDOWN);
    texOptions.forEach((option, i) => option.classList.toggle('selected', i === texIndex));
    const hdOpts = getHdVisualsTierOptions(vi ? 'vi' : 'en');
    const hdIndex = Math.max(0, hdTiers.indexOf(q.hdVisuals));
    const activeHdTier = hdTiers[hdIndex] ?? 'classic';
    if (hdValue) {
      hdValue.textContent = hdOpts.find((o) => o.value === activeHdTier)?.label ?? activeHdTier;
      hdValue.setAttribute('aria-expanded', String(this.model.open_dropdown === HD_VISUALS_DROPDOWN));
      hdValue.setAttribute('aria-activedescendant', `hnmo_hd_visuals_opt_${hdIndex}`);
    }
    hdList?.classList.toggle('hidden', this.model.open_dropdown !== HD_VISUALS_DROPDOWN);
    hdOptions.forEach((option, i) => {
      option.classList.toggle('selected', i === hdIndex);
      option.setAttribute('aria-selected', String(i === hdIndex));
    });
  }

  // The volume bars: press or drag along a bar, or turn the wheel over it (COptionWindow::RmlGaugeEvent:
  // the level is the nearest of 0..10, a press left of the bar reads 0).
  private wireGauges(doc: RmlDocument): void {
    for (const hit of doc.root.querySelectorAll<HTMLElement>('[data-event-mousedown^="option_gauge("]')) {
      const gauge = Number(/option_gauge\((\d+)\)/.exec(hit.getAttribute('data-event-mousedown') ?? '')?.[1] ?? -1);
      if (gauge !== 0 && gauge !== 1) continue;
      const set = (level: number) => {
        const audio = audioSystem();
        if (gauge === 0) audio.setEffectsLevel(level); else audio.setMusicLevel(level);
        this.update();
      };
      const level = () => (gauge === 0 ? audioSystem().getSettings().effectsLevel : audioSystem().getSettings().musicLevel);
      const fromPointer = (event: PointerEvent) => {
        const rect = hit.getBoundingClientRect();
        const x = event.clientX - rect.left;
        set(x < 0 ? 0 : Math.min(MAX_VOLUME_LEVEL, Math.floor((MAX_VOLUME_LEVEL * x) / rect.width + 0.5)));
      };
      hit.addEventListener('pointerdown', (event) => {
        event.preventDefault();
        hit.setPointerCapture(event.pointerId);
        fromPointer(event);
      });
      hit.addEventListener('pointermove', (event) => { if (hit.hasPointerCapture(event.pointerId)) fromPointer(event); });
      hit.addEventListener('wheel', (event) => {
        event.preventDefault();
        set(Math.max(0, Math.min(MAX_VOLUME_LEVEL, level() + (event.deltaY < 0 ? 1 : -1))));
      }, { passive: false });
    }
  }
}

/** Makes the settings window and applies the saved settings (main.ts calls this once). */
export function setUpSettings(target: QualityTarget, actions: SettingsActions = {}): SettingsWindow {
  return new SettingsWindow(target, actions);
}
