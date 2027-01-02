// The chat, as the desktop client draws and runs it:
//  - the chat log (CChatLogWindow, chat_log.rml): the said lines ("name : text"), each kind in its
//    colour, long lines broken in two, at most 200 lines kept; F2 shows only whispers; the frame (F5
//    or its button) adds the backdrop, the scroll bar and the resize handle, F4 / the size button
//    shows 3 more lines (3 to 15), the transparency button steps the backdrop, Page Up / Down
//    scroll; a right click on a line with a name puts the name in the whisper box;
//  - the system log (CSystemLogWindow, system_log.rml): the game's own messages at the top left,
//    the last 6;
//  - the input box (CChatInputBox, chat_input.rml): opened with Enter and closed after sending or
//    with Escape; the channel buttons (normal, party ~, guild @, Gens $), whisper block, system
//    messages on / off, chat log on / off, the frame; the whisper box (a name there whispers the
//    line; F3 turns it off), the line and whisper histories (Up / Down), one line a second.
// HNMO additions (game/chatExtras.ts): tabs over the log (All, Whisper, Party, Guild, System) with
// unread counts; the history of the character kept over a reload; a click on a name opens a menu
// (whisper, party, trade, add friend, block); blocked players, repeated lines merged ("x3"), the
// word filter; lines fade 10 seconds after they came while the chat is closed; a bigger input on
// touch screens.

import { openDocument, type RmlDocument, type RmlModel } from '../ui/rml.js';
import { hudScale, nativeTextPx } from '../ui/nativeText.js';
import { SEASON_NINE_CANVAS_HEIGHT, SEASON_NINE_UNIT } from '../ui/seasonNineLayout.js';
import { currentLanguage, localText, onLanguageChange } from '../i18n.js';
import { copyTextWithFallback } from '../clipboard.js';
import { isImeComposing } from './windowKeys.js';
import { blockedNames, CHAT_LINES_BOUNDS, CHAT_MAX, CHAT_WIDTH_BOUNDS, type ChatWindowSize, filterWords, type HistoryOwner, isBlocked, loadChatSize, loadHistory, saveChatSize, saveHistory, setBlocked } from './chatExtras.js';

/** How a message shows: said (in public, to the party, guild, alliance or Gens), whispered, from the game, or from a game master. */
export type ChatKind = 'chat' | 'whisper' | 'system' | 'error' | 'party' | 'guild' | 'union' | 'gens' | 'gm';

export type ChatSender = (text: string) => void;

interface Message { id: string; text: string; kind: ChatKind; time: number; count: number }

/** The tabs over the log (HNMO): which lines each shows. */
const TABS: { name: string; kinds: ChatKind[] | null }[] = [
  { name: 'All', kinds: null },
  { name: 'Whisper', kinds: ['whisper'] },
  { name: 'Party', kinds: ['party'] },
  { name: 'Guild', kinds: ['guild', 'union'] },
  { name: 'System', kinds: ['system', 'error', 'gm'] },
];
const FADE_MS = 10_000;
const REPEAT_MS = 30_000;
interface LineEntry { text: string; kind: string; has_id: boolean }

const MAX_LINES = 200; // MAX_NUMBER_OF_LINES
const SYSTEM_LINES = 6; // CSystemLogWindow's MAX_NUMBER_OF_LINES
const ROW = 15; // SCROLL_MIDDLE_PART_HEIGHT
const NAME_MAX = 10; // MAX_USERNAME_SIZE
const COOLDOWN_MS = 1000;
const CHANNEL_PREFIX = ['', '~', '@', '$'];
const HINTS = [
  'Regular chat', 'Party chat', 'Guild chat', 'Gens chat on/off', 'Whisper block on/off', 'System message pop-up',
  'Chat display on/off (F2)', 'Chat window background on/off (F5)', 'Size adjustment (F4)', 'Transparency adjustment',
];

/** The words on the Season 9 bar's first seven buttons (label_0 ...), as the desktop client's; its own short Vietnamese ones where the usual word is too long. */
const LABELS: [english: string, vietnamese?: string][] = [['Normal', 'Thường'], ['Party'], ['Guild'], ['Gens'], ['Whisper'], ['System'], ['Chat', 'Chat']];
const buttonLabel = ([english, vietnamese]: (typeof LABELS)[number]): string => (vietnamese && currentLanguage() === 'vi' ? vietnamese : localText(english));

const CONTROL_AND_BIDI_RE = /[\u0000-\u001F\u007F-\u009F\u202A-\u202E\u2066-\u2069]/g;

/** Strips ASCII C0/C1 control characters and Unicode bidi override/isolate marks, flattening newlines. */
export function sanitizeChatText(raw: string, maxChars?: number): string {
  const clean = raw.replace(/\r?\n/g, ' ').replace(CONTROL_AND_BIDI_RE, '');
  if (maxChars === undefined) return clean;
  const points = Array.from(clean);
  return points.length > maxChars ? points.slice(0, maxChars).join('') : clean;
}

interface InputModel extends RmlModel {
  chat_text: string; whisper_id: string; input_msg_type: number;
  block_whisper: boolean; show_system: boolean; show_chat_log: boolean; show_frame: boolean; whisper_send: boolean;
}
interface LogModel extends RmlModel {
  lines: LineEntry[]; panel_height: number; client_height: number; back_alpha: number; show_frame: boolean; pointed_index: number;
  /** The lines' text size in the document's pixels (the native text size over the window's scale). */
  text_px: number;
}
interface SystemModel extends RmlModel { lines: LineEntry[]; back_alpha: number; text_px: number }

