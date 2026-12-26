// HNMO's Season 9 Muun window (Alt+N): the active Muun and its bonus (or the condition it waits for), the Muuns in
// the bag, converting a Muun into energy, levelling up and evolving. Uses F5 2B (HnmoMuunCommand) and F5 2C
// (HnmoMuunState); the server decides everything, this window shows its state.

import { currentSeason } from '../dataRoot.js';
import { currentLanguage, onLanguageChange } from '../i18n.js';
import { read, write, type PacketValues } from '../net/packets.js';
import type { HnmoPanel } from './hnmoPanel.js';
import { createSeasonNinePanel } from './seasonNineLook.js';
import { loadingLine, refusedInArena } from './serverAnswer.js';

export interface MuunActiveState {
  slot: number;
  group: number;
  number: number;
  name: string;
  level: number;
  maxLevel: number;
  evolved: boolean;
  bonusEn: string;
  bonusVi: string;
  bonus: number;
  applies: boolean;
  conditionEn: string;
  conditionVi: string;
  canEvolve: boolean;
  levelUpCost: number;
}

export interface MuunBagState {
  slot: number;
  group: number;
  number: number;
  name: string;
  level: number;
  evolved: boolean;
  active: boolean;
  energy: number;
}

export interface MuunExchangeOffer {
  index: number;
  name: string;
  muunGroup?: number;
  muunNumber?: number;
  stones: number;
  evolutionStones: number;
  rewardNameEn?: string;
  rewardNameVi?: string;
}

export interface MuunExchangeReceived {
  muun: string;
  muunGroup?: number;
  muunNumber?: number;
  stones: number;
  evolutionStones: number;
}

export interface MuunEvent {
  result: string;
  textEn?: string;
  textVi?: string;
  /** The intent the event answers, as the 32 hex digits the client sent. */
  operation?: string | null;
  /** What an exchange really gave. */
  received?: MuunExchangeReceived | null;
  replayed?: boolean;
}

export interface MuunStatePayload {
  v: number;
  enabled: boolean;
  active: MuunActiveState | null;
  bag: MuunBagState[];
  energy: number;
  stones?: number;
  converters?: number;
  wizardryStones?: number;
  exchange?: MuunExchangeOffer[] | null;
  /** The NPC asked for the exchange card to be shown. */
  openExchange?: boolean;
  strictConditions?: boolean;
  event?: MuunEvent | null;
}

export interface MuunWindowOptions {
  send: (name: string, fields: PacketValues) => void;
  message: (text: string) => void;
  /** Sends a finished packet (the exchange carries its intent after the fixed part). */
  sendBytes?: (bytes: Uint8Array) => void;
  /** Makes the 16 bytes which name one deliberate click; random by default. */
  newIntent?: () => Uint8Array;
  /** How long to wait for the answer before the button offers a retry of the same intent. */
  retryAfterMs?: number;
}

/** The F5 2B command of an exchange: the fixed 6 bytes and 16 bytes naming the intent. */
export function buildExchangeCommand(offer: number, intent: Uint8Array): Uint8Array {
  const head = write('ClientToServer', 'HnmoMuunCommand', { Action: 8, Slot: offer });
  const bytes = new Uint8Array(head.length + 16);
  bytes.set(head);
  bytes.set(intent.subarray(0, 16), head.length);
  bytes[1] = bytes.length;
  return bytes;
}

/** The intent's 32 hex digits, as the server echoes them. */
export function intentHex(intent: Uint8Array): string {
  return Array.from(intent.subarray(0, 16), (b) => b.toString(16).padStart(2, '0')).join('');
}

function randomIntent(): Uint8Array {
  const bytes = new Uint8Array(16);
  crypto.getRandomValues(bytes);
  return bytes;
}

/** What one exchange costs and gives, from the server's offer, in the current language. */
export function describeOffer(offer: MuunExchangeOffer): string {
  const reward = isVi() ? (offer.rewardNameVi || offer.rewardNameEn || '') : (offer.rewardNameEn || offer.rewardNameVi || '');
  return tx(
    `${offer.stones} Wizardry Stones → ${offer.name} + ${offer.evolutionStones} ${reward}`,
    `${offer.stones} Đá Pháp Thuật → ${offer.name} + ${offer.evolutionStones} ${reward}`,
  );
}

