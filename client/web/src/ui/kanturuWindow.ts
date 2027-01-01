// The Kanturu gateway machine's dialog (CKanturu2ndEnterNpc), the desktop's own kanturu_enter RML document, centred 20
// units down the 640x480 stage. Talking to the machine opens it with the server's D1 00 answer; Refresh asks again
// (D1 00 request, its button locks for a second), Enter checks the equipment (ValidateEquipmentForEntry) and, after
// the machine's animation, sends the entry (D1 01) which the server answers by warping the player to the event map or
// with a refusal (D1 01 result); Close and Escape release the server's dialog (CloseNpcRequest).

import { openDocument, prepareDocument, type RmlDocument, type RmlModel } from './rml.js';
import { currentSeason } from '../dataRoot.js';
import { applyApprovedWindowLook } from './windowLook.js';
import { fitPx } from './guildWindows.js';
import { placeCentred, stopPointer } from './instanceEventWindows.js';
import { nativeLineHeightPx, nativeTextPx, uiScale } from './nativeText.js';
import type { Connection } from '../net/connection.js';
import type { Character } from '../game/characters.js';
import type { Item } from '../game/inventory.js';
import {
  entryResultText, kanturuDialog, kanturuEquipmentRefusal, K, parseKanturuEntryResult, parseKanturuInfo, Stage,
  type KanturuDialog,
} from '../game/kanturuGateway.js';
import { gatewayInRange, KANTURU_GATEWAY_NPC } from '../game/talkReach.js';

/** KANTURU2ND_REFRESH_GAPTIME, KANTURU2ND_REFRESHBUTTON_GAPTIME (ms). */
const REFRESH_GAP = 2000;
const REFRESH_BUTTON_GAP = 1000;
/** The machine's rotation animation: the entry goes out at its frame 42 (25 frames a second). */
const ENTER_DELAY = (42 / 25) * 1000;
const WINDOW_WIDTH = 230;

interface KanturuLineModel { text: string; group_start: boolean; text_px: number; kind: string }
interface KanturuEnterModel extends RmlModel {
  text_px: number; lines: KanturuLineModel[]; refresh_text: string; enter_text: string; close_text: string;
  refresh_locked: boolean; enter_locked: boolean; label_line_px: number;
  kanturu_refresh: () => void; kanturu_enter: () => void; kanturu_close: () => void;
}

export interface KanturuGatewayOptions {
  connection: Connection;
  /** The OK box (the desktop's CreateOkMessageBox) and whether one is open. */
  ok: (text: string) => void;
  messageBoxOpen: () => boolean;
  equipment: () => ReadonlyMap<number, Item>;
  tagsOf: (item: Item) => readonly string[];
  hero: () => Character | null;
  heroAlive: () => boolean;
  click: () => void;
  closeOthers: () => void;
}

export class KanturuGateway {
  private doc: RmlDocument | null = null;
  private opening = false;
  private readonly model: KanturuEnterModel;
  private content: KanturuDialog | null = null;
  private npc: Character | null = null;
  private refreshLocked = false;
  private lastRefresh = 0;
  /** The machine's animation runs (IsNpcAnimation): the entry goes out when it ends, no state answer is shown. */
  private entering: ReturnType<typeof setTimeout> | null = null;
  private enterRequested = false;
  private readonly timer: ReturnType<typeof setInterval>;

  constructor(private readonly options: KanturuGatewayOptions) {
    this.model = {
      text_px: nativeTextPx(), lines: [], refresh_text: K.Refresh, enter_text: K.Enter, close_text: K.Close,
      refresh_locked: false, enter_locked: false, label_line_px: nativeLineHeightPx(),
      kanturu_refresh: () => this.refresh(), kanturu_enter: () => this.enter(), kanturu_close: () => { options.click(); this.close(); },
    };
    prepareDocument('kanturu_enter').catch((error: unknown) => console.warn('Interface', error));
    window.addEventListener('resize', () => this.place());
    window.addEventListener('keydown', (event) => { if (event.key === 'Escape' && this.doc) this.close(); });
    options.connection.onPacket((bytes) => this.handle(bytes));
    this.timer = setInterval(() => this.tick(), 250);
  }

  get isOpen(): boolean { return this.doc !== null || this.opening; }

  /** The hero talked to the gateway machine: its dialog opens with the server's answer (the dialog stays this NPC's). */
  talkedTo(npc: Character): void {
    if (npc.monsterNumber === KANTURU_GATEWAY_NPC) this.npc = npc;
  }

