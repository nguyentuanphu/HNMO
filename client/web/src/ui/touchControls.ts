// HNMO extra: playing on a phone or tablet. A tap does what a left click does (walk, attack, talk,
// pick up: the game's pointer handlers already take touches); a long press does what a right click
// does (the current skill at what's under the finger); two fingers pinch to zoom and slide sideways
// to turn the camera; a bar of buttons opens what only the keyboard opens (the inventory, the
// character, the mini map, the move list, the party, auto play, the chat). More for phones: a fight
// button (the current skill, else an attack, at the nearest monster), the skill keys 1-5 and the
// potion keys Q W E R as buttons, a "more" button with the other windows (command, friends, guild,
// quests, cash shop, Gens, community, top races, gift codes, a screenshot to share), full screen in landscape. A phone
// plays sideways only (owner, 2026-12-25): held upright it shows one screen which says to turn it.

import { currentLanguage, onLanguageChange } from '../i18n.js';
import { ensureTouchArt, touchIcon, windowIcon, type TouchIcon } from './touchArt.js';
import { activeFullscreenElement, enterFullscreen, isFullscreenSupported } from './fullscreen.js';

export const LOBBY_STATE_EVENT = 'hnmo-lobby-state';

const LONG_PRESS_MS = 500;
/** How far a finger may move and still be a press, in pixels. */
const PRESS_SLOP = 10;

export interface TouchActions {
  canvas: HTMLCanvasElement;
  /** Multiplies the camera distance (below 1 zooms in). */
  zoom: (factor: number) => void;
  /** Turns the camera by a sideways finger movement in pixels. */
  rotate: (dx: number) => void;
  /** The right mouse button's skill at a screen point. */
  cast: (x: number, y: number) => void;
  /** The current skill (else an attack) at the nearest monster; false when there's none near. */
  fight: () => boolean;
}

/** The windows behind the "more" button. */
const MORE: { label: string; title: string; key: string; event?: string }[] = [
  { label: 'D', title: 'Command window', key: 'd' },
  { label: 'F', title: 'Friends', key: 'f' },
  { label: 'G', title: 'Guild', key: 'g' },
  { label: 'T', title: 'Quests', key: 't' },
  { label: 'X', title: 'Cash shop', key: 'x' },
  { label: 'B', title: 'Gens', key: 'b' },
  { label: 'J', title: 'Missions', key: 'j' },
  { label: 'H', title: 'Event & boss timetable', key: 'h' },
  { label: 'L', title: 'Lucky number', key: 'l' },
  { label: 'N', title: 'World bosses', key: 'n' },
  { label: 'Y', title: 'New-player guide', key: 'y' },
  { label: 'i', title: 'Guide', key: '', event: 'hnmo-guide-open' },
  { label: 'O', title: 'Settings', key: 'o' },
  { label: 'EN/VN', title: 'Language', key: '', event: 'hnmo-language-toggle' },
  { label: 'Mute', title: 'Mute / Unmute sound', key: '', event: 'hnmo-sound-toggle' },
  { label: 'K', title: 'Community', key: 'k' },
  { label: 'Top', title: 'Top races', key: '', event: 'hnmo-top-races-open' },
  { label: 'Gift', title: 'Gift code', key: '', event: 'hnmo-gift-codes-open' },
  { label: 'Mil', title: 'Top-up milestones', key: '', event: 'hnmo-topup-milestones-open' },
  { label: 'Mar', title: 'Marriage', key: '', event: 'hnmo-marriage-open' },
  { label: 'Mkt', title: 'Item market', key: '', event: 'hnmo-market-open' },
  { label: 'Arn', title: 'Arena', key: '', event: 'hnmo-arena-open' },
  { label: 'Report a bug', title: 'Report a bug', key: '', event: 'hnmo-bug-report-open' },
  { label: 'Esc', title: 'Escrow contracts', key: '', event: 'hnmo-escrow-open' },
  { label: 'Jwl', title: 'Jewel bank', key: '', event: 'hnmo-jewel-bank-open' },
  { label: 'VIP', title: 'VIP', key: '', event: 'hnmo-vip-open' },
  { label: 'Pln', title: 'Season plan', key: '', event: 'hnmo-season-plan-open' },
  { label: 'Catch-up cap', title: 'Catch-up cap', key: '', event: 'hnmo-catchup-open' },
  { label: 'Event alerts', title: 'Event alerts', key: '', event: 'hnmo-event-alerts-open' },
  { label: 'Ex', title: 'Combining leftovers & exchange', key: '', event: 'hnmo-leftovers-open' },
  { label: 'Mnt', title: 'Mount chain collection', key: '', event: 'hnmo-mount-chain-open' },
  { label: 'Rnk', title: 'Player rankings', key: '', event: 'hnmo-ranking-open' },
  { label: '+', title: 'Add stats (bulk)', key: '', event: 'hnmo-add-stats-open' },
  { label: 'News', title: 'News', key: '', event: 'hnmo-news-open' },
  { label: 'Cam', title: 'Screenshot / share', key: '', event: 'hnmo-share-open' },
  { label: 'Box', title: 'Mailbox / Gift Box', key: '', event: 'hnmo-giftbox-open' },
];
const SKILL_KEYS = ['1', '2', '3', '4', '5'];
/** The second skill page (the modern HUD's 1/2 button): keys 6-0. */
const SKILL_KEYS_PAGE2 = ['6', '7', '8', '9', '0'];
const INSTALL_HINT_KEY = 'hnmo.installHintDismissed';
const POTION_KEYS = ['q', 'w', 'e', 'r'];

