// Draws an interface document from its Season 9 frame, as the desktop client does (UI/RmlBridge/S9ThemeLayout.cpp): the
// theme's data (themes/s9/theme.ini) says which frame a document follows and which of its elements sits where. The frame's
// bitmaps go behind the document's own elements, and each anchored element gets the frame's place, size and text style.

import { anchorPath, type FrameArt, type FrameRect, type FrameText, type SeasonNineFrame } from './seasonNineFrame.js';
import { dockedRowScale, framedTop } from './nativeText.js';
import { seasonNineFrame, seasonNinePart, seasonNinePicture } from './seasonNinePictures.js';

/** The windows the web draws from their frames so far; any other keeps the look it has. */
const DOCUMENTS = new Set(['my_inventory', 'inventory_extension', 'storage', 'storage_ext', 'npc_shop', 'trade', 'mix_inventory', 'my_shop', 'purchase_shop', 'character_info', 'main_frame', 'chat_input', 'party_info', 'guild_info', 'guild_make', 'friend_shell', 'move_command', 'generic_confirm_dialog', 'my_quest_info', 'npc_dialogue', 'quest_progress', 'pet_info', 'gens_ranking', 'command_window', 'option_window', 'blood_castle_enter', 'empire_guardian_enter', 'duel_watch', 'duel_window', 'lucky_coin', 'master_level', 'master_level_band', 'mu_helper_config', 'mu_helper_skill_picker', 'pentagram_window', 'server_select', 'sys_menu', 'gateman']);

/** Windows without a dedicated Season 9 RML frame that receive the shared Season 9 look via syncSeasonNineLook. */
export const SEASON_NINE_LOOK_DOCUMENTS = new Set([
  'generic_menu_dialog',
  'window_menu',
  'message_box_view',
  'chat_command',
  'npc_quest',
  'lucky_item',
  'in_game_shop',
  'devil_square_enter',
  'kanturu_enter',
  'cursed_temple_enter',
  'hnmo_community',
  'hnmo_gift_codes',
  'hnmo_guild_levels',
  'hnmo_missions',
  'hnmo_onboarding',
  'hnmo_perf_report',
  'hnmo_top_races',
  'hnmo_world_bosses',
  'reconnect_dialog',
]);

export const SEASON_NINE_CANVAS_HEIGHT = 768;
/** One unit of the frames' canvas (768 high) in reference pixels (480 high). */
export const SEASON_NINE_UNIT = 480 / SEASON_NINE_CANVAS_HEIGHT;

/** Whether a Season 9 panel should keep 1:1 readable text and scroll vertically on short landscape screens. */
export const isShortLandscape = (): boolean => window.innerWidth > window.innerHeight * 1.3 && window.innerHeight < 500;

/** Whether `name` is drawn from its Season 9 frame in a Season 9 world. */
export const hasSeasonNineFrame = (name: string): boolean => DOCUMENTS.has(name);

/** Width of a right-docked window in reference px: Season 9 frame width or `fallbackWidth`. */
export function dockedPanelWidth(doc: { seasonNine?: SeasonNineSize | null } | null | undefined, fallbackWidth = 190): number {
  const frame = doc?.seasonNine;
  if (!frame) return fallbackWidth;
  return frame.width * (frame.canvasDp ? 1 : SEASON_NINE_UNIT);
}

/** Shared CSS scale for Season 9 docked panels on short landscape screens (e.g. 844×390). */
export function seasonNineScrollScale(frame: SeasonNineSize, maxRow: number): number {
  const unit = frame.canvasDp ? 1 : SEASON_NINE_UNIT;
  return Math.min(frame.canvasDp ? 1 / SEASON_NINE_UNIT : 1 / unit, window.innerWidth / Math.max(1, maxRow));
}

