import {
  CLASS_PROFILES,
  PLANNER_LABELS,
  PLANNER_STORAGE_PREFIX,
  type CharacterClassCode,
  type PlannerLocale,
  type PlannerRealmKey,
  type StatAllocation,
  decodeShareCode,
  deleteLocalPreset,
  encodeShareCode,
  getAllowedClassesForRealm,
  getMaxLevelForRealm,
  isClassAllowedOnRealm,
  loadLocalPresets,
  normalizeStatsForClass,
  resetBuildToBase,
  saveLocalPreset,
  simulateDerivedStats,
} from './offlineBuildPlanner.js';
import { copyTextWithFallback } from '../clipboard.js';
import { ensureGameArt } from './gameArt.js';

interface CachedRealmConfig {
  maxLevel?: number;
  pointsPerReset?: number;
  pointsPerLevel?: Partial<Record<CharacterClassCode, number>>;
}

const CLASS_NUMBER_TO_CODE: Readonly<Record<number, CharacterClassCode>> = {
  0: 'DW',
  16: 'DK',
  32: 'ELF',
  48: 'MG',
  64: 'DL',
  80: 'SUM',
  96: 'RF',
};

function configStorageKey(realmKey: PlannerRealmKey): string {
  return `${PLANNER_STORAGE_PREFIX}config.${realmKey}`;
}

function loadCachedRealmConfig(storage: Storage | null, realmKey: PlannerRealmKey): CachedRealmConfig {
  if (!storage) return {};
  try {
    const raw = storage.getItem(configStorageKey(realmKey));
    if (!raw) return {};
    const parsed = JSON.parse(raw) as CachedRealmConfig;
    return parsed && typeof parsed === 'object' ? parsed : {};
  } catch {
    return {};
  }
}

function saveCachedRealmConfig(storage: Storage | null, realmKey: PlannerRealmKey, cfg: CachedRealmConfig): void {
  if (!storage) return;
  try {
    storage.setItem(configStorageKey(realmKey), JSON.stringify(cfg));
  } catch {
    // ignore storage quota errors
  }
}

export interface BuildPlannerMountOptions {
  initialLocale?: PlannerLocale;
  initialRealm?: PlannerRealmKey;
  availableRealms?: readonly PlannerRealmKey[];
  deferInitialSync?: boolean;
  initialCode?: string;
  onLocaleChange?: (locale: PlannerLocale) => void;
}

export interface BuildPlannerHandle {
  setLocale(locale: PlannerLocale): void;
  setAvailableRealms(realms: readonly PlannerRealmKey[]): void;
  applyShareCode(code: string): boolean;
}

interface RealmDef {
  key: PlannerRealmKey;
  en: string;
  vi: string;
}

const REALMS: readonly RealmDef[] = [
  { key: 'classic', en: 'Classic 0.97d', vi: 'Classic 0.97d' },
  { key: 's6', en: 'Season 6.3', vi: 'Season 6.3' },
  { key: 's9', en: 'Season 9', vi: 'Season 9' },
  { key: 'arena', en: 'Arena', vi: 'Đấu trường' },
];

function safeStorage(): Storage | null {
  try {
    return typeof window !== 'undefined' ? window.localStorage : null;
  } catch {
    return null;
  }
}

