// The HNMO Arena window (an HNMO extra; Alt+A, 🏟 in the phone menu): battles across servers and seasons. From a home
// server it takes the player to the Arena, from the Arena back home. Travel is a one-time login ticket (F5 52 → F5 53):
// the page reloads with it and logs in on the other side, where the Arena's own characters play; nothing of the home
// character goes along. Which home server to come back to is kept in this browser tab (sessionStorage).

import { read, type PacketValues } from '../net/packets.js';
import { currentLanguage, onLanguageChange } from '../i18n.js';
import { createHnmoPanel, type HnmoPanel } from './hnmoPanel.js';
import { realmTexts, type RealmReason, type RealmView } from '../net/realmDiscovery.js';
import { loadingLine } from './serverAnswer.js';

/** The Arena's realm as the window sees it (net/realmDiscovery.ts through main.ts). */
export interface ArenaRealm {
  view(): RealmView;
  subscribe(listener: () => void): () => void;
  /** A UI is open: refresh now and every 10-15 s, on 'online' and 'focus'; returns the stop. */
  watch(): () => void;
  /** The Retry button. */
  retry(): void;
  /** Before travelling: fresh metadata (never a stale view) says the Arena is open, closed, or can't be told. */
  confirm(): Promise<'open' | 'closed' | RealmReason>;
}

/** What the server answers (F5 53). */
export interface ArenaTravelState {
  inArena: boolean;
  account: string;
  ticket: string;
  message?: string | null;
  /** In the Arena: the ranked 1v1 record, the queue and the leaderboards. */
  ranked?: ArenaRanked | null;
  /** In the Arena: the 5v5 team battle queue and the battle being fought. */
  team?: ArenaTeam | null;
  /** In the Arena: the battle royale's schedule, sign-up and the match being fought. */
  royale?: ArenaRoyale | null;
  /** In the Arena: the guild war's schedule, sign-up and the match being fought. */
  guildWar?: ArenaGuildWar | null;
  /** At home: the account's Arena points and the points shop. */
  shop?: ArenaShop | null;
}

/** An item of the Arena points shop. */
export interface ArenaShopEntry {
  index: number;
  Category: string;
  NameEn: string;
  NameVi: string;
  Price: number;
}

/** The account's Arena points and the shop's items. */
export interface ArenaShop {
  points: number;
  items: ArenaShopEntry[];
}

/** A row of the Arena's leaderboards. */
export interface ArenaRankRow {
  name: string;
  className: string;
  rating: number;
  wins: number;
  losses: number;
  weekWins: number;
  weekLosses: number;
}

/** The player's ranked 1v1 record and the Arena's leaderboards. */
export interface ArenaRanked {
  rating: number;
  wins: number;
  losses: number;
  weekWins: number;
  weekLosses: number;
  queued: boolean;
  inDuel: boolean;
  waiting: number;
  top: ArenaRankRow[];
  week: ArenaRankRow[];
}

/** A fighter of a team battle and their kills. */
export interface ArenaFighter {
  name: string;
  kills: number;
}

/** The 5v5 team battles: the queue, and the battle being fought (side 1 red, 2 blue, 0 not fighting). */
export interface ArenaTeam {
  queued: boolean;
  waiting: number;
  size: number;
  minSize: number;
  killsToWin: number;
  minutes: number;
  running: boolean;
  side: number;
  scoreA: number;
  scoreB: number;
  secondsLeft: number;
  ended: boolean;
  /** 1 red, -1 blue, 0 a draw (once ended). */
  winner: number;
  teamA?: ArenaFighter[] | null;
  teamB?: ArenaFighter[] | null;
}

/** The battle royale: the next start (Sydney), the sign-up, and the match (zone in tiles). */
export interface ArenaRoyale {
  times: string;
  next?: string | null;
  nextSydney?: string | null;
  secondsToStart: number;
  signupOpen: boolean;
  signedUp: boolean;
  signups: number;
  minPlayers: number;
  running: boolean;
  fighter: boolean;
  alive: boolean;
  kills: number;
  left: number;
  total: number;
  secondsLeft: number;
  zoneX: number;
  zoneY: number;
  zoneRadius: number;
  /** Where the zone closes in (known from the start). */
  finalX: number;
  finalY: number;
  ended: boolean;
  /** 1 wins; 0 while fighting or not a fighter. */
  place: number;
  winner?: string | null;
}

/** A capture point of the guild war: its tile, the side holding it (0 none) and the side taking it. */
export interface ArenaFlag {
  x: number;
  y: number;
  owner: number;
  taking: number;
  seconds: number;
}

