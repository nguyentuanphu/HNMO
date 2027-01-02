// Shows the game's interface documents (Data/Interface/RmlUi: .rml and .rcss, the same files
// the desktop client draws its windows from) in the browser. The RCSS is turned into CSS: its
// sprite sheets become images cut from the original art, theme tokens are filled in, and a
// window's data model drives the RML data bindings (data-for, data-if, {{…}}, data-attr-*,
// data-class-*, data-style-*, data-event-*).

import { onLanguageChange, watchRoot } from '../i18n.js';
import { decodeTGA } from '../formats.js';
import { FONT_FAMILY, TEXT_RENDERING, fitOverflowingLines, fitTextToBoxes, loadThemeFonts, nativeTextPx, runMarquees } from './nativeText.js';
import { createDocumentScheduler } from './rmlScheduler.js';
import { cssUrl, decoratorList, imageColorCss, ninepatchBorderWidths, onPaintArea, parseSpriteResolution, remToDocumentRem, screenLessDocument, tiledHorizontalCss } from './rcssUnits.js';
import { currentSeason } from '../dataRoot.js';
import { applySeasonNineFrame, fitSeasonNineTexts, hasSeasonNineFrame, parseThemeIni, rulesFor, SEASON_NINE_LOOK_DOCUMENTS, type SeasonNineSize } from './seasonNineLayout.js';
import { applySeasonNineArtStyle, S9_FALLBACK_WINDOW_CSS } from './seasonNineFallback.js';
import { seasonNineCanvas } from './seasonNinePictures.js';
import { completeLater, createFailureWaits, createRetryLimit, retryQuickFailures, type RetryLimit } from './pictureRetry.js';

const ROOT = '/data/Interface/RmlUi';
const THEMES: Record<string, string | null> = { classic: 'legacy', legacy: null, modern: null, s9: 'modern' }; // a theme and the one it inherits from
export const REFERENCE_HEIGHT = 480; // the interface is laid out for a 640x480 screen and scaled up

const PASSIVE_DOCUMENTS = new Set([
  'main_frame', 'mu_helper_bar', 'buff_strip', 'hud_status', 'map_name',
  'party_list', 'tooltip', 'loading', 'server_select', 'char_sel_main',
  'hnmo_onboarding', 'doppelganger_frame', 'empire_guardian_timer',
  'cursed_temple_system', 'chat_log', 'chat_input', 'system_log', 'master_level_band',
  'ultimate_autoplay_window', 'blood_castle_time', 'chaos_castle_time',
  'duel_window', 'duel_watch_frame', 'duel_watch_spectators',
  'siege_warfare', 'crywolf',
]);

/** True when touch UI controls are active via modern HUD body class or coarse pointer. */
export function isTouchViewport(): boolean {
  return typeof document !== 'undefined' && (
    document.body.classList.contains('hnmo-modern-hud') ||
    (typeof window !== 'undefined' && (window.matchMedia?.('(pointer: coarse)').matches ?? false))
  );
}

const openRmlRoots = new Set<HTMLElement>();
let bodyClassObserverInstalled = false;

function syncRmlTouchRoots(): void {
  if (typeof document === 'undefined' || !document.body) return;
  const active = document.body.classList.contains('hnmo-modern-hud');
  for (const root of openRmlRoots) {
    if (!root.isConnected) { openRmlRoots.delete(root); continue; }
    root.classList.toggle('hnmo-modern-hud', active);
  }
  syncDockedRightClearance();
}

function ensureBodyClassObserver(): void {
  if (bodyClassObserverInstalled || typeof document === 'undefined' || !document.body) return;
  bodyClassObserverInstalled = true;
  if (typeof MutationObserver === 'function') {
    new MutationObserver(syncRmlTouchRoots).observe(document.body, { attributes: true, attributeFilter: ['class'] });
  }
  if (typeof window !== 'undefined' && typeof window.addEventListener === 'function') {
    window.addEventListener('resize', syncRmlTouchRoots);
  }
}
const activeOverlayDocs = new Set<HTMLElement>();

const DOM_OVERLAYS = '#mobileHudSheet:not([hidden]), #guide:not([hidden]), .hnmo-modal:not([hidden]), .hnmo-panel-backdrop:not([hidden])';
const overlayListeners = new Set<() => void>();

/** Told after a window opened, closed, or was put away (windowFold.ts). */
export function onOverlaysChange(listener: () => void): void { overlayListeners.add(listener); }

/** The open windows the player sees; those which are put away (windowFold.ts) aren't among them. */
export function visibleOverlays(): HTMLElement[] {
  const documents = [...activeOverlayDocs].filter((el) => {
    if (!el.isConnected) activeOverlayDocs.delete(el);
    return el.isConnected && !el.hidden && el.style.display !== 'none';
  });
  return [...documents, ...(document.querySelectorAll?.<HTMLElement>(DOM_OVERLAYS) ?? [])].filter((el) => el.dataset?.folded === undefined);
}

/** Resolves the inner `#panel` (inside Shadow DOM if mounted via openDocument) for an RML window host. */
export function findRmlPanel(documentSelector: string): HTMLElement | null {
  if (typeof document === 'undefined' || typeof document.querySelector !== 'function') return null;
  const host = document.querySelector<HTMLElement>(documentSelector);
  if (!host) return null;
  return host.shadowRoot?.querySelector<HTMLElement>('#panel')
    ?? host.querySelector<HTMLElement>('#panel')
    ?? host;
}

/** Bounding boxes of currently visible non-passive RML overlay panels, excluding `excludeSelector`. */
export function visibleRmlPanelRects(excludeSelector?: string): DOMRect[] {
  if (typeof document === 'undefined') return [];
  const excluded = excludeSelector && typeof document.querySelector === 'function'
    ? document.querySelector(excludeSelector)
    : null;
  const hosts = activeOverlayDocs.size > 0
    ? [...activeOverlayDocs]
    : [...(document.querySelectorAll?.<HTMLElement>('.rml-document') ?? [])];
  const rects: DOMRect[] = [];
  for (const el of hosts) {
    if (el === excluded || !el.isConnected || el.hidden || el.style?.display === 'none' || el.dataset?.passive === 'true' || el.dataset?.folded !== undefined) continue;
    const target = el.shadowRoot?.querySelector<HTMLElement>('#panel')
      ?? el.querySelector?.<HTMLElement>('#panel')
      ?? el;
    const cs = typeof getComputedStyle === 'function' ? getComputedStyle(target) : null;
    if (cs && (cs.display === 'none' || cs.visibility === 'hidden')) continue;
    const r = target.getBoundingClientRect?.();
    if (r && r.width >= 5 && r.height >= 5) rects.push(r);
  }
  return rects;
}

export function syncDockedRightClearance(): void {
  if (typeof document === 'undefined' || typeof window === 'undefined' || typeof document.documentElement?.style?.setProperty !== 'function') return;
  const rects: DOMRect[] = [];
  for (const el of activeOverlayDocs) {
    if (!el.isConnected || el.hidden || el.style.display === 'none' || el.dataset?.folded !== undefined) continue;
    const target = el.shadowRoot?.querySelector<HTMLElement>('#panel') ?? el;
    const r = target.getBoundingClientRect?.();
    if (r && r.width >= 5 && r.height >= 5 && r.top <= 90) rects.push(r);
  }
  rects.sort((a, b) => b.right - a.right);
  let frontier = window.innerWidth - 36;
  let usedRight = 0;
  for (const r of rects) {
    if (r.right >= frontier) {
      usedRight = Math.max(usedRight, Math.ceil(window.innerWidth - r.left));
      frontier = Math.min(frontier, r.left - 24);
    }
  }
  document.documentElement.style.setProperty('--hnmo-docked-right', `${usedRight}px`);
}

let dockedClearanceRaf = 0;

/** Updates `data-panel-open="true"` on `body` and `#mobileHud` when any interactive modal/panel is open. */
export function syncOpenPanelState(): void {
  if (
    typeof document === 'undefined'
    || !document.body
    || typeof document.querySelector !== 'function'
    || typeof document.body.setAttribute !== 'function'
    || typeof document.body.removeAttribute !== 'function'
  ) {
    return;
  }
  const visible = visibleOverlays();
  const open = visible.length > 0;
  if (open) document.body.setAttribute('data-panel-open', 'true');
  else document.body.removeAttribute('data-panel-open');
  const hud = document.getElementById('mobileHud');
  if (hud) {
    if (open) hud.setAttribute('data-panel-open', 'true');
    else hud.removeAttribute('data-panel-open');
  }
  syncDockedRightClearance();
  if (typeof requestAnimationFrame === 'function' && !dockedClearanceRaf) {
    dockedClearanceRaf = requestAnimationFrame(() => {
      dockedClearanceRaf = 0;
      syncDockedRightClearance();
    });
  }
  for (const listener of overlayListeners) listener();
}