/** The buttons: a label and the key the desktop opens it with. */
const BUTTONS: { label: string; title: string; key: string }[] = [
  { label: 'I', title: 'Inventory', key: 'i' },
  { label: 'C', title: 'Character', key: 'c' },
  { label: 'P', title: 'Party', key: 'p' },
  { label: 'M', title: 'Move', key: 'm' },
  { label: 'Map', title: 'Mini map', key: 'Tab' },
  { label: 'Z', title: 'Auto play settings', key: 'z' },
  { label: 'Auto', title: 'Auto play on / off', key: 'Home' },
  { label: 'Opt', title: 'Settings', key: 'o' },
  { label: 'Chat', title: 'Chat', key: 'Enter' },
];

const CSS = `
#touchBar { position: fixed; right: max(8px, env(safe-area-inset-right, 0px)); top: 50%; transform: translateY(-50%); z-index: 25; display: none;
  flex-direction: column; gap: 6px; pointer-events: auto; }
#touchBar button { min-width: 44px; min-height: 44px; border: 0;
  background: rgba(12,11,9,.8); color: #f3e2bd; font: 600 14px system-ui, sans-serif; touch-action: manipulation; }
#touchBar button, #touchMore button { display: grid; place-items: center; }
#touchBar.shown { display: flex; }
#touchMore { position: fixed; right: calc(62px + env(safe-area-inset-right, 0px)); top: 50%; transform: translateY(-50%); z-index: 25; display: none; flex-direction: column; gap: 6px; max-height: calc(100vh - 24px); max-height: calc(100dvh - 24px); overflow-y: auto; overscroll-behavior: contain; }
#touchMore.open { display: flex; }
body.hnmo-no-cash-shop #touchMore [data-key="x"],
body.hnmo-no-vip #touchMore [data-event="hnmo-vip-open"],
body.hnmo-no-arena #touchMore [data-event="hnmo-arena-open"],
body.hnmo-no-market #touchMore [data-event="hnmo-market-open"],
body.hnmo-no-escrow #touchMore [data-event="hnmo-escrow-open"] { display: none !important; }
#touchMore button, #touchFight button { min-width: 44px; min-height: 44px; border: 0;
  background: rgba(12,11,9,.8); color: #f3e2bd; font: 600 14px system-ui, sans-serif; touch-action: manipulation; }
#touchFight { position: fixed; right: calc(64px + env(safe-area-inset-right, 0px)); bottom: calc(12vh + 8px + env(safe-area-inset-bottom, 0px)); z-index: 25; display: none; grid-template-columns: repeat(5, 40px); gap: 5px; align-items: end; }
#touchFight.shown { display: grid; }
#touchFight button { min-width: 40px; min-height: 40px; padding: 0; }
#touchFight .fight { grid-column: 4 / span 2; grid-row: 1 / span 2; width: 85px; height: 85px; font-size: 15px; display: grid; place-items: center; align-content: center; gap: 4px; }
#touchRotate { position: fixed; inset: 0; z-index: 95; box-sizing: border-box; width: 100%; height: 100%; max-width: none; max-height: none; margin: 0; border: 0;
  padding: 24px; display: none; align-items: center; justify-content: center; background: #0f0e0c; color: #f3e2bd; font: 600 18px system-ui, sans-serif; text-align: center; }
#touchRotate.shown { display: flex; }
#touchRotate .card { position: relative; display: grid; justify-items: center; gap: 16px; max-width: 300px; padding: 28px 22px; text-wrap: balance; }
#touchRotate button { all: unset; padding: 10px 18px; min-height: 44px; box-sizing: border-box; font-size: 15px; }
#touchRotate .sub { font-size: 13px; font-weight: 500; }
body[data-panel-open="true"] #touchMore,
body[data-panel-open="true"] #touchFight {
  opacity: 0 !important;
  visibility: hidden !important;
  pointer-events: none !important;
}
#touchInstall { position: fixed; left: 50%; bottom: 10px; transform: translateX(-50%); z-index: 90; display: flex; gap: 8px; align-items: center;
  max-width: calc(100vw - 24px); box-sizing: border-box;
  padding: 6px 8px 6px 12px; background: rgba(12,11,9,.94); color: #f3e2bd; font: 600 12px system-ui, sans-serif; }
#touchInstall.corner { left: auto; right: max(16px, env(safe-area-inset-right, 0px)); bottom: max(16px, env(safe-area-inset-bottom, 0px)); transform: none; }
@media (max-width: 980px) {
  #touchInstall.corner { top: max(10px, env(safe-area-inset-top, 0px)); bottom: auto; }
}
#touchInstall[hidden] { display: none; }
#touchInstall button { all: unset; cursor: pointer; padding: 4px 10px; }
body.hnmo-no-mu-helper #touchBar button[data-key="z"],
body.hnmo-no-mu-helper #touchBar button[data-key="Home"] { display: none; }
body.hnmo-no-cash-shop #touchMore button[data-key="x"],
body.hnmo-no-gens #touchMore button[data-key="b"],
body.hnmo-no-vip #touchMore button[data-event="hnmo-vip-open"],
body.hnmo-no-market #touchMore button[data-event="hnmo-market-open"],
body.hnmo-no-escrow #touchMore button[data-event="hnmo-escrow-open"],
body.hnmo-no-arena #touchMore button[data-event="hnmo-arena-open"],
body.hnmo-classic-realm #touchMore button[data-event="hnmo-jewel-bank-open"],
body.hnmo-classic-realm #touchMore button[data-event="hnmo-market-open"],
body.hnmo-classic-realm #touchMore button[data-event="hnmo-escrow-open"],
body.hnmo-classic-realm #touchMore button[data-event="hnmo-marriage-open"],
body.hnmo-classic-realm #touchMore button[data-event="hnmo-season-plan-open"],
body.hnmo-classic-realm #touchMore button[data-event="hnmo-leftovers-open"],
body.hnmo-classic-realm #touchMore button[data-event="hnmo-mount-chain-open"] { display: none; }
`;

