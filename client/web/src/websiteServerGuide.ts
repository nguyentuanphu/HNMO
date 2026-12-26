import { coinName } from './coinNames.js';
import { parseServerGuide, type ServerGuideFacts, type ServerGuideView, type GuideRealmRules, type GuideVip, type ServerGuideExtras } from './websiteServerGuideModels.js';
import { serverGuideCopy, type ServerGuideText } from './websiteServerGuideCopy.js';
import { getHostTimeZone } from './hostTimeZone.js';
import type { GuideCraft, GuideLoot } from './websiteServerGuideModels.js';
import { appendRequestedSeason, appendSeasonToUrl, parseLaunchSeason } from './launchSeason.js';

const root = document.getElementById('server-guide');
const selector = document.getElementById('server');
const realmRuleList = document.getElementById('realm-rules');
const REFRESH_INTERVAL_MS = 30_000;
const SECONDS_PER_MINUTE = 60;
let snapshot: ServerGuideView | null = null;
let pending = false;
let loadedFrom = '';
/** The chosen server's address for its rules: a season with its own program has its own rules (data-program, website.ts). */
function guideUrl(): string {
  const chosen = selector instanceof HTMLSelectElement ? selector.selectedOptions[0] : undefined;
  return chosen ? appendSeasonToUrl('/website/server-guide', parseLaunchSeason(chosen.dataset.program)) : appendRequestedSeason('/website/server-guide');
}
function vi(): boolean { return document.documentElement.lang === 'vi'; }
function t(key: ServerGuideText, ...values: (string | number)[]): string {
  return values.reduce<string>((copy, value, index) => copy.replaceAll(`{${index}}`, String(value)), serverGuideCopy[key][vi() ? 1 : 0]);
}
function node<K extends keyof HTMLElementTagNameMap>(tag: K, text = ''): HTMLElementTagNameMap[K] { const item = document.createElement(tag); item.textContent = text; return item; }
function card(key: ServerGuideText): HTMLElement { const result = node('article'); result.className = 'server-guide-card'; result.append(node('h3', t(key))); return result; }
function line(parent: HTMLElement, key: ServerGuideText, ...values: (string | number)[]): void { parent.append(node('p', t(key, ...values))); }
function name(value: { nameEn: string; nameVi: string }): string { return (vi() ? value.nameVi : value.nameEn) || t('unknown'); }
const COLLAPSE_ROW_THRESHOLD = 5;
type GuideCellValue = string | number | HTMLElement | (() => HTMLElement);
function buildGuideTable(labels: ServerGuideText[], rows: GuideCellValue[][], captionKey?: ServerGuideText): HTMLElement {
  const scroll = node('div'); scroll.className = 'server-guide-scroll'; scroll.tabIndex = 0; scroll.setAttribute('role', 'region');
  if (captionKey) scroll.setAttribute('aria-label', t(captionKey));
  const table = node('table'); const thead = node('thead'); const head = node('tr');
  for (const label of labels) { const cell = node('th', t(label)); cell.scope = 'col'; head.append(cell); }
  thead.append(head); table.append(thead);
  const tbody = node('tbody');
  for (const values of rows) {
    const row = node('tr');
    values.forEach((value, index) => {
      const cell = node('td');
      const labelKey = labels[index];
      if (labelKey) cell.dataset.label = t(labelKey);
      cell.append(typeof value === 'function' ? value() : value instanceof HTMLElement ? value.cloneNode(true) : String(value));
      row.append(cell);
    });
    tbody.append(row);
  }
  table.append(tbody);
  scroll.append(table);
  return scroll;
}
function table(labels: ServerGuideText[], rows: GuideCellValue[][], captionKey?: ServerGuideText): HTMLElement {
  const full = buildGuideTable(labels, rows, captionKey);
  if (rows.length <= COLLAPSE_ROW_THRESHOLD) return full;
  const wrap = node('div');
  wrap.className = 'server-guide-collapsible';
  const preview = buildGuideTable(labels, rows.slice(0, COLLAPSE_ROW_THRESHOLD), captionKey);
  preview.classList.add('server-guide-preview');
  const details = node('details');
  details.className = 'server-guide-details';
  const summary = node('summary', t('showMore'));
  details.addEventListener('toggle', () => {
    summary.textContent = details.open ? t('showLess') : t('showMore');
  });
  details.append(summary, full);
  wrap.append(preview, details);
  return wrap;
}
function progression(facts: ServerGuideFacts): HTMLElement {
  const result = card('classes');
  result.append(table(['class', 'creation', 'shield', 'master'], facts.classes.map(item => [name(item), item.requiredLevel, t(item.shieldConfigured ? 'yes' : 'no'), item.maximumMasterTier ?? t('unknown')])));
  return result;
}
function helper(facts: ServerGuideFacts): HTMLElement {
  const result = card('helper'); const value = facts.helper;
  if (!value) { result.append(node('p', t('unknown'))); return result; }
  line(result, 'helperLevels', value.minLevel, value.maxLevel, value.vipMinLevel);
  line(result, 'helperCost', value.costPerStage.join(' / '), value.payIntervalSeconds); return result;
}
function storage(facts: ServerGuideFacts): HTMLElement {
  const result = card('storage');
  line(result, 'bagZen', facts.maximumInventoryMoney); line(result, 'vaultZen', facts.maximumVaultMoney);
  if (facts.inventory) line(result, 'bagExtensions', facts.inventory.maximumExtensions);
  if (facts.vault) {
    line(result, 'vaultPages', facts.vault.defaultVaultCount, facts.vault.vipExtraVaults, facts.vault.maxVaultsPerAccount);
    if (facts.vault.purchaseExtraVaultCost > 0) line(result, 'vaultBuy', facts.vault.purchaseExtraVaultCost, coinName(facts.vault.purchaseCoinType));
    else line(result, 'vaultBuyOff');
  }
  return result;
}
function party(facts: ServerGuideFacts): HTMLElement {
  const result = card('party'); line(result, 'partyNote');
  result.append(table(['members', 'normal', 'mixed'], facts.partyExperience.map(item => [item.size, `${item.percent}%`, `${item.differentClassesPercent > 0 ? item.differentClassesPercent : item.percent}%`])));
  return result;
}
function vipLevel(level: GuideVip): HTMLElement {
  const result = node('div'); result.className = 'server-guide-offer'; result.append(node('h4', name(level)));
  if (level.experiencePercent > 0) line(result, 'expBenefit', level.experiencePercent);
  if (level.zenPercent > 0) line(result, 'zenBenefit', level.zenPercent);
  if (level.dailyCoins > 0) line(result, 'dailyBenefit', level.dailyCoins, coinName(level.dailyCoinType));
  for (const offer of level.offers) line(result, 'offer', offer.days, offer.price, coinName(offer.coinType));
  return result;
}
function vip(facts: ServerGuideFacts): HTMLElement {
  const result = card('vip');
  if (!facts.vip.length) { line(result, 'vipOff'); return result; }
  for (const level of facts.vip) result.append(vipLevel(level));
  const link = node('a', t('manageVip')); link.href = '/account.html#vip'; link.title = t('manageVip'); result.append(link); return result;
}
function catalog(facts: ServerGuideFacts): HTMLElement {
  const result = card('catalog');
  const products = facts.catalog.products;
  if (!products?.length) { line(result, 'catalogOff'); return result; }
  result.append(table(['item', 'quantity', 'price', 'duration'], products.map(item => [`${name(item)} +${item.itemLevel}`, item.quantity, `${item.price} ${coinName(item.coinType)}${item.bundle ? ` (${t('bundle')})` : ''}`, catalogDuration(item.durationSeconds)])));
  line(result, 'bundleNote'); if (facts.catalog.truncated) line(result, 'catalogBound'); return result;
}
function catalogDuration(seconds: number): string {
  if (seconds === 0) return t('permanent');
  const units = [['day', 86400], ['hour', 3600], ['minute', 60], ['second', 1]] as const;
  const [unit, divisor] = units.find(([, size]) => seconds % size === 0) ?? units[3];
  return new Intl.NumberFormat(vi() ? 'vi-VN' : 'en-AU', { style: 'unit', unit, unitDisplay: 'long' }).format(seconds / divisor);
}
function policies(view: ServerGuideView): HTMLElement {
  const result = card('policies');
  for (const [key, lines] of [['clientRules', view.clientRules], ['notForSale', view.notForSale]] as const) {
    result.append(node('h4', t(key))); const content = lines[vi() ? 'vi' : 'en'];
    if (!content.trim()) { line(result, 'unpublished'); continue; }
    const list = node('ul'); for (const text of content.split(/\r?\n/).filter(value => value.trim())) list.append(node('li', text)); result.append(list);
  }
  return result;
}
function systems(extras: ServerGuideExtras): HTMLElement {
  const result = card('systems');
  line(result, 'antiCheat', t(extras.systems.antiCheatEnabled ? 'yes' : 'no'));
  line(result, 'activityLog', t(extras.systems.activityLogEnabled ? 'yes' : 'no'));
  if (extras.systems.activityLogEnabled && extras.systems.onlyValuableDrops) line(result, 'valuableOnly');
  line(result, 'recordingNote');
  if (extras.availability) {
    line(result, 'systemHelper', t(extras.availability.helper ? 'yes' : 'no'));
    line(result, 'systemVip', t(extras.availability.vip ? 'yes' : 'no'));
    line(result, 'systemVault', t(extras.availability.multiVault ? 'yes' : 'no'));
    line(result, 'systemShop', t(extras.availability.shop ? 'yes' : 'no'));
  }
  return result;
}
function quests(extras: ServerGuideExtras): HTMLElement {
  const result = card('quests');
  if (!extras.quests.length) { line(result, 'questEmpty'); return result; }
  const grouped = new Map<string, { title: string; npc: string; cls: string; minLvl: number; maxLvl: number; infiniteMax: boolean; cost: number; count: number }>();
  for (const quest of extras.quests) {
    const title = name(quest);
    const npc = vi() ? quest.npcVi : quest.npcEn;
    const cls = (vi() ? quest.classVi : quest.classEn) || t('allClasses');
    const key = `${title}\0${npc}\0${cls}\0${quest.requiredStartMoney}`;
    const existing = grouped.get(key);
    if (existing) {
      existing.minLvl = Math.min(existing.minLvl, quest.minimumLevel);
      if (quest.maximumLevel <= 0) existing.infiniteMax = true;
      else existing.maxLvl = Math.max(existing.maxLvl, quest.maximumLevel);
      existing.count += 1;
    } else {
      grouped.set(key, { title, npc, cls, minLvl: quest.minimumLevel, maxLvl: quest.maximumLevel, infiniteMax: quest.maximumLevel <= 0, cost: quest.requiredStartMoney, count: 1 });
    }
  }
  result.append(table(['quests', 'npc', 'class', 'levels', 'cost'], [...grouped.values()].map(q => [
    q.count > 1 ? `${q.title} (×${q.count})` : q.title, q.npc, q.cls,
    `${q.minLvl}–${q.infiniteMax ? '∞' : q.maxLvl}`, q.cost,
  ])));
  if (extras.questsTruncated) line(result, 'moreRows'); return result;
}
function formatIngredientText(count: string, choices: string, minLvl: number, maxLvl: number): string {
  if (minLvl === 0 && maxLvl === 0) return t('ingredientRowNoLevel', count, choices);
  if (minLvl === maxLvl) return t('ingredientRowSingleLevel', count, choices, minLvl);
  return t('ingredientRow', count, choices, minLvl, maxLvl);
}
function formatIngredientOptions(options: NonNullable<GuideCraft['ingredients']>[number]['options']): string[] {
  const seen = new Set<string>();
  const out: string[] = [];
  for (const option of options) {
    const label = name(option).trim();
    if (!label || /^option$/i.test(label) || seen.has(label)) continue;
    seen.add(label);
    out.push(label);
  }
  return out;
}
function ingredients(recipe: GuideCraft): HTMLElement {
  if (!recipe.ingredients) return node('span', t('unknown'));
  if (!recipe.ingredients.length) return node('span', t('noIngredients'));
  const list = node('ul');
  const seenRows = new Set<string>();
  for (const ingredient of recipe.ingredients) {
    const count = ingredient.maximumAmount === 0 ? t('ingredientCountUnlimited', ingredient.minimumAmount)
      : ingredient.minimumAmount === ingredient.maximumAmount ? String(ingredient.minimumAmount)
        : `${ingredient.minimumAmount}–${ingredient.maximumAmount}`;
    const choices = ingredient.anyItem ? t('anyIngredient')
      : ingredient.items.length ? [...new Set(ingredient.items.map(name))].join(', ') : t('inactiveIngredients');
    const text = formatIngredientText(count, choices, ingredient.minimumItemLevel, ingredient.maximumItemLevel);
    const options = formatIngredientOptions(ingredient.options);
    const rowKey = `${text}\0${options.join(',')}`;
    if (seenRows.has(rowKey)) continue;
    seenRows.add(rowKey);
    const row = node('li', text);
    if (options.length) row.append(node('p', t('ingredientOptions', options.join(', '))));
    if (ingredient.choicesTruncated) row.append(node('p', t('ingredientMore')));
    list.append(row);
  }
  if (recipe.ingredientsTruncated) list.append(node('li', t('ingredientsMore')));
  return list;
}