// A window's data model: the values the RML binds to and its event handlers. The view calls
// __update after an event so the bindings show the new values.
export type RmlModel = Record<string, unknown> & { __update?: () => void };

// An opened interface document.
export interface RmlDocument {
  host: HTMLDivElement;
  root: HTMLDivElement;
  update(): void;
  $<E extends HTMLElement = HTMLElement>(selector: string): E | null;
  /** Set when the document is drawn from its Season 9 frame: the window's size in the frame's units. */
  seasonNine: SeasonNineSize | null;
  setScale(value: number): void;
  close(): void;
}

interface FoundFile { url: string; text: string }
// A sprite of a sheet: the image and the rectangle (x, y, w, h) on it.
interface Sprite { src: string | null; rect: number[]; resolution?: number }
type Sprites = Map<string, Sprite>;
interface Sheet { url: string; width: number; height: number }
// complete: false when one of its pictures failed to load, so the next open prepares it again.
interface PreparedDocument { xml: Document; css: string; complete: boolean; seasonNine: SeasonNineSize | null }
// A bound value's updater; runs with the scope of names the expressions see.
type Scope = Record<string | symbol, unknown>;
type Updater = (scope: Scope) => void;
type Locals = Record<string, unknown>;

let theme = 'legacy';
const textCache = new Map<string, Promise<string | null>>();
/** How a stylesheet names a picture of the Season 9 interface (s9tex://scroll01.png). */
const S9_PICTURE = 's9tex://';
const imageCache = new Map<string, Promise<HTMLCanvasElement | null>>();
const spriteCache = new Map<string, Promise<string | null>>();
const tokenCache = new Map<string, Promise<Record<string, string>>>();
const RML_FETCH_TIMEOUT_MS = 30_000;
/** Pictures that failed to load so far (a missing file, 404, is not a failure). */
let pictureFailures = 0;
/** When a window that stays open may ask again for a picture that failed. */
export const failureWaits = createFailureWaits();
/** Per picture being loaded: resolves when a request for it fails (it may still arrive with the next one). */
const requestFailures = new Map<string, Promise<void>>();

function pictureFailed(url: string): void {
  pictureFailures++;
  failureWaits.failed(url);
}

async function fetchWithTimeout(url: string, timeoutMs = RML_FETCH_TIMEOUT_MS): Promise<Response> {
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(new Error(`Timed out fetching ${url}`)), timeoutMs);
  (timer as { unref?: () => void }).unref?.();
  try {
    return await fetch(url, { signal: controller.signal });
  } finally {
    clearTimeout(timer);
  }
}

async function fetchText(url: string): Promise<string | null> {
  if (!textCache.has(url)) {
    let pending!: Promise<string | null>;
    pending = (async () => {
      try {
        const response = await fetchWithTimeout(url);
        if (response.status === 404) return null;
        if (!response.ok) throw new Error(`HTTP ${response.status} fetching ${url}`);
        return await response.text();
      } catch (error) {
        if (textCache.get(url) === pending) textCache.delete(url);
        throw error;
      }
    })();
    textCache.set(url, pending);
  }
  return textCache.get(url)!;
}

function themeChain(look = theme): string[] {
  const chain: string[] = [];
  for (let t: string | null = look; t; t = THEMES[t]) chain.push(t);
  return chain;
}


// A document as the desktop client finds it: the theme's fork, then its base theme's, then the shared one.
async function findDocument(name: string, look = theme): Promise<FoundFile> {
  for (const t of themeChain(look)) {
    const url = `${ROOT}/themes/${t}/${name}.rml`;
    const text = await fetchText(url);
    if (text) return { url, text };
  }
  const url = `${ROOT}/${name}.rml`;
  const text = await fetchText(url);
  if (!text) throw new Error(`Interface document ${name}.rml not found`);
  return { url, text };
}

async function findStylesheet(href: string, documentUrl: string, look = theme): Promise<FoundFile | null> {
  const relative = new URL(href, `http://x${documentUrl}`).pathname;
  const fileName = href.split('/').pop();
  const themed = themeChain(look).map((t) => `${ROOT}/themes/${t}/${fileName}`);
  // When a shared root .rml references a stylesheet by name, check the active theme chain first so it doesn't 404 on ROOT.
  // When an explicit themes/... path is passed (e.g. themes/legacy/hnmo_window.rcss), don't probe nonexistent theme copies.
  const candidates = href.startsWith('themes/')
    ? [relative]
    : relative === `${ROOT}/${fileName}`
      ? [...themed, relative]
      : [...new Set([relative, ...themed, `${ROOT}/${fileName}`])];
  for (const url of candidates) {
    const text = await fetchText(url);
    if (text) return { url, text };
  }
  return null;
}

async function loadTokens(look = theme): Promise<Record<string, string>> {
  let tokens = tokenCache.get(look);
  if (!tokens) {
    let pending!: Promise<Record<string, string>>;
    pending = (async () => {
      try {
        const values: Record<string, string> = {};
        for (const t of themeChain(look).reverse()) {
          const text = await fetchText(`${ROOT}/themes/${t}/tokens.ini`);
          for (const line of (text ?? '').split(/\r?\n/)) {
            const match = line.match(/^\s*([\w-]+)\s*=\s*(.*?)\s*$/);
            if (match && !line.trim().startsWith(';')) values[match[1]] = match[2];
          }
        }
        return values;
      } catch (error) {
        if (tokenCache.get(look) === pending) tokenCache.delete(look);
        throw error;
      }
    })();
    tokens = pending;
    tokenCache.set(look, tokens);
  }
  return tokens;
}

/** A token of the theme in use (tokens.ini, e.g. "server-load-base"), for values a window computes itself. */
export async function themeToken(name: string): Promise<string | undefined> {
  return (await loadTokens())[name];
}

// ---------- images ----------

// The 2D context of an interface image canvas, kept in main memory (willReadFrequently): these canvases are
// only read back (toBlob / toDataURL for CSS). A GPU-backed canvas makes every read-back wait for the GPU to
// finish the queued 3D frames: with a software GPU (no graphics card, e.g. CI runners) that blocked the page
// for seconds whenever a window opened with images not seen before (a CPU profile in the world: ~90% in toBlob).
export function canvasContext2d(canvas: HTMLCanvasElement): CanvasRenderingContext2D {
  return canvas.getContext('2d', { willReadFrequently: true })!;
}

// An image of the game's data as a canvas: .jpg/.tga (served from the .OZJ/.OZT files).
/** Returns PNG bytes when a buffer is a PNG or a Season 9 .OZP (4-byte duplicate PNG header); otherwise null. */
export function decodeOzpOrPngBytes(bytes: Uint8Array): Uint8Array | null {
  if (bytes.length >= 12
    && bytes[0] === 0x89 && bytes[1] === 0x50 && bytes[2] === 0x4e && bytes[3] === 0x47
    && bytes[4] === 0x89 && bytes[5] === 0x50 && bytes[6] === 0x4e && bytes[7] === 0x47
    && bytes[8] === 0x0d && bytes[9] === 0x0a && bytes[10] === 0x1a && bytes[11] === 0x0a) {
    return bytes.subarray(4);
  }
  if (bytes.length >= 8
    && bytes[0] === 0x89 && bytes[1] === 0x50 && bytes[2] === 0x4e && bytes[3] === 0x47
    && bytes[4] === 0x0d && bytes[5] === 0x0a && bytes[6] === 0x1a && bytes[7] === 0x0a) {
    return bytes;
  }
  return null;
}

