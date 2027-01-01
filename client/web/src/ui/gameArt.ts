// The look of HNMO's own windows on the page: the pictures of the game which the desktop client's windows use.
// The pictures and where to cut them come from the desktop client's own sheet (hnmo_window.rcss), so both clients
// show the same frame, buttons, fields, lists and bars. A part grows by its plain middle only: no ornament is
// stretched. Until the pictures are there a window is plain, so it can always be used.

import { typographyScale } from './nativeText.js';
import { completeLater } from './pictureRetry.js';
import { compileArtSheet } from './rml.js';

/** Where a window's own sheet of the desktop client keeps the cuts of the pictures. */
const DESKTOP_SHEET = 'hnmo_window.rcss';

/** Pictures the desktop client's window sheet doesn't name: the scroll bar (its base.rcss) and the tab in three parts. */
const MORE_PICTURES = `
@spritesheet hnmo-web-scroll-track { src: "../../../newui_scrollbar_m.tga"; hnmo-scroll-track: 0px 0px 7px 15px; }
@spritesheet hnmo-web-scroll-thumb { src: "../../../newui_scroll_on.tga"; hnmo-scroll-thumb: 0px 0px 15px 30px; }
@spritesheet hnmo-web-resize { src: "../../../win_resize.tga"; hnmo-resize-grip: 0px 0px 9px 9px; }
/* Buttons and tabs are one picture with a plain middle: only that is drawn wider, so no seam shows between parts. */
@spritesheet hnmo-web-button
{
  src: "../../../newui_btn_empty_very_small.tga";
  hnmo-btn-idle: 0px 0px 54px 23px; hnmo-btn-idle-in: 14px 0px 26px 23px;
  hnmo-btn-hover: 0px 23px 54px 23px; hnmo-btn-hover-in: 14px 23px 26px 23px;
  hnmo-btn-pressed: 0px 46px 54px 23px; hnmo-btn-pressed-in: 14px 46px 26px 23px;
}
@spritesheet hnmo-web-tab
{
  src: "../../../newui_guild_tab04.tga";
  hnmo-tab-off: 0px 0px 56px 22px; hnmo-tab-off-in: 20px 0px 16px 22px;
  hnmo-tab-on: 0px 22px 56px 22px; hnmo-tab-on-in: 20px 22px 16px 22px;
}
`;

