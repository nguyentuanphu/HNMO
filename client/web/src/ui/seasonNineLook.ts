// The look of the windows which only Season 9 has (Muun, Gremory Case, the card game, matching, shop search): the
// pictures of that season's own interface. They stand on the frame of HNMO's windows (hnmoPanel.ts), which keeps the
// older look until the pictures are there, and in the other seasons.

import { currentSeason } from '../dataRoot.js';
import { createHnmoPanel, type HnmoPanel } from './hnmoPanel.js';
import { getUiScalePercent } from './nativeText.js';
import { seasonNinePicture } from './seasonNinePictures.js';

/** A window's size in the pixels of the season's own layout, which was drawn for a screen 768 high. */
const SIZE = { width: 327, height: 639 };
const LAYOUT_HEIGHT = 768;
const LOOK_CLASS = 'hnmo-s9';

/** Pictures which only make sense together: the parts from left to right and top to bottom, and the size of each part. */
const JOINED: Record<string, { parts: string[]; columns: number; widths: number[]; heights: number[] }> = {
  box: { parts: Array.from({ length: 9 }, (_, i) => `textbg0${i + 1}`), columns: 3, widths: [10, 10, 10], heights: [10, 10, 10] },
  field: { parts: ['textfield01', 'textfield02', 'textfield03'], columns: 3, widths: [8, 8, 8], heights: [24] },
};

const single = (names: string): string[] => names.split(' ');
/** Every picture the sheet below names. */
const PICTURES = [
  ...single('popup_01_1 popup_bg01 popup_bg03 btn_close01 btn_close02 btn_close03 btn_s01 btn_s02 btn_s03 btn_s04'),
  ...single('miniwindow_tap01 miniwindow_tap02 scroll_bg02 scroll01 scroll02 scroll_btn01 scroll_btn02 scroll_btn05 scroll_btn06'),
  ...single('Gremory_ItemBtn00 Gremory_ItemBtn01 event_cardslot item_select'),
  ...Array.from({ length: 9 }, (_, i) => `card0${i + 1}_1`),
];

/** The scale of these windows: as large as the season's own on this screen, but never too small to read. */
export function seasonNineScale(width = window.innerWidth, height = window.innerHeight): number {
  return Math.min(Math.max(height / LAYOUT_HEIGHT, 0.9) * getUiScalePercent() / 100, (width - 4) / SIZE.width);
}

async function pictureElement(name: string): Promise<HTMLImageElement> {
  const image = new Image();
  image.src = await seasonNinePicture(name);
  await image.decode();
  return image;
}

/** Joins the parts to one picture, so that a box or field can grow by its middle. */
async function joined(name: string): Promise<string> {
  const { parts, columns, widths, heights } = JOINED[name]!;
  const images = await Promise.all(parts.map(pictureElement));
  const canvas = document.createElement('canvas');
  canvas.width = widths.reduce((sum, value) => sum + value, 0);
  canvas.height = heights.reduce((sum, value) => sum + value, 0);
  const context = canvas.getContext('2d')!;
  images.forEach((image, i) => {
    const column = i % columns, row = Math.floor(i / columns);
    const before = (sizes: number[], count: number) => sizes.slice(0, count).reduce((sum, value) => sum + value, 0);
    context.drawImage(image, before(widths, column), before(heights, row), widths[column]!, heights[row]!);
  });
  return canvas.toDataURL();
}