/** The guild war: the schedule (Sydney), the sign-up, the match (side 1 red, 2 blue) and the week's champion. */
export interface ArenaGuildWar {
  days: string;
  times: string;
  nextSydney?: string | null;
  secondsToStart: number;
  signupOpen: boolean;
  signedUp: boolean;
  myGuild?: string | null;
  minMembers: number;
  guilds: { name: string; count: number }[];
  running: boolean;
  waiting: number;
  side: number;
  guildA?: string | null;
  guildB?: string | null;
  scoreA: number;
  scoreB: number;
  secondsLeft: number;
  flags?: ArenaFlag[] | null;
  captureSeconds: number;
  ended: boolean;
  /** 1 side 1, -1 side 2, 0 a draw (once ended). */
  winner: number;
  champion?: string | null;
}

/** The home server to come back to: its start screen column and server id. */
export interface ArenaHome {
  column: string;
  serverId: number;
}

const HOME_KEY = 'hnmo-arena-home';

type Send = (name: string, fields: PacketValues) => void;

/**
 * The values that change while the window is open (countdowns, live scores, the shrinking zone, how many wait in a
 * queue or signed up): written in place, not redrawn. Redrawing replaced the buttons under the pointer, so a click
 * made while someone else joined a queue was lost.
 */
const LIVE_FIELDS = new Set(['secondsToStart', 'secondsLeft', 'zoneX', 'zoneY', 'zoneRadius', 'seconds', 'scoreA', 'scoreB', 'waiting', 'signups']);

/** What decides whether the window is drawn again: the answer without its live values. */
export function renderKey(state: unknown): string {
  return JSON.stringify(state, (key, value: unknown) => (LIVE_FIELDS.has(key) ? undefined : value));
}

function tx(en: string, vi: string): string {
  return currentLanguage() === 'vi' ? vi : en;
}

/** The team battle's queue button, which shows how many wait while the player is queued. */
export function teamQueueText(team: ArenaTeam): string {
  return team.queued
    ? tx(`Leave the team queue (${team.waiting} waiting)`, `Rời hàng chờ đấu đội (${team.waiting} người chờ)`)
    : team.running
      ? tx('Queue for the next team battle', 'Xếp hàng trận đấu đội tiếp theo')
      : tx('Find a team battle', 'Tìm trận đấu đội');
}

/** The ranked 1v1 queue button. */
export function rankedQueueText(ranked: ArenaRanked): string {
  return ranked.inDuel
    ? tx('In a duel…', 'Đang đấu…')
    : ranked.queued
      ? tx(`Leave the queue (${ranked.waiting} waiting)`, `Rời hàng chờ (${ranked.waiting} người chờ)`)
      : tx('Find a 1v1 opponent', 'Tìm đối thủ 1v1');
}

/** The home server saved before going to the Arena, if any. */
export function savedArenaHome(): ArenaHome | null {
  try {
    const raw = sessionStorage.getItem(HOME_KEY);
    const value: unknown = raw ? JSON.parse(raw) : null;
    if (typeof value === 'object' && value !== null && typeof (value as ArenaHome).column === 'string' && typeof (value as ArenaHome).serverId === 'number') {
      return value as ArenaHome;
    }
  } catch {
    // no storage (private window): the server list is shown instead
  }
  return null;
}

function categoryName(category: string): string {
  switch (category.toLowerCase()) {
    case 'jewels': return tx('Jewels', 'Ngọc');
    case 'charms': return tx('Charms', 'Bùa');
    case 'tickets': return tx('Event tickets', 'Vé sự kiện');
    case 'cosmetic': case 'cosmetics': return tx('Cosmetics', 'Trang trí');
    case 'consumable': case 'consumables': return tx('Consumables', 'Vật phẩm tiêu hao');
    default: return tx('Other', 'Khác');
  }
}

const VI_SCHEDULE_DAYS: Record<string, string> = {
  sunday: 'Chủ Nhật', sun: 'Chủ Nhật',
  monday: 'Thứ Hai', mon: 'Thứ Hai',
  tuesday: 'Thứ Ba', tue: 'Thứ Ba',
  wednesday: 'Thứ Tư', wed: 'Thứ Tư',
  thursday: 'Thứ Năm', thu: 'Thứ Năm',
  friday: 'Thứ Sáu', fri: 'Thứ Sáu',
  saturday: 'Thứ Bảy', sat: 'Thứ Bảy',
  everyday: 'mỗi ngày', daily: 'mỗi ngày',
};

const VI_NUMERIC_DAYS: Record<string, string> = {
  '0': 'Chủ Nhật', '1': 'Thứ Hai', '2': 'Thứ Ba', '3': 'Thứ Tư',
  '4': 'Thứ Năm', '5': 'Thứ Sáu', '6': 'Thứ Bảy',
};

