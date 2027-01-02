// Approved Bag and Character window look (ui-110-windows-approved / windows.html).
// Uses the shared 2x/4x PNG theme art packs (themes/{legacy,classic,s9}/art/*.png) with exact per-season palettes:
// - s6 (Season 6.3): steel & blue
// - classic (Classic 0.97d): brass & dark red
// - s9 (Season 9): bronze & red
// - arena: follows the active client season

import { addWebStyle, type RmlDocument } from './rml.js';

export type WindowLookSeason = 's6' | 'classic' | 's9';
export type WindowLookKind =
  | 'inventory'
  | 'character'
  | 'docked-item'
  | 'party'
  | 'guild'
  | 'quest'
  | 'friends'
  | 'menu';

/** The owner-approved dark ground inside a window's frame, for a window which draws its own layout. */
export const APPROVED_PANEL_GROUND = 'background: radial-gradient(120% 70% at 50% 42%, rgba(0,0,0,0), rgba(0,0,0,.62)), linear-gradient(180deg, #1b2024 0%, #101417 100%); border-radius: 3px;';

export interface SharedWindowArt {
  frame: string;
  header: string;
  divider: string;
  slotRim: string;
  invCell: string;
  statPlate: string;
  pointsPlate: string;
}

export const SHARED_WINDOW_ART: Record<WindowLookSeason, SharedWindowArt> = {
  s6: {
    frame: '/data/Interface/RmlUi/themes/legacy/art/frame_steel_s6.png',
    header: '/data/Interface/RmlUi/themes/legacy/art/header_plate_s6.png',
    divider: '/data/Interface/RmlUi/themes/legacy/art/divider_s6.png',
    slotRim: '/data/Interface/RmlUi/themes/legacy/art/slot_rim_s6.png',
    invCell: '/data/Interface/RmlUi/themes/legacy/art/inv_cell_s6.png',
    statPlate: '/data/Interface/RmlUi/themes/legacy/art/stat_plate_s6.png',
    pointsPlate: '/data/Interface/RmlUi/themes/legacy/art/points_plate_s6.png',
  },
  classic: {
    frame: '/data/Interface/RmlUi/themes/classic/art/frame_brass_classic.png',
    header: '/data/Interface/RmlUi/themes/classic/art/header_plate_classic.png',
    divider: '/data/Interface/RmlUi/themes/classic/art/divider_classic.png',
    slotRim: '/data/Interface/RmlUi/themes/classic/art/slot_rim_classic.png',
    invCell: '/data/Interface/RmlUi/themes/classic/art/inv_cell_classic.png',
    statPlate: '/data/Interface/RmlUi/themes/classic/art/stat_plate_classic.png',
    pointsPlate: '/data/Interface/RmlUi/themes/classic/art/points_plate_classic.png',
  },
  s9: {
    frame: '/data/Interface/RmlUi/themes/s9/art/frame_bronze_s9.png',
    header: '/data/Interface/RmlUi/themes/s9/art/header_plate_s9.png',
    divider: '/data/Interface/RmlUi/themes/s9/art/divider_s9.png',
    slotRim: '/data/Interface/RmlUi/themes/s9/art/slot_rim_s9.png',
    invCell: '/data/Interface/RmlUi/themes/s9/art/inv_cell_s9.png',
    statPlate: '/data/Interface/RmlUi/themes/s9/art/stat_plate_s9.png',
    pointsPlate: '/data/Interface/RmlUi/themes/s9/art/points_plate_s9.png',
  },
};

export interface WindowLookPalette {
  title: string;
  lab: string;
  cls: string;
  m1: string;
  m2: string;
  m3: string;
  m4: string;
  m5: string;
  a1: string;
  a2: string;
  a3: string;
  p1: string;
  p2: string;
  p3: string;
  bar: string;
}

export const WINDOW_LOOK_PALETTES: Record<WindowLookSeason, WindowLookPalette> = {
  classic: {
    title: '#fbf8f1',
    lab: '#ffffff',
    cls: '#a9dcff',
    m1: '#2c2416',
    m2: '#6d5a38',
    m3: '#a48b5c',
    m4: '#d8c59a',
    m5: '#fff6dc',
    a1: '#5b2320',
    a2: '#35110f',
    a3: '#1d0807',
    p1: '#8c241c',
    p2: '#4a0f0b',
    p3: '#d8c59a',
    bar: 'linear-gradient(#e8604c,#8a1c12)',
  },
  s6: {
    title: '#ffffff',
    lab: '#ffffff',
    cls: '#a9dcff',
    m1: '#1d2226',
    m2: '#566069',
    m3: '#8f9ba4',
    m4: '#ccd6dc',
    m5: '#ffffff',
    a1: '#33475a',
    a2: '#1b2835',
    a3: '#0d141b',
    p1: '#2f6390',
    p2: '#142c44',
    p3: '#ccd6dc',
    bar: 'linear-gradient(#6db7ee,#1f5a8c)',
  },
  s9: {
    title: '#fffaf2',
    lab: '#ffffff',
    cls: '#ffc9a6',
    m1: '#23160d',
    m2: '#6b482a',
    m3: '#a47747',
    m4: '#dcb384',
    m5: '#fff0d8',
    a1: '#7a2013',
    a2: '#430f08',
    a3: '#220604',
    p1: '#a52a15',
    p2: '#4c0f07',
    p3: '#dcb384',
    bar: 'linear-gradient(#ff7a4a,#96240c)',
  },
};

/** The owner-approved button of a season's windows, for a button which is added to a window in code. */
export function approvedButtonLook(season: string): Partial<CSSStyleDeclaration> {
  const p = WINDOW_LOOK_PALETTES[resolveWindowLookSeason(season)];
  return {
    border: `1px solid ${p.m3}`,
    background: `linear-gradient(180deg, ${p.a1}, ${p.a2} 48%, ${p.a3} 52%, ${p.a2})`,
    boxShadow: '0 0 0 1px #000, inset 0 1px 0 rgba(255,255,255,0.22)',
  };
}