/** The sheet. A length is a pixel of the season's own layout; the pictures' files are scaled to powers of two, so cuts are in percent. */
export function sheet(at: (name: string) => string): string {
  const W = `.${LOOK_CLASS}`, P = `${W} .hnmo-panel`;
  const button = (name: string) => `border-image: ${at(name)} 0 23% fill / 0 16px stretch;`;
  const tab = (name: string) => `border-image: ${at(name)} 0 11% fill / 0 12px stretch;`;
  return `
${W} { --hnmo-window-scale: var(--hnmo-s9-scale); }
${P} {
  width: ${SIZE.width}px; min-width: 0; height: min(${SIZE.height}px, calc((100dvh - var(--hnmo-keyboard-inset, 0px)) / var(--hnmo-window-scale) - 4px));
  max-height: none; padding: 0; color: #d8d0c0; font-size: 12px; line-height: 15px; border: 0; border-image: none;
  background: ${at('popup_01_1')} center top / 327px 73px no-repeat,
    ${at('popup_bg01')} center 73px / 321px min(180px, calc(100% - 110px)) no-repeat,
    ${at('popup_bg03')} center bottom / 327px min(386px, calc(100% - 73px)) no-repeat;
}
${P}::before { display: none; }
${P}-head { height: 73px; min-height: 0; }
${P}-title {
  position: absolute; left: 58px; right: 58px; top: 45px; padding: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap;
  color: #ffe0a0; font-size: 12px; line-height: 17px; text-align: center;
}
/* A finger or a mouse gets more room than the small cross, while keeping the 19x19 picture at x=272, y=42. */
${P}-close { left: 263.5px; top: 33.5px; right: auto; width: 36px; height: 36px; zoom: 1; border: 0; border-image: none; background: ${at('btn_close01')} center / 19px 19px no-repeat; }
${P}-close:hover { background-image: ${at('btn_close02')}; }
${P}-close:active { background-image: ${at('btn_close03')}; }
${P}-body { margin: 10px 20px 22px 26px; padding: 0 4px 0 0; gap: 6px; border: 0; border-image: none; }
${P} .hnmo-tabs { flex-wrap: nowrap; gap: 0; border-bottom: 0; }
${P} .hnmo-tab { flex: 1 1 0; max-width: 130px; height: 31px; padding: 0; border: 0 solid transparent; border-width: 0 8px; background: none; color: #d8c8a0; line-height: 31px; ${tab('miniwindow_tap01')} }
${P} .hnmo-tab.active { color: #ffffff; ${tab('miniwindow_tap02')} }
${P} .hnmo-btn { min-width: 70px; height: 30px; border-width: 0 10px; background: none; color: #d8c8a0; font-weight: normal; line-height: 30px; ${button('btn_s01')} }
${P} .hnmo-btn:hover:not(:disabled) { color: #ffffff; ${button('btn_s02')} }
${P} .hnmo-btn:active:not(:disabled) { ${button('btn_s03')} }
${P} .hnmo-btn:disabled { color: #8f8a80; opacity: 1; ${button('btn_s04')} }
${P} :is(input:not([type="checkbox"], [type="radio"]), select) {
  height: 24px; padding: 0 2px; border: 0 solid transparent; border-width: 0 6px; background: none; color: #ffffff; font-size: 12px;
  border-image: ${at('field')} 0 8 fill / 0 8px stretch;
}
${P} .hnmo-card, ${P} .hnmo-box {
  padding: 2px 0; border: 5px solid transparent; background: none; border-image: ${at('box')} 10 fill / 10px stretch;
}
/* A name or title in one long word goes on in the next line. */
${P}-body { overflow-wrap: anywhere; }
${P} .hnmo-muted { color: #a89f8c; }
${P} .hnmo-gremory-row { min-height: 63px; box-sizing: border-box; padding: 3px 6px 3px 8px; border: 0; border-image: none; background: ${at('Gremory_ItemBtn00')} 0 0 / 100% 100% no-repeat; }
${P} .hnmo-gremory-row:hover { background-image: ${at('Gremory_ItemBtn01')}; }
${P} .hnmo-gremory-row strong { display: block; padding-left: 16px; line-height: 20px; }
/* The card game: five places with the game's cards; red, blue and yellow tint the card face itself, as on the desktop. */
${P} #rummy-slots { flex-wrap: nowrap; justify-content: center; gap: 6px; }
${P} .rummy-slot, ${P} .rummy-slot:is(:hover, :active, :disabled):is(:not(:disabled), :disabled) {
  position: relative; min-width: 0; max-width: none; width: 44px; height: 52px; zoom: 1; padding: 0; border: 0; border-image: none; font-size: 0; line-height: 0; color: transparent;
  background: ${at('event_cardslot')} 0 0 / 44px 52px no-repeat;
}
${P} .rummy-slot[data-card]::before {
  content: ""; position: absolute; left: 4px; top: 4px; width: 36px; height: 44px;
  background-color: var(--tint); background-image: var(--card); background-size: 100% 100%; background-repeat: no-repeat; background-blend-mode: multiply;
  -webkit-mask: var(--card) 0 0 / 100% 100% no-repeat; mask: var(--card) 0 0 / 100% 100% no-repeat;
}
${P} .rummy-slot[data-color="1"] { --tint: #ff8878; }
${P} .rummy-slot[data-color="2"] { --tint: #88b8ff; }
${P} .rummy-slot[data-color="3"] { --tint: #ffe070; }
${Array.from({ length: 9 }, (_, i) => `${P} .rummy-slot[data-card="${i + 1}"] { --card: ${at(`card0${i + 1}_1`)}; }`).join('\n')}
${P} .rummy-slot[aria-pressed="true"]::after { content: ""; position: absolute; left: 4px; top: 4px; width: 36px; height: 45px; background: ${at('item_select')} 0 0 / 100% 100% no-repeat; }
/* Muun: 20-slot bag grid (4 columns x 5 rows) matching PetInventoryFrame. */
${P} .muun-grid { display: grid; grid-template-columns: repeat(4, 54px); gap: 6px; justify-content: center; padding: 4px 0; }
${P} .muun-slot {
  position: relative; width: 54px; height: 54px; min-width: 0; padding: 3px; border: 5px solid transparent; background: none;
  border-image: ${at('box')} 10 fill / 10px stretch; display: flex; flex-direction: column; align-items: center; justify-content: center;
  color: #e8e0d0; font-size: 10px; line-height: 11px; text-align: center; cursor: pointer;
}
${P} .muun-slot[data-empty="true"] { opacity: 0.55; cursor: default; }
${P} .muun-slot[aria-selected="true"]::after { content: ""; position: absolute; inset: -3px; background: ${at('item_select')} 0 0 / 100% 100% no-repeat; pointer-events: none; }
${P} .muun-slot-name { max-width: 100%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-weight: bold; color: #ffe0a0; }
${P} .muun-slot-lv { font-size: 9px; color: #c8c0b0; }
${P}-body::-webkit-scrollbar { width: 22px; }
${P}-body::-webkit-scrollbar-track { border: 0; border-image: none; background: ${at('scroll_bg02')} center top / 15px 8px repeat-y; }
${P}-body::-webkit-scrollbar-thumb { min-height: 41px; border: 0; border-image: none; background: ${at('scroll01')} center / 16px 41px no-repeat; }
${P}-body::-webkit-scrollbar-thumb:hover { background-image: ${at('scroll02')}; }
${P}-body::-webkit-scrollbar-button:single-button { display: block; width: 22px; height: 14px; }
${P}-body::-webkit-scrollbar-button:single-button:vertical:decrement { background: ${at('scroll_btn01')} center / 22px 14px no-repeat; }
${P}-body::-webkit-scrollbar-button:single-button:vertical:increment { background: ${at('scroll_btn05')} center / 22px 14px no-repeat; }
@media (pointer: coarse) {
  /* A finger needs 44 pixels of the screen, also where the window is drawn smaller, while keeping the 19x19 picture centered at (281.5, 51.5). */
  ${P}-close { width: calc(44px / var(--hnmo-window-scale)); height: calc(44px / var(--hnmo-window-scale)); left: calc(281.5px - 22px / var(--hnmo-window-scale)); top: calc(51.5px - 22px / var(--hnmo-window-scale)); right: auto; }
  ${P} :is(.hnmo-btn:not(.rummy-slot):not(.muun-slot), .hnmo-tab, input:not([type="checkbox"], [type="radio"]), select) { zoom: 1; height: calc(44px / var(--hnmo-window-scale)); font-size: 13px; line-height: calc(44px / var(--hnmo-window-scale)); }
  ${P} :is(input:not([type="checkbox"], [type="radio"]), select) { font-size: 16px; }
}
.hnmo-vault-pages.hnmo-s9 { border: 6px solid transparent; padding: 4px; color: #d8d0c0; background: #14100c; border-image: ${at('box')} 10 fill / 10px stretch; }
.hnmo-vault-pages.hnmo-s9 .hnmo-vault-pages-label { color: #ffe0a0; }
.hnmo-vault-pages.hnmo-s9 .hnmo-vault-page { height: 28px; min-width: 28px; border: 0 solid transparent; border-width: 0 8px; background: none; color: #d8c8a0; line-height: 28px; ${tab('miniwindow_tap01')} }
.hnmo-vault-pages.hnmo-s9 .hnmo-vault-page[aria-pressed="true"] { color: #ffffff; font-weight: bold; ${tab('miniwindow_tap02')} }
.hnmo-vault-pages.hnmo-s9 :is(.hnmo-vault-page-buy, .hnmo-stacks-button) { min-width: 32px; height: 28px; border: 0 solid transparent; border-width: 0 10px; background: none; color: #d8c8a0; line-height: 28px; ${button('btn_s01')} }
.hnmo-vault-pages.hnmo-s9 :is(.hnmo-vault-page-buy, .hnmo-stacks-button):hover:not(:disabled) { color: #ffffff; ${button('btn_s02')} }
.hnmo-vault-pages.hnmo-s9 :is(.hnmo-vault-page-buy, .hnmo-stacks-button):active:not(:disabled) { ${button('btn_s03')} }
.hnmo-vault-pages.hnmo-s9 :is(.hnmo-vault-page-buy, .hnmo-stacks-button):disabled { color: #8f8a80; opacity: 1; ${button('btn_s04')} }
.hnmo-vault-pages.hnmo-s9 .hnmo-vault-page-buy { color: #ffe0a0; }
${W} .hnmo-stacks-on { color: #9be09e; }
@media (pointer: coarse) {
  .hnmo-vault-pages.hnmo-s9 :is(.hnmo-btn, .hnmo-tab) { zoom: 1; height: 34px; line-height: 34px; font-size: 12px; }
}
body.hnmo-modern-hud .hnmo-vault-pages.hnmo-s9 :is(.hnmo-btn, .hnmo-tab) { zoom: 1; height: 34px; line-height: 34px; font-size: 12px; }
`;
}

