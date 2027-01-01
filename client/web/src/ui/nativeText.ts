// The desktop client's text sizes and its shrink-to-fit rule, so the windows' texts take the same room
// as there (UITransform.cpp: TypographyScale, NativeTextPixelSize, FitTextPixelSizeToWidth; RmlNativeText,
// RmlNativeTextFit) and the font the legacy theme names (tokens.ini font-body / font-title "DejaVu Sans",
// shipped with the game in fonts/ and served from /fonts).

import { onLanguageChange, translate } from '../i18n.js';

export const REFERENCE_WIDTH = 640;
export const REFERENCE_HEIGHT = 480;
/** UI::Scaling::MaximumPanelScale. */
const MAXIMUM_PANEL_SCALE = 2;
/** kMaximumTypographyScale: the scale at which the text reaches its largest size. */
const MAXIMUM_TYPOGRAPHY_SCALE = 2.25;

export type FontRole = 'normal' | 'big' | 'fixed';
/** GetFontPointRange: the smallest and largest size of each font role. */
const POINT_RANGE: Record<FontRole, [number, number]> = { normal: [11, 16], big: [22, 32], fixed: [13, 18] };

/** The family the legacy theme's texts use (tokens.ini). */
export const FONT_FAMILY = '"DejaVu Sans"';

/**
 * How the windows' texts are drawn and measured. Without it Chrome on Linux rounds each letter's width to whole pixels,
 * and a small text gets wider than its box.
 */
export const TEXT_RENDERING = 'geometricPrecision';

/** The interface size the player chose (the options' UI size, GameConfig::GetUIScalePercent), in percent. */
let uiScalePercent = 100;
export function setUiScalePercent(percent: number): void { uiScalePercent = percent; }
export function getUiScalePercent(): number { return uiScalePercent; }

// WithUIScalePercent: the fitted scale times the chosen size, but never past what fits the window
// (unless the fitted scale itself already does).
function withUiScalePercent(fit: number, width: number, height: number): number {
  const fitsWindow = Math.min(width / REFERENCE_WIDTH, height / REFERENCE_HEIGHT);
  return Math.min(fit * uiScalePercent / 100, Math.max(fit, fitsWindow));
}

/** TypographyScale (= the panels' dp ratio): the 640x480 reference fitted to the window, 1..2, at the chosen UI size. */
export function typographyScale(width = window.innerWidth, height = window.innerHeight): number {
  return withUiScalePercent(Math.min(Math.max(Math.min(width / REFERENCE_WIDTH, height / REFERENCE_HEIGHT), 1), MAXIMUM_PANEL_SCALE), width, height);
}

/** kMaximumDockScale. */
const MAXIMUM_DOCK_SCALE = 2.25;
/** kHudFrameHeight: the HUD's height in reference units. */
const HUD_FRAME_HEIGHT = 51;
/** UI::Scaling::DockLogicalBottom: where a docked window ends, in its own units (on the HUD's top edge). */
const DOCK_LOGICAL_BOTTOM = 432;

/** The windows' scale (CappedUniformScale with kMaximumDockScale): the 640x480 reference fitted to the window, 1..2.25. */
export function uiScale(width = window.innerWidth, height = window.innerHeight): number {
  return withUiScalePercent(Math.min(Math.max(Math.min(width / REFERENCE_WIDTH, height / REFERENCE_HEIGHT), 1), MAXIMUM_DOCK_SCALE), width, height);
}

/** BottomHudScale: the HUD's and the chat's scale, 1..2. */
export function hudScale(width = window.innerWidth, height = window.innerHeight): number {
  return typographyScale(width, height);
}

/** DockTransform's offset: a docked window's top, so that its bottom (432 units) meets the HUD's top. */
export function dockTop(): number {
  return Math.max(0, window.innerHeight - HUD_FRAME_HEIGHT * hudScale() - DOCK_LOGICAL_BOTTOM * uiScale());
}

/**
 * Scale for a fixed-size RML panel (`panelWidth` x `panelHeight` in design px) so it fits inside
 * short or narrow viewports (such as landscape phones at 844x390 or portrait tablets) without clipping.
 */
export function fittedPanelScale(
  panelWidth: number,
  panelHeight: number,
  baseScale = uiScale(),
  padX = 16,
  padY = 20,
): number {
  const maxW = Math.max(240, window.innerWidth - padX);
  const maxH = Math.max(200, window.innerHeight - padY);
  const fitX = panelWidth > 0 ? maxW / panelWidth : baseScale;
  const fitY = panelHeight > 0 ? maxH / panelHeight : baseScale;
  return Math.max(0.45, Math.min(baseScale, fitX, fitY));
}

