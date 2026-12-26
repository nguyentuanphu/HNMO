// The amount of zen typed for a trade or a store price (GameLogic/Items/ZenAmount.h on the desktop).

/** Most zen an inventory holds by default on the server (GameConfiguration.MaximumInventoryMoney). */
export const MAX_ZEN = 2_147_483_647;

/** The digits of the longest amount worth typing. */
export const ZEN_DIGITS = String(MAX_ZEN).length;

/** The typed amount: its digits only, at most MAX_ZEN; 0 for an empty text. */
export function parseZenAmount(text: string): number {
  return Math.min(Number(text.replace(/[^0-9]/g, '')) || 0, MAX_ZEN);
}