let preparing: Promise<void> | null = null;

/** Loads the pictures once; a failed try is made again at the next opening. */
function prepare(): Promise<void> {
  if (typeof document === 'undefined' || !document.head || typeof fetch !== 'function' || typeof Image !== 'function') return Promise.resolve();
  preparing ??= (async () => {
    const names = [...PICTURES, ...Object.keys(JOINED)];
    const urls = await Promise.all(names.map((name) => (JOINED[name] ? joined(name) : seasonNinePicture(name))));
    const known = new Map(names.map((name, i) => [name, `url("${urls[i]!}")`]));
    const style = document.createElement('style');
    style.id = 'hnmo-s9-look';
    style.textContent = sheet((name) => {
      const url = known.get(name);
      if (!url) throw new Error(`${name} is not in the list of pictures`);
      return url;
    });
    const scale = () => { document.documentElement.style.setProperty('--hnmo-s9-scale', seasonNineScale().toFixed(3)); };
    scale();
    window.addEventListener('resize', scale);
    document.head?.append(style);
  })();
  preparing.catch(() => { preparing = null; });
  return preparing;
}

/** Applies or clears the Season 9 frame/tab/button look on a standalone bar container. */
export function syncSeasonNineLook(element: HTMLElement): void {
  const wanted = currentSeason() === 's9';
  element.classList?.toggle?.(LOOK_CLASS, wanted);
  if (!wanted) return;
  void prepare().then(() => {
    element.classList?.toggle?.(LOOK_CLASS, currentSeason() === 's9');
  }).catch((error: unknown) => { console.warn('Season 9 interface', error); });
}