export function resolveWindowLookSeason(season: string): WindowLookSeason {
  const s = season.trim().toLowerCase();
  if (s === 'classic') return 'classic';
  if (s === 's9') return 's9';
  return 's6';
}

export function buildApprovedFrameSvg(p: WindowLookPalette, w = 418, h = 952, top = 0): string {
  const grad = (id: string, attrs: string) =>
    `<linearGradient id="${id}" ${attrs}><stop offset="0" stop-color="${p.m5}"/><stop offset=".12" stop-color="${p.m3}"/><stop offset=".3" stop-color="${p.m2}"/><stop offset=".46" stop-color="${p.m4}"/><stop offset=".55" stop-color="${p.m2}"/><stop offset=".8" stop-color="${p.m1}"/><stop offset="1" stop-color="${p.m3}"/></linearGradient>`;
  const curl =
    'M4 74 C4 30 30 4 74 4 M10 70 C12 46 26 40 34 48 C41 56 32 66 25 61 M70 10 C46 12 40 26 48 34 C56 41 66 32 61 25 M34 34 C46 46 58 52 78 50 C68 60 56 62 48 58 C54 70 52 78 46 88 C42 74 40 58 34 34';
  const corner = (t: string) =>
    `<g transform="${t}"><path d="M0 0H54L44 10H10V44L0 54Z" fill="url(#gv)" stroke="#000" stroke-width="2"/><path d="${curl}" transform="translate(6 6) scale(.65)" fill="none" stroke="#000" stroke-width="9" stroke-linecap="round" stroke-linejoin="round"/><path d="${curl}" transform="translate(6 6) scale(.65)" fill="none" stroke="url(#gc)" stroke-width="4.6" stroke-linecap="round" stroke-linejoin="round"/><circle cx="11" cy="11" r="7" fill="#000"/><circle cx="11" cy="11" r="5" fill="${p.p1}"/><circle cx="9.5" cy="9.5" r="2" fill="#fff" opacity=".85"/></g>`;
  const y = top;
  return `<svg class="hnmo-approved-svg hnmo-approved-frame" viewBox="0 0 ${w} ${h}" preserveAspectRatio="none" aria-hidden="true"><defs>${grad('gv', 'x1="0" y1="0" x2="1" y2="1"')}<linearGradient id="gc" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="${p.m5}"/><stop offset=".5" stop-color="${p.m4}"/><stop offset="1" stop-color="${p.m2}"/></linearGradient></defs><rect x="2" y="${y + 2}" width="${w - 4}" height="${h - y - 4}" fill="none" stroke="#000" stroke-width="4"/><rect x="5" y="${y + 5}" width="${w - 10}" height="${h - y - 10}" fill="none" stroke="url(#gv)" stroke-width="8"/><rect x="10.5" y="${y + 10.5}" width="${w - 21}" height="${h - y - 21}" fill="none" stroke="#000" stroke-width="3.5"/><rect x="13.5" y="${y + 13.5}" width="${w - 27}" height="${h - y - 27}" fill="none" stroke="${p.m3}" stroke-width="1.8"/><rect x="16.5" y="${y + 16.5}" width="${w - 33}" height="${h - y - 33}" fill="none" stroke="#000" stroke-width="2.5" opacity=".7"/>${corner(`translate(${w} ${h}) scale(-1 -1)`)}${corner(`translate(0 ${h}) scale(1 -1)`)}${corner(`translate(0 ${y})`)}${corner(`translate(${w} ${y}) scale(-1 1)`)}</svg>`;
}

export function buildApprovedHeadSvg(p: WindowLookPalette, w = 314, h = 50): string {
  return `<svg class="hnmo-approved-svg hnmo-approved-head" viewBox="0 0 ${w} ${h}" preserveAspectRatio="none" aria-hidden="true"><defs><linearGradient id="hd" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="${p.a1}"/><stop offset=".5" stop-color="${p.a2}"/><stop offset=".52" stop-color="${p.a3}"/><stop offset="1" stop-color="${p.a2}"/></linearGradient><linearGradient id="hv" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="${p.m5}"/><stop offset=".46" stop-color="${p.m4}"/><stop offset="1" stop-color="${p.m2}"/></linearGradient></defs><path d="M22 2H${w - 22}L${w - 2} ${h / 2}L${w - 22} ${h - 2}H22L2 ${h / 2}Z" fill="${p.a2}" stroke="#000" stroke-width="8"/><path d="M22 2H${w - 22}L${w - 2} ${h / 2}L${w - 22} ${h - 2}H22L2 ${h / 2}Z" fill="url(#hd)" stroke="url(#hv)" stroke-width="4"/><path d="M27 8H${w - 27}L${w - 12} ${h / 2}L${w - 27} ${h - 8}H27L12 ${h / 2}Z" fill="none" stroke="${p.m3}" stroke-width="1.2" opacity=".8"/></svg>`;
}