export async function loadImage(url: string): Promise<HTMLCanvasElement | null> {
  if (!imageCache.has(url)) {
    let pending!: Promise<HTMLCanvasElement | null>;
    pending = (async () => {
      let requestFailed!: () => void;
      requestFailures.set(url, new Promise<void>((resolve) => { requestFailed = resolve; }));
      try {
        if (url.startsWith(S9_PICTURE)) return await seasonNineCanvas(url.slice(S9_PICTURE.length).replace(/\.\w+$/, ''));
        const bytes = await retryQuickFailures(async () => {
          const response = await fetchWithTimeout(url);
          if (response.status === 404) return null;
          if (!response.ok) throw new Error(`HTTP ${response.status} fetching ${url}`);
          return new Uint8Array(await response.arrayBuffer());
        }, { onFailure: requestFailed });
        if (!bytes) {
          failureWaits.loaded(url);
          return null;
        }
        const canvas = document.createElement('canvas');
        const pngBytes = decodeOzpOrPngBytes(bytes);
        if (pngBytes) {
          const bitmap = await createImageBitmap(new Blob([new Uint8Array(pngBytes)], { type: 'image/png' }));
          canvas.width = bitmap.width;
          canvas.height = bitmap.height;
          canvasContext2d(canvas).drawImage(bitmap, 0, 0);
        } else if (bytes[0] === 0xff && bytes[1] === 0xd8) {
          const bitmap = await createImageBitmap(new Blob([bytes], { type: 'image/jpeg' }));
          canvas.width = bitmap.width;
          canvas.height = bitmap.height;
          canvasContext2d(canvas).drawImage(bitmap, 0, 0);
        } else {
          const { width, height, pixels } = decodeTGA(bytes);
          canvas.width = width;
          canvas.height = height;
          canvasContext2d(canvas).putImageData(new ImageData(new Uint8ClampedArray(pixels.buffer, pixels.byteOffset, pixels.length), width, height), 0, 0);
        }
        failureWaits.loaded(url);
        return canvas;
      } catch (error) {
        if (imageCache.get(url) === pending) imageCache.delete(url);
        pictureFailed(url);
        console.warn('Interface image', url, error);
        return null;
      } finally {
        requestFailures.delete(url);
      }
    })();
    imageCache.set(url, pending);
  }
  return imageCache.get(url)!;
}

// A whole sprite sheet as an object URL for CSS (one per image; sprites are cut with CSS).
const sheetCache = new Map<string, Promise<Sheet | null>>();
async function sheetOf(url: string, limit?: RetryLimit): Promise<Sheet | null> {
  if (!sheetCache.has(url)) {
    let pending!: Promise<Sheet | null>;
    pending = (async () => {
      const image = await loadImage(url);
      if (!image) {
        if (!imageCache.has(url) && sheetCache.get(url) === pending) sheetCache.delete(url);
        return null;
      }
      const blob = await new Promise<Blob | null>((resolve) => image.toBlob(resolve, 'image/png'));
      if (!blob) {
        pictureFailed(url);
        if (sheetCache.get(url) === pending) sheetCache.delete(url);
        return null;
      }
      return { url: URL.createObjectURL(blob), width: image.width, height: image.height };
    })();
    sheetCache.set(url, pending);
  }
  const sheet = sheetCache.get(url)!;
  return limit ? limit.wait(sheet, requestFailures.get(url)) : sheet;
}

// CSS that stretches the rectangle (x, y, w, h) of a sheet over the element's box.
function spriteBackground(sheet: Sheet, rect: number[] | undefined, repeat = false): string {
  const [x, y, w, h] = rect ?? [0, 0, sheet.width, sheet.height];
  if (repeat && x === 0 && y === 0 && w === sheet.width && h === sheet.height) return `background: url("${sheet.url}") 0 0 repeat;`;
  const sizeX = (sheet.width / w) * 100, sizeY = (sheet.height / h) * 100;
  const posX = sheet.width === w ? 0 : (x / (sheet.width - w)) * 100;
  const posY = sheet.height === h ? 0 : (y / (sheet.height - h)) * 100;
  return `background: url("${sheet.url}") ${posX.toFixed(4)}% ${posY.toFixed(4)}% / ${sizeX.toFixed(4)}% ${sizeY.toFixed(4)}% no-repeat;`;
}

// A piece of an image as an object URL, for border-image and stacked backgrounds.
async function spriteUrl(url: string | null, rect: number[] | null | undefined, limit?: RetryLimit): Promise<string | null> {
  const key = `${url}#${rect ? rect.join(',') : ''}`;
  if (!spriteCache.has(key)) {
    let pending!: Promise<string | null>;
    pending = (async () => {
      const image = url ? await loadImage(url) : null;
      if (!image) {
        // A picture that failed (not a missing file) is asked for again the next time.
        if (url && !imageCache.has(url) && spriteCache.get(key) === pending) spriteCache.delete(key);
        return null;
      }
      const [x, y, w, h] = rect ?? [0, 0, image.width, image.height];
      const canvas = document.createElement('canvas');
      canvas.width = Math.max(1, Math.round(w));
      canvas.height = Math.max(1, Math.round(h));
      canvasContext2d(canvas).drawImage(image, x, y, w, h, 0, 0, w, h);
      const blob = await new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, 'image/png'));
      if (!blob) {
        if (url) pictureFailed(url);
        if (spriteCache.get(key) === pending) spriteCache.delete(key);
        return null;
      }
      return URL.createObjectURL(blob);
    })();
    spriteCache.set(key, pending);
  }
  const cut = spriteCache.get(key)!;
  return limit ? limit.wait(cut, requestFailures.get(url ?? '')) : cut;
}

// RmlUi's <img src rect>: the image's rect (x y w h) stretched over the element. The game's own
// images named relative to the documents (.tga / .jpg, "../../../newui_number1.tga": from a theme's
// folder, i.e. Data/Interface) are decoded here; other sources are left to the browser.
const GAME_IMAGE = /^\.\.\/.*\.(tga|jpe?g)$/i;

/** Shows the image's current source and rect; runs on every update. One that failed is asked for again after a growing wait. */
export function syncGameImage(img: HTMLElement): void {
  const src = img.dataset.rmlSrc ?? '';
  const rect = img.dataset.rmlRect ?? '';
  const key = `${src}#${rect}`;
  if (img.dataset.rmlShown === key) return;
  const url = src ? new URL(src, `http://x${ROOT}/themes/legacy/`).pathname : '';
  if (url && failureWaits.mustWait(url)) {
    delete img.dataset.rmlShown;
    img.removeAttribute('src');
    return;
  }
  img.dataset.rmlShown = key;
  if (!url) { img.removeAttribute('src'); return; }
  const numbers = rect.trim() ? rect.trim().split(/\s+/).map(Number) : [];
  void spriteUrl(url, numbers.length === 4 ? numbers : null).then((cut) => {
    if (img.dataset.rmlShown !== key) return;
    if (cut) { img.setAttribute('src', cut); return; }
    img.removeAttribute('src');
    if (failureWaits.hasFailed(url)) delete img.dataset.rmlShown;
  });
}

// ---------- RCSS to CSS ----------

const px = (value: unknown): number => Number(String(value).replace(/px|dp/, ''));