const S9_ART_BASE = '/data/Interface/RmlUi/themes/s9/art';

/** Shadow-root bronze/crimson Season 9 frame overrides for RML windows lacking a dedicated themes/s9/ file. */
export const S9_FALLBACK_WINDOW_CSS = `
#panel, .hnmo-s9-shadow-panel {
  background-color: #16100c !important;
  background-image: url("__S9_ART__/panel_scrim_s9.png") !important;
  background-size: 100% 100% !important;
  background-repeat: no-repeat !important;
  border: 1px solid #8a6d3b !important;
  box-shadow: inset 0 0 0 1px rgba(212, 175, 110, 0.35), inset 0 0 0 2px #5e4724, 0 4px 16px rgba(0, 0, 0, 0.65) !important;
  color: #e6dcc8 !important;
}
/* Hide old legacy/modern stone frames inside the single Season 9 bronze frame (keep #frame flow height). */
#panel > #back,
#panel > #frame > #box_top,
#panel > #frame > #box_bottom,
#panel > #frame > .box-strip,
#panel > .msg-frame,
#panel > .frame,
#panel > .bg,
#panel > #frame_up,
#panel > #frame_down,
#panel > .frame-middles,
#panel > .frame-middle {
  background: none !important;
  background-image: none !important;
  border: 0 !important;
  box-shadow: none !important;
}
#panel > #frame > #box_top,
#panel > #frame > #box_bottom,
#panel > #frame > .box-strip {
  visibility: hidden !important;
}
#panel > .hnmo-title-banner {
  top: 4px !important;
  left: 6px !important;
  right: 6px !important;
  height: 28px !important;
  background-color: transparent !important;
  background-image: url("__S9_ART__/header_plate_s9.png") !important;
  background-size: 100% 100% !important;
  background-repeat: no-repeat !important;
  border: 0 !important;
  box-shadow: none !important;
}
#panel > .lines > .line,
#panel > .s9-lines > .line,
#panel > .frame-middles {
  display: none !important;
}
#panel :is(.title, .panel-title, .dialog-title, #title, .hnmo-title) {
  color: #ffe0a0 !important;
}
#panel :is(.box-line, .hnmo-note, .hnmo-muted, .muted, .text-muted) {
  color: #c8c0b0 !important;
}
#panel :is(button, .btn, .dialog-btn, .box-btn, .entry-btn, .menu-btn, .hnmo-btn, .kanturu-btn, .temple-btn, .igs-btn):not(.close-btn):not(#btn_close):not(#btn_exit):not(.hnmo-close):not(#frame_corner_close):not(#igs_close):not(.tab-btn):not(.hnmo-tab):not(.page-btn):not(.igs-page-btn):not(.igs-storage-page-btn):not(.arrow-btn):not(.icon-btn):not(.igs-icon-btn):not(.modern-icon-btn-px):not(.nq-more-up):not(.nq-more-down) {
  color: #f0e2c0 !important;
  background-color: transparent !important;
  background-image: url("__S9_ART__/btn_plate_s9.png") !important;
  background-size: 100% 100% !important;
  background-repeat: no-repeat !important;
  border: 1px solid #9e7a43 !important;
  box-shadow: none !important;
}
#panel :is(button, .btn, .dialog-btn, .box-btn, .entry-btn, .menu-btn, .hnmo-btn, .kanturu-btn, .temple-btn, .igs-btn):not(.close-btn):not(#btn_close):not(#btn_exit):not(.hnmo-close):not(#frame_corner_close):not(#igs_close):not(.tab-btn):not(.hnmo-tab):not(.page-btn):not(.igs-page-btn):not(.igs-storage-page-btn):not(.arrow-btn):not(.icon-btn):not(.igs-icon-btn):not(.modern-icon-btn-px):not(.nq-more-up):not(.nq-more-down):hover:not(:disabled) {
  color: #ffffff !important;
  filter: brightness(1.16) !important;
}
#panel :is(button, .btn, .dialog-btn, .box-btn, .entry-btn, .menu-btn, .hnmo-btn, .kanturu-btn, .temple-btn, .igs-btn):not(.close-btn):not(#btn_close):not(#btn_exit):not(.hnmo-close):not(#frame_corner_close):not(#igs_close):not(.tab-btn):not(.hnmo-tab):not(.page-btn):not(.igs-page-btn):not(.igs-storage-page-btn):not(.arrow-btn):not(.icon-btn):not(.igs-icon-btn):not(.modern-icon-btn-px):not(.nq-more-up):not(.nq-more-down):active:not(:disabled) {
  filter: brightness(0.92) !important;
}
`;