export interface ChatOptions {
  /** Where the windows go. */
  parent?: HTMLElement;
  /** The click sound. */
  click?: () => void;
  /** Whether Enter may open the input box now (the desktop keeps it shut in Chaos Castle while its time window shows). */
  canOpen?: () => boolean;
  /** The hero's name: whose history is kept, and whose lines aren't filtered. */
  owner?: () => string;
  /** The character's season (the start screen's column) and account: the history is kept apart by them. */
  realm?: () => { season?: string; account?: string };
  /** What the name menu does with a player's name. */
  nameActions?: { party?: (name: string) => void; trade?: (name: string) => void; addFriend?: (name: string) => void };
  /** Optional custom title prefix inserted before the speaker name in the chat log. */
  titlePrefix?: (name: string) => string | null;
}

export class Chat {
  send: ChatSender | null = null;
  /** Whispers to this player are sent by the input box (the whisper box's name, when whispering is on). */
  whisper: ((name: string, text: string) => void) | null = null;

  private readonly options: ChatOptions;
  private all: Message[] = [];
  private whispers: Message[] = [];
  private system: Message[] = [];
  private tab = 0; // HNMO tabs; F2 flips between All and Whisper as the desktop's whisper-only view
  private readonly unread = TABS.map(() => 0);
  private systemHistory: Message[] = [];
  private tabBar: HTMLElement | null = null;
  private resizeCorner: HTMLElement | null = null;
  private menu: HTMLElement | null = null;
  private saveTimer = 0;
  private showingLines = loadChatSize().lines;
  private panelWidth = loadChatSize().width;
  private backAlpha = 0.6;
  private chatHistory: string[] = [];
  private whisperHistory: string[] = [];
  private chatHistoryAt = 0;
  private whisperHistoryAt = 0;
  private lastSent = Number.NEGATIVE_INFINITY; // no cooldown before the first line
  private input: RmlDocument | null = null;
  private log: RmlDocument | null = null;
  private systemLog: RmlDocument | null = null;
  private enabled = false;
  private building = false;
  private docsClosed = false;
  private buildPromise: Promise<void> | null = null;
  private open = false;
  private measure: HTMLElement | null = null;
  private readonly inputModel: InputModel;
  private readonly logModel: LogModel;
  private readonly systemModel: SystemModel;
  private readonly listeners = new Set<() => void>();

  constructor(options: ChatOptions = {}) {
    this.options = options;
    const click = () => this.options.click?.();
    this.inputModel = {
      chat_text: '', whisper_id: '', input_msg_type: 0,
      block_whisper: false, show_system: true, show_chat_log: true, show_frame: false, whisper_send: true,
      ...Object.fromEntries(HINTS.map((hint, index) => [`hint_${index}`, hint])),
      ...Object.fromEntries(LABELS.map((label, index) => [`label_${index}`, buttonLabel(label)])),
      chat_set_type: (type: number) => { this.inputModel.input_msg_type = type; click(); },
      chat_toggle_whisper_block: () => { this.inputModel.block_whisper = !this.inputModel.block_whisper; click(); },
      chat_toggle_system: () => { this.inputModel.show_system = !this.inputModel.show_system; this.sync(); click(); },
      chat_toggle_chatlog: () => { this.inputModel.show_chat_log = !this.inputModel.show_chat_log; this.sync(); click(); },
      chat_toggle_frame: () => { this.setFrame(!this.logModel.show_frame); click(); },
      chat_size_step: () => { this.sizeStep(); click(); },
      chat_alpha_step: () => { this.backAlpha += 0.2; if (this.backAlpha > 0.9) this.backAlpha = 0.2; this.sync(); click(); },
    };
    this.logModel = { lines: [], panel_height: 0, client_height: 0, back_alpha: this.backAlpha, show_frame: false, pointed_index: -1, text_px: 11 };
    this.systemModel = { lines: [], back_alpha: 0.6, text_px: 11 };
    window.addEventListener('keydown', (event) => this.onKey(event), true);
    window.addEventListener('resize', () => this.place());
    onLanguageChange(() => this.syncLabels());
    // The pointed line (only a line with a name) and a right click on it (UpdatePointedLine).
    window.addEventListener('pointermove', (event) => this.point(event.clientX, event.clientY), { passive: true });
    window.addEventListener('mousedown', (event) => {
      if (this.menu && !event.composedPath().includes(this.menu)) this.closeMenu();
      if (this.logModel.pointed_index < 0) return;
      const message = this.shown()[this.logModel.pointed_index];
      if (!message?.id) return;
      if (event.button === 2) this.setWhisperTarget(message.id);
      else if (event.button === 0) { event.preventDefault(); event.stopPropagation(); this.openMenu(message.id, event.clientX, event.clientY); }
    }, true);
    // Lines fade a while after they came (only while the chat is closed and unframed).
    const fadeTimer = setInterval(() => this.applyFade(), 1000) as unknown as { unref?: () => void };
    fadeTimer.unref?.();
  }

  /** Resolves once the chat RML documents (`system_log`, `chat_log`, `chat_input`) are mounted. */
  get ready(): Promise<void> {
    return this.buildPromise ?? Promise.resolve();
  }

  /** The windows show and the line is sent to `send` (CheckCommand and the public chat). */
  enable(send: ChatSender, buildDocs = true): void {
    this.send = send;
    this.enabled = true;
    // The character's lines from before (a reload, the last login), marked as old so they don't fade in.
    const history = loadHistory(this.historyOwner());
    const old = (line: { id: string; text: string; kind: string; count: number }): Message => ({ id: line.id, text: line.text, kind: line.kind as ChatKind, time: 0, count: line.count || 1 });
    this.all = [...history.chat.map(old), ...this.all];
    this.whispers = this.all.filter((m) => m.kind === 'whisper');
    this.systemHistory = [...history.system.map(old), ...this.systemHistory];
    if (buildDocs) {
      this.docsClosed = false;
      this.buildPromise ??= this.build();
    }
  }

  /** Closes the chat RML documents (e.g. when a startup attempt aborts or fails) and allows rebuilding. */
  closeDocs(): void {
    this.docsClosed = true;
    this.building = false;
    this.buildPromise = null;
    this.systemLog?.close();
    this.log?.close();
    this.input?.close();
    this.systemLog = null;
    this.log = null;
    this.input = null;
  }

