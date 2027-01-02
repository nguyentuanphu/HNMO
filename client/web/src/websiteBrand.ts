/** Only public host-brand fields may be applied; unknown metadata is ignored. */
export interface WebsiteBrand {
  logoUrl?: string;
  iconUrl?: string;
  backgroundUrl?: string;
  accentColor?: string;
  backgroundColor?: string;
  panelColor?: string;
  textColor?: string;
  /** Plain text, at most 200 characters. */
  shortDescription?: string;
  /** The host's own website: https only. */
  websiteLink?: string;
  discordLink?: string;
}

const HIDDEN_OR_CONTROL_RE = /[\u0000-\u001f\u007f\u200b-\u200f\u202a-\u202e\u2066-\u2069\ufeff]/g;

/** A link the host chose to show: https only, no credentials, no spaces, hidden unicode, or markup characters. */
function readHttpsLink(value: unknown): string | undefined {
  if (typeof value !== 'string' || !value || value.length > 200 || /[\s\\<>"'\u0000-\u001f\u007f\u200b-\u200f\u202a-\u202e\u2066-\u2069\ufeff]/.test(value)) return undefined;
  try {
    const url = new URL(value);
    return url.protocol === 'https:' && !url.username && !url.password ? url.href : undefined;
  } catch { return undefined; }
}

function readBrandAssetUrl(value: unknown): string | undefined {
  if (typeof value !== 'string' || !value || value.length > 500 || /[\s\\<>"'\u0000-\u001f\u007f\u200b-\u200f\u202a-\u202e\u2066-\u2069\ufeff]/.test(value)) return undefined;
  if (value.startsWith('/') && !value.startsWith('//')) return value;
  try {
    const url = new URL(value);
    return url.protocol === 'https:' && !url.username && !url.password ? url.href : undefined;
  } catch { return undefined; }
}

/** Validate again at the presentation boundary, including replies from older/custom bridges. */
export function readWebsiteBrand(value: unknown): WebsiteBrand {
  if (!value || typeof value !== 'object' || Array.isArray(value)) return {};
  const source = value as Record<string, unknown>;
  const brand: WebsiteBrand = {};
  for (const key of ['accentColor', 'backgroundColor', 'panelColor', 'textColor'] as const) {
    if (typeof source[key] === 'string' && /^#[0-9a-f]{6}$/i.test(source[key])) brand[key] = source[key];
  }
  const description = source.shortDescription;
  if (typeof description === 'string') {
    const text = description.replace(HIDDEN_OR_CONTROL_RE, '').replace(/[<>]/g, '').trim().slice(0, 200);
    if (text) brand.shortDescription = text;
  }
  for (const key of ['websiteLink', 'discordLink'] as const) {
    const link = readHttpsLink(source[key]);
    if (link) brand[key] = link;
  }
  for (const key of ['logoUrl', 'iconUrl', 'backgroundUrl'] as const) {
    const asset = readBrandAssetUrl(source[key]);
    if (asset) brand[key] = asset;
  }
  return brand;
}

function relativeLuminance(hex: string): number {
  const n = Number.parseInt(hex.slice(1), 16);
  const channels = [(n >> 16) & 255, (n >> 8) & 255, n & 255].map((c) => {
    const s = c / 255;
    return s <= 0.03928 ? s / 12.92 : Math.pow((s + 0.055) / 1.055, 2.4);
  });
  return (0.2126 * channels[0]) + (0.7152 * channels[1]) + (0.0722 * channels[2]);
}

function contrastRatio(a: string, b: string): number {
  const la = relativeLuminance(a);
  const lb = relativeLuminance(b);
  const [hi, lo] = la >= lb ? [la, lb] : [lb, la];
  return (hi + 0.05) / (lo + 0.05);
}

/** Returns the text color if readable (>= 4.5:1) against the background; otherwise chooses black or white. */
export function readableBrandText(textHex: string, backgroundHex: string): string {
  if (/^#[0-9a-f]{6}$/i.test(textHex) && /^#[0-9a-f]{6}$/i.test(backgroundHex) && contrastRatio(textHex, backgroundHex) >= 4.5) {
    return textHex;
  }
  if (!/^#[0-9a-f]{6}$/i.test(backgroundHex)) return textHex;
  return contrastRatio('#000000', backgroundHex) >= contrastRatio('#ffffff', backgroundHex) ? '#000000' : '#ffffff';
}

/** Adds appearance only; never rebuilds a feature panel or changes a gameplay value. */
export function applyWebsiteBrand(value: unknown): void {
  const brand = readWebsiteBrand(value);
  const root = document.documentElement;
  for (const [key, property] of [['accentColor', '--gold'], ['backgroundColor', '--bg'], ['panelColor', '--panel'], ['textColor', '--text']] as const) {
    const color = brand[key];
    if (color) root.style.setProperty(property, color); else root.style.removeProperty(property);
  }
  if (brand.accentColor) {
    root.style.setProperty('--gold-ink', readableBrandText('', brand.accentColor));
  } else {
    root.style.removeProperty('--gold-ink');
  }
  for (const element of document.querySelectorAll<HTMLElement>('[data-brand-description]')) {
    element.textContent = brand.shortDescription ?? '';
    element.hidden = !brand.shortDescription;
  }
  for (const [selector, link] of [['a[data-brand-website]', brand.websiteLink], ['a[data-brand-discord]', brand.discordLink]] as const) {
    for (const anchor of document.querySelectorAll<HTMLAnchorElement>(selector)) {
      anchor.hidden = !link;
      if (link) { anchor.href = link; anchor.textContent = anchor.dataset.label ?? new URL(link).hostname; } else anchor.removeAttribute('href');
    }
  }
  for (const group of document.querySelectorAll<HTMLElement>('[data-brand-links]')) {
    group.hidden = !brand.websiteLink && !brand.discordLink;
  }
  const nameEl = typeof document.querySelector === 'function' ? document.querySelector('[data-game-name]') : null;
  const monogram = brandMonogram(nameEl?.textContent ?? undefined);
  for (const crest of document.querySelectorAll<HTMLElement>('.crest')) {
    crest.textContent = monogram;
    crest.hidden = Boolean(brand.logoUrl);
  }
  for (const logo of document.querySelectorAll<HTMLImageElement>('img[data-brand-logo]')) {
    logo.hidden = !brand.logoUrl;
    logo.referrerPolicy = 'no-referrer';
    logo.addEventListener('error', () => {
      logo.hidden = true;
      for (const crest of document.querySelectorAll<HTMLElement>('.crest')) crest.hidden = false;
    }, { once: true });
    if (brand.logoUrl) logo.src = brand.logoUrl; else logo.removeAttribute('src');
  }
  const icons = document.querySelectorAll<HTMLLinkElement>('link[rel="icon"], link[rel="shortcut icon"]');
  if (brand.iconUrl) {
    if (icons.length > 0) {
      for (const link of icons) {
        if (link.dataset && !('defaultHref' in link.dataset)) {
          link.dataset.defaultHref = link.getAttribute('href') ?? '';
        }
        link.href = brand.iconUrl;
      }
    } else if (document.head && typeof document.createElement === 'function') {
      const link = document.createElement('link');
      link.rel = 'icon';
      link.dataset.brandFavicon = '1';
      link.href = brand.iconUrl;
      document.head.appendChild(link);
    }
  } else {
    for (const link of icons) {
      if (link.dataset?.brandFavicon === '1') {
        link.remove();
      } else if (link.dataset && 'defaultHref' in link.dataset) {
        const original = link.dataset.defaultHref;
        if (original) link.href = original; else link.removeAttribute('href');
        delete link.dataset.defaultHref;
      }
    }
  }
  if (brand.backgroundUrl) {
    root.style.setProperty('--theme-art', `url("${brand.backgroundUrl.replace(/"/g, '%22')}")`);
    if (root.dataset) root.dataset.brandBackground = 'custom';
  } else if (root.dataset?.brandBackground === 'custom') {
    root.style.removeProperty('--theme-art');
    delete root.dataset.brandBackground;
  }
}

/** First letter or digit of the server's name, uppercased (matching HostBrandSettings.Monogram). */
export function brandMonogram(name: string | undefined): string {
  for (const ch of (name ?? '').trim()) {
    if (/[\p{L}\p{N}]/u.test(ch)) return ch.toUpperCase();
  }
  return 'H';
}
