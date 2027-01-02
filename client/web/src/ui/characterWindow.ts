// The character window (character_info.rml), as the desktop client's CCharacterInfoWindow
// (UI/Character/CharacterInfoWindow.cpp): the name, class and server, the level, experience and points to spend,
// the five stats with the lines below them (damage and rates, defense, speed, life, mana, wizardry, curse and
// skill damage, by class; game/characterCalc.ts works the numbers out), the stats' "+" buttons that spend a point
// (IncreaseCharacterStatPoint; game/stats.ts follows the server's answer), the hints of the damage and critical
// damage rate lines, and the close buttons.

import { addWebStyle, openDocument, prepareDocument } from './rml.js';
import { applyApprovedWindowLook } from './windowLook.js';
import type { RmlDocument, RmlModel } from './rml.js';
import { ItemTooltipView } from './itemTooltipView.js';
import { classDisplayName } from '../net/session.js';
import type { Connection } from '../net/connection.js';
import { read, type PacketValues } from '../net/packets.js';
import { currentSeason } from '../dataRoot.js';
import type { CharacterStats } from '../game/stats.js';
import { EQUIPMENT_SLOTS, type Inventory } from '../game/inventory.js';
import { itemCombatValues, loadTooltipData, type TooltipLine } from '../game/itemTooltip.js';
import { loadSkillData, skillInfo } from '../game/skills.js';
import { BaseClass, characterSheet, withServerValues, type CharacterSheet, type HeroStats, type LineSource, type ServerCharacterValues, type WornItem } from '../game/characterCalc.js';
import { onRealmFeaturesChange, realmFeatures } from '../game/seasonNineClient.js';
import { currentLanguage, localText, onLanguageChange } from '../i18n.js';
import { measureText, panelTextPx, textScale, uiScale, dockedRowScale, fittedDockTop } from './nativeText.js';
import { dockedPanelWidth, placeSeasonNineDocked, SEASON_NINE_UNIT } from './seasonNineLayout.js';
import { refusedInArena } from './serverAnswer.js';

const PANEL_WIDTH = 190; // CHAINFO_WINDOW_WIDTH
const PANEL_HEIGHT = 429;
const TEXT_MARGIN = 16;     // the frame's art at each side, which no text runs onto
const SUMMARY_MARGIN = 21;  // the same for the box with the level and experience
const LABEL_WIDTH = 66;     // the plate of a stat's name, left of its value
/** For the web only, the desktop reads the same rcss (whose image-color tints pictures only, here it would darken the texts too): a stat's name on one line in the middle of its 74 units, the level clear of the line below it. */
const WEB_CSS = `
#panel { filter: none; }
#panel::before { content: ''; position: absolute; inset: 0; background: rgba(8, 11, 16, .4); pointer-events: none; }
.classic-header-plate ~ #classname, .classic-header-plate ~ #servername { line-height: calc(9px * var(--root-scale)); } .classic-header-plate ~ #classname { top: 26.5px; } .classic-header-plate ~ #servername { top: 36.5px; }
.attr-label.counter-scaled { left: 20px; width: calc(64px * var(--root-scale)); margin-left: 0; white-space: nowrap; }
.exp-label.counter-scaled { left: 16px; white-space: nowrap; }
.exp-text.counter-scaled { left: 75px; width: calc(96px * var(--root-scale)); text-align: right; }
.point-text.counter-scaled, .point-probability-text.counter-scaled { left: 16px; width: calc(154px * var(--root-scale)); white-space: nowrap; }
.level-text.counter-scaled { top: 56px; }
`;
const PVP_NEUTRAL = 3;   // CHARACTER::PK of a player who killed no one
const VALUES_REQUEST_MS = 1000; // items, effects and skills change the server's values while the window is open
const REFRESH_MS = 100;  // the desktop syncs every frame; the class/server crossfade needs a steady tick

// Character class names come from session.ts classDisplayName() (shared with stage, crywolf, and events).

// The desktop's texts (Localization/Game.en.resx), by their accessor names.
const T = {
  STR: 'STR', AGI: 'AGI', STA: 'STA', ENG: 'ENG', Command: 'Command',
  LevelUResetsU: 'Level: %d | Resets: %d', EXPI64dI64d: 'EXP: %d / %d', PointD: 'Point: %d', FruitChance: 'Fruit chance: +%d%% | -%d%%',
  StatPointsDDDD: 'Added %d/%d | Removed %d/%d',
  DmgRateDDD: 'Dmg (rate): %d~%d (%d)', DmgDD: 'Dmg: %d~%d', AttackRateDD: 'Attack rate: %d (+%d)', AttackRateD: 'Attack rate: %d',
  DefenseRateDDD: 'Defense (rate): %d (%d +%d)', DefenseRateDD: 'Defense (rate): %d (%d)', DefenseDD: 'Defense: %d (+%d)',
  DefenseD: 'Defense: %d', AttackSpeedD: 'Attack speed: %d', DefenseRateDD2110: 'Defense rate: %d (+%d)',
  DefenseRateD: 'Defense rate: %d', HPDD: 'HP: %d / %d', MeleeDamageD: 'Melee Damage: %d%%', ManaDD: 'Mana: %d / %d',
  WizardryDmgDDD: 'Wizardry Dmg: %d~%d (+%d)', WizardryDmgDD216: 'Wizardry Dmg: %d~%d',
  CurseSpellDDD: ' Curse Spell: %d ~ %d(+%d)', CurseSpellDD1694: ' Curse Spell: %d ~ %d', SkillDamageD: 'Skill Damage: %d%%',
  DivineDamageRoarSlasherD: 'Divine Damage (Roar, Slasher): %d%%', AOEDamageDarkSideD: 'AOE Damage (Dark Side): %d%%',
  CriticalDamageRateD: 'Critical damage rate: %d%%', CriticalDamageRate: 'Critical damage rate', LuckDD: 'Luck (×%d): %d%%',
  TotalD: 'Total: %d%%', Damage: 'Damage', NormalHitDD: 'Normal hit: %d~%d', CriticalHitD: 'Critical hit: %d',
  ExcellentHitD: 'Excellent hit: %d', BeforeTheTargetSDefense: "before the target's defense", CriticalDamage: 'Critical damage',
  CriticalDamageFromHarmonyOptionsD: 'Critical damage from harmony options: +%d', CriticalDamageTotalD: 'Critical damage total: +%d',
  CloseS: 'Close (%s)', Quest: 'Quest', Pet: 'Pet', MasterSkillTreeA: 'Master skill tree (A)',
};