/** What an exchange really gave, from the server's answer, in the current language. */
export function describeReceived(received: MuunExchangeReceived, reward: { en?: string; vi?: string } = { en: 'Evolution Stone', vi: 'Đá Tiến Hóa' }): string {
  return tx(
    `Received: ${received.muun} + ${received.evolutionStones} ${reward.en ?? ''} (cost ${received.stones} Wizardry Stones)`,
    `Đã nhận: ${received.muun} + ${received.evolutionStones} ${reward.vi ?? ''} (tốn ${received.stones} Đá Pháp Thuật)`,
  );
}

export const MUUN_SUBCODE_STATE = 0x2c;

/** The answers which end an exchange without success (the server's event results). */
const EXCHANGE_RESULTS = new Set(['ExchangeOff', 'Uncertain', 'InvalidExchange', 'IntentConflict', 'NotEnoughStones', 'NoSpace', 'SaveFailed', 'TryAgain']);
export const MUUN_COMMAND = { Request: 1, Equip: 2, Unequip: 3, Evolve: 4, Convert: 5, LevelUp: 6, Feed: 7, Exchange: 8 } as const;

function isVi(): boolean {
  return currentLanguage() === 'vi';
}

function tx(en: string, vi: string): string {
  return isVi() ? vi : en;
}

/** Reads an F5 2C packet; `null` when it isn't one or its JSON can't be read. */
export function parseMuunState(bytes: Uint8Array): MuunStatePayload | null {
  if (bytes.length < 5 || bytes[0] !== 0xc2 || bytes[3] !== 0xf5 || bytes[4] !== MUUN_SUBCODE_STATE) return null;
  const parsed = read('ServerToClient', 'HnmoMuunState', bytes);
  const json = typeof parsed.Json === 'string' ? parsed.Json : '';
  if (!json) return null;
  try {
    return JSON.parse(json) as MuunStatePayload;
  } catch {
    return null;
  }
}

/** The bonus line of the active Muun in the current language, with whether it applies now. */
export function describeActive(active: MuunActiveState): string {
  const bonus = isVi() ? active.bonusVi : active.bonusEn;
  const condition = isVi() ? active.conditionVi : active.conditionEn;
  const status = active.applies ? tx('active now', 'đang có hiệu lực') : tx('waiting', 'đang chờ');
  return `${bonus} • ${condition} (${status})`;
}

export class MuunWindow {
  private readonly panel: HnmoPanel;
  private state: MuunStatePayload | null = null;
  // The exchange being waited for: its intent stays the same for a retry, a new click makes a new one.
  private pending: { offer: number; intent: Uint8Array; hex: string; retry: boolean } | null = null;
  private pendingTimer: ReturnType<typeof setTimeout> | null = null;
  private lastExchange: { ok: boolean; text: string } | null = null;
  private selectedSlot: number | null = null;

  constructor(private readonly options: MuunWindowOptions) {
    this.panel = createSeasonNinePanel('hnmo-muun-panel', tx('Muun (Alt+N)', 'Muun (Alt+N)'));
    onLanguageChange(() => {
      if (this.panel.isOpen()) this.render();
    });
  }

  public isOpen(): boolean {
    return this.panel.isOpen();
  }

  public open(): void {
    if (refusedInArena()) return;
    this.panel.open();
    this.send(MUUN_COMMAND.Request);
    this.render();
  }

  public close(): void {
    this.panel.close();
  }

  public toggle(): void {
    if (this.panel.isOpen()) this.close();
    else this.open();
  }