/** Height in screen pixels occupied by the bottom HUD main bar. */
export function hudBarHeight(): number {
  return HUD_FRAME_HEIGHT * hudScale();
}

/** Shared scale for the docked right window row (bag, character, quest, guild, party, shop, vault, trade, mix). */
export function dockedRowScale(
  panelWidth: number,
  panelHeight: number,
  baseScale = uiScale(),
  padX = 16,
): number {
  return fittedPanelScale(panelWidth, panelHeight, baseScale, padX, Math.max(20, hudBarHeight()));
}

/** Top offset for a docked RML panel: keeps desktop HUD alignment and always ends above the main bar when it fits. */
export function fittedDockTop(panelHeight: number, scale: number, padY = 20): number {
  const scaledHeight = panelHeight * scale;
  const room = window.innerHeight - hudBarHeight();
  if (room >= scaledHeight) return Math.min(dockTop(), Math.max(0, Math.round(room - scaledHeight)));
  return Math.max(Math.round(padY / 2), Math.round((window.innerHeight - scaledHeight) / 2));
}

/** Top offset of a panel its Season 9 frame puts `top` reference px below the screen's top: never over the HUD, centred when it is too tall. */
export function framedTop(top: number, panelHeight: number, scale: number, padY = 20): number {
  const scaledHeight = panelHeight * scale, room = window.innerHeight - HUD_FRAME_HEIGHT * hudScale();
  if (room >= scaledHeight) return Math.min(top * scale, room - scaledHeight);
  return Math.max(Math.round(padY / 2), Math.round((window.innerHeight - scaledHeight) / 2));
}

/** NativeTextPixelSize: the size the native text renderer draws at, in screen pixels. It grows more slowly than the panels. */
export function nativeTextPx(role: FontRole = 'normal', width = window.innerWidth, height = window.innerHeight): number {
  const [minimum, maximum] = POINT_RANGE[role];
  const growth = Math.min(Math.max((typographyScale(width, height) - 1) / (MAXIMUM_TYPOGRAPHY_SCALE - 1), 0), 1);
  return Math.round(minimum + (maximum - minimum) * growth);
}

/** The page's text size setting, which the windows' text sizes are multiplied with. */
export const textScale = (): number => parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--hnmo-text-scale')) || 1;

/** The largest text of a window, in the units of its layout: the rows are 13 apart, so a larger text would touch the next row. */
const LARGEST_PANEL_TEXT: Record<FontRole, number> = { normal: 10, big: 20, fixed: 12 };
/** The smallest size a text gets which is fitted into its box in a window drawn smaller than its layout. */
const MINIMUM_PANEL_TEXT_PX = 6;
const PANEL_TEXT = '--panel-text-px';

/**
 * The text size of a window drawn at `panelScale`. The native size never gets smaller than 11 px, but on a phone the
 * window itself does, and its texts then ran over each other and over the frame. `root`: the window's document, whose
 * texts are then fitted into their boxes from this size too (fitTextToBoxes, fitOverflowingLines).
 */
export function panelTextPx(panelScale: number, root?: HTMLElement, role: FontRole = 'normal'): number {
  const native = nativeTextPx(role);
  const px = Math.min(native, LARGEST_PANEL_TEXT[role] * panelScale / textScale());
  if (root) { if (px < native) root.style.setProperty(PANEL_TEXT, String(px)); else root.style.removeProperty(PANEL_TEXT); }
  return px;
}

/** The size panelTextPx gave the window of an element, or null in a window with the native size. */
function panelTextOf(element: Element): number | null {
  return parseFloat(getComputedStyle(element).getPropertyValue(PANEL_TEXT)) || null;
}

/** MinimumTextPixelSize: the smallest size a text shrunk into its box keeps. */
export function minimumTextPx(role: FontRole = 'normal'): number {
  return POINT_RANGE[role][0];
}

/** The native text size in a panel's reference pixels (a panel drawn at `panelScale`). */
export function nativeTextReferencePx(panelScale: number, role: FontRole = 'normal'): number {
  return nativeTextPx(role) / (panelScale || 1);
}

/** SceneWindowScale: how much the native text has grown against its size at 1024x768, never below 1. */
export function sceneWindowScale(): number {
  return Math.max(nativeTextPx() / nativeTextPx('normal', 1024, 768), 1);
}

/** SceneBarScale. */
export function sceneBarScale(): number {
  return Math.min(Math.max(Math.min(window.innerWidth / 800, window.innerHeight / 600), 1), 2);
}