function buildSharedCss(p: WindowLookPalette): string {
  return `
#panel {
  --title: ${p.title}; --lab: ${p.lab}; --cls: ${p.cls};
  --m1: ${p.m1}; --m2: ${p.m2}; --m3: ${p.m3}; --m4: ${p.m4}; --m5: ${p.m5};
  --a1: ${p.a1}; --a2: ${p.a2}; --a3: ${p.a3};
  --p1: ${p.p1}; --p2: ${p.p2}; --p3: ${p.p3};
  background: radial-gradient(120% 70% at 50% 42%, rgba(0,0,0,0), rgba(0,0,0,.62)), linear-gradient(180deg, #1b2024 0%, #101417 100%) !important;
  filter: none !important; /* the old stone frame's tint (image-color on #panel) would darken the texts and items too */
  border: 0 !important;
  box-shadow: 0 6px 24px rgba(0,0,0,.78) !important;
  color: #ffffff;
  overflow: hidden;
}
#panel .modern-shell-edge, #panel .modern-groove, #panel .inv-shell-edge, #panel .inv-groove, #panel .rail-fill, #panel .rail-accent, #panel .docked-header-rail-fill, #panel .docked-rail-accent, #panel .modern-joint-px,
#panel .bg-fill, #panel .bg-top, #panel .bg-left, #panel .bg-right, #panel .bg-bottom, #panel .frame-piece, #panel .summary-corner, #panel .summary-edge {
  display: none !important;
}
.hnmo-approved-frame {
  position: absolute; left: 0; top: 0; width: 100%; height: 100%;
  object-fit: fill; pointer-events: none; z-index: 1;
}
.hnmo-approved-head {
  position: absolute; left: 24px; top: 7px; width: calc(100% - 48px); height: 22px;
  object-fit: fill; pointer-events: none; z-index: 2;
}
#panel .modern-icon-btn-px, #panel .inv-btn, #panel .info-btn {
  z-index: 5 !important;
}
#panel .modern-icon-btn-px {
  top: 394px !important;
  width: 31px !important;
  height: 23px !important;
  border: 1px solid var(--m3) !important;
  background: linear-gradient(180deg, var(--a1), var(--a2) 48%, var(--a3) 52%, var(--a2)) !important;
  box-shadow: 0 0 0 1px #000, inset 0 1px 0 rgba(255,255,255,.25) !important;
  color: #ffffff !important;
  font-weight: 800 !important;
  text-shadow: 0 1px 2px #000 !important;
}
#panel .inv-btn, #panel .info-btn {
  top: 392px !important;
}
#panel .inv-btn.hidden, #panel .info-btn.hidden { display: none !important; }
#panel .inv-btn-exit, #panel .chainfo-btn-exit, #panel .info-btn-exit, #panel .quest-btn-exit { left: 22px !important; }
#panel .inv-btn-repair, #panel .chainfo-btn-quest, #panel .info-btn-quest { left: 57px !important; }
#panel .inv-btn-myshop, #panel .chainfo-btn-pet, #panel .info-btn-pet { left: 92px !important; }
#panel .inv-btn-expand, #panel .chainfo-btn-masterlevel, #panel .info-btn-masterlevel { left: 127px !important; }
#panel .modern-icon-btn-glyph-px, #panel .btn-exit-label {
  color: #ffffff !important;
  text-shadow: 0 1px 2px #000 !important;
}
`;
}

const INVENTORY_CSS = `
#panel .inv-header-rail {
  position: absolute !important; left: 24px !important; right: 24px !important; top: 7px !important; width: 142px !important; height: 22px !important;
  background: none !important; border: 0 !important; box-shadow: none !important; z-index: 4 !important;
  display: flex !important; align-items: center !important; justify-content: center !important;
  margin: 0 !important; padding: 0 !important;
}
#panel .modern-header-text-px {
  position: relative !important; inset: auto !important; top: 0 !important; left: 0 !important;
  width: 100% !important; height: 22px !important; margin: 0 !important; padding: 0 !important;
  display: flex !important; align-items: center !important; justify-content: center !important;
  overflow: visible !important;
}
#panel #title {
  position: absolute !important; left: 24px !important; right: auto !important; top: 7px !important;
  display: flex !important; align-items: center !important; justify-content: center !important;
  width: 142px !important; height: 22px !important; margin: 0 !important; padding: 0 !important;
  text-align: center !important;
  color: var(--title) !important; font-size: 15.5px !important; font-weight: 700 !important; line-height: 22px !important;
  -webkit-text-stroke: 2.2px #000; paint-order: stroke fill;
  text-shadow: 0 1px 2px #000, 0 2px 4px #000 !important;
  z-index: 5 !important;
}
#panel .inv-header-rail #title {
  position: relative !important; left: auto !important; top: auto !important; width: 100% !important;
}
#panel #title .title-text {
  position: static !important; width: auto !important; left: auto !important; top: auto !important;
  display: inline !important; margin: 0 !important; padding: 0 !important;
  font-size: inherit !important; line-height: inherit !important; color: inherit !important;
  text-align: center !important;
}
#panel {
  height: 429px !important;
}
#panel .equip-slot {
  box-sizing: border-box !important;
}
#panel .equip-slot:not(.no-art) {
  background-color: #0c0d0e !important;
  border: 1.5px solid var(--m3) !important;
  box-shadow: 0 0 0 1px #000, inset 0 0 0 1px #000, inset 0 3px 6px rgba(0,0,0,.78) !important;
  z-index: 0;
}
#panel #item_grid {
  box-shadow: 0 0 0 1px #000, 0 0 0 2px var(--m3), 0 0 0 3px #000 !important;
  background: #070707 !important;
  z-index: 0;
}
#panel #item_grid_counts {
  z-index: 4;
}
#panel .item-count-text {
  color: #ffffff !important; font-weight: 800 !important; font-size: 8.6px !important; line-height: 9.5px !important;
  -webkit-text-stroke: 1.8px #000; paint-order: stroke fill;
  text-shadow: none !important;
}
#panel #gold_bg {
  left: 15px !important; right: 15px !important; top: 358px !important; width: auto !important; height: 20px !important;
  background: linear-gradient(#0b0b0b, #1a1a1a) !important;
  background-image: linear-gradient(#0b0b0b, #1a1a1a) !important;
  border: 1.5px solid var(--m3) !important;
  box-shadow: 0 0 0 1px #000, inset 0 0 0 1px #000 !important;
  z-index: 2;
  display: flex !important; align-items: center !important;
}
#panel #gold_bg::before {
  content: "Zen";
  position: relative; left: 10px;
  padding-left: 17px;
  background: url("data:image/svg+xml;utf8,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 16 16'%3E%3Ccircle cx='8' cy='8' r='7' fill='%23f6c445' stroke='%234a2b00' stroke-width='1.2'/%3E%3Ccircle cx='8' cy='8' r='4.6' fill='%23ffd966' stroke='%23b57612' stroke-width='0.9'/%3E%3Ctext x='8' y='10.8' text-anchor='middle' font-family='sans-serif' font-size='7.5' font-weight='900' fill='%23784604'%3EZ%3C/text%3E%3C/svg%3E") left center / 13px 13px no-repeat;
  color: #ffffff; font-weight: 700; font-size: 10.9px; line-height: 16px;
  letter-spacing: 0.04em;
  -webkit-text-stroke: 1.6px #000; paint-order: stroke fill;
  z-index: 4;
}
#panel .modern-wallet-label-px {
  display: none !important;
}
#panel #gold_text {
  left: auto !important; right: 22px !important; top: 360px !important; line-height: 16px !important;
  color: #ffffff !important; font-weight: 800 !important; font-size: 12.3px !important; font-variant-numeric: tabular-nums;
  text-align: right;
  -webkit-text-stroke: 1.8px #050505; paint-order: stroke fill;
  z-index: 4 !important;
}
#panel .option-label {
  top: 32px !important; height: 12px !important; line-height: 12px !important;
  color: #ffffff !important; font-weight: 700 !important; font-size: 8.8px !important;
  -webkit-text-stroke: 1.4px #000; paint-order: stroke fill;
  z-index: 4;
}
#panel .option-label-set { left: 18px !important; width: 75px !important; text-align: left !important; }
#panel .option-label-socket { left: 97px !important; width: 75px !important; text-align: right !important; }
#panel .option-label.active { color: #ffffff !important; text-shadow: 0 0 6px var(--cls) !important; }
@media (pointer: coarse) and (max-height: 520px) {
  #panel #title { top: 5px !important; height: 20px !important; font-size: 14px !important; line-height: 20px !important; }
  #panel .option-label { top: 34px !important; }
}
`;