/** Sizes and places. A length is a pixel of the game's 640x480 screen, as in the desktop client's sheet. */
const LAYOUT = `
.hnmo-panel-backdrop {
  position: fixed; inset: 0; z-index: 65; display: flex; align-items: center; justify-content: center;
  background: rgba(0, 0, 0, 0.35); pointer-events: auto;
  /* The window stays above the phone's keyboard. */
  box-sizing: border-box; padding-bottom: calc(env(safe-area-inset-bottom, 0px) + var(--hnmo-keyboard-inset, 0px));
}
.hnmo-panel-backdrop[hidden], .hnmo-modal[hidden] { display: none !important; }
.hnmo-panel, .hnmo-modal {
  --root-scale: var(--hnmo-window-scale, 1);
  zoom: var(--hnmo-window-scale, 1);
  position: relative; box-sizing: border-box; display: flex; flex-direction: column;
  width: min(450px, calc(100vw / var(--hnmo-window-scale, 1) - 8px));
  min-width: 204px; min-height: 118px;
  max-height: calc((100vh - var(--hnmo-keyboard-inset, 0px)) / var(--hnmo-window-scale, 1) - 12px);
  max-height: calc((100dvh - var(--hnmo-keyboard-inset, 0px)) / var(--hnmo-window-scale, 1) - 12px);
  padding: 5px 4px; background: #17130e; line-height: 1.3; pointer-events: auto;
}
.hnmo-modal { position: fixed; left: 50%; top: calc(50% - var(--hnmo-keyboard-inset, 0px) / 2 / var(--hnmo-window-scale, 1)); transform: translate(-50%, -50%); z-index: 65; }
.hnmo-panel-head, .hnmo-modal-head { position: relative; z-index: 1; flex: 0 0 auto; min-height: 27px; }
.hnmo-panel-title, .hnmo-modal-title {
  margin: 0; padding: 5px 40px 0; font: inherit; font-weight: bold; text-align: center;
}
.hnmo-panel-close, .hnmo-modal-close {
  position: absolute; right: 4px; top: 1px; width: 36px; height: 29px; padding: 0; border: 0;
  background: none; font-size: 0; cursor: pointer;
}
.hnmo-panel-body, .hnmo-modal-body {
  position: relative; flex: 1 1 auto; min-height: 0; margin: 4px 8px 10px 14px; padding: 2px 6px 2px 0;
  overflow: hidden auto; overscroll-behavior: contain; overflow-wrap: anywhere; display: flex; flex-direction: column; gap: 6px;
}
.hnmo-panel-body > *, .hnmo-modal-body > * { flex-shrink: 0; }
.hnmo-column { display: flex; flex-direction: column; gap: 6px; }
/* A button is as wide as its words, also in a column. */
.hnmo-btn, .hnmo-tab { max-width: max-content; }
.hnmo-row { display: flex; gap: 4px 6px; align-items: center; flex-wrap: wrap; }
.hnmo-card { padding: 4px 0 7px; display: grid; gap: 4px; }
.hnmo-row .hnmo-card, .hnmo-panel .hnmo-card { display: flex; align-items: center; justify-content: space-between; gap: 8px; }
.hnmo-panel .hnmo-card { flex-wrap: wrap; }
.hnmo-card > :first-child:not(button) { flex: 1 1 130px; min-width: 0; }
/* A line of a list which is itself the button, such as a letter of the gift box. */
.hnmo-panel button.hnmo-card { width: 100%; border: 0; background: none; color: inherit; font: inherit; text-align: left; cursor: pointer; }
.hnmo-box { padding: 2px 0 7px; }
.hnmo-table { width: 100%; border-collapse: collapse; }
.hnmo-table :is(th, td) { padding: 3px 5px 3px 0; text-align: left; }
.hnmo-table td:last-child { white-space: nowrap; }
.hnmo-class-cell { min-width: 76px; }
.hnmo-strong { font-weight: bold; }
.hnmo-tabs { display: flex; flex-wrap: wrap; justify-content: center; gap: 2px; }
.hnmo-btn, .hnmo-tab {
  box-sizing: border-box; flex-shrink: 0; min-width: 32px; height: 23px; margin: 0; padding: 0; border: 0 solid transparent; border-width: 0 var(--hnmo-button-side, 10px);
  background: #3a2e1d; font: inherit; line-height: 23px; text-align: center; white-space: nowrap; cursor: pointer;
}
.hnmo-tab { height: 22px; line-height: 22px; }
.hnmo-btn:disabled, .hnmo-tab:disabled { opacity: 0.5; cursor: default; }
.hnmo-tab.active:disabled, .hnmo-vault-pages .hnmo-vault-page[aria-pressed="true"]:disabled { opacity: 1; cursor: default; }
.hnmo-vault-pages {
  position: fixed; z-index: 30; display: flex; flex-direction: column; align-items: stretch; gap: 4px;
  padding: 8px; box-sizing: border-box; pointer-events: auto; font-size: 12px;
}
.hnmo-vault-pages[hidden] { display: none; }
.hnmo-vault-pages.hnmo-vault-pages--above {
  flex-direction: row; flex-wrap: wrap; align-items: center; max-width: calc(100vw - 12px); padding: 6px 8px;
}
.hnmo-vault-pages-label { text-align: center; font-size: 11px; font-weight: bold; white-space: nowrap; }
.hnmo-vault-pages :is(.hnmo-vault-page, .hnmo-vault-page-buy, .hnmo-stacks-button) { min-width: 28px; padding: 0 8px; }
.hnmo-vault-pages .hnmo-vault-page[aria-pressed="true"] { cursor: default; }
.hnmo-vault-pages .hnmo-stacks-button { font-size: 11px; }
.hnmo-vault-pages .hnmo-stacks-button[hidden] { display: none; }
.hnmo-stacks-on { font-weight: bold; }
.hnmo-input, .hnmo-select, .hnmo-panel select, .hnmo-modal select, .hnmo-area,
:is(.hnmo-panel, .hnmo-modal) input:not([type="checkbox"], [type="radio"]) {
  box-sizing: border-box; min-width: 0; height: 23px; padding: 0 8px; border: 0; border-radius: 0;
  background: #14110c; font: inherit; appearance: none;
}
.hnmo-panel input[type="file"] { height: auto; padding: 0; background: none; }
.hnmo-area { width: 100%; height: 90px; padding: 6px; resize: none; }
:is(.hnmo-panel, .hnmo-modal) input:is([type="checkbox"], [type="radio"]) {
  flex: 0 0 auto; width: 16px; height: 16px; margin: 0 5px 0 0; appearance: none; background: #14110c; cursor: pointer; vertical-align: middle;
}
.hnmo-bar { box-sizing: border-box; height: 12px; padding: 2px 3px; }
.hnmo-bar > div { height: 8px; }
.hnmo-badge { white-space: nowrap; }
.hnmo-panel .hnmo-arena-shop { margin: 4px 0 8px; padding-left: 14px; }
.hnmo-panel .hnmo-arena-shop li { margin: 2px 0; }
.hnmo-panel .hnmo-arena-head { margin: 8px 0 2px; font-size: inherit; }
:is(.hnmo-panel, .hnmo-modal) :is(button, input, select, textarea, a, [tabindex]):focus-visible { outline: 1px solid #ffd23c; outline-offset: 0; }
@media (pointer: coarse) {
  /* A finger needs 36 pixels: the whole button grows, its picture keeps its shape. */
  .hnmo-btn, .hnmo-tab { --hnmo-button-side: 7px; }
  .hnmo-btn, .hnmo-tab { zoom: 1.6; font-size: 0.68em; max-width: 100%; width: fit-content; white-space: normal; height: auto; min-height: 23px; line-height: 1.3; padding-top: 3px; padding-bottom: 3px; overflow-wrap: anywhere; }
  :is(.hnmo-panel, .hnmo-modal) :is(input:not([type="checkbox"], [type="radio"]), select) { zoom: 1; font-size: 16px; }
  :is(.hnmo-panel, .hnmo-modal) :is(input:not([type="checkbox"], [type="radio"]), select) { max-width: 100%; }
  :is(.hnmo-panel, .hnmo-modal) input[type="number"] { max-width: 77px; }
  :is(.hnmo-panel, .hnmo-modal) input:is([type="checkbox"], [type="radio"]) { zoom: 1.6; }
  .hnmo-panel-close, .hnmo-modal-close { zoom: 1.25; top: 0; }
  .hnmo-panel-title, .hnmo-modal-title { padding-right: 52px; padding-left: 52px; }
  .hnmo-vault-pages :is(.hnmo-btn, .hnmo-tab) {
    zoom: 1; height: 34px; line-height: 34px; min-width: 34px; padding: 0 10px; font-size: 12px; white-space: nowrap;
  }
  .hnmo-dock { zoom: 1; min-height: 32px; padding: 4px 10px; white-space: nowrap; }
}
body.hnmo-modern-hud :is(.hnmo-btn, .hnmo-tab) { --hnmo-button-side: 7px; zoom: 1.6; font-size: 0.68em; max-width: 100%; width: fit-content; white-space: normal; height: auto; min-height: 23px; line-height: 1.3; padding-top: 3px; padding-bottom: 3px; overflow-wrap: anywhere; }
body.hnmo-modern-hud :is(.hnmo-panel, .hnmo-modal) select { max-width: 100%; }
body.hnmo-modern-hud .hnmo-vault-pages :is(.hnmo-btn, .hnmo-tab) {
  zoom: 1; height: 34px; line-height: 34px; min-width: 34px; padding: 0 10px; font-size: 12px; white-space: nowrap;
}
body.hnmo-modern-hud .hnmo-dock { zoom: 1; min-height: 32px; padding: 4px 10px; white-space: nowrap; }
body.hnmo-modern-hud .hnmo-modal { bottom: auto; }
@media (max-width: 820px), (max-height: 520px) {
  :where(:is(.hnmo-panel, .hnmo-modal) :is(button, [role="button"])) { position: relative; }
  :is(.hnmo-panel, .hnmo-modal) :is(button, [role="button"]):not(.no-touch-expand)::after {
    content: "";
    position: absolute;
    left: 50%;
    top: 50%;
    transform: translate(-50%, -50%);
    min-width: 56px;
    min-height: 56px;
    width: 100%;
    height: 100%;
    pointer-events: auto;
  }
}
:where(body.hnmo-modern-hud :is(.hnmo-panel, .hnmo-modal) :is(button, [role="button"])) { position: relative; }
body.hnmo-modern-hud :is(.hnmo-panel, .hnmo-modal) :is(button, [role="button"]):not(.no-touch-expand)::after {
  content: "";
  position: absolute;
  left: 50%;
  top: 50%;
  transform: translate(-50%, -50%);
  min-width: 44px;
  min-height: 44px;
  width: 100%;
  height: 100%;
  pointer-events: auto;
}
@media (max-width: 480px) {
  .hnmo-panel-title, .hnmo-modal-title { white-space: normal; }
  :is(.hnmo-panel, .hnmo-modal) :is(.hnmo-btn, .hnmo-tab) { max-width: 100%; width: fit-content; white-space: normal; height: auto; min-height: 23px; line-height: 1.3; padding-top: 3px; padding-bottom: 3px; overflow-wrap: anywhere; }
  :is(.hnmo-panel, .hnmo-modal) select { max-width: 100%; }
  /* A table row in two or more lines: place and name, then each value with its heading. */
  .hnmo-table, .hnmo-table tbody { display: block; }
  .hnmo-table thead { display: none; }
  .hnmo-table tr { display: flex; flex-wrap: wrap; gap: 1px 10px; padding: 4px 0; }
  .hnmo-table td, .hnmo-table td:last-child { min-width: 0; padding: 0; white-space: normal; overflow-wrap: anywhere; }
  .hnmo-table td:first-child { flex: 0 0 24px; }
  .hnmo-table td:nth-child(2) { flex: 1 1 calc(100% - 40px); }
  .hnmo-table td[data-label]::before { content: attr(data-label) ': '; opacity: 0.7; }
}
/* The page colours every scrollbar, and a browser which knows those colours leaves the pictures out: take them back here. */
@supports selector(::-webkit-scrollbar) { .hnmo-panel-body, .hnmo-modal-body { scrollbar-width: auto; scrollbar-color: auto; } }
:is(.hnmo-panel-body, .hnmo-modal-body)::-webkit-scrollbar-track, :is(.hnmo-panel-body, .hnmo-modal-body)::-webkit-scrollbar-thumb { border: 0; border-radius: 0; background: none; }
@supports not selector(::-webkit-scrollbar) { .hnmo-panel-body, .hnmo-modal-body { scrollbar-color: #9b7a3c transparent; } }
`;

