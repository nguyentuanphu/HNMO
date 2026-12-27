/**
 * Precheck for the CashShop live E2E flow:
 * - On Classic: CashShop stays disabled.
 * - On S6/S9 when host closing-mode (unlinked Hub) or host config sets body.hnmo-no-cash-shop for a 0-coin/0-item account,
 *   the X key intentionally opens nothing, so skip the purchase flow rather than timing out waiting 90s for #panel.
 */
export function cashShopPrecheckAction({ seasonColumn, cashShopAvailable, hasNoCashShopClass }) {
  if (seasonColumn === 'classic') return 'verify-disabled';
  if (!cashShopAvailable && hasNoCashShopClass) return 'skip-hidden';
  return 'open-and-buy';
}

/**
 * Selects which Chaos Castle contestant survived and received the winner's ground drop reward.
 * Prefers an explicit completed result ("You have successfully completed the quest."), falling back to `!failed && inCc`.
 */
export function pickChaosCastleWinner(candidates) {
  const completed = candidates.find((c) => c.completed);
  if (completed) return completed.id;
  const surviving = candidates.find((c) => !c.failed && c.inCc);
  return surviving ? surviving.id : null;
}