/** Translates English weekday schedules (e.g. "Sat, Sun", "Saturday", "Sat 20:00") for Vietnamese UI. */
function localizeScheduleDays(raw: string, allowNumeric = false): string {
  if (!raw || currentLanguage() !== 'vi') return raw;
  let out = raw.replace(/\bevery\s+day\b/gi, 'mỗi ngày').replace(
    /\b(sunday|sun|monday|mon|tuesday|tue|wednesday|wed|thursday|thu|friday|fri|saturday|sat|everyday|daily)\b/gi,
    (m) => VI_SCHEDULE_DAYS[m.toLowerCase()] ?? m,
  );
  if (allowNumeric) {
    out = out.replace(/\b([0-6])\b/g, (d) => VI_NUMERIC_DAYS[d] ?? d);
  }
  return out;
}

export class ArenaWindow {
  private readonly panel: HnmoPanel;
  private state: ArenaTravelState | null = null;
  private travelling = false;
  private stopRealm: (() => void) | null = null;
  /** Writes the realm's state into the drawn window (set while the 'Go to the Arena' part is shown). */
  private syncRealm: (() => void) | null = null;
  private refreshTimer: number | undefined;
  private battleTimer: number | undefined;
  private scoreboard: HTMLElement | null = null;
  /** The last answer drawn, so a refresh that changed nothing doesn't rebuild the buttons under the pointer. */
  private drawn = '';

  constructor(private readonly options: {
    send: Send;
    message: (text: string) => void;
    /** The Arena's discovery (the web server's seasons.json). */
    realm: ArenaRealm;
    /** The server being played, to come back to. */
    home: () => ArenaHome | null;
    /** The hero's tile, to tell whether it stands in the battle royale's safe zone. */
    heroCell?: () => { x: number; y: number } | null;
    /** Reloads into the other side with the ticket. */
    travel: (account: string, ticket: string, to: 'arena' | 'home') => void;
  }) {
    this.panel = createHnmoPanel('hnmo-arena-panel', tx('Arena', 'Đấu trường'));
    onLanguageChange(() => {
      this.panel.setTitle(tx('Arena', 'Đấu trường'));
      if (this.panel.isOpen()) { this.drawn = ''; this.render(); }
    });
  }

  isOpen(): boolean {
    return this.panel.isOpen();
  }

  open(): void {
    this.panel.setTitle(tx('Arena', 'Đấu trường'));
    this.panel.open();
    this.drawn = '';
    this.startWatching();
    this.render();
    this.options.send('HnmoArenaTravelRequest', { Action: 0, Index: 0 });
    // While open, the queue and the leaderboards stay current.
    window.clearInterval(this.refreshTimer);
    this.refreshTimer = window.setInterval(() => {
      if (!this.panel.isOpen()) { window.clearInterval(this.refreshTimer); return; }
      if (this.state?.inArena) this.options.send('HnmoArenaTravelRequest', { Action: 0, Index: 0 });
    }, 5000);
  }

  /** The discovery refreshes while the window is open, and the window follows it in place; closing stops both. */
  private startWatching(): void {
    this.stopWatching();
    const stopWatch = this.options.realm.watch();
    const unsubscribe = this.options.realm.subscribe(() => { if (this.panel.isOpen()) this.syncRealm?.(); });
    this.stopRealm = () => { stopWatch(); unsubscribe(); this.syncRealm = null; };
  }

  private stopWatching(): void {
    this.stopRealm?.();
    this.stopRealm = null;
  }

  close(): void {
    window.clearInterval(this.refreshTimer);
    this.stopWatching();
    this.panel.close();
  }

  toggle(): void {
    if (this.panel.isOpen()) this.close();
    else this.open();
  }

  /** F5 53. Returns whether the packet was this one. */
  handle(bytes: Uint8Array): boolean {
    if (bytes.length < 5 || bytes[0] !== 0xc2 || bytes[3] !== 0xf5 || bytes[4] !== 0x53) return false;
    const parsed = read('ServerToClient', 'HnmoArenaTravelState', bytes);
    const json = typeof parsed.Json === 'string' ? parsed.Json : '';
    try {
      const answer = JSON.parse(json) as ArenaTravelState | { open: true };
      // The Arena Herald (an NPC in the towns) opens the window, which then asks for the full state.
      if ('open' in answer) {
        if (!this.panel.isOpen()) this.open();
        return true;
      }
      this.state = answer;
    } catch {
      return true;
    }
    const state = this.state;
    if (state.message) this.options.message(state.message);
    if (state.ticket && this.travelling) {
      if (!state.inArena) {
        const home = this.options.home();
        try {
          if (home) sessionStorage.setItem(HOME_KEY, JSON.stringify(home));
        } catch {
          // no storage: coming back shows the server list
        }
      }
      this.options.travel(state.account, state.ticket, state.inArena ? 'home' : 'arena');
      return true;
    }
    this.travelling = false;
    this.updateScoreboard(state.team ?? null, state.royale ?? null, state.guildWar ?? null);
    // Countdowns and live scores change every second: they are updated in place, so the buttons under the pointer
    // stay the same elements (rebuilding them each second made them impossible to click while a match was planned).
    const key = renderKey(state);
    if (this.panel.isOpen() && key !== this.drawn) {
      this.drawn = key;
      this.render();
    } else if (this.panel.isOpen()) {
      this.updateLiveTexts(state);
    }
    return true;
  }