  /** Adds a line: a said line has the speaker's name, the game's own messages go to the system log. */
  add(text: string, kind: ChatKind = 'chat', sender = ''): void {
    if (!text && !sender) return;
    const own = !!sender && sender === this.options.owner?.();
    if (sender && !own && isBlocked(sender)) return; // a blocked player's lines and whispers
    if (sender && !own) text = filterWords(text);
    const now = Date.now();
    if ((kind === 'system' || kind === 'error') && !sender) {
      text = localText(text);
      // CSystemLogWindow::AddText
      const line: Message = { id: '', text, kind, time: now, count: 1 };
      this.system.push(line);
      while (this.system.length > SYSTEM_LINES) this.system.shift();
      this.systemHistory.push(line);
      while (this.systemHistory.length > MAX_LINES) this.systemHistory.shift();
      this.countUnread(kind);
    } else if (this.repeats(sender, text, kind, now)) {
      // The same line from the same player again: "(x2)" on the last one instead of a new line.
    } else {
      // CChatLogWindow::AddText / ProcessAddText: a long line becomes two.
      // HNMO: a part still too long for the window is split again (the desktop's lines are never that long).
      const parts: Message[] = [];
      const [first, firstRest] = this.separate(sender, text);
      let rest = firstRest;
      if (first) parts.push({ id: sender, text: first, kind, time: now, count: 1 });
      while (rest && parts.length < 8) {
        const [line, more] = this.separate('', rest);
        if (!line) { parts.push({ id: '', text: rest, kind, time: now, count: 1 }); rest = ''; break; }
        parts.push({ id: '', text: line, kind, time: now, count: 1 });
        rest = more;
      }
      if (rest && parts.length >= 8) parts.push({ id: '', text: rest, kind, time: now, count: 1 });
      for (const part of parts) {
        this.all.push(part);
        if (kind === 'whisper') this.whispers.push(part);
      }
      while (this.all.length > MAX_LINES) this.all.shift();
      while (this.whispers.length > MAX_LINES) this.whispers.shift();
      this.countUnread(kind);
    }
    this.sync(true);
    this.scheduleSave();
    this.notify();
  }

  onChange(listener: () => void): () => void {
    this.listeners.add(listener);
    return () => { this.listeners.delete(listener); };
  }

  private notify(): void {
    for (const listener of this.listeners) listener();
  }

  /** Returns messages filtered for the specified chat tab (0 All, 1 Whisper, 2 Party, 3 Guild, 4 System). */
  getMessages(tabIndex = this.tab): { id: string; text: string; kind: ChatKind; count: number; time: number }[] {
    const safeTab = Math.max(0, Math.min(TABS.length - 1, tabIndex));
    const kinds = TABS[safeTab].kinds;
    if (!kinds) return [...this.all];
    if (safeTab === 1) return [...this.whispers];
    const source = kinds.includes('system') ? [...this.all, ...this.systemHistory].sort((a, b) => a.time - b.time) : this.all;
    return source.filter((m) => kinds.includes(m.kind));
  }

  getUnread(): number[] {
    return [...this.unread];
  }

  /** Blocks or unblocks a player (the name menu, /block, /unblock). */
  block(name: string, on = true): void {
    setBlocked(name, on);
    this.add(on ? `${name} is blocked: you don't see their lines and whispers. /unblock ${name} undoes it.` : `${name} is no longer blocked.`, 'system');
  }

  /** The tab shown (0 All, 1 Whisper, 2 Party, 3 Guild, 4 System). */
  setTab(index: number): void {
    this.tab = Math.max(0, Math.min(TABS.length - 1, index));
    this.unread[this.tab] = 0;
    this.sync(true);
  }

  get currentTab(): number { return this.tab; }

  /** Whether incoming whispers are refused (the whisper block button). */
  get blockWhisper(): boolean { return this.inputModel.block_whisper; }
  /** The name in the whisper box. */
  get whisperTarget(): string { return this.inputModel.whisper_send ? this.inputModel.whisper_id.trim() : ''; }
  /** Whether the input box is open. */
  get isOpen(): boolean { return this.open; }
  /** Every kept line of both logs with its kind, the chat log's first (for tests and debugging). */
  get entries(): { kind: ChatKind; text: string }[] {
    return [...this.all, ...this.systemHistory].map((m) => ({ kind: m.kind, text: m.id ? `${m.id} : ${m.text}` : m.text }));
  }

  /** The lines of the chat log and of the system log as they show now (for tests). */
  get shownLines(): { chat: string[]; system: string[] } {
    return { chat: this.logModel.lines.map((line) => line.text), system: this.systemModel.lines.map((line) => line.text) };
  }

  /** Current chat/whisper log window size (width in dp/px and visible line count), persisted per browser. */
  get windowSize(): ChatWindowSize { return { width: this.panelWidth, lines: this.showingLines }; }

  /** Sets and saves the chat/whisper log size for this browser. */
  setWindowSize(width: number, lines: number): ChatWindowSize {
    const next = saveChatSize({ width, lines });
    this.panelWidth = next.width;
    this.showingLines = next.lines;
    this.sync(true);
    return next;
  }

  /** Puts a name in the whisper box (a right click on a player or a line, a friend's chat button) and opens the input. */
  setWhisperTarget(name: string): void {
    this.inputModel.whisper_id = sanitizeChatText(name, NAME_MAX);
    const field = this.input?.$<HTMLInputElement>('#whisper_field');
    if (field) field.value = this.inputModel.whisper_id;
    this.input?.update();
  }

  /** Opens the input box (Enter; the touch bar's chat button). */
  openInput(): void {
    if (!this.enabled || this.open || !this.input) return;
    if (this.options.canOpen && !this.options.canOpen()) return;
    this.open = true;
    this.inputModel.chat_text = '';
    const field = this.input.$<HTMLInputElement>('#chat_field');
    if (field) field.value = '';
    this.sync();
    this.onOpen();
    field?.focus(); // at once, so a phone's keyboard opens from the tap
  }

