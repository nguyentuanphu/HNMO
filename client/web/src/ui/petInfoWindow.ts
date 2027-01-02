// The pet info window (CPetInfoWindow, pet_info.rml): opened from CharacterWindow's Pet button.
// Displays Dark Horse (slot 8, group 13 number 4) and Dark Raven / Dark Spirit (slot 1, group 13
// number 5) level, life, EXP, calculated damage/speed, charisma requirement, and Dark Raven commands.
import { openDocument, prepareDocument, type RmlDocument, type RmlModel } from './rml.js';
import { currentSeason } from '../dataRoot.js';
import { applyApprovedWindowLook } from './windowLook.js';
import { localText, onLanguageChange } from '../i18n.js';
import { fittedDockTop, dockedRowScale, nativeTextPx, panelTextPx } from './nativeText.js';
import { dockedPanelWidth, placeSeasonNineDocked, SEASON_NINE_UNIT } from './seasonNineLayout.js';
import { Equipment, type Inventory, type Item } from '../game/inventory.js';
import type { CharacterStats } from '../game/stats.js';
import type { Connection } from '../net/connection.js';

const PANEL_WIDTH = 190, PANEL_HEIGHT = 429;
const PET_TYPE_DARK_RAVEN = 0;
const PET_TYPE_DARK_HORSE = 1;
const STORAGE_INVENTORY = 0;
const ITEM_GROUP_HELPER = 13;
const ITEM_DARK_HORSE = 4;
const ITEM_DARK_RAVEN = 5;

interface PetState {
  level: number;
  experience: number;
  health: number;
}

interface PetInfoModel extends RmlModel {
  text_px: number;
  active_tab: number;
  window_title: string;
  tab_darkhorse_label: string;
  tab_darkspirit_label: string;
  exit_tooltip: string;
  dh_has_pet: boolean;
  dh_no_pet_text: string;
  dh_level_text: string;
  dh_level_label: string;
  dh_level_value: string;
  dh_life_text: string;
  dh_life_label: string;
  dh_life_value: string;
  dh_hp_percent: number;
  dh_exp_text: string;
  dh_exp_label: string;
  dh_exp_value: string;
  dh_dmg_text: string;
  dh_dmg_label: string;
  dh_dmg_value: string;
  dh_atkspeed_text: string;
  dh_atkspeed_label: string;
  dh_atkspeed_value: string;
  ds_has_pet: boolean;
  ds_no_pet_text: string;
  ds_level_text: string;
  ds_level_label: string;
  ds_level_value: string;
  ds_life_text: string;
  ds_life_label: string;
  ds_life_value: string;
  ds_hp_percent: number;
  ds_exp_text: string;
  ds_exp_label: string;
  ds_exp_value: string;
  ds_dmg_text: string;
  ds_dmg_label: string;
  ds_dmg_value: string;
  ds_atkspeed_text: string;
  ds_atkspeed_label: string;
  ds_atkspeed_value: string;
  ds_charisma_text: string;
  ds_charisma_label: string;
  ds_charisma_value: string;
  commands_label: string;
  skill_basicaction_label: string;
  skill_randomattack_label: string;
  skill_attackwithowner_label: string;
  skill_attacktarget_label: string;
  petinfo_select_tab: (tab: number) => void;
  window_close: () => void;
}

export interface PetInfoWindowOptions {
  connection: Connection;
  earlyPackets: readonly Uint8Array[];
  inventory: Inventory;
  stats: CharacterStats;
  click?: () => void;
  dockRight?: () => number;
  dockTotalWidth?: () => number;
  onOpen?: () => void;
  onToggle?: (open: boolean) => void;
}

function isPetItem(item: Item | undefined, number: number): boolean {
  return Boolean(item && item.group === ITEM_GROUP_HELPER && item.number === number);
}

function expForNextLevel(level: number): number {
  const next = level + 1;
  return (10 + next) * next * next * next * 100;
}

/** The attack rate of the Dark Raven, as the server counts it: 1000 and 16/15 for each level. */
export const ravenAttackRate = (level: number): number => 1000 + Math.floor((level * 16) / 15);

function splitLabelValue(text: string): [string, string] {
  const colon = text.indexOf(':');
  return colon < 0 ? [text.trim(), ''] : [text.slice(0, colon).trim(), text.slice(colon + 1).trim()];
}