function formatNumber(n: number): string {
  if (!Number.isFinite(n)) return '0';
  return Math.abs(n) >= 1000 ? Math.trunc(n).toLocaleString('en-US') : String(Math.trunc(n));
}

function format(text: string, ...values: number[]): string {
  let index = 0;
  return text.replace(/%%|%d/g, (token) => (token === '%%' ? '%' : formatNumber(values[index++] ?? 0)));
}

// The hint a line shows while the pointer is over it (LineHint).
const NO_HINT = -1, DAMAGE_HINT = 0, CRITICAL_DAMAGE_RATE_HINT = 1;

interface StatLine { text: string; label: string; value: string; source: LineSource; hint: number }
// RmlUi's arrays have a size; the RML reads vit_lines.size.
type StatLines = StatLine[] & { size: number };
const lines = (list: StatLine[]): StatLines => Object.assign(list, { size: list.length });
const statLine = (text: string, source: LineSource = 'base', hint = NO_HINT): StatLine => {
  const [label, value] = labelAndValue(text);
  return { text, label, value, source, hint };
};

/** "Level: 400" as its label and its value (SplitLabelAndValue, GameLogic/SeasonNine/S9FrameLayout.cpp). */
function labelAndValue(text: string): [string, string] {
  const colon = text.indexOf(':');
  return colon < 0 ? [text.trim(), ''] : [text.slice(0, colon).trim(), text.slice(colon + 1).trim()];
}

/** character_info.rml's data model (CharacterInfoRmlModel). */
export interface CharacterInfoModel extends RmlModel {
  text_px: number;
  can_level_up: boolean;
  show_charisma: boolean;
  name_text: string;
  pk_level: number;
  classname_text: string;
  servername_text: string;
  classname_opacity: number;
  servername_opacity: number;
  level_text: string;
  levelup_point_text: string;
  // The same in parts, for the Season 9 frame's fields.
  level_label: string; level_value: string; resets_text: string;
  levelup_point_label: string; levelup_point_value: string;
  exp_text: string;
  point_probability_text: string;
  point_text: string;
  show_kills: boolean;
  kills_text: string;
  language: string;
  str_label: string; agi_label: string; vit_label: string; ene_label: string; cmd_label: string;
  str_value_text: string; str_value_source: string;
  agi_value_text: string; agi_value_source: string;
  vit_value_text: string; vit_value_source: string;
  ene_value_text: string; ene_value_source: string;
  cmd_value_text: string; cmd_value_source: string;
  str_lines: StatLines; agi_lines: StatLines; vit_lines: StatLines; ene_lines: StatLines;
  critical_damage_rate_line: StatLine;
  master_level_enabled: boolean;
  exit_tooltip: string; quest_tooltip: string; pet_tooltip: string; masterlevel_tooltip: string;
  chainfo_increase_stat: (stat: number) => void;
  window_close: () => void;
  chainfo_click_quest: () => void;
  chainfo_click_pet: () => void;
  chainfo_click_masterlevel: () => void;
  chainfo_line_hover: (hint: number) => void;
  chainfo_line_leave: () => void;
}

// The fruit points' chance texts (BuildTableTexts): 100% up to 10 points, then less the more were used.
export function fruitChance(used: number, maximum: number): number {
  if (used <= 10) return 100;
  const beyond = used - 10;
  return beyond < maximum * 0.1 ? 90 : beyond < maximum * 0.3 ? 80 : beyond < maximum * 0.5 ? 70 : beyond < maximum * 0.8 ? 60 : 50;
}

export interface CharacterWindowOptions {
  connection: Connection;
  stats: CharacterStats;
  inventory: Inventory;
  /** 0 Dark Wizard … 6 Rage Fighter. */
  classIndex: number;
  name: string;
  parent?: HTMLElement;
  /** Raw server class byte (e.g. 10 = Muse Elf); takes precedence over classLevel when provided. */
  classNumber?: number;
  /** The class step, 1 to 3 (the second and third class); 1 when left out. */
  classLevel?: number;
  /** The server's name, which crossfades with the class name; none: the class name stays. */
  serverName?: string;
  /** The hero's outlaw level (CHARACTER::PK, the character information's HeroState); 3 (neutral) when left out. */
  pkLevel?: () => number;
  /** The skill number of the current skill (CharacterAttribute->Skill[Hero->CurrentSkill]), for the wizardry line. */
  currentSkill?: () => number;
  /** Reference px between the screen's right edge and the window (0: docked at the right edge). */
  dockRight?: () => number;
  /** Combined reference width of the whole right-docked row, so narrow viewports share one scale cleanly. */
  dockTotalWidth?: () => number;
  /** Total docked row width and height when adjacent item windows share the right edge. */
  dockMetrics?: () => { totalWidth: number; height: number } | null;
  /** Called before opening the window (closes conflicting Group A panels). */
  onOpen?: () => void;
  /** The Quest, Pet and Master Skill Tree buttons (the desktop opens those windows). */
  onQuest?: () => void;
  onPet?: () => void;
  onMasterLevel?: () => void;
  /** Called after the window opened or closed, so other docked windows can make room. */
  onToggle?: (open: boolean) => void;
  /** Called after the window lays out or repositions itself. */
  onPlaced?: () => void;
}

