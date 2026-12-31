import {
  createSampleAfkSnapshot,
  filterLootFeed,
  formatExpPerHour,
  formatItemTooltipLines,
  getAfkCompanionLabels,
  nextLootFilter,
  percent,
  type AfkAlertPreferences,
  type AfkCompanionSnapshot,
  type AfkLocale,
  type AfkLootEntry,
} from './ui/afkCompanionModel.js';

const STORAGE_ALERTS_KEY = 'hnmo.afk.alerts.v1';
const STORAGE_LOCALE_KEY = 'hnmo.afk.locale.v1';

function escapeHtml(value: string): string {
  return value
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;')
    .replaceAll("'", '&#39;');
}

function loadLocale(): AfkLocale {
  try {
    return localStorage.getItem(STORAGE_LOCALE_KEY) === 'vi' ? 'vi' : 'en';
  } catch {
    return 'en';
  }
}

function loadAlerts(fallback: AfkAlertPreferences): AfkAlertPreferences {
  try {
    const raw = localStorage.getItem(STORAGE_ALERTS_KEY);
    if (!raw) return fallback;
    const parsed = JSON.parse(raw) as Partial<AfkAlertPreferences>;
    return {
      death: parsed.death === true,
      bagFull: parsed.bagFull === true,
      lowPotions: parsed.lowPotions === true,
      rareDrop: parsed.rareDrop === true,
    };
  } catch {
    return fallback;
  }
}

function saveAlerts(alerts: AfkAlertPreferences): void {
  try {
    localStorage.setItem(STORAGE_ALERTS_KEY, JSON.stringify(alerts));
  } catch {
    // Ignore storage errors.
  }
}

const state: { locale: AfkLocale; snap: AfkCompanionSnapshot; selectedLoot: AfkLootEntry | null } = {
  locale: loadLocale(),
  snap: createSampleAfkSnapshot(),
  selectedLoot: null,
};
state.snap.alerts = loadAlerts(state.snap.alerts);

const root = document.getElementById('afk-root');
const sheet = document.getElementById('afk-tooltip-sheet');