  /** The input box opened; the Season 9 bar then closes the skill list, which stands at the same place. */
  onOpen: () => void = () => undefined;

  /** Whether the chat has the Season 9 bar. */
  get seasonNine(): boolean { return Boolean(this.input?.seasonNine); }

  /** Closes the input box (ClosingProcess: the frame goes too). */
  close(): void {
    if (!this.open) return;
    this.open = false;
    this.logModel.show_frame = false;
    for (const id of ['#chat_field', '#whisper_field']) this.input?.$<HTMLInputElement>(id)?.blur();
    this.sync();
  }

  // ---------- windows ----------

  private async build(): Promise<void> {
    if (this.building) return;
    this.building = true;
    const parent = this.options.parent ?? document.body;
    const pending = [
      openDocument('system_log', this.systemModel, { parent }),
      openDocument('chat_log', this.logModel, { parent }),
      openDocument('chat_input', this.inputModel, { parent }),
    ] as const;
    try {
      const [systemLog, log, input] = await Promise.all(pending);
      if (this.docsClosed) {
        systemLog.close(); log.close(); input.close();
        return;
      }
      this.systemLog = systemLog;
      this.log = log;
      this.input = input;
    } catch (error) {
      this.building = false;
      this.buildPromise = null;
      void Promise.allSettled(pending).then((results) => {
        for (const r of results) if (r.status === 'fulfilled') r.value.close();
      });
      this.closeDocs();
      throw error;
    }
    for (const doc of [this.systemLog, this.log, this.input]) {
      doc.host.style.zIndex = '24';
      doc.host.setAttribute('data-no-i18n', '');
    }
    const lines = this.log.$('#lines');
    if (lines) { lines.setAttribute('data-no-i18n', ''); lines.style.overflowY = 'auto'; }
    this.systemLog.$('#panel')?.setAttribute('data-no-i18n', '');
    // HNMO: a system line longer than the window (the server's own long messages) wraps inside the
    // window's width (CLIENT_WIDTH, 273) instead of running across the screen.
    const wrapStyle = document.createElement('style');
    wrapStyle.textContent = '.syslog-line { white-space: normal; height: auto; max-width: 273px; } .syslog-line .syslog-text { display: block; }';
    this.systemLog.host.shadowRoot?.append(wrapStyle);
    // The buttons' hints (data-hint) as the browser's tooltips.
    for (const button of this.input.root.querySelectorAll<HTMLElement>('.cib-btn')) {
      const hint = button.getAttribute('data-hint');
      if (hint) button.title = hint;
    }
    this.syncLabels();
    // The fields are the game's flat boxes, not the browser's (no padding, frame or focus ring).
    const fieldStyle = document.createElement('style');
    fieldStyle.textContent = 'input.text-field { padding: 0 2px; margin: 0; border: 0; outline: none; box-sizing: border-box; font: inherit; } input.text-field:disabled { opacity: .45; }';
    this.input.host.shadowRoot?.append(fieldStyle);
    const chatField = this.input.$<HTMLInputElement>('#chat_field');
    const whisperField = this.input.$<HTMLInputElement>('#whisper_field');
    chatField?.setAttribute('maxlength', String(CHAT_MAX));
    whisperField?.setAttribute('maxlength', String(NAME_MAX));
    chatField?.setAttribute('aria-label', 'Chat message');
    whisperField?.setAttribute('aria-label', 'Whisper to');
    // Clicks on the box stay in it (no walking under it).
    this.input.$('#panel')?.addEventListener('pointerdown', (event) => event.stopPropagation());
    this.log.$('#resize_handle')?.addEventListener('pointerdown', (event) => this.resizeDrag(event));
    // The measuring line for long lines (SeparateText), laid out like a chat line.
    this.measure = document.createElement('span');
    Object.assign(this.measure.style, { position: 'absolute', visibility: 'hidden', whiteSpace: 'nowrap', left: '0', top: '0' });
    this.measure.className = 'chat-measure';
    lines?.append(this.measure);
    this.buildTabs();
    this.place();
    this.sync(true);
  }

  // The Season 9 bar's buttons carry their words: already in the player's language, so not translated once more.
  private syncLabels(): void {
    if (!this.input || !this.seasonNine) return;
    LABELS.forEach((_, index) => {
      this.inputModel[`label_${index}`] = '';
      const button = this.input!.root.querySelectorAll<HTMLElement>('.cib-btn')[index];
      button?.setAttribute('data-no-i18n', '');
      if (button) button.title = localText(HINTS[index]);
    });
    this.input.update();
    LABELS.forEach((label, index) => { this.inputModel[`label_${index}`] = buttonLabel(label); });
    this.input.update();
  }