/** Only this window is laid out without its texts' counter-scale; the other windows' lists and lines are measured with it. */
const CHARACTER_CSS = `
#panel .counter-scaled {
  transform: none !important;
}
#panel #name {
  top: 7px !important; left: 24px !important; width: 142px !important; height: 22px !important; line-height: 22px !important;
  padding: 0 4px !important; margin: 0 !important; text-align: center !important;
  overflow: visible !important; text-overflow: clip !important; text-indent: 0 !important;
  color: var(--title) !important; font-size: 14.5px !important; font-weight: 700 !important;
  -webkit-text-stroke: 2px #000; paint-order: stroke fill;
  text-shadow: 0 1px 2px #000, 0 2px 4px #000 !important;
  z-index: 4 !important;
}
#panel #classname, #panel #servername {
  top: 30px !important; left: 14px !important; right: auto !important; width: 162px !important; height: 13px !important; line-height: 13px !important;
  display: block !important; text-align: center !important; padding: 0 !important; margin: 0 !important;
  overflow: visible !important; text-overflow: clip !important; text-indent: 0 !important;
  color: var(--cls) !important; font-weight: 700 !important; font-size: 10.2px !important;
  -webkit-text-stroke: 0.7px #000; paint-order: stroke fill;
  text-shadow: 0 1px 2px #000, 0 0 3px #000 !important;
  z-index: 4 !important;
}
#panel .summary-fill {
  left: 13px !important; right: 13px !important; top: 45px !important; width: auto !important; height: 34px !important;
  background: rgba(8, 12, 16, 0.72) !important;
  background-image: none !important;
  border: 1px solid var(--m3) !important;
  box-shadow: 0 0 0 1px #000, inset 0 2px 6px rgba(0,0,0,.7) !important;
  z-index: 2;
}
#panel.has-levelup-points .summary-fill { height: 50px !important; }
#panel.has-fruit-points .summary-fill { height: 73px !important; }
#panel .level-text, #panel .exp-text, #panel .point-probability-text, #panel .point-text {
  left: 17px !important; right: 17px !important; width: 156px !important; max-width: 156px !important;
  height: 12px !important; line-height: 12px !important; margin: 0 !important; padding: 0 !important;
  overflow: hidden !important; text-overflow: ellipsis !important; white-space: nowrap !important;
  color: #ffffff !important; font-weight: 700 !important; font-size: 9.1px !important;
  font-variant-numeric: tabular-nums;
  -webkit-text-stroke: 1.4px #070707; paint-order: stroke fill;
  z-index: 3 !important;
}
#panel .level-text {
  top: 48px !important;
  display: flex !important; justify-content: space-between !important; align-items: center !important;
  color: #ffd966 !important; font-weight: 800 !important;
}
#panel .level-text .level-k, #panel .level-text .level-v {
  position: static !important; display: inline !important; white-space: nowrap !important;
}
#panel .exp-text { top: 61px !important; }
#panel .levelup-point-text {
  left: 17px !important; right: 17px !important; width: 156px !important; max-width: 156px !important;
  top: 75px !important; height: 16px !important; line-height: 14px !important; box-sizing: border-box !important;
  text-align: right !important; cursor: pointer !important; pointer-events: auto !important;
  color: #ffffff !important; font-weight: 800 !important; font-size: 9.6px !important;
  font-variant-numeric: tabular-nums;
  -webkit-text-stroke: 1.5px #000; paint-order: stroke fill;
  background: linear-gradient(90deg, var(--p1), var(--p2)) !important;
  border: 1px solid var(--p3) !important;
  padding: 0 5px !important;
  box-shadow: 0 0 0 1px #000 !important;
  z-index: 4 !important;
}
#panel .point-probability-text { top: 93px !important; }
#panel .point-text { top: 105px !important; }

#panel .attr-textbox {
  left: 13px !important; right: 33px !important; width: auto !important; height: 20px !important;
  border: 1px solid var(--m3) !important;
  background: linear-gradient(180deg, var(--a1), var(--a2) 48%, var(--a3) 52%, var(--a2)) !important;
  box-shadow: 0 0 0 1px #000, inset 0 1px 0 rgba(255,255,255,.2) !important;
  z-index: 2;
}
#panel .attr-textbox::after {
  content: ""; position: absolute; right: 0; top: 0; bottom: 0; width: 48px;
  background: linear-gradient(90deg, rgba(0,0,0,0), rgba(0,0,0,.72) 25%, rgba(0,0,0,.82));
}
#panel .attr-label {
  left: 16px !important; width: 78px !important; margin-left: 0 !important; height: 18px !important; line-height: 18px !important;
  color: #ffffff !important; font-weight: 700 !important; font-size: 10.9px !important;
  text-align: left !important; padding-left: 3px;
  -webkit-text-stroke: 1.8px #08090a; paint-order: stroke fill;
  z-index: 3 !important;
}
#panel .attr-value {
  left: 92px !important; right: 37px !important; width: auto !important; height: 18px !important; line-height: 18px !important;
  color: #ffffff !important; font-weight: 800 !important; font-size: 12.3px !important;
  text-align: right !important; font-variant-numeric: tabular-nums;
  -webkit-text-stroke: 1.8px #050505; paint-order: stroke fill;
  z-index: 3 !important;
}
#panel .attr-textbox-str { top: 123px !important; }
#panel .attr-label-str, #panel .attr-value-str { top: 124px !important; }
#panel .stat-btn-str { top: 124px !important; }
#panel .attr-lines-str { top: 145px !important; }

#panel .attr-textbox-agi { top: 187px !important; }
#panel .attr-label-agi, #panel .attr-value-agi { top: 188px !important; }
#panel .stat-btn-agi { top: 188px !important; }
#panel .attr-lines-agi { top: 209px !important; }

#panel .attr-textbox-vit { top: 251px !important; }
#panel .attr-label-vit, #panel .attr-value-vit { top: 252px !important; }
#panel .stat-btn-vit { top: 252px !important; }
#panel .attr-lines-vit { top: 273px !important; }

#panel .attr-textbox-ene { top: 298px !important; }
#panel .attr-label-ene, #panel .attr-value-ene { top: 299px !important; }
#panel .stat-btn-ene { top: 299px !important; }
#panel .attr-lines-ene { top: 320px !important; }

#panel.vitality-two-lines .attr-textbox-ene { top: 310px !important; }
#panel.vitality-two-lines .attr-label-ene, #panel.vitality-two-lines .attr-value-ene { top: 311px !important; }
#panel.vitality-two-lines .stat-btn-ene { top: 311px !important; }
#panel.vitality-two-lines .attr-lines-ene { top: 332px !important; }

#panel .attr-textbox-cmd { top: 350px !important; }
#panel .attr-label-cmd, #panel .attr-value-cmd { top: 351px !important; }
#panel .stat-btn-cmd { top: 351px !important; }

/* When no fruit lines are shown, pull stat rows up right under the summary box so there is no empty dark gap below "+ Cộng điểm". */
#panel:not(.has-fruit-points) .attr-textbox-str { top: 99px !important; }
#panel:not(.has-fruit-points) .attr-label-str, #panel:not(.has-fruit-points) .attr-value-str, #panel:not(.has-fruit-points) .stat-btn-str { top: 100px !important; }
#panel:not(.has-fruit-points) .attr-lines-str { top: 121px !important; }

#panel:not(.has-fruit-points) .attr-textbox-agi { top: 163px !important; }
#panel:not(.has-fruit-points) .attr-label-agi, #panel:not(.has-fruit-points) .attr-value-agi, #panel:not(.has-fruit-points) .stat-btn-agi { top: 164px !important; }
#panel:not(.has-fruit-points) .attr-lines-agi { top: 185px !important; }

#panel:not(.has-fruit-points) .attr-textbox-vit { top: 227px !important; }
#panel:not(.has-fruit-points) .attr-label-vit, #panel:not(.has-fruit-points) .attr-value-vit, #panel:not(.has-fruit-points) .stat-btn-vit { top: 228px !important; }
#panel:not(.has-fruit-points) .attr-lines-vit { top: 249px !important; }

#panel:not(.has-fruit-points) .attr-textbox-ene { top: 274px !important; }
#panel:not(.has-fruit-points) .attr-label-ene, #panel:not(.has-fruit-points) .attr-value-ene, #panel:not(.has-fruit-points) .stat-btn-ene { top: 275px !important; }
#panel:not(.has-fruit-points) .attr-lines-ene { top: 296px !important; }

#panel.vitality-two-lines:not(.has-fruit-points) .attr-textbox-ene { top: 286px !important; }
#panel.vitality-two-lines:not(.has-fruit-points) .attr-label-ene, #panel.vitality-two-lines:not(.has-fruit-points) .attr-value-ene, #panel.vitality-two-lines:not(.has-fruit-points) .stat-btn-ene { top: 287px !important; }
#panel.vitality-two-lines:not(.has-fruit-points) .attr-lines-ene { top: 308px !important; }

#panel:not(.has-fruit-points) .attr-textbox-cmd { top: 326px !important; }
#panel:not(.has-fruit-points) .attr-label-cmd, #panel:not(.has-fruit-points) .attr-value-cmd, #panel:not(.has-fruit-points) .stat-btn-cmd { top: 327px !important; }

#panel .attr-lines {
  left: 17px !important; right: 15px !important; width: auto !important;
  display: flex !important; flex-direction: column !important; gap: 2px !important;
  z-index: 3 !important;
}
#panel .attr-lines span {
  position: static !important; display: flex !important; justify-content: space-between !important; align-items: baseline !important; gap: 6px !important;
  margin: 0 !important; padding: 0 !important;
  height: auto !important; line-height: 11px !important;
  color: #ffffff !important; font-weight: 700 !important; font-size: 9.1px !important;
  font-variant-numeric: tabular-nums;
  -webkit-text-stroke: 1.2px #070707; paint-order: stroke fill;
}
#panel .attr-lines span .line-k {
  position: static !important; display: inline !important; min-width: 0 !important;
  overflow: hidden !important; text-overflow: ellipsis !important; white-space: nowrap !important; text-align: left !important;
}
#panel .attr-lines span .line-v {
  position: static !important; display: inline !important; flex-shrink: 0 !important;
  white-space: nowrap !important; text-align: right !important; color: #ffe8a3;
}
#panel .stat-btn {
  right: 13px !important; width: 18px !important; height: 18px !important;
  display: flex !important; align-items: center !important; justify-content: center !important;
  font-size: 0 !important; line-height: 0 !important;
  padding: 0 !important; margin: 0 !important;
  border: 1px solid #f5b95a !important;
  background: linear-gradient(180deg, #f3a638, #c86a12 48%, #9a4808 52%, #b85c0e) !important;
  box-shadow: 0 0 0 1px #000, inset 0 1px 0 rgba(255,255,255,.35) !important;
  color: #ffffff !important;
  z-index: 5 !important;
}
#panel .stat-btn::before {
  content: "+";
  font-size: 13px; line-height: 18px; font-weight: 900;
  color: #ffffff;
  text-shadow: 0 1px 2px #000;
}
#panel .stat-btn.hidden { display: none !important; }
`;