export function mountBuildPlanner(
  container: HTMLElement,
  options: BuildPlannerMountOptions = {},
): BuildPlannerHandle {
  let allowedRealms: PlannerRealmKey[] = options.availableRealms?.length
    ? REALMS.map((r) => r.key).filter((k) => options.availableRealms!.includes(k))
    : REALMS.map((r) => r.key);
  if (allowedRealms.length === 0) allowedRealms = REALMS.map((r) => r.key);
  let locale: PlannerLocale = options.initialLocale === 'vi' ? 'vi' : 'en';
  let realmKey: PlannerRealmKey = options.initialRealm && allowedRealms.includes(options.initialRealm)
    ? options.initialRealm
    : (allowedRealms.includes('s6') ? 's6' : allowedRealms[0]);
  let classCode: CharacterClassCode = isClassAllowedOnRealm('DK', realmKey) ? 'DK' : 'DW';
  let level = Math.min(400, getMaxLevelForRealm(realmKey));
  let resets = 0;
  let stats: StatAllocation = resetBuildToBase(classCode);
  let buildName = 'Build';
  let statusText = '';
  let statusError = false;
  let hostConfig: CachedRealmConfig = loadCachedRealmConfig(safeStorage(), realmKey);

  function effectiveMaxLevel(): number {
    return hostConfig.maxLevel && hostConfig.maxLevel > 0 ? hostConfig.maxLevel : getMaxLevelForRealm(realmKey);
  }

  function effectivePointsPerLevel(): number | undefined {
    return hostConfig.pointsPerLevel?.[classCode];
  }

  function effectivePointsPerReset(): number {
    return hostConfig.pointsPerReset ?? 500;
  }

  async function syncHostConfigForRealm(targetRealm: PlannerRealmKey): Promise<void> {
    if (typeof fetch !== 'function' || (typeof navigator !== 'undefined' && navigator.onLine === false)) return;
    const seasonParam = encodeURIComponent(targetRealm);
    const merged: CachedRealmConfig = { ...loadCachedRealmConfig(safeStorage(), targetRealm) };
    let changed = false;

    const fetchJson = async (url: string): Promise<Record<string, unknown> | null> => {
      try {
        const controller = typeof AbortController !== 'undefined' ? new AbortController() : null;
        const timer = controller ? setTimeout(() => controller.abort(), 2500) : null;
        try {
          const res = await fetch(url, { cache: 'no-store', signal: controller?.signal });
          if (!res.ok) return null;
          return (await res.json()) as Record<string, unknown>;
        } finally {
          if (timer) clearTimeout(timer);
        }
      } catch {
        return null;
      }
    };

    const [calcMeta, guideMeta, resetsMeta] = await Promise.all([
      fetchJson(`/website/build-calculator?season=${seasonParam}`),
      fetchJson(`/website/server-guide?season=${seasonParam}`),
      fetchJson(`/website/resets?season=${seasonParam}`),
    ]);

    if (calcMeta && Array.isArray(calcMeta.classes)) {
      const perClass: Partial<Record<CharacterClassCode, number>> = { ...(merged.pointsPerLevel ?? {}) };
      for (const cls of calcMeta.classes as Array<Record<string, unknown>>) {
        const code = CLASS_NUMBER_TO_CODE[Number(cls.number)];
        const defaults = cls.defaults as Record<string, unknown> | undefined;
        if (code && defaults) {
          const ppl = Number(defaults['Points per Level up']);
          if (Number.isFinite(ppl) && ppl > 0) {
            perClass[code] = ppl;
            changed = true;
          }
          const ppr = Number(defaults['Points Per Reset']);
          if (Number.isFinite(ppr) && ppr > 0) {
            merged.pointsPerReset = ppr;
            changed = true;
          }
        }
      }
      merged.pointsPerLevel = perClass;
    }

    const guideServers = Array.isArray(guideMeta?.servers) ? (guideMeta.servers as Array<Record<string, unknown>>) : [];
    const guideMax = Number(guideServers[0]?.maximumLevel ?? 0);
    const resetsMax = Number(resetsMeta?.maximumLevel ?? 0);
    const maxLv = Number.isFinite(resetsMax) && resetsMax > 0 ? resetsMax : Number.isFinite(guideMax) && guideMax > 0 ? guideMax : 0;
    if (maxLv > 0) {
      merged.maxLevel = maxLv;
      changed = true;
    }

    const resetsPerReset = Number(
      (resetsMeta?.config as Record<string, unknown> | undefined)?.pointsPerReset ?? resetsMeta?.pointsPerReset ?? 0,
    );
    if (Number.isFinite(resetsPerReset) && resetsPerReset > 0) {
      merged.pointsPerReset = resetsPerReset;
      changed = true;
    }

    if (changed) {
      saveCachedRealmConfig(safeStorage(), targetRealm, merged);
      if (targetRealm === realmKey) {
        hostConfig = merged;
        if (level > effectiveMaxLevel()) level = effectiveMaxLevel();
        renderAll();
      }
    }
  }

  const root = document.createElement('div');
  ensureGameArt();
  root.className = 'bp-root';
  root.innerHTML = `
    <div class="bp-top">
      <div class="bp-title-wrap">
        <h2 class="bp-title"></h2>
        <span class="bp-badge"></span>
      </div>
      <div class="bp-lang">
        <button type="button" class="bp-lang-btn hnmo-btn" data-bp-lang="en">EN</button>
        <button type="button" class="bp-lang-btn hnmo-btn" data-bp-lang="vi">VI</button>
      </div>
    </div>
    <p class="bp-disclaimer"></p>
    <div class="bp-grid">
      <section class="bp-panel">
        <h3 class="bp-h-setup"></h3>
        <div class="bp-realms" role="group"></div>
        <div class="bp-fields">
          <label><span class="bp-lbl-class"></span><select class="bp-class"></select></label>
          <label><span class="bp-lbl-level"></span><input class="bp-level" type="number" min="1" max="400"></label>
          <label><span class="bp-lbl-resets"></span><input class="bp-resets" type="number" min="0" max="500"></label>
        </div>
        <div class="bp-points-bar">
          <span class="bp-pts-available"></span>
          <span class="bp-pts-allocated"></span>
          <span class="bp-pts-remaining"></span>
        </div>
        <div class="bp-fields bp-stats-fields">
          <label><span class="bp-lbl-str"></span><input class="bp-stat" data-stat="str" type="number" min="0" max="32767"></label>
          <label><span class="bp-lbl-agi"></span><input class="bp-stat" data-stat="agi" type="number" min="0" max="32767"></label>
          <label><span class="bp-lbl-vit"></span><input class="bp-stat" data-stat="vit" type="number" min="0" max="32767"></label>
          <label><span class="bp-lbl-ene"></span><input class="bp-stat" data-stat="ene" type="number" min="0" max="32767"></label>
          <label class="bp-cmd-wrap"><span class="bp-lbl-cmd"></span><input class="bp-stat" data-stat="cmd" type="number" min="0" max="32767"></label>
        </div>
        <div class="bp-actions">
          <button type="button" class="bp-reset hnmo-btn"></button>
          <input class="bp-name" type="text" maxlength="32">
          <button type="button" class="bp-save primary hnmo-btn hnmo-btn-primary"></button>
        </div>
        <div class="bp-share-row">
          <input class="bp-code" type="text" readonly>
          <button type="button" class="bp-copy-code hnmo-btn"></button>
          <button type="button" class="bp-import-code hnmo-btn"></button>
        </div>
        <p class="bp-status" role="status" aria-live="polite"></p>
      </section>
      <section class="bp-panel">
        <h3 class="bp-h-results"></h3>
        <div class="bp-results-grid"></div>
        <h3 class="bp-h-presets"></h3>
        <div class="bp-presets-list"></div>
      </section>
    </div>
  `;
  container.replaceChildren(root);

  const el = <T extends HTMLElement>(sel: string) => root.querySelector<T>(sel)!;
  const realmsWrap = el<HTMLDivElement>('.bp-realms');
  const classSelect = el<HTMLSelectElement>('.bp-class');
  const levelInput = el<HTMLInputElement>('.bp-level');
  const resetsInput = el<HTMLInputElement>('.bp-resets');
  const cmdWrap = el<HTMLLabelElement>('.bp-cmd-wrap');
  const nameInput = el<HTMLInputElement>('.bp-name');
  const codeInput = el<HTMLInputElement>('.bp-code');
  const statusEl = el<HTMLParagraphElement>('.bp-status');
  const resultsGrid = el<HTMLDivElement>('.bp-results-grid');
  const presetsList = el<HTMLDivElement>('.bp-presets-list');
  const statInputs = [...root.querySelectorAll<HTMLInputElement>('.bp-stat')];

  function t(en: string, vi: string): string {
    return locale === 'vi' ? vi : en;
  }

  function setStatus(text: string, isError = false): void {
    statusText = text;
    statusError = isError;
    statusEl.textContent = text;
    statusEl.dataset.error = isError ? '1' : '0';
  }

  function renderRealms(): void {
    realmsWrap.innerHTML = '';
    for (const realm of REALMS) {
      if (!allowedRealms.includes(realm.key)) continue;
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'bp-realm-btn hnmo-btn';
      btn.dataset.realm = realm.key;
      btn.setAttribute('aria-pressed', String(realm.key === realmKey));
      btn.textContent = locale === 'vi' ? realm.vi : realm.en;
      btn.addEventListener('click', () => {
        if (realmKey === realm.key) return;
        realmKey = realm.key;
        hostConfig = loadCachedRealmConfig(safeStorage(), realmKey);
        const allowed = getAllowedClassesForRealm(realmKey);
        if (!allowed.includes(classCode)) {
          classCode = allowed[0];
          stats = resetBuildToBase(classCode);
        }
        const maxLv = effectiveMaxLevel();
        if (level > maxLv) level = maxLv;
        setStatus('');
        renderAll();
        void syncHostConfigForRealm(realmKey);
      });
      realmsWrap.appendChild(btn);
    }
  }

  function renderClassOptions(): void {
    const allowed = getAllowedClassesForRealm(realmKey);
    classSelect.innerHTML = '';
    for (const code of allowed) {
      const opt = document.createElement('option');
      opt.value = code;
      const profile = CLASS_PROFILES[code];
      opt.textContent = locale === 'vi' ? `${profile.labelVi} (${code})` : `${profile.labelEn} (${code})`;
      classSelect.appendChild(opt);
    }
    classSelect.value = classCode;
  }

  function renderResults(): void {
    const preview = simulateDerivedStats({
      classCode,
      realmKey,
      level,
      resets,
      bonusPointsPerReset: effectivePointsPerReset(),
      pointsPerLevelOverride: effectivePointsPerLevel(),
      maxLevelOverride: effectiveMaxLevel(),
      stats,
    });

    const ptsAvail = el<HTMLSpanElement>('.bp-pts-available');
    const ptsAlloc = el<HTMLSpanElement>('.bp-pts-allocated');
    const ptsRem = el<HTMLSpanElement>('.bp-pts-remaining');
    ptsAvail.textContent = `${t('Available', 'Điểm có')}: ${preview.availablePoints.toLocaleString()}`;
    ptsAlloc.textContent = `${t('Allocated', 'Đã cộng')}: ${preview.totalAllocated.toLocaleString()}`;
    ptsRem.textContent = preview.isOverBudget
      ? `${t('Over budget by', 'Vượt quá')}: ${preview.overBudgetBy.toLocaleString()}`
      : `${PLANNER_LABELS.derived.remainingPoints[locale]}: ${preview.remainingPoints.toLocaleString()}`;
    ptsRem.dataset.over = preview.isOverBudget ? '1' : '0';

    const cards: Array<[string, string]> = [];
    if (preview.bowAttackMin !== undefined && preview.bowAttackMax !== undefined) {
      cards.push(
        [t('Melee Attack', 'Tấn công cận chiến'), `${preview.attackMin.toLocaleString()} – ${preview.attackMax.toLocaleString()}`],
        [t('Bow Attack', 'Tấn công cung / nỏ'), `${preview.bowAttackMin.toLocaleString()} – ${preview.bowAttackMax.toLocaleString()}`],
      );
    } else {
      cards.push([PLANNER_LABELS.derived.attack[locale], `${preview.attackMin.toLocaleString()} – ${preview.attackMax.toLocaleString()}`]);
    }
    cards.push(
      [PLANNER_LABELS.derived.magicAttack[locale], `${preview.magicAttackMin.toLocaleString()} – ${preview.magicAttackMax.toLocaleString()}`],
      [PLANNER_LABELS.derived.defense[locale], preview.defense.toLocaleString()],
      [PLANNER_LABELS.derived.attackSpeed[locale], preview.attackSpeed.toLocaleString()],
    );
    if (preview.magicSpeed !== preview.attackSpeed || classCode === 'DW' || classCode === 'DK' || classCode === 'MG') {
      cards.push([t('Magic Speed', 'Tốc độ phép'), preview.magicSpeed.toLocaleString()]);
    }
    cards.push(
      [PLANNER_LABELS.derived.maxHp[locale], preview.maxHp.toLocaleString()],
      [PLANNER_LABELS.derived.maxMp[locale], preview.maxMp.toLocaleString()],
      [PLANNER_LABELS.derived.maxStamina[locale], preview.maxStamina.toLocaleString()],
    );

    resultsGrid.innerHTML = '';
    for (const [label, value] of cards) {
      const card = document.createElement('div');
      card.className = 'bp-stat-card';
      const lbl = document.createElement('div');
      lbl.className = 'bp-stat-label';
      lbl.textContent = label;
      const val = document.createElement('div');
      val.className = 'bp-stat-val';
      val.textContent = value;
      card.append(lbl, val);
      resultsGrid.appendChild(card);
    }

    codeInput.value = encodeShareCode({
      name: buildName,
      classCode,
      realmKey,
      level,
      resets,
      stats,
    });
  }

  function renderPresets(): void {
    const storage = safeStorage();
    const presets = loadLocalPresets(storage);
    presetsList.innerHTML = '';
    if (presets.length === 0) {
      const empty = document.createElement('p');
      empty.className = 'bp-empty';
      empty.textContent = t('No saved local builds yet.', 'Chưa có bản phối nào được lưu.');
      presetsList.appendChild(empty);
      return;
    }
    for (const preset of presets) {
      const row = document.createElement('div');
      row.className = 'bp-preset-row';
      const loadBtn = document.createElement('button');
      loadBtn.type = 'button';
      loadBtn.className = 'bp-preset-load hnmo-btn';
      loadBtn.textContent = `${preset.name} · ${preset.classCode} Lv.${preset.level} (${preset.realmKey})`;
      loadBtn.addEventListener('click', () => {
        applyLoadedBuild(preset, 'Loaded saved build.', 'Đã tải bản phối đã lưu.');
      });
      const delBtn = document.createElement('button');
      delBtn.type = 'button';
      delBtn.className = 'bp-preset-del hnmo-btn danger';
      delBtn.textContent = t('Delete', 'Xóa');
      delBtn.addEventListener('click', () => {
        deleteLocalPreset(storage, preset.id);
        renderPresets();
      });
      row.append(loadBtn, delBtn);
      presetsList.appendChild(row);
    }
  }

  function renderAll(): void {
    el('.bp-title').textContent = PLANNER_LABELS.title[locale];
    el('.bp-badge').textContent = PLANNER_LABELS.flightModeReady[locale];
    el('.bp-disclaimer').textContent = PLANNER_LABELS.disclaimer[locale];
    el('.bp-h-setup').textContent = t('Season, Class & Points', 'Season, nhân vật & điểm');
    el('.bp-h-results').textContent = t('Estimated Results', 'Chỉ số dự kiến');
    el('.bp-h-presets').textContent = t('Saved Local Builds', 'Bản phối đã lưu');
    el('.bp-lbl-class').textContent = t('Class', 'Nhân vật');
    el('.bp-lbl-level').textContent = t('Level', 'Cấp độ');
    el('.bp-lbl-resets').textContent = t('Resets', 'Reset');
    el('.bp-lbl-str').textContent = PLANNER_LABELS.stats.str[locale];
    el('.bp-lbl-agi').textContent = PLANNER_LABELS.stats.agi[locale];
    el('.bp-lbl-vit').textContent = PLANNER_LABELS.stats.vit[locale];
    el('.bp-lbl-ene').textContent = PLANNER_LABELS.stats.ene[locale];
    el('.bp-lbl-cmd').textContent = PLANNER_LABELS.stats.cmd[locale];
    el('.bp-reset').textContent = t('Reset Base', 'Về gốc');
    el('.bp-save').textContent = t('Save Local', 'Lưu máy');
    el('.bp-copy-code').textContent = t('Copy Code', 'Chép mã');
    el('.bp-import-code').textContent = t('Import Code', 'Nhập mã');
    nameInput.placeholder = t('Build name', 'Tên bản phối');
    nameInput.value = buildName;

    for (const btn of root.querySelectorAll<HTMLButtonElement>('.bp-lang-btn')) {
      btn.setAttribute('aria-pressed', String(btn.dataset.bpLang === locale));
    }

    renderRealms();
    renderClassOptions();

    const maxLv = effectiveMaxLevel();
    levelInput.max = String(maxLv);
    levelInput.value = String(level);
    resetsInput.value = String(resets);

    cmdWrap.hidden = classCode !== 'DL';
    for (const input of statInputs) {
      const key = input.dataset.stat as keyof StatAllocation;
      input.value = String(stats[key]);
      input.disabled = key === 'cmd' && classCode !== 'DL';
    }

    statusEl.textContent = statusText;
    statusEl.dataset.error = statusError ? '1' : '0';

    renderResults();
    renderPresets();
  }

  function applyLoadedBuild(
    input: {
      name: string;
      classCode: CharacterClassCode;
      realmKey: PlannerRealmKey;
      level: number;
      resets: number;
      stats: StatAllocation;
    },
    successEn: string,
    successVi: string,
  ): boolean {
    const targetRealm: PlannerRealmKey = REALMS.some((r) => r.key === input.realmKey) ? input.realmKey : 's6';
    if (!isClassAllowedOnRealm(input.classCode, targetRealm)) {
      const profile = CLASS_PROFILES[input.classCode];
      const realmDef = REALMS.find((r) => r.key === targetRealm);
      const clsLabel = profile ? (locale === 'vi' ? profile.labelVi : profile.labelEn) : input.classCode;
      const realmLabel = realmDef ? (locale === 'vi' ? realmDef.vi : realmDef.en) : targetRealm;
      setStatus(
        t(`${clsLabel} does not exist in ${realmLabel}.`, `${clsLabel} không có trong ${realmLabel}.`),
        true,
      );
      return false;
    }
    realmKey = targetRealm;
    hostConfig = loadCachedRealmConfig(safeStorage(), realmKey);
    classCode = input.classCode;
    level = Math.min(input.level, effectiveMaxLevel());
    resets = input.resets;
    buildName = input.name;
    stats = normalizeStatsForClass(classCode, input.stats);
    setStatus(t(successEn, successVi));
    renderAll();
    void syncHostConfigForRealm(realmKey);
    return true;
  }

  function applyShareCode(raw: string): boolean {
    const decoded = decodeShareCode(raw.trim());
    if (!decoded.ok || !decoded.preset) {
      setStatus(decoded.message[locale], true);
      return false;
    }
    return applyLoadedBuild(decoded.preset, 'Imported build code.', 'Đã nhập mã bản phối.');
  }

  root.querySelectorAll<HTMLButtonElement>('.bp-lang-btn').forEach((btn) => {
    btn.addEventListener('click', () => {
      const next: PlannerLocale = btn.dataset.bpLang === 'vi' ? 'vi' : 'en';
      if (next === locale) return;
      locale = next;
      options.onLocaleChange?.(locale);
      renderAll();
    });
  });

  classSelect.addEventListener('change', () => {
    const next = classSelect.value as CharacterClassCode;
    if (!isClassAllowedOnRealm(next, realmKey)) return;
    classCode = next;
    stats = resetBuildToBase(classCode);
    setStatus('');
    renderAll();
  });

  levelInput.addEventListener('input', () => {
    const maxLv = effectiveMaxLevel();
    const parsed = Number.parseInt(levelInput.value, 10);
    level = Number.isFinite(parsed) ? Math.max(1, Math.min(maxLv, parsed)) : 1;
    renderResults();
  });

  resetsInput.addEventListener('input', () => {
    const parsed = Number.parseInt(resetsInput.value, 10);
    resets = Number.isFinite(parsed) ? Math.max(0, Math.min(500, parsed)) : 0;
    renderResults();
  });

  for (const input of statInputs) {
    input.addEventListener('input', () => {
      const key = input.dataset.stat as keyof StatAllocation;
      const parsed = Number.parseInt(input.value, 10);
      stats[key] = Number.isFinite(parsed) ? Math.max(0, Math.min(32767, parsed)) : 0;
      renderResults();
    });
  }

  nameInput.addEventListener('input', () => {
    buildName = nameInput.value;
    renderResults();
  });

  el('.bp-reset').addEventListener('click', () => {
    stats = resetBuildToBase(classCode);
    setStatus(t('Stats reset to class base.', 'Đã đặt lại về chỉ số gốc.'));
    renderAll();
  });

  el('.bp-save').addEventListener('click', () => {
    const id = `preset-${realmKey}-${classCode}-${Date.now()}`;
    const res = saveLocalPreset(safeStorage(), {
      id,
      name: buildName || `${classCode} Lv.${level}`,
      classCode,
      realmKey,
      level,
      resets,
      stats,
    });
    setStatus(res.message[locale], !res.ok);
    renderPresets();
  });

  el('.bp-copy-code').addEventListener('click', async () => {
    const copied = await copyTextWithFallback(codeInput.value);
    setStatus(
      copied
        ? t('Share code copied.', 'Đã sao chép mã chia sẻ.')
        : t('Copy failed; select the code manually.', 'Không sao chép được; hãy chọn mã thủ công.'),
      !copied,
    );
  });

  el('.bp-import-code').addEventListener('click', () => {
    const entered = window.prompt(t('Paste hnmo-b1 share code:', 'Dán mã chia sẻ hnmo-b1:'), codeInput.value);
    if (entered !== null) applyShareCode(entered);
  });

  if (options.initialCode) {
    applyShareCode(options.initialCode);
  } else {
    renderAll();
  }
  if (!options.deferInitialSync) {
    void syncHostConfigForRealm(realmKey);
  }

  return {
    setLocale(next: PlannerLocale) {
      locale = next === 'vi' ? 'vi' : 'en';
      renderAll();
    },
    setAvailableRealms(realms: readonly PlannerRealmKey[]) {
      const filtered = REALMS.map((r) => r.key).filter((k) => realms.includes(k));
      if (filtered.length > 0) {
        allowedRealms = filtered;
        if (!allowedRealms.includes(realmKey)) {
          realmKey = allowedRealms[0];
          hostConfig = loadCachedRealmConfig(safeStorage(), realmKey);
          if (!isClassAllowedOnRealm(classCode, realmKey)) {
            classCode = getAllowedClassesForRealm(realmKey)[0] ?? 'DK';
            stats = resetBuildToBase(classCode);
          }
          const maxLv = effectiveMaxLevel();
          if (level > maxLv) level = maxLv;
        }
      }
      renderAll();
      void syncHostConfigForRealm(realmKey);
    },
    applyShareCode,
  };
}