export class CharacterWindow {
  private readonly options: CharacterWindowOptions;
  private readonly parent: HTMLElement;
  private readonly tooltip: ItemTooltipView;
  private readonly model: CharacterInfoModel;
  private doc: RmlDocument | null = null;
  private panel: HTMLElement | null = null;
  private opening: Promise<void> | null = null;
  private openEpoch = 0;
  private wanted = false;
  private reportedOpen = false;
  private timer: number | null = null;
  private stops: (() => unknown)[] = [];
  private sheet: CharacterSheet | null = null;
  /** What the server fights with; null as long as it sent nothing since the window opened. */
  private serverValues: ServerCharacterValues | null = null;
  private hovered = NO_HINT;
  private hoverTarget: Element | null = null;
  private masterLevelEnabled: () => boolean = () => false;
  /** The master level of the own character, 0 without one. */
  masterLevel: () => number = () => 0;

  constructor(options: CharacterWindowOptions) {
    this.options = options;
    this.parent = options.parent ?? document.body;
    this.tooltip = new ItemTooltipView(this.parent, () => null);
    const empty = lines([]);
    this.model = {
      text_px: 12, can_level_up: false, show_charisma: options.classIndex === BaseClass.DARK_LORD,
      name_text: options.name, pk_level: PVP_NEUTRAL, classname_text: '', servername_text: options.serverName ?? '',
      classname_opacity: 1, servername_opacity: 0,
      level_text: '', level_label: '', level_value: '', resets_text: '', levelup_point_label: '', levelup_point_value: '', levelup_point_text: '', exp_text: '', point_probability_text: '', point_text: '',
      show_kills: false, kills_text: '',
      language: currentLanguage(),
      str_label: '', agi_label: '', vit_label: '', ene_label: '', cmd_label: '',
      str_value_text: '', str_value_source: 'base', agi_value_text: '', agi_value_source: 'base',
      vit_value_text: '', vit_value_source: 'base', ene_value_text: '', ene_value_source: 'base',
      cmd_value_text: '', cmd_value_source: 'base',
      str_lines: empty, agi_lines: lines([]), vit_lines: lines([]), ene_lines: lines([]),
      critical_damage_rate_line: statLine('', 'base', CRITICAL_DAMAGE_RATE_HINT),
      master_level_enabled: false,
      exit_tooltip: '', quest_tooltip: '', pet_tooltip: '',
      masterlevel_tooltip: '',
      chainfo_increase_stat: (stat) => this.increaseStat(stat),
      window_close: () => this.close(),
      chainfo_click_quest: () => this.options.onQuest?.(),
      chainfo_click_pet: () => this.options.onPet?.(),
      chainfo_click_masterlevel: () => { if (this.model.master_level_enabled) this.options.onMasterLevel?.(); },
      chainfo_line_hover: (hint) => { this.hovered = hint; this.showHint(); },
      chainfo_line_leave: () => { this.hovered = NO_HINT; this.tooltip.hide(); },
    };
    this.syncLabels();
    // Get the document and data ready in the background, so it opens at once.
    (options.connection as { onPacket?: (cb: (bytes: Uint8Array) => void) => void } | undefined)?.onPacket?.((bytes) => this.receiveValues(bytes));
    prepareDocument('character_info').catch((error: unknown) => console.warn('Interface', error));
    window.addEventListener('keydown', (event) => {
      if (event.key === 'Escape' && this.isOpen) this.close();
    });
    window.addEventListener('resize', () => this.place());
  }

  /** The Master Skill Tree button: lit for a master class (IsMasterLevel), opens the tree (RmlClickMasterLevel). */
  /** Updates the hero's class byte and evolution step after an in-play class change quest (LegacyQuestReward 201/203). */
  setClass(classNumber: number, classLevel: number): void {
    this.options.classNumber = classNumber;
    this.options.classLevel = classLevel;
    if (this.doc) this.refresh(false);
  }

  setMasterLevel(enabled: () => boolean, open: () => void, level: () => number = () => 0): void {
    this.masterLevelEnabled = enabled;
    this.masterLevel = level;
    this.options.onMasterLevel = open;
    if (this.doc) this.refresh();
  }

  get isOpen(): boolean {
    return this.doc !== null;
  }

  async toggle(): Promise<void> {
    if (this.isOpen) this.close();
    else await this.open();
  }

  async open(): Promise<void> {
    this.wanted = true;
    if (this.doc) return;
    let run: Promise<void>;
    run = this.opening ??= this.openDocument(++this.openEpoch).finally(() => {
      if (this.opening === run) this.opening = null;
    });
    await run;
  }