const key = (name: string) => window.dispatchEvent(new KeyboardEvent('keydown', { key: name, code: /^[0-9]$/.test(name) ? `Digit${name}` : name.length === 1 ? `Key${name.toUpperCase()}` : name, bubbles: true }));

function button(label: string, title: string, run: () => void, className = '', icon?: TouchIcon): HTMLButtonElement {
  const element = document.createElement('button');
  element.type = 'button';
  element.textContent = label;
  element.title = title;
  if (icon) element.replaceChildren(touchIcon(icon));
  if (icon) element.setAttribute('aria-label', title);
  if (className) element.className = className;
  element.addEventListener('pointerdown', (event) => event.stopPropagation());
  element.addEventListener('click', (event) => { event.stopPropagation(); run(); });
  return element;
}

/** Full screen and, where the browser allows it, landscape. */
function fullScreenLandscape(): void {
  const done = () => { (screen.orientation as ScreenOrientation & { lock?: (o: string) => Promise<void> }).lock?.('landscape').catch(() => undefined); };
  if (activeFullscreenElement()) { done(); return; }
  void enterFullscreen().then((entered) => { if (entered) done(); });
}

/**
 * A phone held upright. The screen is measured, not the page: a keyboard makes the page low, and a computer's window
 * may be higher than wide. Tablets have room for the game upright.
 */