/** The game's colours and pictures (RCSS, turned into CSS by rml.ts). */
const LOOK = `
.hnmo-panel, .hnmo-modal {
  font-family: "token(font-body)", "DejaVu Sans", sans-serif; font-size: 12px; color: token(text-primary); background: transparent;
  decorator: tiled-box(hnmo-frame-tl, hnmo-frame-t, hnmo-frame-tr, hnmo-frame-l, hnmo-frame-c, hnmo-frame-r,
    hnmo-frame-bl, hnmo-frame-b, hnmo-frame-br) padding-box, image(hnmo-back cover left top) content-box;
}
.hnmo-panel::before, .hnmo-modal::before {
  content: ""; position: absolute; left: 0; right: 0; top: 0; height: 67px; pointer-events: none;
  decorator: tiled-horizontal(hnmo-title-l, hnmo-title-m, hnmo-title-r);
}
.hnmo-panel-title, .hnmo-modal-title { color: token(text-title); }
.hnmo-panel-close, .hnmo-modal-close { decorator: image(hnmo-close-idle no-repeat center center); }
.hnmo-panel-close:active, .hnmo-modal-close:active { decorator: image(hnmo-close-pressed no-repeat center center); }
.hnmo-card, .hnmo-box { decorator: image(hnmo-line repeat-x left bottom); }
.hnmo-card:last-child { decorator: none; }
.hnmo-panel button.hnmo-card.active > strong { color: token(accent-gold); }
.hnmo-btn { color: token(text-primary); background: transparent; decorator: ninepatch(hnmo-btn-idle, hnmo-btn-idle-in); border-image-width: 0 14px; border-width: 0 var(--hnmo-button-side, 10px); }
.hnmo-btn:hover:not(:disabled) { decorator: ninepatch(hnmo-btn-hover, hnmo-btn-hover-in); border-image-width: 0 14px; border-width: 0 var(--hnmo-button-side, 10px); }
.hnmo-btn:active:not(:disabled) { decorator: ninepatch(hnmo-btn-pressed, hnmo-btn-pressed-in); border-image-width: 0 14px; border-width: 0 var(--hnmo-button-side, 10px); }
.hnmo-btn-primary { font-weight: bold; color: token(accent-gold); }
.hnmo-btn.danger { color: token(text-error); }
.hnmo-tab { color: token(text-muted); background: transparent; decorator: ninepatch(hnmo-tab-off, hnmo-tab-off-in); border-image-width: 0 20px; border-width: 0 var(--hnmo-button-side, 10px); }
.hnmo-tab:hover { color: token(text-primary); }
.hnmo-table th { color: token(accent-gold); }
.hnmo-table thead { decorator: image(hnmo-line repeat-x left bottom); }
.hnmo-btn[aria-pressed="true"] { font-weight: bold; background: transparent; decorator: ninepatch(hnmo-btn-pressed, hnmo-btn-pressed-in); border-image-width: 0 14px; border-width: 0 var(--hnmo-button-side, 10px); }
.hnmo-dock, .hnmo-scoreboard { font-family: "token(font-body)", "DejaVu Sans", sans-serif; font-size: 12px; font-weight: bold; color: token(accent-gold); }
.hnmo-vault-pages {
  font-family: "token(font-body)", "DejaVu Sans", sans-serif; color: token(text-primary);
  decorator: tiled-box(hnmo-area-tl, hnmo-area-t, hnmo-area-tr, hnmo-area-l, hnmo-back, hnmo-area-r, hnmo-area-bl, hnmo-area-b, hnmo-area-br);
}
.hnmo-vault-pages-label { color: token(accent-gold); }
.hnmo-vault-pages .hnmo-vault-page-buy { color: token(accent-gold); }
.hnmo-stacks-on { color: token(text-success); }
.hnmo-tab.active { color: token(accent-gold); background: transparent; decorator: ninepatch(hnmo-tab-on, hnmo-tab-on-in); border-image-width: 0 20px; border-width: 0 var(--hnmo-button-side, 10px); }
.hnmo-input, .hnmo-select, .hnmo-panel select, .hnmo-modal select,
:is(.hnmo-panel, .hnmo-modal) input:not([type="checkbox"], [type="radio"]) {
  color: token(text-input); background: transparent; decorator: tiled-horizontal(hnmo-field-l, hnmo-field-m, hnmo-field-r);
}
.hnmo-area {
  color: token(text-input); background: transparent;
  decorator: tiled-box(hnmo-area-tl, hnmo-area-t, hnmo-area-tr, hnmo-area-l, hnmo-back, hnmo-area-r, hnmo-area-bl, hnmo-area-b, hnmo-area-br);
}
:is(.hnmo-panel, .hnmo-modal) option { color: #000000; }
:is(.hnmo-panel, .hnmo-modal) input:is([type="checkbox"], [type="radio"]) { background: transparent; decorator: image(hnmo-check-off no-repeat center center); }
:is(.hnmo-panel, .hnmo-modal) input:is([type="checkbox"], [type="radio"]):checked { background: transparent; decorator: image(hnmo-check-on no-repeat center center); }
.hnmo-shell-resize { background: transparent; decorator: image(hnmo-resize-grip no-repeat center center); }
.hnmo-bar { decorator: tiled-horizontal(hnmo-bar-l, hnmo-bar-m, hnmo-bar-r); }
.hnmo-bar > div { decorator: image(hnmo-bar-fill); }
.hnmo-muted, .hnmo-panel .hnmo-muted { color: token(text-muted); }
.hnmo-ok { color: token(text-success); }
.hnmo-warn, .hnmo-badge { color: token(accent-gold); }
.hnmo-err { color: token(text-error); }
:is(.hnmo-panel-body, .hnmo-modal-body)::-webkit-scrollbar { width: 15px; }
:is(.hnmo-panel-body, .hnmo-modal-body)::-webkit-scrollbar-track { decorator: image(hnmo-scroll-track repeat-y center top); }
:is(.hnmo-panel-body, .hnmo-modal-body)::-webkit-scrollbar-thumb { min-height: 30px; decorator: image(hnmo-scroll-thumb no-repeat center center); }
`;

