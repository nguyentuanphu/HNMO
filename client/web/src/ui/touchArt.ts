// The look of the touch controls (mobileHud.ts, touchControls.ts): buttons, slots, bars and icons cut from the game's
// own pictures. Where the game has no picture for something, the button says it in words; nothing is drawn here.

import { gameArtStyle } from './gameArt.js';
import { completeLater } from './pictureRetry.js';
import { loadImage } from './rml.js';

/** An icon: its picture file (from the interface folder) and the cut (x y w h). */
const ICONS = {
  attack: ['duelarena.tga', '62px 50px 40px 34px'],
  bag: ['newui_menu_Bt02.jpg', '6px 49px 26px 28px'],
  boss: ['i_attack.tga', '0px 0px 13px 13px'],
  character: ['newui_menu_Bt01.jpg', '6px 49px 26px 28px'],
  chat: ['newui_chat_normal_on.jpg', '5px 5px 17px 15px'],
  coins: ['InGameShop/ingame_Bt_Cash.tga', '4px 4px 17px 16px'],
  down: ['newui_Bt_skill_scroll_dn.jpg', '2px 1px 11px 11px'],
  friends: ['newui_menu_Bt03.jpg', '6px 49px 26px 28px'],
  gens: ['newui_chat_gens_on.jpg', '5px 5px 17px 15px'],
  gift: ['InGameShop/ingame_Bt_Gift.tga', '4px 4px 17px 16px'],
  guide: ['win_question.tga', '0px 0px 16px 16px'],
  guild: ['newui_chat_guild_on.jpg', '5px 5px 17px 15px'],
  jewels: ['newui_Bt_money01.tga', '5px 4px 26px 20px'],
  lock: ['newui_Bt_lock.tga', '5px 4px 26px 20px'],
  map: ['b_zoomout01.jpg', '3px 2px 18px 18px'],
  maximize: ['nis_btnmax.jpg', '0px 0px 10px 10px'],
  missions: ['Quest_Bt_open.tga', '5px 4px 26px 20px'],
  mix: ['newui_Bt_mix.tga', '6px 5px 32px 24px'],
  party: ['newui_chat_party_on.jpg', '5px 5px 17px 15px'],
  pet: ['newui_chainfo_btn_pet.tga', '5px 4px 26px 20px'],
  pick: ['CursorGet.tga', '0px 0px 32px 32px'],
  plus: ['newui_expansion_btn.tga', '5px 4px 26px 20px'],
  quest: ['newui_chainfo_btn_quest.tga', '5px 4px 26px 20px'],
  reset: ['InGameShop/ingame_Bt_Reset.tga', '4px 4px 17px 16px'],
  settings: ['MacroUI/MacroUI_Setup.tga', '2px 1px 14px 11px'],
  shop: ['partCharge1/newui_menu_Bt05.jpg', '4px 48px 22px 26px'],
  start: ['MacroUI/MacroUI_Start.tga', '2px 1px 14px 11px'],
  stop: ['MacroUI/MacroUI_Stop.tga', '2px 1px 14px 11px'],
  store: ['newui_Bt_openshop.tga', '5px 4px 26px 20px'],
  up: ['newui_Bt_skill_scroll_up.jpg', '2px 1px 11px 11px'],
  warp: ['gate_button1.jpg', '3px 3px 18px 18px'],
} as const;

export type TouchIcon = keyof typeof ICONS;

/** The icon of a window by the key or the event which opens it; a window without a picture in the game is missing here. */
const WINDOW_ICONS: Readonly<Record<string, TouchIcon>> = {
  i: 'bag', c: 'character', t: 'quest', j: 'missions', z: 'start', m: 'warp', Tab: 'map', p: 'party', f: 'friends',
  g: 'guild', k: 'chat', b: 'gens', x: 'shop', o: 'settings', y: 'guide', Enter: 'chat',
  'hnmo-add-stats-open': 'plus', 'hnmo-mount-chain-open': 'pet', 'hnmo-giftbox-open': 'gift', 'hnmo-market-open': 'store',
  'hnmo-escrow-open': 'lock', 'hnmo-jewel-bank-open': 'jewels', 'hnmo-leftovers-open': 'mix',
  'hnmo-topup-milestones-open': 'coins', 'hnmo-arena-open': 'boss',
  'hnmo-bug-report-open': 'guide', 'hnmo-catchup-open': 'reset', 'hnmo-event-alerts-open': 'missions',
  'hnmo-power-saver-toggle': 'lock',
};

export function windowIcon(opener: { key?: string; event?: string }): TouchIcon | undefined {
  return WINDOW_ICONS[opener.event ?? ''] ?? WINDOW_ICONS[opener.key ?? ''];
}