/** Places a right-docked Season 9 panel with 1:1 scrollable text on short landscape screens; returns its CSS scale or null if not S9. */
export function placeSeasonNineDocked(
  doc: { seasonNine?: SeasonNineSize | null; setScale(scale: number): void },
  panel: HTMLElement,
  rightPx = 0,
  fitWidthPx = 0,
  scrollOnShortLandscape = true,
): number | null {
  const frame = doc.seasonNine;
  if (!frame) return null;
  const unit = frame.canvasDp ? 1 : SEASON_NINE_UNIT;
  const width = frame.width * unit;
  const height = frame.height * unit;
  const scroll = scrollOnShortLandscape && isShortLandscape();
  const maxRow = Math.max(rightPx + width, fitWidthPx);
  const scrollScale = seasonNineScrollScale(frame, maxRow);
  const scale = scroll ? scrollScale : dockedRowScale(maxRow, height);
  const effective = scale * unit;
  doc.setScale(effective);
  Object.assign(panel.style, {
    left: `${window.innerWidth - (rightPx + width) * scale}px`,
    top: `${scroll ? 10 : framedTop(frame.top * unit, height, scale)}px`,
    maxHeight: scroll ? `${Math.max(200, (window.innerHeight - 20) / effective)}px` : '',
    overflowY: scroll ? 'auto' : '',
    overflowX: scroll ? 'hidden' : '',
    transform: `scale(${effective})`,
    transformOrigin: 'left top',
  });
  return effective;
}

export type ThemeSections = Map<string, Map<string, string>>;

/** Reads a theme.ini: [section], key=value, ';' for a remark. */
export function parseThemeIni(text: string): ThemeSections {
  const sections: ThemeSections = new Map();
  let current = new Map<string, string>();
  for (const raw of text.split(/\r?\n/)) {
    const line = raw.trim();
    if (!line || line.startsWith(';')) continue;
    const name = /^\[(.+)\]$/.exec(line)?.[1];
    if (name !== undefined) {
      current = sections.get(name) ?? new Map();
      sections.set(name, current);
      continue;
    }
    const at = line.indexOf('=');
    if (at > 0) current.set(line.slice(0, at).trim(), line.slice(at + 1).trim());
  }
  return sections;
}

export interface PlacedAnchor { key: string; spec: string; rect: FrameRect; text: FrameText | null }
export interface DocumentPlaces { root: string; element: string; rect: FrameRect; anchors: PlacedAnchor[]; missing: string[] }

/** The Flash player's gap between a text field's box and its words, on each side. */
const TEXT_GUTTER = 2;

/** One line of a text field with several, as a field of its own. */
function textLine(field: FrameText, line: number, lines: number): FrameText {
  const height = Math.max(0, field.box.height - 2 * TEXT_GUTTER) / lines;
  return {
    ...field, multiline: false, leading: 0, fontHeight: field.fontHeight > 0 ? Math.min(field.fontHeight, Math.floor(height / 1.2)) : 0,
    box: { ...field.box, y: field.box.y + height * line, height: height + 2 * TEXT_GUTTER },
  };
}

/** Which frame a document follows: theme.ini's "<Frame>:<root path> <element id> [canvasdp]". */
export function documentFrame(theme: ThemeSections, name: string): { frame: string; root: string; element: string; canvasdp: boolean } | null {
  const raw = theme.get('S9Documents')?.get(`${name}.rml`) ?? '';
  const match = /^([\w-]+):(\S+)\s+(\S+)(?:\s+(canvasdp))?/.exec(raw);
  return match ? { frame: match[1]!, root: match[2]!, element: match[3]!, canvasdp: Boolean(match[4]) } : null;
}

