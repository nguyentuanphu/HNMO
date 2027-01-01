import { currentLanguage, onLanguageChange } from '../i18n.js';
import { currentSeason } from '../dataRoot.js';
import { gameArtStyle, gameButtonLook } from './gameArt.js';
import { resolveWindowLookSeason, SHARED_WINDOW_ART } from './windowLook.js';
import { isTyping } from '../game/windowKeys.js';
import {
  buildLiveDropGuide,
  type LiveDropEntry,
  type UxLocale,
} from './uxTransmogDropAndClassic15.js';

interface LocalizedText {
  en?: string | null;
  vi?: string | null;
}

interface ApiDropSource {
  map?: LocalizedText | null;
  monster?: LocalizedText | null;
  level?: number | null;
  monsterPool?: boolean;
  mapPool?: boolean;
}

interface ApiWorldPool {
  name?: LocalizedText | null;
  minimumMonsterLevel?: number | null;
  maximumMonsterLevel?: number | null;
}

interface ApiFoundBox {
  name?: LocalizedText | null;
  level?: number | null;
}

interface ApiItemDetail {
  number?: number;
  name?: LocalizedText | null;
  dropsFromMonsters?: boolean;
  minimumMonsterLevel?: number | null;
  maximumDropLevel?: number | null;
  sources?: ApiDropSource[] | null;
  worldPools?: ApiWorldPool[] | null;
  foundInBoxes?: ApiFoundBox[] | null;
}

interface ApiItemSummary {
  number?: number;
  name?: LocalizedText | null;
}

export interface ApiItemGuideResponse {
  enabled?: boolean;
  serverId?: number;
  servers?: { id?: number; name?: string | null }[];
  guide?: {
    groups?: number[];
    group?: number | null;
    items?: ApiItemSummary[];
    item?: ApiItemDetail | null;
  } | null;
}

function pickLocaleText(value: LocalizedText | string | null | undefined, locale: UxLocale): string {
  if (!value) return '';
  if (typeof value === 'string') return value.trim();
  const primary = locale === 'vi' ? value.vi : value.en;
  const fallback = locale === 'vi' ? value.en : value.vi;
  return (primary ?? fallback ?? '').trim();
}

function currentLocale(): UxLocale {
  return currentLanguage().toLowerCase().startsWith('vi') ? 'vi' : 'en';
}

/**
 * Converts a live `/api/website/item-guide` response into `LiveDropEntry[]` for `buildLiveDropGuide`.
 * Returns `[]` whenever `enabled !== true` or `guide?.item` is missing.
 */
export function liveDropEntriesFromApi(
  payload: ApiItemGuideResponse | null | undefined,
  group: number,
  locale: UxLocale,
): LiveDropEntry[] {
  if (!payload || payload.enabled !== true || !payload.guide?.item) {
    return [];
  }
  const item = payload.guide.item;
  const itemId = `${group}:${item.number ?? 0}`;
  const itemName = pickLocaleText(item.name, locale) || itemId;
  const entries: LiveDropEntry[] = [];

  for (const src of item.sources ?? []) {
    const mapName = pickLocaleText(src.map, locale) || (locale === 'vi' ? 'Bản đồ' : 'Map');
    const monsterName = pickLocaleText(src.monster, locale) || (locale === 'vi' ? 'Quái vật' : 'Monster');
    const lvl = typeof src.level === 'number' && Number.isFinite(src.level) ? ` (Lv ${src.level})` : '';
    entries.push({
      itemId,
      itemName,
      sourceMap: mapName,
      sourceMonsterOrEvent: `${monsterName}${lvl}`,
      dropRateText: src.monsterPool ? (locale === 'vi' ? 'Rơi từ quái' : 'Monster drop') : (locale === 'vi' ? 'Rơi theo bản đồ' : 'Map pool'),
      isActive: true,
    });
  }

  for (const pool of item.worldPools ?? []) {
    const poolName = pickLocaleText(pool.name, locale) || (locale === 'vi' ? 'Rơi toàn thế giới' : 'World drop');
    const minL = typeof pool.minimumMonsterLevel === 'number' ? pool.minimumMonsterLevel : 0;
    const maxL = typeof pool.maximumMonsterLevel === 'number' ? pool.maximumMonsterLevel : 0;
    const range = maxL > 0 ? `Lv ${minL}-${maxL}` : `Lv ${minL}+`;
    entries.push({
      itemId,
      itemName,
      sourceMap: locale === 'vi' ? 'Toàn bản đồ' : 'All active maps',
      sourceMonsterOrEvent: poolName,
      dropRateText: range,
      isActive: true,
    });
  }

  for (const box of item.foundInBoxes ?? []) {
    const boxName = pickLocaleText(box.name, locale) || (locale === 'vi' ? 'Hộp thưởng' : 'Reward box');
    const lvl = typeof box.level === 'number' && box.level > 0 ? ` +${box.level}` : '';
    entries.push({
      itemId,
      itemName,
      sourceMap: locale === 'vi' ? 'Hộp / Sự kiện' : 'Box / Event',
      sourceMonsterOrEvent: `${boxName}${lvl}`,
      dropRateText: locale === 'vi' ? 'Mở hộp' : 'Box drop',
      isActive: true,
    });
  }

  return entries;
}

