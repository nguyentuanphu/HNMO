import { currentLanguage, onLanguageChange } from './i18n.js';
import {
  buildItemTrailView,
  ITEM_TRAIL_CLOSE_MIN_PX,
  sanitizeItemTrailQuery,
  type ItemTrailEntry,
  type ItemTrailEventType,
  type ItemTrailLocale,
} from './itemTrailView.js';
import { parseLaunchSeason, type LaunchSeasonKey } from './launchSeason.js';

export interface PublicItemTrailApiResponse {
  schemaVersion?: number;
  realm?: string;
  maskedNames?: boolean;
  page?: number;
  limit?: number;
  total?: number;
  items?: ItemTrailEntry[];
}

const REALM_LABELS: Readonly<Record<LaunchSeasonKey, { en: string; vi: string }>> = {
  s6: { en: 'Season 6.3', vi: 'Season 6.3' },
  s9: { en: 'Season 9', vi: 'Season 9' },
  arena: { en: 'Arena', vi: 'Đấu Trường (Arena)' },
  classic: { en: 'Classic 0.97d', vi: 'Classic 0.97d' },
};

const ALL_REALMS: readonly LaunchSeasonKey[] = ['s6', 's9', 'arena', 'classic'];

function currentTrailLocale(): ItemTrailLocale {
  return currentLanguage().toLowerCase().startsWith('vi') ? 'vi' : 'en';
}

function resolveInitialRealm(): LaunchSeasonKey {
  if (typeof window === 'undefined') return 's6';
  const params = new URLSearchParams(window.location.search);
  return parseLaunchSeason(params.get('realm')) ?? parseLaunchSeason(params.get('season')) ?? 's6';
}

export interface PublicItemTrailControllerOptions {
  section: HTMLElement;
  fetcher?: (url: string) => Promise<{ ok: boolean; status: number; json: () => Promise<unknown> }>;
  initialRealm?: LaunchSeasonKey;
}

export class PublicItemTrailController {
  private readonly section: HTMLElement;
  private readonly fetcher: (url: string) => Promise<{ ok: boolean; status: number; json: () => Promise<unknown> }>;
  private realm: LaunchSeasonKey;
  private eventFilter: ItemTrailEventType | 'all' = 'all';
  private itemQuery = '';
  private characterQuery = '';
  private maskedNames = false;
  private hostEnabled = false;
  private items: ItemTrailEntry[] = [];
  private selectedIndex: number | null = null;
  private unsubLang: (() => void) | null = null;

  private headingEl!: HTMLHeadingElement;
  private realmSelect!: HTMLSelectElement;
  private itemInput!: HTMLInputElement;
  private charInput!: HTMLInputElement;
  private pillsEl!: HTMLDivElement;
  private listEl!: HTMLUListElement;
  private emptyEl!: HTMLParagraphElement;
  private previewEl!: HTMLDivElement;

  constructor(options: PublicItemTrailControllerOptions) {
    this.section = options.section;
    this.fetcher = options.fetcher ?? ((url) => fetch(url, { cache: 'no-store' }));
    this.realm = options.initialRealm ?? resolveInitialRealm();
    this.buildDom();
    this.unsubLang = onLanguageChange(() => this.render());
  }

  private buildDom(): void {
    this.section.replaceChildren();
    this.section.hidden = true;

    this.headingEl = document.createElement('h2');
    const controls = document.createElement('div');
    controls.className = 'trail-controls';

    this.realmSelect = document.createElement('select');
    this.realmSelect.id = 'public-item-trail-realm';
    for (const r of ALL_REALMS) {
      const opt = document.createElement('option');
      opt.value = r;
      this.realmSelect.appendChild(opt);
    }
    this.realmSelect.value = this.realm;
    this.realmSelect.addEventListener('change', () => {
      const next = parseLaunchSeason(this.realmSelect.value);
      if (next) {
        this.realm = next;
        this.eventFilter = 'all';
        this.selectedIndex = null;
        void this.refresh();
      }
    });

    this.itemInput = document.createElement('input');
    this.itemInput.type = 'search';
    this.itemInput.id = 'public-item-trail-query';
    this.itemInput.maxLength = 60;
    this.itemInput.addEventListener('input', () => {
      this.itemQuery = this.itemInput.value;
      this.selectedIndex = null;
      this.render();
    });

    this.charInput = document.createElement('input');
    this.charInput.type = 'search';
    this.charInput.id = 'public-item-trail-character';
    this.charInput.maxLength = 16;
    this.charInput.addEventListener('change', () => {
      this.characterQuery = this.charInput.value;
      this.selectedIndex = null;
      void this.refresh();
    });

    controls.append(this.realmSelect, this.itemInput, this.charInput);

    this.pillsEl = document.createElement('div');
    this.pillsEl.id = 'public-item-trail-pills';
    this.pillsEl.style.cssText = 'display:flex;flex-wrap:wrap;gap:6px;margin:8px 0;';

    this.emptyEl = document.createElement('p');
    this.emptyEl.id = 'public-item-trail-empty';

    this.listEl = document.createElement('ul');
    this.listEl.id = 'public-item-trail-list';

    this.previewEl = document.createElement('div');
    this.previewEl.id = 'public-item-trail-preview';
    this.previewEl.hidden = true;

    this.section.append(this.headingEl, controls, this.pillsEl, this.emptyEl, this.listEl, this.previewEl);
  }