function parseSpritesheets(rcss: string, sheetUrl: string): { sprites: Sprites; rest: string } {
  const sprites: Sprites = new Map();
  const blocks = rcss.replace(/@spritesheet\s+[\w-]+\s*\{([^}]*)\}/g, (_, body: string) => {
    let src: string | null = null;
    let resolution = 1;
    const rects: [string, number[]][] = [];
    for (const part of body.split(';')) {
      const [key, ...rest] = part.split(':');
      if (!key?.trim() || !rest.length) continue;
      const value = rest.join(':').trim();
      if (key.trim() === 'src') src = new URL(value.replace(/["']/g, ''), `http://x${sheetUrl}`).pathname;
      else if (key.trim() === 'resolution') resolution = parseSpriteResolution(value);
      else rects.push([key.trim(), value.split(/\s+/).slice(0, 4).map(px)]);
    }
    for (const [name, rect] of rects) sprites.set(name, { src, rect, resolution });
    return '';
  });
  return { sprites, rest: blocks };
}

// The file behind a decorator's image name: its sprite's sheet, or a file named relative to the stylesheet.
function decoratorImageUrl(sprites: Sprites, name: string, sheetUrl: string): string {
  const sprite = sprites.get(name);
  if (!sprite && name.startsWith(S9_PICTURE)) return name;
  return sprite ? sprite.src ?? '' : new URL(name, `http://x${sheetUrl}`).pathname;
}

// The image a decorator draws, stretched over the element (RmlUi's image decorator).
async function imageCss(this: { sprites: Sprites; sheetUrl: string; limit?: RetryLimit }, arg: string): Promise<string> {
  const tokens = arg.trim().split(/\s+/);
  const name = tokens[0].replace(/["']/g, '');
  const sprite = this.sprites.get(name);
  const url = decoratorImageUrl(this.sprites, name, this.sheetUrl);
  const natural = tokens.find((t) => t === 'repeat-x' || t === 'repeat-y' || t === 'no-repeat');
  if (tokens.includes('cover') || natural) {
    const cut = await spriteUrl(url || null, sprite?.rect ?? null, this.limit);
    if (!cut) return 'background: none;';
    if (natural) return `background: url("${cut}") ${tokens.slice(tokens.indexOf(natural) + 1).join(' ') || 'left top'} ${natural};`;
    const align = tokens.slice(tokens.indexOf('cover') + 1).filter((t) => t !== 'flip-horizontal').join(' ') || 'center center';
    return `background: url("${cut}") ${align} / cover no-repeat;`;
  }
  const sheet = await sheetOf(url, this.limit);
  if (!sheet) return 'background: none;';
  return spriteBackground(sheet, sprite?.rect, tokens.includes('tile'));
}

// RmlUi's ninepatch(outer, inner): the inner sprite marks the stretched middle of the outer one.
async function ninepatchCss(args: string, sprites: Sprites, limit?: RetryLimit): Promise<string> {
  const [outerName, innerName] = args.split(',').map((s) => s.trim());
  const outer = sprites.get(outerName);
  const inner = sprites.get(innerName);
  if (!outer) return '';
  const url = await spriteUrl(outer.src, outer.rect, limit);
  if (!inner) return `background: ${cssUrl(url)} 0 0 / 100% 100% no-repeat;`;
  const [ox, oy, ow, oh] = outer.rect;
  const [ix, iy, iw, ih] = inner.rect;
  const top = iy - oy, left = ix - ox, right = ox + ow - (ix + iw), bottom = oy + oh - (iy + ih);
  const [bt, br, bb, bl] = ninepatchBorderWidths(top, right, bottom, left, outer.resolution ?? 1);
  return `box-sizing: border-box; border-style: solid; border-color: transparent; border-image: ${cssUrl(url)} ${top} ${right} ${bottom} ${left} fill stretch; border-width: ${bt}px ${br}px ${bb}px ${bl}px;`;
}

// tiled-box / tiled-horizontal(left, centre, right): drawn as stacked backgrounds.
async function tiledCss(kind: string, args: string, sprites: Sprites, limit?: RetryLimit): Promise<string> {
  const names = args.split(',').map((s) => s.trim().split(/\s+/)[0]);
  const urls = await Promise.all(names.map((n) => { const sprite = sprites.get(n); return sprite ? spriteUrl(sprite.src, sprite.rect, limit) : null; }));
  const sizes = names.map((n) => sprites.get(n)?.rect ?? [0, 0, 0, 0]);
  if (kind === 'tiled-horizontal' && urls.length >= 3) {
    return tiledHorizontalCss(urls, sizes[0][2], sizes[2][2]);
  }
  if (kind === 'tiled-box' && urls.length >= 9) {
    const [tl, t, tr, l, c, r, bl, b, br] = urls;
    const [, , tlw, tlh] = sizes[0];
    const [, , brw, brh] = sizes[8];
    return `background: ${cssUrl(tl)} left top no-repeat, ${cssUrl(tr)} right top no-repeat, ${cssUrl(bl)} left bottom no-repeat, ${cssUrl(br)} right bottom no-repeat,`
      + ` ${cssUrl(t)} ${tlw}px top / calc(100% - ${tlw + brw}px) ${tlh}px no-repeat, ${cssUrl(b)} ${tlw}px bottom / calc(100% - ${tlw + brw}px) ${brh}px no-repeat,`
      + ` ${cssUrl(l)} left ${tlh}px / ${tlw}px calc(100% - ${tlh + brh}px) no-repeat, ${cssUrl(r)} right ${tlh}px / ${brw}px calc(100% - ${tlh + brh}px) no-repeat,`
      + ` ${cssUrl(c)} ${tlw}px ${tlh}px / calc(100% - ${tlw + brw}px) calc(100% - ${tlh + brh}px) no-repeat;`;
  }
  return urls[0] ? `background: ${cssUrl(urls[0])} 0 0 / 100% 100% no-repeat;` : '';
}

async function replaceAsync(text: string, pattern: RegExp, replacer: (match: string, ...groups: string[]) => Promise<string>): Promise<string> {
  const jobs: Promise<string>[] = [];
  text.replace(pattern, (match: string, ...groups: string[]) => { jobs.push(replacer(match, ...groups)); return ''; });
  const results = await Promise.all(jobs);
  let i = 0;
  return text.replace(pattern, () => results[i++]);
}

function outlineShadow(width: string, color: string): string {
  const w = px(width) || 1;
  return `text-shadow: ${[[-w, 0], [w, 0], [0, -w], [0, w], [-w, -w], [w, w], [-w, w], [w, -w]].map(([x, y]) => `${x}px ${y}px 0 ${color}`).join(', ')};`;
}

// Every sprite of the stylesheets loaded so far, for decorators a data model sets at run time
// (data-style-decorator="image(name)", e.g. the HUD's skill icons).
const knownSprites: Sprites = new Map();
const decoratorCss = new Map<string, Promise<string>>();

// Sprites drawn at run time (HNMO's skills wear a game icon in another colour): a name and how to
// draw it from a known sprite.
const shiftedSprites = new Map<string, { base: string; hue: number }>();

/** Makes `name` a sprite: the sprite `base` with its colours turned by `hue` degrees. */
export function registerHueShiftedSprite(name: string, base: string, hue: number): void {
  shiftedSprites.set(name, { base, hue });
}

async function hueShiftedCss(shift: { base: string; hue: number }): Promise<string> {
  const sprite = knownSprites.get(shift.base);
  const url = sprite ? await spriteUrl(sprite.src, sprite.rect) : null;
  const image = url ? await fetch(url).then((r) => r.blob()).then((blob) => createImageBitmap(blob)).catch(() => null) : null;
  if (!image) return 'background: none;';
  const canvas = document.createElement('canvas');
  canvas.width = image.width;
  canvas.height = image.height;
  const context = canvasContext2d(canvas);
  context.filter = `hue-rotate(${shift.hue}deg) saturate(1.3)`;
  context.drawImage(image, 0, 0);
  return `background: url("${canvas.toDataURL()}") 0 0 / 100% 100% no-repeat;`;
}

/** The CSS background for an RCSS decorator value ("image(sprite)", "none"). */
export function decoratorBackground(value: string): Promise<string> {
  if (!decoratorCss.has(value)) {
    const match = /^\s*(image|additive-image)\((.*)\)\s*$/.exec(value);
    const shift = match ? shiftedSprites.get(match[2].trim()) : undefined;
    const failuresBefore = pictureFailures;
    const pending = shift ? hueShiftedCss(shift)
      : match ? imageCss.call({ sprites: knownSprites, sheetUrl: '/' }, match[2]) : Promise.resolve('background: none;');
    decoratorCss.set(value, pending);
    void pending.then((css) => {
      if (css === 'background: none;' && (shift || pictureFailures !== failuresBefore) && decoratorCss.get(value) === pending) decoratorCss.delete(value);
    }, () => undefined);
    return pending;
  }
  return decoratorCss.get(value)!;
}

/** The picture a decorator value draws from, '' for none. */
function decoratorPicture(value: string): string {
  const arg = /^\s*(?:image|additive-image)\((.*)\)\s*$/.exec(value)?.[1].trim();
  if (!arg) return '';
  const name = shiftedSprites.get(arg)?.base ?? arg.split(/\s+/)[0].replace(/["']/g, '');
  return decoratorImageUrl(knownSprites, name, '/');
}

/** Draws a bound decorator; runs on every update. One whose picture failed is asked for again after a growing wait. */
export function applyDecorator(element: HTMLElement, value: unknown): void {
  const text = value === undefined || value === null ? 'none' : String(value);
  if (element.dataset.decorator === text) return;
  const url = decoratorPicture(text);
  if (url && failureWaits.mustWait(url)) {
    delete element.dataset.decorator;
    if (element.style.background !== 'none') element.style.background = 'none';
    return;
  }
  element.dataset.decorator = text;
  const arg = /^\s*(?:image|additive-image)\((.*)\)\s*$/.exec(text)?.[1].trim();
  const shift = arg ? shiftedSprites.get(arg) : undefined;
  let baseShown = false;
  if (shift) {
    // Show the unshifted game icon right away while the hue-shifted copy renders (avoids blank slots).
    const baseText = `image(${shift.base})`;
    void decoratorBackground(baseText).then((baseCss) => {
      if (element.dataset.decorator !== text || baseShown || element.style.background.includes('data:image/')) return;
      if (baseCss !== 'background: none;') {
        baseShown = true;
        element.style.background = baseCss.replace(/^background:\s*/, '').replace(/;\s*$/, '');
      }
    });
  }
  void decoratorBackground(text).then((css) => {
    if (element.dataset.decorator !== text) return;
    if (css === 'background: none;') {
      if (failureWaits.hasFailed(url)) delete element.dataset.decorator;
      if (baseShown) return;
    }
    baseShown = true;
    element.style.background = css.replace(/^background:\s*/, '').replace(/;\s*$/, '');
  });
}

function addRcssBorderStyle(css: string): string {
  const hasStyle = /\b(none|hidden|dotted|dashed|solid|double|groove|ridge|inset|outset)\b/i;
  const visibleWidth = /border-width\s*:\s*(?!0(?:px)?\s*;)/i;
  return css
    .replace(/\b(border(?:-(?:top|right|bottom|left))?)\s*:\s*([^;{}]+);/gi, (all, prop: string, val: string) => {
      const trimmed = val.trim();
      if (hasStyle.test(trimmed)) return all;
      const m = /^(\d+(?:\.\d+)?(?:px|em|rem|dp))\s+(.+)$/i.exec(trimmed);
      if (!m) return all;
      return `${prop}: ${m[1]} solid ${m[2]};`;
    })
    .replace(/\{([^{}]+)\}/g, (all, body: string) => {
      if (/border-style\s*:/i.test(body)) return all;
      if (visibleWidth.test(body) && /border-color\s*:/i.test(body)) {
        return `{${body} border-style: solid; }`;
      }
      return all;
    });
}

export async function rcssToCss(rcss: string, sheetUrl: string, sprites: Sprites = new Map(), limit?: RetryLimit, look = theme): Promise<string> {
  const tokenValues = await loadTokens(look);
  let text = rcss.replace(/\/\*[\s\S]*?\*\//g, '');
  const parsed = parseSpritesheets(text, sheetUrl);
  for (const [name, sprite] of parsed.sprites) {
    sprites.set(name, sprite);
    // Another look's pictures of the same name must not reach the windows drawn in the page's own one.
    if (look === theme || !knownSprites.has(name)) knownSprites.set(name, sprite);
  }
  text = parsed.rest
    .replace(/token\(([\w-]+)\)/g, (_, name: string) => tokenValues[name] ?? 'inherit')
    .replace(/(\d)dp\b/g, '$1px');
  // A rem is the document's root font size (negative lengths too): a variable set on open (rcssUnits.ts).
  text = screenLessDocument(remToDocumentRem(text))
    .replace(/rgba\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+(?:\.\d+)?)\s*\)/g, (all: string, r: string, g: string, b: string, a: string) => (a.includes('.') ? all : `rgba(${r}, ${g}, ${b}, ${(Number(a) / 255).toFixed(3)})`))
    // RCSS colours with alpha 0-255 in four hex pairs are the same as CSS's #rrggbbaa.
    .replace(/font-effect:\s*outline\(\s*([\d.]+px)\s+([^)]+)\)\s*;/g, (_, w: string, c: string) => outlineShadow(w, c.trim()))
    .replace(/font-effect:\s*shadow\(\s*([\d.-]+px)\s+([\d.-]+px)\s+([^)]+)\)\s*;/g, (_, x: string, y: string, c: string) => `text-shadow: ${x} ${y} 0 ${c.trim()};`)
    .replace(/font-effect:[^;]*;/g, '')
    .replace(/image-color:\s*([^;]+);/g, (_, color: string) => imageColorCss(color))
    .replace(/tab-index:[^;]*;/g, '')
    .replace(/drag:[^;]*;/g, '')
    .replace(/nav[\w-]*:[^;]*;/g, '');
  text = await replaceAsync(text, /decorator:\s*([\w-]+)\(([^;()]*)\)\s*;/g, async (_, kind, args) => {
    if (kind === 'image' || kind === 'additive-image') {
      const css = await imageCss.call({ sprites, sheetUrl, limit }, args);
      return kind === 'additive-image' ? `${css} mix-blend-mode: screen;` : css;
    }
    if (kind === 'ninepatch') return ninepatchCss(args, sprites, limit);
    return tiledCss(kind, args, sprites, limit);
  });
  // Several decorators in one rule, or one with its own paint area (HNMO's window frame: the message box over its back).
  text = await replaceAsync(text, /decorator:\s*([\w-]+\([^;]*)\s*;/g, async (_, value) => {
    const layers = await Promise.all(decoratorList(value).map(async ({ kind, args, area }) => {
      const css = kind === 'image' ? await imageCss.call({ sprites, sheetUrl, limit }, args.replace('scale-none', 'no-repeat')) : await tiledCss(kind, args, sprites, limit);
      return /^background: (?!none;)/.test(css) ? onPaintArea(css, area) : '';
    }));
    const drawn = layers.filter(Boolean).join(', ');
    return drawn ? `background: ${drawn};` : '';
  });
  return addRcssBorderStyle(text.replace(/decorator:\s*none\s*;/g, 'background-image: none;'));
}

// ---------- data binding ----------

type Expression = (scope: Scope) => unknown;
const expressionCache = new Map<string, Expression>();

// RmlUi data expressions are close to JavaScript: names, literals, + - * / == != < > && || ! ?:,
// and "| transform" pipes, which are left out here (a single |, not ||).
function evaluate(expression: string, scope: Scope): unknown {
  // Cached by the expression as written: the bindings run every update, so no string work per call.
  let compiled = expressionCache.get(expression);
  if (!compiled) {
    const source = expression.replace(/(?<!\|)\|(?!\|)\s*[\w]+(\([^)]*\))?/g, '').trim();
    try {
      compiled = new Function('scope', `with (scope) { return (${source}); }`) as Expression;
    } catch {
      compiled = () => undefined;
    }
    expressionCache.set(expression, compiled);
  }
  try {
    return compiled(scope);
  } catch {
    return undefined;
  }
}

function scopeProxy(model: RmlModel, locals: Locals): Scope {
  return new Proxy<Scope>({}, {
    has: () => true,
    get: (_, key) => {
      if (key === Symbol.unscopables) return undefined;
      if (typeof key === 'symbol') return undefined;
      if (key in locals) return locals[key];
      if (key in model) return model[key];
      return (globalThis as unknown as Record<string, unknown>)[key] ?? '';
    },
  });
}

// Compiles an element tree into updaters; data-for repeats its element for each list entry.
function bindTree(node: Node, model: RmlModel, locals: Locals, updaters: Updater[]): void {
  if (node.nodeType === Node.TEXT_NODE) {
    const element = node;
    const template = element.textContent ?? '';
    if (template.includes('{{')) {
      updaters.push((scope) => {
        const value = template.replace(/\{\{(.*?)\}\}/g, (_, expr) => { const v = evaluate(expr, scope); return v === undefined || v === null ? '' : String(v); });
        if (element.textContent !== value) element.textContent = value;
      });
    }
    return;
  }
  if (!(node instanceof HTMLElement)) return;
  const element = node;

  const forAttr = element.getAttribute('data-for');
  if (forAttr) {
    const [itemName, listExpr] = forAttr.split(':').map((s) => s.trim());
    const [name, indexName = 'it_index'] = itemName.split(',').map((s) => s.trim());
    const template = element.cloneNode(true) as HTMLElement;
    template.removeAttribute('data-for');
    const anchor = document.createComment('data-for');
    element.replaceWith(anchor);
    const rendered: { node: HTMLElement; entryUpdaters: Updater[]; entryLocals: Locals; index: number }[] = [];
    updaters.push((scope) => {
      const value = evaluate(listExpr, scope);
      const list: unknown[] = Array.isArray(value) ? value : [];
      // Each entry keeps its element; new entries are bound, removed ones taken out.
      while (rendered.length > list.length) rendered.pop()!.node.remove();
      while (rendered.length < list.length) {
        const index = rendered.length;
        const node = template.cloneNode(true) as HTMLElement;
        const entryUpdaters: Updater[] = [];
        const entryLocals: Locals = { ...locals };
        bindTree(node, model, entryLocals, entryUpdaters);
        (rendered.length ? rendered[rendered.length - 1].node : anchor).after(node);
        rendered.push({ node, entryUpdaters, entryLocals, index });
      }
      for (const entry of rendered) {
        entry.entryLocals[name] = list[entry.index];
        entry.entryLocals[indexName] = entry.index;
        const entryScope = scopeProxy(model, entry.entryLocals);
        for (const update of entry.entryUpdaters) update(entryScope);
      }
    });
    return;
  }

  // A game image named in the document itself (its rect may still be bound).
  // (prepareDocument moved its src aside, so the browser doesn't try to load it).
  if (element.tagName === 'IMG' && element.dataset.rmlSrc !== undefined && !element.hasAttribute('data-attr-src')) {
    element.dataset.rmlRect = element.getAttribute('rect') ?? '';
    updaters.push(() => syncGameImage(element));
  }
  const ifExpr = element.getAttribute('data-if');
  if (ifExpr) updaters.push((scope) => { const v = evaluate(ifExpr, scope) ? '' : 'none'; if (element.style.display !== v) element.style.display = v; });
  const visibleExpr = element.getAttribute('data-visible');
  if (visibleExpr) updaters.push((scope) => { const v = evaluate(visibleExpr, scope) ? '' : 'hidden'; if (element.style.visibility !== v) element.style.visibility = v; });

  for (const attribute of [...element.attributes]) {
    const { name, value } = attribute;
    if (name.startsWith('data-attr-')) {
      const target = name.slice('data-attr-'.length);
      if (element.tagName === 'IMG' && (target === 'src' || target === 'rect')) {
        // A game image and its rect go through syncGameImage; any other source is the browser's.
        updaters.push((scope) => {
          const v = evaluate(value, scope);
          const text = v === undefined || v === null || v === false ? '' : String(v);
          if (target === 'rect') {
            element.dataset.rmlRect = text;
            if (element.getAttribute('rect') !== text) element.setAttribute('rect', text);
          } else if (GAME_IMAGE.test(text)) {
            element.dataset.rmlSrc = text;
          } else {
            delete element.dataset.rmlSrc;
            delete element.dataset.rmlShown;
            if (!text) element.removeAttribute('src');
            else if (element.getAttribute('src') !== text) element.setAttribute('src', text);
          }
          if (element.dataset.rmlSrc !== undefined) syncGameImage(element);
        });
        continue;
      }
      updaters.push((scope) => {
        const v = evaluate(value, scope);
        if (v === undefined || v === null || v === false) element.removeAttribute(target);
        else if (element.getAttribute(target) !== String(v)) element.setAttribute(target, String(v));
      });
    } else if (name.startsWith('data-class-')) {
      const className = name.slice('data-class-'.length);
      updaters.push((scope) => element.classList.toggle(className, Boolean(evaluate(value, scope))));
    } else if (name.startsWith('data-style-')) {
      const property = name.slice('data-style-'.length);
      if (property === 'decorator') { updaters.push((scope) => applyDecorator(element, evaluate(value, scope))); continue; }
      updaters.push((scope) => {
        const v = evaluate(value, scope);
        // A bound length in dp (e.g. the chat log's "130dp") is a reference pixel, as in the stylesheets.
        const text = v === undefined || v === null ? '' : String(v).replace(/(\d)dp\b/g, '$1px');
        // Bound text sizes follow the HNMO text size setting (--hnmo-text-scale, ui/settingsWindow.ts).
        const css = property === 'font-size' && text ? `calc(${text} * var(--hnmo-text-scale, 1))` : text;
        if (element.style.getPropertyValue(property) !== css) element.style.setProperty(property, css);
      });
    } else if (name.startsWith('data-event-')) {
      const eventName = name.slice('data-event-'.length);
      element.addEventListener(eventName, (event) => {
        const handler = model[value.trim()];
        if (typeof handler === 'function') handler.call(model, event, locals);
        else evaluate(value, scopeProxy(model, { ...locals, event }));
        model.__update?.();
      });
    } else if (name === 'data-value') {
      // Bound on form fields (input, textarea, select), which all have a value.
      const field = element as HTMLInputElement;
      element.addEventListener('input', () => { model[value] = field.value; model.__update?.(); });
      updaters.push((scope) => { const v = evaluate(value, scope); if (document.activeElement !== element) field.value = v === undefined || v === null ? '' : String(v); });
    }
  }
  for (const child of [...element.childNodes]) bindTree(child, model, locals, updaters);
}

// ---------- documents ----------

/** Settled once the font of a look's texts is there: words measured before that are measured in another font. */
async function themeFontReady(look: string): Promise<void> {
  const family = (await loadTokens(look))['font-body'];
  if (family) await document.fonts.load(`12px "${family}"`).catch(() => undefined);
}

const BASE_CSS = `
:host { all: initial; position: fixed; left: 0; top: 0; width: 0; height: 0; }
.rml-body { position: absolute; left: 0; top: 0; color: #fff; font-family: ${FONT_FAMILY}, sans-serif; font-size: calc(12px * var(--hnmo-text-scale, 1)); line-height: 1.2; text-rendering: ${TEXT_RENDERING}; }
:where(.rml-body) :where(div, p, h1, h2, h3) { display: block; margin: 0; padding: 0; box-sizing: content-box; }
:where(.rml-body) :where(img) { display: block; }
:where(.rml-body) :where(img:not([src])) { visibility: hidden; }
:where(.rml-body) :where(.counter-scaled) { transform: scale(calc(1 / var(--root-scale, 1))); }
/* A stack's count gets no wider than its cell (fitOverflowingLines), so it doesn't touch the next cell's. */
.rml-body .item-count-text { right: 1px; width: calc(18px * var(--root-scale, 1)); text-align: right; }
:where(.rml-body) :where(button, input) { font: inherit; }
.rml-body .hidden { display: none !important; }
@media (pointer: coarse) and (max-height: 520px), (pointer: coarse) and (max-width: 820px) {
  .rml-body:not(.stage):not(.hud-board) #panel {
    max-width: calc((100vw - 16px) / var(--root-scale, 1));
    max-height: calc((100vh - 20px) / var(--root-scale, 1));
    max-height: calc((100dvh - 20px) / var(--root-scale, 1));
    overflow-x: hidden;
    overflow-y: auto;
  }
}
.rml-body.hnmo-modern-hud:not(.stage):not(.hud-board) #panel {
  max-width: calc((100vw - 16px) / var(--root-scale, 1));
  max-height: calc((100vh - 20px) / var(--root-scale, 1));
  max-height: calc((100dvh - 20px) / var(--root-scale, 1));
  overflow-x: hidden;
  overflow-y: auto;
}
@media (max-width: 820px), (max-height: 520px) {
  .rml-body :is(button, [role="button"], [data-event-click], .btn, .tab, .tab-btn, input[type="checkbox"], select) {
    touch-action: manipulation;
  }
  /* Only expand touch area on isolated close buttons with no neighbours within reach. */
  .rml-body :is(#frame_corner_close, .opt-close):not(.no-touch-expand)::after {
    content: "";
    position: absolute;
    left: 50%;
    top: 50%;
    transform: translate(-50%, -50%);
    min-width: calc(44px / var(--panel-scale, var(--root-scale, 1)));
    min-height: calc(44px / var(--panel-scale, var(--root-scale, 1)));
    width: 100%;
    height: 100%;
    pointer-events: auto;
  }
  :host(.rml-friend_shell) #panel:not(.s9-frame) #tabs .btn {
    width: 21% !important;
    margin-right: 1% !important;
    padding: 0 2px !important;
    font-size: 6.5px !important;
    overflow: hidden !important;
    text-overflow: ellipsis !important;
    white-space: nowrap !important;
  }
  :host(.rml-friend_shell) #panel:not(.s9-frame) #reject {
    max-width: 32% !important;
    font-size: 8.5px !important;
    overflow: hidden !important;
    text-overflow: ellipsis !important;
    white-space: nowrap !important;
  }
  :host(.rml-friend_shell) #panel:not(.s9-frame) .actions .btn {
    font-size: 7px !important;
    padding: 0 1px !important;
    overflow: hidden !important;
    text-overflow: ellipsis !important;
    white-space: nowrap !important;
  }
  :host(.rml-mix_inventory) .mix-unwrapped {
    width: calc(156px * var(--root-scale, 1));
    white-space: normal;
    overflow-wrap: break-word;
    overflow: hidden;
  }
  :host(.rml-gens_ranking) #panel:not(.s9-frame) #gr_level_label {
    left: 13px !important;
    width: calc(74px * var(--root-scale, 1)) !important;
    text-align: left !important;
  }
  :host(.rml-gens_ranking) #panel:not(.s9-frame) #gr_title_name {
    left: 90px !important;
    width: calc(86px * var(--root-scale, 1)) !important;
    text-align: right !important;
  }
  :host(.rml-gens_ranking) #gr_rank_label,
  :host(.rml-gens_ranking) #gr_contrib_label {
    width: calc(108px * var(--root-scale, 1));
  }
  :host(.rml-gens_ranking) #gr_desc_label {
    width: calc(150px * var(--root-scale, 1));
    text-align: left;
  }
  :host(.rml-gens_ranking) .gr-desc.scroll-pane {
    height: calc(114px * var(--root-scale, 1)) !important;
    overflow-y: auto !important;
  }
  :host(.rml-my_shop) #panel:not(.s9-frame) .shop-notice,
  :host(.rml-purchase_shop) #panel:not(.s9-frame) .shop-notice {
    height: calc(126px * var(--root-scale, 1)) !important;
    line-height: 1.28;
    overflow-y: auto;
  }
  :host(.rml-option_window) .option-tab-row {
    top: 10px !important;
    height: 26px !important;
    align-items: stretch !important;
  }
  :host(.rml-option_window) .option-tab-btn {
    display: inline-flex !important;
    align-items: center !important;
    justify-content: center !important;
    box-sizing: border-box !important;
    height: 26px !important;
    line-height: 1.2 !important;
    padding: 0 4px !important;
    margin: 0 !important;
  }
  :host(.rml-option_window) .option-tab-scroll {
    top: 42px !important;
  }
}
/* A root the web scales as a whole (the 640x480 board stretched to the window, --board-scale): a
   .stage / .hud-board inside counter-scales its text by the whole scale, as on the desktop. */
.rml-body .stage { --root-scale: calc(var(--ui-scale, 1) * var(--board-scale, 1)); }
.rml-body .hud-board { --root-scale: calc(var(--hud-scale, 1) * var(--board-scale, 1)); }
`;

// Opens an interface document over the game: returns { host, root, update(), close() }.
// model: the window's data (names the RML binds to) and its event handlers.

// <body template="name">: the template's body (e.g. window_shell.rml's frame) takes the document's
// place and the document's own content goes into the template's content element, as RmlUi does.
async function applyTemplate(xml: Document, name: string, look = theme): Promise<void> {
  const found = await findDocument(name, look);
  const shell = new DOMParser().parseFromString(found.text.replace(/&nbsp;/g, '&#160;').replace(/<\/?template\b[^>]*>/g, ''), 'text/html');
  const contentId = /<template\b[^>]*\bcontent="([^"]+)"/.exec(found.text)?.[1] ?? 'content';
  const slot = shell.getElementById(contentId);
  if (!slot) return;
  for (const child of [...xml.body.childNodes]) slot.append(shell.importNode(child, true));
  // The template's stylesheets come first, so the document's own rules win.
  for (const link of [...shell.head.querySelectorAll('link')].reverse()) {
    link.setAttribute('href', new URL(link.getAttribute('href') ?? '', `http://x${found.url}`).pathname);
    xml.head.prepend(xml.importNode(link, true));
  }
  xml.body.removeAttribute('template');
  for (const attribute of [...shell.body.attributes]) {
    if (attribute.name === 'class') xml.body.className = `${attribute.value} ${xml.body.className}`.trim();
    else if (!xml.body.hasAttribute(attribute.name)) xml.body.setAttribute(attribute.name, attribute.value);
  }
  xml.body.replaceChildren(...[...shell.body.childNodes].map((child) => xml.importNode(child, true)));
}

const scheduler = createDocumentScheduler(compileDocument, { keep: (prepared) => (prepared as PreparedDocument).complete });

/** Resolves immediately unless an urgent `openDocument` / `prepareDocument` is currently running. */
export function waitForUrgentUi(): Promise<void> {
  return scheduler.waitForUrgent();
}

/**
 * Defers non-urgent `prepareDocument` prewarms while essential startup UI is mounting, then drains them
 * one at a time in the background so they never contend with essential UI or interactive opens (e.g. `Alt+Z`).
 */
export function deferBackgroundPrepare(defer: boolean): void {
  scheduler.setDeferred(defer);
}

/** Before the name of a document drawn from its Season 9 frame, in the scheduler's keys. */
const S9_KEY = 's9:';
const S9_LOOK = 's9';
/** The same before a document which the Classic season draws from its own theme, and which documents those are. */
const CLASSIC_KEY = 'classic:';
const CLASSIC_DOCUMENTS: ReadonlySet<string> = new Set(['character_info']);

async function compileDocument(key: string): Promise<PreparedDocument> {
  if (key.startsWith(CLASSIC_KEY)) return compileLook(key.slice(CLASSIC_KEY.length), 'classic');
  if (!key.startsWith(S9_KEY)) return compileLook(key, theme);
  const name = key.slice(S9_KEY.length);
  try {
    return await compileLook(name, S9_LOOK);
  } catch (error) {
    // Never half of each: without its frame or one of its pictures the window has its other look, and is tried again next time.
    console.warn('Interface', error);
    return { ...await compileLook(name, theme), complete: false };
  }
}

async function seasonNineTheme(): Promise<ReturnType<typeof parseThemeIni>> {
  const text = await fetchText(`${ROOT}/themes/${S9_LOOK}/theme.ini`);
  if (!text) throw new Error('no Season 9 theme');
  return parseThemeIni(text);
}

async function compileLook(name: string, look: string): Promise<PreparedDocument> {
  const failuresBefore = pictureFailures;
  // The stylesheets are converted one after another, so they share one limit for pictures that are asked for again.
  const limit = createRetryLimit();
  const { url, text } = await findDocument(name, look);
  const xml = new DOMParser().parseFromString(text.replace(/&nbsp;/g, '&#160;'), 'text/html');
  const templateName = xml.body.getAttribute('template');
  if (templateName) await applyTemplate(xml, templateName, look);
  const frame = look === S9_LOOK ? await applySeasonNineFrame(xml, name, await seasonNineTheme()) : null;
  // The desktop fits a scaled panel's one-line text in a layer of its own (base.rcss, .fit-line). Here the text's outer
  // layer is fitted (nativeText.ts), which needs the text as its only child.
  for (const line of xml.querySelectorAll('.sharp-text > .text-fit.fit-line:only-child')) line.replaceWith(...line.childNodes);
  for (const img of xml.querySelectorAll('img[src]')) {
    const src = img.getAttribute('src') ?? '';
    if (GAME_IMAGE.test(src)) { img.setAttribute('data-rml-src', src); img.removeAttribute('src'); }
  }
  const links = [...xml.querySelectorAll('link[type="text/rcss"], link[href$=".rcss"]')].map((link) => link.getAttribute('href') ?? '');
  const sprites: Sprites = new Map();
  const sheets = await Promise.all(links.map((href) => findStylesheet(href, url, look)));
  const styles: string[] = [];
  // Sprite sheets of earlier stylesheets are known to later ones, so convert in order.
  for (const sheet of sheets) if (sheet) styles.push(await rcssToCss(sheet.text, sheet.url, sprites, limit, look));
  // A document's own <style> (the HTML parser puts an <rml> document's head into its body) is
  // converted here and taken out, so its raw RCSS doesn't land in the window.
  for (const style of xml.querySelectorAll('style')) { styles.push(await rcssToCss(style.textContent ?? '', url, sprites, limit, look)); style.remove(); }
  if (frame) {
    const canvasText = Boolean(xml.querySelector('.s9-canvas-text'));
    for (const file of ['s9_frames.rcss', 's9_windows.rcss']) {
      const sheet = await findStylesheet(file, url, look);
      if (!sheet) throw new Error(`${file} not found`);
      styles.push(await rcssToCss(rulesFor(sheet.text, name, canvasText), sheet.url, sprites, limit, look));
    }
    styles.push(frame.css);
  }
  const css = BASE_CSS + styles.join('\n').replace(/(^|[\s,}])body(?=[\s,{.#:[])/g, '$1.rml-body');
  return { xml, css, complete: !limit.gaveUp() && pictureFailures === failuresBefore, seasonNine: frame && { width: frame.width, height: frame.height, top: frame.top, ...(frame.canvasDp ? { canvasDp: true } : {}) } };
}

/**
 * A look for windows built on the page itself, as CSS: `rules` (RCSS) drawn with the pictures which the sheet
 * `sheetName` of the desktop client names, and those of `morePictures`.
 */
export async function compileArtSheet(sheetName: string, morePictures: string, rules: string): Promise<{ css: string; complete: boolean }> {
  const failuresBefore = pictureFailures;
  const limit = createRetryLimit();
  const sheet = await findStylesheet(sheetName, `${ROOT}/window.rml`);
  if (!sheet) return { css: '', complete: false };
  const pictures = sheet.text.replace(/\/\*[\s\S]*?\*\//g, '').match(/@spritesheet\s+[\w-]+\s*\{[^}]*\}/g) ?? [];
  const css = await rcssToCss([...pictures, morePictures, rules].join('\n'), sheet.url, new Map(), limit);
  return { css, complete: !limit.gaveUp() && pictureFailures === failuresBefore };
}

// Loads a document and turns its stylesheets into CSS once; later opens reuse it.
export function prepareDocument(name: string, urgent = false): Promise<PreparedDocument> {
  const season = currentSeason();
  const key = season === 's9' && hasSeasonNineFrame(name) ? S9_KEY : season === 'classic' && CLASSIC_DOCUMENTS.has(name) ? CLASSIC_KEY : '';
  return scheduler.prepare(key + name, urgent);
}

/** How much larger than the 640x480 layout's a scene window's rem may grow on a narrow screen. */
const NARROW_SCENE_MAX_REM = 1.25;

/**
 * A scene window's rem in screen pixels (scene-bar-scale / scene-window-scale): one original pixel at the 640x480
 * layout's scale. On a screen narrower than the layout (a phone held upright) the layout's scale would shrink the window
 * to half and its texts and buttons with it: a window that needs only `sceneWidth` original pixels across then grows to
 * the screen's width (up to 1.25 times, and never taller than the layout's height allows).
 */
export function sceneRemPx(width: number, height: number, sceneWidth?: number): number {
  const layout = Math.min(width / 640, height / REFERENCE_HEIGHT);
  if (!sceneWidth || sceneWidth >= 640 || width >= 640) return layout;
  return Math.max(layout, Math.min(width / sceneWidth, height / REFERENCE_HEIGHT, NARROW_SCENE_MAX_REM));
}

export interface OpenDocumentOptions {
  /** Element receiving `.rml-document` host; defaults to `document.body`. */
  parent?: HTMLElement;
  /** Scale factor written to `--root-scale`. */
  scale?: number;
  /** A scene window's width in original pixels on a narrow screen (sceneRemPx), asked again at each layout. */
  sceneWidth?: () => number;
  /** True for non-blocking overlays that must not suppress touch combat controls. */
  passive?: boolean;
  /** Mount hidden so callers (e.g. Auto Play HNMO tabs) can swap UI before first paint. */
  hidden?: boolean;
}

/** Adds rules for the web only to a window whose theme file the desktop reads too. */
export function addWebStyle(doc: RmlDocument, css: string): void {
  const style = document.createElement('style');
  style.textContent = css;
  doc.host.shadowRoot?.append(style);
}

export async function openDocument(
  name: string,
  model: RmlModel,
  { parent = document.body as HTMLElement, scale = 1, sceneWidth, passive = false, hidden = false }: OpenDocumentOptions = {},
): Promise<RmlDocument> {
  const { xml, css, complete, seasonNine } = await prepareDocument(name, true);
  ensureBodyClassObserver();

  const host = document.createElement('div');
  host.className = `rml-document rml-${name}`;
  const shadow = host.attachShadow({ mode: 'open' });
  const style = document.createElement('style');
  style.textContent = css;
  shadow.append(style);
  const root = document.createElement('div');
  root.className = `rml-body ${xml.body.className}`;
  root.classList.toggle('hnmo-modern-hud', document.body.classList.contains('hnmo-modern-hud'));
  openRmlRoots.add(root);
  root.style.setProperty('--root-scale', String(scale));
  root.style.setProperty('--panel-scale', String(scale));
  if (xml.body.id) root.id = xml.body.id;
  for (const child of [...xml.body.childNodes]) root.append(document.importNode(child, true));
  // <body>'s own bindings (e.g. a tooltip's position) go on the root that stands for it.
  for (const attribute of [...xml.body.attributes]) {
    if (attribute.name.startsWith('data-') && attribute.name !== 'data-model') root.setAttribute(attribute.name, attribute.value);
  }
  shadow.append(root);
  if (!seasonNine && SEASON_NINE_LOOK_DOCUMENTS.has(name)) {
    applySeasonNineArtStyle(shadow, S9_FALLBACK_WINDOW_CSS);
  }

  loadThemeFonts();
  const updaters: Updater[] = [];
  bindTree(root, model, {}, updaters);
  watchRoot(shadow); // the chosen language (i18n.ts)
  // After a change, once a frame: the rem size, the shrink-to-fit texts and the marquees, which need the layout.
  const usesRem = css.includes('--rml-rem');
  const hasMarquee = /\bmarquee\b/.test(css);
  let fitPending = false;
  const fit = () => {
    fitPending = false;
    if (!host.isConnected) return;
    if (usesRem) {
      // A rem is the native text size in screen pixels, in the units the root is laid out in.
      // Measured on a hidden 100-unit probe: a root with only absolutely placed children has no
      // width of its own, and then its transform (e.g. the auto play bar's) went unnoticed.
      let probe = root.querySelector<HTMLElement>(':scope > .rml-scale-probe');
      if (!probe) {
        probe = document.createElement('div');
        probe.className = 'rml-scale-probe';
        probe.setAttribute('aria-hidden', 'true');
        Object.assign(probe.style, { position: 'absolute', left: '0', top: '0', width: '100px', height: '0', visibility: 'hidden', pointerEvents: 'none' });
        root.append(probe);
      }
      const measured = probe.getBoundingClientRect().width / 100;
      const rootScale = measured > 0 ? measured : 1;
      // The scene windows the original drew at fixed pixels (class scene-bar-scale / scene-window-scale on their body,
      // RmlNativeText.h): a rem is one original pixel at the screen's scale of the 640x480 layout, not the text size.
      const sceneScaled = root.classList.contains('scene-bar-scale') || root.classList.contains('scene-window-scale');
      const remPx = sceneScaled ? sceneRemPx(window.innerWidth, window.innerHeight, sceneWidth?.()) : nativeTextPx();
      const rem = `${(remPx / (rootScale || 1)).toFixed(3)}px`;
      if (root.style.getPropertyValue('--rml-rem') !== rem) root.style.setProperty('--rml-rem', rem);
    }
    if (seasonNine) fitSeasonNineTexts(shadow);
    fitTextToBoxes(shadow);
    fitOverflowingLines(shadow);
    if (hasMarquee && runMarquees(shadow)) schedule();
  };
  const schedule = () => { if (!fitPending) { fitPending = true; requestAnimationFrame(fit); } };
  // A marquee starts scrolling when the pointer comes onto it.
  if (hasMarquee) {
    const onMove = () => { if (!host.isConnected) window.removeEventListener('pointermove', onMove); else schedule(); };
    window.addEventListener('pointermove', onMove, { passive: true });
  }
  const update = () => {
    const scope = scopeProxy(model, {});
    for (const updater of updaters) updater(scope);
    schedule();
  };
  model.__update = update;
  update();
  if (hidden) host.hidden = true;
  parent.append(host);
  if (seasonNine) void themeFontReady(S9_LOOK).then(schedule);
  // The bottom bar is never closed, so a window that is open gets its missing pictures as well.
  if (!complete) void completeLater(() => prepareDocument(name), () => host.isConnected, (prepared) => {
    // Opened in its other look, it keeps that one until it is opened again.
    if (Boolean(prepared.seasonNine) === Boolean(seasonNine)) style.textContent = prepared.css;
  });
  const stopLang = seasonNine ? onLanguageChange(() => schedule()) : null;
  const tracksOverlay = !passive && !PASSIVE_DOCUMENTS.has(name);
  if (!tracksOverlay) host.dataset.passive = 'true';
  if (tracksOverlay) {
    activeOverlayDocs.add(host);
    syncOpenPanelState();
  }
  return {
    host, root, update, seasonNine,
    $: <E extends HTMLElement = HTMLElement>(selector: string) => shadow.querySelector<E>(selector),
    setScale(value: number) {
      root.style.setProperty('--root-scale', String(value));
      root.style.setProperty('--panel-scale', String(value));
    },
    close() {
      stopLang?.();
      openRmlRoots.delete(root);
      host.remove();
      if (tracksOverlay) {
        activeOverlayDocs.delete(host);
        syncOpenPanelState();
      }
    },
  };
}

export function setTheme(name: string): void {
  // Never allow selecting the flat self-drawn 'modern' theme directly; auto-fallback to authentic 'legacy' (S6.3).
  const resolved = name === 'modern' ? 'legacy' : name;
  theme = THEMES[resolved] !== undefined ? resolved : 'legacy';
  tokenCache.clear();
  textCache.clear();
  scheduler.clearCache();
}