function highestGear(loot: GuideLoot): HTMLElement {
  const result = card('highestGear');
  line(result, 'highestGearNote');
  if (!loot.gear.length) { line(result, 'gearEmpty'); return result; }
  result.append(table(['item', 'slot', 'acquisition'], loot.gear.map(item => {
    const source = (vi() ? item.sourceVi : item.sourceEn) || t('unknown');
    const map = (vi() ? item.mapVi : item.mapEn) || t('unknown');
    const location = item.source === 'catalog' ? t('catalogSource')
      : t(item.source === 'field' ? 'fieldSource' : 'merchantSource', source, map);
    return [`${name(item)} +${item.maximumLevel}`, (vi() ? item.slotVi : item.slotEn) || t('unknown'), location];
  })));
  if (loot.gearTruncated) line(result, 'moreRows');
  return result;
}

function dropAnalysis(loot: GuideLoot): HTMLElement {
  const result = card('dropAnalysis');
  line(result, 'dropAnalysisNote');
  if (!loot.groups.length) { line(result, 'dropAnalysisEmpty'); return result; }
  const percent = new Intl.NumberFormat(vi() ? 'vi-VN' : 'en-AU', { style: 'percent', maximumSignificantDigits: 8 });
  result.append(table(['dropGroup', 'groupChance'], loot.groups.map(group => [
    name(group),
    group.minimumChance === group.maximumChance
      ? percent.format(group.minimumChance)
      : `${percent.format(group.minimumChance)}–${percent.format(group.maximumChance)}`,
  ])));
  if (loot.groupsTruncated) line(result, 'moreRows');
  return result;
}
function crafting(extras: ServerGuideExtras): HTMLElement {
  const result = card('crafting'); line(result, 'craftingNote');
  if (!extras.crafts.length) { line(result, 'craftEmpty'); return result; }
  const grouped = new Map<string, { recipeName: string; items: string[]; npc: string; chanceStr: string; price: string; recipe: GuideCraft }>();
  for (const recipe of extras.crafts) {
    const recipeName = name(recipe);
    const levelRange = recipe.randomMinimumLevel === 0 && recipe.randomMaximumLevel === 0 ? ''
      : recipe.randomMinimumLevel === recipe.randomMaximumLevel ? ` +${recipe.randomMinimumLevel}`
        : ` +${recipe.randomMinimumLevel}–${recipe.randomMaximumLevel}`;
    const item = recipe.upgrade ? t('upgrade', recipe.addLevel) : `${vi() ? recipe.itemVi : recipe.itemEn}${levelRange}`;
    const excellent = recipe.excellentChance !== null && recipe.excellentChance > 0 ? ` ${t('excellentResult', recipe.excellentChance, recipe.maximumExcellentOptions)}` : '';
    const chance = recipe.basePercent === null ? t('dynamicRate') : `${recipe.basePercent}%`;
    const chanceStr = `${chance} / ${recipe.maximumPercent}%`;
    const price = recipe.zenPerFinalPercentage > 0 ? t('costFormula', recipe.fixedZen, recipe.zenPerFinalPercentage) : String(recipe.fixedZen);
    const npc = vi() ? recipe.npcVi : recipe.npcEn;
    const ingredientsEl = ingredients(recipe);
    const key = `${recipeName}\0${npc}\0${chanceStr}\0${price}\0${ingredientsEl.textContent ?? ''}`;
    const entry = grouped.get(key);
    const itemText = `${item}${excellent}`;
    if (entry) {
      if (!entry.items.includes(itemText)) entry.items.push(itemText);
    } else {
      grouped.set(key, { recipeName, items: [itemText], npc, chanceStr, price, recipe });
    }
  }
  result.append(table(['result', 'npc', 'chance', 'cost', 'ingredients'], [...grouped.values()].map(g => {
    const summary = g.items.length > 4 ? `${g.items.slice(0, 4).join(', ')} (+${g.items.length - 4})` : g.items.join(', ');
    return [`${g.recipeName}: ${summary}`, g.npc, g.chanceStr, g.price, () => ingredients(g.recipe)];
  })));
  if (extras.craftsTruncated) line(result, 'moreRows'); return result;
}

