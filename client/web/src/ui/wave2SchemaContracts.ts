// Contract-aligned Wave 2 Web Client helpers matching v1 JSON schemas:
// 1. client-hd-visuals-profile.schema.json (statBonus: 0, renderScale with UI 1.0x,
//    6.5 ms GPU / 12.5 ms wall p90 auto-fallback + respectUserLock)
// 2. autoplay-host-policy.schema.json (Classic 0.97d locked OFF, 8-category Smart Loot)
// 3. cross-host-venue-policy.schema.json (Cross-Host Giao Luu Arena fail-closed gate)
// Zero deps, strict TS.

export type ContractLocale = 'en' | 'vi';

// ---------- 1. HD Visuals Profile Contract (v1) ----------

export type ContractVisualProfileId = 'Classic' | 'Enhanced' | 'HD';

export const GPU_P90_BUDGET_MS = 6.5;
export const WALL_P90_BUDGET_MS = 12.5;
export const UI_NATIVE_SCALE_LOCKED = 1.0;

export interface HdVisualsContractInput {
  profileId: ContractVisualProfileId;
  renderScale: number;
  gpuP90Ms: number;
  wallP90Ms: number;
  respectUserLock: boolean;
  userLocked?: boolean;
}

export interface HdVisualsContractResult {
  schemaVersion: 1;
  profileId: ContractVisualProfileId;
  effectiveProfileId: ContractVisualProfileId;
  renderScale: number;
  uiNativeScaleLocked: 1.0;
  statBonus: 0;
  gpuP90BudgetMs: 6.5;
  wallP90BudgetMs: 12.5;
  respectUserLock: boolean;
  fallbackTriggered: boolean;
  reason?: string;
}

function clampRenderScale(profile: ContractVisualProfileId, raw: number): number {
  const min = profile === 'Classic' ? 0.5 : 0.67;
  if (!Number.isFinite(raw)) {
    return 1.0;
  }
  return Math.min(1.0, Math.max(min, Number(raw.toFixed(2))));
}

function stepDownProfile(profile: ContractVisualProfileId): ContractVisualProfileId {
  if (profile === 'HD') return 'Enhanced';
  return 'Classic';
}

export function evaluateHdVisualsContract(
  input: HdVisualsContractInput,
  locale: ContractLocale = 'en',
): HdVisualsContractResult {
  const overBudget =
    (Number.isFinite(input.gpuP90Ms) && input.gpuP90Ms > GPU_P90_BUDGET_MS) ||
    (Number.isFinite(input.wallP90Ms) && input.wallP90Ms > WALL_P90_BUDGET_MS);

  const canStepDown =
    overBudget && input.profileId !== 'Classic' && !(input.respectUserLock && input.userLocked);

  const effectiveProfileId = canStepDown ? stepDownProfile(input.profileId) : input.profileId;
  const renderScale = clampRenderScale(effectiveProfileId, input.renderScale);

  const reason = canStepDown
    ? locale === 'vi'
      ? `Vượt ngân sách khung hình (GPU p90 ${GPU_P90_BUDGET_MS}ms / Wall p90 ${WALL_P90_BUDGET_MS}ms); tự động giảm xuống ${effectiveProfileId}.`
      : `Exceeded frame budget (GPU p90 ${GPU_P90_BUDGET_MS}ms / Wall p90 ${WALL_P90_BUDGET_MS}ms); stepped down to ${effectiveProfileId}.`
    : undefined;

  return {
    schemaVersion: 1,
    profileId: input.profileId,
    effectiveProfileId,
    renderScale,
    uiNativeScaleLocked: UI_NATIVE_SCALE_LOCKED,
    statBonus: 0,
    gpuP90BudgetMs: GPU_P90_BUDGET_MS,
    wallP90BudgetMs: WALL_P90_BUDGET_MS,
    respectUserLock: input.respectUserLock,
    fallbackTriggered: canStepDown,
    reason,
  };
}

// ---------- 2. AutoPlay Host Policy & 8-Category Smart Loot Filter ----------

export type AutoPlayTierMode = 'Classic' | 'Standard' | 'Ultimate';