export function isUprightPhone(): boolean {
  if (!isTouchPhone()) return false;
  const type = window.screen.orientation?.type;
  if (type) return type.startsWith('portrait');
  // Older iPhones: the screen's sides never change there, the angle does.
  const angle = (window as Window & { orientation?: number }).orientation;
  return typeof angle === 'number' ? angle % 180 === 0 : window.screen.height > window.screen.width;
}

/** Its first pointer is a finger, and its screen's short side is a phone's. */
export function isTouchPhone(): boolean {
  return (window.matchMedia?.('(pointer: coarse)').matches ?? false) && Math.min(window.screen?.width ?? 0, window.screen?.height ?? 0) <= 600;
}

/** The first tap in the game (a server, a character) also makes it full screen and sideways, where the browser can. */
function landscapeFromFirstTap(): void {
  const first = (event: MouseEvent) => {
    // The developers' login form isn't the game yet.
    if ((event as PointerEvent).pointerType !== 'touch' || !isTouchPhone() || document.body.classList.contains('dev-login')) return;
    window.removeEventListener('click', first, true);
    fullScreenLandscape();
  };
  window.addEventListener('click', first, true);
}

function isVietnameseLanguage(): boolean {
  if (currentLanguage() === 'vi') return true;
  if (typeof document !== 'undefined' && document.documentElement?.lang === 'vi') return true;
  try { return localStorage.getItem('hnmo.language') === 'vi'; } catch { return false; }
}

function isInstallBlockedEnvironment(): boolean {
  let dismissed = false;
  try { dismissed = localStorage.getItem(INSTALL_HINT_KEY) === '1'; } catch { /* not remembered */ }
  if (dismissed) return true;
  if (window.matchMedia?.('(display-mode: fullscreen), (display-mode: standalone)').matches) return true;
  return typeof navigator !== 'undefined' && (navigator as Navigator & { standalone?: boolean }).standalone === true;
}

/** True when the player has reached the lobby and no loading bar, error banner, modal dialog, or world HUD is active. */
export function canShowInstallHint(doc: Document = document): boolean {
  const body = doc.body;
  if (!body) return false;
  const cls = body.classList;
  if (
    cls.contains('stage-pending')
    || cls.contains('loading-bar')
    || cls.contains('stage-dialog')
    || cls.contains('ready')
    || cls.contains('in-world')
    || cls.contains('hnmo-offline')
    || body.getAttribute('data-panel-open') === 'true'
  ) {
    return false;
  }
  const hud = doc.getElementById('hud');
  if (hud && !hud.hidden) return false;
  if (doc.getElementById('webgl-unavailable') || doc.getElementById('webgl-context-lost')) return false;
  if (doc.querySelector('.loading-screen, .reconnect-dialog, .confirm-dialog, .game-dialog')) return false;

  if (cls.contains('stage-world')) return true;

  const servers = doc.getElementById('servers');
  const characters = doc.getElementById('characters');
  const inPlainLobby = Boolean((servers && !servers.hidden) || (characters && !characters.hidden));
  if (!inPlainLobby) return false;
  const loading = doc.getElementById('loading');
  return !loading || loading.hidden || loading.style.display === 'none' || loading.style.opacity === '0';
}