/**
 * Picks the running server ID matching the current realm/season name when multiple servers exist.
 */
export function matchRealmServerId(
  servers: readonly { id?: number; name?: string | null }[] | undefined,
  realmLabel: string | null | undefined,
): number | undefined {
  if (!Array.isArray(servers) || servers.length === 0) return undefined;
  const needle = (realmLabel ?? '').trim().toLowerCase();
  if (needle) {
    const hit = servers.find((s) => (s.name ?? '').toLowerCase().includes(needle));
    if (hit && typeof hit.id === 'number') return hit.id;
  }
  return typeof servers[0]?.id === 'number' ? servers[0].id : undefined;
}

export interface DropGuideOptions {
  parent?: HTMLElement;
  realmLabel?: () => string | null;
  fetcher?: (url: string) => Promise<ApiItemGuideResponse | null>;
}

async function defaultFetch(url: string): Promise<ApiItemGuideResponse | null> {
  try {
    const res = await fetch(url, { cache: 'no-store' });
    if (!res.ok) return null;
    return (await res.json()) as ApiItemGuideResponse;
  } catch {
    return null;
  }
}

const STYLE_ID = 'hnmo-drop-guide-style';

function ensureDropGuideStyles(): void {
  if (typeof document === 'undefined' || typeof document.getElementById !== 'function' || !document.head) return;
  if (document.getElementById(STYLE_ID)) return;
  const style = document.createElement('style');
  style.id = STYLE_ID;
  style.textContent = `
    .hnmo-panel[data-dg-panel="1"] {
      position: fixed;
      right: 20px;
      top: 64px;
      width: 340px;
      max-width: calc(100vw - 24px);
      max-height: min(76dvh, 520px);
      display: none;
      flex-direction: column;
      gap: 8px;
      padding: 14px 20px 18px 20px;
      z-index: 68;
      color: #e8dfc4;
      font-family: inherit;
      font-size: 12px;
      box-sizing: border-box;
      background-size: 100% 100%;
      background-repeat: no-repeat;
    }
    .hnmo-panel[data-dg-panel="1"]::before {
      content: '';
      position: absolute;
      inset: 22px 12px 10px 12px;
      border-radius: 3px;
      background: radial-gradient(120% 70% at 50% 42%, rgba(0, 0, 0, 0), rgba(0, 0, 0, 0.62)), linear-gradient(180deg, #1b2024 0%, #101417 100%);
      box-shadow: 0 6px 24px rgba(0, 0, 0, 0.78);
      z-index: -1;
      pointer-events: none;
    }
    .hnmo-dg-header {
      position: relative;
      display: flex;
      align-items: center;
      justify-content: center;
      min-height: 34px;
      padding: 4px 44px;
      background-size: 100% 100%;
      background-repeat: no-repeat;
      box-sizing: border-box;
    }
    .hnmo-dg-title {
      font-weight: 700;
      font-size: 13px;
      color: #f3e0b8;
      text-align: center;
      text-shadow: 0 1px 2px #000;
    }
    .hnmo-dg-close {
      position: absolute;
      right: 6px;
      top: 50%;
      transform: translateY(-50%);
      padding: 2px 8px;
      min-width: 26px;
      cursor: pointer;
    }
    .hnmo-dg-list {
      overflow-y: auto;
      max-height: 48vh;
      display: flex;
      flex-direction: column;
      gap: 6px;
    }
    @media (max-width: 720px), (max-height: 450px) {
      .hnmo-panel[data-dg-panel="1"] {
        top: 10px;
        right: 10px;
        max-height: calc(100dvh - 20px);
        padding: 12px 20px 14px 20px;
        gap: 6px;
      }
      .hnmo-dg-list {
        max-height: calc(100dvh - 130px);
      }
    }
  `;
  document.head.appendChild(style);
}

