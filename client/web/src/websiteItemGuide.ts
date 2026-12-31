import { currentLanguage, onLanguageChange } from './i18n.js';
import { websiteServerName } from './websiteServerName.js';
import { appendRequestedSeason } from './launchSeason.js';

type Name = { en: string | null; vi: string | null };
type ItemChoice = { number: number; name: Name };
type RecipeChoice = { index: number; name: Name; npc: Name };
type Item = ItemChoice & {
  slot: Name | null; maximumItemLevel: number; dropsFromMonsters: boolean; minimumMonsterLevel: number; maximumDropLevel: number | null;
  classes: Name[]; requirements: { attribute: string; value: number; minimumItemLevel: number | null }[];
  sources: { map: Name; monster: Name; level: number | null; monsterPool: boolean; mapPool: boolean }[]; sourcesTruncated: boolean;
  worldPools: { name: Name; minimumMonsterLevel: number | null; maximumMonsterLevel: number | null }[];
  contents: { sourceLevel: number; requiredCharacterLevel: number; pools: { kind: string; money: number | null; minimumLevel: number; maximumLevel: number; items: Name[] }[] }[];
  foundInBoxes: { name: Name; level: number }[];
};
type Mix = RecipeChoice & {
  maps: Name[]; settings: null | {
    basePercent: number | null; maximumPercent: number; npcPriceDivisor: number | null; fixedZen: number; zenPerFinalPercentage: number;
    ingredients: { items: Name[]; acceptsAnyItem: boolean; minimumAmount: number; maximumAmount: number; minimumItemLevel: number; maximumItemLevel: number;
      npcPriceDivisor: number; addPercentage: number; reference: number; options: Name[] }[];
    results: { name: Name | null; randomMinimumLevel: number; randomMaximumLevel: number; reference: number; addLevel: number }[];
  };
};
type Guide = {
  groups: number[]; group: number | null; itemPage: number; itemPages: number; items: ItemChoice[]; item: Item | null;
  mixPage: number; mixPages: number; mixes: RecipeChoice[]; mix: Mix | null;
};
type Snapshot = { enabled: false } | { enabled: true; serverId: number; servers: { id: number; name: string | null }[]; guide: Guide };
type Selection = { serverId?: number; group?: number; page?: number; number?: number; mixPage?: number; mixIndex?: number; q?: string };
type MonsterDropEntry = { name: Name; chance: number; source?: string; items?: Name[] };
type MonsterEntry = {
  number: number; name: Name; level: number | null; hp: number | null;
  maps: { number: number; name: Name }[];
  drops: MonsterDropEntry[];
};
type MonsterGuideData = { page: number; pages: number; pageSize: number; total: number; q?: string | null; monsters: MonsterEntry[] };
type MapMonsterEntry = { number: number; name: Name; level: number | null };
type MapEntry = {
  number: number; name: Name; expRate: number; dropRate: number; zenDropRate: number; minimumLevel: number;
  monsters: MapMonsterEntry[];
};
type MapGuideData = { page: number; pages: number; pageSize: number; total: number; q?: string | null; maps: MapEntry[] };
type ServerGuideSummary = {
  id: number;
  facts?: { partyExperience?: { size: number; percent: number }[] };
  extras?: { loot?: { groups?: { nameEn: string; nameVi: string; chancePercent?: number }[] } };
};

