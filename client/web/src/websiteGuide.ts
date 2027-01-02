import { WINDOW_KEYS } from './game/windowKeys.js';
import { currentLanguage, onLanguageChange } from './i18n.js';

const WINDOW_KEY_FEATURE_MAP: Readonly<Record<string, string>> = {
  missions: 'missions',
  worldBosses: 'worldBosses',
  onboarding: 'starterKit',
  community: 'community',
  topRaces: 'races',
  rankings: 'rankings',
  giftCodes: 'giftCodes',
  guildLevels: 'guildLevels',
  topUpMilestones: 'topUpMilestones',
  market: 'market',
  escrow: 'escrow',
  vip: 'vip',
};

export function resolveRequestedGuideSeason(search: string): string | null {
  const params = new URLSearchParams(search);
  const raw = (params.get('season') ?? params.get('realm'))?.trim().toLowerCase();
  if (!raw) return null;
  if (raw === 'season6' || raw === 'season6.3' || raw === 'season-6') return 's6';
  if (raw === 'season9' || raw === 'season-9') return 's9';
  if (raw === 's6' || raw === 's9' || raw === 'arena' || raw === 'classic') return raw;
  return null;
}

export function shouldHideClassicGuideRows(
  search: string,
  launcherSeasons?: ReadonlyArray<{ id?: string | null }> | null,
): boolean {
  const q = resolveRequestedGuideSeason(search);
  if (q) return q === 'classic';
  if (!Array.isArray(launcherSeasons) || launcherSeasons.length === 0) return false;
  const ids = launcherSeasons.map((s) => String(s?.id ?? '').trim().toLowerCase()).filter(Boolean);
  return ids.length === 1 && ids[0] === 'classic';
}

let hideClassicRows = false;
let disabledFeatures = new Set<string>();

/** The keys of all windows, from the list the game itself listens to. */
function drawWindowKeys(): void {
  const section = document.getElementById('window-keys');
  if (!section) return;
  const vi = currentLanguage() === 'vi';
  const element = <K extends keyof HTMLElementTagNameMap>(tag: K, text = ''): HTMLElementTagNameMap[K] => {
    const made = document.createElement(tag);
    made.textContent = text;
    return made;
  };
  const table = element('table');
  const head = table.createTHead().insertRow();
  const keyLabel = vi ? 'Phím' : 'Key';
  const windowLabel = vi ? 'Cửa sổ' : 'Window';
  head.append(element('th', keyLabel), element('th', windowLabel));
  const body = table.createTBody();
  for (const entry of WINDOW_KEYS) {
    if (entry.only === 'desktop') continue;
    const featureKey = WINDOW_KEY_FEATURE_MAP[entry.name];
    const row = body.insertRow();
    row.dataset.window = entry.name;
    if (!entry.classic) row.dataset.noClassic = '1';
    if (featureKey) row.dataset.feature = featureKey;
    row.hidden = (!entry.classic && hideClassicRows) || (featureKey ? disabledFeatures.has(featureKey) : false);
    const keyCell = row.insertCell();
    keyCell.dataset.label = keyLabel;
    keyCell.append(element('kbd', entry.key));
    const notes = [entry.season9 ? (vi ? 'chỉ Season 9' : 'Season 9 only') : '', entry.bagClosed ? (vi ? 'khi túi đồ đóng' : 'with the inventory closed') : ''].filter(Boolean);
    const windowCell = row.insertCell();
    windowCell.dataset.label = windowLabel;
    windowCell.textContent = `${vi ? entry.vi : entry.en}${notes.length ? ` (${notes.join(', ')})` : ''}`;
  }
  section.replaceChildren(
    element('h3', vi ? 'Phím mở cửa sổ' : 'Window keys'),
    element('p', vi ? 'Bản web và bản máy tính dùng cùng một phím. Bấm lại để đóng.' : 'The web game and the desktop client use the same keys. Press the key again to close the window.'),
    table,
  );
  labelStaticGuideTables();
  hideEmptyContainers();
}

function labelStaticGuideTables(): void {
  for (const table of document.querySelectorAll<HTMLTableElement>('main table')) {
    const headerRow = table.querySelector('tr:has(th)');
    if (!headerRow) continue;
    const headers = Array.from(headerRow.querySelectorAll('th')).map((th) => th.textContent?.trim() ?? '');
    for (const row of table.querySelectorAll('tr')) {
      const cells = row.querySelectorAll('td');
      cells.forEach((cell, index) => {
        const hasContent = (cell.textContent?.trim().length ?? 0) > 0 || cell.children.length > 0;
        if (!hasContent) {
          cell.dataset.empty = '1';
          delete cell.dataset.label;
        } else if (!cell.dataset.label && headers[index]) {
          cell.dataset.label = headers[index];
        }
      });
    }
  }
}