/**
 * Season-styled "Where does it drop" window backed by live `/api/website/item-guide`.
 * Renders nothing at all when the host disables Item Guide (`enabled !== true`).
 */
export class DropGuideWindow {
  readonly panel: HTMLDivElement;
  private readonly parent: HTMLElement;
  private readonly realmLabel: () => string | null;
  private readonly fetcher: (url: string) => Promise<ApiItemGuideResponse | null>;
  private readonly headerEl: HTMLDivElement;
  private readonly titleEl: HTMLDivElement;
  private readonly searchInput: HTMLInputElement;
  private readonly listEl: HTMLDivElement;
  private readonly closeBtn: HTMLButtonElement;
  private currentEntries: LiveDropEntry[] = [];
  private isOpenState = false;
  private enabledState: boolean | null = null;
  private activeServerId: number | undefined;
  private activeGroup = 0;
  private activeNumber: number | undefined;
  private unsubLang: (() => void) | null = null;

  constructor(options: DropGuideOptions = {}) {
    this.parent = options.parent ?? document.body;
    this.realmLabel = options.realmLabel ?? (() => null);
    this.fetcher = options.fetcher ?? defaultFetch;

    ensureDropGuideStyles();
    this.panel = document.createElement('div');
    this.panel.className = 'hnmo-panel';
    this.panel.setAttribute?.('data-dg-panel', '1');
    const artStyle = gameArtStyle(gameButtonLook('.hnmo-btn'));
    this.panel.appendChild(artStyle);

    this.headerEl = document.createElement('div');
    this.headerEl.className = 'hnmo-dg-header';
    this.titleEl = document.createElement('div');
    this.titleEl.className = 'hnmo-dg-title';

    this.closeBtn = document.createElement('button');
    this.closeBtn.type = 'button';
    this.closeBtn.className = 'hnmo-btn hnmo-dg-close';
    this.closeBtn.textContent = '×';
    this.closeBtn.addEventListener('click', () => this.close());
    this.headerEl.append(this.titleEl, this.closeBtn);

    this.searchInput = document.createElement('input');
    this.searchInput.type = 'search';
    this.searchInput.className = 'hnmo-input';
    this.searchInput.style.cssText = 'width:100%;padding:5px 8px;box-sizing:border-box;color:#f3ecd6;background:rgba(8,10,14,0.85);border:1px solid rgba(255,255,255,0.18);';
    this.searchInput.addEventListener('input', () => this.renderList());
    this.searchInput.addEventListener('keydown', (e) => {
      if (e.key === 'Escape') {
        e.stopPropagation();
        this.close();
      }
    });

    this.listEl = document.createElement('div');
    this.listEl.className = 'hnmo-dg-list';

    this.panel.append(this.headerEl, this.searchInput, this.listEl);
    this.unsubLang = onLanguageChange(() => {
      this.syncTexts();
      if (this.isOpenState && this.activeNumber !== undefined) {
        void this.openForItem(this.activeGroup, this.activeNumber);
      } else {
        this.renderList();
      }
    });
    this.syncTexts();
  }

  get isOpen(): boolean {
    return this.isOpenState;
  }

  get isEnabled(): boolean {
    return this.enabledState === true;
  }

