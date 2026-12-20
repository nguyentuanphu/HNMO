// Real game artwork + category fallback glyphs + EN/VI rich tooltips for Live Character View (i311).

export type LiveLanguage = 'en' | 'vi';

export interface LiveItemSnapshot {
  group: number;
  number: number;
  level?: number;
  slot?: number;
  width?: number;
  height?: number;
  durability?: number;
  maxDurability?: number;
  nameEn: string;
  nameVi?: string | null;
  isAncient?: boolean;
  isExcellent?: boolean;
  hasSkill?: boolean;
  hasLuck?: boolean;
  additionalLevel?: number;
  optionsEn?: readonly string[];
  optionsVi?: readonly string[];
  socketsEn?: readonly string[];
  socketsVi?: readonly string[];
  harmonyEn?: string | null;
  harmonyVi?: string | null;
  serial?: string | null;
}

export interface LiveItemGlyphMeta {
  categoryEn: string;
  categoryVi: string;
  shortCode: string;
  accent: string;
}

/** Canonical read-only bridge URL for `/item-icons/item_<group>_<number>_0.png` (and `inventory_back.png`). */
export function liveItemIconUrl(group: number, number: number, season?: string): string {
  const g = Math.max(0, Math.trunc(group));
  const n = Math.max(0, Math.trunc(number));
  const q = season ? `?season=${encodeURIComponent(season)}` : '';
  return `/website/item-icons/item_${g}_${n}_0.png${q}`;
}

export function liveInventoryBackUrl(season?: string): string {
  const q = season ? `?season=${encodeURIComponent(season)}` : '';
  return `/website/item-icons/inventory_back.png${q}`;
}

/** Category fallback glyph when a S6/S9/Arena PNG is absent (`31` on S6/Arena, `295` on S9, `0` on Classic 0.97d). */
export function fallbackGlyphForItem(group: number, number: number): LiveItemGlyphMeta {
  if (group === 0) return { categoryEn: 'Sword / Blade', categoryVi: 'Kiếm / Đao', shortCode: 'SWD', accent: '#d8b25c' };
  if (group === 1) return { categoryEn: 'Axe', categoryVi: 'Rìu', shortCode: 'AXE', accent: '#d89b5c' };
  if (group === 2) return { categoryEn: 'Mace / Scepter', categoryVi: 'Chùy / Quyền trượng', shortCode: 'MCE', accent: '#d8b25c' };
  if (group === 3) return { categoryEn: 'Spear / Lance', categoryVi: 'Thương / Kích', shortCode: 'SPR', accent: '#d8b25c' };
  if (group === 4) return { categoryEn: 'Bow / Crossbow', categoryVi: 'Cung / Nỏ', shortCode: 'BOW', accent: '#8fc98b' };
  if (group === 5) return { categoryEn: 'Staff / Stick', categoryVi: 'Gậy / Trượng phép', shortCode: 'STF', accent: '#7ab3ef' };
  if (group === 6) return { categoryEn: 'Shield', categoryVi: 'Khiên', shortCode: 'SHD', accent: '#9bb6d8' };
  if (group >= 7 && group <= 11) return { categoryEn: 'Armor Set Piece', categoryVi: 'Trang bị Giáp', shortCode: 'ARM', accent: '#b7c2d6' };
  if (group === 12) {
    if ((number >= 0 && number <= 6) || (number >= 36 && number <= 43) || (number >= 49 && number <= 50)) {
      return { categoryEn: 'Wings / Cape', categoryVi: 'Cánh / Áo choàng', shortCode: 'WNG', accent: '#d89ce6' };
    }
    return { categoryEn: 'Orb / Seed / Core', categoryVi: 'Ngọc Skill / Hạt Socket', shortCode: 'ORB', accent: '#80d4e6' };
  }
  if (group === 13) return { categoryEn: 'Accessory / Pet / Muun', categoryVi: 'Nhẫn / Dây chuyền / Pet', shortCode: 'ACC', accent: '#e6b87a' };
  if (group === 14) return { categoryEn: 'Jewel / Scroll / Box', categoryVi: 'Ngọc / Hộp / Vật phẩm', shortCode: 'JWL', accent: '#6ce6c4' };
  if (group === 15) return { categoryEn: 'Magic Scroll / Parchment', categoryVi: 'Sách Phép / Cuộn Giấy', shortCode: 'MAG', accent: '#9a8cf0' };
  return { categoryEn: 'Item', categoryVi: 'Vật phẩm', shortCode: 'ITM', accent: '#c9a24a' };
}