export function hideEmptyContainers(root: ParentNode = document): void {
  const lang = typeof currentLanguage === 'function' && currentLanguage() === 'vi' ? 'vi' : 'en';
  for (const table of root.querySelectorAll<HTMLTableElement>('table')) {
    if (table.dataset.guideLang && table.dataset.guideLang !== lang) {
      continue;
    }

    const dataRows = Array.from(table.querySelectorAll('tr')).filter((row) => row.querySelector('td') !== null);
    if (dataRows.length > 0) {
      table.hidden = dataRows.every((row) => row.hidden);
    }
  }

  for (const heading of root.querySelectorAll<HTMLElement>('h2[id], h3[id]')) {
    const level = heading.tagName === 'H2' ? 2 : 3;
    const sectionItems: HTMLElement[] = [];
    let sibling = heading.nextElementSibling as HTMLElement | null;
    while (sibling) {
      if (sibling.tagName === 'H2' || (level === 3 && sibling.tagName === 'H3')) {
        break;
      }
      sectionItems.push(sibling);
      sibling = sibling.nextElementSibling as HTMLElement | null;
    }

    const activeItems = sectionItems.filter((el) => !el.dataset.guideLang || el.dataset.guideLang === lang);
    if (activeItems.length > 0) {
      const allHidden = activeItems.every((el) => el.hidden);
      heading.hidden = allHidden;
      const tocLink = root.querySelector<HTMLAnchorElement>(`nav a[href="#${heading.id}"]`);
      if (tocLink) {
        tocLink.hidden = allHidden;
      }
    }
  }
}

export function applyGuideFeatureVisibility(
  features: Readonly<Record<string, boolean>> | null | undefined,
  root: ParentNode = document,
): void {
  disabledFeatures = new Set<string>();
  if (features && typeof features === 'object') {
    for (const [key, enabled] of Object.entries(features)) {
      if (enabled === false) {
        disabledFeatures.add(key);
      }
    }
  }

  for (const el of root.querySelectorAll<HTMLElement>('[data-feature]')) {
    const key = el.dataset.feature;
    el.hidden = Boolean(key && disabledFeatures.has(key));
  }

  if (hideClassicRows) {
    for (const el of root.querySelectorAll<HTMLElement>('[data-no-classic="1"]')) {
      el.hidden = true;
    }
  }

  hideEmptyContainers(root);
}

async function applyGuideRealmVisibility(): Promise<void> {
  if (typeof document === 'undefined' || typeof location === 'undefined') return;
  let seasons: Array<{ id?: string | null }> | null = null;
  const requestedSeason = resolveRequestedGuideSeason(location.search);
  const featuresUrl = requestedSeason
    ? `/api/website/guide-features?season=${encodeURIComponent(requestedSeason)}`
    : '/api/website/guide-features';

  const [infoRes, featuresRes] = await Promise.all([
    !requestedSeason ? fetch('/api/website/launcher-info', { cache: 'no-store' }).catch(() => null) : Promise.resolve(null),
    fetch(featuresUrl, { cache: 'no-store' }).catch(() => null),
  ]);

  if (infoRes?.ok) {
    try {
      const info = (await infoRes.json()) as { seasons?: Array<{ id?: string | null }> };
      seasons = Array.isArray(info?.seasons) ? info.seasons : null;
    } catch {
      seasons = null;
    }
  }

  if (shouldHideClassicGuideRows(location.search, seasons)) {
    hideClassicRows = true;
    for (const el of document.querySelectorAll<HTMLElement>('[data-no-classic="1"]')) {
      el.hidden = true;
    }
  }

  if (featuresRes?.ok) {
    try {
      const payload = (await featuresRes.json()) as { features?: Record<string, boolean> };
      applyGuideFeatureVisibility(payload?.features);
      return;
    } catch {
      // Keep everything visible on unreadable response.
    }
  }

  hideEmptyContainers();
}

function applyGuideLanguage(): void {
  if (typeof document === 'undefined') return;
  const lang = currentLanguage() === 'vi' ? 'vi' : 'en';
  for (const el of document.querySelectorAll<HTMLElement>('[data-guide-lang]')) {
    el.hidden = el.dataset.guideLang !== lang;
  }
  hideEmptyContainers();
}

if (typeof document !== 'undefined') {
  applyGuideLanguage();
  onLanguageChange(applyGuideLanguage);
  drawWindowKeys();
  onLanguageChange(drawWindowKeys);
  void applyGuideRealmVisibility();
}