/** An icon as an element of its own; words beside it say what it is. */
export function touchIcon(name: TouchIcon): HTMLSpanElement {
  const icon = document.createElement('span');
  icon.className = 'touch-icon';
  icon.dataset.icon = name;
  icon.setAttribute('aria-hidden', 'true');
  return icon;
}

const PICTURES = `
${Object.entries(ICONS).map(([name, [file, cut]]) => `@spritesheet touch-${name}-sheet { src: "../../../${file}"; touch-${name}: ${cut}; }`).join('\n')}
/* The skill slot without its black outer line: one thin frame for every button. */
@spritesheet touch-slot-sheet { src: "../../../newui_skillbox.jpg"; touch-slot: 1px 1px 30px 36px; touch-slot-in: 7px 7px 18px 24px; }
@spritesheet touch-slot-on-sheet { src: "../../../newui_skillbox2.jpg"; touch-slot-on: 1px 1px 30px 36px; touch-slot-on-in: 7px 7px 18px 24px; }
@spritesheet touch-card-sheet { src: "../../../newui_item_add_table.tga"; touch-card: 0px 0px 173px 87px; touch-card-in: 8px 8px 154px 68px; }
@spritesheet touch-stone-sheet { src: "../../../lo_back_01.jpg"; touch-stone: 0px 0px 512px 380px; }
@spritesheet touch-gauge-sheet { src: "../../../MacroUI/MacroUI_Gauge_Frame.tga"; touch-gauge: 0px 0px 156px 8px; touch-gauge-in: 4px 3px 148px 2px; }
@spritesheet touch-hp-sheet { src: "../../../MacroUI/MacroUI_Gauge_Bar_(R).jpg"; touch-hp: 0px 0px 152px 4px; }
@spritesheet touch-mp-sheet { src: "../../../MacroUI/MacroUI_Gauge_Bar_(B).jpg"; touch-mp: 0px 0px 152px 4px; }
@spritesheet touch-sd-sheet { src: "../../../MacroUI/MacroUI_Gauge_Bar_(Y).jpg"; touch-sd: 0px 0px 152px 4px; }
@spritesheet touch-ag-sheet { src: "../../../newui_menu_AG.jpg"; touch-ag: 4px 4px 8px 8px; }
@spritesheet touch-exp-sheet { src: "../../../newui_Exbar.jpg"; touch-exp: 0px 0px 6px 4px; }
`;

const slot = (state: '' | '-on' = '') => `decorator: ninepatch(touch-slot${state}, touch-slot${state}-in); border-image-width: 6px; border-width: 0;`;

const BUTTONS = `:is(
  .mh-top-btn, .mh-round-btn, .mh-circle-btn, .mh-power, .mh-macro-btn, .mh-chat-tab, .mh-sheet-btn, .mh-menu-group, .mh-menu-item,
  #touchBar button, #touchMore button, #touchRotate button, #touchInstall button, #touchFight button, #hnmoTouchAssign button, #windowFold, .mh-quest-tracker.collapsed .mh-quest-collapse
)`;
const PRESSED = ':is(:active, .on, .active, .mh-new, .hnmo-skill-selected, [aria-pressed="true"])';

const LOOK = `
/* html:root:root outweighs the places' rules of both files, whichever style comes first. The frame lies behind the
   icon and is a little see-through; the icon and the words are not. */
html:root:root ${BUTTONS} { background: none; border: 0; border-radius: 0; box-shadow: none; color: token(text-primary); isolation: isolate; }
html:root:root ${BUTTONS}:is(:active, .on, .active, [aria-pressed="true"]) { color: token(accent-gold); }
html:root:root ${BUTTONS}::before { content: ''; position: absolute; inset: 0; z-index: -1; opacity: 0.75; pointer-events: none; ${slot()} }
html:root:root ${BUTTONS}${PRESSED}::before { opacity: 0.9; ${slot('-on')} }
html:root:root :is(.mh-assign-hint, #hnmoTouchAssign, .mh-hero, .mh-targetbar, .mh-quest-tracker:not(.collapsed), .mh-chat, #mobileHudSheet, #touchInstall, #touchRotate .card), html:root:root .mh-minimap-body::after {
  border-radius: 0; box-shadow: none; decorator: ninepatch(touch-card, touch-card-in); border-image-width: 8px; border-width: 0;
}
html:root:root #touchRotate { decorator: image(touch-stone cover center center); }
html:root:root .mh-chat-resize { background: none; decorator: image(touch-maximize no-repeat center center); }
html:root:root .mh-avatar { background: none; border-radius: 0; box-shadow: none; ${slot()} }
html:root:root :is(.mh-bar, .mh-targetbar-track) { background: none; border-radius: 0; decorator: ninepatch(touch-gauge, touch-gauge-in); border-image-width: 3px 4px; border-width: 0; }
html:root:root :is(.mh-bar.hp .mh-bar-fill, .mh-targetbar-fill) { decorator: image(touch-hp); }
html:root:root .mh-bar.mp .mh-bar-fill { decorator: image(touch-mp); }
html:root:root .mh-bar.sd .mh-bar-fill { decorator: image(touch-sd); }
html:root:root .mh-bar.ag .mh-bar-fill { decorator: image(touch-ag); }
html:root:root .mh-exp-fill { decorator: image(touch-exp repeat-x left center); background-size: auto 100%; }
${(Object.keys(ICONS) as TouchIcon[]).map((name) => `.touch-icon[data-icon="${name}"] { decorator: image(touch-${name} no-repeat center center); }`).join('\n')}
html:root:root .touch-icon { background-size: contain; }
`;