const DOCKED_ITEM_CSS = `
#panel .inv-header-rail, #panel .header-rail, #panel .modern-header-rail-px {
  position: absolute !important; left: 24px !important; right: 24px !important; top: 7px !important; width: auto !important; height: 22px !important;
  background: none !important; border: 0 !important; box-shadow: none !important; z-index: 4 !important;
  display: flex !important; align-items: center !important; justify-content: center !important;
  margin: 0 !important; padding: 0 !important;
}
#panel #title, #panel .title {
  position: absolute !important; left: 24px !important; right: 24px !important; top: 7px !important; width: auto !important; height: 22px !important;
  display: flex !important; align-items: center !important; justify-content: center !important;
  margin: 0 !important; padding: 0 !important; text-align: center !important;
  color: var(--title) !important; font-size: 14.5px !important; font-weight: 700 !important; line-height: 22px !important;
  -webkit-text-stroke: 2px #000; paint-order: stroke fill;
  text-shadow: 0 1px 2px #000, 0 2px 4px #000 !important;
  z-index: 5 !important;
}
/* A sharp text layer is laid out in screen pixels and then shrunk by the window's scale: its box grows with the scale. */
#panel #title.sharp-text, #panel .title.sharp-text {
  right: auto !important; width: calc((100% - 48px) * var(--root-scale, 1)) !important; height: calc(22px * var(--root-scale, 1)) !important;
  line-height: calc(22px * var(--root-scale, 1)) !important; font-size: calc(14.5px * var(--root-scale, 1)) !important;
}
#panel #title .title-text, #panel .title .title-text {
  position: static !important; width: auto !important; display: inline !important;
  color: inherit !important; font-size: inherit !important; line-height: inherit !important;
}
#panel #item_grid, #panel #item_grid_1, #panel #item_grid_2, #panel #item_grid_3, #panel #item_grid_4,
#panel #vault_grid, #panel #shop_grid, #panel #trade_grid, #panel #their_trade_grid, #panel #mix_grid {
  box-shadow: 0 0 0 1px #000, 0 0 0 2px var(--m3), 0 0 0 3px #000 !important;
  background: #070707 !important;
  z-index: 0;
}
#panel #item_grid_counts { z-index: 4; }
#panel .item-count-text {
  color: #ffffff !important; font-weight: 800 !important; font-size: 8.6px !important; line-height: 9.5px !important;
  -webkit-text-stroke: 1.8px #000; paint-order: stroke fill; text-shadow: none !important;
}
#panel #gold_bg, #panel #their_gold_bg, #panel #mix_zen_bg {
  background: linear-gradient(#0b0b0b, #1a1a1a) !important;
  background-image: linear-gradient(#0b0b0b, #1a1a1a) !important;
  border: 1.5px solid var(--m3) !important;
  box-shadow: 0 0 0 1px #000, inset 0 0 0 1px #000 !important;
  z-index: 2;
  display: flex !important; align-items: center !important;
}
#panel #gold_bg::before, #panel #their_gold_bg::before, #panel #mix_zen_bg::before {
  content: "Zen";
  position: relative; left: 8px; padding-left: 17px;
  background: url("data:image/svg+xml;utf8,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 16 16'%3E%3Ccircle cx='8' cy='8' r='7' fill='%23f6c445' stroke='%234a2b00' stroke-width='1.2'/%3E%3Ccircle cx='8' cy='8' r='4.6' fill='%23ffd966' stroke='%23b57612' stroke-width='0.9'/%3E%3Ctext x='8' y='10.8' text-anchor='middle' font-family='sans-serif' font-size='7.5' font-weight='900' fill='%23784604'%3EZ%3C/text%3E%3C/svg%3E") left center / 13px 13px no-repeat;
  color: #ffffff; font-weight: 700; font-size: 10.5px; line-height: 16px;
  -webkit-text-stroke: 1.4px #000; paint-order: stroke fill; z-index: 4;
}
#panel #gold_text, #panel #their_gold_text {
  color: #ffffff !important; font-weight: 800 !important; font-variant-numeric: tabular-nums;
  -webkit-text-stroke: 1.6px #050505; paint-order: stroke fill; z-index: 4 !important;
}
#panel button {
  border: 1px solid var(--m3) !important;
  background: linear-gradient(180deg, var(--a1), var(--a2) 48%, var(--a3) 52%, var(--a2)) !important;
  box-shadow: 0 0 0 1px #000, inset 0 1px 0 rgba(255,255,255,.25) !important;
  color: #ffffff !important; font-weight: 700 !important;
  text-shadow: 0 1px 2px #000 !important;
  z-index: 4 !important;
}
#panel .mix-btn, #panel .trade-btn, #panel .storage-btn, #panel .shop-btn {
  border: 1px solid var(--m3) !important;
  box-shadow: 0 0 0 1px #000 !important;
  z-index: 4 !important;
}
`;