  // The roots stand for the 640 x 480 screen, scaled to the window, like the HUD under them.
  private place(): void {
    const base = hudScale();
    // The Season 9 bar is laid out in its frame's units, at its own height above the canvas's lower edge; the log ends above it.
    const frame = this.input?.seasonNine, bar = this.input?.$('#panel');
    if (frame && bar) {
      const bottom = (SEASON_NINE_CANVAS_HEIGHT - frame.top - frame.height) * SEASON_NINE_UNIT;
      Object.assign(bar.style, { left: '0', top: 'auto', bottom: `${bottom}px`, transform: `scale(${SEASON_NINE_UNIT})`, transformOrigin: '0 100%' });
      const log = this.log?.$('#panel');
      if (log) log.style.bottom = `${bottom + frame.height * SEASON_NINE_UNIT + 2}px`;
    }
    // Touch screens: the chat bar and the log larger (a finger and the phone's keyboard), as wide as fits.
    const touch = window.matchMedia?.('(pointer: coarse)').matches ?? false;
    const large = touch ? Math.min(base * 1.6, window.innerWidth / 290) : base;
    for (const doc of [this.systemLog, this.log, this.input]) {
      if (!doc) continue;
      const scale = doc === this.systemLog ? base : Math.max(base, large);
      Object.assign(doc.root.style, {
        width: `${window.innerWidth / scale}px`, height: `${window.innerHeight / scale}px`,
        transform: `scale(${scale})`, transformOrigin: 'left top', pointerEvents: 'none',
      });
      doc.setScale(scale);
      // The lines are the native text size (NativeTextPx: 11 to 16 screen pixels, growing slower than the
      // windows), not the window's scale: the document is scaled, so the size is given over the scale.
      const textPx = Math.round(nativeTextPx() / scale * 100) / 100;
      if (doc === this.log) {
        this.logModel.text_px = textPx;
        doc.root.classList.toggle('s9-chat', this.seasonNine);
        doc.root.style.setProperty('--chat-text', `${textPx}px`);
      }
      if (doc === this.systemLog) this.systemModel.text_px = textPx;
      // A chat line is the text's height, the next one a row (15) below (SyncNativeLineGeometry); the system
      // log's row is the text's height and a fifth (CSystemLogWindow::SyncNativeGeometry).
      doc.root.style.setProperty('--line-px', '1.25em');
      doc.root.style.setProperty('--row-px', doc === this.systemLog ? '1.5em' : `${ROW}px`);
    }
    // The measuring line is a chat line's size (SeparateText measures in the line's font).
    if (this.measure) this.measure.style.fontSize = `calc(${this.logModel.text_px}px * var(--hnmo-text-scale, 1))`;
    this.log?.update();
    this.systemLog?.update();
    this.placeTabs();
  }

  private shown(): Message[] {
    const kinds = TABS[this.tab].kinds;
    if (!kinds) return this.all;
    if (this.tab === 1) return this.whispers;
    const source = kinds.includes('system') ? [...this.all, ...this.systemHistory].sort((a, b) => a.time - b.time) : this.all;
    return source.filter((m) => kinds.includes(m.kind));
  }

  private countUnread(kind: ChatKind): void {
    TABS.forEach((tab, index) => {
      if (index !== this.tab && index !== 0 && index !== TABS.length - 1 && tab.kinds?.includes(kind)) this.unread[index]++; // not the game's own messages
    });
  }

  // The same player's same line within 30 seconds: the last line counts it ("(x3)").
  private repeats(sender: string, text: string, kind: ChatKind, now: number): boolean {
    const last = this.all[this.all.length - 1];
    if (!last || !sender || last.id !== sender || last.text !== text || last.kind !== kind || now - last.time > REPEAT_MS) return false;
    last.count++;
    last.time = now;
    return true;
  }

  private historyOwner(): HistoryOwner {
    return { name: this.options.owner?.() ?? '', ...this.options.realm?.() };
  }

  private scheduleSave(): void {
    if (this.saveTimer) return;
    this.saveTimer = window.setTimeout(() => {
      this.saveTimer = 0;
      const plain = (m: Message) => ({ id: m.id, text: m.text, kind: m.kind, time: m.time, count: m.count });
      saveHistory(this.historyOwner(), this.all.map(plain), this.systemHistory.map(plain));
    }, 2000);
  }

  // Lines older than 10 seconds fade while the chat is closed and unframed (they come back on Enter).
  private applyFade(): void {
    const lines = this.log?.$('#lines');
    if (!lines) return;
    const showAll = this.open || this.logModel.show_frame || this.tab !== 0;
    const now = Date.now();
    const shown = this.shown();
    [...lines.querySelectorAll<HTMLElement>('.chat-line')].forEach((row, index) => {
      const message = shown[index];
      row.classList.toggle('faded', !showAll && !!message && now - message.time > FADE_MS);
    });
  }

  // ---------- the tabs and the name menu (HNMO) ----------

  private buildTabs(): void {
    const panel = this.log?.$('#panel');
    if (!panel || !this.log) return;
    const style = document.createElement('style');
    style.textContent = `
      .chat-line { transition: opacity .8s; }
      .chat-line.faded { opacity: 0; }
      #hnmo_tabs { position: absolute; left: 0; bottom: 100%; margin-bottom: 1px; display: flex; gap: 1px; pointer-events: auto; font-size: .75rem; }
      #hnmo_tabs[hidden] { display: none; }
      #hnmo_tabs button { all: unset; cursor: pointer; padding: 1px 6px; background: rgba(0,0,0,.6); color: #c8c8c8; border: 1px solid rgba(160,130,70,.6); border-bottom: 0; border-radius: 3px 3px 0 0; }
      #hnmo_tabs button.on { color: #ffd986; background: rgba(40,28,10,.85); }
      #hnmo_tabs button .count { color: #ff8060; margin-left: 3px; }
      .s9-chat #hnmo_tabs { font: inherit; font-size: calc(var(--chat-text) * var(--hnmo-text-scale, 1)); }
      .s9-chat #hnmo_tabs button { white-space: nowrap; line-height: 1.25; }
      #hnmo_chat_corner { position: absolute; right: 0; top: 0; width: 12px; height: 12px; cursor: nesw-resize; pointer-events: auto; z-index: 5; background: linear-gradient(225deg, rgba(255,217,134,.75) 0 4px, transparent 4px); }
      #hnmo_chat_corner[hidden] { display: none; }
    `;
    this.log.host.shadowRoot?.append(style);
    const bar = document.createElement('div');
    bar.id = 'hnmo_tabs';
    bar.addEventListener('pointerdown', (event) => event.stopPropagation());
    const corner = document.createElement('div');
    corner.id = 'hnmo_chat_corner';
    corner.title = 'Drag to resize chat window';
    corner.hidden = !this.logModel.show_frame;
    corner.addEventListener('pointerdown', (event) => this.resizeDrag(event));
    panel.append(bar, corner);
    this.tabBar = bar;
    this.resizeCorner = corner;
  }