  public handle(bytes: Uint8Array): boolean {
    const next = parseMuunState(bytes);
    if (!next) return bytes.length >= 5 && bytes[3] === 0xf5 && bytes[4] === MUUN_SUBCODE_STATE;
    this.state = next;
    if (next.event) {
      const text = isVi() ? (next.event.textVi || next.event.textEn) : (next.event.textEn || next.event.textVi);
      if (text) this.options.message(text);
      this.settleExchange(next.event, text ?? '');
    }

    if (next.openExchange && !this.panel.isOpen()) this.panel.open();
    if (this.panel.isOpen()) {
      this.render();
      if (next.openExchange) this.panel.body.querySelector('#muun-exchange')?.scrollIntoView?.({ block: 'nearest' });
    }

    return true;
  }

  /** Whether an exchange waits for the server's answer (its button is off). */
  public isExchangePending(): boolean {
    return this.pending !== null;
  }

  /** Starts one exchange as a new intent; nothing happens while one waits for its answer. */
  public exchange(offer: number): void {
    if (this.pending) return;
    const intent = (this.options.newIntent ?? randomIntent)();
    this.pending = { offer, intent, hex: intentHex(intent), retry: false };
    this.lastExchange = null;
    this.sendExchange();
  }

  /** Sends the waiting exchange again with the same intent: the server answers from its receipt if it was done. */
  public retryExchange(): void {
    if (!this.pending) return;
    this.pending.retry = false;
    this.sendExchange();
  }

  private sendExchange(): void {
    const p = this.pending;
    if (!p) return;
    const bytes = buildExchangeCommand(p.offer, p.intent);
    if (this.options.sendBytes) this.options.sendBytes(bytes);
    else this.options.send('HnmoMuunCommand', { Action: MUUN_COMMAND.Exchange, Slot: p.offer });
    if (this.pendingTimer) clearTimeout(this.pendingTimer);
    this.pendingTimer = setTimeout(() => {
      if (this.pending === p) {
        p.retry = true;
        if (this.panel.isOpen()) this.render();
      }
    }, this.options.retryAfterMs ?? 8000);
    if (this.panel.isOpen()) this.render();
  }

  private settleExchange(event: MuunEvent, text: string): void {
    const p = this.pending;
    if (!p) return;
    // An answer for another intent (a periodic state) doesn't settle this one.
    if (event.operation && event.operation !== p.hex) return;
    if (!event.operation && event.result === 'Exchanged') return;
    if (!event.operation && !EXCHANGE_RESULTS.has(event.result)) return;
    this.pending = null;
    if (this.pendingTimer) {
      clearTimeout(this.pendingTimer);
      this.pendingTimer = null;
    }

    const received = event.received;
    this.lastExchange = event.result === 'Exchanged' && received
      ? { ok: true, text: describeReceived(received) }
      : { ok: false, text };
  }

  private send(action: number, slot = 0): void {
    this.options.send('HnmoMuunCommand', { Action: action, Slot: slot });
  }

  private button(label: string, onClick: () => void, disabled = false, id?: string): HTMLButtonElement {
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'hnmo-btn';
    button.textContent = label;
    button.disabled = disabled;
    if (id) button.id = id;
    button.addEventListener('click', onClick);
    return button;
  }

