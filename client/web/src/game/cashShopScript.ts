// The cash shop's script (Data/InGameShopScript/<zone>.<year>.<id>: IBSCategory.txt, IBSPackage.txt,
// IBSProduct.txt) and what the desktop's CInGameShopSystem makes of it (GameShop/InGameShopSystem.cpp,
// ShopListManager/*): the sales zones, the categories of a zone, the packages of a category paged by 9,
// and the product details (name, quantity, duration, price, item) of a package's price options.

import { localizedTable } from '../i18n.js';
import { appendSeasonToUrl, type LaunchSeasonKey } from '../launchSeason.js';

/** CShopCategory: a sales zone (root) or a category of one. */
export interface ShopCategory {
  seq: number; name: string; eventFlag: number; openFlag: number; parentSeq: number; displayOrder: number; root: boolean;
  /** The categories of a zone, in the script's order. */
  children: number[];
  /** The packages of a category, in the script's order. */
  packages: number[];
}

/** CShopPackage. */
export interface ShopPackage {
  displaySeq: number; viewOrder: number; seq: number; name: string; type: number; price: number; description: string; caution: string;
  salesFlag: number; giftFlag: number; capsuleFlag: number; capsuleCount: number; cashName: string; priceUnit: string;
  deleteFlag: number; eventFlag: number; productAmount: number; productSeqs: number[]; itemCode: number; productCashSeq: number;
  priceCount: number; priceSeqs: number[]; deductMileage: boolean; cashType: number; cashTypeFlag: number;
}

/** CShopProduct: one property of a product's price option. */
export interface ShopProduct {
  seq: number; name: string; propertyName: string; value: string; unitName: string; price: number; priceSeq: number;
  propertyType: number; mustFlag: number; order: number; deleteFlag: number; storageGroup: number; shareFlag: number;
  itemCode: number; propertySeq: number; productType: number; unitType: number;
}

/**
 * A product's name in the player's language. The script file marks its products for the shop's keeper (Scroll of Wrath-P,
 * Chaos Card  Mini_3, [[Gold Channel Ticket_30 Day]]): a name without its own text is said without those marks.
 */
export function productLabel(name: string, say: (text: string) => string | null): string {
  const full = name.trim();
  const known = say(full);
  if (known !== null) return known;
  const plain = full.replace(/\s+/g, ' ').replace(/^\[\[(.+)\]\]$/, '$1').replace(/^D-/, '').replace(/\*+$/, '')
    .replace(/[_-](?:P|\d+|Stamp Event|Bonus\(\d+\))$/, '');
  const timed = /^(.+?)(?:_| \()(\d+) Day\)?$/.exec(plain);
  const said = say(timed?.[1] ?? plain);
  if (said === null) return name;
  return timed ? `${said} (${timed[2]} ${(say('Day') ?? 'Day').toLowerCase()})` : said;
}

/** INGAMESHOP_DISPLAY_ITEMLIST_SIZE: the packages on a page (3 x 3). */
export const PACKAGES_PER_PAGE = 9;
/** The GiftFlag of packages that may be sent as a gift. */
export const GIFT_ENABLED = 184;

const int = (text: string | undefined): number => { const n = parseInt(text ?? '', 10); return Number.isFinite(n) ? n : 0; };
const seqList = (text: string | undefined): number[] => (text ?? '').split('|').filter((s) => s.trim() !== '').map(int);
const lines = (text: string): string[] => text.split(/\r?\n/).filter((line) => line.trim() !== '');

/** The texts the product details use (I18N::Game). */
export const UNIT = localizedTable({ day: 'Day', hour: 'Hour', minute: 'Minute', second: 'Second' });

/** What GetProductInfo* answers: a value and a text (a unit or a name). */
export interface ProductInfo { value: number; text: string }

export class CashShopScript {
  /** By seq, iterated by seq (a std::map). */
  readonly categories = new Map<number, ShopCategory>();
  readonly packages = new Map<number, ShopPackage>();
  /** By product seq, in the script's order (a std::multimap). */
  readonly products = new Map<number, ShopProduct[]>();

