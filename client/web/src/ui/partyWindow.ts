// The party window (CPartyInfoWindow, party_info.rml), docked at the right edge: P or the HUD's party
// button. Asks the server for the list when it opens (PartyListRequest); each member's group box with
// the leader's flag, the map, the position, the life bar and "life / max"; the X for the leader (on
// everyone) or the hero (on itself) leaves or removes. Without a party, how to make one.

import { isTouchViewport, openDocument, prepareDocument, type RmlDocument, type RmlModel } from './rml.js';
import type { Party } from '../game/party.js';
import type { Connection } from '../net/connection.js';
import { nativeTextPx, fittedPanelScale, fittedDockTop, framedTop } from './nativeText.js';
import { SEASON_NINE_UNIT } from './seasonNineLayout.js';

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

const PANEL_WIDTH = 190; // the docked windows' width (PARTY_INFO_WINDOW_WIDTH)

// Game.en.resx: the lines shown without a party.
const EMPTY_LINES = [
  'Type /party with the mouse cursor on', 'the player you would like', 'to create a party with', 'and you can create',
  'a party with them.', 'You can share more Exp with', 'your party members based on level.',
];

const TOUCH_EMPTY_LINES = [
  'Tap a nearby player to target them,', 'or type /party <player name> in chat', 'to invite them into your party.',
  'You can share more Exp with', 'your party members based on level.',
];

export class PartyWindow {
  private doc: RmlDocument | null = null;
  private opening: Promise<void> | null = null;
  private stop: (() => void) | null = null;
  private readonly model: PartyInfoModel;

  constructor(private readonly options: {
    connection: Connection;
    party: Party;
    heroName: string;
    mapName: (map: number) => string;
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

  async toggle(): Promise<void> {
    this.options.click?.();
    if (this.isOpen) this.close(); else await this.open();
  }

  async open(): Promise<void> {
    if (this.doc) return;
    this.opening ??= this.load().finally(() => { this.opening = null; });
    await this.opening;
  }

  private async load(): Promise<void> {
    this.options.onOpen?.();
    // OpenningProcess(): the newest list from the server.
    this.options.connection.send('ClientToServer', 'PartyListRequest', {});
    this.refresh();
    const doc = await openDocument('party_info', this.model, { parent: this.options.parent ?? document.body, scale: fittedPanelScale(PANEL_WIDTH, 429) });
    if (this.doc) { doc.close(); return; }
    this.doc = doc;
    const panel = doc.$('#panel');
    if (panel) {
      panel.style.pointerEvents = 'auto';
      panel.addEventListener('pointerdown', (event) => event.stopPropagation());
    }
    this.stop = this.options.party.onChange(() => this.refresh());
    this.place();
    this.refresh();
    this.options.onToggle?.(true);
  }

  close(): void {
    if (!this.doc) return;
    this.stop?.();
    this.stop = null;
    this.doc.close();
    this.doc = null;
    this.options.onToggle?.(false);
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
    this.doc?.update();
  }

  /** Docks it at the right edge (the dock-right column, where the character window would be). */
  place(): void {
    if (!this.doc) return;
    const panel = this.doc.$('#panel');
    if (!panel) return;
    const frame = this.doc.seasonNine;
    const unit = frame ? SEASON_NINE_UNIT : 1;
    const width = (frame ? frame.width : PANEL_WIDTH) * unit;
    const height = (frame ? frame.height : 429) * unit;
    const scale = fittedPanelScale(width, height);
    const scaleY = scale * unit;
    const shortReadable = Boolean(frame && scaleY < 0.85 && window.innerWidth > window.innerHeight * 1.3);
    const canvasW = shortReadable ? 280 : (frame ? frame.width : width);
    const scaleX = shortReadable ? Math.max(scaleY, Math.min(0.95, (window.innerWidth - 20) / canvasW)) : scaleY;
    this.doc.setScale(scaleY);
    panel.classList.toggle('s9-short-readable', shortReadable);
    if (shortReadable) {
      panel.style.setProperty('--s9-min-font', `${Math.ceil(11 / scaleY)}px`);
      panel.style.setProperty('--s9-text-scale-x', (scaleY / scaleX).toFixed(4));
    } else {
      panel.style.removeProperty('--s9-min-font');
      panel.style.removeProperty('--s9-text-scale-x');
    }
    Object.assign(panel.style, {
      left: `${window.innerWidth - (frame ? canvasW * scaleX : width * scale)}px`,
      top: `${frame ? framedTop(frame.top * unit, height, scale) : fittedDockTop(429, scale)}px`,
      transform: scaleX > scaleY ? `scale(${scaleX}, ${scaleY})` : `scale(${scaleY})`,
      transformOrigin: 'left top',
    });
    this.model.text_px = nativeTextPx();
    this.doc.update();
  }
}