  private syncLabels(): void {
    const model = this.model;
    model.language = currentLanguage();
    model.str_label = localText(T.STR);
    model.agi_label = localText(T.AGI);
    model.vit_label = localText(T.STA);
    model.ene_label = localText(T.ENG);
    model.cmd_label = localText(T.Command);
    model.exit_tooltip = localText(format(T.CloseS).replace('%s', 'C'));
    model.quest_tooltip = `${localText(T.Quest)}(T)`;
    model.pet_tooltip = localText(T.Pet);
    model.masterlevel_tooltip = localText(T.MasterSkillTreeA);
    const quest = this.doc?.seasonNine && this.doc.$('#btn_quest');
    if (quest) quest.textContent = localText(T.Quest);
  }

  private async openDocument(epoch: number): Promise<void> {
    this.options.onOpen?.();
    await Promise.all([prepareDocument('character_info'), loadTooltipData(), loadSkillData()]);
    if (!this.wanted || epoch !== this.openEpoch || this.doc) return;
    const scale = uiScale();
    this.syncLabels();
    this.refresh(false);
    const doc = await openDocument('character_info', this.model, { parent: this.parent, scale });
    if (!this.wanted || epoch !== this.openEpoch || this.doc) {
      doc.close();
      return;
    }
    applyApprovedWindowLook(doc, 'character', currentSeason());
    this.doc = doc;
    if (!doc.seasonNine) addWebStyle(doc, WEB_CSS);
    else addWebStyle(doc, '#panel.s9-frame .chainfo-btn-masterlevel { left: 204px !important; max-width: 96px !important; padding: 0 3px !important; overflow: hidden !important; text-overflow: ellipsis !important; }');
    doc.host.style.zIndex = '28';
    const panel = doc.$('#panel');
    this.panel = panel;
    const quest = doc.seasonNine && doc.$('#btn_quest');
    if (quest) quest.classList.add('s9-like-btn_pet');
    this.syncLabels();
    if (panel) {
      // The theme leaves pointer events to the game (the desktop does its hit tests in C++).
      panel.style.pointerEvents = 'auto';
      panel.addEventListener('pointerdown', (event) => event.stopPropagation());
      panel.addEventListener('mouseover', (event) => { this.hoverTarget = event.target instanceof Element ? event.target : null; }, true);
      panel.addEventListener('mouseover', (event) => this.showButtonHint(event));
      panel.addEventListener('mouseout', (event) => {
        if (event.target instanceof Element && event.target.closest('[data-hint]')) this.tooltip.hide();
      });
      const ptsEl = doc.$('.levelup-point-text');
      ptsEl?.addEventListener('click', () => {
        if (this.options.stats.levelUpPoints > 0) window.dispatchEvent(new CustomEvent('hnmo-add-stats-open'));
      });
    }
    const { stats, inventory } = this.options;
    this.stops = [
      stats.onChange(() => this.refresh()),
      inventory.onChange(() => this.refresh()),
      onRealmFeaturesChange(() => this.refresh()),
      onLanguageChange(() => {
        this.syncLabels();
        this.refresh();
      }),
    ];
    if (!refusedInArena(true)) {
      this.requestValues();
      const valuesTimer = window.setInterval(() => this.requestValues(), VALUES_REQUEST_MS);
      this.stops.push(() => window.clearInterval(valuesTimer));
    }
    this.syncRealmFeatures();
    this.timer = window.setInterval(() => this.refresh(), REFRESH_MS);
    this.place();
    this.reportedOpen = true;
    this.options.onToggle?.(true);
  }

  close(): void {
    this.wanted = false;
    this.openEpoch++;
    this.opening = null;
    const wasReported = this.reportedOpen;
    this.reportedOpen = false;
    if (!this.doc) {
      if (wasReported) this.options.onToggle?.(false);
      return;
    }
    this.tooltip.hide();
    if (this.timer !== null) window.clearInterval(this.timer);
    this.timer = null;
    for (const stop of this.stops) stop();
    this.stops = [];
    this.serverValues = null;
    this.doc.close();
    this.doc = null;
    this.panel = null;
    this.hovered = NO_HINT;
    if (wasReported) this.options.onToggle?.(false);
  }

  /** How wide the window is at the screen's right edge, in reference px: a Season 9 frame is wider than the page's own panel. */
  get dockedWidth(): number {
    return dockedPanelWidth(this.doc, PANEL_WIDTH);
  }

  /** How tall the window is at the screen's right edge, in reference px. */
  get dockedHeight(): number {
    const frame = this.doc?.seasonNine;
    if (!frame) return PANEL_HEIGHT;
    return frame.height * (frame.canvasDp ? 1 : SEASON_NINE_UNIT);
  }

  /** Docks the window at the right edge (the workspace's dock-right column, where it is the first window). */
  place(): void {
    if (!this.doc || !this.panel) return;
    const right = this.options.dockRight?.() ?? 0;
    const frame = this.doc.seasonNine;
    const unit = frame ? (frame.canvasDp ? 1 : SEASON_NINE_UNIT) : 1;
    const width = this.dockedWidth, height = this.dockedHeight;
    const shared = this.options.dockMetrics?.();
    const totalWidth = Math.max(right + width, this.options.dockTotalWidth?.() ?? 0, shared?.totalWidth ?? 0);
    const s9Effective = placeSeasonNineDocked(this.doc, this.panel, right, totalWidth, false);
    const scale = s9Effective !== null
      ? s9Effective / unit
      : dockedRowScale(totalWidth, Math.max(height, shared?.height ?? 0));
    if (s9Effective === null) {
      Object.assign(this.panel.style, {
        left: `${window.innerWidth - (right + width) * scale}px`,
        top: `${fittedDockTop(height, scale)}px`,
        transform: `scale(${scale * unit})`, transformOrigin: 'left top',
      });
      this.doc.setScale(scale * unit);
    }
    this.model.text_px = panelTextPx(scale, this.doc.root);
    this.doc.update();
    this.fitTexts();
    this.options.onPlaced?.();
  }