  static parse(categoryText: string, packageText: string, productText: string): CashShopScript {
    const script = new CashShopScript();
    for (const line of lines(categoryText)) {
      const t = line.split('@');
      const category: ShopCategory = {
        seq: int(t[0]), name: t[1] ?? '', eventFlag: int(t[2]), openFlag: int(t[3]), parentSeq: int(t[4]), displayOrder: int(t[5]),
        root: int(t[6]) === 1, children: [], packages: [],
      };
      // CShopCategoryList::Append: the first one of a seq stays; a category goes under its parent if that came before.
      if (script.categories.has(category.seq)) continue;
      script.categories.set(category.seq, category);
      if (!category.root) script.categories.get(category.parentSeq)?.children.push(category.seq);
    }
    for (const line of lines(packageText)) {
      const t = line.split('@');
      const pack: ShopPackage = {
        displaySeq: int(t[0]), viewOrder: int(t[1]), seq: int(t[2]), name: t[3] ?? '', type: int(t[4]), price: int(t[5]),
        description: t[6] ?? '', caution: t[7] ?? '', salesFlag: int(t[8]), giftFlag: int(t[9]), capsuleFlag: int(t[12]),
        capsuleCount: int(t[13]), cashName: t[14] ?? '', priceUnit: t[15] ?? '', deleteFlag: int(t[16]), eventFlag: int(t[17]),
        productAmount: int(t[18]), productSeqs: seqList(t[19]), itemCode: int(t[20]), productCashSeq: int(t[21]), priceCount: int(t[22]),
        priceSeqs: seqList(t[23]), deductMileage: int(t[24]) !== 0, cashType: int(t[25]), cashTypeFlag: int(t[26]),
      };
      if (!script.packages.has(pack.seq)) script.packages.set(pack.seq, pack);
      script.categories.get(pack.displaySeq)?.packages.push(pack.seq);
    }
    for (const line of lines(productText)) {
      const t = line.split('@');
      const product: ShopProduct = {
        seq: int(t[0]), name: t[1] ?? '', propertyName: t[2] ?? '', value: t[3] ?? '', unitName: t[4] === '&nbsp;' ? '' : t[4] ?? '', price: int(t[5]),
        priceSeq: int(t[6]), propertyType: int(t[7]), mustFlag: int(t[8]), order: int(t[9]), deleteFlag: int(t[10]),
        storageGroup: int(t[11]), shareFlag: int(t[12]), itemCode: int(t[13]), propertySeq: int(t[14]), productType: int(t[15]), unitType: int(t[16]),
      };
      const list = script.products.get(product.seq) ?? [];
      list.push(product);
      script.products.set(product.seq, list);
    }
    return script;
  }

  /** InitZoneInfo: the root categories by seq. */
  zones(): ShopCategory[] {
    return [...this.categories.values()].sort((a, b) => a.seq - b.seq).filter((c) => c.root);
  }

  categoriesOf(zone: ShopCategory | null): ShopCategory[] {
    return (zone?.children ?? []).map((seq) => this.categories.get(seq)).filter((c): c is ShopCategory => Boolean(c));
  }

  /** SetNormalPackage: a category's packages (stopping at the first one the script lacks). */
  packagesOf(category: ShopCategory | null): ShopPackage[] {
    const result: ShopPackage[] = [];
    for (const seq of category?.packages ?? []) {
      const pack = this.packages.get(seq);
      if (!pack) break;
      result.push(pack);
    }
    return result;
  }

  /** GetProductInfoFromPriceSeq. */
  infoByPrice(productSeq: number, priceSeq: number, attribute: ProductAttribute): ProductInfo | null {
    for (const product of this.products.get(productSeq) ?? []) {
      if (product.priceSeq !== priceSeq) continue;
      const info = productInfo(product, attribute);
      if (info) return info;
    }
    return null;
  }