function formatDuration(seconds: number): string {
  const wholeMinutes = seconds % SECONDS_PER_MINUTE === 0;
  return new Intl.NumberFormat(vi() ? 'vi-VN' : 'en-AU', {
    style: 'unit', unit: wholeMinutes ? 'minute' : 'second', unitDisplay: 'long',
  }).format(wholeMinutes ? seconds / SECONDS_PER_MINUTE : seconds);
}

function renderRealmRules(rules: GuideRealmRules | undefined): void {
  if (!realmRuleList) return;
  const lines: string[] = [];
  if (rules) {
    lines.push(rules.guildCreationMinimumLevel === 0
      ? t('guildCreationAnyLevel')
      : t('guildCreationLevel', rules.guildCreationMinimumLevel));
    if (rules.bloodCastle) {
      const { minimumSeconds, maximumSeconds } = rules.bloodCastle;
      lines.push(minimumSeconds === maximumSeconds
        ? t('bloodCastleDuration', formatDuration(minimumSeconds))
        : t('bloodCastleDurationRange', formatDuration(minimumSeconds), formatDuration(maximumSeconds)));
    }
  }
  lines.push(t('miniGameEntry'), t('questNpc'), t('fieldMonsters'), t('rateEvents'));
  realmRuleList.replaceChildren(...lines.map(text => node('li', text)));
}