  /**
   * Every text stays inside the frame, in each language and at each size of the window: one that would run onto the
   * frame, or a stat's name onto its value, is drawn smaller. The modern theme and the Season 9 frame size their own texts.
   */
  private fitS9ExpText(panel: HTMLElement): void {
    const expLabel = panel.querySelector<HTMLElement>('.exp-label');
    const expText = panel.querySelector<HTMLElement>('.exp-text');
    if (!expLabel || !expText || expText.getClientRects().length === 0) return;
    expText.style.removeProperty('font-size');
    const expRect = expText.getBoundingClientRect();
    const labRect = expLabel.getBoundingClientRect();
    const avail = expRect.right - (labRect.right + 4);
    const range = document.createRange();
    range.selectNodeContents(expText);
    const drawnW = range.getBoundingClientRect().width;
    if (avail > 0 && drawnW > avail) {
      const basePx = Number.parseFloat(getComputedStyle(expText).fontSize) || 12;
      const fitted = Math.max(7, basePx * (avail / drawnW) * 0.94);
      expText.style.setProperty('font-size', `${fitted.toFixed(2)}px`, 'important');
    }
  }

  private fitTexts(): void {
    const panel = this.panel;
    if (!panel) return;
    if (this.doc?.seasonNine) {
      this.fitS9ExpText(panel);
      return;
    }
    const frame = panel.getBoundingClientRect();
    const scale = frame.width / PANEL_WIDTH;
    if (scale <= 0) return;
    const fit = (selector: string, room: (element: HTMLElement) => number, minPx = scale < 1.2 ? 8 : 7): void => {
      for (const element of panel.querySelectorAll<HTMLElement>(selector)) {
        const text = element.textContent ?? '';
        if (!text || element.getClientRects().length === 0) continue;
        element.style.removeProperty('font-size');
        const target = element.querySelector<HTMLElement>('.text-fit') ?? element;
        target.style.removeProperty('transform');
        const computed = getComputedStyle(element);
        const basePx = Number.parseFloat(computed.fontSize) || this.model.text_px;
        const avail = room(element);
        const counterScaled = element.classList.contains('counter-scaled');
        const range = document.createRange();
        range.selectNodeContents(element);
        const drawnW = range.getBoundingClientRect().width;
        const rectW = Math.max(drawnW, counterScaled ? element.scrollWidth : element.scrollWidth * scale);
        if (avail > 0 && rectW > avail) {
          const fitted = Math.max(minPx, (basePx / (counterScaled ? scale : 1)) * (avail / rectW) * 0.94);
          element.style.setProperty(
            'font-size',
            counterScaled ? `calc(${fitted.toFixed(2)}px * var(--root-scale))` : `${fitted.toFixed(2)}px`,
            'important',
          );
        }
      }
    };
    const toRight = (margin: number) => (element: HTMLElement): number => {
      if (element.classList.contains('exp-text')) {
        const expLabel = panel.querySelector<HTMLElement>('.exp-label');
        const minLeft = expLabel ? expLabel.getBoundingClientRect().right + 4 * scale : element.getBoundingClientRect().left;
        return frame.right - margin * scale - Math.max(element.getBoundingClientRect().left, minLeft);
      }
      return frame.right - margin * scale - element.getBoundingClientRect().left;
    };
    fit('.exp-label', () => 58 * scale, 5);
    fit('.exp-text', toRight(SUMMARY_MARGIN), 4);
    fit('.point-probability-text, .point-text, .kills-text', toRight(SUMMARY_MARGIN));
    fit('.attr-label', () => 62 * scale);
    fit('#name', () => 128 * scale, 7.2);
    for (const row of panel.querySelectorAll<HTMLElement>('.attr-lines .attr-row')) {
      const lab = row.querySelector<HTMLElement>('.attr-row-lab');
      const val = row.querySelector<HTMLElement>('.attr-row-val');
      if (!lab || !val || row.getClientRects().length === 0) continue;
      row.style.removeProperty('font-size');
      const rowW = row.getBoundingClientRect().width;
      const range = document.createRange();
      range.selectNodeContents(lab);
      const labW = range.getBoundingClientRect().width;
      range.selectNodeContents(val);
      const valW = range.getBoundingClientRect().width;
      const needed = labW + valW + 4 * scale;
      if (rowW > 0 && needed > rowW) {
        const computed = getComputedStyle(row);
        const basePx = Number.parseFloat(computed.fontSize) || this.model.text_px;
        const minPx = 5.5;
        const fitted = Math.max(minPx, (basePx / scale) * (rowW / needed) * 0.94);
        row.style.setProperty('font-size', `calc(${fitted.toFixed(2)}px * var(--root-scale))`, 'important');
      }
    }
  }