  /** Writes the countdowns and live scores into the drawn window. */
  private updateLiveTexts(state: ArenaTravelState): void {
    const body = this.panel.body;
    const set = (id: string, text: string | null) => {
      const element = body.querySelector<HTMLElement>(`#${id}`);
      if (element && text !== null && element.textContent !== text) element.textContent = text;
    };
    if (state.royale) set('arena-royale-status', this.royaleStatus(state.royale));
    if (state.guildWar) set('arena-guild-status', this.guildWarStatus(state.guildWar));
    if (state.team?.side) set('arena-team-score', this.scoreText(state.team));
    if (state.team) set(state.team.queued ? 'arena-team-leave' : 'arena-team-join', teamQueueText(state.team));
    if (state.ranked) set(state.ranked.queued ? 'arena-leave-queue' : 'arena-join-queue', rankedQueueText(state.ranked));
  }

  private render(): void {
    const body = this.panel.body;
    body.replaceChildren();
    const intro = document.createElement('p');
    intro.className = 'hnmo-muted';
    intro.textContent = tx(
      'Battles across servers and seasons. Everyone plays an arena character of their class with the same level, stats and gear; your own character and items stay at home.',
      'Đấu giữa các server và season. Mọi người dùng nhân vật đấu trường cùng class với cùng cấp, chỉ số và trang bị; nhân vật và đồ của bạn ở lại server nhà.',
    );
    body.append(intro);
    const state = this.state;
    if (!state) {
      const wait = document.createElement('p');
      wait.className = 'hnmo-muted';
      wait.textContent = tx('Loading…', 'Đang tải…');
      body.append(loadingLine(wait));
      return;
    }
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'hnmo-btn';
    button.id = state.inArena ? 'arena-leave' : 'arena-go';
    button.textContent = state.inArena ? tx('Leave the Arena', 'Rời Đấu trường') : tx('Go to the Arena', 'Tới Đấu trường');
    button.disabled = this.travelling;
    button.addEventListener('click', () => { void this.travel(); });
    if (!state.inArena) {
      const note = document.createElement('p');
      note.className = 'hnmo-muted';
      note.id = 'arena-closed';
      const retry = document.createElement('button');
      retry.type = 'button';
      retry.className = 'hnmo-btn';
      retry.id = 'arena-retry';
      retry.hidden = true;
      // The Arena's state, written in place (the button and Retry stay the same elements): checking, open, closed, or
      // unknown with the reason and a Retry. Nothing here ever reads "unknown" as "closed".
      const texts = realmTexts(currentLanguage() === 'vi');
      const sync = (): void => {
        const view = this.options.realm.view();
        const open = view.state === 'active' && !view.stale;
        button.disabled = !open || this.travelling;
        retry.hidden = !(view.state === 'unknown' || (view.state === 'active' && view.stale));
        let text = '';
        if (view.state === 'loading') text = texts.checking;
        else if (view.state === 'disabled') text = tx('The Arena isn\'t open right now.', 'Đấu trường hiện chưa mở.');
        else if (view.state === 'unknown') text = `${tx('Couldn\'t check the Arena.', 'Không kiểm tra được Đấu trường.')} ${texts.reason(view.reason)}`;
        else if (view.stale) text = `${texts.stale} ${texts.reason(view.reason)}`;
        if (note.textContent !== text) note.textContent = text;
        if (retry.hidden && document.activeElement === retry) button.focus({ preventScroll: true });
      };
      retry.textContent = texts.retry;
      retry.addEventListener('click', () => { this.options.realm.retry(); sync(); });
      this.syncRealm = sync;
      sync();
      body.append(button, note, retry);
      if (state.shop) this.renderShop(body, state.shop);
    } else {
      this.syncRealm = null;
      body.append(button);
      if (state.guildWar) this.renderGuildWar(body, state.guildWar);
      if (state.royale) this.renderRoyale(body, state.royale);
      if (state.team) this.renderTeam(body, state.team);
      if (state.ranked) this.renderRanked(body, state.ranked);
    }
  }