const copy = {
  heading: ['Items, drops and mixes', 'Vật phẩm, nguồn rơi và ép đồ'], server: ['Server', 'Server'], group: ['Item group', 'Nhóm vật phẩm'],
  items: ['Items and boxes', 'Vật phẩm và hộp'], item: ['Item', 'Vật phẩm'], mixes: ['Mix recipes', 'Công thức ép'], mix: ['Recipe', 'Công thức'],
  search: ['Search items or recipes', 'Tìm vật phẩm hoặc công thức'], searchEmpty: ['No matching entries on this page.', 'Không có mục nào khớp trên trang này.'],
  rates: ['Chosen season rates & drop pools', 'Tỷ lệ & nhóm rơi của mùa đã chọn'], partyExp: ['Party EXP', 'EXP nhóm'], dropPools: ['Drop pools', 'Nhóm rơi'],
  monsters: ['Monsters', 'Quái vật'], maps: ['Maps', 'Bản đồ'], hp: ['HP', 'Máu'], minLevel: ['Min level', 'Cấp tối thiểu'],
  expRate: ['EXP rate', 'Tỷ lệ EXP'], dropRate: ['Drop rate', 'Tỷ lệ rơi'], zenRate: ['Zen rate', 'Tỷ lệ Zen'],
  noMonsters: ['No matching monsters found.', 'Không tìm thấy quái vật phù hợp.'],
  noMaps: ['No matching maps found.', 'Không tìm thấy bản đồ phù hợp.'],
  previous: ['Previous', 'Trang trước'], next: ['Next', 'Trang sau'], page: ['Page', 'Trang'],
  loading: ['Loading item and mix configuration…', 'Đang tải cấu hình vật phẩm và ép đồ…'],
  off: ['The host has turned off the live item and mix guide.', 'Server đã tắt hướng dẫn vật phẩm và ép đồ trực tiếp.'],
  rateLimited: ['Too many searches right now. Please wait a moment and try again.', 'Bạn tìm kiếm quá nhanh. Vui lòng chờ một lát rồi thử lại.'],
  unavailable: ['Item and mix configuration is unavailable.', 'Chưa đọc được cấu hình vật phẩm và ép đồ.'], retry: ['Try again', 'Thử lại'],
  noItems: ['This server reports no active items.', 'Server này chưa công bố vật phẩm đang hoạt động.'],
  noMixes: ['This server reports no recipes at active NPCs.', 'Server này chưa công bố công thức ở NPC đang hoạt động.'],
  slot: ['Equipment slot', 'Ô trang bị'], cap: ['Maximum enhancement', 'Cấp nâng tối đa'], classes: ['Eligible classes', 'Lớp có thể dùng'],
  requirements: ['Configured requirements', 'Yêu cầu đã cấu hình'], fromLevel: ['from item level', 'từ cấp vật phẩm'],
  drop: ['Configured drop sources', 'Nguồn rơi đã cấu hình'], dropBand: ['Item monster-level interval', 'Khoảng cấp quái của vật phẩm'],
  normalPool: ['Eligible for the standard monster item pool', 'Có thể nằm trong nhóm vật phẩm rơi thông thường'],
  monsterPool: ['Monster pool', 'Nhóm rơi của quái'], mapPool: ['Map pool', 'Nhóm rơi của bản đồ'], worldPool: ['Configured world pools', 'Nhóm rơi đã cấu hình của thế giới'],
  lvl: ['Level', 'Cấp'], limited: ['Only the first configured sources are shown.', 'Chỉ hiển thị các nguồn đầu trong cấu hình.'],
  box: ['Box contents', 'Vật phẩm trong hộp'], inBoxes: ['Listed in box pools', 'Có trong nhóm phần thưởng của hộp'],
  boxLevel: ['Box level', 'Cấp hộp'], openLevel: ['Opening level required', 'Cấp cần để mở'],
  resultLevels: ['Result item levels', 'Cấp vật phẩm nhận được'],
  npc: ['NPC', 'NPC'], map: ['Map', 'Bản đồ'], quote: ['Get this recipe’s quote in game.', 'Xem báo giá của công thức này trong game.'],
  chance: ['Base success', 'Tỷ lệ cơ sở'], maxChance: ['Success cap', 'Giới hạn tỷ lệ thành công'], cash: ['Fixed cost', 'Phí cố định'],
  eachPercent: ['Zen per final percentage point', 'Zen trên mỗi điểm phần trăm cuối'], divisor: ['NPC-price divisor', 'Số chia giá NPC'],
  ingredients: ['Ingredients', 'Nguyên liệu'], quantity: ['Quantity', 'Số lượng'], eligible: ['Any eligible item', 'Vật phẩm thỏa điều kiện'],
  options: ['Required options', 'Thuộc tính yêu cầu'], perItem: ['Bonus per item', 'Tỷ lệ thêm mỗi vật phẩm'],
  ref: ['Ingredient reference', 'Mã nguyên liệu được dùng lại'], results: ['Possible results', 'Kết quả có thể nhận'], add: ['Added levels', 'Cấp tăng thêm'],
} as const;