  private syncTabs(): void {
    const bar = this.tabBar;
    if (!bar) return;
    bar.hidden = !(this.open || this.logModel.show_frame || (this.tab !== 0 && !this.seasonNine));
    bar.replaceChildren(...TABS.map((tab, index) => {
      const button = document.createElement('button');
      button.type = 'button';
      button.textContent = tab.name;
      button.className = index === this.tab ? 'on' : '';
      if (this.unread[index] > 0) {
        const count = document.createElement('span');
        count.className = 'count';
        count.textContent = String(Math.min(this.unread[index], 99));
        button.append(count);
      }
      button.addEventListener('click', () => { this.setTab(index); this.options.click?.(); });
      return button;
    }));
    this.placeTabs();
  }

  // Season 9: the tabs stand right over the first line shown, however few there are.
  // On short viewports (e.g. 667x375), keep the downward-growing system_log above #hnmo_tabs.
  private placeTabs(): void {
    const bar = this.tabBar, panel = this.log?.$('#panel'), first = this.log?.$('.chat-line');
    if (this.seasonNine && bar && !bar.hidden && panel) {
      const box = panel.getBoundingClientRect(), scale = box.height / (panel.offsetHeight || 1);
      const top = first && !this.logModel.show_frame ? Math.max(box.top, first.getBoundingClientRect().top) : box.top;
      bar.style.bottom = scale > 0 ? `${(box.bottom - top) / scale}px` : '100%';
    }
    this.fitSystemLogAboveTabs();
  }

  private fitSystemLogAboveTabs(): void {
    const sysPanel = this.systemLog?.$('#panel');
    if (!sysPanel || !sysPanel.style) return;
    sysPanel.style.maxHeight = '';
    sysPanel.style.minHeight = '';
    sysPanel.style.overflowY = '';
    const bar = this.tabBar;
    if (!bar || bar.hidden || this.log?.host.hidden || this.systemLog?.host.hidden) return;
    if (typeof sysPanel.getBoundingClientRect !== 'function' || typeof bar.getBoundingClientRect !== 'function') return;
    const sysRect = sysPanel.getBoundingClientRect();
    const tabRect = bar.getBoundingClientRect();
    if (tabRect.height <= 0 || sysRect.height <= 0) return;
    // Only clamp when system_log overlaps the chat tabs vertically and horizontally.
    const overlapsX = sysRect.right > tabRect.left && sysRect.left < tabRect.right;
    if (!overlapsX || sysRect.top >= tabRect.top - 2 || sysRect.bottom <= tabRect.top - 2) return;
    const scale = sysPanel.offsetHeight > 0 ? sysRect.height / sysPanel.offsetHeight : (hudScale() || 1);
    const limitPx = Math.max(0, (tabRect.top - sysRect.top - 2) / (scale || 1));
    sysPanel.style.minHeight = '0px';
    sysPanel.style.maxHeight = `${Math.floor(limitPx)}px`;
    sysPanel.style.overflowY = 'hidden';
    sysPanel.scrollTop = sysPanel.scrollHeight;
  }

  private openMenu(name: string, x: number, y: number): void {
    this.closeMenu();
    const menu = document.createElement('div');
    menu.className = 'hnmo-chat-menu';
    Object.assign(menu.style, {
      position: 'fixed', left: `${x}px`, top: `${y}px`, zIndex: '70', background: 'rgba(12,10,6,.94)', border: '1px solid #8a6d35',
      borderRadius: '4px', padding: '3px 0', font: '13px "DejaVu Sans", sans-serif', color: '#e8dcc0', minWidth: '130px',
    });
    const title = document.createElement('div');
    title.textContent = name;
    Object.assign(title.style, { padding: '3px 10px', color: '#ffd986', fontWeight: 'bold' });
    menu.append(title);
    const actions = this.options.nameActions ?? {};
    const own = name === this.options.owner?.();
    const items: [string, () => void][] = own ? [] : [
      ['Whisper', () => { this.setWhisperTarget(name); this.openInput(); }],
      ...(actions.party ? [['Invite to party', () => actions.party!(name)] as [string, () => void]] : []),
      ...(actions.trade ? [['Trade', () => actions.trade!(name)] as [string, () => void]] : []),
      ...(actions.addFriend ? [['Add friend', () => actions.addFriend!(name)] as [string, () => void]] : []),
      [isBlocked(name) ? 'Unblock' : 'Block', () => this.block(name, !isBlocked(name))],
    ];
    items.push(['Copy name', () => { void copyTextWithFallback(name); }]);
    for (const [label, run] of items) {
      const item = document.createElement('button');
      item.type = 'button';
      item.textContent = label;
      Object.assign(item.style, { all: 'unset', display: 'block', padding: '3px 10px', cursor: 'pointer' });
      item.addEventListener('mouseenter', () => { item.style.background = 'rgba(160,120,50,.35)'; });
      item.addEventListener('mouseleave', () => { item.style.background = ''; });
      item.addEventListener('click', () => { this.closeMenu(); this.options.click?.(); run(); });
      menu.append(item);
    }
    menu.addEventListener('pointerdown', (event) => event.stopPropagation());
    document.body.append(menu);
    const box = menu.getBoundingClientRect();
    if (box.bottom > window.innerHeight) menu.style.top = `${Math.max(0, y - box.height)}px`;
    if (box.right > window.innerWidth) menu.style.left = `${Math.max(0, x - box.width)}px`;
    this.menu = menu;
  }

  private closeMenu(): void {
    this.menu?.remove();
    this.menu = null;
  }

