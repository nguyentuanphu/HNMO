export function cashShopPrecheckAction(input: {
  seasonColumn: string;
  cashShopAvailable: boolean;
  hasNoCashShopClass: boolean;
}): 'verify-disabled' | 'skip-hidden' | 'open-and-buy';

export function pickChaosCastleWinner<T extends string>(candidates: readonly {
  id: T;
  completed: boolean;
  failed: boolean;
  inCc: boolean;
}[]): T | null;
