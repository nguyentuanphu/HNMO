// Level and class of a character, in parts: the translator (i18n.ts) works text by text, and in "Level 1 Dark Wizard"
// as one text it only knows "Level …", so the class name stayed English.

/** "Level 1 Dark Wizard" for a character button, as HTML; the class name is one of the game's own. */
export function levelAndClass(level: number, className: string): string {
  return `<span>Level ${level}</span> <span>${className}</span>`;
}

/** "Lv 1 · Dark Wizard" for the label on the stage; what isn't known is left out. */
export function stageInfo(level: number | undefined, className: string | undefined): Text[] {
  const parts = [level === undefined ? '' : `Lv ${level}`, className ?? ''].filter(Boolean);
  return parts.flatMap((part, index) => (index ? [' · ', part] : [part])).map((text) => document.createTextNode(text));
}
