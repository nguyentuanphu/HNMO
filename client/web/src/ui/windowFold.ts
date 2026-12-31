// "Hide windows" on a phone: puts the open windows out of sight without closing them, so that the play screen comes back;
// "Show windows" brings them back as they were. Only windows which stand on their own can be put away. Windows which the
// server or another player waits for (trade, vault, shops, personal store, mixes, talking to an NPC, questions) stay, and
// a window which isn't listed here stays as well.

import { currentLanguage, onLanguageChange } from '../i18n.js';
import { onOverlaysChange, syncOpenPanelState, visibleOverlays } from './rml.js';
import { ensureTouchArt, touchIcon } from './touchArt.js';

/** The windows which can be put away: how to find them, and the key or event which opens them. */
const FOLDABLE: readonly { selector: string; opener?: string }[] = [
  { selector: '.rml-my_inventory', opener: 'i' },
  { selector: '.rml-inventory_extension' },
  { selector: '.rml-character_info', opener: 'c' },
  { selector: '.rml-master_level', opener: 'a' },
  { selector: '.rml-pet_info' },
  { selector: '.rml-my_quest_info', opener: 't' },
  { selector: '.rml-hnmo_missions', opener: 'j' },
  { selector: '.rml-mu_helper_config', opener: 'z' },
  { selector: '.rml-mu_helper_detail' },
  { selector: '.rml-mu_helper_skill_picker' },
  { selector: '.rml-hnmo_auto_play_extras' },
  { selector: '.rml-move_command', opener: 'm' },
  { selector: '.rml-mini_map', opener: 'tab' },
  { selector: '.rml-party_info', opener: 'p' },
  { selector: '.rml-friend_shell', opener: 'f' },
  { selector: '.rml-letter_read' },
  { selector: '.rml-letter_write' },
  { selector: '.rml-guild_info', opener: 'g' },
  { selector: '.rml-hnmo_guild_levels' },
  { selector: '.rml-command_window', opener: 'd' },
  { selector: '.rml-chat_command' },
  { selector: '.rml-hnmo_community', opener: 'k' },
  { selector: '.rml-gens_ranking', opener: 'b' },
  { selector: '.rml-hnmo_world_bosses', opener: 'n' },
  { selector: '.rml-hnmo_top_races', opener: 'hnmo-top-races-open' },
  { selector: '.rml-hnmo_gift_codes', opener: 'hnmo-gift-codes-open' },
  { selector: '.rml-hnmo_perf_report' },
  { selector: '.rml-option_window', opener: 'o' },
  { selector: '#hnmo-add-stats-panel', opener: 'hnmo-add-stats-open' },
  { selector: '#hnmo-arena-panel', opener: 'hnmo-arena-open' },
  { selector: '#hnmo-bug-panel', opener: 'hnmo-bug-report-open' },
  { selector: '#hnmo-catchup-panel', opener: 'hnmo-catchup-open' },
  { selector: '#hnmo-event-alerts-panel', opener: 'hnmo-event-alerts-open' },
  { selector: '#hnmo-giftbox-panel', opener: 'hnmo-giftbox-open' },
  { selector: '#hnmo-matching-panel' },
  { selector: '#hnmo-mount-chain-panel', opener: 'hnmo-mount-chain-open' },
  { selector: '#hnmo-muun-panel' },
  { selector: '#hnmo-news-panel', opener: 'hnmo-news-open' },
  { selector: '#hnmo-party-options-panel' },
  { selector: '#hnmo-pentagram-panel' },
  { selector: '#hnmo-ranking-panel', opener: 'hnmo-ranking-open' },
  { selector: '#hnmo-season-plan-panel', opener: 'hnmo-season-plan-open' },
  { selector: '#hnmo-vip-panel', opener: 'hnmo-vip-open' },
  { selector: '#hnmoLuckyNumber', opener: 'l' },
  { selector: '#hnmoMarriage', opener: 'hnmo-marriage-open' },
  { selector: '#hnmoTimetable', opener: 'h' },
  { selector: '#hnmo_topup_milestones', opener: 'hnmo-topup-milestones-open' },
];
const CAN_FOLD = FOLDABLE.map((window) => window.selector).join(', ');
const EVENTS = FOLDABLE.flatMap(({ opener }) => (opener?.startsWith('hnmo-') ? [opener] : []));