const attributeNames: Record<string, string> = {
  Level: 'Cấp', 'Master Level': 'Cấp Master', 'Total Strength': 'Tổng sức mạnh', 'Total Agility': 'Tổng nhanh nhẹn',
  'Total Energy': 'Tổng năng lượng', 'Total Vitality': 'Tổng thể lực', 'Total Leadership': 'Tổng mệnh lệnh',
  'Total Strength Requirement Value': 'Yêu cầu sức mạnh', 'Total Agility Requirement Value': 'Yêu cầu nhanh nhẹn',
  'Total Energy Requirement Value': 'Yêu cầu năng lượng', 'Total Vitality Requirement Value': 'Yêu cầu thể lực',
  'Total Leadership Requirement Value': 'Yêu cầu mệnh lệnh',
};
const poolNames: Record<string, readonly [string, string]> = {
  Ancient: ['Ancient pool', 'Nhóm đồ Thần'], Excellent: ['Excellent pool', 'Nhóm đồ Hoàn Hảo'],
  RandomItem: ['Random item pool', 'Nhóm vật phẩm ngẫu nhiên'], SocketItem: ['Socket item pool', 'Nhóm đồ Socket'], Jewel: ['Jewel pool', 'Nhóm ngọc'],
};

function node<K extends keyof HTMLElementTagNameMap>(tag: K, value?: string): HTMLElementTagNameMap[K] {
  const element = document.createElement(tag);
  if (value !== undefined) element.textContent = value;
  return element;
}
function vi(): boolean { return currentLanguage() === 'vi'; }
function text(key: keyof typeof copy): string { return copy[key][vi() ? 1 : 0]; }
function name(value: Name | null): string { return (vi() ? value?.vi : value?.en) || value?.en || value?.vi || ''; }
function number(value: number): string { return new Intl.NumberFormat(vi() ? 'vi-VN' : 'en-AU').format(value); }
function range(min: number, max: number): string { return min === max ? number(min) : `${number(min)}–${number(max)}`; }
function band(min: number | null, max: number | null): string {
  return min === null ? max === null ? '' : `≤ ${number(max)}` : max === null ? `≥ ${number(min)}` : range(min, max);
}
function joined(values: Name[]): string { return values.map(name).filter(Boolean).join(', '); }
function fact(parent: HTMLElement, key: keyof typeof copy, value: string): void {
  if (value) parent.append(node('p', `${text(key)} · ${value}`));
}
function list(parent: HTMLElement, title: keyof typeof copy, values: string[]): void {
  const items = values.filter(Boolean);
  if (!items.length) return;
  const result = node('ul'); result.append(...items.map(value => node('li', value)));
  parent.append(node('h4', text(title)), result);
}