/** Where the frame puts the document's elements, on the frame's canvas. */
export function documentPlaces(theme: ThemeSections, name: string, frame: SeasonNineFrame): DocumentPlaces | null {
  const entry = documentFrame(theme, name);
  const rect = entry && frame.find(entry.root);
  if (!entry || !rect?.hasSize) return null;
  const places: DocumentPlaces = { root: entry.root, element: entry.element, rect, anchors: [], missing: [] };
  for (const [key, value] of theme.get(`S9Anchors ${name}.rml`) ?? []) {
    const [spec = '', part = ''] = value.split('#');
    const at = frame.findAnchor(entry.root, spec);
    if (!at) { places.missing.push(key); continue; }
    let text = at.hasSize && spec ? frame.textStyle(anchorPath(entry.root, spec.split('+')[0]!)) : null;
    let place = at;
    if (text && spec.includes('+')) text = { ...text, box: at };
    const lines = /^(\d+)\/(\d+)$/.exec(part);
    if (text && lines) {
      text = textLine(text, Number(lines[1]), Number(lines[2]));
      place = text.box;
    }
    places.anchors.push({ key, spec, rect: place, text });
  }
  return places;
}

// ---------- the document ----------

const half = (value: number): number => Math.round(value * 2) / 2;
const px = (value: number): string => `${Number(value.toFixed(3))}px`;

function setBox(element: HTMLElement, rect: FrameRect, origin: FrameRect, scale = 1): void {
  Object.assign(element.style, { position: 'absolute', left: px(half((rect.x - origin.x) * scale)), top: px(half((rect.y - origin.y) * scale)), right: 'auto', bottom: 'auto', margin: '0' });
  if (rect.hasSize) Object.assign(element.style, { width: px(half(rect.width * scale)), height: px(half(rect.height * scale)) });
}

/** A class the element keeps when its class list is bound to the window's data. */
function addClass(element: HTMLElement, name: string): void {
  element.classList.add(name);
  const bound = element.getAttribute('data-attr-class');
  if (bound) element.setAttribute('data-attr-class', `(${bound}) + ' ${name}'`);
}

/** "<id>", ".<class>" under the frame element, or "<id> <selector>". */
function findTarget(xml: Document, frame: HTMLElement, key: string): HTMLElement | null {
  if (key.startsWith('.')) return frame.querySelector<HTMLElement>(key);
  const [id = '', ...rest] = key.split(' ');
  const element = xml.getElementById(id);
  return rest.length ? element?.querySelector<HTMLElement>(rest.join(' ')) ?? null : element;
}

const sameRect = (a: FrameRect, b: FrameRect): boolean => Math.abs(a.x - b.x) < 0.5 && Math.abs(a.y - b.y) < 0.5
  && Math.abs(a.width - b.width) < 0.5 && Math.abs(a.height - b.height) < 0.5;

/** The CSS that draws one bitmap over an element's box. Throws when its picture can't be read. */
async function artCss(art: FrameArt, scale = 1): Promise<string> {
  const part = await seasonNinePart(art);
  if (!art.insets) return `background: url("${part.url}") 0 0 / 100% 100% no-repeat; border-image: none;`;
  const { left, top, right, bottom } = art.insets;
  const slice = [top * part.scaleY, right * part.scaleX, bottom * part.scaleY, left * part.scaleX].map((v) => Number(v.toFixed(2))).join(' ');
  // The edges are drawn without a border of the element's own, which would move its words.
  return `background: none; border: 0 solid transparent; border-image: url("${part.url}") ${slice} fill / ${px(top * scale)} ${px(right * scale)} ${px(bottom * scale)} ${px(left * scale)} stretch;`;
}

const ALIGN = ['left', 'right', 'center', 'justify'];

function setText(element: HTMLElement, rect: FrameRect, text: FrameText): void {
  addClass(element, 's9-text');
  const { box } = text;
  Object.assign(element.style, {
    boxSizing: 'border-box',
    paddingTop: px(Math.max(0, box.y - rect.y) + TEXT_GUTTER),
    paddingLeft: px(Math.max(0, box.x - rect.x) + TEXT_GUTTER + text.leftMargin),
    paddingRight: px(Math.max(0, rect.x + rect.width - box.x - box.width) + TEXT_GUTTER + text.rightMargin),
    paddingBottom: '0',
    textAlign: ALIGN[text.align] ?? 'left',
  });
  if (text.fontHeight > 0) {
    element.style.fontSize = px(text.fontHeight);
    element.style.lineHeight = px(Math.round(text.fontHeight * 1.15 + text.leading));
  }
  if (!text.multiline) {
    element.style.whiteSpace = 'nowrap';
    if (text.fontHeight > 0) element.dataset.s9Fit = String(text.fontHeight);
  }
}