function render(): void {
  if (!root) return;
  const heading = node('div'); heading.className = 'section-head'; const title = node('div'); title.append(node('h2', t('title')), node('p', t('source')));
  const refresh = node('button', t('refresh')); refresh.type = 'button'; refresh.disabled = pending; refresh.title = t('refreshHint'); refresh.onclick = () => { void update(); };
  heading.append(title, refresh); root.replaceChildren(heading);
  const id = selector instanceof HTMLSelectElement ? selector.value.split(':').pop() ?? '' : ''; // "season:id"
  const server = id ? snapshot?.servers.find(item => String(item.id) === id) : snapshot?.servers[0];
  renderRealmRules(id ? server?.realmRules : undefined);
  if (!server || !snapshot) { const error = node('p', t('unavailable')); error.setAttribute('role', 'status'); root.append(error); return; }
  const grid = node('div'); grid.className = 'server-guide-grid';
  grid.append(progression(server.facts), helper(server.facts), storage(server.facts), party(server.facts), vip(server.facts), catalog(server.facts), policies(snapshot));
  if (server.extras) {
    grid.append(systems(server.extras), quests(server.extras), crafting(server.extras));
    if (server.extras.loot) grid.append(highestGear(server.extras.loot), dropAnalysis(server.extras.loot));
  }
  const time = new Intl.DateTimeFormat(vi() ? 'vi-VN' : 'en-AU', { timeZone: getHostTimeZone(), dateStyle: 'medium', timeStyle: 'short' }).format(new Date(snapshot.updatedAt));
  root.append(grid, node('p', t('updated', time)));
}
async function update(): Promise<void> {
  if (pending || !root) return;
  const url = guideUrl();
  if (url !== loadedFrom) snapshot = null; // another season's rules are never shown for this one
  loadedFrom = url; pending = true; render();
  try {
    const response = await fetch(url, { signal: AbortSignal.timeout(15_000) });
    if (!response.ok) throw new Error('server-guide-unavailable');
    const data: unknown = await response.json(); snapshot = parseServerGuide(data);
  } catch { snapshot = null; }
  finally { pending = false; followChoice(); }
}
function followChoice(): void {
  if (guideUrl() === loadedFrom) { render(); return; }
  snapshot = null;
  if (pending) render(); else void update(); // the running request calls this again when it ends
}
if (root) {
  new MutationObserver(render).observe(document.documentElement, { attributes: true, attributeFilter: ['lang'] });
  if (selector) { selector.addEventListener('change', followChoice); new MutationObserver(followChoice).observe(selector, { childList: true }); }
  document.addEventListener('visibilitychange', () => { if (!document.hidden) void update(); });
  setInterval(() => { if (!document.hidden) void update(); }, REFRESH_INTERVAL_MS);
  void update();
}