let started = false;

/** Gives HNMO's windows their look: at once their sizes, and the game's pictures as soon as they are loaded. */
export function ensureGameArt(): void {
  if (started || typeof document === 'undefined' || !document.head || typeof document.head.append !== 'function') return;
  started = true;
  const scale = document.createElement('style');
  const setWindowScale = () => { scale.textContent = `:root { --hnmo-window-scale: ${typographyScale().toFixed(3)}; }`; };
  setWindowScale();
  window.addEventListener('resize', setWindowScale);

  const layout = document.createElement('style');
  layout.textContent = LAYOUT;
  document.head.append(scale, layout, gameArtStyle(LOOK));
}

/** The look of a button of the game inside a window with a style of its own. */
export function gameButtonLook(selector: string): string {
  const picture = (state: string) => `decorator: ninepatch(hnmo-btn-${state}, hnmo-btn-${state}-in); border-image-width: 0 14px; border-width: 0 7px;`;
  return `
${selector} {
  box-sizing: border-box; height: 23px; padding: 0; border: 0 solid transparent; background: none; color: token(text-primary);
  font-size: 11px; line-height: 23px; text-align: center; white-space: nowrap; cursor: pointer; pointer-events: auto; ${picture('idle')}
}
${selector}:hover { ${picture('hover')} }
${selector}:active { ${picture('pressed')} }
`;
}

/** A style element which gets the game's pictures as soon as they are loaded; for a window with a style of its own. */
export function gameArtStyle(rcss: string): HTMLStyleElement {
  const look = document.createElement('style');
  const prepare = () => compileArtSheet(DESKTOP_SHEET, MORE_PICTURES, rcss);
  const apply = ({ css }: { css: string }) => { look.textContent = css; };
  void prepare().catch(() => ({ css: '', complete: false })).then((result) => {
    apply(result);
    if (!result.complete) void completeLater(prepare, () => look.isConnected, apply);
  });
  return look;
}