  private renderGuildWar(body: HTMLElement, war: ArenaGuildWar): void {
    const head = document.createElement('h3');
    head.className = 'hnmo-arena-head';
    head.textContent = tx('Guild war', 'Bang chiến');
    const rules = document.createElement('p');
    rules.className = 'hnmo-muted';
    const daysText = localizeScheduleDays(war.days, true);
    rules.textContent = tx(
      `Valley of Loren, ${daysText} at ${war.times} (server time). Members of a guild sign up; a guild needs ${war.minMembers} in the Arena at the start. A kill is a point; hold a flag alone for ${war.captureSeconds} s to take it, and every held flag keeps giving points. Winners +15 Arena points, others +4.`,
      `Thung lũng Loren, ${daysText} lúc ${war.times} (giờ server). Thành viên bang đăng ký; bang cần ${war.minMembers} người có mặt trong Đấu trường lúc bắt đầu. Hạ một người được một điểm; đứng một mình ở cờ ${war.captureSeconds} giây để chiếm, cờ đang giữ liên tục cho điểm. Bang thắng +15 điểm Đấu trường, bang thua +4.`,
    );
    body.append(head, rules);
    if (war.champion) {
      const champion = document.createElement('p');
      champion.id = 'arena-guild-champion';
      champion.textContent = tx(`Guild war champion of the week: ${war.champion}`, `Vô địch bang chiến tuần này: ${war.champion}`);
      body.append(champion);
    }
    const line = document.createElement('p');
    line.id = 'arena-guild-status';
    line.textContent = this.guildWarStatus(war);
    body.append(line);
    if (war.running) return;
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'hnmo-btn';
    button.id = war.signedUp ? 'arena-guild-leave' : 'arena-guild-join';
    button.disabled = !war.signupOpen && !war.signedUp;
    button.textContent = war.signedUp
      ? tx(`Cancel (fighting for ${war.myGuild ?? ''})`, `Huỷ (đang đăng ký cho ${war.myGuild ?? ''})`)
      : war.signupOpen ? tx('Fight for my guild', 'Chiến đấu cho bang của tôi') : tx('The sign-up is closed', 'Đăng ký đã đóng');
    button.addEventListener('click', () => {
      this.options.send('HnmoArenaTravelRequest', { Action: war.signedUp ? 10 : 9, Index: 0 });
    });
    body.append(button);
  }

  /** The guild war's status line: the match while it runs, else the next one and the sign-ups. */
  private guildWarStatus(war: ArenaGuildWar): string {
    if (war.running) return this.guildWarText(war);
    const minutes = Math.floor(war.secondsToStart / 60), seconds = war.secondsToStart % 60;
    const signed = war.guilds.map((g) => `${g.name} (${g.count})`).join(', ');
    const nextText = war.nextSydney ? localizeScheduleDays(war.nextSydney) : '';
    return war.waiting > 0
      ? tx(`${war.waiting} more match(es) to come.`, `Còn ${war.waiting} trận nữa.`)
      : nextText
        ? tx(`Next: ${nextText} server time (in ${minutes}:${String(seconds).padStart(2, '0')}). Signed up: ${signed || 'none yet'}.`,
          `Lần tới: ${nextText} giờ server (còn ${minutes}:${String(seconds).padStart(2, '0')}). Đã đăng ký: ${signed || 'chưa có'}.`)
        : tx('No guild war planned.', 'Chưa có lịch bang chiến.');
  }

  /** "Guild A 12 : 9 Guild B · flags A - B · 11:20 · you: red", then the result. */
  private guildWarText(war: ArenaGuildWar): string {
    const score = `${war.guildA ?? '?'} ${war.scoreA} : ${war.scoreB} ${war.guildB ?? '?'}`;
    if (war.ended) {
      const result = war.winner === 0 ? tx('Draw', 'Hoà')
        : !war.side ? tx(`${war.winner > 0 ? war.guildA : war.guildB} won`, `${war.winner > 0 ? war.guildA : war.guildB} thắng`)
          : (war.winner > 0) === (war.side === 1) ? tx('Victory', 'Thắng') : tx('Defeat', 'Thua');
      return `${result} · ${score}`;
    }
    const time = `${Math.floor(war.secondsLeft / 60)}:${String(war.secondsLeft % 60).padStart(2, '0')}`;
    // Flags and sides by guild name (a guild may well be called "Red" and fight on the blue side).
    const guild = (side: number) => (side === 1 ? war.guildA : war.guildB) ?? '?';
    const mark = (f: ArenaFlag) => (f.owner ? guild(f.owner) : '-') + (f.taking ? `>${guild(f.taking)} ${f.seconds}s` : '');
    const flags = (war.flags ?? []).map((f) => `(${f.x},${f.y}) ${mark(f)}`).join(' ');
    const me = war.side ? tx(` · you: ${guild(war.side)}`, ` · bạn: ${guild(war.side)}`) : '';
    return `${score} · ${tx('flags', 'cờ')} ${flags} · ${time}${me}`;
  }