function renderItem(item: Item): HTMLElement {
  const card = node('article');
  card.append(node('h4', name(item.name) || `#${item.number}`));
  fact(card, 'slot', name(item.slot));
  fact(card, 'cap', `+${number(item.maximumItemLevel)}`);
  fact(card, 'classes', joined(item.classes));
  list(card, 'requirements', item.requirements.map(row => {
    const attr = vi() && Object.hasOwn(attributeNames, row.attribute) ? attributeNames[row.attribute] : row.attribute;
    return `${attr} ≥ ${number(row.value)}${row.minimumItemLevel && row.minimumItemLevel > 0 ? ` · ${text('fromLevel')} +${number(row.minimumItemLevel)}` : ''}`;
  }));
  if (item.dropsFromMonsters) card.append(node('p', text('normalPool')));
  if (item.dropsFromMonsters || item.worldPools.length || item.sources.some(row => row.mapPool)) {
    fact(card, 'dropBand', band(item.minimumMonsterLevel, item.maximumDropLevel));
  }
  list(card, 'drop', item.sources.map(row => [name(row.map), name(row.monster), row.level !== null && `${text('lvl')} ${number(row.level)}`,
    row.monsterPool && text('monsterPool'), row.mapPool && text('mapPool')].filter(Boolean).join(' · ')));
  if (item.sourcesTruncated) card.append(node('p', text('limited')));
  list(card, 'worldPool', item.worldPools.map(pool => [name(pool.name), band(pool.minimumMonsterLevel, pool.maximumMonsterLevel)].filter(Boolean).join(' · ')));
  list(card, 'inBoxes', item.foundInBoxes.map(box => `${name(box.name)} +${number(box.level)}`));
  if (item.contents.length) card.append(node('h4', text('box')));
  for (const box of item.contents) {
    const details = node('details'); details.append(node('summary', `${text('boxLevel')} +${number(box.sourceLevel)}`));
    if (box.requiredCharacterLevel > 0) fact(details, 'openLevel', number(box.requiredCharacterLevel));
    const pools = node('ul');
    for (const pool of box.pools) {
      const category = Object.hasOwn(poolNames, pool.kind) ? poolNames[pool.kind][vi() ? 1 : 0] : '';
      const result = pool.money !== null ? `${number(pool.money)} Zen` : [category, joined(pool.items), `${text('resultLevels')} ${range(pool.minimumLevel, pool.maximumLevel)}`].filter(Boolean).join(' · ');
      if (result) pools.append(node('li', result));
    }
    if (pools.childElementCount) details.append(pools);
    card.append(details);
  }
  return card;
}

function renderMix(mix: Mix): HTMLElement {
  const card = node('article');
  card.append(node('h4', name(mix.name) || `#${mix.index}`));
  fact(card, 'npc', name(mix.npc)); fact(card, 'map', joined(mix.maps));
  const config = mix.settings;
  if (!config) { card.append(node('p', text('quote'))); return card; }
  if (config.basePercent !== null) fact(card, 'chance', `${number(config.basePercent)}%`);
  fact(card, 'maxChance', `${number(config.maximumPercent)}%`);
  fact(card, 'cash', `${number(config.fixedZen)} Zen`);
  if (config.zenPerFinalPercentage) fact(card, 'eachPercent', `${number(config.zenPerFinalPercentage)} Zen`);
  if (config.npcPriceDivisor !== null) fact(card, 'divisor', number(config.npcPriceDivisor));
  list(card, 'ingredients', config.ingredients.map(material => [
    joined(material.items) || (material.acceptsAnyItem ? text('eligible') : ''),
    `${text('quantity')} ${range(material.minimumAmount, material.maximumAmount)}`,
    `${text('lvl')} ${range(material.minimumItemLevel, material.maximumItemLevel)}`,
    material.options.length ? `${text('options')} ${joined(material.options)}` : '',
    material.addPercentage > 0 ? `${text('perItem')} ${number(material.addPercentage)}%` : '',
    material.npcPriceDivisor > 0 ? `${text('divisor')} ${number(material.npcPriceDivisor)}` : '',
    material.reference > 0 ? `${text('ref')} ${number(material.reference)}` : '',
  ].filter(Boolean).join(' · ')));
  list(card, 'results', config.results.map(result => [name(result.name),
    result.reference > 0 ? `${text('ref')} ${number(result.reference)}` : '',
    `${text('resultLevels')} ${range(result.randomMinimumLevel, result.randomMaximumLevel)}`,
    result.addLevel > 0 ? `${text('add')} ${number(result.addLevel)}` : '',
  ].filter(Boolean).join(' · ')));
  return card;
}

function selector(id: string): { field: HTMLElement; label: HTMLLabelElement; select: HTMLSelectElement } {
  const field = node('div'); const label = node('label'); const select = node('select');
  label.htmlFor = select.id = id; field.className = 'item-guide-field'; field.append(label, select);
  return { field, label, select };
}