  /** GetProductInfoFromProductSeq. */
  infoByProduct(productSeq: number, attribute: ProductAttribute): ProductInfo | null {
    for (const product of this.products.get(productSeq) ?? []) {
      const info = productInfo(product, attribute);
      if (info) return info;
    }
    return null;
  }
}

/** A price as the server charges it. */
export interface ServerPrice { price: number; cashType: number }

/** The message CashShopPricesExtended: a part of a list of prices, or all of it. */
export interface ServerPriceList {
  ListNumber: number; TotalCount: number; FirstIndex: number;
  Prices: { PackageSequence: number; PriceSequence: number; Price: number; CoinIndex: number }[];
}

/** The unit the script writes behind the prices of a cash type. */
const PRICE_UNITS: Record<number, string> = localizedTable({ 508: 'W Coin(C)', 509: 'W Coin(P)', 0: 'Point' });

/**
 * The prices the server charges, which the host may have changed. They are shown instead of the ones of the script as soon
 * as all parts of their list are here; a list with a part missing is never shown.
 */
export class ServerShopPrices {
  private shown = new Map<number, Map<number, ServerPrice>>();
  private coming = new Map<number, Map<number, ServerPrice>>();
  /** Whether a whole list came: from then on, a package or an option missing in it isn't for sale. */
  private told = false;
  private listNumber = -1;
  private received = 0;

  /** Takes a part of a list. True when the list is whole: it is shown from then on. */
  add(part: ServerPriceList): boolean {
    if (part.ListNumber !== this.listNumber) { this.listNumber = part.ListNumber; this.coming = new Map(); this.received = 0; }
    if (part.FirstIndex !== this.received) return false;
    for (const { PackageSequence, PriceSequence, Price, CoinIndex } of part.Prices) {
      const prices = this.coming.get(PackageSequence) ?? new Map<number, ServerPrice>();
      prices.set(PriceSequence, { price: Price, cashType: CoinIndex });
      this.coming.set(PackageSequence, prices);
    }
    this.received += part.Prices.length;
    if (this.received !== part.TotalCount) return false;
    this.shown = this.coming;
    this.told = true;
    this.coming = new Map();
    this.received = 0;
    return true;
  }

  clear(): void {
    this.shown = new Map();
    this.told = false;
    this.coming = new Map();
    this.received = 0;
    this.listNumber = -1;
  }

  /** Whether the server sells the package, and the price option if one is given. True until the server told its list. */
  sells(pack: ShopPackage, priceSeq = 0): boolean {
    if (!this.told) return true;
    if (priceSeq === 0) return this.shown.has(pack.seq);
    return this.of(pack, priceSeq) !== null;
  }

  /** What the server charges for a package and the price option sent with it (0: the package has one price); null: not told. */
  of(pack: ShopPackage, priceSeq: number): ServerPrice | null {
    const prices = this.shown.get(pack.seq);
    if (!prices) return null;
    return prices.get(priceSeq) ?? prices.get(0) ?? (priceSeq === 0 && prices.size === 1 ? [...prices.values()][0] : null);
  }
}

/** The price of a package (the one of its first option, when it has several) or of one option, as the shop shows it. */
export function shownPrice(script: CashShopScript, server: ServerShopPrices, pack: ShopPackage, priceSeq = 0): ServerPrice & { unit: string } {
  const option = priceSeq === 0 && pack.priceCount > 1 ? pack.priceSeqs.find((seq) => server.sells(pack, seq)) ?? pack.priceSeqs[0] ?? 0 : priceSeq;
  const told = server.of(pack, option);
  if (told) return { ...told, unit: told.cashType === pack.cashType ? pack.priceUnit : PRICE_UNITS[told.cashType] ?? pack.priceUnit };
  const price = priceSeq === 0 ? pack.price : script.infoByPrice(pack.productSeqs[0] ?? 0, priceSeq, 'price')?.value ?? pack.price;
  return { price, cashType: pack.cashType, unit: pack.priceUnit };
}

export type ProductAttribute = 'period' | 'available' | 'count' | 'price' | 'itemCode' | 'name' | 'priceSeq';