  // Brings the windows up to date; `added` keeps the log at its end when it was there (or unframed).
  private sync(added = false): void {
    if (!this.log || !this.input || !this.systemLog) return;
    const lines = this.log.$('#lines');
    const panel = this.log.$('#panel');
    if (panel) panel.style.width = `${this.panelWidth}px`;
    const handle = this.log.$('#resize_handle');
    if (handle) handle.style.width = `${this.panelWidth}px`;
    if (this.resizeCorner) this.resizeCorner.hidden = !this.logModel.show_frame;
    const follow = !this.logModel.show_frame || !lines || lines.scrollTop + lines.clientHeight >= lines.scrollHeight - ROW;
    const client = ROW * this.showingLines;
    this.logModel.client_height = client;
    this.logModel.panel_height = client + 3 * 2 + 2 * 2;
    this.logModel.back_alpha = this.backAlpha;
    this.unread[this.tab] = 0;
    this.logModel.lines = this.shown().map((m) => {
      const prefix = m.id ? (this.options.titlePrefix?.(m.id) ?? null) : null;
      const speaker = prefix ? `${prefix} ${m.id}` : m.id;
      return { text: (speaker ? `${speaker} : ${m.text}` : m.text) + (m.count > 1 ? `  (x${m.count})` : ''), kind: m.kind, has_id: !!m.id };
    });
    this.inputModel.show_frame = this.logModel.show_frame;
    this.systemModel.lines = this.system.map((m) => ({ text: m.text, kind: m.kind, has_id: false }));
    this.log.update();
    this.input.update();
    this.systemLog.update();
    this.log.host.hidden = !this.enabled || !this.inputModel.show_chat_log;
    this.systemLog.host.hidden = !this.enabled || !this.inputModel.show_system;
    this.input.host.hidden = !this.enabled || !this.open;
    const whisperField = this.input.$<HTMLInputElement>('#whisper_field');
    if (whisperField) whisperField.disabled = !this.inputModel.whisper_send;
    if (lines && (added || follow)) requestAnimationFrame(() => { if (follow) lines.scrollTop = lines.scrollHeight; });
    this.syncTabs();
    this.applyFade();
    this.notify();
  }

  private setFrame(on: boolean): void {
    this.logModel.show_frame = on;
    this.sync();
  }

  // SetSizeAuto: 3 more lines, from 15 back to 3.
  private sizeStep(): void {
    let lines = Math.floor((this.showingLines + 3) / 3) * 3;
    if (lines < 3) lines = 3;
    if (lines > 15) lines = 3;
    this.showingLines = lines;
    saveChatSize({ width: this.panelWidth, lines: this.showingLines });
    this.sync(true);
  }

  // The handle / corner on the framed log: dragging adjusts both visible line count and panel width, saved per browser.
  private resizeDrag(start: PointerEvent): void {
    start.preventDefault();
    start.stopPropagation();
    const scale = hudScale();
    const fromLines = this.showingLines;
    const fromWidth = this.panelWidth;
    const move = (event: PointerEvent) => {
      const rows = Math.round((start.clientY - event.clientY) / scale / ROW);
      const lines = Math.min(CHAT_LINES_BOUNDS.max, Math.max(CHAT_LINES_BOUNDS.min, fromLines + rows));
      const dw = Math.round((event.clientX - start.clientX) / scale);
      const width = Math.min(CHAT_WIDTH_BOUNDS.max, Math.max(CHAT_WIDTH_BOUNDS.min, fromWidth + dw));
      if (lines !== this.showingLines || width !== this.panelWidth) {
        this.showingLines = lines;
        this.panelWidth = width;
        this.sync(true);
      }
    };
    const up = () => {
      window.removeEventListener('pointermove', move);
      window.removeEventListener('pointerup', up);
      saveChatSize({ width: this.panelWidth, lines: this.showingLines });
    };
    window.addEventListener('pointermove', move);
    window.addEventListener('pointerup', up);
  }

  // SeparateText: the first part as much as fits after "name : " (cut at a space), the rest on a second line.
  private separate(id: string, text: string): [string, string] {
    if (text.length < 20 || !this.measure) return [text, ''];
    const width = (value: string) => { this.measure!.textContent = value; return this.measure!.offsetWidth; };
    const wrapWidth = Math.max(120, this.panelWidth - (7 * 2 + 4 * 2));
    const room = wrapWidth - (id ? width(`${id} : `) : 0);
    if (width(text) <= room) return [text, ''];
    const spaces = text.includes(' ');
    let cut = text.length;
    while (cut > 0) {
      cut = spaces ? text.lastIndexOf(' ', cut - 1) : cut - 1;
      if (cut <= 0) return ['', text];
      if (width(text.slice(0, cut)) <= room) break;
    }
    return [text.slice(0, cut), text.slice(cut)];
  }

  private point(x: number, y: number): void {
    let pointed = -1;
    const lines = this.log?.$('#lines');
    if (lines && !this.log!.host.hidden) {
      const well = lines.getBoundingClientRect();
      if (x >= well.left && x < well.right && y >= well.top && y < well.bottom) {
        const rows = [...lines.querySelectorAll<HTMLElement>('.chat-line')].filter((row) => row !== this.measure);
        const scale = hudScale();
        rows.some((row, index) => {
          const box = row.getBoundingClientRect();
          if (y < box.top || y >= box.top + ROW * scale) return false;
          if (this.logModel.lines[index]?.has_id) pointed = index;
          return true;
        });
      }
    }
    if (pointed !== this.logModel.pointed_index) { this.logModel.pointed_index = pointed; this.log?.update(); }
  }

  // ---------- keys (CChatInputBox::UpdateKeyEvent) ----------

  private focusedField(): 'chat' | 'whisper' | null {
    const active = this.input?.host.shadowRoot?.activeElement;
    if (!active || !this.open) return null;
    return active.id === 'chat_field' ? 'chat' : active.id === 'whisper_field' ? 'whisper' : null;
  }