  private renderRoyale(body: HTMLElement, royale: ArenaRoyale): void {
    const head = document.createElement('h3');
    head.className = 'hnmo-arena-head';
    head.textContent = tx('Battle royale', 'Đấu sinh tồn');
    const rules = document.createElement('p');
    rules.className = 'hnmo-muted';
    rules.textContent = tx(
      `Lorencia, every day at ${royale.times} (server time). One life, everyone against everyone; the safe zone shrinks and outside it (and in town) you lose health. The last one standing wins 20 Arena points, everyone else 2.`,
      `Lorencia, mỗi ngày lúc ${royale.times} (giờ server). Một mạng, ai cũng là đối thủ; vùng an toàn thu nhỏ dần, ra ngoài vùng (và trong thị trấn) sẽ mất máu. Người cuối cùng còn đứng được 20 điểm Đấu trường, những người khác 2.`,
    );
    body.append(head, rules);
    const line = document.createElement('p');
    line.id = 'arena-royale-status';
    line.textContent = this.royaleStatus(royale);
    body.append(line);
    if (royale.running) return;
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'hnmo-btn';
    button.id = royale.signedUp ? 'arena-royale-leave' : 'arena-royale-join';
    button.disabled = !royale.signupOpen && !royale.signedUp;
    button.textContent = royale.signedUp
      ? tx('Cancel my sign-up', 'Huỷ đăng ký')
      : royale.signupOpen ? tx('Sign up for the battle royale', 'Đăng ký đấu sinh tồn') : tx('The sign-up opens shortly before the start', 'Đăng ký mở ngay trước giờ đấu');
    button.addEventListener('click', () => {
      this.options.send('HnmoArenaTravelRequest', { Action: royale.signedUp ? 8 : 7, Index: 0 });
    });
    body.append(button);
  }

  /** The battle royale's status line: the match while it runs, else the next one and the sign-ups. */
  private royaleStatus(royale: ArenaRoyale): string {
    if (royale.running) return this.royaleText(royale);
    const minutes = Math.floor(royale.secondsToStart / 60), seconds = royale.secondsToStart % 60;
    const wait = `${minutes}:${String(seconds).padStart(2, '0')}`;
    const nextText = royale.nextSydney ? localizeScheduleDays(royale.nextSydney) : '';
    return nextText
      ? tx(`Next match: ${nextText} server time (in ${wait}). Signed up: ${royale.signups} (at least ${royale.minPlayers}).`,
        `Trận tiếp theo: ${nextText} giờ server (còn ${wait}). Đã đăng ký: ${royale.signups} (tối thiểu ${royale.minPlayers}).`)
      : tx('No match planned.', 'Chưa có lịch đấu.');
  }

  /** "5 left · zone (60, 200) r 40 → (52, 210) · 7:12 · you are in the zone", the end's place and winner. */
  private royaleText(royale: ArenaRoyale): string {
    if (royale.ended) {
      const result = royale.place === 1 ? tx('You won!', 'Bạn thắng!')
        : royale.place ? tx(`Place ${royale.place} of ${royale.total}`, `Hạng ${royale.place}/${royale.total}`) : '';
      return `${result} ${tx('Winner', 'Người thắng')}: ${royale.winner ?? '-'}`.trim();
    }
    const time = `${Math.floor(royale.secondsLeft / 60)}:${String(royale.secondsLeft % 60).padStart(2, '0')}`;
    const cell = this.options.heroCell?.() ?? null;
    const inside = cell ? Math.hypot(cell.x - royale.zoneX, cell.y - royale.zoneY) <= royale.zoneRadius : true;
    const me = !royale.fighter ? '' : !royale.alive ? tx(' · you are out', ' · bạn đã bị loại')
      : inside ? tx(' · you are in the zone', ' · bạn trong vùng an toàn') : tx(' · OUTSIDE THE ZONE', ' · NGOÀI VÙNG AN TOÀN');
    return `${tx(`${royale.left} left`, `Còn ${royale.left}`)} · ${tx('zone', 'vùng')} (${royale.zoneX}, ${royale.zoneY}) r ${royale.zoneRadius} → (${royale.finalX}, ${royale.finalY}) · ${time}${me}`;
  }

  private renderTeam(body: HTMLElement, team: ArenaTeam): void {
    const head = document.createElement('h3');
    head.className = 'hnmo-arena-head';
    // While a battle runs, its own size (a 3v3 when fewer came); otherwise the full size the queue looks for.
    const n = team.running && team.teamA?.length ? team.teamA.length : team.size;
    head.textContent = tx(`Team battle ${n}v${n}`, `Đấu đội ${n}v${n}`);
    const rules = document.createElement('p');
    rules.className = 'hnmo-muted';
    rules.textContent = tx(
      `Valley of Loren: the most kills in ${team.minutes} minutes, or ${team.killsToWin} kills first, wins. Queue alone or as a party (the leader queues it). After a minute of waiting a ${team.minSize}v${team.minSize} may start.`,
      `Thung lũng Loren: đội hạ nhiều hơn trong ${team.minutes} phút, hoặc đủ ${team.killsToWin} mạng trước, sẽ thắng. Xếp hàng một mình hoặc cả nhóm (trưởng nhóm xếp). Chờ quá một phút có thể đấu ${team.minSize}v${team.minSize}.`,
    );
    body.append(head, rules);
    if (team.side) {
      const score = document.createElement('p');
      score.id = 'arena-team-score';
      score.textContent = this.scoreText(team);
      body.append(score);
      const sides: [string, ArenaFighter[] | null | undefined][] = [[tx('Red', 'Đỏ'), team.teamA], [tx('Blue', 'Xanh'), team.teamB]];
      for (const [name, fighters] of sides) {
        const p = document.createElement('p');
        p.className = 'hnmo-muted';
        p.textContent = `${name}: ${(fighters ?? []).map((f) => `${f.name} (${f.kills})`).join(', ')}`;
        body.append(p);
      }
      return;
    }
    const queue = document.createElement('button');
    queue.type = 'button';
    queue.className = 'hnmo-btn';
    queue.id = team.queued ? 'arena-team-leave' : 'arena-team-join';
    queue.textContent = teamQueueText(team);
    queue.addEventListener('click', () => {
      this.options.send('HnmoArenaTravelRequest', { Action: team.queued ? 6 : 5, Index: 0 });
    });
    body.append(queue);
    if (team.running) {
      const busy = document.createElement('p');
      busy.className = 'hnmo-muted';
      busy.textContent = tx(`A battle is being fought (${team.scoreA} : ${team.scoreB}).`, `Đang có trận đấu (${team.scoreA} : ${team.scoreB}).`);
      body.append(busy);
    }
  }