/** A window's size, and how far below the screen's top the frame puts it, in canvas units (or dp when canvasDp is true). */
export interface SeasonNineSize { width: number; height: number; top: number; canvasDp?: boolean }

/** A button whose words the window's data leaves empty is not shown as an empty plate. */
const WEB_RULES = `.s9-frame .option-label:empty { display: none; }
/* As wide in a frame's cell (26 of its units) as in the 20 of the other windows. */
.s9-frame .item-count-text { width: calc(24px * var(--root-scale, 1)); }
/* The vault's frame has four buttons in its row: without the last one the three stand in the middle, a little wider for their words. */
.s9w-storage:has(#btn_expand.hidden) :is(#btn_insert, #btn_take, #btn_lock) { width: 80px !important; }
.s9w-storage:has(#btn_expand.hidden) #btn_insert { left: 38.5px !important; }
.s9w-storage:has(#btn_expand.hidden) #btn_take { left: 123.5px !important; }
.s9w-storage:has(#btn_expand.hidden) #btn_lock { left: 208.5px !important; }
.s9w-party_info :is(#title, .party-name, .party-map, .party-coord, .party-hp-text, .party-empty-msg) { font-size: 11px !important; }
.s9w-friend_shell .actions .btn { font-size: 6.875px !important; padding: 0 1px !important; letter-spacing: -0.3px !important; }
.s9w-move_command #list_box { overflow-y: auto !important; overflow-x: hidden !important; }
.s9w-generic_confirm_dialog .s9-button:not(.hidden) { display: flex !important; align-items: center !important; justify-content: center !important; padding: 0 !important; }
.s9w-option_window .opt-nav { left: 22px !important; top: 82px !important; width: 284px !important; margin: 0 !important; display: flex !important; flex-direction: row !important; flex-wrap: wrap !important; justify-content: center !important; gap: 3px !important; }
.s9w-option_window .opt-nav-item { flex: 0 0 92px !important; width: 92px !important; height: 26px !important; line-height: 26px !important; margin: 0 !important; padding: 0 2px !important; border: 0 !important; box-sizing: border-box !important; font-size: 11px !important; letter-spacing: 0 !important; text-align: center !important; white-space: nowrap !important; text-transform: none !important; }
.s9w-option_window .opt-pane { top: 146px !important; height: 418px !important; }
.s9w-option_window .option-row-label { color: #d8d0c0 !important; font-size: 12px !important; flex: 1 !important; }
/* The frame's list has no text field to read a size from: the sockets' lines fill it. */
.s9w-mix_inventory #socket_list { font-size: 11px !important; line-height: normal !important; padding: 0 !important; }
.s9w-mix_inventory .socket-row { width: 100%; height: 15.8px; }
/* The stats' Vietnamese names are longer than the fields before their numbers: they start further left (cancel s9_frames.rcss's desktop translateX shift so Web doesn't shift twice). */
.s9w-character_info .exp-label, .s9w-character_info .exp-text { top: 117px !important; }
.s9w-character_info .exp-text { width: 243px !important; }
.s9w-character_info .point-probability-text { top: 130px !important; }
.s9w-character_info .point-text { top: 143px !important; height: 13px !important; }
.s9w-character_info .attr-label { left: 30px !important; width: 130px !important; }
.s9w-character_info .attr-label:lang(vi), .s9w-character_info.lang-vi .attr-label { left: 30px !important; width: 130px !important; transform: none !important; }
.s9w-character_info .level-label:lang(vi), .s9w-character_info.lang-vi .level-label { left: 24px !important; width: 39px !important; transform: none !important; }`;

/**
 * Lays a parsed document out on its frame; returns the window's size in canvas units and the CSS of its bitmaps.
 * Throws when the frame or one of its pictures can't be read: the caller then keeps the whole window in its other look.
 */