  private syncTexts(): void {
    const vi = currentLocale() === 'vi';
    const lookSeason = resolveWindowLookSeason(currentSeason());
    const art = SHARED_WINDOW_ART[lookSeason];
    if (this.panel.dataset) this.panel.dataset.seasonLook = lookSeason;
    this.panel.style.backgroundImage = `url("${art.frame}")`;
    this.headerEl.style.backgroundImage = `url("${art.header}")`;
    this.titleEl.textContent = vi ? 'Nguồn rơi vật phẩm' : 'Where Does It Drop';
    this.searchInput.placeholder = vi ? 'Lọc bản đồ hoặc quái vật...' : 'Filter map or monster...';
  }

  async checkEnabled(): Promise<boolean> {
    const probe = await this.fetcher('/api/website/item-guide');
    if (!probe || probe.enabled !== true) {
      this.enabledState = false;
      this.close();
      return false;
    }
    this.enabledState = true;
    this.activeServerId = matchRealmServerId(probe.servers, this.realmLabel()) ?? probe.serverId;
    return true;
  }

  async openForItem(group: number, number: number, initialQuery = ''): Promise<boolean> {
    const serverParam = this.activeServerId !== undefined ? `serverId=${encodeURIComponent(this.activeServerId)}&` : '';
    const payload = await this.fetcher(
      `/api/website/item-guide?${serverParam}group=${encodeURIComponent(group)}&number=${encodeURIComponent(number)}`,
    );
    if (!payload || payload.enabled !== true) {
      this.enabledState = false;
      this.currentEntries = [];
      this.close();
      return false;
    }

    const matchedServer = matchRealmServerId(payload.servers, this.realmLabel());
    if (matchedServer !== undefined && matchedServer !== payload.serverId) {
      this.activeServerId = matchedServer;
      const realmPayload = await this.fetcher(
        `/api/website/item-guide?serverId=${encodeURIComponent(matchedServer)}&group=${encodeURIComponent(group)}&number=${encodeURIComponent(number)}`,
      );
      if (!realmPayload || realmPayload.enabled !== true) {
        this.enabledState = false;
        this.currentEntries = [];
        this.close();
        return false;
      }
      this.enabledState = true;
      this.activeGroup = group;
      this.activeNumber = number;
      this.currentEntries = liveDropEntriesFromApi(realmPayload, group, currentLocale());
    } else {
      this.enabledState = true;
      this.activeServerId = payload.serverId;
      this.activeGroup = group;
      this.activeNumber = number;
      this.currentEntries = liveDropEntriesFromApi(payload, group, currentLocale());
    }

    if (initialQuery) this.searchInput.value = initialQuery;
    if (!this.panel.parentElement) this.parent.appendChild(this.panel);
    this.panel.style.display = 'flex';
    this.isOpenState = true;
    this.syncTexts();
    this.renderList();
    return true;
  }

  close(): void {
    this.isOpenState = false;
    this.panel.style.display = 'none';
  }

  dispose(): void {
    this.close();
    this.panel.remove();
    this.unsubLang?.();
    this.unsubLang = null;
  }

  private renderList(): void {
    this.listEl.replaceChildren();
    const view = buildLiveDropGuide(this.currentEntries, this.searchInput.value, currentLocale());
    if (view.entries.length === 0) {
      const empty = document.createElement('div');
      empty.style.cssText = 'color:#b5ab8f;padding:6px 2px;';
      empty.textContent = view.emptyMessage ?? '';
      this.listEl.appendChild(empty);
      return;
    }

    for (const entry of view.entries) {
      const row = document.createElement('div');
      row.style.cssText = 'padding:4px 2px;display:flex;flex-direction:column;gap:2px;';
      const top = document.createElement('div');
      top.style.cssText = 'color:#f5d57a;font-weight:600;';
      top.textContent = `${entry.sourceMap} — ${entry.sourceMonsterOrEvent}`;
      const sub = document.createElement('div');
      sub.style.cssText = 'color:#cfc6ad;font-size:11px;';
      sub.textContent = `${entry.itemName} · ${entry.dropRateText}`;
      row.append(top, sub);
      this.listEl.appendChild(row);
    }
  }
}

export function shouldIgnoreDropGuideShortcut(event: KeyboardEvent): boolean {
  return isTyping(event);
}