  private onKey(event: KeyboardEvent): void {
    if (!this.enabled || isImeComposing(event)) return;
    const field = this.focusedField();
    const handled = () => { event.preventDefault(); event.stopImmediatePropagation(); };
    if (event.key === 'F2') {
      this.setTab(this.tab === 1 ? 0 : 1); // the desktop's whisper-only view
      this.options.click?.();
      handled();
      return;
    }
    if (event.key === 'F3') {
      this.inputModel.whisper_send = !this.inputModel.whisper_send;
      if (!this.inputModel.whisper_send && this.open) this.input?.$<HTMLInputElement>('#chat_field')?.focus();
      this.sync();
      handled();
      return;
    }
    if (event.key === 'F4' && this.logModel.show_frame) { this.sizeStep(); this.options.click?.(); handled(); return; }
    if (event.key === 'F5') {
      if (this.open) this.setFrame(!this.logModel.show_frame);
      this.options.click?.();
      handled();
      return;
    }
    if (this.logModel.show_frame && (event.key === 'PageUp' || event.key === 'PageDown')) {
      const lines = this.log?.$('#lines');
      if (lines) lines.scrollTop += (event.key === 'PageUp' ? -1 : 1) * ROW * this.showingLines;
      handled();
      return;
    }
    if (!this.open) {
      if (event.key !== 'Enter' || event.repeat) return;
      // Enter opens the box, unless a window or dialog with its own text field has the keys.
      const target = event.composedPath()[0];
      if (target instanceof HTMLInputElement || target instanceof HTMLTextAreaElement) return;
      if (document.querySelector('.confirm-dialog')) return;
      this.openInput();
      if (this.open) handled();
      return;
    }
    // Escape closes the open box wherever the focus is (after a button click too).
    if (event.key === 'Escape') { handled(); this.close(); this.options.click?.(); return; }
    if (!field) return;
    if (event.key === 'Enter') { handled(); this.submit(); return; }
    if (event.key === 'Tab') {
      handled();
      this.input?.$<HTMLInputElement>(field === 'chat' ? '#whisper_field' : '#chat_field')?.focus();
      return;
    }
    if ((event.key === 'ArrowUp' || event.key === 'ArrowDown') && field === 'chat' && this.chatHistory.length) {
      this.chatHistoryAt = this.step(this.chatHistoryAt, this.chatHistory.length, event.key === 'ArrowUp');
      this.setField('#chat_field', this.chatHistory[this.chatHistoryAt]);
      handled();
      return;
    }
    if ((event.key === 'ArrowUp' || event.key === 'ArrowDown') && field === 'whisper' && this.inputModel.whisper_send && this.whisperHistory.length) {
      this.whisperHistoryAt = this.step(this.whisperHistoryAt, this.whisperHistory.length, event.key === 'ArrowUp');
      this.setField('#whisper_field', this.whisperHistory[this.whisperHistoryAt]);
      handled();
      return;
    }
    // Typing stays in the box: no hotkey under it sees the key.
    event.stopImmediatePropagation();
  }

  private step(at: number, length: number, up: boolean): number {
    const next = up ? at - 1 : at + 1;
    return next < 0 ? length - 1 : next >= length ? 0 : next;
  }

  private setField(id: string, value: string): void {
    const field = this.input?.$<HTMLInputElement>(id);
    if (!field) return;
    field.value = value;
    if (id === '#chat_field') this.inputModel.chat_text = value; else this.inputModel.whisper_id = value;
  }

  /** Sends a chat/command/whisper line directly from external HUD controls (e.g. mobile chat bar or macros). */
  submitText(rawText: string, channel = this.inputModel.input_msg_type, whisperTo = ''): boolean {
    const now = performance.now();
    if (now - this.lastSent < COOLDOWN_MS) return false;
    this.lastSent = now;
    this.dispatchLine(rawText.slice(0, CHAT_MAX), channel, whisperTo.trim().slice(0, NAME_MAX));
    return true;
  }

  // Enter in the box: the channel's prefix, then a command, a whisper or the public chat; the box closes.
  private submit(): void {
    const now = performance.now();
    if (now - this.lastSent < COOLDOWN_MS) return; // ChatCooldownMs: Enter does nothing within a second
    this.lastSent = now;
    const text = (this.input?.$<HTMLInputElement>('#chat_field')?.value ?? '').slice(0, CHAT_MAX);
    const target = (this.input?.$<HTMLInputElement>('#whisper_field')?.value ?? '').trim().slice(0, NAME_MAX);
    this.dispatchLine(text, this.inputModel.input_msg_type, this.inputModel.whisper_send ? target : '');
    this.setField('#chat_field', '');
    this.chatHistoryAt = this.whisperHistoryAt = 0;
    this.close();
  }

  private dispatchLine(text: string, channel: number, target: string): void {
    const blockCommand = /^\/(block|unblock)\s+(\S+)/i.exec(text.trim());
    if (blockCommand) {
      this.block(blockCommand[2].slice(0, NAME_MAX), blockCommand[1].toLowerCase() === 'block');
    } else if (/^\/blocklist\s*$/i.test(text.trim())) {
      const names = blockedNames();
      this.add(names.length ? `Blocked: ${names.join(', ')}` : 'Nobody is blocked.', 'system');
    } else if (text) {
      const prefix = CHANNEL_PREFIX[channel] ?? '';
      const prefixed = text.startsWith('/') ? text : prefix + text;
      if (target && !text.startsWith('/') && this.whisper) {
        this.whisper(target, prefixed);
        this.remember(this.whisperHistory, target, 5);
      } else {
        this.send?.(prefixed);
        if (!text.startsWith('/')) this.remember(this.chatHistory, prefixed, 12);
      }
    }
  }

  // AddChatHistory / AddWhsprIDHistory: a repeated entry moves to the end, the oldest goes past the limit.
  private remember(list: string[], entry: string, limit: number): void {
    const at = list.indexOf(entry);
    if (at >= 0) list.splice(at, 1);
    else if (list.length > limit) list.shift();
    list.push(entry);
  }
}