export async function applySeasonNineFrame(xml: Document, name: string, theme: ThemeSections): Promise<SeasonNineSize & { css: string }> {
  const entry = documentFrame(theme, name);
  if (!entry) throw new Error(`${name}: no frame`);
  const frame = await seasonNineFrame(entry.frame);
  const places = documentPlaces(theme, name, frame);
  const panel = xml.getElementById(entry.element);
  if (!places || !panel) throw new Error(`${name}: nothing at ${entry.frame}:${entry.root}`);
  if (places.missing.length) throw new Error(`${name}: no place for ${places.missing.join(', ')}`);

  panel.classList.add('s9-frame', `s9w-${name}`);
  // Bindings the Season 9 look drops: "<element>=<attributes>"; "*" is every element, for texts on the frame's scale.
  for (const [key, attributes] of theme.get(`S9Static ${name}.rml`) ?? []) {
    if (key === '*') { panel.classList.add('s9-canvas-text'); continue; }
    for (const attribute of attributes.split(/\s+/)) findTarget(xml, panel, key)?.removeAttribute(attribute);
  }
  const dpScale = entry.canvasdp ? SEASON_NINE_UNIT : 1;
  Object.assign(panel.style, { width: px(places.rect.width * dpScale), height: px(places.rect.height * dpScale) });

  const rules: Promise<string>[] = [];
  let count = 0;
  const draw = (art: FrameArt): string => {
    const id = `s9art-${count++}`;
    rules.push(artCss(art, dpScale).then((css) => `.s9-frame .${id} { ${css} }`));
    return id;
  };
  const piece = (art: FrameArt, origin: FrameRect, classes: string): HTMLElement => {
    const element = xml.createElement('div');
    element.className = `s9-art ${classes} ${draw(art)}`;
    setBox(element, art.rect, origin, dpScale);
    return element;
  };

  const keptCssRaw = theme.get('S9CssOwned')?.get(`${name}.rml`);
  const keptCssAnchors = keptCssRaw !== undefined ? new Set(keptCssRaw.split(/\s+/).filter(Boolean)) : null;
  const hidden = new Set((theme.get('S9Hidden')?.get(`${name}.rml`) ?? '').split(/\s+/).filter(Boolean));
  const targets = new Map<HTMLElement, FrameRect>();
  const buttons: { target: HTMLElement; rect: FrameRect; states: Map<string, FrameArt[]> }[] = [];
  for (const { key, spec, rect, text } of places.anchors) {
    if (keptCssAnchors && !keptCssAnchors.has(key)) {
      // Hide single-target GFx buttons/shapes that CSS now draws cleanly (mirrors S9ThemeLayout.cpp).
      if (!spec.includes('+')) {
        const leaf = spec.slice(spec.lastIndexOf('/') + 1);
        if (leaf && !leaf.startsWith('@')) hidden.add(leaf);
      }
      continue;
    }
    const target = findTarget(xml, panel, key);
    if (!target) throw new Error(`${name}: no element ${key}`);
    targets.set(target, rect);
    if (text) setText(target, rect, text);
    const leaf = spec.slice(spec.lastIndexOf('/') + 1);
    if (spec.includes('+') || !leaf || leaf.startsWith('@') || !rect.hasSize) continue;
    const states = frame.states(anchorPath(entry.root, spec), ['up', 'over', 'down', 'selected_up', 'selected_over', 'selected_down']);
    const up = states.get('up');
    if (!up?.length || states.size < 2) continue;
    const over = states.get('over') ?? up;
    const looks = new Map([['up', up], ['over', over], ['down', states.get('down') ?? over]]);
    const lit = states.get('selected_up');
    if (lit?.length) { // a toggle, lit while its document marks it .on
      const litOver = states.get('selected_over') ?? lit;
      looks.set('selected_up', lit).set('selected_over', litOver).set('selected_down', states.get('selected_down') ?? litOver);
    }
    buttons.push({ target, rect, states: looks });
    hidden.add(leaf); // the button draws itself
  }

  // The gauges: "<fill element>=<progress bar> up|right [<class>=<progress bar shown instead>]". The fill element is
  // bound to the hero's fraction and clips the bar's full art, which is held at the side it grows from.
  for (const [key, value] of theme.get(`S9Gauges ${name}.rml`) ?? []) {
    const [spec = '', direction, ...others] = value.split(/\s+/);
    const fill = findTarget(xml, panel, key), box = fill?.parentElement;
    const path = anchorPath(entry.root, spec), rect = frame.find(path), art = frame.gauge(path);
    if (!fill || !box || !rect?.hasSize || !art) throw new Error(`${name}: no gauge ${key}`);
    const held = (look: FrameArt, classes: string): HTMLElement => {
      const element = piece(look, rect, classes);
      if (direction !== 'right') Object.assign(element.style, { top: 'auto', bottom: px(half(rect.y + rect.height - look.rect.y - look.rect.height)) });
      return element;
    };
    addClass(fill, 's9-gauge');
    addClass(fill, direction === 'right' ? 's9-gauge-horizontal' : 's9-gauge-vertical');
    box.prepend(...art.back.map((look) => piece(look, rect, '')));
    fill.after(...art.front.map((look) => piece(look, rect, '')));
    fill.prepend(...art.fill.map((look) => held(look, 's9-gauge-main')));
    for (const other of others) {
      const [state = '', bar = ''] = other.split('=');
      const full = frame.gauge(anchorPath(entry.root, bar));
      if (!full) throw new Error(`${name}: no gauge ${other}`);
      fill.prepend(...full.fill.map((look) => held(look, `s9-gauge-alt-${state}`)));
      rules.push(Promise.resolve(`.s9-frame .s9-gauge .s9-gauge-alt-${state}, .s9-frame .s9-gauge.${state} .s9-gauge-main { display: none; }
.s9-frame .s9-gauge.${state} .s9-gauge-alt-${state} { display: block; }`));
    }
    hidden.add(spec.slice(spec.lastIndexOf('/') + 1));
  }

  // Parts of the frame drawn inside an anchored element, which show and hide with it: "<element>=<path>[+<path>...]".
  for (const [key, spec] of theme.get(`S9Art ${name}.rml`) ?? []) {
    if (keptCssAnchors && !keptCssAnchors.has(key)) continue;
    const target = findTarget(xml, panel, key), rect = target && targets.get(target);
    if (!target || !rect) throw new Error(`${name}: no place for the art of ${key}`);
    const paths = spec.split('+');
    target.append(...paths.flatMap((path) => frame.art(anchorPath(entry.root, path), hidden)).map((art) => piece(art, rect, 's9-part')));
    for (const path of paths) hidden.add(path);
  }

  // Parts the player draws in front of an element: "<path>[+]=<element> [z-index]"; "<path>+" is that part and every
  // one after it, less what is drawn elsewhere.
  const fronts = theme.get(`S9Front ${name}.rml`) ?? new Map<string, string>();
  for (const [key, value] of fronts) {
    const [id = '', zIndex = ''] = value.split(/\s+/);
    const element = findTarget(xml, panel, id);
    if (element?.parentElement !== panel) throw new Error(`${name}: no place in front of ${id}`);
    const first = key.replace(/\+$/, ''), all = frame.childPaths(entry.root);
    const paths = key === first ? [first] : all.slice(all.indexOf(first)).filter((path) => !hidden.has(path) && (path === first || !fronts.has(path)));
    const pieces = paths.flatMap((path) => frame.art(anchorPath(entry.root, path), hidden)).map((art) => piece(art, places.rect, 's9-front'));
    for (const front of pieces) front.style.zIndex = zIndex;
    let after: Element = element;
    while (after.nextElementSibling?.classList.contains('s9-front')) after = after.nextElementSibling;
    after.after(...pieces);
    for (const path of paths) hidden.add(path);
  }

  panel.prepend(...frame.art(entry.root, hidden).map((art) => piece(art, places.rect, '')));

  for (const [target, rect] of targets) {
    let origin = places.rect;
    for (let parent = target.parentElement; parent && parent !== panel; parent = parent.parentElement) {
      const above = targets.get(parent);
      if (above) { origin = above; break; }
    }
    setBox(target, rect, origin, dpScale);
    addClass(target, 's9-anchored');
  }

  buttons.forEach(({ target, rect, states }, index) => {
    addClass(target, 's9-button');
    if (states.has('selected_up')) addClass(target, 's9-toggle');
    const looks = [...states.values()];
    if (looks.every((look) => look.length === 1 && sameRect(look[0]!.rect, rect))) {
      addClass(target, `s9btn-${index}`);
      const selector = `.s9-frame ${target.id ? `#${target.id}` : ''}.s9-button.s9btn-${index}`;
      const like = `#${entry.element}.s9-frame .s9-like-${target.id}`; // HNMO's own button beside it, on the same plate
      for (const [state, when] of [['up', ''], ['over', ':hover'], ['down', ':active'], ['selected_up', '.on'], ['selected_over', '.on:hover'], ['selected_down', '.on:active']] as const) {
        const look = states.get(state)?.[0];
        if (look) rules.push(artCss(look, dpScale).then((css) => `${selector}${when}, ${like}${when} { ${css} }`));
      }
      return;
    }
    target.prepend(...[...states].flatMap(([state, look]) => look.map((art) => piece(art, rect, `s9-state s9-state-${state}`))));
  });

  for (const key of theme.get(`S9Captions ${name}.rml`)?.keys() ?? []) {
    const button = findTarget(xml, panel, key);
    if (!button) continue;
    addClass(button, 's9-caption');
    const words = xml.createElement('span');
    words.className = 's9-caption-words';
    button.append(words);
  }

  if (name === 'option_window') {
    rules.push(
      Promise.all(['btn_s01', 'btn_s02', 'btn_s03', 'btn_select_1'].map(seasonNinePicture)).then(([up, over, down, sel]) =>
        [
          `.s9w-option_window .opt-nav-item { color: #d8c8a0 !important; background: url("${up}") 0 0 / 100% 100% no-repeat !important; }`,
          `.s9w-option_window .opt-nav-item:hover { color: #ffffff !important; background: url("${over}") 0 0 / 100% 100% no-repeat !important; }`,
          `.s9w-option_window .opt-nav-item:active { color: #ffffff !important; background: url("${down}") 0 0 / 100% 100% no-repeat !important; }`,
          `.s9w-option_window .opt-nav-item.active-tab { color: #ffffff !important; background: url("${sel}") 0 0 / 100% 100% no-repeat !important; }`,
        ].join('\n'),
      ),
    );
  }

  return { width: places.rect.width * dpScale, height: places.rect.height * dpScale, top: (places.rect.y - frame.canvas.y) * dpScale, ...(entry.canvasdp ? { canvasDp: true } : {}), css: [WEB_RULES, ...await Promise.all(rules)].join('\n') };
}