  /** Split "Label: value" stat lines into left/right columns and "Level | Resets" into left/right on non-S9 web windows. */
  private formatApprovedLines(hasLevelUpPoints: boolean, hasFruitActivity: boolean): void {
    const panel = this.doc?.$('#panel');
    if (!panel || this.doc?.seasonNine) return;
    panel.classList.toggle('has-levelup-points', hasLevelUpPoints);
    panel.classList.toggle('has-fruit-points', hasFruitActivity);

    const setPair = (parent: HTMLElement, raw: string, sep: string, kClass: string, vClass: string): void => {
      const idx = raw.indexOf(sep);
      if (idx <= 0) return;
      let left = raw.slice(0, idx).trim();
      if (currentLanguage() === 'vi' && left === 'Sát thương (tỉ lệ)') left = 'Sát thương';
      const right = raw.slice(idx + 1).trim();
      let k = parent.querySelector<HTMLElement>(`:scope > .${kClass}`);
      let v = parent.querySelector<HTMLElement>(`:scope > .${vClass}`);
      if (!k || !v) {
        parent.textContent = '';
        k = document.createElement('span');
        k.className = kClass;
        v = document.createElement('span');
        v.className = vClass;
        parent.append(k, v);
      }
      if (k.textContent !== left) k.textContent = left;
      if (v.textContent !== right) v.textContent = right;
    };

    const levelEl = panel.querySelector<HTMLElement>('.level-text');
    if (levelEl) {
      setPair(levelEl, this.model.level_text || (levelEl.textContent ?? ''), '|', 'level-k', 'level-v');
    }

    const lineGroups: [string, StatLine[]][] = [
      ['.attr-lines-str > span', this.model.str_lines],
      ['.attr-lines-agi > span', this.model.agi_lines],
      ['.attr-lines-vit > span', this.model.vit_lines],
      ['.attr-lines-ene > span', this.model.ene_lines],
      ['.attr-lines-cmd > span', (this.model.cmd_lines as StatLine[] | undefined) ?? []],
    ];
    for (const [selector, lines] of lineGroups) {
      const spans = panel.querySelectorAll<HTMLElement>(selector);
      spans.forEach((span, index) => {
        const raw = lines[index]?.text ?? span.textContent ?? '';
        setPair(span, raw, ':', 'line-k', 'line-v');
      });
    }
  }

  // RmlClickIncreaseStat: one point to a stat (the Dark Lord's command too), while there are points to spend.
  private increaseStat(stat: number): void {
    if (this.options.stats.levelUpPoints <= 0) return;
    const count = this.options.classIndex === BaseClass.DARK_LORD ? 5 : 4;
    if (!Number.isInteger(stat) || stat < 0 || stat >= count) return;
    this.options.connection.send('ClientToServer', 'IncreaseCharacterStatPoint', { StatType: stat });
  }

  private hero(): HeroStats {
    const { stats, classIndex } = this.options;
    return {
      classIndex, classLevel: this.options.classLevel ?? 1, level: stats.level, masterLevel: this.masterLevel(), isClassic: currentSeason() === 'classic', strength: stats.strength,
      agility: stats.agility, vitality: stats.vitality, energy: stats.energy, leadership: stats.leadership,
    };
  }

  private requestValues(): void {
    if (refusedInArena(true)) return;
    this.options.connection.send('ClientToServer', 'HnmoCharacterValuesRequest', {});
  }