  async refresh(): Promise<boolean> {
    const clean = sanitizeItemTrailQuery({
      character: this.characterQuery,
      itemQuery: this.itemQuery,
      eventType: this.eventFilter,
      maskedNames: this.maskedNames,
      retentionDays: 30,
    });
    const params = new URLSearchParams({ realm: this.realm, limit: '25' });
    if (clean.character) params.set('character', clean.character);
    if (clean.itemQuery) params.set('itemQuery', clean.itemQuery);
    if (clean.eventType !== 'all') params.set('eventType', clean.eventType);

    try {
      const statusRes = await this.fetcher('/website/tracker/status');
      if (!statusRes.ok) {
        this.hostEnabled = false;
        this.items = [];
        this.render();
        return false;
      }
      const status = (await statusRes.json()) as { publicItemTrail?: Record<string, boolean> } | null;
      if (status?.publicItemTrail?.[this.realm] !== true) {
        this.hostEnabled = false;
        this.items = [];
        this.render();
        return false;
      }

      const res = await this.fetcher(`/website/public/item-trail?${params.toString()}`);
      if (!res.ok) {
        this.hostEnabled = false;
        this.items = [];
        this.render();
        return false;
      }
      const data = (await res.json()) as PublicItemTrailApiResponse & { enabled?: boolean };
      if (data?.enabled === false) {
        this.hostEnabled = false;
        this.items = [];
        this.render();
        return false;
      }
      this.hostEnabled = true;
      this.maskedNames = data.maskedNames === true;
      this.items = Array.isArray(data.items) ? data.items : [];
      this.render();
      return true;
    } catch {
      this.hostEnabled = false;
      this.items = [];
      this.render();
      return false;
    }
  }