// CInGameShopSystem::GetProductInfo: the property rows each attribute is read from.
function productInfo(product: ShopProduct, attribute: ProductAttribute): ProductInfo | null {
  const p = product.propertySeq;
  switch (attribute) {
    case 'period': {
      if (![2, 28, 12, 58, 10].includes(p)) return null;
      let value = int(product.value);
      let text: string = product.unitName;
      if (product.unitType === 386) {
        if (value >= 86400) { value = Math.floor(value / 86400); text = UNIT.day; }
        else if (value >= 3600) { value = Math.floor(value / 3600); text = UNIT.hour; }
        else if (value >= 60) { value = Math.floor(value / 60); text = UNIT.minute; }
        else text = UNIT.second;
      } else if (product.unitType === 174) {
        if (value >= 1440) { value = Math.floor(value / 1440); text = UNIT.day; }
        else if (value >= 60) { value = Math.floor(value / 60); text = UNIT.hour; }
        else text = UNIT.minute;
      } else if (product.unitType === 172) {
        if (value >= 24) { value = Math.floor(value / 24); text = UNIT.day; } else text = UNIT.hour;
      }
      return { value, text };
    }
    case 'available':
      return [46, 49, 48, 51, 52, 53, 50, 60].includes(p) ? { value: int(product.value), text: product.unitName } : null;
    case 'count':
      return [30, 11, 7, 8, 9, 31].includes(p) ? { value: int(product.value), text: product.unitName } : null;
    case 'price': return { value: product.price, text: convertGold(product.price) };
    case 'itemCode': return { value: product.itemCode, text: '' };
    case 'name': return { value: -1, text: product.name };
    case 'priceSeq': return { value: product.priceSeq, text: '' };
  }
}

/** ConvertGold: thousands with commas, and the given number of decimals. */
export function convertGold(amount: number, decimals = 0): string {
  const whole = Math.max(0, Math.floor(amount));
  let text = whole.toLocaleString('en-US');
  if (decimals > 0) text += `.${Math.floor(amount * 10 ** decimals) % 10 ** decimals}`;
  return text;
}

/** The script's folder of a version (ShopListManager: "<zone>.<year>.<id with three digits>"). */
export function scriptFolder(zone: number, year: number, id: number): string {
  return `${zone}.${year}.${String(id).padStart(3, '0')}`;
}

const scripts = new Map<string, Promise<CashShopScript>>();

/** A script file is large (300 KB) and the connection may be slow; the website's answers are small. */
const SCRIPT_ANSWER_MS = 20_000;
const WEBSITE_ANSWER_MS = 5_000;

/** Fetches and reads within a time: a request nobody answers is given up instead of being waited for for good. */
async function fetchWithin<T>(ms: number, url: string, init: RequestInit, read: (response: Response) => Promise<T>): Promise<T> {
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(new Error(`${url.slice(url.lastIndexOf('/') + 1)}: no answer`)), ms);
  try {
    return await read(await fetch(url, { ...init, signal: controller.signal }));
  } finally {
    clearTimeout(timer);
  }
}

export function loadCashShopScript(folder: string): Promise<CashShopScript> {
  if (!scripts.has(folder)) {
    const text = (name: string) => fetchWithin(SCRIPT_ANSWER_MS, `/data/InGameShopScript/${folder}/${name}`, {}, async (response) => {
      if (!response.ok) throw new Error(`${name}: ${response.status}`);
      // The files' own apostrophe is two bytes of another code page.
      return new TextDecoder('windows-1252').decode(await response.arrayBuffer()).replaceAll('¡¯', '\'');
    });
    scripts.set(folder, Promise.all([text('IBSCategory.txt'), text('IBSPackage.txt'), text('IBSProduct.txt')])
      .then(([c, p, r]) => CashShopScript.parse(c, p, r)));
    scripts.get(folder)!.catch(() => scripts.delete(folder));
  }
  return scripts.get(folder)!;
}