/** CPetInfoWindow (`pet_info.rml`), docked left of CharacterWindow when CharacterWindow's Pet button is clicked. */
export class PetInfoWindow {
  private doc: RmlDocument | null = null;
  private opening: Promise<void> | null = null;
  private openEpoch = 0;
  private wanted = false;
  private reportedOpen = false;
  private activeTab = 0;
  private stopLang: (() => void) | null = null;
  private readonly states: Record<number, PetState> = {
    [PET_TYPE_DARK_HORSE]: { level: 1, experience: 0, health: 255 },
    [PET_TYPE_DARK_RAVEN]: { level: 1, experience: 0, health: 255 },
  };
  private readonly model: PetInfoModel;
  private scale = 1;
  private readonly onResize = () => this.place();
  private readonly onKeyDown = (event: KeyboardEvent) => {
    if (event.key === 'Escape' && this.isOpen) {
      this.close();
      this.options.click?.();
    }
  };

  constructor(private readonly options: PetInfoWindowOptions) {
    this.model = {
      text_px: nativeTextPx(),
      active_tab: 0,
      window_title: 'Pet',
      tab_darkhorse_label: 'Dark Horse',
      tab_darkspirit_label: 'Dark Spirit',
      exit_tooltip: 'Close',
      dh_has_pet: false,
      dh_no_pet_text: 'No Dark Horse.',
      dh_level_text: '', dh_level_label: '', dh_level_value: '',
      dh_life_text: '', dh_life_label: '', dh_life_value: '',
      dh_hp_percent: 0,
      dh_exp_text: '', dh_exp_label: '', dh_exp_value: '',
      dh_dmg_text: '', dh_dmg_label: '', dh_dmg_value: '',
      dh_atkspeed_text: '', dh_atkspeed_label: '', dh_atkspeed_value: '',
      ds_has_pet: false,
      ds_no_pet_text: 'No Pet',
      ds_level_text: '', ds_level_label: '', ds_level_value: '',
      ds_life_text: '', ds_life_label: '', ds_life_value: '',
      ds_hp_percent: 0,
      ds_exp_text: '', ds_exp_label: '', ds_exp_value: '',
      ds_dmg_text: '', ds_dmg_label: '', ds_dmg_value: '',
      ds_atkspeed_text: '', ds_atkspeed_label: '', ds_atkspeed_value: '',
      ds_charisma_text: '', ds_charisma_label: '', ds_charisma_value: '',
      commands_label: 'Commands',
      skill_basicaction_label: 'Basic Action',
      skill_randomattack_label: 'Random Automatic Attack',
      skill_attackwithowner_label: 'Attack with Owner',
      skill_attacktarget_label: 'Attack Target',
      petinfo_select_tab: (tab: number) => this.selectTab(tab),
      window_close: () => { this.options.click?.(); this.close(); },
    };
    this.syncLabels();
    prepareDocument('pet_info').catch((error: unknown) => console.warn('Interface', error));
    for (const pkt of options.earlyPackets) this.handlePacket(pkt);
    options.connection.onPacket((pkt) => this.handlePacket(pkt));
    options.inventory.onChange(() => {
      if (this.isOpen) {
        this.requestPetInfo();
        this.refresh();
      }
    });
    window.addEventListener('resize', this.onResize);
    window.addEventListener('keydown', this.onKeyDown);
  }

  get isOpen(): boolean { return this.doc !== null; }
  get dockedWidth(): number { return dockedPanelWidth(this.doc, PANEL_WIDTH); }
  get dockedHeight(): number {
    const frame = this.doc?.seasonNine;
    if (!frame) return PANEL_HEIGHT;
    return frame.height * (frame.canvasDp ? 1 : SEASON_NINE_UNIT);
  }

  async toggle(): Promise<void> {
    this.options.click?.();
    if (this.isOpen) this.close();
    else await this.open();
  }

  async open(): Promise<void> {
    this.wanted = true;
    if (this.doc) return;
    let run: Promise<void>;
    run = this.opening ??= this.load(++this.openEpoch).finally(() => {
      if (this.opening === run) this.opening = null;
    });
    await run;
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
    this.stopLang?.();
    this.stopLang = null;
    this.doc.close();
    this.doc = null;
    if (wasReported) this.options.onToggle?.(false);
  }