/** Of the theme's sheets only the rules this document can use: they style every window, and each rule loads its pictures. */
export function rulesFor(sheet: string, name: string, canvasText: boolean): string {
  return sheet.replace(/\/\*[\s\S]*?\*\//g, '').replace(/([^{}]+)\{([^{}]*)\}/g, (_, selectors: string, body: string) => {
    const kept = selectors.split(',').filter((selector) => {
      const other = /\.s9w-([\w-]+)/.exec(selector)?.[1];
      return (!other || other === name) && (canvasText || !selector.includes('.s9-canvas-text'));
    });
    return kept.length ? `${kept.join(',')}{${body}}` : '';
  });
}

// ---------- the words ----------

/** A caption longer than this doesn't fit a button on one line at a readable size. */
const LONGEST_ONE_LINE = 12;
const SMALLEST_SHARE = 0.75;
const SMALLEST_FONT = 7;

/** A tooltip's words as a button's caption: its first line, without the hotkey in brackets at its end or a leading "Open". */
export function captionFromHint(hint: string): string {
  let text = hint.split('\n')[0]!.trim().replace(/(?<=.)[([][^([]{0,8}[)\]]$/, '').trim();
  const verb = /^(Open|Mở) /.exec(text)?.[0];
  if (text.length > LONGEST_ONE_LINE && verb) text = text.slice(verb.length).replace(/^\p{Ll}/u, (letter) => letter.toUpperCase());
  return text;
}

/** A long caption's two lines, split at the space nearest to its middle. */
export function captionLines(text: string): [string, string] | null {
  if (text.length <= LONGEST_ONE_LINE) return null;
  const middle = Math.floor(text.length / 2), before = text.lastIndexOf(' ', middle), after = text.indexOf(' ', middle);
  if (before < 0 && after < 0) return null;
  const at = after < 0 || (before >= 0 && middle - before <= after - middle) ? before : after;
  return [text.slice(0, at), text.slice(at + 1)];
}

let ruler: CanvasRenderingContext2D | null = null;
const fitted = new WeakMap<HTMLElement, string>();

/** Sets the buttons' captions and shrinks each one-line text to its field; runs after each update of the document. */
export function fitSeasonNineTexts(root: ParentNode): void {
  ruler ??= document.createElement('canvas').getContext('2d');
  if (!ruler) return;
  for (const words of root.querySelectorAll<HTMLElement>('.s9-caption-words')) {
    const text = captionFromHint(words.parentElement!.getAttribute('data-hint') ?? '');
    if (words.dataset.caption !== text) { words.dataset.caption = text; words.textContent = text; }
  }
  for (const element of root.querySelectorAll<HTMLElement>('[data-s9-fit]')) {
    const words = element.querySelector<HTMLElement>(':scope > .s9-caption-words') ?? element;
    const text = words.textContent?.trim() ?? '';
    if (!text || element.offsetParent === null) continue;
    const style = getComputedStyle(element);
    const preState = `${text}|${element.clientWidth}|${element.style.fontSize}|${style.fontFamily}|${document.fonts?.status ?? ''}`;
    if (fitted.get(element) === preState) continue;

    const rawField = Number(element.dataset.s9Fit);
    const minFloor = parseFloat(style.getPropertyValue('--s9-min-font')) || 0;
    const field = Math.max(rawField, minFloor);
    const width = (value: string): number => {
      ruler!.font = `${style.fontWeight} ${field}px ${style.fontFamily}`;
      return ruler!.measureText(value).width;
    };
    const padding = element.dataset.s9Padding ??= `${element.style.paddingTop} ${element.style.paddingRight} 0 ${element.style.paddingLeft}`;
    element.style.padding = padding;
    const room = element.clientWidth - parseFloat(element.style.paddingLeft) - parseFloat(element.style.paddingRight);
    const oneLine = Math.max(Math.min(SMALLEST_FONT, field), minFloor, field * Math.min(1, room / width(text)));
    const lines = words !== element || style.textAlign === 'center' ? captionLines(text) : null;
    if (lines && oneLine < field * SMALLEST_SHARE) {
      const side = element.clientWidth * 0.04, height = element.clientHeight;
      const size = Math.min(height * 0.38, field * (element.clientWidth - 2 * side) / Math.max(width(lines[0]), width(lines[1])));
      if (size > oneLine * 1.1) {
        Object.assign(element.style, { padding: `${px(height * 0.08)} ${px(side)} 0`, fontSize: px(size), lineHeight: px(height * 0.42), whiteSpace: 'normal' });
        fitted.set(element, `${text}|${element.clientWidth}|${element.style.fontSize}|${style.fontFamily}|${document.fonts?.status ?? ''}`);
        continue;
      }
    }
    Object.assign(element.style, { fontSize: px(oneLine), lineHeight: px(Math.round(field * 1.15)), whiteSpace: 'nowrap' });
    fitted.set(element, `${text}|${element.clientWidth}|${element.style.fontSize}|${style.fontFamily}|${document.fonts?.status ?? ''}`);
  }
}