/**
 * Shown while the host has no banner of its own: the game's own neutral picture (152 x 62, as a host's one). The banner
 * of the shop's files advertises the shop of another service.
 */
export const OWN_BANNER = '/data/Interface/InGameShop/ingame_banner.OZJ';

/**
 * The link of the host's banner as a path on the host's own website ("/topup.html"); '' for none and for anything that
 * would lead elsewhere.
 */
export function sanitizeHostBannerLink(rawUrl: string | null | undefined, currentOrigin = typeof location === 'undefined' ? '' : location.origin): string {
  const trimmed = (rawUrl ?? '').trim();
  if (!trimmed || !currentOrigin || trimmed.startsWith('#') || /[\x00-\x1f\\]/.test(trimmed)) return '';
  // A path or a whole address, never a relative name ("home.html" or "example.com": which one was meant?).
  if (!trimmed.startsWith('/') && !/^https?:\/\//i.test(trimmed)) return '';
  try {
    const parsed = new URL(trimmed, currentOrigin);
    if (parsed.origin !== currentOrigin || parsed.username || parsed.password) return '';
    // "/.//example.com" is a path here, but its normalised form "//example.com" would be another site.
    if (parsed.pathname.startsWith('//')) return '';
    return `${parsed.pathname}${parsed.search}${parsed.hash}`;
  } catch {
    return '';
  }
}

/** Whether a link of the host's website (sanitizeHostBannerLink) leads to its top-up page, however it is written. */
export function isTopUpLink(link: string): boolean {
  try {
    const written = decodeURIComponent(link).toLowerCase();
    // As mobileBridge.ts hides every link with "topup.html" in it, also one that only passes it on (?next=/topup.html).
    return written.includes('topup.html') || /^\/topup\/?(?:[?#]|$)/.test(written);
  } catch {
    return true; // unreadable: not taken for harmless
  }
}

/** Whether a picture can be shown (it exists, is a picture and comes in time). */
function pictureLoads(url: string): Promise<boolean> {
  return new Promise((resolve) => {
    const image = new Image();
    const timer = setTimeout(() => resolve(false), WEBSITE_ANSWER_MS);
    const done = (loaded: boolean) => { clearTimeout(timer); resolve(loaded); };
    image.onload = () => done(true);
    image.onerror = () => done(false);
    image.src = url;
  });
}

/** The host's own banner: its picture's address and its link ('' for none). */
export interface HostCashShopBanner { imageUrl: string; linkPath: string }

/**
 * The banner the host uploaded in the admin panel; null when there is none, its picture can't be shown or the website
 * doesn't answer (the shop then shows the built-in one, without a link).
 */
export async function loadHostCashShopBanner(): Promise<HostCashShopBanner | null> {
  try {
    const data = await fetchWithin(WEBSITE_ANSWER_MS, '/api/website/cash-shop-banner', { cache: 'no-cache' }, async (response) =>
      (response.ok ? (await response.json()) as { hasCustomBanner?: unknown; version?: unknown; linkPath?: unknown } | null : null));
    if (data?.hasCustomBanner !== true) return null;
    const version = typeof data.version === 'string' ? data.version : '';
    const imageUrl = `/api/website/cash-shop-banner/image${version ? `?v=${encodeURIComponent(version)}` : ''}`;
    if (!(await pictureLoads(imageUrl))) return null;
    return {
      imageUrl,
      linkPath: typeof data.linkPath === 'string' ? sanitizeHostBannerLink(data.linkPath) : '',
    };
  } catch {
    return null;
  }
}

/** Whether the host takes payments on this realm: its top-up page has something to show. */
export async function loadTopUpEnabled(season: LaunchSeasonKey | undefined): Promise<boolean> {
  try {
    return await fetchWithin(WEBSITE_ANSWER_MS, appendSeasonToUrl('/topup/info', season), { cache: 'no-cache' }, async (response) =>
      response.ok && ((await response.json()) as { enabled?: unknown } | null)?.enabled === true);
  } catch {
    return false;
  }
}