/** FitTextPixelSizeToWidth: a text measured wider than its box drawn smaller, down to the minimum. */
export function fitTextPx(textPx: number, measuredWidth: number, boxWidth: number, minimumPx = minimumTextPx()): number {
  if (measuredWidth <= boxWidth || measuredWidth <= 0) return textPx;
  return Math.max(textPx * boxWidth / measuredWidth, Math.min(minimumPx, textPx));
}

let measureContext: CanvasRenderingContext2D | null = null;

/** The width of `text` in the theme's font at `px` pixels. */
export function measureText(text: string, px: number, bold = false): number {
  measureContext ??= document.createElement('canvas').getContext('2d');
  if (!measureContext) return text.length * px * 0.6;
  measureContext.font = `${bold ? 'bold ' : ''}${px}px ${FONT_FAMILY}, sans-serif`;
  measureContext.textRendering = TEXT_RENDERING;
  return measureContext.measureText(text).width;
}

/** NativeTextPxInBox: the native size of a text drawn into a box of `boxPx` screen pixels. */
export function nativeTextPxInBox(text: string, boxPx: number, bold = false, role: FontRole = 'normal', minimumPx = minimumTextPx(role), px = nativeTextPx(role)): number {
  if (!text || boxPx <= 0) return px;
  let fitted = fitTextPx(px, measureText(text, px, bold), boxPx, minimumPx);
  // Letters don't get narrower as evenly as their size: a hair too wide at the computed size is no reason to cut the text.
  for (let tries = 0; tries < 10 && fitted > minimumPx && measureText(text, fitted, bold) > boxPx; tries++) fitted = Math.max(fitted * 0.99, minimumPx);
  return fitted;
}

let fontsLoaded = false;
let fontsReady: Promise<unknown> = Promise.resolve();

/** Settled once the theme's font is there: a text measured before that is measured in another, narrower font. */
export const themeFontsReady = (): Promise<unknown> => fontsReady;

/** Declares the theme's font once on the page (a shadow root's own @font-face is not used by the browser). */
export function loadThemeFonts(): void {
  if (fontsLoaded) return;
  fontsLoaded = true;
  const style = document.createElement('style');
  style.textContent = `
@font-face { font-family: "DejaVu Sans"; src: url("/fonts/DejaVuSans.ttf") format("truetype"); font-weight: normal; font-style: normal; font-display: swap; }
@font-face { font-family: "DejaVu Sans"; src: url("/fonts/DejaVuSans-Bold.ttf") format("truetype"); font-weight: bold; font-style: normal; font-display: swap; }
@font-face { font-family: "Liberation Sans"; src: url("/fonts/LiberationSans-Regular.ttf") format("truetype"); font-weight: normal; font-style: normal; font-display: swap; }
@font-face { font-family: "Liberation Sans"; src: url("/fonts/LiberationSans-Bold.ttf") format("truetype"); font-weight: bold; font-style: normal; font-display: swap; }
`;
  document.head.append(style);
  if (!document.fonts?.load) return;
  fontsReady = Promise.all(['', 'bold '].map((weight) => document.fonts.load(`${weight}12px ${FONT_FAMILY}`))).catch(() => undefined);
  void fontsReady.then(fitAgain);
}

/**
 * FitNativeTextToBoxes: elements with class "native-fit" or "text-fit" draw their one-line text smaller
 * until it fits their box ("native-fit" keeps the native minimum, "text-fit" may go down to 1 px). The
 * size is set in em of the inherited size, like the desktop's pass.
 */
export function fitTextToBoxes(root: ParentNode): void {
  const elements = root.querySelectorAll<HTMLElement>('.native-fit, .text-fit');
  if (elements.length === 0) return;
  const nativePx = nativeTextPx();
  for (const element of elements) {
    if (element.offsetParent === null) continue; // not shown
    element.style.removeProperty('font-size');
    const box = element.clientWidth;
    const text = element.scrollWidth;
    if (box <= 0 || text <= box + 0.5) continue;
    const parentPx = parseFloat(getComputedStyle(element).fontSize) || 12;
    // The native minimum, in the units the element's text is laid out in.
    const panelPx = panelTextOf(element);
    const smallest = panelPx === null ? minimumTextPx() / nativePx : MINIMUM_PANEL_TEXT_PX / panelPx;
    const minimum = element.classList.contains('native-fit') ? Math.min(parentPx * smallest, parentPx) : 1;
    const px = Math.max(parentPx * box / text, minimum);
    element.style.fontSize = `${(px / parentPx).toFixed(4)}em`;
  }
}

// ---------- marquee (RmlMarquee) ----------