  render(): void {
    const locale = currentTrailLocale();
    const isVi = locale === 'vi';
    const view = buildItemTrailView({
      hubSwitchEnabled: this.hostEnabled,
      hostEnabled: this.hostEnabled,
      realm: this.realm,
      maskedNames: this.maskedNames,
      items: this.items,
      eventFilter: this.eventFilter,
      itemQuery: this.itemQuery,
      viewportWidth: typeof window !== 'undefined' ? window.innerWidth : 1280,
      selectedIndex: this.selectedIndex,
      locale,
    });

    const highlightsTab = typeof document !== 'undefined' ? document.querySelector<HTMLElement>('#tracker-highlights-tab') : null;
    if (highlightsTab) highlightsTab.textContent = view.title;

    if (!view.visible) {
      this.section.hidden = true;
      this.listEl.replaceChildren();
      this.previewEl.hidden = true;
      return;
    }

    this.section.hidden = false;
    this.headingEl.textContent = view.title;
    this.itemInput.placeholder = isVi ? 'Tìm tên vật phẩm...' : 'Search item name...';
    this.charInput.disabled = view.characterFilterDisabled;
    this.charInput.placeholder = view.characterFilterDisabled
      ? (isVi ? 'Tên nhân vật đã ẩn' : 'Names masked')
      : (isVi ? 'Lọc nhân vật...' : 'Filter character...');

    for (const opt of Array.from(this.realmSelect.options)) {
      const key = opt.value as LaunchSeasonKey;
      opt.textContent = REALM_LABELS[key]?.[locale] ?? opt.value;
    }

    this.pillsEl.replaceChildren();
    const allBtn = document.createElement('button');
    allBtn.type = 'button';
    allBtn.textContent = isVi ? 'Tất cả' : 'All';
    allBtn.setAttribute('aria-pressed', String(this.eventFilter === 'all'));
    allBtn.addEventListener('click', () => {
      this.eventFilter = 'all';
      this.selectedIndex = null;
      this.render();
    });
    this.pillsEl.appendChild(allBtn);

    for (const pill of view.pills) {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.textContent = pill.label;
      btn.setAttribute('aria-pressed', String(pill.active));
      btn.addEventListener('click', () => {
        this.eventFilter = pill.id;
        this.selectedIndex = null;
        this.render();
      });
      this.pillsEl.appendChild(btn);
    }

    this.listEl.replaceChildren();
    this.emptyEl.textContent = view.rows.length === 0
      ? (isVi ? 'Chưa có mục nổi bật gần đây nào.' : 'No recent highlights yet.')
      : '';

    view.rows.forEach((row, index) => {
      const li = document.createElement('li');
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'trail-entry';
      const plus = row.upgradeLevel > 0 ? ` +${row.upgradeLevel}` : '';
      const badge = row.funCloneBadge ? ` ${row.funCloneBadge}` : '';
      const titleSpan = document.createElement('span');
      titleSpan.className = 'trail-entry-title';
      titleSpan.textContent = `${row.itemName}${plus}${badge}`;
      const metaSpan = document.createElement('span');
      metaSpan.className = 'trail-entry-meta';
      const ago = formatRelativeTime(row.timestampUtc, isVi);
      metaSpan.textContent = [row.characterName, row.sourceLabel, ago].filter(Boolean).join(' · ');
      btn.append(titleSpan, metaSpan);
      btn.addEventListener('click', () => {
        this.selectedIndex = index;
        this.render();
      });
      li.appendChild(btn);
      this.listEl.appendChild(li);
    });

    if (view.preview) {
      this.previewEl.hidden = false;
      this.previewEl.replaceChildren();
      const closeBtn = document.createElement('button');
      closeBtn.type = 'button';
      closeBtn.textContent = '×';
      closeBtn.style.minWidth = `${ITEM_TRAIL_CLOSE_MIN_PX}px`;
      closeBtn.style.minHeight = `${ITEM_TRAIL_CLOSE_MIN_PX}px`;
      closeBtn.setAttribute('aria-label', isVi ? 'Đóng' : 'Close');
      closeBtn.addEventListener('click', () => {
        this.selectedIndex = null;
        this.render();
      });

      const title = document.createElement('strong');
      const plus = view.preview.upgradeLevel > 0 ? ` +${view.preview.upgradeLevel}` : '';
      title.textContent = `${view.preview.itemName}${plus}`;

      const meta = document.createElement('div');
      meta.textContent = `${view.preview.characterName} · ${view.preview.sourceLabel} · ${view.preview.timestampUtc}`;

      const opts = document.createElement('div');
      const details = [
        ...view.preview.excellentOptions,
        ...(view.preview.ancientSetName ? [view.preview.ancientSetName] : []),
        ...(view.preview.harmonyOption ? [view.preview.harmonyOption] : []),
        ...view.preview.socketOptions,
      ];
      opts.textContent = details.join(' · ');

      this.previewEl.append(closeBtn, title, meta, opts);
    } else {
      this.previewEl.hidden = true;
      this.previewEl.replaceChildren();
    }
  }

  dispose(): void {
    this.unsubLang?.();
    this.unsubLang = null;
  }
}

function formatRelativeTime(iso: string, isVi: boolean): string {
  const ms = Date.parse(iso);
  if (!Number.isFinite(ms)) return '';
  const diffSec = Math.max(0, Math.floor((Date.now() - ms) / 1000));
  if (diffSec < 60) return isVi ? 'vừa xong' : 'just now';
  const min = Math.floor(diffSec / 60);
  if (min < 60) return isVi ? `${min} phút trước` : `${min}m ago`;
  const hr = Math.floor(min / 60);
  if (hr < 24) return isVi ? `${hr} giờ trước` : `${hr}h ago`;
  const days = Math.floor(hr / 24);
  return isVi ? `${days} ngày trước` : `${days}d ago`;
}

if (typeof document !== 'undefined') {
  const section = document.querySelector<HTMLElement>('#public-item-trail');
  if (section) {
    const controller = new PublicItemTrailController({ section });
    void controller.refresh();
  }
}