/** Sizes of the icons; the buttons' sizes and places are with the controls. */
const LAYOUT = `
/* The mini map fills its frame: the frame lies over it. */
.mh-minimap-body::after { content: ''; position: absolute; inset: 0; pointer-events: none; }
/* The frame of a button is a layer in it (LOOK), so the button must be what the layer is measured by. */
html:root :is(.mh-circle-btn, .mh-power, .mh-macro-btn, .mh-chat-tab, .mh-sheet-btn, .mh-menu-group, .mh-menu-item, .mh-quest-collapse, #touchBar button, #touchMore button, #touchRotate button, #touchInstall button, #hnmoTouchAssign button) { position: relative; }
.touch-icon { display: block; flex: 0 0 auto; width: 24px; height: 24px; pointer-events: none; }
/* The stick: the light pictures of the game's aim marks, white on nothing. */
.mh-stick { background: var(--touch-stick-arrows) center / 92% no-repeat, var(--touch-stick-ring) center / 100% 100% no-repeat; }
.mh-stick-knob { background: var(--touch-stick-knob) center / contain no-repeat; }
#touchFight .fight .touch-icon { width: 46px; height: 40px; }
.touch-target-mark { display: block; width: 28px; height: 28px; background: var(--touch-target-mark) center / contain no-repeat; pointer-events: none; }
`;

/** Pictures of light on black (the game adds them to the scene): on the page the black is see-through. */
const LIGHT_PICTURES: Readonly<Record<string, string>> = {
  '--touch-stick-ring': 'Magic_Ground1.jpg',
  '--touch-stick-arrows': 'cursorpin02.jpg',
  '--touch-stick-knob': 'guild_ring01.jpg',
  '--touch-target-mark': 'cursorpin02.jpg',
};

/** Turns brightness into opacity, as adding the picture's light to the scene does. */
export function lightToAlpha(pixels: Uint8ClampedArray): void {
  for (let i = 0; i < pixels.length; i += 4) {
    const light = Math.max(pixels[i], pixels[i + 1], pixels[i + 2]);
    if (light > 0) for (let c = 0; c < 3; c++) pixels[i + c] = pixels[i + c] * 255 / light;
    pixels[i + 3] = light;
  }
}

async function setLightPictures(): Promise<{ complete: boolean }> {
  const done = await Promise.all(Object.entries(LIGHT_PICTURES).map(async ([variable, file]) => {
    const image = await loadImage(`/data/Effect/${file}`);
    if (!image) return false;
    const canvas = document.createElement('canvas');
    canvas.width = image.width;
    canvas.height = image.height;
    const context = canvas.getContext('2d');
    if (!context) return false;
    context.drawImage(image, 0, 0);
    const data = context.getImageData(0, 0, canvas.width, canvas.height);
    lightToAlpha(data.data);
    context.putImageData(data, 0, 0);
    document.documentElement.style.setProperty(variable, `url("${canvas.toDataURL('image/png')}")`);
    return true;
  }));
  return { complete: done.every(Boolean) };
}

let started = false;

/** Gives the touch controls their pictures as soon as they are loaded; until then the buttons are plain. */
export function ensureTouchArt(): void {
  if (started) return;
  started = true;
  const layout = document.createElement('style');
  layout.textContent = LAYOUT;
  document.head.append(layout, gameArtStyle(PICTURES + LOOK));
  const load = () => setLightPictures().catch(() => ({ complete: false }));
  void load().then((result) => { if (!result.complete) void completeLater(load, () => layout.isConnected, () => undefined); });
}
