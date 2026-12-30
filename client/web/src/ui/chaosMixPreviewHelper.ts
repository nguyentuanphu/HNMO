// Deterministic Chaos Machine mix-preview and material-guard helper (EN + VI).
// Shows required Bless/Soul/Chaos/Creation/Zen counts, clamped success-rate preview,
// Level-380 single-item warning, and <+4 weak-item refine-stone warning.
// Zero deps, strict TS.

export type ChaosLocale = 'en' | 'vi';

export type ChaosMixKind = 'itemUpgrade' | 'level380Option' | 'refineStone' | 'dinorant' | 'wing';

export interface MaterialCounts {
  bless: number;
  soul: number;
  chaos: number;
  creation: number;
  zen: number;
}

export interface ChaosMixInput {
  kind: ChaosMixKind;
  rawSuccessRate: number;
  provided: Partial<MaterialCounts>;
  targetItemCount?: number;
  itemLevel?: number;
  requiredOverride?: Partial<MaterialCounts>;
}

export type ChaosWarningCode =
  | 'missing-materials'
  | 'level380-single-item'
  | 'weak-refine-stone-item';

export interface ChaosWarning {
  code: ChaosWarningCode;
  message: string;
}

export interface MaterialDelta {
  key: keyof MaterialCounts;
  label: string;
  required: number;
  provided: number;
  missing: number;
}

export interface ChaosMixPreview {
  kind: ChaosMixKind;
  successRatePercent: number;
  canMix: boolean;
  materials: MaterialDelta[];
  warnings: ChaosWarning[];
}

const DEFAULT_REQUIREMENTS: Readonly<Record<ChaosMixKind, MaterialCounts>> = Object.freeze({
  itemUpgrade: { bless: 1, soul: 1, chaos: 1, creation: 0, zen: 2_000_000 },
  level380Option: { bless: 0, soul: 0, chaos: 0, creation: 0, zen: 10_000_000 },
  refineStone: { bless: 0, soul: 0, chaos: 0, creation: 0, zen: 0 },
  dinorant: { bless: 0, soul: 0, chaos: 1, creation: 0, zen: 500_000 },
  wing: { bless: 0, soul: 0, chaos: 1, creation: 1, zen: 5_000_000 },
});

const MATERIAL_LABELS: Readonly<Record<keyof MaterialCounts, { en: string; vi: string }>> =
  Object.freeze({
    bless: { en: 'Jewel of Bless', vi: 'Ngọc Ước Nguyện' },
    soul: { en: 'Jewel of Soul', vi: 'Ngọc Tâm Linh' },
    chaos: { en: 'Jewel of Chaos', vi: 'Ngọc Hỗn Nguyên' },
    creation: { en: 'Jewel of Creation', vi: 'Ngọc Sáng Tạo' },
    zen: { en: 'Zen', vi: 'Zen' },
  });

const MATERIAL_KEYS: readonly (keyof MaterialCounts)[] = [
  'bless',
  'soul',
  'chaos',
  'creation',
  'zen',
];

export function clampSuccessRate(rawRate: number): number {
  if (!Number.isFinite(rawRate)) {
    return 0;
  }
  return Math.min(100, Math.max(0, Math.round(rawRate)));
}

function safeCount(value: number | undefined): number {
  if (value === undefined || !Number.isFinite(value)) {
    return 0;
  }
  return Math.max(0, Math.trunc(value));
}

export function buildChaosMixPreview(
  input: ChaosMixInput,
  locale: ChaosLocale = 'en',
): ChaosMixPreview {
  const isVi = locale === 'vi';
  const baseReq = DEFAULT_REQUIREMENTS[input.kind];
  const req: MaterialCounts = {
    bless: safeCount(input.requiredOverride?.bless ?? baseReq.bless),
    soul: safeCount(input.requiredOverride?.soul ?? baseReq.soul),
    chaos: safeCount(input.requiredOverride?.chaos ?? baseReq.chaos),
    creation: safeCount(input.requiredOverride?.creation ?? baseReq.creation),
    zen: safeCount(input.requiredOverride?.zen ?? baseReq.zen),
  };

  const materials: MaterialDelta[] = MATERIAL_KEYS.map((key) => {
    const required = req[key];
    const provided = safeCount(input.provided[key]);
    const missing = Math.max(0, required - provided);
    return {
      key,
      label: MATERIAL_LABELS[key][locale],
      required,
      provided,
      missing,
    };
  });

  const warnings: ChaosWarning[] = [];
  const hasMissing = materials.some((m) => m.missing > 0);
  if (hasMissing) {
    warnings.push({
      code: 'missing-materials',
      message: isVi
        ? 'Thiếu nguyên liệu hoặc Zen để tiến hành ép đồ.'
        : 'Missing required jewels or Zen for this combination.',
    });
  }

  if (input.kind === 'level380Option' && (input.targetItemCount ?? 0) !== 1) {
    warnings.push({
      code: 'level380-single-item',
      message: isVi
        ? 'Ép dòng cấp 380 chỉ chấp nhận đúng 1 trang bị mỗi lần.'
        : 'Level 380 option mix accepts exactly 1 item at a time.',
    });
  }

  if (input.kind === 'refineStone' && input.itemLevel !== undefined && input.itemLevel < 4) {
    warnings.push({
      code: 'weak-refine-stone-item',
      message: isVi
        ? 'Trang bị dưới +4 chỉ tạo được Đá Tinh Luyện cấp thấp.'
        : 'Items below +4 yield Lower Refining Stones only.',
    });
  }

  const blocked =
    hasMissing || (input.kind === 'level380Option' && (input.targetItemCount ?? 0) !== 1);

  return {
    kind: input.kind,
    successRatePercent: clampSuccessRate(input.rawSuccessRate),
    canMix: !blocked,
    materials,
    warnings,
  };
}