export function formatLiveItemTitle(item: LiveItemSnapshot, lang: LiveLanguage): string {
  const base = (lang === 'vi' ? item.nameVi || item.nameEn : item.nameEn) || fallbackGlyphForItem(item.group, item.number)[lang === 'vi' ? 'categoryVi' : 'categoryEn'];
  const lvl = (item.level ?? 0) > 0 ? ` +${item.level}` : '';
  const prefix = item.isAncient
    ? (lang === 'vi' ? '[Thần] ' : '[Ancient] ')
    : item.isExcellent
      ? (lang === 'vi' ? '[Hoàn Hảo] ' : '[Excellent] ')
      : '';
  return `${prefix}${base}${lvl}`;
}

export function buildLiveItemTooltipLines(item: LiveItemSnapshot, lang: LiveLanguage): string[] {
  const lines: string[] = [formatLiveItemTitle(item, lang)];
  const glyph = fallbackGlyphForItem(item.group, item.number);
  lines.push(lang === 'vi' ? `Loại: ${glyph.categoryVi}` : `Category: ${glyph.categoryEn}`);
  if (item.durability !== undefined && item.maxDurability !== undefined && item.maxDurability > 0) {
    lines.push(lang === 'vi' ? `Độ bền: ${item.durability}/${item.maxDurability}` : `Durability: ${item.durability}/${item.maxDurability}`);
  }
  if (item.hasSkill) lines.push(lang === 'vi' ? '+ Tuyệt chiêu vũ khí (Skill)' : '+ Weapon Skill');
  if (item.hasLuck) lines.push(lang === 'vi' ? '+ May mắn (+5% chí mạng / +25% ngọc)' : '+ Luck (Critical +5% / Soul +25%)');
  if ((item.additionalLevel ?? 0) > 0) {
    lines.push(lang === 'vi' ? `+ Tùy chọn cộng thêm +${item.additionalLevel}` : `+ Additional Option +${item.additionalLevel}`);
  }
  const opts = lang === 'vi' ? (item.optionsVi ?? item.optionsEn ?? []) : (item.optionsEn ?? []);
  for (const opt of opts) lines.push(opt);
  const sockets = lang === 'vi' ? (item.socketsVi ?? item.socketsEn ?? []) : (item.socketsEn ?? []);
  for (const sock of sockets) lines.push(sock);
  const harmony = lang === 'vi' ? (item.harmonyVi || item.harmonyEn) : item.harmonyEn;
  if (harmony) lines.push(harmony);
  return lines;
}

/** Creates an artwork tile backed by real game PNGs with seamless fallback glyph + full EN/VI tooltip. */
export function createLiveItemTile(
  item: LiveItemSnapshot,
  lang: LiveLanguage,
  options: { season?: string; slotLabel?: string; onInspect?: (item: LiveItemSnapshot) => void } = {},
): HTMLElement {
  const btn = document.createElement('button');
  btn.type = 'button';
  btn.className = 'hnmo-live-item-tile';
  if (item.isAncient) btn.classList.add('is-ancient');
  else if (item.isExcellent) btn.classList.add('is-excellent');
  else if ((item.socketsEn?.length ?? 0) > 0) btn.classList.add('is-socket');

  const tooltipLines = buildLiveItemTooltipLines(item, lang);
  const tipText = tooltipLines.join('\n');
  btn.title = tipText;
  btn.setAttribute('aria-label', tipText);

  const bg = document.createElement('div');
  bg.className = 'hnmo-live-item-frame';
  bg.style.backgroundImage = `url("${liveInventoryBackUrl(options.season)}")`;

  const img = document.createElement('img');
  img.alt = formatLiveItemTitle(item, lang);
  img.loading = 'lazy';
  img.decoding = 'async';
  img.src = liveItemIconUrl(item.group, item.number, options.season);

  const fallback = document.createElement('span');
  fallback.className = 'hnmo-live-item-fallback';
  fallback.hidden = true;
  const glyph = fallbackGlyphForItem(item.group, item.number);
  fallback.textContent = glyph.shortCode;
  fallback.style.color = glyph.accent;
  fallback.dataset.group = String(item.group);
  fallback.dataset.number = String(item.number);

  img.addEventListener('error', () => {
    img.hidden = true;
    fallback.hidden = false;
    btn.classList.add('is-fallback');
  });

  bg.append(img, fallback);
  if ((item.level ?? 0) > 0) {
    const lvl = document.createElement('span');
    lvl.className = 'hnmo-live-item-level';
    lvl.textContent = `+${item.level}`;
    bg.append(lvl);
  }
  if (options.slotLabel) {
    const slotTag = document.createElement('span');
    slotTag.className = 'hnmo-live-item-slot';
    slotTag.textContent = options.slotLabel;
    bg.append(slotTag);
  }

  btn.append(bg);
  if (options.onInspect) {
    btn.addEventListener('click', () => options.onInspect!(item));
  }
  return btn;
}
