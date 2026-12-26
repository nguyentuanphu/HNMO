import { WINDOW_KEYS } from './game/windowKeys.js';
import { currentLanguage, onLanguageChange } from './i18n.js';

export function shouldHideClassicGuideRows(
  search: string,
  launcherSeasons?: ReadonlyArray<{ id?: string | null }> | null,
): boolean {
  const q = new URLSearchParams(search).get('realm')?.trim().toLowerCase();
  if (q) return q === 'classic';
  if (!Array.isArray(launcherSeasons) || launcherSeasons.length === 0) return false;
  const ids = launcherSeasons.map((s) => String(s?.id ?? '').trim().toLowerCase()).filter(Boolean);
  return ids.length === 1 && ids[0] === 'classic';
}

let hideClassicRows = false;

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
  head.append(element('th', vi ? 'Phím' : 'Key'), element('th', vi ? 'Cửa sổ' : 'Window'));
  const body = table.createTBody();
  for (const entry of WINDOW_KEYS) {
    if (entry.only === 'desktop') continue;
    const row = body.insertRow();
    row.dataset.window = entry.name;
    if (!entry.classic) row.dataset.noClassic = '1';
    row.hidden = !entry.classic && hideClassicRows;
    row.insertCell().append(element('kbd', entry.key));
    const notes = [entry.season9 ? (vi ? 'chỉ Season 9' : 'Season 9 only') : '', entry.bagClosed ? (vi ? 'khi túi đồ đóng' : 'with the inventory closed') : ''].filter(Boolean);
    row.insertCell().textContent = `${vi ? entry.vi : entry.en}${notes.length ? ` (${notes.join(', ')})` : ''}`;
  }
  section.replaceChildren(
    element('h3', vi ? 'Phím mở cửa sổ' : 'Window keys'),
    element('p', vi ? 'Bản web và bản máy tính dùng cùng một phím. Bấm lại để đóng.' : 'The web game and the desktop client use the same keys. Press the key again to close the window.'),
    table,
  );
}

async function applyGuideRealmVisibility(): Promise<void> {
  if (typeof document === 'undefined' || typeof location === 'undefined') return;
  let seasons: Array<{ id?: string | null }> | null = null;
  const q = new URLSearchParams(location.search).get('realm')?.trim().toLowerCase();
  if (!q) {
    try {
      const r = await fetch('/api/website/launcher-info', { cache: 'no-store' });
      if (r.ok) {
        const info = (await r.json()) as { seasons?: Array<{ id?: string | null }> };
        seasons = Array.isArray(info?.seasons) ? info.seasons : null;
      }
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
}

function applyGuideLanguage(): void {
  if (typeof document === 'undefined') return;
  const lang = currentLanguage() === 'vi' ? 'vi' : 'en';
  for (const el of document.querySelectorAll<HTMLElement>('[data-guide-lang]')) {
    el.hidden = el.dataset.guideLang !== lang;
  }
}

if (typeof document !== 'undefined') {
  applyGuideLanguage();
  onLanguageChange(applyGuideLanguage);
  drawWindowKeys();
  onLanguageChange(drawWindowKeys);
  void applyGuideRealmVisibility();
}