function pageControls(update: (page: number) => void): { root: HTMLElement; render: (page: number, count: number, loading: boolean) => void } {
  const root = node('div'); root.className = 'item-guide-pages';
  const previous = node('button'); const next = node('button'); const status = node('span'); let current = 1;
  previous.type = next.type = 'button';
  previous.addEventListener('click', () => update(current - 1)); next.addEventListener('click', () => update(current + 1));
  root.append(previous, status, next);
  return { root, render(page, count, loading) {
    current = page;
    previous.textContent = text('previous'); next.textContent = text('next'); status.textContent = `${text('page')} ${number(page)} / ${number(count)}`;
    previous.disabled = loading || page <= 1; next.disabled = loading || page >= count; root.hidden = count <= 1;
  } };
}

function stripDiacritics(value: string): string {
  return value.normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/đ/g, 'd').replace(/Đ/g, 'D').toLowerCase();
}

export function filterEncyclopediaChoices<T extends { name: Name }>(choices: readonly T[], query: string): T[] {
  const needle = stripDiacritics(query.trim());
  if (!needle) return [...choices];
  return choices.filter((c) => stripDiacritics(`${c.name.en ?? ''} ${c.name.vi ?? ''}`).includes(needle));
}

export function renderMonsterList(container: HTMLElement, data: MonsterGuideData | null): void {
  if (!data || data.monsters.length === 0) {
    container.replaceChildren(node('p', text('noMonsters')));
    return;
  }
  const cards: HTMLElement[] = [];
  for (const m of data.monsters) {
    const card = node('article');
    card.append(node('h4', name(m.name) || `#${m.number}`));
    const metaParts: string[] = [];
    if (m.level !== null) metaParts.push(`${text('lvl')} ${number(m.level)}`);
    if (m.hp !== null) metaParts.push(`${text('hp')} ${number(m.hp)}`);
    if (metaParts.length) card.append(node('p', metaParts.join(' · ')));
    if (m.maps.length) card.append(node('p', `${text('map')}: ${m.maps.map(mp => name(mp.name)).filter(Boolean).join(', ')}`));
    if (m.drops.length) {
      const ul = node('ul');
      for (const d of m.drops) {
        const pct = `${new Intl.NumberFormat(vi() ? 'vi-VN' : 'en-AU', { maximumFractionDigits: 4 }).format(d.chance * 100)}%`;
        const itemsText = d.items?.length ? ` (${joined(d.items)})` : '';
        ul.append(node('li', `${name(d.name) || text('drop')}: ${pct}${itemsText}`));
      }
      card.append(ul);
    }
    cards.push(card);
  }
  container.replaceChildren(...cards);
}

