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
    for (const el of document.querySelectorAll<HTMLElement>('[data-no-classic="1"]')) {
      el.hidden = true;
    }
  }
}

if (typeof document !== 'undefined') {
  void applyGuideRealmVisibility();
}