const DOCKED_PANEL_CSS = `
#panel #title, #panel #gi_title, #panel .title, #panel .panel-title, #panel .shell-title, #panel .header-title {
  position: absolute !important; left: 24px !important; right: 24px !important; top: 7px !important; width: auto !important; height: 22px !important;
  display: flex !important; align-items: center !important; justify-content: center !important;
  margin: 0 !important; padding: 0 !important; text-align: center !important;
  color: var(--title) !important; font-size: 14px !important; font-weight: 700 !important; line-height: 22px !important;
  -webkit-text-stroke: 2px #000; paint-order: stroke fill;
  text-shadow: 0 1px 2px #000, 0 2px 4px #000 !important;
  z-index: 5 !important;
}
/* A sharp text layer is laid out in screen pixels and then shrunk by the window's scale: its box grows with the scale. */
#panel #title.sharp-text, #panel #gi_title.sharp-text, #panel .title.sharp-text {
  right: auto !important; width: calc((100% - 48px) * var(--root-scale, 1)) !important; height: calc(22px * var(--root-scale, 1)) !important;
  line-height: calc(22px * var(--root-scale, 1)) !important; font-size: calc(14px * var(--root-scale, 1)) !important;
}
#panel .list-box, #panel .member-row, #panel .party-row, #panel .quest-list, #panel .friend-row, #panel .card, #panel .section-box {
  background: rgba(8, 12, 16, 0.72) !important;
  border: 1px solid var(--m3) !important;
  box-shadow: 0 0 0 1px #000, inset 0 2px 6px rgba(0,0,0,.6) !important;
}
#panel .tab, #panel .tab-btn, #panel .quest-tab, #panel .guild-tab, #panel .friend-tab, #panel button, #panel .btn {
  border: 1px solid var(--m3) !important;
  background: linear-gradient(180deg, var(--a1), var(--a2) 48%, var(--a3) 52%, var(--a2)) !important;
  background-image: linear-gradient(180deg, var(--a1), var(--a2) 48%, var(--a3) 52%, var(--a2)) !important;
  box-shadow: 0 0 0 1px #000, inset 0 1px 0 rgba(255,255,255,.22) !important;
  color: #ffffff !important; font-weight: 700 !important;
  text-shadow: 0 1px 2px #000 !important;
}
#panel .tab.active, #panel .tab-btn.active, #panel .quest-tab.active, #panel .guild-tab.active, #panel .friend-tab.active, #panel .selected {
  background: linear-gradient(90deg, var(--p1), var(--p2)) !important;
  border-color: var(--p3) !important;
}
#panel.hnmo-approved-panel :is(#btn_exit, .exit-btn) {
  left: 22px !important;
  z-index: 5 !important;
}
`;