const MARQUEE_SPEED = 50;        // the element's own px per second
const MARQUEE_START_DELAY = 0.15;
const MARQUEE_END_PAUSE = 0.8;
const ELLIPSIS = '..';

const pointer = { x: -1, y: -1, tracked: false };
function trackPointer(): void {
  if (pointer.tracked) return;
  pointer.tracked = true;
  window.addEventListener('pointermove', (event) => { pointer.x = event.clientX; pointer.y = event.clientY; }, { capture: true, passive: true });
}

interface MarqueeState { full: string; shown: string; hoverStart: number }
const marqueeStates = new WeakMap<HTMLElement, MarqueeState>();

/** Where the text sits `elapsed` seconds into a hover: a wait, the run to the end, a pause, the run back, a pause. */
function marqueeOffset(elapsed: number, overflow: number): number {
  const run = overflow / MARQUEE_SPEED;
  if (elapsed < MARQUEE_START_DELAY) return 0;
  let t = (elapsed - MARQUEE_START_DELAY) % (2 * (run + MARQUEE_END_PAUSE));
  if (t < run) return t * MARQUEE_SPEED;
  t -= run;
  if (t < MARQUEE_END_PAUSE) return overflow;
  t -= MARQUEE_END_PAUSE;
  if (t < run) return Math.max(0, overflow - t * MARQUEE_SPEED);
  return 0;
}

/**
 * RmlMarquee: a ".marquee" text wider than its box shows its start cut with ".." and, while the pointer
 * is on it, its whole text scrolling to the end and back. Returns whether one is scrolling (call again
 * next frame then).
 */
export function runMarquees(root: ParentNode, now = performance.now() / 1000): boolean {
  const elements = root.querySelectorAll<HTMLElement>('.marquee');
  if (elements.length === 0) return false;
  trackPointer();
  let scrolling = false;
  for (const element of elements) {
    const text = element.firstChild;
    if (!(text instanceof Text) || element.childNodes.length !== 1) continue;
    let state = marqueeStates.get(element);
    const current = text.data;
    if (!state) { state = { full: current, shown: current, hoverStart: -1 }; marqueeStates.set(element, state); }
    // Text this pass didn't put there came from the model: the full text.
    if (current !== state.shown) { state.full = current; state.shown = current; }
    if (element.offsetParent === null) continue;
    const width = element.clientWidth;
    if (width <= 0) continue;
    const style = getComputedStyle(element);
    measureContext ??= document.createElement('canvas').getContext('2d');
    if (!measureContext) continue;
    measureContext.font = `${style.fontStyle} ${style.fontWeight} ${style.fontSize} ${style.fontFamily}`;
    const measure = (value: string) => measureContext!.measureText(value).width;
    const overflow = measure(state.full) - width;
    const rect = element.getBoundingClientRect();
    const hovered = overflow > 0.5 && pointer.x >= rect.left && pointer.x < rect.right && pointer.y >= rect.top && pointer.y < rect.bottom;
    element.classList.toggle('marquee-overflow', hovered);
    let shown = state.full;
    if (!hovered) {
      if (overflow > 0.5) {
        let fit = 0;
        for (let end = 1; end <= state.full.length; end++) {
          if (measure(state.full.slice(0, end) + ELLIPSIS) > width) break;
          fit = end;
        }
        shown = state.full.slice(0, fit).trimEnd() + ELLIPSIS;
      }
      if (state.hoverStart >= 0) element.scrollLeft = 0;
      state.hoverStart = -1;
    } else {
      if (state.hoverStart < 0) state.hoverStart = now;
      element.scrollLeft = marqueeOffset(now - state.hoverStart, overflow);
      scrolling = true;
    }
    if (text.data !== shown) text.data = shown;
    state.shown = shown;
  }
  return scrolling;
}

/**
 * A one-line text drawn into a box of `boxPx` screen pixels the way the desktop fits its texts: shrunk
 * towards the native minimum (FitTextPixelSizeToWidth), and when even that is too wide, cut with ".."
 * (RmlMarquee's resting state).
 */
export function fitLine(text: string, boxPx: number, bold = false, role: FontRole = 'normal', minimumPx = minimumTextPx(role), largestPx = nativeTextPx(role)): { text: string; px: number } {
  const px = nativeTextPxInBox(text, boxPx, bold, role, minimumPx, largestPx);
  if (!text || boxPx <= 0 || measureText(text, px, bold) <= boxPx) return { text, px };
  let fit = 0;
  for (let end = 1; end <= text.length; end++) {
    if (measureText(text.slice(0, end) + ELLIPSIS, px, bold) > boxPx) break;
    fit = end;
  }
  return { text: text.slice(0, fit).trimEnd() + ELLIPSIS, px };
}

