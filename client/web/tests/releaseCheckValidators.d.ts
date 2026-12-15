export interface Q4DocEntry {
  doc: string;
  suffix?: string;
  model?: Record<string, unknown>;
}

export interface Q4DocumentResult {
  ok: boolean;
  error?: string;
  inViewport: boolean;
  localeApplied: boolean;
  themeApplied: boolean;
  unresolved: string[];
  clipped: string[];
  overlaps: string[];
}

export declare const Q4_V7_DOCS: readonly Q4DocEntry[];
export declare const Q4_EXPECTED_COMBINATIONS: number;

export declare function computeHpRatio(hero: { hp?: number; maxHp?: number } | null | undefined): number;
export declare function validateQ1S9Realm(
  seasons: { realms?: { s9?: { state?: string } } } | null | undefined,
  activeSeason: string | null | undefined,
): void;
export declare function validateQ1CombatAndShop(metrics: {
  killedCount: number;
  inventoryBeforeDrop: number;
  inventoryAfterDrop: number;
  currencyBeforeShop: number;
  currencyAfterShop: number;
  inventoryAfterShop: number;
  initialHpRatio: number;
  minHpRatio: number;
  recoveredHpRatio: number;
}): void;
export declare function validateQ4DocumentResult(res: Q4DocumentResult, label: string): void;
export declare function validateQ4Matrix(checkedCount: number, expectedCount?: number): void;