/** "Add to home screen": captures the install prompt early, but waits to show until the player is in the lobby. */
function installHint(): void {
  if (isInstallBlockedEnvironment()) return;
  type PromptEvent = Event & { prompt?: () => Promise<void> };
  let deferredPrompt: PromptEvent | null = null;
  let hint: HTMLDivElement | null = null;
  let label: HTMLSpanElement | null = null;
  let installBtn: HTMLButtonElement | null = null;
  let closeBtn: HTMLButtonElement | null = null;
  let disposed = false;

  const updateTexts = () => {
    if (!label || !installBtn || !closeBtn) return;
    const vi = isVietnameseLanguage();
    label.textContent = vi ? 'Cài HNMO lên màn hình chính' : 'Put HNMO on your home screen';
    installBtn.textContent = vi ? 'Cài' : 'Install';
    installBtn.title = vi ? 'Cài đặt' : 'Install';
    closeBtn.textContent = vi ? 'Đóng' : 'Close';
    closeBtn.title = vi ? 'Đóng' : 'Close';
  };

  const unmount = () => {
    hint?.remove();
    hint = null;
  };

  const dismiss = () => {
    deferredPrompt = null;
    disposed = true;
    unmount();
    observer?.disconnect();
    unsubLang();
    window.removeEventListener(LOBBY_STATE_EVENT, sync);
    try { localStorage.setItem(INSTALL_HINT_KEY, '1'); } catch { /* not remembered */ }
  };

  const sync = () => {
    if (disposed || !deferredPrompt || isInstallBlockedEnvironment()) {
      unmount();
      return;
    }
    if (!canShowInstallHint(document)) {
      unmount();
      return;
    }
    if (!hint) {
      hint = document.createElement('div');
      hint.id = 'touchInstall';
      hint.dataset.noI18n = '';
      label = document.createElement('span');
      installBtn = button('', 'Install', () => {
        const prompt = deferredPrompt;
        dismiss();
        void prompt?.prompt?.().catch(() => undefined);
      });
      closeBtn = button('', 'Close', dismiss);
      hint.append(label, installBtn, closeBtn);
    }
    updateTexts();
    const hasQuickPlay = Boolean(document.body.classList.contains('stage-world') && document.querySelector('#servers:not([hidden]) #quickPlay'));
    hint.classList.toggle('corner', hasQuickPlay);
    if (!hint.isConnected) document.body.append(hint);
  };

  const observer = typeof MutationObserver === 'function'
    ? new MutationObserver(sync)
    : null;
  if (observer) {
    observer.observe(document.body, { attributes: true, attributeFilter: ['class', 'data-panel-open'], childList: true });
    for (const id of ['loading', 'servers', 'characters', 'hud'] as const) {
      const el = document.getElementById(id);
      if (el) observer.observe(el, { attributes: true, attributeFilter: ['hidden', 'style'], childList: true });
    }
  }
  const unsubLang = onLanguageChange(() => updateTexts());
  window.addEventListener(LOBBY_STATE_EVENT, sync);
  window.addEventListener('appinstalled', () => {
    deferredPrompt = null;
    disposed = true;
    unmount();
    observer?.disconnect();
    unsubLang();
    window.removeEventListener(LOBBY_STATE_EVENT, sync);
  }, { once: true });
  window.addEventListener('beforeinstallprompt', (event) => {
    if (disposed || isInstallBlockedEnvironment()) return;
    event.preventDefault();
    deferredPrompt = event as PromptEvent;
    sync();
  });
}