/** Applies Season 9 bronze/crimson art overrides to an RML shadow root that lacks its own GFx frame. */
export function applySeasonNineArtStyle(root: ParentNode & { appendChild(node: Node): Node }, css: string): void {
  if (currentSeason() !== 's9') return;
  const existing = root.querySelector('style[data-s9-art]');
  if (existing) return;
  const style = document.createElement('style');
  style.setAttribute('data-s9-art', '');
  style.textContent = css.replace(/__S9_ART__/g, S9_ART_BASE);
  root.appendChild(style);
}

/** A window of Season 9: HNMO's shared frame, which gets the season's own pictures in a Season 9 realm. */
export function createSeasonNinePanel(id: string, title: string, onClose?: () => void): HnmoPanel {
  const shared = createHnmoPanel(id, title, onClose);
  let drawn = false;
  const draw = (wanted: boolean): void => {
    if (drawn === wanted) return;
    drawn = wanted;
    shared.backdrop.classList.toggle(LOOK_CLASS, wanted);
  };
  return {
    ...shared,
    open: () => {
      const seasonNine = currentSeason() === 's9';
      if (!seasonNine) draw(false);
      else {
        prepare().then(() => { draw(currentSeason() === 's9'); })
          .catch((error: unknown) => { console.warn('Season 9 interface', error); });
      }
      shared.open();
    },
  };
}