export type SmartLootCategory8 =
  | 'jewels'
  | 'excellent'
  | 'ancient'
  | 'socket'
  | 'eventItems'
  | 'zen'
  | 'boxOfKundun'
  | 'harmonyAnd380';

export const SMART_LOOT_CATEGORIES_8: readonly SmartLootCategory8[] = Object.freeze([
  'jewels',
  'excellent',
  'ancient',
  'socket',
  'eventItems',
  'zen',
  'boxOfKundun',
  'harmonyAnd380',
]);

export interface AutoPlayHostPolicyInput {
  realmKey: string;
  tierMode: AutoPlayTierMode;
  enabled: boolean;
  offAttackEnabled: boolean;
  enabledLootCategories?: readonly SmartLootCategory8[];
}

export interface AutoPlayHostPolicyResolved {
  schemaVersion: 1;
  realmKey: string;
  tierMode: AutoPlayTierMode;
  classicAutoPlayLockedOff: true;
  enabled: boolean;
  offAttackEnabled: boolean;
  smartLootCategories: SmartLootCategory8[];
  lockReason?: string;
}

export function resolveAutoPlayHostPolicy(
  input: AutoPlayHostPolicyInput,
  locale: ContractLocale = 'en',
): AutoPlayHostPolicyResolved {
  const realmKey = input.realmKey.trim().toLowerCase();
  const isClassic = realmKey === 'classic' || input.tierMode === 'Classic';

  const rawCategories = input.enabledLootCategories ?? SMART_LOOT_CATEGORIES_8;
  const deduped = SMART_LOOT_CATEGORIES_8.filter((cat) => rawCategories.includes(cat));

  if (isClassic) {
    return {
      schemaVersion: 1,
      realmKey,
      tierMode: input.tierMode,
      classicAutoPlayLockedOff: true,
      enabled: false,
      offAttackEnabled: false,
      smartLootCategories: [],
      lockReason:
        locale === 'vi'
          ? 'AutoPlay bị khóa TẮT trên máy chủ Classic 0.97d.'
          : 'AutoPlay is locked OFF on Classic 0.97d realms.',
    };
  }

  return {
    schemaVersion: 1,
    realmKey,
    tierMode: input.tierMode,
    classicAutoPlayLockedOff: true,
    enabled: Boolean(input.enabled),
    offAttackEnabled: Boolean(input.enabled && input.offAttackEnabled),
    smartLootCategories: Boolean(input.enabled) ? deduped : [],
  };
}

// ---------- 3. Cross-Host Giao Luu Arena Client UI Gate (fail-closed) ----------

export type HubMasterGateState = 'off' | 'pilot' | 'on';

export interface CrossHostVenueGateInput {
  hubMasterGateState?: HubMasterGateState | null;
  enabled?: boolean | null;
  hostOptInEnabled?: boolean | null;
  displayOnly?: boolean;
}

export interface CrossHostVenueGateResult {
  schemaVersion: 1;
  hubMasterGateState: HubMasterGateState;
  enabled: boolean;
  hostOptInEnabled: boolean;
  clientMenuVisible: boolean;
  disclaimer: 'display-only-cross-host-exhibition';
  label: string;
}

export function evaluateCrossHostVenueGate(
  input: CrossHostVenueGateInput | null | undefined,
  locale: ContractLocale = 'en',
): CrossHostVenueGateResult {
  const hubState: HubMasterGateState =
    input?.hubMasterGateState === 'pilot' || input?.hubMasterGateState === 'on'
      ? input.hubMasterGateState
      : 'off';

  // Fail-closed: Hub must be pilot/on, enabled must be true, AND hostOptInEnabled must be true.
  const hubAllows = hubState === 'pilot' || hubState === 'on';
  const enabled = hubAllows && input?.enabled === true;
  const hostOptInEnabled = enabled && input?.hostOptInEnabled === true;
  const clientMenuVisible = hubAllows && enabled && hostOptInEnabled;

  return {
    schemaVersion: 1,
    hubMasterGateState: hubState,
    enabled,
    hostOptInEnabled,
    clientMenuVisible,
    disclaimer: 'display-only-cross-host-exhibition',
    label:
      locale === 'vi'
        ? 'Đấu Trường Giao Lưu Liên Máy Chủ'
        : 'Cross-Host Exhibition Arena',
  };
}