function render(): void {
  if (!root || !sheet) return;
  const L = getAfkCompanionLabels(state.locale);
  const s = state.snap;
  const hpPct = percent(s.hp, s.maxHp);
  const mpPct = percent(s.mp, s.maxMp);
  const sdPct = percent(s.sd, s.maxSd);
  const filtered = filterLootFeed(s.lootFeed, s.lootFilter);

  root.innerHTML = `
    <header>
      <div>
        <div class="h-title">${escapeHtml(L.title)} · ${escapeHtml(s.characterName)}</div>
        <div class="h-sub">${escapeHtml(s.mapName)} (${s.x}, ${s.y}) · ${escapeHtml(L.subtitle)}</div>
      </div>
      <button id="btn-lang" class="lang-btn" type="button">${state.locale === 'vi' ? 'EN' : 'VI'}</button>
    </header>

    <section class="card">
      <div class="card-head">
        <span>${s.autoPlayActive ? L.autoPlayOn : L.autoPlayOff}</span>
        <span>${s.offLevelActive ? L.offLevelOn : L.offLevelOff}</span>
      </div>
      <div class="bar-row"><span>${L.hp}</span><div class="bar-track"><div class="bar-fill bar-hp" style="width:${hpPct}%"></div></div><span>${s.hp}/${s.maxHp}</span></div>
      <div class="bar-row"><span>${L.mp}</span><div class="bar-track"><div class="bar-fill bar-mp" style="width:${mpPct}%"></div></div><span>${s.mp}/${s.maxMp}</span></div>
      <div class="bar-row"><span>${L.sd}</span><div class="bar-track"><div class="bar-fill bar-sd" style="width:${sdPct}%"></div></div><span>${s.sd}/${s.maxSd}</span></div>
      <div class="metrics">
        <div class="metric"><div class="metric-k">${L.expHr}</div><div class="metric-v">${formatExpPerHour(s.expPerHour)}</div></div>
        <div class="metric"><div class="metric-k">${L.potions}</div><div class="metric-v">${s.potionsCount}</div></div>
        <div class="metric"><div class="metric-k">${L.bag}</div><div class="metric-v">${s.bagUsed}/${s.bagTotal}</div></div>
      </div>
    </section>

    <section class="card">
      <div class="actions">
        <button id="act-auto" class="action-btn ${s.autoPlayActive ? 'active' : ''}" type="button">${L.btnToggleAuto}</button>
        <button id="act-town" class="action-btn" type="button">${L.btnSafeTown}</button>
        <button id="act-offlevel" class="action-btn ${s.offLevelActive ? 'active' : ''}" type="button">${L.btnToggleOffLevel}</button>
        <button id="act-filter" class="action-btn" type="button">${L.btnLootFilter}: ${L.filterNames[s.lootFilter]}</button>
      </div>
    </section>

    <section class="card">
      <div class="card-head"><span>${L.lootFeedTitle}</span><span>${filtered.length}</span></div>
      ${filtered.length === 0
        ? `<div class="h-sub">${L.emptyLoot}</div>`
        : filtered.map((e) => {
          const cls = e.category === 'excellent' ? 'loot-exc' : e.category === 'ancient' ? 'loot-anc' : '';
          const nm = state.locale === 'vi' ? e.item.nameVi : e.item.nameEn;
          return `<div class="loot-item" data-loot-id="${escapeHtml(e.id)}">
            <div>
              <div class="loot-name ${cls}">${escapeHtml(nm)}${e.item.upgradeLevel > 0 ? ` +${e.item.upgradeLevel}` : ''}</div>
              <div class="loot-src">${escapeHtml(e.sourceLabel)}</div>
            </div>
            <span class="loot-src">›</span>
          </div>`;
        }).join('')}
    </section>

    <section class="card">
      <div class="card-head"><span>${L.alertsTitle}</span></div>
      ${([
        ['death', L.alertDeath],
        ['bagFull', L.alertBagFull],
        ['lowPotions', L.alertLowPotions],
        ['rareDrop', L.alertRareDrop],
      ] as const).map(([key, label]) => `
        <label class="alert-row">
          <span>${label}</span>
          <input type="checkbox" data-alert-key="${key}" ${s.alerts[key] ? 'checked' : ''} />
        </label>
      `).join('')}
    </section>
  `;

  if (state.selectedLoot) {
    const tt = formatItemTooltipLines(state.selectedLoot.item, state.locale);
    sheet.hidden = false;
    sheet.innerHTML = `
      <div class="tt-title">${escapeHtml(tt.title)}</div>
      ${tt.meta ? `<div class="tt-meta">${escapeHtml(tt.meta)}</div>` : ''}
      ${tt.ancient ? `<div class="tt-anc">Set: ${escapeHtml(tt.ancient)}</div>` : ''}
      ${tt.excellent.map((line) => `<div class="tt-exc">${escapeHtml(line)}</div>`).join('')}
      ${tt.harmony ? `<div class="tt-har">Harmony: ${escapeHtml(tt.harmony)}</div>` : ''}
      <div class="h-sub" style="margin:6px 0 10px;">${escapeHtml(tt.classes)}</div>
      <button id="btn-close-tt" class="action-btn" style="width:100%;" type="button">${escapeHtml(L.tooltipClose)}</button>
    `;
    sheet.querySelector('#btn-close-tt')?.addEventListener('click', () => { state.selectedLoot = null; render(); });
  } else {
    sheet.hidden = true;
    sheet.innerHTML = '';
  }

  root.querySelector('#btn-lang')?.addEventListener('click', () => {
    state.locale = state.locale === 'vi' ? 'en' : 'vi';
    try { localStorage.setItem(STORAGE_LOCALE_KEY, state.locale); } catch { /* ignore */ }
    render();
  });
  root.querySelector('#act-auto')?.addEventListener('click', () => {
    state.snap.autoPlayActive = !state.snap.autoPlayActive;
    render();
  });
  root.querySelector('#act-town')?.addEventListener('click', () => {
    state.snap.mapName = 'Lorencia';
    state.snap.x = 125;
    state.snap.y = 125;
    state.snap.autoPlayActive = false;
    render();
  });
  root.querySelector('#act-offlevel')?.addEventListener('click', () => {
    state.snap.offLevelActive = !state.snap.offLevelActive;
    render();
  });
  root.querySelector('#act-filter')?.addEventListener('click', () => {
    state.snap.lootFilter = nextLootFilter(state.snap.lootFilter);
    render();
  });
  root.querySelectorAll<HTMLElement>('[data-loot-id]').forEach((el) => {
    el.addEventListener('click', () => {
      const id = el.getAttribute('data-loot-id');
      state.selectedLoot = state.snap.lootFeed.find((e) => e.id === id) ?? null;
      render();
    });
  });
  root.querySelectorAll<HTMLInputElement>('[data-alert-key]').forEach((el) => {
    el.addEventListener('change', () => {
      const key = el.getAttribute('data-alert-key') as keyof AfkAlertPreferences | null;
      if (!key) return;
      state.snap.alerts[key] = el.checked;
      saveAlerts(state.snap.alerts);
    });
  });
}

render();