interface FittedState { full: string; shown: string; boxPx: number; minimumPx?: number }
const fittedStates = new WeakMap<HTMLElement, FittedState>();
/** The fitted elements, to fit them again when the theme's font arrives or another language is chosen. */
const fitted = new Set<HTMLElement>();
let fitsLanguage = false;

function fitAgain(): void {
  for (const element of fitted) {
    const state = fittedStates.get(element);
    if (element.isConnected && state) fitElementLine(element, state.boxPx, state.minimumPx);
    else fitted.delete(element);
  }
}

function remember(element: HTMLElement): void {
  if (fitted.size > 500) for (const known of fitted) if (!known.isConnected) fitted.delete(known);
  fitted.add(element);
  if (fitsLanguage) return;
  fitsLanguage = true;
  onLanguageChange(fitAgain);
}

/**
 * Fits the one-line text of `element` (its only child, a text node the data model writes) into
 * `boxPx` screen pixels with fitLine: the size goes on the element, the cut text in its text node.
 * Call after each update of the document: a text the model wrote anew is taken as the full text.
 * It is translated before it is measured and cut: a cut English text has no translation, and a longer
 * translation would run out of the box. `minimumPx`: the smallest size, when not the native minimum.
 */
export function fitElementLine(element: HTMLElement, boxPx: number, minimumPx?: number): void {
  const node = element.firstChild;
  if (!(node instanceof Text) || element.childNodes.length !== 1 || boxPx <= 0) return;
  let state = fittedStates.get(element);
  if (!state || node.data !== state.shown) { state = { full: node.data, shown: node.data, boxPx }; fittedStates.set(element, state); }
  state.boxPx = boxPx;
  state.minimumPx = minimumPx;
  remember(element);
  const full = element.closest('[data-no-i18n], [data-game-name]') ? state.full : translate(state.full) ?? state.full;
  const panelPx = panelTextOf(element) ?? undefined;
  const bold = Number(getComputedStyle(element).fontWeight) >= 600;
  // The page's text size setting scales the bound sizes (--hnmo-text-scale): fit at the scaled size.
  const line = fitLine(full, boxPx / textScale(), bold, 'normal', minimumPx ?? (panelPx && MINIMUM_PANEL_TEXT_PX), panelPx);
  if (node.data !== line.text) node.data = line.text;
  state.shown = line.text;
  element.style.fontSize = `calc(${line.px}px * var(--hnmo-text-scale, 1))`;
}

/** fitElementLine for every centred sharp-text layer under `root`: their box is their parent. */
export function fitCentredLines(root: ParentNode): void {
  for (const element of root.querySelectorAll<HTMLElement>('.sharp-text.sharp-centre')) {
    const box = element.parentElement;
    if (!box || element.getClientRects().length === 0) continue;
    fitElementLine(element, box.getBoundingClientRect().width);
  }
}

/** David's longest line ("An item usable for the player character's class") fits its window whole at this size. */
const LUCKY_LINE_MINIMUM_PX = 9;

const FITTED_ELSEWHERE = ['sharp-centre', 'sharp-flow', 'marquee', 'native-fit', 'text-fit'];

/**
 * A one-line sharp-text layer with a width of its own whose text runs past it (a tab's label, a
 * heading in a narrow box) is fitted with fitElementLine: smaller, then cut with "..", instead of
 * spilling out of its box or being clipped mid-letter. Runs after each update (ui/rml.ts).
 */
export function fitOverflowingLines(root: ParentNode): void {
  for (const element of root.querySelectorAll<HTMLElement>('.sharp-text, .item-count-text, .lucky-line')) {
    if (element.childNodes.length !== 1 || !(element.firstChild instanceof Text)) continue;
    if (FITTED_ELSEWHERE.some((name) => element.classList.contains(name))) continue;
    const minimumPx = element.classList.contains('lucky-line') ? LUCKY_LINE_MINIMUM_PX : undefined;
    if (minimumPx === undefined && fittedStates.get(element)?.minimumPx !== undefined) continue; // its window fits it, down to a size of its own
    const box = element.clientWidth;
    if (box <= 0) continue;
    if (element.scrollWidth > box + 1 || fittedStates.has(element)) fitElementLine(element, box, minimumPx); // counter-scaled: its pixels are the screen's
  }
}

/** LineHeightPx: one line of native text in screen pixels (the font's ascent and descent). */
export function nativeLineHeightPx(role: FontRole = 'normal'): number {
  return Math.round(nativeTextPx(role) * 1.164);
}