  private syncLabels(): void {
    const m = this.model;
    m.window_title = localText('Pet');
    m.tab_darkhorse_label = localText('Dark Horse');
    m.tab_darkspirit_label = localText('Dark Spirit');
    m.exit_tooltip = localText('Close');
    m.dh_no_pet_text = localText('No Dark Horse.');
    m.ds_no_pet_text = localText('No Pet');
    m.commands_label = localText('Commands');
    m.skill_basicaction_label = localText('Basic Action');
    m.skill_randomattack_label = localText('Random Automatic Attack');
    m.skill_attackwithowner_label = localText('Attack with Owner');
    m.skill_attacktarget_label = localText('Attack Target');
  }

  private selectTab(tab: number): void {
    if (tab !== 0 && tab !== 1) return;
    this.options.click?.();
    this.activeTab = tab;
    this.model.active_tab = tab;
    this.doc?.update();
  }

  private handlePacket(bytes: Uint8Array): void {
    // PetInfoResponse: C1, opcode 0xA9 (169), length >= 13
    if (bytes[0] !== 0xc1 || bytes[2] !== 0xa9 || bytes.length < 13) return;
    const petType = bytes[3];
    const storage = bytes[4];
    if (storage !== STORAGE_INVENTORY) return;
    const level = Math.max(1, bytes[6]);
    const exp = new DataView(bytes.buffer, bytes.byteOffset + 8, 4).getUint32(0, true);
    const health = bytes[12];
    if (petType === PET_TYPE_DARK_HORSE || petType === PET_TYPE_DARK_RAVEN) {
      this.states[petType] = { level, experience: exp, health };
      if (this.isOpen) this.refresh();
    }
  }

  private requestPetInfo(): void {
    const items = this.options.inventory.items;
    if (isPetItem(items.get(Equipment.PET), ITEM_DARK_HORSE)) {
      this.options.connection.send('ClientToServer', 'PetInfoRequest', {
        Pet: PET_TYPE_DARK_HORSE, Storage: STORAGE_INVENTORY, ItemSlot: Equipment.PET,
      });
    }
    if (isPetItem(items.get(Equipment.LEFT_HAND), ITEM_DARK_RAVEN)) {
      this.options.connection.send('ClientToServer', 'PetInfoRequest', {
        Pet: PET_TYPE_DARK_RAVEN, Storage: STORAGE_INVENTORY, ItemSlot: Equipment.LEFT_HAND,
      });
    }
  }

  private async load(epoch: number): Promise<void> {
    this.options.onOpen?.();
    this.requestPetInfo();
    this.syncLabels();
    this.refresh();
    const right = this.options.dockRight?.() ?? PANEL_WIDTH;
    const fitW = Math.max(right + PANEL_WIDTH, this.options.dockTotalWidth?.() ?? 0);
    const doc = await openDocument('pet_info', this.model, { parent: document.body, scale: dockedRowScale(fitW, PANEL_HEIGHT) });
    if (!this.wanted || epoch !== this.openEpoch || this.doc) { doc.close(); return; }
    applyApprovedWindowLook(doc, 'docked-item', currentSeason());
    this.doc = doc;
    doc.host.style.zIndex = '28';
    this.stopLang = onLanguageChange(() => {
      this.syncLabels();
      this.refresh();
    });
    const panel = doc.$('#panel');
    if (panel) {
      panel.style.pointerEvents = 'auto';
      panel.addEventListener('pointerdown', (event) => event.stopPropagation());
      panel.addEventListener('contextmenu', (event) => event.preventDefault());
    }
    for (const tab of doc.root.querySelectorAll('.pet-tab')) {
      (tab as HTMLElement).style.pointerEvents = 'none';
    }
    const tabRow = doc.$('.tab-row');
    if (tabRow) tabRow.style.zIndex = '2';
    for (const id of ['#btn_exit', '#frame_corner_close']) {
      const btn = doc.$(id);
      if (btn) btn.style.pointerEvents = 'auto';
    }
    this.place();
    this.reportedOpen = true;
    this.options.onToggle?.(true);
  }