export function renderMapList(container: HTMLElement, data: MapGuideData | null): void {
  if (!data || data.maps.length === 0) {
    container.replaceChildren(node('p', text('noMaps')));
    return;
  }
  const cards: HTMLElement[] = [];
  for (const mp of data.maps) {
    const card = node('article');
    card.append(node('h4', name(mp.name) || `#${mp.number}`));
    const fmt = new Intl.NumberFormat(vi() ? 'vi-VN' : 'en-AU', { maximumFractionDigits: 2 });
    const meta = [
      `${text('minLevel')} ${number(mp.minimumLevel)}`,
      `${text('expRate')} ${fmt.format(mp.expRate)}x`,
      `${text('dropRate')} ${fmt.format(mp.dropRate)}x`,
      `${text('zenRate')} ${fmt.format(mp.zenDropRate)}x`,
    ];
    card.append(node('p', meta.join(' · ')));
    if (mp.monsters.length) {
      const ul = node('ul');
      for (const mob of mp.monsters) {
        ul.append(node('li', `${name(mob.name) || `#${mob.number}`}${mob.level !== null ? ` (${text('lvl')} ${number(mob.level)})` : ''}`));
      }
      card.append(ul);
    }
    cards.push(card);
  }
  container.replaceChildren(...cards);
}

export function mount(root: HTMLElement): void {
  const server = selector('itemGuideServer'); const group = selector('itemGuideGroup'); const item = selector('itemGuideItem'); const mix = selector('itemGuideMix');
  const searchField = node('div'); searchField.className = 'item-guide-field';
  const searchLabel = node('label'); searchLabel.htmlFor = 'itemGuideSearch';
  const searchInput = node('input'); searchInput.id = 'itemGuideSearch'; searchInput.type = 'search'; searchInput.maxLength = 60;
  searchField.append(searchLabel, searchInput);
  const ratesBar = node('p'); ratesBar.id = 'itemGuideRates'; ratesBar.hidden = true;
  const status = node('p'); status.setAttribute('role', 'status');
  const retry = node('button'); retry.type = 'button';
  const itemPanel = node('section'); const itemHeading = node('h3'); const itemBody = node('div');
  const mixPanel = node('section'); const mixHeading = node('h3'); const mixBody = node('div');
  const monsterPanel = node('section'); const monsterHeading = node('h3'); const monsterBody = node('div');
  const mapPanel = node('section'); const mapHeading = node('h3'); const mapBody = node('div');
  const itemPages = pageControls(page => { void load({ page, number: undefined }); });
  const mixPages = pageControls(mixPage => { void load({ mixPage, mixIndex: undefined }); });
  let monsterPage = 1;
  let mapPage = 1;
  let monsterData: MonsterGuideData | null = null;
  let mapData: MapGuideData | null = null;
  let rateLimited = false;
  let searchDebounce: ReturnType<typeof setTimeout> | undefined;
  const monsterPages = pageControls(page => { monsterPage = page; void loadMonstersAndMaps(); });
  const mapPages = pageControls(page => { mapPage = page; void loadMonstersAndMaps(); });
  itemPanel.append(itemHeading, group.field, item.field, itemPages.root, itemBody);
  mixPanel.append(mixHeading, mix.field, mixPages.root, mixBody);
  monsterPanel.append(monsterHeading, monsterPages.root, monsterBody);
  mapPanel.append(mapHeading, mapPages.root, mapBody);
  const panels = node('div'); panels.className = 'item-guide-panels'; panels.append(itemPanel, mixPanel, monsterPanel, mapPanel);
  root.replaceChildren(server.field, searchField, ratesBar, status, retry, panels);
  let data: Snapshot | undefined;
  let serverRates: ServerGuideSummary[] = [];
  let selection: Selection = {};
  let request: AbortController | undefined;
  let failed = false;

  function renderRates(serverId: number): void {
    const srv = serverRates.find(s => s.id === serverId);
    if (!srv) { ratesBar.hidden = true; ratesBar.textContent = ''; return; }
    const parts: string[] = [];
    const party = srv.facts?.partyExperience?.slice(0, 3).map(p => `${p.size}P: ${number(p.percent)}%`).join(', ');
    if (party) parts.push(`${text('partyExp')}: ${party}`);
    const pools = srv.extras?.loot?.groups?.slice(0, 4).map(g => `${vi() ? g.nameVi : g.nameEn}${g.chancePercent !== undefined ? ` (${number(g.chancePercent)}%)` : ''}`).join(', ');
    if (pools) parts.push(`${text('dropPools')}: ${pools}`);
    if (parts.length === 0) { ratesBar.hidden = true; ratesBar.textContent = ''; return; }
    ratesBar.hidden = false;
    ratesBar.textContent = `${text('rates')} — ${parts.join(' · ')}`;
  }

  function render(): void {
    for (const title of document.querySelectorAll('[data-item-guide-title]')) title.textContent = text('heading');
    server.label.textContent = text('server'); searchLabel.textContent = text('search'); searchInput.placeholder = text('search');
    group.label.textContent = text('group'); item.label.textContent = text('item'); mix.label.textContent = text('mix');
    itemHeading.textContent = text('items'); mixHeading.textContent = text('mixes');
    monsterHeading.textContent = text('monsters'); mapHeading.textContent = text('maps');
    retry.textContent = text('retry');
    const active = data?.enabled === true && !failed;
    panels.hidden = server.field.hidden = searchField.hidden = !active;
    if (!active) ratesBar.hidden = true;
    retry.hidden = !failed || request !== undefined;
    status.textContent = request
      ? text('loading')
      : rateLimited
        ? text('rateLimited')
        : failed
          ? text('unavailable')
          : data?.enabled === false
            ? text('off')
            : '';
    status.hidden = status.textContent === '';
    if (!data?.enabled || failed) { itemBody.replaceChildren(); mixBody.replaceChildren(); monsterBody.replaceChildren(); mapBody.replaceChildren(); return; }
    const guide = data.guide;
    renderRates(selection.serverId ?? data.serverId);
    server.select.replaceChildren(...data.servers.map(row => new Option(websiteServerName(row.id, row.name, vi() ? 'vi' : 'en'), String(row.id))));
    server.select.value = String(selection.serverId ?? data.serverId);
    group.select.replaceChildren(...guide.groups.map(id => new Option(`${text('group')} ${number(id)}`, String(id))));
    group.select.value = String(selection.group ?? guide.group ?? '');
    const filteredItems = filterEncyclopediaChoices(guide.items, searchInput.value);
    const filteredMixes = filterEncyclopediaChoices(guide.mixes, searchInput.value);
    item.select.replaceChildren(...filteredItems.map(row => new Option(name(row.name) || `#${row.number}`, String(row.number))));
    item.select.value = String(selection.number ?? guide.item?.number ?? '');
    mix.select.replaceChildren(...filteredMixes.map(row => new Option([name(row.name) || `#${row.index}`, name(row.npc)].filter(Boolean).join(' · '), String(row.index))));
    mix.select.value = String(selection.mixIndex ?? guide.mix?.index ?? '');
    group.select.disabled = request !== undefined || guide.groups.length === 0;
    item.select.disabled = request !== undefined || filteredItems.length === 0;
    mix.select.disabled = request !== undefined || filteredMixes.length === 0;
    itemPages.render(guide.itemPage, guide.itemPages, request !== undefined);
    mixPages.render(guide.mixPage, guide.mixPages, request !== undefined);
    monsterPages.render(monsterData?.page ?? 1, monsterData?.pages ?? 1, request !== undefined);
    mapPages.render(mapData?.page ?? 1, mapData?.pages ?? 1, request !== undefined);
    if (request) { itemBody.replaceChildren(); mixBody.replaceChildren(); monsterBody.replaceChildren(); mapBody.replaceChildren(); return; }
    const hasSearch = searchInput.value.trim().length > 0;
    itemBody.replaceChildren(
      hasSearch && filteredItems.length === 0
        ? node('p', text('searchEmpty'))
        : guide.item ? renderItem(guide.item) : node('p', text('noItems')),
    );
    mixBody.replaceChildren(
      hasSearch && filteredMixes.length === 0
        ? node('p', text('searchEmpty'))
        : guide.mix ? renderMix(guide.mix) : node('p', text('noMixes')),
    );
    renderMonsterList(monsterBody, monsterData);
    renderMapList(mapBody, mapData);
  }

  async function loadMonstersAndMaps(): Promise<void> {
    if (data?.enabled !== true) { monsterData = null; mapData = null; return; }
    const sid = selection.serverId ?? data.serverId;
    const q = searchInput.value.trim();
    const buildUrl = (path: string, page: number) => {
      const params = new URLSearchParams({ serverId: String(sid), page: String(page) });
      if (q) params.set('q', q);
      return appendRequestedSeason(`${path}?${params}`);
    };
    try {
      const [mRes, mapRes] = await Promise.all([
        fetch(buildUrl('/api/website/monster-guide', monsterPage), { cache: 'no-store' }),
        fetch(buildUrl('/api/website/map-guide', mapPage), { cache: 'no-store' }),
      ]);
      if (mRes.status === 429 || mapRes.status === 429) {
        rateLimited = true;
      } else {
        if (mRes.ok) {
          const mJson = await mRes.json() as { enabled?: boolean; guide?: MonsterGuideData };
          monsterData = mJson.enabled === true && mJson.guide ? mJson.guide : null;
        }
        if (mapRes.ok) {
          const mapJson = await mapRes.json() as { enabled?: boolean; guide?: MapGuideData };
          mapData = mapJson.enabled === true && mapJson.guide ? mapJson.guide : null;
        }
      }
      render();
    } catch { /* keep existing state */ }
  }

  async function loadRates(): Promise<void> {
    try {
      const res = await fetch(appendRequestedSeason('/website/server-guide'), { cache: 'no-store' });
      if (!res.ok) return;
      const body = await res.json() as { servers?: ServerGuideSummary[] };
      if (Array.isArray(body?.servers)) {
        serverRates = body.servers;
        render();
      }
    } catch { /* optional rates banner */ }
  }

  async function load(patch: Selection = {}): Promise<void> {
    request?.abort();
    const controller = new AbortController();
    request = controller; failed = false; rateLimited = false; selection = { ...selection, ...patch };
    render();
    const query = new URLSearchParams();
    for (const [key, value] of Object.entries(selection)) if (value !== undefined) query.set(key, String(value));
    try {
      const response = await fetch(appendRequestedSeason(`/website/item-guide${query.size ? `?${query}` : ''}`), { cache: 'no-store', signal: controller.signal });
      if (response.status === 429) {
        if (!controller.signal.aborted) rateLimited = true;
        return;
      }
      if (!response.ok) throw new Error('Item guide unavailable');
      const snapshot: Snapshot = await response.json();
      if (snapshot.enabled !== false && (snapshot.enabled !== true || !Array.isArray(snapshot.servers)
        || !Array.isArray(snapshot.guide?.groups) || !Array.isArray(snapshot.guide.items) || !Array.isArray(snapshot.guide.mixes))) throw new Error('Invalid item guide');
      if (!controller.signal.aborted) {
        data = snapshot;
        if (snapshot.enabled) {
          selection = { serverId: snapshot.serverId, group: snapshot.guide.group ?? undefined,
            page: snapshot.guide.itemPage, number: snapshot.guide.item?.number,
            mixPage: snapshot.guide.mixPage, mixIndex: snapshot.guide.mix?.index };
          void loadMonstersAndMaps();
        } else {
          monsterData = null;
          mapData = null;
        }
      }
    } catch {
      if (!controller.signal.aborted) failed = true;
    } finally {
      if (request === controller) { request = undefined; render(); }
    }
  }

  server.select.addEventListener('change', () => { monsterPage = 1; mapPage = 1; void load({ serverId: Number(server.select.value), group: undefined, page: undefined, number: undefined, mixPage: undefined, mixIndex: undefined }); });
  searchInput.addEventListener('input', () => {
    render();
    if (searchDebounce !== undefined) clearTimeout(searchDebounce);
    searchDebounce = setTimeout(() => {
      searchDebounce = undefined;
      const q = searchInput.value.trim() || undefined;
      monsterPage = 1;
      mapPage = 1;
      void load({ q, page: 1, number: undefined, mixPage: 1, mixIndex: undefined });
    }, 300);
  });
  searchInput.addEventListener('change', () => {
    if (searchDebounce !== undefined) {
      clearTimeout(searchDebounce);
      searchDebounce = undefined;
    }
    const q = searchInput.value.trim() || undefined;
    monsterPage = 1;
    mapPage = 1;
    void load({ q, page: 1, number: undefined, mixPage: 1, mixIndex: undefined });
  });
  group.select.addEventListener('change', () => { void load({ group: Number(group.select.value), page: undefined, number: undefined }); });
  item.select.addEventListener('change', () => { void load({ number: Number(item.select.value) }); });
  mix.select.addEventListener('change', () => { void load({ mixIndex: Number(mix.select.value) }); });
  retry.addEventListener('click', () => { selection = {}; void load(); void loadRates(); });
  onLanguageChange(render);
  void load();
  void loadRates();
}

if (typeof document !== 'undefined') {
  const root = document.getElementById('itemGuide');
  if (root) mount(root);
}
