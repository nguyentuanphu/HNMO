// The game's language: English (the default) or Vietnamese. The interface texts are the desktop's own
// English texts; each other language (public/data/lang/<code>.json, listed in index.json) maps them to
// its own: Vietnamese from a Vietnamese client's texts (tools/lang/build-vi.py), the others from the
// desktop's translation files (tools/lang/build-from-resx.py).
// Instead of touching every window, the page's text is translated where it appears: each text node
// and the title / placeholder / aria-label attributes whose whole text is a known English text, or
// one with numbers and names in it ("Level: %d"), are shown in Vietnamese. Players' chat and names
// are left alone. Switching back to English puts the original texts back.

import { gameName } from './gameName.js';

/** A language code of public/data/lang/index.json: 'en' (the game's own texts), 'vi', 'de', 'zh-TW', … */
export type Language = string;

export interface LanguageInfo { code: Language; name: string }

const STORAGE_KEY = 'hnmo.language';
const ATTRIBUTES = ['title', 'placeholder', 'aria-label', 'data-hint'] as const;
/** Preserve player content, configured names, and literal key/code labels. */
const SKIP = '#chatLog, #chatInput, input, textarea, kbd, code, pre, script, style, [data-no-i18n], [data-game-name]';
const MAX_CACHE = 8000;
const MAX_TRANSLATED_TEXT_LENGTH = 4000;

interface LanguageFile { texts: Record<string, string> }
interface Pattern { regex: RegExp; template: string }

let language: Language = 'en';
let texts = new Map<string, string>();
let patterns: Pattern[] = [];
const cache = new Map<string, string | null>();
/** The English original of each translated text node and attribute, to switch back. */
const originalText = new WeakMap<Text, string>();
const originalAttributes = new WeakMap<Element, Map<string, string>>();
let observer: MutationObserver | null = null;
let busy = false;
const listeners = new Set<(language: Language) => void>();
/** Texts of the game's own data files, by language and by the trimmed English; they win over the dictionary. */
const dataTexts = new Map<Language, Map<string, string>>();