  private refresh(): void {
    const { inventory, stats } = this.options;
    const items = inventory.items;
    const m = this.model;
    m.text_px = panelTextPx(this.scale, this.doc?.root);
    m.active_tab = this.activeTab;

    const horseItem = items.get(Equipment.PET);
    m.dh_has_pet = isPetItem(horseItem, ITEM_DARK_HORSE);
    if (m.dh_has_pet) {
      const st = this.states[PET_TYPE_DARK_HORSE];
      const dmgMin = Math.floor(stats.strength / 10) + Math.floor(stats.leadership / 10) + st.level * 5;
      const dmgMax = dmgMin + Math.floor(dmgMin / 2);
      const speed = 20 + Math.floor((st.level * 4) / 5) + Math.floor(stats.leadership / 50);
      const rate = 1000 + st.level + st.level * 15;
      const life = horseItem?.durability ?? st.health;
      m.dh_level_text = localText(`Level: ${st.level}`);
      m.dh_life_text = localText(`Life: ${life}/255`);
      m.dh_hp_percent = (Math.min(life, 255) * 100) / 255;
      m.dh_exp_text = localText(`Exp: ${st.experience}/${expForNextLevel(st.level)}`);
      m.dh_dmg_text = localText(`Dmg(rate): ${dmgMin}~${dmgMax} (${rate})`);
      m.dh_atkspeed_text = localText(`Attack speed: ${speed}`);
      [m.dh_level_label, m.dh_level_value] = splitLabelValue(m.dh_level_text);
      [m.dh_life_label, m.dh_life_value] = splitLabelValue(m.dh_life_text);
      [m.dh_exp_label, m.dh_exp_value] = splitLabelValue(m.dh_exp_text);
      [m.dh_dmg_label, m.dh_dmg_value] = splitLabelValue(m.dh_dmg_text);
      [m.dh_atkspeed_label, m.dh_atkspeed_value] = splitLabelValue(m.dh_atkspeed_text);
    }

    const ravenItem = items.get(Equipment.LEFT_HAND);
    m.ds_has_pet = isPetItem(ravenItem, ITEM_DARK_RAVEN);
    if (m.ds_has_pet) {
      const st = this.states[PET_TYPE_DARK_RAVEN];
      const dmgMin = 180 + st.level * 15 + Math.floor(stats.leadership / 8);
      const dmgMax = 200 + st.level * 15 + Math.floor(stats.leadership / 4);
      const speed = 20 + Math.floor((st.level * 4) / 5) + Math.floor(stats.leadership / 50);
      const rate = ravenAttackRate(st.level);
      const life = ravenItem?.durability ?? st.health;
      m.ds_level_text = localText(`Level: ${st.level}`);
      m.ds_life_text = localText(`Life: ${life}/255`);
      m.ds_hp_percent = (Math.min(life, 255) * 100) / 255;
      m.ds_exp_text = localText(`Exp: ${st.experience}/${expForNextLevel(st.level)}`);
      m.ds_dmg_text = localText(`Dmg(rate): ${dmgMin}~${dmgMax} (${rate})`);
      m.ds_atkspeed_text = localText(`Attack speed: ${speed}`);
      m.ds_charisma_text = localText(`Charisma Requirement: ${185 + st.level * 15}`);
      [m.ds_level_label, m.ds_level_value] = splitLabelValue(m.ds_level_text);
      [m.ds_life_label, m.ds_life_value] = splitLabelValue(m.ds_life_text);
      [m.ds_exp_label, m.ds_exp_value] = splitLabelValue(m.ds_exp_text);
      [m.ds_dmg_label, m.ds_dmg_value] = splitLabelValue(m.ds_dmg_text);
      [m.ds_atkspeed_label, m.ds_atkspeed_value] = splitLabelValue(m.ds_atkspeed_text);
      [m.ds_charisma_label, m.ds_charisma_value] = splitLabelValue(m.ds_charisma_text);
    }
    this.doc?.update();
  }

  place(): void {
    if (!this.doc) return;
    const panel = this.doc.$('#panel');
    if (!panel) return;
    const width = this.dockedWidth;
    const right = this.options.dockRight?.() ?? width;
    const fitW = Math.max(right + width, this.options.dockTotalWidth?.() ?? 0);
    const effective = placeSeasonNineDocked(this.doc, panel, right, fitW, false);
    if (effective !== null) {
      const unit = this.doc.seasonNine!.canvasDp ? 1 : SEASON_NINE_UNIT;
      this.scale = effective / unit;
      this.refresh();
      return;
    }
    const scale = this.scale = dockedRowScale(fitW, PANEL_HEIGHT);
    this.doc.setScale(scale);
    // Docks in slot 2 immediately left of CharacterWindow (slot 1 at right edge).
    Object.assign(panel.style, {
      left: `${window.innerWidth - (right + width) * scale}px`,
      top: `${fittedDockTop(PANEL_HEIGHT, scale)}px`,
      transform: `scale(${scale})`,
      transformOrigin: 'left top',
    });
    this.refresh();
  }
}
