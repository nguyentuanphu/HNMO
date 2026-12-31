import {
  buildStatusUrl,
  describeAfkError,
  formatExpPerHour,
  getAfkCompanionLabels,
  nextLootPreset,
  percent,
  type AfkActionName,
  type AfkCompanionErrorDto,
  type AfkCompanionStatusDto,
  type AfkLocale,
  type AfkLootFeedItemDto,
  type AfkQuickActionRequestDto,
  type AfkQuickActionResultDto,
} from './ui/afkCompanionModel.js';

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

function readQueryParam(name: string): string | null {
  try {
    return new URLSearchParams(window.location.search).get(name);
  } catch {
    return null;
  }
}

type ViewState =
  | { kind: 'loading' }
  | { kind: 'unauthorized' }
  | { kind: 'error'; code: string | null }
  | { kind: 'ready'; status: AfkCompanionStatusDto };

const state: {
  locale: AfkLocale;
  realm: string;
  requestedCharacter: string | null;
  view: ViewState;
  actionPending: boolean;
  actionFeedback: { ok: boolean; text: string } | null;
  selectedLoot: AfkLootFeedItemDto | null;
} = {
  locale: loadLocale(),
  realm: (readQueryParam('realm') ?? 's6').trim().toLowerCase() || 's6',
  requestedCharacter: readQueryParam('character'),
  view: { kind: 'loading' },
  actionPending: false,
  actionFeedback: null,
  selectedLoot: null,
};

const root = document.getElementById('afk-root');
const sheet = document.getElementById('afk-tooltip-sheet');

async function fetchStatus(): Promise<void> {
  state.selectedLoot = null;
  try {
    const res = await fetch(buildStatusUrl(state.realm, state.requestedCharacter), {
      method: 'GET',
      credentials: 'same-origin',
      headers: { Accept: 'application/json' },
      cache: 'no-store',
    });
    if (res.status === 401) {
      state.view = { kind: 'unauthorized' };
      render();
      return;
    }
    if (!res.ok) {
      let errCode: string | null = null;
      try {
        const err = (await res.json()) as Partial<AfkCompanionErrorDto>;
        errCode = typeof err.error === 'string' ? err.error : null;
      } catch { /* ignore body parse error */ }
      state.view = { kind: 'error', code: errCode };
      render();
      return;
    }
    const dto = (await res.json()) as AfkCompanionStatusDto;
    if (!dto || typeof dto.characterName !== 'string' || !dto.characterName) {
      state.view = { kind: 'error', code: 'unavailable' };
      render();
      return;
    }
    state.view = { kind: 'ready', status: dto };
    render();
  } catch {
    state.view = { kind: 'error', code: null };
    render();
  }
}

async function sendAction(action: AfkActionName, lootFilterPreset?: string): Promise<void> {
  if (state.actionPending || state.view.kind !== 'ready') return;
  const L = getAfkCompanionLabels(state.locale);
  state.actionPending = true;
  state.actionFeedback = { ok: true, text: L.actionSending };
  render();

  const payload: AfkQuickActionRequestDto = {
    realm: state.view.status.realmKey || state.realm,
    characterName: state.view.status.characterName,
    action,
    ...(lootFilterPreset ? { lootFilterPreset } : {}),
  };

  try {
    const res = await fetch('/portal/afk-companion/action', {
      method: 'POST',
      credentials: 'same-origin',
      headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
      cache: 'no-store',
      body: JSON.stringify(payload),
    });
    if (res.status === 401) {
      state.actionPending = false;
      state.actionFeedback = null;
      state.view = { kind: 'unauthorized' };
      render();
      return;
    }
    if (!res.ok) {
      let errCode: string | null = null;
      try {
        const err = (await res.json()) as Partial<AfkCompanionErrorDto>;
        errCode = typeof err.error === 'string' ? err.error : null;
      } catch { /* ignore body parse error */ }
      state.actionPending = false;
      state.actionFeedback = { ok: false, text: `${L.actionFailed} ${describeAfkError(errCode, state.locale)}` };
      render();
      return;
    }
    const result = (await res.json()) as AfkQuickActionResultDto;
    state.actionPending = false;
    state.actionFeedback = {
      ok: result.success === true,
      text: `${result.success ? L.actionOk : L.actionFailed} ${result.message || result.action}`,
    };
    await fetchStatus();
  } catch {
    state.actionPending = false;
    state.actionFeedback = { ok: false, text: `${L.actionFailed} ${L.noAnswer}` };
    render();
  }
}