const CSS = `
[data-folded] { display: none !important; }
#windowFold { position: fixed; z-index: 94; display: none; align-items: center; justify-content: center; box-sizing: border-box; width: 44px; min-width: 44px; height: 44px; margin: 0;
  padding: 0; font: 600 12px system-ui, sans-serif; white-space: nowrap; touch-action: manipulation; cursor: pointer; }
#windowFold.shown { display: flex; }
#windowFold.settling { visibility: hidden; }
#windowFold svg, #windowFold img { transition: transform 120ms ease; }
#windowFold.pointing-right svg, #windowFold.pointing-right img { transform: rotate(-90deg); }
#windowFold.pointing-left svg, #windowFold.pointing-left img { transform: rotate(-90deg); }
#windowFold .words { display: none; }
`;
const MARGIN = 6;
const GAP = 3;

let button: HTMLButtonElement | null = null;
let touchHud: () => boolean = () => false;
const folded = new Set<HTMLElement>();
/** Where the lists in a folded window were scrolled to: not every browser keeps it for what isn't shown. */
let scrolled: { element: Element; left: number; top: number }[] = [];
let placing = 0;
let settling = 0;

const isMenuSheet = (window: HTMLElement) => window.id === 'mobileHudSheet';

/** Whether these open windows can be put away together: all of them, since a bag beside a shop is of no use alone. */
export function canFold(windows: readonly Element[]): boolean {
  return windows.length > 0 && windows.every((window) => window.matches(CAN_FOLD));
}

export function windowsAreFolded(): boolean { return folded.size > 0; }

function rememberScroll(root: ParentNode): void {
  for (const element of root.querySelectorAll('*')) {
    if (element.scrollTop || element.scrollLeft) scrolled.push({ element, left: element.scrollLeft, top: element.scrollTop });
  }
}

export function foldWindows(): void {
  const windows = visibleOverlays();
  if (!canFold(windows)) return;
  scrolled = [];
  for (const window of windows) {
    rememberScroll(window.shadowRoot ?? window);
    folded.add(window);
  }
  // An item on the cursor goes back into the bag, and its description closes (itemWindows.ts).
  window.dispatchEvent(new Event('hnmo-windows-folded'));
  for (const element of folded) element.dataset.folded = '';
  syncOpenPanelState();
}

export function unfoldWindows(): void {
  if (!folded.size) return;
  for (const window of folded) delete window.dataset.folded;
  folded.clear();
  for (const { element, left, top } of scrolled) element.scrollTo({ left, top, behavior: 'instant' });
  scrolled = [];
  syncOpenPanelState();
}

/** Something else opened: the put-away windows come back with it, as they'd be there without the button. */
function onChange(): void {
  for (const window of folded) {
    if (window.isConnected && !window.hidden) continue;
    delete window.dataset.folded;
    folded.delete(window);
  }
  if (folded.size && visibleOverlays().some((window) => !isMenuSheet(window))) { unfoldWindows(); return; }
  refresh();
}

/** The opener of a put-away window shows it again; without this the game would close what the player can't see. */
function onOpener(event: Event): void {
  if (!folded.size) return;
  const key = event instanceof KeyboardEvent
    ? (event.ctrlKey || event.altKey || event.metaKey || event.shiftKey || (event.target instanceof Element && event.target.closest('input, textarea')) ? '' : event.key.toLowerCase())
    : event.type;
  const opener = key === 'v' ? 'i' : key;
  const target = FOLDABLE.find((window) => window.opener === opener);
  if (!target || ![...folded].some((window) => window.matches(target.selector))) return;
  event.preventDefault();
  event.stopImmediatePropagation();
  unfoldWindows();
}

const HUD_PARTS = `#mobileHud :is(button, .mh-stick, .mh-buffs, .mh-hero, .mh-targetbar, .mh-minimap, .mh-chat, .mh-quest-tracker),
  #touchFight button, #touchBar button, #loading, .rml-hnmo_onboarding, .hnmo-guide-button`;