export function installTouchControls(actions: TouchActions): HTMLElement {
  const { canvas } = actions;
  canvas.style.touchAction = 'none';
  const style = document.createElement('style');
  style.textContent = CSS;
  document.head.append(style);
  ensureTouchArt();
  const bar = document.createElement('div');
  bar.id = 'touchBar';
  for (const button of BUTTONS) {
    const element = document.createElement('button');
    element.type = 'button';
    const icon = windowIcon(button);
    if (icon) element.append(touchIcon(icon));
    else element.textContent = button.label;
    element.title = button.title;
    if (icon) element.setAttribute('aria-label', button.title);
    element.dataset.key = button.key;
    element.addEventListener('pointerdown', (event) => event.stopPropagation());
    element.addEventListener('click', (event) => {
      event.stopPropagation();
      window.dispatchEvent(new KeyboardEvent('keydown', { key: button.key, bubbles: true }));
    });
    bar.append(element);
  }
  // The "more" button and its windows; full screen.
  const more = document.createElement('div');
  more.id = 'touchMore';
  for (const entry of MORE) {
    const element = button(entry.label, entry.title, () => { more.classList.remove('open'); if (entry.event) window.dispatchEvent(new Event(entry.event)); else key(entry.key); }, '', windowIcon(entry));
    if (entry.key) element.dataset.key = entry.key;
    if (entry.event) element.dataset.event = entry.event;
    more.append(element);
  }
  // Item names on the ground (the desktop's held Alt): a toggle on a touch screen.
  let names = false;
  const namesButton = button('Alt', 'Item names on the ground (Alt)', () => {
    names = !names;
    namesButton.classList.toggle('on', names);
    window.dispatchEvent(new KeyboardEvent(names ? 'keydown' : 'keyup', { key: 'Alt', bubbles: true }));
  }, 'names');
  namesButton.dataset.noI18n = ''; // the name of the key
  // The menu button opens the list; the modern HUD (mobileHud.ts) shows it in its menu sheet.
  const moreButton = button('Menu', 'More', () => {
    more.classList.toggle('open');
    window.dispatchEvent(new CustomEvent('hnmo-touch-more', { detail: { open: more.classList.contains('open') } }));
  }, 'more');
  moreButton.dataset.noI18n = ''; // the same word in both languages
  bar.append(namesButton, moreButton, button('', 'Full screen', fullScreenLandscape, 'full', 'maximize'));
  // The fight button, the skill keys and the potion keys.
  const fight = document.createElement('div');
  fight.id = 'touchFight';
  // The skill buttons follow the skill page (keys 1-5, or 6-0 from the modern HUD's 1/2 button).
  // Long-press on a skill or potion button opens its assignment picker.
  const wireLongPress = (el: HTMLButtonElement, onHold: () => void) => {
    let timer = 0;
    let held = false;
    const clear = () => { if (timer) { window.clearTimeout(timer); timer = 0; } };
    el.addEventListener('pointerdown', (e) => {
      if (e.button !== 0 && e.pointerType === 'mouse') return;
      held = false;
      clear();
      timer = window.setTimeout(() => {
        timer = 0;
        held = true;
        onHold();
      }, LONG_PRESS_MS);
    });
    el.addEventListener('pointerup', clear);
    el.addEventListener('pointercancel', clear);
    el.addEventListener('pointerleave', clear);
    el.addEventListener('click', (e) => {
      // An empty place, and every place while the player sets them (mobileHud.ts), is filled by a tap.
      const body = document.body.classList;
      const fill = !held && body.contains('hnmo-modern-hud') && (el.classList.contains('mh-empty') || body.contains('hnmo-assigning'));
      if (held || fill) {
        held = false;
        e.preventDefault();
        e.stopImmediatePropagation();
      }
      if (fill) onHold();
    }, true);
  };
  let skillKeys = SKILL_KEYS;
  const makeFightChild = (tag: string, cls: string, txt = '') => {
    const span = document.createElement(tag);
    span.className = cls;
    if (txt) span.textContent = txt;
    return span;
  };
  const skillButtons = SKILL_KEYS.map((name, slot) => {
    const el = button('', `Skill ${name} (hold to assign)`, () => key(skillKeys[slot]));
    el.append(makeFightChild('span', 'tc-key', name));
    wireLongPress(el, () => window.dispatchEvent(new CustomEvent('hnmo-assign-skill', { detail: { slot, key: skillKeys[slot], anchor: el } })));
    return el;
  });
  fight.append(...skillButtons);
  window.addEventListener('hnmo-skill-page', (event) => {
    skillKeys = (event as CustomEvent<{ page: number }>).detail?.page === 1 ? SKILL_KEYS_PAGE2 : SKILL_KEYS;
    skillButtons.forEach((b, slot) => {
      const keyEl = b.querySelector<HTMLElement>('.tc-key');
      if (keyEl) keyEl.textContent = skillKeys[slot];
      else b.textContent = skillKeys[slot];
      b.title = `Skill ${skillKeys[slot]} (hold to assign)`;
    });
  });
  POTION_KEYS.forEach((name, slot) => {
    const el = button('', `Potion ${name.toUpperCase()} (hold to assign)`, () => key(name), 'potion');
    el.append(makeFightChild('span', 'tc-key', name.toUpperCase()));
    wireLongPress(el, () => window.dispatchEvent(new CustomEvent('hnmo-assign-potion', { detail: { slot, key: name.toUpperCase(), anchor: el } })));
    fight.append(el);
  });
  const fightBtn = button('', 'Fight the nearest monster', () => { actions.fight(); }, 'fight');
  fightBtn.append(makeFightChild('span', 'tc-fight-label', 'ATK'));
  fight.append(fightBtn);
  // A phone held upright: only this screen. A modal dialog, so nothing behind it can be touched; the game goes on.
  const rotate = document.createElement('dialog');
  rotate.id = 'touchRotate';
  const text = document.createElement('div');
  text.id = 'touchRotateText';
  rotate.setAttribute('aria-labelledby', text.id);
  const sub = document.createElement('div');
  sub.className = 'sub';
  const turnButton = button('', 'Full screen', fullScreenLandscape);
  const vi = document.documentElement.lang === 'vi' || (() => { try { return localStorage.getItem('hnmo.language') === 'vi'; } catch { return false; } })();
  text.textContent = vi ? 'Xoay ngang điện thoại để chơi' : 'Turn your phone sideways to play';
  sub.textContent = vi ? 'Nhân vật của bạn vẫn đang trong game.' : 'Your character stays in the game.';
  turnButton.textContent = vi ? 'Vào toàn màn hình' : 'Enter full screen';
  // An iPhone has no full screen for a page: the button would do nothing there.
  turnButton.hidden = !isFullscreenSupported();
  const card = document.createElement('div');
  card.className = 'card';
  card.append(text, sub, turnButton);
  rotate.append(card);
  rotate.addEventListener('cancel', (event) => event.preventDefault()); // only turning the phone closes it
  const portrait = () => {
    const upright = isUprightPhone();
    if (rotate.classList.contains('shown') === upright) return;
    rotate.classList.toggle('shown', upright);
    if (upright) { sub.hidden = !document.body.classList.contains('in-world'); rotate.showModal?.(); }
    else rotate.close?.();
  };
  document.body.append(bar, more, fight, rotate);
  installHint();
  landscapeFromFirstTap();
  window.addEventListener('resize', portrait);
  window.addEventListener('orientationchange', portrait);
  window.matchMedia?.('(orientation: portrait)')?.addEventListener?.('change', portrait);
  window.screen?.orientation?.addEventListener?.('change', portrait);
  portrait();
  // Shown on touch screens, and from the first touch anywhere on screen (unless locked to Mouse & keyboard).
  let hudMode: 'auto' | 'modern' | 'classic' = 'auto';
  let touchSeen = window.matchMedia?.('(pointer: coarse)').matches ?? false;
  const show = () => {
    if (hudMode === 'classic') return;
    const first = !bar.classList.contains('shown');
    bar.classList.add('shown');
    fight.classList.add('shown');
    if (first) (actions as TouchActions & { onShow?: () => void }).onShow?.();
  };
  const hide = () => {
    bar.classList.remove('shown');
    fight.classList.remove('shown');
    more.classList.remove('open');
  };
  window.addEventListener('hnmo-hud-mode', (event) => {
    const mode = (event as CustomEvent<{ mode?: 'auto' | 'modern' | 'classic' }>).detail?.mode;
    if (!mode) return;
    hudMode = mode;
    if (mode === 'classic') hide();
    else if (mode === 'modern' || touchSeen) show();
  });
  window.addEventListener('pointerdown', (event) => {
    if (event.pointerType !== 'touch') return;
    touchSeen = true;
    if (hudMode !== 'classic') show();
  }, { capture: true, passive: true });
  if (touchSeen) show();

  const fingers = new Map<number, { x: number; y: number }>();
  let press: { id: number; x: number; y: number; timer: number } | null = null;
  let pinch: { distance: number; midX: number } | null = null;

  const cancelPress = () => { if (press) { window.clearTimeout(press.timer); press = null; } };
  const twoFingers = () => {
    const [a, b] = [...fingers.values()];
    return { distance: Math.hypot(a.x - b.x, a.y - b.y), midX: (a.x + b.x) / 2 };
  };

  canvas.addEventListener('pointerdown', (event) => {
    if (event.pointerType !== 'touch') return;
    show();
    fingers.set(event.pointerId, { x: event.clientX, y: event.clientY });
    if (fingers.size === 1) {
      const id = event.pointerId, x = event.clientX, y = event.clientY;
      press = { id, x, y, timer: window.setTimeout(() => { press = null; actions.cast(x, y); }, LONG_PRESS_MS) };
    } else {
      cancelPress();
      if (fingers.size === 2) pinch = twoFingers();
    }
  });
  window.addEventListener('pointermove', (event) => {
    if (event.pointerType !== 'touch' || !fingers.has(event.pointerId)) return;
    fingers.set(event.pointerId, { x: event.clientX, y: event.clientY });
    if (press && press.id === event.pointerId && Math.hypot(event.clientX - press.x, event.clientY - press.y) > PRESS_SLOP) cancelPress();
    if (pinch && fingers.size === 2) {
      const now = twoFingers();
      if (now.distance > 0 && pinch.distance > 0) actions.zoom(pinch.distance / now.distance);
      actions.rotate(now.midX - pinch.midX);
      pinch = now;
    }
  });
  const lift = (event: PointerEvent) => {
    if (event.pointerType !== 'touch') return;
    fingers.delete(event.pointerId);
    if (press?.id === event.pointerId) cancelPress();
    if (fingers.size < 2) pinch = null;
  };
  window.addEventListener('pointerup', lift);
  window.addEventListener('pointercancel', lift);
  return bar;
}