function bindCommon(): void {
  root?.querySelector('#btn-lang')?.addEventListener('click', () => {
    state.locale = state.locale === 'vi' ? 'en' : 'vi';
    try { localStorage.setItem(STORAGE_LOCALE_KEY, state.locale); } catch { /* ignore */ }
    render();
  });
  root?.querySelector('#btn-retry')?.addEventListener('click', () => {
    state.view = { kind: 'loading' };
    state.actionFeedback = null;
    render();
    void fetchStatus();
  });
}

function render(): void {
  if (!root || !sheet) return;
  const L = getAfkCompanionLabels(state.locale);
  const langBtn = `<button id="btn-lang" class="lang-btn" type="button">${state.locale === 'vi' ? 'EN' : 'VI'}</button>`;

  if (state.view.kind === 'loading') {
    sheet.hidden = true;
    sheet.innerHTML = '';
    root.innerHTML = `
      <header>
        <div>
          <div class="h-title">${escapeHtml(L.title)}</div>
          <div class="h-sub">${escapeHtml(L.subtitle)}</div>
        </div>
        ${langBtn}
      </header>
      <section class="card">
        <div class="h-sub">${escapeHtml(L.loading)}</div>
      </section>
    `;
    bindCommon();
    return;
  }

  if (state.view.kind === 'unauthorized') {
    sheet.hidden = true;
    sheet.innerHTML = '';
    root.innerHTML = `
      <header>
        <div>
          <div class="h-title">${escapeHtml(L.title)}</div>
          <div class="h-sub">${escapeHtml(L.subtitle)}</div>
        </div>
        ${langBtn}
      </header>
      <section class="card state-card">
        <div class="card-head"><span>${escapeHtml(L.signInTitle)}</span></div>
        <p class="h-sub">${escapeHtml(L.signInBody)}</p>
        <a class="action-btn link-btn" href="/account.html?play=1">${escapeHtml(L.signInButton)}</a>
      </section>
    `;
    bindCommon();
    return;
  }

  if (state.view.kind === 'error') {
    sheet.hidden = true;
    sheet.innerHTML = '';
    root.innerHTML = `
      <header>
        <div>
          <div class="h-title">${escapeHtml(L.title)}</div>
          <div class="h-sub">${escapeHtml(L.subtitle)}</div>
        </div>
        ${langBtn}
      </header>
      <section class="card state-card">
        <div class="card-head"><span>${escapeHtml(L.unavailableTitle)}</span></div>
        <p class="h-sub">${escapeHtml(describeAfkError(state.view.code, state.locale))}</p>
        <button id="btn-retry" class="action-btn" type="button">${escapeHtml(L.retry)}</button>
      </section>
    `;
    bindCommon();
    return;
  }

  const s = state.view.status;
  const hpPct = percent(s.hp, s.maxHp);
  const mpPct = percent(s.mp, s.maxMp);
  const sdPct = percent(s.sd, s.maxSd);
  const disabledAttr = state.actionPending ? 'disabled' : '';
  const feedbackHtml = state.actionFeedback
    ? `<div class="feedback ${state.actionFeedback.ok ? 'fb-ok' : 'fb-err'}" role="status">${escapeHtml(state.actionFeedback.text)}</div>`
    : '';

  root.innerHTML = `
    <header>
      <div>
        <div class="h-title">${escapeHtml(L.title)} · ${escapeHtml(s.characterName)}</div>
        <div class="h-sub">${escapeHtml(L.levelLabel)} ${s.level} · R${s.reset} · ${escapeHtml(s.mapName)} (${s.x}, ${s.y})</div>
      </div>
      <div class="hdr-btns">
        <button id="btn-retry" class="lang-btn" type="button">${escapeHtml(L.refresh)}</button>
        ${langBtn}
      </div>
    </header>

    <div class="grid-body">
      <section class="card">
        <div class="card-head">
          <span>${s.autoPlayEnabled ? escapeHtml(L.autoPlayOn) : escapeHtml(L.autoPlayOff)}</span>
          <span>${s.offLevelEnabled ? escapeHtml(L.offLevelOn) : escapeHtml(L.offLevelOff)}</span>
        </div>
        <div class="bar-row"><span>${L.hp}</span><div class="bar-track"><div class="bar-fill bar-hp" style="width:${hpPct}%"></div></div><span>${s.hp}/${s.maxHp}</span></div>
        <div class="bar-row"><span>${L.mp}</span><div class="bar-track"><div class="bar-fill bar-mp" style="width:${mpPct}%"></div></div><span>${s.mp}/${s.maxMp}</span></div>
        <div class="bar-row"><span>${L.sd}</span><div class="bar-track"><div class="bar-fill bar-sd" style="width:${sdPct}%"></div></div><span>${s.sd}/${s.maxSd}</span></div>
        <div class="metrics">
          <div class="metric"><div class="metric-k">${escapeHtml(L.expHr)}</div><div class="metric-v">${formatExpPerHour(s.expPerHour)}</div></div>
          <div class="metric"><div class="metric-k">${escapeHtml(L.potions)}</div><div class="metric-v">${s.potionsLeft}</div></div>
          <div class="metric"><div class="metric-k">${escapeHtml(L.bagFree)}</div><div class="metric-v">${s.freeBagSlots}</div></div>
        </div>
      </section>

      <section class="card">
        <div class="actions">
          <button id="act-auto" class="action-btn ${s.autoPlayEnabled ? 'active' : ''}" type="button" ${disabledAttr}>${escapeHtml(L.btnToggleAuto)}</button>
          <button id="act-town" class="action-btn" type="button" ${disabledAttr}>${escapeHtml(L.btnSafeTown)}</button>
          <button id="act-offlevel" class="action-btn ${s.offLevelEnabled ? 'active' : ''}" type="button" ${disabledAttr}>${escapeHtml(L.btnToggleOffLevel)}</button>
          <button id="act-filter" class="action-btn" type="button" ${disabledAttr}>${escapeHtml(L.btnLootFilter)}: ${escapeHtml(s.activeLootFilter || '-')}</button>
        </div>
        ${feedbackHtml}
      </section>

      <section class="card">
        <div class="card-head"><span>${escapeHtml(L.lootFeedTitle)}</span><span>${s.lootFeed.length}</span></div>
        ${s.lootFeed.length === 0
          ? `<div class="h-sub">${escapeHtml(L.emptyLoot)}</div>`
          : s.lootFeed.map((e, idx) => {
            const cls = e.isExcellent ? 'loot-exc' : e.isAncient ? 'loot-anc' : '';
            return `<div class="loot-item" data-loot-idx="${idx}">
              <div>
                <div class="loot-name ${cls}">${escapeHtml(e.itemName)}${e.level > 0 ? ` +${e.level}` : ''}</div>
                <div class="loot-src">${escapeHtml(e.droppedAtUtc || '')}</div>
              </div>
              <span class="loot-src">›</span>
            </div>`;
          }).join('')}
      </section>

      <section class="card">
        <div class="card-head"><span>${escapeHtml(L.alertsTitle)}</span><span>${s.alerts.length}</span></div>
        ${s.alerts.length === 0
          ? `<div class="h-sub">${escapeHtml(L.alertsEmpty)}</div>`
          : s.alerts.map((a) => `
            <div class="alert-row">
              <span>${escapeHtml(a.message)}</span>
              <span class="loot-src">${escapeHtml(a.type)}</span>
            </div>
          `).join('')}
        <p class="h-sub alert-note">${escapeHtml(L.alertsPageOpenNote)}</p>
      </section>
    </div>
  `;

  if (state.selectedLoot) {
    const item = state.selectedLoot;
    sheet.hidden = false;
    sheet.innerHTML = `
      <div class="tt-title">${escapeHtml(item.itemName)}${item.level > 0 ? ` +${item.level}` : ''}</div>
      ${item.isAncient ? '<div class="tt-anc">Ancient</div>' : ''}
      ${item.isExcellent ? '<div class="tt-exc">Excellent</div>' : ''}
      ${item.tooltipSummary ? `<div class="h-sub" style="margin:6px 0 10px;">${escapeHtml(item.tooltipSummary)}</div>` : ''}
      <button id="btn-close-tt" class="action-btn" style="width:100%;" type="button">${escapeHtml(L.tooltipClose)}</button>
    `;
    sheet.querySelector('#btn-close-tt')?.addEventListener('click', () => { state.selectedLoot = null; render(); });
  } else {
    sheet.hidden = true;
    sheet.innerHTML = '';
  }

  bindCommon();
  root.querySelector('#act-auto')?.addEventListener('click', () => { void sendAction('ToggleAutoPlay'); });
  root.querySelector('#act-town')?.addEventListener('click', () => { void sendAction('SafeTown'); });
  root.querySelector('#act-offlevel')?.addEventListener('click', () => { void sendAction('ToggleOffLevel'); });
  root.querySelector('#act-filter')?.addEventListener('click', () => {
    const next = nextLootPreset(s.activeLootFilter, s.savedLootFilters);
    if (next) void sendAction('SwitchLootFilter', next);
  });
  root.querySelectorAll<HTMLElement>('[data-loot-idx]').forEach((el) => {
    el.addEventListener('click', () => {
      const idx = Number(el.getAttribute('data-loot-idx'));
      state.selectedLoot = Number.isInteger(idx) ? (s.lootFeed[idx] ?? null) : null;
      render();
    });
  });
}

render();
void fetchStatus();