  /** HnmoCharacterValues (F5 79), the answer to requestValues. */
  private receiveValues(bytes: Uint8Array): void {
    if (!this.doc || bytes.length < 5 || bytes[0] !== 0xc1 || bytes[2] !== 0xf5 || bytes[3] !== 0x79) return;
    const packet: PacketValues = read('ServerToClient', 'HnmoCharacterValues', bytes);
    const value = (name: string) => Number(packet[name] ?? 0);
    const monsterKills = bytes.length >= 56
      ? Number(new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength).getBigInt64(48, true))
      : -1;
    this.serverValues = {
      minimumPhysicalDamage: value('MinimumPhysicalDamage'), maximumPhysicalDamage: value('MaximumPhysicalDamage'),
      minimumWizardryDamage: value('MinimumWizardryDamage'), maximumWizardryDamage: value('MaximumWizardryDamage'),
      minimumCurseDamage: value('MinimumCurseDamage'), maximumCurseDamage: value('MaximumCurseDamage'),
      attackRate: value('AttackRate'), attackRatePvp: value('AttackRatePvp'),
      defense: value('Defense'), defenseRate: value('DefenseRate'), defenseRatePvp: value('DefenseRatePvp'),
      monsterKills,
    };
    this.refresh();
  }

  private equipment(level: number): (WornItem | null)[] {
    const worn: (WornItem | null)[] = [];
    for (let slot = 0; slot < EQUIPMENT_SLOTS; slot++) {
      const item = this.options.inventory.items.get(slot);
      worn.push(item ? {
        level: item.level, durability: item.durability, excellent: item.excellent, ancient: item.ancientSet,
        values: itemCombatValues(item, level),
      } : null);
    }
    return worn;
  }

  private syncRealmFeatures(): void {
    const btn = this.doc?.$('#btn_masterlevel');
    if (btn) btn.style.display = realmFeatures().masterLevel ? '' : 'none';
  }

  // SyncRmlModel: the texts and lines from the stats and the worn items.
  private refresh(update = true): void {
    const { stats, classIndex } = this.options;
    const model = this.model;
    const hero = this.hero();
    const skillNumber = this.options.currentSkill?.() ?? 0;
    const skill = skillNumber > 0 ? { number: skillNumber, damage: skillInfo(skillNumber)?.damage ?? 0 } : null;
    const equipment = this.equipment(hero.level);
    const own = characterSheet(hero, equipment, skill);
    const sheet = this.serverValues ? withServerValues(own, this.serverValues, equipment, skill) : own;
    this.sheet = sheet;

    model.can_level_up = stats.levelUpPoints > 0;
    model.master_level_enabled = realmFeatures().masterLevel && this.masterLevelEnabled();
    this.syncRealmFeatures();
    model.pk_level = this.options.pkLevel?.() ?? PVP_NEUTRAL;
    const rawClass = typeof this.options.classNumber === 'number'
      ? this.options.classNumber
      : (classIndex << 2) | (this.options.classLevel === 3 ? 1 : this.options.classLevel === 2 ? 2 : 0);
    model.classname_text = `(${classDisplayName(rawClass, classIndex)})`;
    if (this.options.serverName) {
      model.servername_text = this.options.serverName;
      const wave = Math.sin(performance.now() * 0.001);
      model.classname_opacity = wave < 0 ? 1 : 0;
      model.servername_opacity = wave < 0 ? 0 : 1;
    } else {
      model.servername_text = '';
      model.classname_opacity = 1;
      model.servername_opacity = 0;
    }

    // BuildTableTexts.
    model.level_text = localText(format(T.LevelUResetsU, stats.level, stats.resets));
    const s9PointText = stats.levelUpPoints > 0 ? localText(format(T.PointD, stats.levelUpPoints)) : '';
    // The Season 9 frame has a field for each part; a part alone has no translation, so the whole line is translated first.
    const [levelPart = '', resets = ''] = model.level_text.split('|');
    const groupInt = (n: number) => Math.trunc(Number.isFinite(n) ? n : 0).toString().replace(/\B(?=(\d{3})+(?!\d))/g, ',');
    [model.level_label, model.level_value] = labelAndValue(levelPart);
    model.resets_text = resets.trim();
    [model.resets_label, model.resets_value] = labelAndValue(model.resets_text);
    [model.levelup_point_label, model.levelup_point_value] = labelAndValue(s9PointText);
    model.levelup_point_grouped = stats.levelUpPoints > 0 ? groupInt(stats.levelUpPoints) : '0';
    model.levelup_point_text = stats.levelUpPoints > 0
      ? (this.doc?.seasonNine
        ? s9PointText
        : `${localText('+ Add Stats')} (${formatNumber(stats.levelUpPoints)})`)
      : '';
    model.exp_text = localText(format(T.EXPI64dI64d, stats.experience, stats.nextExperience));
    model.exp_label = 'EXP';
    model.exp_value_text = `${groupInt(stats.experience)} / ${groupInt(stats.nextExperience)}`;
    model.exp_percent = stats.nextExperience > 0 ? Math.min(100, Math.max(0, (stats.experience / stats.nextExperience) * 100)) : 0;
    const hasFruitActivity = stats.usedFruitPoints > 0 || stats.usedNegativeFruitPoints > 0;
    if (hasFruitActivity) {
      const addPct = fruitChance(stats.usedFruitPoints, stats.maxFruitPoints);
      const remPct = fruitChance(stats.usedNegativeFruitPoints, stats.maxNegativeFruitPoints);
      model.point_probability_text = localText(format(T.FruitChance, addPct, remPct));
      const fruits = stats.level > 9
        ? [stats.usedFruitPoints, stats.maxFruitPoints, stats.usedNegativeFruitPoints, stats.maxNegativeFruitPoints]
        : [0, 0, 0, 0];
      model.point_text = localText(format(T.StatPointsDDDD, ...fruits));
      if (this.doc && !this.doc.seasonNine && this.panel) {
        const sc = this.panel.getBoundingClientRect().width / PANEL_WIDTH;
        if (sc > 0 && sc < 1.2) model.point_text = `+${fruits[0]}/${fruits[1]} | -${fruits[2]}/${fruits[3]}`;
      }
    } else {
      model.point_probability_text = '';
      model.point_text = '';
    }

    const kills = this.serverValues?.monsterKills ?? -1;
    model.show_kills = kills >= 0;
    model.kills_text = kills >= 0
      ? `${currentLanguage() === 'vi' ? 'Đã diệt' : 'Kills'}: ${formatNumber(kills)}`
      : '';

    // BuildAttributeLines.
    model.str_value_text = formatNumber(stats.strength);
    model.agi_value_text = formatNumber(stats.agility);
    model.vit_value_text = formatNumber(stats.vitality);
    model.ene_value_text = formatNumber(stats.energy);
    model.cmd_value_text = formatNumber(sheet.charisma);
    model.str_value_grouped = groupInt(stats.strength);
    model.agi_value_grouped = groupInt(stats.agility);
    model.vit_value_grouped = groupInt(stats.vitality);
    model.ene_value_grouped = groupInt(stats.energy);
    model.cmd_value_grouped = groupInt(sheet.charisma);
    model.str_value_source = 'base';
    model.agi_value_source = 'base';
    model.vit_value_source = 'base';
    model.ene_value_source = 'base';
    model.cmd_value_source = sheet.addCharisma !== 0 ? 'boosted' : 'base';

    const localLine = (text: string, source: LineSource = 'base', hint = NO_HINT): StatLine =>
      statLine(localText(text), source, hint);
    const { damage } = sheet;
    const dmgText = damage.rating > 0
      ? localText(format(T.DmgRateDDD, damage.min, damage.max, damage.rating))
        .replace(/^Sát thương \(tỉ lệ\):/, 'Sát thương:')
        .replace(/^Dmg \(rate\):/, 'Dmg:')
      : localText(format(T.DmgDD, damage.min, damage.max));
    const strLines = [statLine(dmgText, damage.source, DAMAGE_HINT)];
    if (sheet.attackRatingPK > 0) {
      strLines.push(localLine(sheet.attackRatingPKBonus !== 0 ? format(T.AttackRateDD, sheet.attackRatingPK, sheet.attackRatingPKBonus)
        : format(T.AttackRateD, sheet.attackRatingPK), damage.source));
    }
    model.str_lines = lines(strLines);

    const { defense } = sheet;
    let defenseText: string;
    if (defense.fullSet) {
      defenseText = defense.rate > 0
        ? localText(format(T.DefenseRateDDD, defense.value, defense.rate, defense.fullSetRate))
        : localText(format(T.DefenseDD, defense.value, defense.fullSetBase));
    } else {
      defenseText = defense.rate > 0
        ? localText(format(T.DefenseRateDD, defense.value, defense.rate))
        : localText(format(T.DefenseD, defense.value));
    }
    const wizardSpeed = classIndex === BaseClass.WIZARD || classIndex === BaseClass.SUMMONER;
    model.agi_lines = lines([
      localLine(defenseText),
      localLine(format(T.AttackSpeedD, wizardSpeed ? stats.magicSpeed : stats.attackSpeed), sheet.attackSpeedSource),
      localLine(sheet.defenseRatePKBonus !== 0 ? format(T.DefenseRateDD2110, sheet.defenseRatePK, sheet.defenseRatePKBonus)
        : format(T.DefenseRateD, sheet.defenseRatePK)),
    ]);

    const vitLines = [localLine(format(T.HPDD, stats.life, stats.maxLife), sheet.lifeSource)];
    if (sheet.meleeDamage !== null) vitLines.push(localLine(format(T.MeleeDamageD, sheet.meleeDamage)));
    model.vit_lines = lines(vitLines);

    const eneLines = [localLine(format(T.ManaDD, stats.mana, stats.maxMana))];
    if (sheet.magic) {
      const { min, max, staffBonus } = sheet.magic;
      eneLines.push(localLine(staffBonus !== null ? format(T.WizardryDmgDDD, min, max, staffBonus) : format(T.WizardryDmgDD216, min, max)));
    }
    if (sheet.curse) {
      const { min, max, bookBonus } = sheet.curse;
      eneLines.push(localLine(bookBonus !== null ? format(T.CurseSpellDDD, min, max, bookBonus) : format(T.CurseSpellDD1694, min, max)));
    }
    if (sheet.skillDamage !== null) eneLines.push(localLine(format(T.SkillDamageD, sheet.skillDamage)));
    if (sheet.divineDamage !== null) eneLines.push(localLine(format(T.DivineDamageRoarSlasherD, sheet.divineDamage)));
    if (sheet.areaDamage !== null) eneLines.push(localLine(format(T.AOEDamageDarkSideD, sheet.areaDamage)));
    model.ene_lines = lines(eneLines);

    // BuildCriticalHits: the critical damage rate line under the strength's lines.
    const rate = sheet.criticalRate.luck;
    model.critical_damage_rate_line = localLine(format(T.CriticalDamageRateD, rate), rate > 0 ? 'boosted' : 'base',
      CRITICAL_DAMAGE_RATE_HINT);

    if (update && this.doc) {
      this.doc.update();
      this.formatApprovedLines(stats.levelUpPoints > 0, hasFruitActivity);
      this.fitTexts();
      if (this.hovered !== NO_HINT) this.showHint();
    }
  }

  // The hint of the line under the pointer (BuildDamageHint, BuildCriticalDamageRateHint).
  private showHint(): void {
    const sheet = this.sheet;
    const target = this.hoverTarget;
    if (!sheet || !target || this.hovered === NO_HINT) return;
    const row = (text: string, color = 'white', bold = false): TooltipLine => ({ text: localText(text), color, bold, background: null, spacer: false });
    const hint: TooltipLine[] = [];
    if (this.hovered === DAMAGE_HINT) {
      const { minimum, maximum } = sheet.damageRange;
      hint.push(row(T.Damage, 'yellow', true), row(format(T.NormalHitDD, minimum, maximum)),
        row(format(T.CriticalHitD, sheet.criticalHit)), row(format(T.ExcellentHitD, sheet.excellentHit)),
        row(T.BeforeTheTargetSDefense, 'gray'));
      if (sheet.criticalDamage.harmony > 0) {
        hint.push({ text: '', color: 'white', bold: false, background: null, spacer: true }, row(T.CriticalDamage, 'yellow', true),
          row(format(T.CriticalDamageFromHarmonyOptionsD, sheet.criticalDamage.harmony)),
          row(format(T.CriticalDamageTotalD, sheet.criticalDamage.harmony), 'white', true));
      }
    } else {
      const { luck, luckItems } = sheet.criticalRate;
      hint.push(row(T.CriticalDamageRate, 'yellow', true));
      if (luck > 0) hint.push(row(format(T.LuckDD, luckItems, luck)));
      hint.push(row(format(T.TotalD, luck), 'white', true));
    }
    const box = target.getBoundingClientRect();
    void this.tooltip.showLines(hint, { left: box.left, top: box.top, width: box.width, height: box.height }, this.model);
  }

  // The buttons' hints (data-hint: close, quest, pet, master skill tree).
  private showButtonHint(event: MouseEvent): void {
    const target = event.target instanceof Element ? event.target.closest('[data-hint]') : null;
    const text = target?.getAttribute('data-hint');
    if (!target || !text) return;
    const box = target.getBoundingClientRect();
    void this.tooltip.showLines([{ text, color: 'white', bold: false, background: null, spacer: false }],
      { left: box.left, top: box.top, width: box.width, height: box.height }, target);
  }
}