const FORMAT = /%(?:I64d|lld|[-+ #0]*\d*(?:\.\d+)?[dsfuxXlc])/g;
/** Stands for "%%", a percent sign in a text with values, which a window shows as "%". */
const PERCENT = '\u0001';

export function currentLanguage(): Language {
  return language;
}

export function onLanguageChange(listener: (language: Language) => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

/** The Vietnamese of an English text (whole text, or one with values in it); null when unknown. */
export function translate(english: string): string | null {
  if (language === 'en') return null;
  const key = english.trim();
  if (!key || key.length > MAX_TRANSLATED_TEXT_LENGTH || !/[A-Za-z]/.test(key)) return null;
  const cached = cache.get(key);
  if (cached !== undefined) return cached;
  let result = dataTexts.get(language)?.get(key) ?? texts.get(key) ?? null;
  if (result === null) {
    for (const { regex, template } of patterns) {
      const match = regex.exec(key);
      if (!match) continue;
      let index = 1;
      result = template.replace(FORMAT, () => match[index++] ?? '').replaceAll(PERCENT, '%');
      break;
    }
  }
  if (result !== null) {
    result = result.replaceAll('{game}', gameName());
    // Keep the spaces around the text as they were (layout depends on them).
    const lead = english.match(/^\s*/)![0], trail = english.match(/\s*$/)![0];
    result = lead + result + trail;
  }
  if (cache.size > MAX_CACHE) cache.clear();
  cache.set(key, result);
  return result;
}

/** The text in the player's language, or as it is. For a text which is cut into lines: a line alone has no translation. */
export function localText(english: string): string {
  return translate(english) ?? english;
}

/** Adds the texts of a game data file which the desktop client reads too (Data/Local/QuestWords_vi.json). */
export function addDataTexts(code: Language, entries: Record<string, string>): void {
  const known = dataTexts.get(code) ?? new Map<string, string>();
  for (const [english, translated] of Object.entries(entries)) known.set(english.trim(), translated.trim());
  dataTexts.set(code, known);
  cache.clear();
}

function escapeRegex(text: string): string {
  return text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

function buildPatterns(entries: Record<string, string>): Pattern[] {
  const list: Pattern[] = [];
  for (const [english, vietnamese] of Object.entries(entries)) {
    const parts = english.replaceAll('%%', PERCENT).split(FORMAT);
    if (parts.length < 2 && !english.includes('%%')) continue;
    const literal = parts.join('').replace(/\W/g, '');
    if (literal.length < 3) continue; // "%d", "%s %s": too general to recognise
    const source = parts.map(escapeRegex).join('(.+?)').replaceAll(PERCENT, '%');
    list.push({ regex: new RegExp(`^${source}$`), template: vietnamese.replaceAll('%%', PERCENT) });
  }
  // Longer texts first, so "Level: %d (%d)" wins over "Level: %d".
  return list.sort((a, b) => b.regex.source.length - a.regex.source.length);
}

function skipped(node: Node): boolean {
  const element = node instanceof Element ? node : node.parentElement;
  return !element || element.closest(SKIP) !== null;
}

function translateTextNode(node: Text): void {
  if (skipped(node)) return;
  const english = originalText.get(node) ?? node.data;
  if (language === 'en') {
    if (node.data !== english) node.data = english;
    originalText.delete(node); // back in English: what the window writes from now on is its own text
    return;
  }
  // A window that changed its own text since: that's the new English.
  const shown = node.data;
  const known = originalText.get(node);
  const source = known !== undefined && shown !== translate(known) ? shown : english;
  const vietnamese = translate(source);
  if (vietnamese === null) { originalText.delete(node); return; }
  originalText.set(node, source);
  if (shown !== vietnamese) node.data = vietnamese;
}

function translateAttributes(element: Element): void {
  if (element.closest('script, style, [data-no-i18n]')) return;
  for (const name of ATTRIBUTES) {
    const value = element.getAttribute(name);
    if (value === null) continue;
    let originals = originalAttributes.get(element);
    const stored = originals?.get(name);
    if (language === 'en') {
      if (stored !== undefined && value !== stored) element.setAttribute(name, stored);
      originals?.delete(name);
      continue;
    }
    const english = stored !== undefined && value === translate(stored) ? stored : value;
    const vietnamese = translate(english);
    if (vietnamese === null) continue;
    if (!originals) originalAttributes.set(element, (originals = new Map()));
    originals.set(name, english);
    if (value !== vietnamese) element.setAttribute(name, vietnamese);
  }
}

function translateTree(root: Node): void {
  if (root instanceof Text) { translateTextNode(root); return; }
  if (!(root instanceof Element) && !(root instanceof Document) && !(root instanceof DocumentFragment)) return; // ShadowRoot is a DocumentFragment
  if (root instanceof Element) translateAttributes(root);
  const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT | NodeFilter.SHOW_ELEMENT);
  for (let node = walker.nextNode(); node; node = walker.nextNode()) {
    if (node instanceof Text) translateTextNode(node);
    else if (node instanceof Element) translateAttributes(node);
  }
}

const OBSERVE: MutationObserverInit = { subtree: true, childList: true, characterData: true, attributes: true, attributeFilter: [...ATTRIBUTES] };
/** The game windows' shadow roots (rml.ts): the page's observer doesn't see into them. */
const shadowRoots = new Set<ShadowRoot>();

function ensureObserver(): MutationObserver {
  observer ??= new MutationObserver((records) => {
    if (busy || language === 'en' && !records.some((record) => record.type !== 'childList')) return;
    busy = true;
    try {
      for (const record of records) {
        if (record.type === 'characterData') translateTextNode(record.target as Text);
        else if (record.type === 'attributes') translateAttributes(record.target as Element);
        else record.addedNodes.forEach(translateTree);
      }
    } finally {
      busy = false;
    }
  });
  return observer;
}

function observe(): void {
  ensureObserver().observe(document.body, OBSERVE);
  for (const root of shadowRoots) ensureObserver().observe(root, OBSERVE);
}

/** A game window's shadow root: translated now and whenever its texts change. */
export function watchRoot(root: ShadowRoot): void {
  for (const known of shadowRoots) if (!known.host.isConnected) shadowRoots.delete(known);
  shadowRoots.add(root);
  if (language === 'en') return;
  busy = true;
  try { translateTree(root); } finally { busy = false; }
  ensureObserver().observe(root, OBSERVE);
}

const loaded = new Map<Language, { texts: Map<string, string>; patterns: Pattern[] }>();

async function loadTexts(code: Language): Promise<void> {
  let entry = loaded.get(code);
  if (!entry) {
    const url = `/data/lang/${encodeURIComponent(code)}.json`;
    const response = await fetch(url);
    if (!response.ok) throw new Error(`${response.status} ${url}`);
    const file = (await response.json()) as LanguageFile;
    entry = { texts: new Map(Object.entries(file.texts)), patterns: buildPatterns(file.texts) };
    loaded.set(code, entry);
  }
  texts = entry.texts;
  patterns = entry.patterns;
}

/** The languages there are (public/data/lang/index.json); English alone when the list can't be read. */
export async function availableLanguages(): Promise<LanguageInfo[]> {
  try {
    const response = await fetch('/data/lang/index.json');
    if (!response.ok) throw new Error(String(response.status));
    const { languages } = (await response.json()) as { languages: LanguageInfo[] };
    return languages.filter((language) => (language.code === 'en' || language.code === 'vi') && typeof language.name === 'string');
  } catch {
    return [{ code: 'en', name: 'English' }];
  }
}

/** Switches the language, remembers it in this browser, and redraws the page's texts. */
function translateAll(): void {
  translateTree(document.body);
  for (const root of shadowRoots) {
    if (root.host.isConnected) translateTree(root);
    else shadowRoots.delete(root);
  }
}

export async function setLanguage(next: Language): Promise<void> {
  const resolved: Language = next === 'vi' ? 'vi' : 'en';
  if (resolved !== 'en') await loadTexts(resolved);
  busy = true;
  try {
    // From one translation to another: the English comes back first, then the new language.
    if (language !== 'en' && resolved !== language) { language = 'en'; cache.clear(); translateAll(); }
    language = resolved;
    cache.clear();
    translateAll();
  } finally { busy = false; }
  try { localStorage.setItem(STORAGE_KEY, resolved); } catch { /* private mode: only for now */ }
  document.documentElement.lang = resolved;
  observe();
  for (const listener of listeners) listener(resolved);
}

/** The language this browser chose last time (English when none or unsupported). */
export function savedLanguage(): Language {
  try {
    const saved = localStorage.getItem(STORAGE_KEY);
    return saved === 'en' || saved === 'vi' ? saved : 'en';
  } catch { return 'en'; }
}

/** True when this browser explicitly picked and persisted a supported UI language earlier. */
export function hasSavedLanguage(): boolean {
  try {
    const saved = localStorage.getItem(STORAGE_KEY);
    return saved === 'en' || saved === 'vi';
  } catch { return false; }
}

/** The initial language: `?lang=en|vi` in the address wins over the saved choice; otherwise the saved choice (or English). */
export function initialLanguage(search: string = typeof location !== 'undefined' ? location.search : ''): Language {
  const queryLang = new URLSearchParams(search).get('lang');
  return queryLang === 'en' || queryLang === 'vi' ? queryLang : savedLanguage();
}

/** Starts with `?lang=` when present, else the saved language; a failed load of the Vietnamese texts leaves English. */
export async function initLanguage(): Promise<void> {
  const initial = initialLanguage();
  if (initial === 'en') return;
  try { await setLanguage(initial); } catch (error) { console.warn(`The ${initial} texts could not be loaded`, error); }
}

/** First chat line on entering the world; `/move devias` and `/move noria` stay literal commands. */
export function welcomeMapMessage(place: string, language: Language = currentLanguage()): string {
  return language === 'vi'
    ? `Chào mừng đến ${place}. Thử /move devias hoặc /move noria.`
    : `Welcome to ${place}. Try /move devias or /move noria.`;
}

/** Wraps a string table so every string property goes through translate() on read (keeping getters/arrays). */
export function localizedTable<T extends Record<string, unknown>>(table: T): T {
  return new Proxy(table, {
    get(target, prop, receiver) {
      const value = Reflect.get(target, prop, receiver);
      return typeof value === 'string' ? (translate(value) ?? value) : value;
    },
  });
}