  private scoreText(team: ArenaTeam): string {
    const time = `${Math.floor(team.secondsLeft / 60)}:${String(team.secondsLeft % 60).padStart(2, '0')}`;
    const mine = team.side === 1 ? tx('you: Red', 'bạn: Đỏ') : tx('you: Blue', 'bạn: Xanh');
    if (team.ended) {
      const result = team.winner === 0 ? tx('Draw', 'Hoà')
        : (team.winner === 1) === (team.side === 1) ? tx('Victory', 'Thắng') : tx('Defeat', 'Thua');
      return `${result} · ${tx('Red', 'Đỏ')} ${team.scoreA} : ${team.scoreB} ${tx('Blue', 'Xanh')}`;
    }
    return `${tx('Red', 'Đỏ')} ${team.scoreA} : ${team.scoreB} ${tx('Blue', 'Xanh')} · ${time} · ${mine}`;
  }

  /**
   * While the player waits for or fights a team battle, the state is asked for every 2 s (also with the window closed),
   * and while they fight a small score bar stays on screen.
   */
  private updateScoreboard(team: ArenaTeam | null, royale: ArenaRoyale | null = null, war: ArenaGuildWar | null = null): void {
    const inRoyale = !!royale && royale.running && royale.fighter;
    const inWar = !!war && war.running && war.side !== 0;
    const fighting = (!!team && team.running && team.side !== 0) || inRoyale || inWar;
    const watching = fighting || !!team?.queued || !!royale?.signedUp || !!war?.signedUp || (!!war && war.waiting > 0);
    if (!watching) {
      window.clearInterval(this.battleTimer);
      this.battleTimer = undefined;
    }
    if (!fighting) {
      this.scoreboard?.remove();
      this.scoreboard = null;
      if (!watching) return;
    }
    if (fighting) {
      if (!this.scoreboard) this.scoreboard = this.createScoreboard();
      const text = inWar && war ? this.guildWarText(war) : inRoyale && royale ? this.royaleText(royale) : team ? this.scoreText(team) : '';
      this.scoreboard.textContent = text;
      this.scoreboard.classList.toggle('arena-outside', inRoyale && text.includes(tx('OUTSIDE', 'NGOÀI')));
      this.scoreboard.classList.toggle('hnmo-err', this.scoreboard.classList.contains('arena-outside'));
    }
    if (this.battleTimer === undefined) {
      this.battleTimer = window.setInterval(() => {
        this.options.send('HnmoArenaTravelRequest', { Action: 0, Index: 0 });
      }, 2000);
    }
  }

  private createScoreboard(): HTMLElement {
    const bar = document.createElement('div');
    bar.id = 'arena-scoreboard';
    bar.className = 'hnmo-box hnmo-scoreboard';
    bar.setAttribute('role', 'status');
    bar.style.cssText = 'position:fixed;top:8px;left:50%;transform:translateX(-50%);z-index:30;padding:4px 12px;max-width:calc(100vw - 16px);box-sizing:border-box;pointer-events:none;text-align:center;white-space:normal;overflow-wrap:anywhere';
    document.body.append(bar);
    return bar;
  }