const MENU_CSS = `
/* Hide each window's own stone/silver frame when the approved frame is applied (keep #frame flow height). */
#panel.hnmo-approved-panel > #back,
#panel.hnmo-approved-panel > #frame > #box_top,
#panel.hnmo-approved-panel > #frame > #box_bottom,
#panel.hnmo-approved-panel > #frame > .box-strip,
#panel.hnmo-approved-panel > .msg-frame,
#panel.hnmo-approved-panel > .frame,
#panel.hnmo-approved-panel > .bg,
#panel.hnmo-approved-panel > #frame_up,
#panel.hnmo-approved-panel > #frame_down,
#panel.hnmo-approved-panel > .frame-middles,
#panel.hnmo-approved-panel > .frame-middle,
#panel.hnmo-approved-panel > .hnmo-title-banner {
  background: none !important;
  background-image: none !important;
  border: 0 !important;
  box-shadow: none !important;
}
#panel.hnmo-approved-panel > #frame > #box_top,
#panel.hnmo-approved-panel > #frame > #box_bottom,
#panel.hnmo-approved-panel > #frame > .box-strip {
  visibility: hidden !important;
}
#panel #title, #panel .title, #panel .sys-title, #panel .hnmo-title {
  color: var(--title) !important; font-weight: 700 !important;
  -webkit-text-stroke: 1.8px #000; paint-order: stroke fill;
  text-shadow: 0 1px 2px #000 !important;
  z-index: 5 !important;
}
#panel :is(.menu-row, .menu-btn, .sys-btn, .btn, button, .dialog-btn, .box-btn, .entry-btn, .hnmo-btn, .kanturu-btn, .temple-btn, .igs-btn):not(.close-btn):not(#btn_close):not(#btn_exit):not(.hnmo-close):not(#frame_corner_close):not(#igs_close):not(.tab-btn):not(.hnmo-tab):not(.page-btn):not(.igs-page-btn):not(.igs-storage-page-btn):not(.arrow-btn):not(.icon-btn):not(.igs-icon-btn):not(.modern-icon-btn-px),
#panel :is(.btn#btn_close, .sys-btn#btn_close, .menu-btn#btn_close) {
  border: 1px solid var(--m3) !important;
  background: linear-gradient(180deg, var(--a1), var(--a2) 48%, var(--a3) 52%, var(--a2)) !important;
  background-image: linear-gradient(180deg, var(--a1), var(--a2) 48%, var(--a3) 52%, var(--a2)) !important;
  box-shadow: 0 0 0 1px #000, inset 0 1px 0 rgba(255,255,255,.25) !important;
  color: #ffffff !important; font-weight: 700 !important;
  text-shadow: 0 1px 2px #000 !important;
  filter: none !important;
  z-index: 4 !important;
}
#panel :is(.menu-row, .menu-btn, .sys-btn, .btn, button, .dialog-btn, .box-btn, .entry-btn, .hnmo-btn, .kanturu-btn, .temple-btn, .igs-btn):not(.close-btn):not(#btn_close):not(#btn_exit):not(.hnmo-close):not(#frame_corner_close):not(#igs_close):not(.tab-btn):not(.hnmo-tab):not(.page-btn):not(.igs-page-btn):not(.igs-storage-page-btn):not(.arrow-btn):not(.icon-btn):not(.igs-icon-btn):not(.modern-icon-btn-px):is(:hover, :active),
#panel :is(.btn#btn_close, .sys-btn#btn_close, .menu-btn#btn_close):is(:hover, :active) {
  background: linear-gradient(90deg, var(--p1), var(--p2)) !important;
  background-image: linear-gradient(90deg, var(--p1), var(--p2)) !important;
  border-color: var(--p3) !important;
  filter: none !important;
}
#panel .menu-label.counter-scaled {
  transform: scale(calc(1 / var(--root-scale, 1))) !important;
  transform-origin: left top !important;
}
#panel.hnmo-approved-panel :is(#btn_exit, .exit-btn) {
  left: 22px !important;
  z-index: 5 !important;
}
`;

