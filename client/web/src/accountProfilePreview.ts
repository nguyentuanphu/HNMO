import { gameName, loadGameName } from './gameName.js';
import { itemExplorer, eventLog, equipmentComparison, adventureJournal, supportReport, returnSummary, expiryReminders, globalSearch, sessionPreview, densityControl } from './accountHubTools.js';
import { portalCopy, type PortalWord } from './accountPortalCopy.js';
import { portalThemes, portalTheme, type PortalTheme } from './accountPortalThemes.js';
// Fictional review only: no account, authentication or payment API is called.
type Language = 'en' | 'vi';
type View = 'gallery' | 'admin' | 'portal' | 'profile' | 'game';
const sections = ['home', 'characters', 'items', 'wallet', 'activity', 'journal', 'compare', 'security', 'rewards', 'support'] as const;
type Section = typeof sections[number];
const icons: Record<Section, string> = { home: '◈', characters: '♜', items: '▣', wallet: '◇', activity: '≋', journal: '✧', compare: '⚔', security: '⌾', rewards: '✉', support: '?' };
const params = new URLSearchParams(location.search);
let language: Language = params.get('lang') === 'en' ? 'en' : 'vi';
let view: View = (['admin', 'portal', 'profile', 'game'] as const).find(value => value === params.get('view')) ?? 'gallery';
let savedHostTheme: string | null = null;
let signedIn = false;
try { savedHostTheme = localStorage.getItem('hnmo.preview.hostTheme'); signedIn = sessionStorage.getItem('hnmo.preview.session') === 'example'; } catch { /* Optional demo state. */ }
let theme = portalTheme(params.get('theme') ?? savedHostTheme);
let section: Section = 'home';
const root = document.getElementById('profilePreview');
if (!(root instanceof HTMLElement)) throw new Error('Missing preview root');
const host: HTMLElement = root;
const t = (key: PortalWord): string => portalCopy[key][language === 'vi' ? 1 : 0];
const pair = (value: readonly [string, string]): string => value[language === 'vi' ? 1 : 0];
function node(tag: string, label = '', className = ''): HTMLElement { const el = document.createElement(tag); el.textContent = label; el.className = className; return el; }
function button(label: string, action: () => void, className = ''): HTMLButtonElement { const el = document.createElement('button'); el.type = 'button'; el.textContent = label; el.title = label; el.className = className; el.addEventListener('click', action); return el; }
function link(label: string, next: View, value: PortalTheme = theme): HTMLAnchorElement { const el = document.createElement('a'); el.textContent = label; el.title = label; el.className = 'portal-button'; el.href = `?view=${next}&theme=${value.id}&lang=${language}`; return el; }
function go(next: Section): void { section = next; view = 'profile'; render(); document.querySelector<HTMLElement>('.preview-main')?.focus({ preventScroll: true }); }
function changeView(next: View): void { view = next; render(); window.scrollTo({ top: 0 }); }
function card(title: PortalWord, ...children: HTMLElement[]): HTMLElement { const el = node('section', '', 'preview-card'); el.append(node('h3', t(title)), ...children); return el; }
function image(value: PortalTheme, decorative = false): HTMLImageElement { const el = document.createElement('img'); el.src = `/images/portal-themes/${value.id}.webp`; el.alt = decorative ? '' : pair(value.subtitle); el.width = 1440; el.height = 960; return el; }
function branded<T extends HTMLElement>(el: T): T { el.dataset.gameName = '{game}'; if (el instanceof HTMLButtonElement) el.title = t('portal'); return el; }
function header(): HTMLElement {
  const el = node('header', '', 'portal-header'); el.append(branded(button(gameName(), () => changeView('portal'), 'preview-brand')));
  const nav = node('nav', '', 'portal-actions'); nav.setAttribute('aria-label', t('portal')); nav.append(button(t('play'), () => changeView(signedIn ? 'game' : 'portal'), 'primary'), button(t('account'), () => changeView(signedIn || view === 'profile' ? 'profile' : 'portal')));
  const languages = node('div', '', 'portal-languages');
  for (const lang of ['vi', 'en'] as const) { const control = button(lang === 'vi' ? 'VI' : 'EN', () => { language = lang; render(); }); control.setAttribute('aria-label', lang === 'vi' ? 'Tiếng Việt' : 'English'); control.setAttribute('aria-pressed', String(language === lang)); languages.append(control); }
  el.append(nav, languages); return el;
}
function footer(): HTMLElement { const el = node('footer', '', 'portal-footer'); el.append(node('span', t('preview')), link(t('gallery'), 'gallery'), node('span', t('sydney'))); return el; }
function gallery(admin = false): HTMLElement {
  const el = node('div', '', 'theme-gallery'); const title = node('header', '', 'gallery-heading'); title.append(branded(node('p', gameName(), 'preview-brand')), node('p', t('preview'), 'eyebrow'), node('h1', t(admin ? 'admin' : 'galleryTitle')), node('p', t(admin ? 'adminNote' : 'galleryNote'))); el.append(title);
  const cards = node('div', '', 'theme-collection');
  for (const value of portalThemes) { const item = node('article', '', 'theme-tile'); item.dataset.theme = value.id; item.append(image(value)); const body = node('div', '', 'theme-tile-body'); body.append(node('p', pair(value.subtitle), 'eyebrow'), node('h2', pair(value.title)), node('p', pair(value.detail)));
    if (admin) { const choose = button(pair(value.title), () => { theme = value; render(); }, 'theme-select'); choose.setAttribute('aria-pressed', String(theme.id === value.id)); body.append(choose); }
    else { const actions = node('div', '', 'tile-actions'); actions.append(link(t('portalPreview'), 'portal', value), link(t('profilePreview'), 'profile', value)); body.append(actions); } item.append(body); cards.append(item); }
  el.append(cards);
  if (admin) { const status = node('p'); status.setAttribute('role', 'status'); el.append(node('p', `${t('selected')}: ${pair(theme.title)}`), button(t('saveTheme'), () => { try { localStorage.setItem('hnmo.preview.hostTheme', theme.id); } catch { /* Demo can run without storage. */ } status.textContent = t('saved'); }, 'primary'), status, link(t('portalPreview'), 'portal'), link(t('profilePreview'), 'profile')); }
  else el.append(link(t('chooseHost'), 'admin')); return el;
}
function gate(): HTMLElement {
  const el = node('section', '', 'login-gate'); el.append(branded(node('p', gameName(), 'eyebrow')), node('h2', t(signedIn ? 'signedIn' : 'signIn')), node('p', t(signedIn ? 'sessionReady' : 'loginNote')));
  if (signedIn) el.append(button(t('continueGame'), () => changeView('game'), 'primary'), button(t('account'), () => changeView('profile')), button(t('logout'), () => { signedIn = false; try { sessionStorage.removeItem('hnmo.preview.session'); } catch { /* No credentials. */ } render(); }));
  else { for (const key of ['loginName', 'password'] as const) { const label = document.createElement('label'); label.append(node('span', t(key))); const input = document.createElement('input'); input.disabled = true; input.type = key === 'password' ? 'password' : 'text'; input.placeholder = key === 'password' ? '••••••••' : 'Explorer'; label.append(input); el.append(label); }
    el.append(button(t('sampleLogin'), () => { signedIn = true; try { sessionStorage.setItem('hnmo.preview.session', 'example'); } catch { /* No real credentials. */ } changeView('profile'); }, 'primary'), node('small', t('sampleHint'))); } return el;
}
function portal(): HTMLElement {
  const el = node('div', '', 'portal-entrance'); const hero = node('section', '', 'portal-hero'); hero.append(image(theme, true)); const words = node('div', '', 'portal-hero-copy'); words.append(node('p', pair(theme.title), 'eyebrow'), node('h1', pair(theme.headline)), node('p', pair(theme.subtitle))); hero.append(words); el.append(hero, gate());
  const worlds = card('worlds', node('p', t('worldNote'), 'muted')); const list = node('div', '', 'world-cards'); for (const key of ['classic', 'seasonNine'] as const) { const world = node('div', '', 'world-card'); world.append(node('span', '✦', 'world-emblem'), node('strong', t(key)), node('small', t('worldNote'))); list.append(world); } worlds.append(list);
  el.append(worlds, card('news', node('h4', t('newsTitle')), node('p', t('newsNote')), button(t('guide'), () => { if (signedIn) go('rewards'); else document.querySelector<HTMLElement>('.login-gate')?.scrollIntoView({ behavior: window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth' }); }))); return el;
}
function characters(): HTMLElement { const result = card('yourCharacters'); const list = node('div', '', 'character-cards'); for (const [name, kind, stats, mark] of [['Explorer', 'knight', '300 / 12', '⚔'], ['Starlight', 'mage', '210 / 3', '✧']] as const) { const item = node('article', '', 'character-card'); item.append(node('span', mark, 'character-sigil'), node('h4', name), node('p', t(kind)), node('p', `${t('level')}: ${stats}`), node('small', t('offline'))); list.append(item); } result.append(list); return result; }
function wallet(): HTMLElement { const el = node('div', '', 'preview-content'); const grid = node('div', '', 'preview-grid'); const pay = button(t('topup'), () => {}, 'primary'); pay.disabled = true; pay.title = t('noPayment'); const vip = button(t('vipPlans'), () => {}); vip.disabled = true; vip.title = t('noPayment'); grid.append(card('balances', node('strong', '2,400 WCoinC', 'preview-big'), node('p', '120 WCoinP · 650 GoblinPoints'), pay), card('vipPlans', node('p', t('vip')), vip)); el.append(node('h2', t('wallet')), node('p', t('noPayment')), grid, card('receipt', node('p', t('exampleReceipt')), node('p', t('credit')))); return el; }
function overview(): HTMLElement { const el = node('div', '', 'preview-content'); const banner = node('section', '', 'profile-banner'); banner.append(image(theme, true)); const words = node('div'); words.append(node('p', 'Explorer · S6.3 / S9', 'eyebrow'), node('h1', t('overview')), node('p', t('summary'))); banner.append(words); el.append(banner);
  const grid = node('div', '', 'preview-grid'); grid.append(card('attention', button(t('vip'), () => go('wallet')), button(t('gifts'), () => go('rewards'))), card('protection', node('p', `✓ ${t('pin')}`), node('p', t('email')), button(t('security'), () => go('security'))), card('balances', node('strong', '2,400', 'preview-big'), node('p', 'WCoinC · 120 WCoinP'), button(t('wallet'), () => go('wallet')))); el.append(grid, characters(), returnSummary(language), expiryReminders(language, go)); return el; }
function content(): HTMLElement { switch (section) { case 'home': return overview(); case 'characters': return characters(); case 'items': return itemExplorer(language); case 'wallet': return wallet(); case 'activity': return eventLog(language); case 'journal': return adventureJournal(language); case 'compare': return equipmentComparison(language); case 'support': return supportReport(language); case 'security': return card('security', node('p', t('safetyNote')), sessionPreview(language), densityControl(language)); case 'rewards': return card('rewards', node('p', t('rewardsNote')), node('p', t('gifts'))); } }
function navButton(key: Section, compact = false): HTMLButtonElement { const control = button('', () => go(key)); control.setAttribute('aria-label', t(key)); control.title = t(key); control.dataset.section = key; const icon = node('span', icons[key], 'nav-icon'); icon.setAttribute('aria-hidden', 'true'); const compactKey: PortalWord = key === 'home' ? 'mobileHome' : key === 'characters' ? 'mobileCharacters' : key === 'items' ? 'mobileItems' : 'mobileWallet'; control.append(icon, node('span', t(compact ? compactKey : key))); if (key === section) control.setAttribute('aria-current', 'page'); return control; }
function moreMenu(opener: HTMLButtonElement): void { const dialog = document.createElement('dialog'); dialog.className = 'account-more'; dialog.setAttribute('aria-label', t('menu')); const close = button(t('close'), () => dialog.close()); const heading = node('div', '', 'sheet-heading'); heading.append(node('h2', t('menu')), close); dialog.append(heading); const grid = node('nav', '', 'more-grid'); for (const key of sections) { const control = navButton(key); control.addEventListener('click', () => dialog.remove(), { once: true }); grid.append(control); } dialog.append(grid); dialog.addEventListener('close', () => { dialog.remove(); opener.focus(); }); dialog.addEventListener('click', event => { if (event.target === dialog) dialog.close(); }); host.append(dialog); dialog.showModal(); close.focus(); }
function profile(): HTMLElement { const el = node('div', '', 'preview-shell'); const nav = node('nav', '', 'preview-sidebar'); nav.setAttribute('aria-label', t('menu')); const identity = node('div', '', 'sidebar-identity'); identity.append(node('span', '⚔', 'identity-sigil'), node('strong', 'Explorer'), node('small', pair(theme.title))); nav.append(identity); for (const key of sections) nav.append(navButton(key)); const main = node('div', '', 'preview-main'); main.tabIndex = -1; main.append(node('p', t('preview'), 'profile-status'), globalSearch(language, go), content()); const mobile = node('nav', '', 'mobile-account-nav'); mobile.setAttribute('aria-label', t('menu')); for (const key of ['home', 'characters', 'items', 'wallet'] as const) mobile.append(navButton(key, true)); const more = button('', () => moreMenu(more)); more.setAttribute('aria-label', t('more')); more.title = t('more'); more.append(node('span', '☰', 'nav-icon'), node('span', t('more'))); mobile.append(more); el.append(nav, main, mobile); return el; }
function game(): HTMLElement { const el = node('div', '', 'game-selection'); const banner = node('section', '', 'profile-banner'); banner.append(image(theme, true), node('h1', t('selectCharacter'))); el.append(banner, node('p', t('gameSample')), characters(), button(t('backProfile'), () => go('home'), 'primary')); return el; }
function render(): void { document.documentElement.lang = language; document.body.dataset.previewTheme = theme.id; document.body.dataset.view = view; host.replaceChildren(header(), view === 'gallery' || view === 'admin' ? gallery(view === 'admin') : view === 'portal' ? portal() : view === 'game' ? game() : profile(), footer()); }
// The shared loader updates data-game-name nodes in place, preserving dialogs and user input.
render(); void loadGameName();