  /** The state answer (ReceiveKanturu3rdInfo), and the entry answer (ReceiveKanturu3rdEnter). */
  private handle(bytes: Uint8Array): void {
    const info = parseKanturuInfo(bytes);
    if (info) {
      // The desktop ignores the answer while the machine's animation runs or a message box is open.
      if (this.entering !== null || this.options.messageBoxOpen() || !this.npc) return;
      this.enterRequested = false;
      this.content = kanturuDialog(info);
      this.lastRefresh = performance.now();
      this.options.closeOthers();
      void this.open();
      return;
    }
    const result = parseKanturuEntryResult(bytes);
    if (result === null) return;
    this.enterRequested = false;
    this.stopEntering();
    this.options.ok(entryResultText(result));
    this.close();
  }

  async open(): Promise<void> {
    if (this.doc) { this.sync(); return; }
    if (this.opening) return;
    this.opening = true;
    const doc = await openDocument('kanturu_enter', this.model, { parent: document.body, scale: uiScale() }).finally(() => { this.opening = false; });
    this.doc = doc;
    if (currentSeason() === 'classic') applyApprovedWindowLook(doc, 'menu', 'classic');
    doc.host.style.zIndex = '28';
    stopPointer(doc.$('#panel'));
    this.place();
  }

  /** SyncContent: the lines, shrunk to the window's width, and the button locks. */
  sync(): void {
    if (!this.doc || !this.content) return;
    const scale = uiScale();
    const px = nativeTextPx();
    Object.assign(this.model, {
      text_px: px, label_line_px: nativeLineHeightPx(), refresh_locked: this.refreshLocked, enter_locked: this.content.enterLocked,
      lines: this.content.lines.map((line) => ({ text: line.text, group_start: line.groupStart, kind: line.kind, text_px: fitPx(line.text, px, WINDOW_WIDTH, scale) })),
    });
    this.doc.update();
  }

  private place(): void {
    if (!this.doc) return;
    placeCentred(this.doc, WINDOW_WIDTH, 20);
    this.sync();
  }

  private requestInfo(): void {
    this.options.connection.send('ClientToServer', 'KanturuInfoRequest', {});
    this.lastRefresh = performance.now();
  }

  /** ProcessRefresh: asks again; the button unlocks a second later. */
  private refresh(): void {
    if (this.refreshLocked) return;
    this.options.click();
    this.requestInfo();
    this.refreshLocked = true;
    setTimeout(() => { this.refreshLocked = false; this.sync(); }, REFRESH_BUTTON_GAP);
    this.sync();
  }

  /** ProcessEnter: the window closes; in the tower the machine plays its animation, otherwise the equipment is checked first. */
  private enter(): void {
    if (!this.content || this.content.enterLocked || this.entering !== null) return;
    this.options.click();
    const state = this.content.state;
    this.doc?.close();
    this.doc = null;
    if (state !== Stage.Tower) {
      const refusal = kanturuEquipmentRefusal(this.options.equipment(), this.options.tagsOf);
      if (refusal !== null) {
        // RejectEnterRequest: the box, then the server's dialog is released.
        this.options.ok(entryResultText(refusal));
        this.release();
        return;
      }
    }
    // The entry goes out at the animation's frame 42 unless the hero died meanwhile (then the dialog is released at its end).
    this.entering = setTimeout(() => {
      this.entering = null;
      if (this.options.heroAlive()) { this.enterRequested = true; this.options.connection.send('ClientToServer', 'KanturuEnterRequest', {}); }
      else this.release();
    }, ENTER_DELAY);
  }

  private stopEntering(): void {
    if (this.entering !== null) { clearTimeout(this.entering); this.entering = null; }
  }

  /** ClosingProcess: the server's dialog is released. Never on the entry path (the server drops an entry after that). */
  private release(): void {
    this.options.connection.send('ClientToServer', 'CloseNpcRequest', {});
    this.npc = null;
  }

  close(notify = true): void {
    const hadUi = this.doc !== null || this.entering !== null;
    this.doc?.close();
    this.doc = null;
    this.stopEntering();
    if (notify && hadUi && !this.enterRequested) this.release();
  }

  /** Each quarter second: the periodic refresh while open, and leaving the machine's range closes the dialog. */
  private tick(): void {
    if (!this.doc) return;
    const hero = this.options.hero();
    if (this.npc && hero && !gatewayInRange(this.npc.cell.x - hero.cell.x, this.npc.cell.y - hero.cell.y)) { this.close(); return; }
    if (performance.now() - this.lastRefresh > REFRESH_GAP) this.requestInfo();
  }

  dispose(): void {
    clearInterval(this.timer);
    this.stopEntering();
    this.doc?.close();
    this.doc = null;
  }
}