function cssForKind(kind: WindowLookKind): string {
  switch (kind) {
    case 'inventory': return INVENTORY_CSS;
    case 'character': return CHARACTER_CSS;
    case 'docked-item': return DOCKED_ITEM_CSS;
    case 'menu': return MENU_CSS;
    case 'party':
    case 'guild':
    case 'quest':
    case 'friends':
      return DOCKED_PANEL_CSS;
  }
}

const THEMED_FRAME_RE = /(?:frame_steel_s6|frame_brass_classic|frame_bronze_s9|header_plate_s6|header_plate_classic|header_plate_s9)/i;

function hasThemedFrameAlready(doc: RmlDocument, panel: HTMLElement): boolean {
  if (panel.classList?.contains?.('hnmo-themed-frame') || panel.hasAttribute?.('data-hnmo-themed-frame')) {
    return true;
  }
  const styles = doc.host?.shadowRoot?.querySelectorAll?.('style');
  if (styles) {
    for (const styleEl of styles) {
      if (THEMED_FRAME_RE.test(styleEl.textContent ?? '')) return true;
    }
  }
  const targets: (HTMLElement | null | undefined)[] = [
    panel,
    doc.$('#frame'),
    doc.$('#header'),
    doc.$('.frame'),
    doc.$('.header'),
    doc.$('#back'),
    doc.$('.back'),
  ];
  for (const el of targets) {
    if (!el) continue;
    const bg = typeof globalThis.getComputedStyle === 'function'
      ? (globalThis.getComputedStyle(el).backgroundImage ?? '')
      : (el.style?.backgroundImage ?? '');
    if (THEMED_FRAME_RE.test(bg)) return true;
  }
  return false;
}

export function applyApprovedWindowLook(
  doc: RmlDocument,
  kind: WindowLookKind,
  season: string,
): void {
  if (doc.seasonNine || season === 's9') return;
  const panel = doc.$('#panel');
  if (!panel) return;
  if (hasThemedFrameAlready(doc, panel)) {
    return;
  }
  // The character window's own layout (themes/legacy and themes/classic) brings its frame, title plate and text places:
  // a second look over it moved the texts onto each other wherever the window is drawn larger than its layout.
  if (kind === 'character' && doc.$('.s6-frame-overlay, .classic-frame-overlay')) return;
  if (typeof panel.classList?.add === 'function') {
    panel.classList.add('hnmo-approved-panel');
  }
  const lookSeason = resolveWindowLookSeason(season);
  const palette = WINDOW_LOOK_PALETTES[lookSeason];
  const art = SHARED_WINDOW_ART[lookSeason];
  const slotRimCss = kind === 'inventory'
    ? `\n#panel .equip-slot:not(.no-art){background-image:url("${art.slotRim}") !important;background-size:100% 100% !important;}`
    : '';
  addWebStyle(
    doc,
    `${buildSharedCss(palette)}\n${cssForKind(kind)}${slotRimCss}\n`
    + `#panel.hnmo-approved-panel.hnmo-approved-frame-missing{border:2px solid ${palette.m3} !important;outline:2px solid #0b0a09 !important;outline-offset:-5px !important;box-shadow:inset 0 0 0 1px ${palette.m2} !important;background:linear-gradient(180deg, #1b2024 0%, #101417 100%) !important;border-radius:3px !important;}\n`
    + `.hnmo-approved-frame[hidden],.hnmo-approved-head[hidden]{display:none !important;}`,
  );
  if (typeof panel.insertAdjacentHTML === 'function' && typeof panel.querySelector === 'function' && !panel.querySelector('.hnmo-approved-frame')) {
    const showHeader = kind !== 'menu' || Boolean(doc.$('#title, .title, .sys-title'));
    panel.insertAdjacentHTML(
      'afterbegin',
      `<img class="hnmo-approved-frame" src="${art.frame}" alt="" aria-hidden="true" />${showHeader ? `<img class="hnmo-approved-head" src="${art.header}" alt="" aria-hidden="true" />` : ''}`,
    );
    const frameImg = panel.querySelector<HTMLImageElement>('.hnmo-approved-frame');
    if (frameImg) {
      const onFrameError = () => {
        frameImg.hidden = true;
        panel.classList?.add('hnmo-approved-frame-missing');
      };
      frameImg.addEventListener('error', onFrameError, { once: true });
      if (frameImg.complete && frameImg.naturalWidth === 0) onFrameError();
    }
    const headImg = panel.querySelector<HTMLImageElement>('.hnmo-approved-head');
    if (headImg) {
      const onHeadError = () => {
        headImg.hidden = true;
      };
      headImg.addEventListener('error', onHeadError, { once: true });
      if (headImg.complete && headImg.naturalWidth === 0) onHeadError();
    }
  }
}
