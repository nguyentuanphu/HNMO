// The items of the live view with the game's own pictures and texts in English and Vietnamese (i311).

export type LiveLanguage = 'en' | 'vi';

export interface LiveItemSnapshot {
  group: number;
  number: number;
  level?: number;
  slot?: number;
  gridX?: number;
  gridY?: number;
  width?: number;
  height?: number;
  durability?: number;
  maxDurability?: number;
  isStackable?: boolean;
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

/** The address of one of the game's pictures; the season's own server has it. */
export function liveGamePictureUrl(fileName: string, season?: string): string {
  return `/website/game-pictures/${fileName}${season ? `?season=${encodeURIComponent(season)}` : ''}`;
}

export function liveItemIconUrl(group: number, number: number, season?: string): string {
  return liveGamePictureUrl(`item_${Math.max(0, Math.trunc(group))}_${Math.max(0, Math.trunc(number))}_0.png`, season);
}

/** One cell of the game's inventory window. */
export function liveInventoryBackUrl(season?: string): string {
  return liveGamePictureUrl('inventory_back.png', season);
}

export function formatLiveItemTitle(item: LiveItemSnapshot, lang: LiveLanguage): string {
  const base = (lang === 'vi' ? item.nameVi || item.nameEn : item.nameEn) || (lang === 'vi' ? 'Vật phẩm' : 'Item');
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
  if (item.isStackable) {
    if ((item.durability ?? 0) > 1) lines.push(lang === 'vi' ? `Số lượng: ${item.durability}` : `Pieces: ${item.durability}`);
  } else if (item.durability !== undefined && item.maxDurability !== undefined && item.maxDurability > 1) {
    lines.push(lang === 'vi' ? `Độ bền: ${item.durability}/${item.maxDurability}` : `Durability: ${item.durability}/${item.maxDurability}`);
  }
  if (item.hasSkill) lines.push(lang === 'vi' ? '+ Tuyệt chiêu vũ khí (Skill)' : '+ Weapon Skill');
  if (item.hasLuck) lines.push(lang === 'vi' ? '+ May mắn (+5% chí mạng / +25% ngọc)' : '+ Luck (Critical +5% / Soul +25%)');
  if ((item.additionalLevel ?? 0) > 0) {
    lines.push(lang === 'vi' ? `+ Tùy chọn cộng thêm +${item.additionalLevel}` : `+ Additional Option +${item.additionalLevel}`);
  }
  const opts = lang === 'vi' ? (item.optionsVi ?? item.optionsEn ?? []) : (item.optionsEn ?? []);
  for (const opt of opts) {
    // Luck, the additional option and harmony have their own lines.
    if (opt === 'Luck' || /^\+\d+$/.test(opt) || opt === item.harmonyEn) continue;
    lines.push(opt.startsWith('Exc:') ? `${lang === 'vi' ? 'Hoàn Hảo' : 'Excellent'}: ${opt.slice(4)}` : opt);
  }
  const sockets = lang === 'vi' ? (item.socketsVi ?? item.socketsEn ?? []) : (item.socketsEn ?? []);
  for (const sock of sockets) lines.push(sock);
  const harmony = lang === 'vi' ? (item.harmonyVi || item.harmonyEn) : item.harmonyEn;
  if (harmony) lines.push(harmony);
  return lines;
}

const trimmedPictures = new Map<string, string>();

/** The pictures have wide empty edges, which would leave the item tiny in its cells. */
function trimPicture(img: HTMLImageElement, url: string): void {
  const canvas = document.createElement('canvas');
  const { naturalWidth: width, naturalHeight: height } = img;
  canvas.width = width;
  canvas.height = height;
  const pen = canvas.getContext('2d');
  if (!pen || !width || !height) return;
  pen.drawImage(img, 0, 0);
  const pixels = pen.getImageData(0, 0, width, height).data;
  let left = width, top = height, right = -1, bottom = -1;
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      if (pixels[(y * width + x) * 4 + 3] < 16) continue;
      left = Math.min(left, x);
      right = Math.max(right, x);
      top = Math.min(top, y);
      bottom = y;
    }
  }
  if (right < 0) return;
  const cut = document.createElement('canvas');
  cut.width = right - left + 1;
  cut.height = bottom - top + 1;
  cut.getContext('2d')?.drawImage(canvas, -left, -top);
  const trimmed = cut.toDataURL('image/png');
  trimmedPictures.set(url, trimmed);
  img.src = trimmed;
}

/** A tile with the game's picture of an item. Without a picture it shows the name of the item. */
export function createLiveItemTile(
  item: LiveItemSnapshot,
  lang: LiveLanguage,
  options: { season?: string; onInspect?: (item: LiveItemSnapshot) => void } = {},
): HTMLElement {
  const btn = document.createElement('button');
  btn.type = 'button';
  btn.className = 'hnmo-live-item-tile';
  if (item.isAncient) btn.classList.add('is-ancient');
  else if (item.isExcellent) btn.classList.add('is-excellent');
  else if ((item.socketsEn?.length ?? 0) > 0) btn.classList.add('is-socket');

  const tipText = buildLiveItemTooltipLines(item, lang).join('\n');
  btn.title = tipText;
  btn.setAttribute('aria-label', tipText);

  const img = document.createElement('img');
  img.alt = '';
  img.loading = 'lazy';
  img.decoding = 'async';
  const url = liveItemIconUrl(item.group, item.number, options.season);
  const trimmed = trimmedPictures.get(url);
  if (!trimmed) img.addEventListener('load', () => trimPicture(img, url), { once: true });
  img.src = trimmed ?? url;
  const name = document.createElement('span');
  name.className = 'hnmo-live-item-name';
  name.hidden = true;
  name.textContent = formatLiveItemTitle(item, lang);
  img.addEventListener('error', () => {
    img.hidden = true;
    name.hidden = false;
  });
  btn.append(img, name);

  if ((item.level ?? 0) > 0) {
    const lvl = document.createElement('span');
    lvl.className = 'hnmo-live-item-level';
    lvl.textContent = `+${item.level}`;
    btn.append(lvl);
  }
  if (options.onInspect) btn.addEventListener('click', () => options.onInspect!(item));
  return btn;
}
