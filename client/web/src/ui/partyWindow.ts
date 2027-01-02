// The party window (CPartyInfoWindow, party_info.rml), docked at the right edge: P or the HUD's party
// button. Asks the server for the list when it opens (PartyListRequest); each member's group box with
// the leader's flag, the map, the position, the life bar and "life / max"; the X for the leader (on
// everyone) or the hero (on itself) leaves or removes. Without a party, how to make one.

import { addWebStyle, isTouchViewport, openDocument, prepareDocument, type RmlDocument, type RmlModel } from './rml.js';
import { currentSeason } from '../dataRoot.js';
import { applyApprovedWindowLook } from './windowLook.js';
import type { Party } from '../game/party.js';
import type { Connection } from '../net/connection.js';
import { panelTextPx, dockedRowScale, fittedDockTop } from './nativeText.js';
import { dockedPanelWidth, placeSeasonNineDocked, SEASON_NINE_UNIT } from './seasonNineLayout.js';
import type { PartyVoiceManager } from '../game/partyVoice.js';
import { PartyVoicePanel } from './partyVoicePanel.js';

interface MemberRow {
  index: number; name: string; map_text: string; coord_text: string; hp_text: string; hp_percent: number;
  is_leader: boolean; show_kick: boolean;
}

interface PartyInfoModel extends RmlModel {
  text_px: number;
  window_title: string;
  exit_tooltip: string;
  has_party: boolean;
  empty_state_lines: { text: string }[];
  members: MemberRow[];
  party_kick_member: (index: number) => void;
  window_close: () => void;
}

/** One line each, made smaller when it is too long (fitOverflowingLines), instead of a second line on the text below. */
const WEB_CSS = '.party-name, .party-map, .party-coord, .party-hp-text { white-space: nowrap; } .party-list { bottom: 24px; overflow-y: auto; overflow-x: hidden; }';

const PANEL_WIDTH = 190; // the docked windows' width (PARTY_INFO_WINDOW_WIDTH)

// Whole-sentence lines so EN and VI wrap naturally without blank gaps or orphan words.
const EMPTY_LINES = [
  'Type /party with the mouse cursor on the player you would like to invite.',
  'You can share more Exp with your party members based on level.',
];

const TOUCH_EMPTY_LINES = [
  'Tap a nearby player to target them, or type /party <player name> in chat.',
  'You can share more Exp with your party members based on level.',
];

export class PartyWindow {
  private doc: RmlDocument | null = null;
  private opening: Promise<void> | null = null;
  private openEpoch = 0;
  private wanted = false;
  private reportedOpen = false;
  private stop: (() => void) | null = null;
  private voicePanel: PartyVoicePanel | null = null;
  private readonly model: PartyInfoModel;

  constructor(private readonly options: {
    connection: Connection;
    party: Party;
    heroName: string;
    mapName: (map: number) => string;
    /** Optional opt-in P2P party voice manager (item 35). */
    voice?: PartyVoiceManager;
    /** Opening it closes the inventory, the character window and the NPC windows (HideAllGroupA). */
    onOpen?: () => void;
    onToggle?: (open: boolean) => void;
    click?: () => void;
    parent?: HTMLElement;
  }) {
    this.model = {
      text_px: 12, window_title: 'Party', exit_tooltip: 'Close Party Window (P)', has_party: false,
      empty_state_lines: EMPTY_LINES.map((text) => ({ text })), members: [],
      party_kick_member: (index) => this.kick(index),
      window_close: () => this.close(),
    };
    prepareDocument('party_info').catch((error: unknown) => console.warn('Interface', error));
    window.addEventListener('keydown', (event) => {
      if (event.key === 'Escape' && this.isOpen) { this.close(); this.options.click?.(); }
    });
    window.addEventListener('resize', () => this.place());
  }

  get isOpen(): boolean { return this.doc !== null; }
  get dockedWidth(): number { return dockedPanelWidth(this.doc, PANEL_WIDTH); }

  async toggle(): Promise<void> {
    this.options.click?.();
    if (this.isOpen) this.close(); else await this.open();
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

  private async load(epoch: number): Promise<void> {
    this.options.onOpen?.();
    // OpenningProcess(): the newest list from the server.
    this.options.connection.send('ClientToServer', 'PartyListRequest', {});
    this.refresh();
    const doc = await openDocument('party_info', this.model, { parent: this.options.parent ?? document.body, scale: dockedRowScale(PANEL_WIDTH, 429) });
    if (!this.wanted || epoch !== this.openEpoch || this.doc) { doc.close(); return; }
    applyApprovedWindowLook(doc, 'party', currentSeason());
    this.doc = doc;
    doc.host.style.zIndex = '28';
    addWebStyle(doc, WEB_CSS);
    const panel = doc.$('#panel');
    if (panel) {
      panel.style.pointerEvents = 'auto';
      panel.addEventListener('pointerdown', (event) => event.stopPropagation());
      if (this.options.voice) {
        this.voicePanel = new PartyVoicePanel(this.options.voice);
        this.voicePanel.mount(panel, doc.$('.party-list') ?? undefined);
      }
    }
    this.stop = this.options.party.onChange(() => this.refresh());
    this.place();
    this.refresh();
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
    this.stop?.();
    this.stop = null;
    this.voicePanel?.unmount();
    this.voicePanel = null;
    this.doc.close();
    this.doc = null;
    if (wasReported) this.options.onToggle?.(false);
  }

  /** LeaveParty(): the member's number goes to the server (PartyPlayerKickRequest). */
  private kick(index: number): void {
    const { party, heroName } = this.options;
    if (!party.canLeave(index, heroName)) return;
    this.options.click?.();
    party.leave(index);
  }

  /** SyncRmlModel(): one row per member. */
  private refresh(): void {
    const { party, heroName, mapName } = this.options;
    const leaderIsHero = party.members[0]?.name === heroName;
    this.model.has_party = party.count > 0;
    this.model.empty_state_lines = (isTouchViewport() ? TOUCH_EMPTY_LINES : EMPTY_LINES).map((text) => ({ text }));
    this.model.members = party.members.map((member, index) => ({
      index, name: member.name, map_text: mapName(member.map), coord_text: `(${member.x},${member.y})`,
      hp_percent: member.maxLife > 0 ? (member.life * 100) / member.maxLife : 0,
      hp_text: `${member.life} / ${member.maxLife}`,
      is_leader: index === 0, show_kick: leaderIsHero || member.name === heroName,
    }));
    this.options.voice?.setPartyMembers(party.members.map((m) => m.name));
    this.voicePanel?.render();
    this.doc?.update();
  }

  /** Docks it at the right edge (the dock-right column, where the character window would be). */
  place(): void {
    if (!this.doc) return;
    const panel = this.doc.$('#panel');
    if (!panel) return;
    const effective = placeSeasonNineDocked(this.doc, panel, 0, this.dockedWidth);
    if (effective !== null) {
      const unit = this.doc.seasonNine?.canvasDp ? 1 : SEASON_NINE_UNIT;
      this.model.text_px = panelTextPx(effective / unit, this.doc.root);
      this.doc.update();
      return;
    }
    const scale = dockedRowScale(PANEL_WIDTH, 429);
    this.doc.setScale(scale);
    Object.assign(panel.style, {
      left: `${window.innerWidth - PANEL_WIDTH * scale}px`,
      top: `${fittedDockTop(429, scale)}px`,
      maxHeight: '',
      overflowY: '',
      overflowX: '',
      transform: `scale(${scale})`,
      transformOrigin: 'left top',
    });
    this.model.text_px = panelTextPx(scale, this.doc.root);
    this.doc.update();
  }
}
