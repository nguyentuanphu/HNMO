// Deterministic Master Skill Tree client validator enforcing class filtering,
// rank-10 previous-tier unlock rules, explicit skill prerequisites, max-level
// preview clamping (never max+1), and localized EN + VI lock-reason tooltips.
// Zero deps, strict TS.

export type MasterLocale = 'en' | 'vi';

export interface MasterSkillNode {
  readonly id: number;
  readonly branch: number;
  readonly rank: number; // 1..9
  readonly maxLevel: number; // typically 10 or 20
  readonly costPerLevel?: number;
  readonly allowedClasses: readonly string[];
  readonly requiredSkillId?: number;
  readonly requiredSkillLevel?: number;
}

export interface MasterSkillState {
  readonly playerClass: string;
  readonly availablePoints: number;
  readonly levelsById: Readonly<Record<number, number>>;
}

export type MasterLockReason =
  | 'wrong-class'
  | 'previous-rank-locked'
  | 'prerequisite-not-met'
  | 'max-level-reached'
  | 'insufficient-points';

export interface MasterSkillEvaluation {
  canAllocate: boolean;
  currentLevel: number;
  nextLevelPreview: number; // strictly clamped to [0, maxLevel]
  maxLevel: number;
  cost: number;
  reason?: MasterLockReason;
  tooltip?: string;
}

export const RANK_UNLOCK_POINTS = 10;

export function getAllocatedLevel(
  state: MasterSkillState,
  skillId: number,
  maxLevel: number,
): number {
  const raw = state.levelsById[skillId] ?? 0;
  if (!Number.isFinite(raw)) {
    return 0;
  }
  return Math.min(Math.max(0, Math.trunc(maxLevel)), Math.max(0, Math.trunc(raw)));
}

export function clampPreviewLevel(currentLevel: number, maxLevel: number): number {
  const safeMax = Math.max(0, Math.trunc(maxLevel));
  const safeCurrent = Math.min(safeMax, Math.max(0, Math.trunc(currentLevel)));
  return Math.min(safeMax, safeCurrent + 1);
}

export function getPointsInBranchRank(
  nodes: readonly MasterSkillNode[],
  state: MasterSkillState,
  branch: number,
  rank: number,
): number {
  let total = 0;
  for (const node of nodes) {
    if (node.branch === branch && node.rank === rank) {
      total += getAllocatedLevel(state, node.id, node.maxLevel);
    }
  }
  return total;
}

function formatTooltip(
  reason: MasterLockReason,
  locale: MasterLocale,
  detail?: { rank?: number; requiredLevel?: number; cost?: number },
): string {
  const isVi = locale === 'vi';
  switch (reason) {
    case 'wrong-class':
      return isVi
        ? 'Kỹ năng này không dành cho hệ nhân vật của bạn.'
        : 'This skill is not available for your character class.';
    case 'previous-rank-locked':
      return isVi
        ? `Cần tối thiểu ${RANK_UNLOCK_POINTS} điểm ở bậc ${detail?.rank ?? 1} cùng nhánh để mở khóa.`
        : `Requires at least ${RANK_UNLOCK_POINTS} points in rank ${detail?.rank ?? 1} of this branch.`;
    case 'prerequisite-not-met':
      return isVi
        ? `Cần nâng kỹ năng điều kiện lên cấp ${detail?.requiredLevel ?? RANK_UNLOCK_POINTS}.`
        : `Requires prerequisite skill at level ${detail?.requiredLevel ?? RANK_UNLOCK_POINTS}.`;
    case 'max-level-reached':
      return isVi ? 'Đã đạt cấp tối đa.' : 'Maximum level reached.';
    case 'insufficient-points':
      return isVi
        ? `Không đủ điểm Master (cần ${detail?.cost ?? 1}).`
        : `Not enough Master points (requires ${detail?.cost ?? 1}).`;
  }
}

export function evaluateMasterSkill(
  node: MasterSkillNode,
  allNodes: readonly MasterSkillNode[],
  state: MasterSkillState,
  locale: MasterLocale = 'en',
): MasterSkillEvaluation {
  const safeMax = Math.max(0, Math.trunc(node.maxLevel));
  const currentLevel = getAllocatedLevel(state, node.id, safeMax);
  const nextLevelPreview = clampPreviewLevel(currentLevel, safeMax);
  const cost = Math.max(1, Math.trunc(node.costPerLevel ?? 1));

  if (!node.allowedClasses.includes(state.playerClass)) {
    return {
      canAllocate: false,
      currentLevel,
      nextLevelPreview,
      maxLevel: safeMax,
      cost,
      reason: 'wrong-class',
      tooltip: formatTooltip('wrong-class', locale),
    };
  }

  if (node.rank > 1) {
    const prevRank = node.rank - 1;
    const prevPoints = getPointsInBranchRank(allNodes, state, node.branch, prevRank);
    if (prevPoints < RANK_UNLOCK_POINTS) {
      return {
        canAllocate: false,
        currentLevel,
        nextLevelPreview,
        maxLevel: safeMax,
        cost,
        reason: 'previous-rank-locked',
        tooltip: formatTooltip('previous-rank-locked', locale, { rank: prevRank }),
      };
    }
  }

  if (node.requiredSkillId !== undefined) {
    const reqNode = allNodes.find((n) => n.id === node.requiredSkillId);
    const reqMax = reqNode ? reqNode.maxLevel : 20;
    const reqLevel = Math.max(1, Math.trunc(node.requiredSkillLevel ?? RANK_UNLOCK_POINTS));
    const currentReqLevel = getAllocatedLevel(state, node.requiredSkillId, reqMax);
    if (currentReqLevel < reqLevel) {
      return {
        canAllocate: false,
        currentLevel,
        nextLevelPreview,
        maxLevel: safeMax,
        cost,
        reason: 'prerequisite-not-met',
        tooltip: formatTooltip('prerequisite-not-met', locale, { requiredLevel: reqLevel }),
      };
    }
  }

  if (currentLevel >= safeMax) {
    return {
      canAllocate: false,
      currentLevel,
      nextLevelPreview: safeMax,
      maxLevel: safeMax,
      cost,
      reason: 'max-level-reached',
      tooltip: formatTooltip('max-level-reached', locale),
    };
  }

  if (!Number.isFinite(state.availablePoints) || Math.trunc(state.availablePoints) < cost) {
    return {
      canAllocate: false,
      currentLevel,
      nextLevelPreview,
      maxLevel: safeMax,
      cost,
      reason: 'insufficient-points',
      tooltip: formatTooltip('insufficient-points', locale, { cost }),
    };
  }

  return {
    canAllocate: true,
    currentLevel,
    nextLevelPreview,
    maxLevel: safeMax,
    cost,
  };
}