  private render(): void {
    const body = this.panel.body;
    body.replaceChildren();
    const s = this.state;
    const note = (text: string): HTMLElement => {
      const p = document.createElement('p');
      p.className = 'hnmo-muted';
      p.textContent = text;
      body.append(p);
      return p;
    };

    if (!s) {
      loadingLine(note(tx('Loading Muuns…', 'Đang tải Muun…')));
      return;
    }

    if (!s.enabled) {
      note(tx('Muuns are off on this server (Season 9 realms only).', 'Muun đang tắt trên server này (chỉ có ở Season 9).'));
      return;
    }

    const active = document.createElement('div');
    active.className = 'hnmo-card';
    active.id = 'muun-active';
    if (s.active) {
      const a = s.active;
      const left = document.createElement('div');
      const title = document.createElement('strong');
      const level = a.evolved ? tx('evolved', 'đã tiến hóa') : `${tx('level', 'cấp')} ${a.level}/${a.maxLevel}`;
      title.textContent = `${a.name} (${level})`;
      const line = document.createElement('div');
      line.className = 'hnmo-muted';
      line.textContent = describeActive(a);
      left.append(title, line);
      const right = document.createElement('div');
      right.className = 'hnmo-row';
      if (a.levelUpCost > 0) {
        right.append(this.button(tx(`Level up (${a.levelUpCost} energy)`, `Lên cấp (${a.levelUpCost} năng lượng)`), () => this.send(MUUN_COMMAND.LevelUp), s.energy < a.levelUpCost, 'muun-level-up'));
      }

      if (a.canEvolve) {
        right.append(this.button(tx(`Evolve (stones: ${s.stones ?? 0})`, `Tiến hóa (đá: ${s.stones ?? 0})`), () => this.send(MUUN_COMMAND.Evolve), (s.stones ?? 0) <= 0, 'muun-evolve'));
      }

      right.append(this.button(tx('Put away', 'Cất đi'), () => this.send(MUUN_COMMAND.Unequip), false, 'muun-unequip'));
      active.append(left, right);
    } else {
      const p = document.createElement('div');
      p.className = 'hnmo-muted';
      p.textContent = tx('No active Muun: choose one from your bag below.', 'Chưa có Muun đồng hành: chọn một Muun trong túi bên dưới.');
      active.append(p);
    }

    body.append(active);

    const energy = document.createElement('p');
    energy.className = 'hnmo-muted';
    energy.textContent = tx(`Energy: ${s.energy} • Energy converters in bag: ${s.converters ?? 0}`, `Năng lượng: ${s.energy} • Máy chuyển năng lượng trong túi: ${s.converters ?? 0}`);
    body.append(energy);

    if (s.exchange && s.exchange.length > 0) {
      const have = s.wizardryStones ?? 0;
      const card = document.createElement('div');
      card.className = 'hnmo-card';
      card.id = 'muun-exchange';
      const left = document.createElement('div');
      const title = document.createElement('strong');
      title.textContent = tx(`Wizardry Stone exchange (stones in bag: ${have})`, `Đổi Đá Pháp Thuật (đá trong túi: ${have})`);
      left.append(title);
      const right = document.createElement('div');
      right.className = 'hnmo-column';
      const waiting = this.pending !== null;
      for (const e of s.exchange) {
        const row = document.createElement('div');
        row.className = 'hnmo-row';
        row.setAttribute('data-exchange-index', String(e.index));
        const label = document.createElement('span');
        label.textContent = describeOffer(e);
        const isWaiting = this.pending?.offer === e.index;
        const retry = isWaiting && this.pending?.retry === true;
        const button = this.button(
          retry ? tx('Retry', 'Thử lại') : isWaiting ? tx('Waiting…', 'Đang chờ…') : tx('Exchange', 'Đổi'),
          () => (retry ? this.retryExchange() : this.exchange(e.index)),
          retry ? false : waiting || have < e.stones,
          `muun-exchange-${e.index}`,
        );
        row.append(label, button);
        right.append(row);
      }

      if (this.lastExchange) {
        const result = document.createElement('div');
        result.id = 'muun-exchange-result';
        result.className = this.lastExchange.ok ? 'hnmo-ok' : 'hnmo-muted';
        result.textContent = this.lastExchange.text;
        right.append(result);
      }

      card.append(left, right);
      body.append(card);
    }

    if (s.bag.length === 0) {
      note(tx('No Muun in your bag.', 'Không có Muun trong túi.'));
      return;
    }

    if (currentSeason() === 's9') {
      const bagWrap = document.createElement('div');
      bagWrap.className = 'hnmo-box';
      const grid = document.createElement('div');
      grid.className = 'muun-grid';
      const bySlot = new Map(s.bag.map((m) => [m.slot, m]));
      if (this.selectedSlot === null || !bySlot.has(this.selectedSlot)) {
        this.selectedSlot = s.bag[0]?.slot ?? null;
      }
      const gridStart = Math.min(1, ...s.bag.map((m) => m.slot));
      for (let i = 0; i < 20; i++) {
        const slotIndex = gridStart + i;
        const m = bySlot.get(slotIndex);
        const cell = document.createElement('button');
        cell.type = 'button';
        cell.className = 'muun-slot';
        if (m) {
          cell.setAttribute('data-muun-slot', String(m.slot));
          cell.setAttribute('aria-selected', String(this.selectedSlot === m.slot));
          cell.title = `${m.name} (${m.evolved ? tx('evolved', 'đã tiến hóa') : `${tx('Lv', 'Cấp')} ${m.level}`})`;
          const nm = document.createElement('span');
          nm.className = 'muun-slot-name';
          nm.textContent = m.name;
          const lv = document.createElement('span');
          lv.className = 'muun-slot-lv';
          lv.textContent = m.evolved ? tx('Evo', 'TH') : `Lv.${m.level}`;
          cell.append(nm, lv);
          cell.addEventListener('click', () => { this.selectedSlot = m.slot; this.render(); });
        } else {
          cell.dataset.empty = 'true';
          cell.disabled = true;
          cell.setAttribute('aria-label', tx(`Empty slot ${i + 1}`, `Ô trống ${i + 1}`));
        }
        grid.append(cell);
      }
      bagWrap.append(grid);
      body.append(bagWrap);

      const selected = this.selectedSlot !== null ? bySlot.get(this.selectedSlot) : undefined;
      if (selected) {
        const detail = document.createElement('div');
        detail.className = 'hnmo-card';
        detail.setAttribute('data-muun-slot', String(selected.slot));
        const left = document.createElement('div');
        const title = document.createElement('strong');
        title.textContent = `${selected.name} (${selected.evolved ? tx('evolved', 'đã tiến hóa') : `${tx('level', 'cấp')} ${selected.level}`})`;
        left.append(title);
        const right = document.createElement('div');
        right.className = 'hnmo-row';
        if (selected.active) {
          const tag = document.createElement('span');
          tag.className = 'hnmo-muted';
          tag.textContent = tx('Active', 'Đang đồng hành');
          right.append(tag);
        } else {
          const canFeed = Boolean(s.active && !s.active.evolved && s.active.level < s.active.maxLevel && s.active.group === selected.group && s.active.number === selected.number);
          if (canFeed) right.append(this.button(tx('Feed (+1 lv)', 'Cho ăn (+1 cấp)'), () => this.send(MUUN_COMMAND.Feed, selected.slot), false));
          right.append(
            this.button(tx('Make active', 'Chọn đồng hành'), () => this.send(MUUN_COMMAND.Equip, selected.slot)),
            this.button(tx(`Convert (+${selected.energy})`, `Chuyển đổi (+${selected.energy})`), () => this.send(MUUN_COMMAND.Convert, selected.slot), (s.converters ?? 0) <= 0),
          );
        }
        detail.append(left, right);
        body.append(detail);
      }
      return;
    }

    for (const m of s.bag) {
      const card = document.createElement('div');
      card.className = 'hnmo-card';
      card.setAttribute('data-muun-slot', String(m.slot));
      const left = document.createElement('div');
      const title = document.createElement('strong');
      title.textContent = `${m.name} (${m.evolved ? tx('evolved', 'đã tiến hóa') : `${tx('level', 'cấp')} ${m.level}`})`;
      left.append(title);
      const right = document.createElement('div');
      right.className = 'hnmo-row';
      if (m.active) {
        const tag = document.createElement('span');
        tag.className = 'hnmo-muted';
        tag.textContent = tx('Active', 'Đang đồng hành');
        right.append(tag);
      } else {
        const canFeed = Boolean(s.active && !s.active.evolved && s.active.level < s.active.maxLevel && s.active.group === m.group && s.active.number === m.number);
        if (canFeed) {
          right.append(this.button(tx('Feed (+1 lv)', 'Cho ăn (+1 cấp)'), () => this.send(MUUN_COMMAND.Feed, m.slot), false));
        }
        right.append(
          this.button(tx('Make active', 'Chọn đồng hành'), () => this.send(MUUN_COMMAND.Equip, m.slot)),
          this.button(tx(`Convert (+${m.energy})`, `Chuyển đổi (+${m.energy})`), () => this.send(MUUN_COMMAND.Convert, m.slot), (s.converters ?? 0) <= 0),
        );
      }

      card.append(left, right);
      body.append(card);
    }
  }
}