/** Where the open windows and the controls lie. Measured, since many parts of them don't take taps and so can't be asked for by point. */
function taken(): DOMRect[] {
  const parts: Element[] = [...document.querySelectorAll(HUD_PARTS)];
  for (const window of visibleOverlays()) {
    const panel = window.shadowRoot?.querySelector('#panel') ?? window.querySelector('.hnmo-panel');
    const box = panel?.getBoundingClientRect();
    if (panel && box?.width && box.height) parts.push(panel);
    else if (window.shadowRoot) parts.push(...window.shadowRoot.querySelectorAll('*:not(style)'));
    else parts.push(window);
  }
  return parts.filter((part) => part.checkVisibility?.({ visibilityProperty: true, opacityProperty: true }) ?? true).map((part) => part.getBoundingClientRect())
    // A layer over the whole screen is no window.
    .filter((box) => box.width > 0 && box.height > 0 && !(box.width >= innerWidth && box.height >= innerHeight));
}

function openWindowBoxes(): DOMRect[] {
  const result: DOMRect[] = [];
  for (const window of visibleOverlays()) {
    const panel = window.shadowRoot?.querySelector('#panel') ?? window.querySelector('.hnmo-panel') ?? window;
    const box = panel.getBoundingClientRect();
    if (box.width > 0 && box.height > 0 && !(box.width >= innerWidth && box.height >= innerHeight)) result.push(box);
  }
  return result;
}

function place(): void {
  if (!button?.classList.contains('shown')) return;
  button.classList.add('small');
  const probe = getComputedStyle(document.documentElement);
  const inset = (side: string) => Number.parseFloat(probe.getPropertyValue(`--window-fold-${side}`)) || 0;
  const boxes = taken();
  const isFree = (x: number, y: number, width: number, height: number) => x >= 0 && y >= 0 && x + width <= innerWidth && y + height <= innerHeight
    && boxes.every((box) => x + width + GAP <= box.left || x >= box.right + GAP || y + height + GAP <= box.top || y >= box.bottom + GAP);
  const left = MARGIN + inset('left'), right = innerWidth - MARGIN - inset('right'), bottom = innerHeight - MARGIN - inset('bottom');
  const { width, height } = button.getBoundingClientRect();
  const now = button.getBoundingClientRect();
  const anchorX = button.dataset.placed ? now.left : left;
  const anchorY = button.dataset.placed ? now.top : MARGIN;

  // Keep the present place whenever it is still clear of every visible HUD control and window.
  if (button.dataset.placed && isFree(now.left, now.top, width, height)) return;

  // When windows are hidden and the HUD buttons have come back under the old spot, find the nearest free place
  // (preferring just left of the overlapping control on the same row).
  if (folded.size > 0 && button.dataset.placed) {
    const candidates: { x: number; y: number; dist: number }[] = [];
    for (const box of boxes) {
      const overlapsNow = !(now.right + GAP <= box.left || now.left >= box.right + GAP || now.bottom + GAP <= box.top || now.top >= box.bottom + GAP);
      if (!overlapsNow) continue;
      for (const x of [box.left - width - GAP, box.right + GAP]) {
        const y = Math.max(MARGIN, Math.min(bottom - height, anchorY));
        candidates.push({ x, y, dist: Math.hypot(x - anchorX, y - anchorY) - (x < anchorX ? 20 : 0) });
      }
    }
    const xs: number[] = [];
    for (let x = left; x + width <= right; x += 12) xs.push(x);
    xs.push(right - width);
    const ys: number[] = [];
    for (let y = MARGIN; y + height <= bottom; y += 12) ys.push(y);
    ys.push(bottom - height);
    for (const x of xs) {
      for (const y of ys) {
        candidates.push({ x, y, dist: Math.hypot(x - anchorX, y - anchorY) });
      }
    }
    candidates.sort((a, b) => a.dist - b.dist);
    for (const c of candidates) {
      if (!isFree(c.x, c.y, width, height)) continue;
      Object.assign(button.style, { left: `${c.x}px`, top: `${c.y}px` });
      button.dataset.placed = 'true';
      return;
    }
  }

  // Prefer placing the arrow directly beside the open window's outer edge (never over its close button).
  const winBoxes = openWindowBoxes();
  if (winBoxes.length > 0) {
    const minLeft = Math.min(...winBoxes.map((b) => b.left));
    const maxRight = Math.max(...winBoxes.map((b) => b.right));
    const minTop = Math.min(...winBoxes.map((b) => b.top));
    const maxBottom = Math.max(...winBoxes.map((b) => b.bottom));
    const midY = Math.max(MARGIN, Math.min(bottom - height, (minTop + maxBottom - height) / 2));
    const ys = [Math.max(MARGIN, minTop), midY, Math.max(MARGIN, Math.min(bottom - height, minTop + 48)), Math.max(MARGIN, maxBottom - height)];
    const edgeXs = [minLeft - width - GAP, maxRight + GAP];
    for (const x of edgeXs) {
      for (const y of ys) {
        if (!isFree(x, y, width, height)) continue;
        Object.assign(button.style, { left: `${x}px`, top: `${y}px` });
        button.dataset.placed = 'true';
        return;
      }
    }
  }
  const columns = [left, right - width, (innerWidth - width) / 2, innerWidth / 4 - width / 2, innerWidth * 3 / 4 - width / 2];
  const rows: number[] = [];
  for (let top = MARGIN; top + height <= bottom; top += 12) rows.push(top);
  rows.push(bottom - height);
  for (const x of columns) {
    const y = rows.find((top) => isFree(x, top, width, height));
    if (y === undefined) continue;
    Object.assign(button.style, { left: `${x}px`, top: `${y}px` });
    button.dataset.placed = 'true';
    return;
  }
  // Windows from edge to edge: at the left edge, over the window's frame.
  Object.assign(button.style, { left: `${left}px`, top: `${(innerHeight - 44) / 2}px` });
  delete button.dataset.placed;
}

