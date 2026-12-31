// Approved Bag and Character window look (ui-110-windows-approved / windows.html).
// Uses crisp vector SVG frame/header/divider with exact per-season palettes:
// - s6 (Season 6.3): steel & blue
// - classic (Classic 0.97d): brass & dark red
// - s9 (Season 9): bronze & red
// - arena: follows the active client season

import { addWebStyle, type RmlDocument } from './rml.js';

export type WindowLookSeason = 's6' | 'classic' | 's9';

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
  return `<svg class="hnmo-approved-svg hnmo-approved-frame" viewBox="0 0 ${w} ${h}" preserveAspectRatio="none" aria-hidden="true"><defs>${grad('gv', 'x1="0" y1="0" x2="1" y2="1"')}<linearGradient id="gc" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="${p.m5}"/><stop offset=".5" stop-color="${p.m4}"/><stop offset="1" stop-color="${p.m2}"/></linearGradient></defs><rect x="-3" y="${y - 3}" width="${w + 6}" height="${h - y + 6}" fill="none" stroke="#000" stroke-width="5"/><rect x="4" y="${y + 4}" width="${w - 8}" height="${h - y - 8}" fill="none" stroke="url(#gv)" stroke-width="9"/><rect x="10.5" y="${y + 10.5}" width="${w - 21}" height="${h - y - 21}" fill="none" stroke="#000" stroke-width="4"/><rect x="14" y="${y + 14}" width="${w - 28}" height="${h - y - 28}" fill="none" stroke="${p.m3}" stroke-width="2"/><rect x="17" y="${y + 17}" width="${w - 34}" height="${h - y - 34}" fill="none" stroke="#000" stroke-width="3" opacity=".7"/>${corner(`translate(${w} ${h}) scale(-1 -1)`)}${corner(`translate(0 ${h}) scale(1 -1)`)}${corner(`translate(0 ${y})`)}${corner(`translate(${w} ${y}) scale(-1 1)`)}</svg>`;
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
  border: 0 !important;
  box-shadow: 0 6px 24px rgba(0,0,0,.78) !important;
  color: #ffffff;
  overflow: hidden;
}
#panel .counter-scaled {
  transform: none !important;
}
#panel .modern-shell-edge, #panel .modern-groove, #panel .inv-shell-edge, #panel .inv-groove, #panel .rail-fill, #panel .rail-accent, #panel .docked-header-rail-fill, #panel .docked-rail-accent, #panel .modern-joint-px {
  display: none !important;
}
.hnmo-approved-frame {
  position: absolute; left: 0; top: 0; width: 100%; height: 100%;
  pointer-events: none; z-index: 1; overflow: visible;
}
.hnmo-approved-head {
  position: absolute; left: 24px; top: 7px; width: 142px; height: 22px;
  pointer-events: none; z-index: 2; overflow: visible;
}
#panel .modern-icon-btn-px {
  top: 394px !important;
  width: 31px !important;
  height: 23px !important;
  z-index: 5 !important;
  border: 1px solid var(--m3) !important;
  background: linear-gradient(180deg, var(--a1), var(--a2) 48%, var(--a3) 52%, var(--a2)) !important;
  box-shadow: 0 0 0 1px #000, inset 0 1px 0 rgba(255,255,255,.25) !important;
  color: #ffffff !important;
  font-weight: 800 !important;
  text-shadow: 0 1px 2px #000 !important;
}
#panel .inv-btn-exit, #panel .chainfo-btn-exit { left: 24px !important; }
#panel .inv-btn-repair, #panel .chainfo-btn-quest { left: 59px !important; }
#panel .inv-btn-myshop, #panel .chainfo-btn-pet { left: 94px !important; }
#panel .inv-btn-expand, #panel .chainfo-btn-masterlevel { left: 129px !important; }
#panel .modern-icon-btn-glyph-px {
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
}
#panel .modern-header-text-px {
  position: relative !important; inset: auto !important; width: 100% !important; height: 22px !important;
  display: flex !important; align-items: center !important; justify-content: center !important;
  overflow: visible !important;
}
#panel #title {
  position: relative !important; inset: auto !important; display: block !important; width: 100% !important;
  text-align: center !important;
  color: var(--title) !important; font-size: 15.5px !important; font-weight: 700 !important; line-height: 22px !important;
  -webkit-text-stroke: 2.2px #000; paint-order: stroke fill;
  text-shadow: 0 1px 2px #000, 0 2px 4px #000 !important;
  z-index: 5 !important;
}
#panel .equip-slot:not(.no-art) {
  background-color: #0c0d0e !important;
  border: 1.5px solid var(--m3) !important;
  box-shadow: 0 0 0 1px #000, inset 0 0 0 1px #000, inset 0 3px 6px rgba(0,0,0,.78) !important;
  z-index: 2;
}
#panel #item_grid {
  box-shadow: 0 0 0 1px #000, 0 0 0 2px var(--m3), 0 0 0 3px #000 !important;
  background: #070707 !important;
  z-index: 2;
}
#panel .item-count-text {
  color: #ffffff !important; font-weight: 800 !important; font-size: 8.6px !important; line-height: 9.5px !important;
  -webkit-text-stroke: 1.8px #000; paint-order: stroke fill;
  text-shadow: none !important;
}
#panel #gold_bg {
  left: 15px !important; right: 15px !important; width: auto !important;
  background: linear-gradient(#0b0b0b, #1a1a1a) !important;
  border: 1.5px solid var(--m3) !important;
  box-shadow: 0 0 0 1px #000, inset 0 0 0 1px #000 !important;
  z-index: 2;
}
#panel .modern-wallet-label-px {
  color: #ffffff !important; font-weight: 700 !important; font-size: 11px !important;
  -webkit-text-stroke: 1.6px #000; paint-order: stroke fill;
}
#panel #gold_text {
  right: 22px !important;
  color: #ffffff !important; font-weight: 800 !important; font-size: 12.3px !important; font-variant-numeric: tabular-nums;
  text-align: right;
  -webkit-text-stroke: 1.8px #050505; paint-order: stroke fill;
  z-index: 3;
}
#panel .option-label {
  top: 30px !important;
  color: #ffffff !important; font-weight: 700 !important; font-size: 8.8px !important;
  -webkit-text-stroke: 1.4px #000; paint-order: stroke fill;
  z-index: 4;
}
#panel .option-label.active { color: #ffffff !important; text-shadow: 0 0 6px var(--cls) !important; }
`;

const CHARACTER_CSS = `
#panel #name {
  top: 7px !important; left: 24px !important; width: 142px !important; height: 22px !important; line-height: 22px !important;
  color: var(--title) !important; font-size: 15.5px !important; font-weight: 700 !important;
  -webkit-text-stroke: 2.2px #000; paint-order: stroke fill;
  text-shadow: 0 1px 2px #000, 0 2px 4px #000 !important;
  z-index: 4 !important;
}
#panel #classname, #panel #servername {
  top: 31px !important; left: 16px !important; width: 158px !important;
  color: var(--cls) !important; font-weight: 700 !important; font-size: 9.2px !important;
  -webkit-text-stroke: 1.6px #000; paint-order: stroke fill;
  z-index: 4 !important;
}
#panel .summary-fill {
  left: 13px !important; right: 13px !important; top: 45px !important; height: 73px !important;
  background: rgba(8, 12, 16, 0.72) !important;
  border: 1px solid var(--m3) !important;
  box-shadow: 0 0 0 1px #000, inset 0 2px 6px rgba(0,0,0,.7) !important;
  z-index: 2;
}
#panel .level-text, #panel .exp-text, #panel .point-probability-text, #panel .point-text {
  left: 16px !important; right: 16px !important; width: 158px !important; max-width: 158px !important;
  overflow: hidden !important; text-overflow: ellipsis !important; white-space: nowrap !important;
  color: #ffffff !important; font-weight: 700 !important; font-size: 9.1px !important; line-height: 11px !important;
  font-variant-numeric: tabular-nums;
  -webkit-text-stroke: 1.5px #070707; paint-order: stroke fill;
  z-index: 3 !important;
}
#panel .level-text { top: 48px !important; }
#panel .levelup-point-text {
  left: 16px !important; right: 16px !important; width: 158px !important; max-width: 158px !important;
  top: 61px !important; height: 14px !important; line-height: 14px !important; box-sizing: border-box !important;
  text-align: right !important;
  color: #ffffff !important; font-weight: 800 !important; font-size: 9.6px !important;
  font-variant-numeric: tabular-nums;
  -webkit-text-stroke: 1.5px #000; paint-order: stroke fill;
  background: linear-gradient(90deg, var(--p1), var(--p2)) !important;
  border: 1px solid var(--p3) !important;
  padding: 0 5px !important;
  box-shadow: 0 0 0 1px #000 !important;
  z-index: 3 !important;
}
#panel .exp-text { top: 78px !important; }
#panel .point-probability-text { top: 91px !important; }
#panel .point-text { top: 104px !important; }
#panel .attr-textbox {
  left: 13px !important; right: 32px !important; width: auto !important; height: 20px !important;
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
  left: 16px !important; width: 78px !important; margin-left: 0 !important;
  color: #ffffff !important; font-weight: 700 !important; font-size: 10.9px !important; line-height: 14px !important;
  text-align: left !important; padding-left: 3px;
  -webkit-text-stroke: 1.8px #08090a; paint-order: stroke fill;
  z-index: 3 !important;
}
#panel .attr-value {
  left: 92px !important; right: 36px !important; width: auto !important;
  color: #ffffff !important; font-weight: 800 !important; font-size: 12.3px !important; line-height: 14px !important;
  text-align: right !important; font-variant-numeric: tabular-nums;
  -webkit-text-stroke: 1.8px #050505; paint-order: stroke fill;
  z-index: 3 !important;
}
#panel .attr-lines {
  left: 16px !important; right: 15px !important; width: auto !important;
  z-index: 3 !important;
}
#panel .attr-lines span {
  color: #ffffff !important; font-weight: 700 !important; font-size: 9.1px !important; line-height: 12px !important;
  font-variant-numeric: tabular-nums;
  -webkit-text-stroke: 1.4px #070707; paint-order: stroke fill;
}
#panel .stat-btn {
  right: 13px !important; width: 17px !important; height: 17px !important;
  display: flex !important; align-items: center !important; justify-content: center !important;
  font-size: 13px !important; line-height: 17px !important; font-weight: 900 !important; text-indent: 0 !important;
  border: 1px solid var(--m3) !important;
  background: linear-gradient(180deg, var(--a1), var(--a2) 48%, var(--a3) 52%, var(--a2)) !important;
  box-shadow: 0 0 0 1px #000, inset 0 1px 0 rgba(255,255,255,.25) !important;
  color: #ffffff !important;
  -webkit-text-stroke: 1.2px #000; paint-order: stroke fill;
  z-index: 5 !important;
}
#panel .stat-btn.hidden { display: none !important; }
`;

export function applyApprovedWindowLook(
  doc: RmlDocument,
  kind: 'inventory' | 'character',
  season: string,
): void {
  if (doc.seasonNine) return;
  const panel = doc.$('#panel');
  if (!panel) return;
  const palette = WINDOW_LOOK_PALETTES[resolveWindowLookSeason(season)];
  addWebStyle(doc, `${buildSharedCss(palette)}\n${kind === 'inventory' ? INVENTORY_CSS : CHARACTER_CSS}`);
  if (typeof panel.insertAdjacentHTML === 'function' && typeof panel.querySelector === 'function' && !panel.querySelector('.hnmo-approved-frame')) {
    panel.insertAdjacentHTML('afterbegin', `${buildApprovedFrameSvg(palette)}${buildApprovedHeadSvg(palette)}`);
  }
}