  private renderRanked(body: HTMLElement, ranked: ArenaRanked): void {
    const head = document.createElement('h3');
    head.className = 'hnmo-arena-head';
    head.textContent = tx('Ranked 1v1 (best of 3)', 'Đấu xếp hạng 1v1 (thắng 2 trong 3)');
    const me = document.createElement('p');
    me.id = 'arena-rating';
    me.textContent = tx(
      `Rating ${ranked.rating} · ${ranked.wins} wins, ${ranked.losses} losses · this week ${ranked.weekWins} / ${ranked.weekLosses}`,
      `Điểm ${ranked.rating} · thắng ${ranked.wins}, thua ${ranked.losses} · tuần này ${ranked.weekWins} / ${ranked.weekLosses}`,
    );
    const queue = document.createElement('button');
    queue.type = 'button';
    queue.className = 'hnmo-btn';
    queue.id = ranked.queued ? 'arena-leave-queue' : 'arena-join-queue';
    queue.disabled = ranked.inDuel;
    queue.textContent = rankedQueueText(ranked);
    queue.addEventListener('click', () => {
      this.options.send('HnmoArenaTravelRequest', { Action: ranked.queued ? 3 : 2, Index: 0 });
    });
    body.append(head, me, queue);
    const list = (title: string, rows: ArenaRankRow[], week: boolean): void => {
      const caption = document.createElement('p');
      caption.className = 'hnmo-muted';
      caption.textContent = title;
      body.append(caption);
      if (!rows.length) return;
      const ol = document.createElement('ol');
      ol.className = 'hnmo-arena-top';
      for (const row of rows.slice(0, 10)) {
        const li = document.createElement('li');
        li.textContent = `${row.name} (${row.className}) · ${row.rating} · ${week ? `${row.weekWins}/${row.weekLosses}` : `${row.wins}/${row.losses}`}`;
        ol.append(li);
      }
      body.append(ol);
    };
    list(tx('This week (server time, from Monday)', 'Tuần này (giờ server, từ thứ Hai)'), ranked.week, true);
    list(tx('All time', 'Mọi thời điểm'), ranked.top, false);
  }

  private renderShop(body: HTMLElement, shop: ArenaShop): void {
    const head = document.createElement('h3');
    head.className = 'hnmo-arena-head';
    head.textContent = tx('Arena points shop', 'Cửa hàng điểm Đấu trường');
    const points = document.createElement('p');
    points.id = 'arena-points';
    points.textContent = tx(
      `You have ${shop.points} Arena points (ranked 1v1: win 5, loss 2; team battle: win 8, loss 3; battle royale: winner 20, others 2; up to 100 a day).`,
      `Bạn có ${shop.points} điểm Đấu trường (xếp hạng 1v1: thắng 5, thua 2; đấu đội: thắng 8, thua 3; sinh tồn: người thắng 20, còn lại 2; tối đa 100 mỗi ngày).`,
    );
    body.append(head, points);
    const categories = [...new Set(shop.items.map((i) => i.Category))];
    for (const category of categories) {
      const caption = document.createElement('p');
      caption.className = 'hnmo-muted';
      caption.textContent = categoryName(category);
      const ul = document.createElement('ul');
      ul.className = 'hnmo-arena-shop';
      for (const item of shop.items.filter((i) => i.Category === category)) {
        const li = document.createElement('li');
        li.style.display = 'flex';
        li.style.flexWrap = 'wrap';
        li.style.alignItems = 'center';
        li.style.justifyContent = 'space-between';
        li.style.gap = '4px 8px';
        const name = document.createElement('span');
        name.style.flex = '1 1 140px';
        name.style.minWidth = '0';
        name.textContent = `${tx(item.NameEn, item.NameVi || item.NameEn)} · ${item.Price} ${tx('points', 'điểm')}`;
        const buy = document.createElement('button');
        buy.type = 'button';
        buy.className = 'hnmo-btn';
        buy.dataset.index = String(item.index);
        buy.textContent = tx('Buy', 'Mua');
        buy.disabled = shop.points < item.Price;
        buy.addEventListener('click', () => {
          buy.disabled = true;
          this.options.send('HnmoArenaTravelRequest', { Action: 4, Index: item.index });
        });
        li.append(name, buy);
        ul.append(li);
      }
      body.append(caption, ul);
    }
  }

  private async travel(): Promise<void> {
    if (this.travelling || !this.state) return;
    // The click is taken once: the guard is set before anything is awaited, so a double click can't send twice.
    this.travelling = true;
    if (!this.state.inArena) {
      this.render();
      let answer: 'open' | 'closed' | RealmReason;
      try {
        answer = await this.options.realm.confirm();
      } catch {
        answer = { kind: 'network' };
      }
      if (answer !== 'open') {
        // Closed or not confirmable: nothing is sent, and the window says why (a Retry stays).
        this.travelling = false;
        if (this.panel.isOpen()) { this.drawn = ''; this.render(); }
        this.options.message(answer === 'closed'
          ? tx('The Arena isn\'t open right now.', 'Đấu trường hiện chưa mở.')
          : `${tx('Couldn\'t confirm that the Arena is open.', 'Không xác nhận được Đấu trường đang mở.')} ${realmTexts(currentLanguage() === 'vi').reason(answer)}`);
        return;
      }
    } else {
      this.render();
    }
    this.options.send('HnmoArenaTravelRequest', { Action: 1, Index: 0 });
  }
}