/**
 * Places the button in every frame until the windows lie still, and shows it then: a window which has just opened gets its
 * place a moment later, and until the next `place` the button could lie over its close button.
 */
function settle(before = '', frames = 0): void {
  cancelAnimationFrame(settling);
  settling = requestAnimationFrame(() => {
    if (!button?.classList.contains('shown')) return;
    place();
    const now = taken().map((box) => [box.left, box.top, box.width, box.height].map(Math.round).join()).join(' ');
    if (now !== before && frames < 60) { settle(now, frames + 1); return; }
    button.classList.remove('settling');
  });
}

function refresh(): void {
  if (!button) return;
  const vi = currentLanguage() === 'vi';
  const away = folded.size > 0;
  const windows = visibleOverlays();
  const show = touchHud() && (away ? !windows.length : canFold(windows));
  const text = away ? (vi ? 'Mở cửa sổ' : 'Show windows') : (vi ? 'Thu cửa sổ' : 'Hide windows');
  if (button.dataset.text !== text) {
    button.dataset.text = text;
    button.replaceChildren(touchIcon(away ? 'up' : 'down'));
    button.classList.toggle('pointing-left', away);
    button.classList.toggle('pointing-right', !away);
    button.setAttribute('aria-label', text);
    button.title = text;
    if (!away) delete button.dataset.placed;
  }
  if (show && !button.classList.contains('shown')) button.classList.add('settling');
  button.classList.toggle('shown', show);
  if (show && !placing) placing = window.setInterval(place, 400); // windows move, and controls come and go
  if (!show && placing) { clearInterval(placing); placing = 0; }
  if (show) settle();
}

/** Adds the button; it shows while `isTouch` says that the touch HUD is there and the open windows can be put away. */
export function installWindowFold(isTouch: () => boolean): HTMLButtonElement {
  touchHud = isTouch;
  if (button) return button;
  ensureTouchArt();
  const style = document.createElement('style');
  style.textContent = `:root { --window-fold-left: env(safe-area-inset-left, 0px); --window-fold-right: env(safe-area-inset-right, 0px); --window-fold-bottom: env(safe-area-inset-bottom, 0px); }${CSS}`;
  document.head.append(style);
  button = document.createElement('button');
  button.id = 'windowFold';
  button.type = 'button';
  button.dataset.noI18n = ''; // its own two languages
  for (const type of ['pointerdown', 'pointerup'] as const) button.addEventListener(type, (event) => event.stopPropagation());
  button.addEventListener('click', (event) => {
    event.stopPropagation();
    if (folded.size) unfoldWindows(); else foldWindows();
  });
  document.body.append(button);
  window.addEventListener('keydown', onOpener, true);
  for (const name of EVENTS) window.addEventListener(name, onOpener, true);
  window.addEventListener('resize', () => { if (button) delete button.dataset.placed; refresh(); });
  onOverlaysChange(onChange);
  // Without the touch HUD there is no button to bring them back.
  new MutationObserver(() => { if (folded.size && !touchHud()) unfoldWindows(); else if (button?.classList.contains('shown') !== touchHud()) refresh(); })
    .observe(document.body, { attributes: true, attributeFilter: ['class'] });
  onLanguageChange(refresh);
  refresh();
  return button;
}
