export const Q4_V7_DOCS = [
  { doc: 'mu_helper_config', suffix: 'tab-extras', model: { active_tab: 3 } },
  { doc: 'mu_helper_config', suffix: 'tab-ultimate', model: { active_tab: 4 } },
  { doc: 'ultimate_autoplay_window' },
  { doc: 'hnmo_onboarding' },
  { doc: 'guide_window' },
  { doc: 'hnmo_missions' },
  { doc: 'timetable_window' },
  { doc: 'hnmo_world_bosses' },
  { doc: 'hnmo_top_races' },
  { doc: 'lucky_number_window' },
  { doc: 'jewel_bank_window' },
  { doc: 'market_window' },
  { doc: 'escrow_window' },
  { doc: 'leftovers_window' },
  { doc: 'gift_box_window' },
  { doc: 'hnmo_gift_codes' },
  { doc: 'hnmo_community' },
  { doc: 'marriage_window' },
  { doc: 'hnmo_guild_levels' },
  { doc: 'party_options_window' },
  { doc: 'arena_window' },
  { doc: 'season_plan_window' },
  { doc: 'mount_chain_window' },
  { doc: 'vip_window' },
  { doc: 'bug_report_window' },
  { doc: 'news_window' },
  { doc: 'settings_window' },
  { doc: 'add_stats_window' },
  { doc: 'topup_milestones_window' },
];

export const Q4_EXPECTED_COMBINATIONS = Q4_V7_DOCS.length * 2 * 2; // 29 * 2 locales * 2 viewports = 116

export function computeHpRatio(hero) {
  if (!hero || typeof hero.hp !== 'number' || typeof hero.maxHp !== 'number' || hero.maxHp <= 0) {
    throw new Error('Missing hero or invalid maxHp');
  }
  return hero.hp / hero.maxHp;
}

export function validateQ1S9Realm(seasons, activeSeason) {
  if (seasons?.realms?.s9?.state !== 'ready') {
    throw new Error(`Season 9 realm is not ready (state=${String(seasons?.realms?.s9?.state ?? 'missing')})`);
  }
  if (activeSeason !== 's9') {
    throw new Error(`Active realm must be s9 (got ${String(activeSeason)})`);
  }
}

export function validateQ1CombatAndShop({
  killedCount,
  inventoryBeforeDrop,
  inventoryAfterDrop,
  currencyBeforeShop,
  currencyAfterShop,
  inventoryAfterShop,
  initialHpRatio,
  minHpRatio,
  recoveredHpRatio,
}) {
  if (!(killedCount >= 1)) {
    throw new Error(`Expected >= 1 monster kill, got ${killedCount}`);
  }
  if (!(inventoryAfterDrop > inventoryBeforeDrop)) {
    throw new Error(`Expected drop pickup to increase inventory (${inventoryBeforeDrop} -> ${inventoryAfterDrop})`);
  }
  if (!(currencyAfterShop < currencyBeforeShop)) {
    throw new Error(`Expected shop purchase to spend currency (${currencyBeforeShop} -> ${currencyAfterShop})`);
  }
  if (!(inventoryAfterShop > inventoryAfterDrop)) {
    throw new Error(`Expected shop purchase to add item (${inventoryAfterDrop} -> ${inventoryAfterShop})`);
  }
  if (!(minHpRatio < initialHpRatio)) {
    throw new Error(`Expected HP to drop in combat (${initialHpRatio} -> ${minHpRatio})`);
  }
  if (!(recoveredHpRatio > minHpRatio)) {
    throw new Error(`Expected HP to recover after drop (${minHpRatio} -> ${recoveredHpRatio})`);
  }
}

export function validateQ4DocumentResult(res, label) {
  if (!res?.ok) {
    throw new Error(`${label}: failed to open (${res?.error ?? 'unknown'})`);
  }
  if (!res.localeApplied) {
    throw new Error(`${label}: locale did not take effect`);
  }
  if (!res.themeApplied) {
    throw new Error(`${label}: expected theme styles were not applied`);
  }
  if (!res.inViewport) {
    throw new Error(`${label}: zero-sized or outside viewport`);
  }
  if (Array.isArray(res.unresolved) && res.unresolved.length > 0) {
    throw new Error(`${label}: unresolved bindings: ${res.unresolved.join(', ')}`);
  }
  if (Array.isArray(res.clipped) && res.clipped.length > 0) {
    throw new Error(`${label}: clipped labels: ${res.clipped.join(', ')}`);
  }
  if (Array.isArray(res.overlaps) && res.overlaps.length > 0) {
    throw new Error(`${label}: overlapping controls: ${res.overlaps.join(', ')}`);
  }
}

export function validateQ4Matrix(checkedCount, expectedCount = Q4_EXPECTED_COMBINATIONS) {
  if (checkedCount !== expectedCount) {
    throw new Error(`Expected ${expectedCount} Q4 combinations checked, got ${checkedCount}`);
  }
}
