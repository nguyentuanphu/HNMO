// RCSS lengths in the units of the web's interface documents (rml.ts rcssToCss).

/**
 * Every rem length of an RCSS text in the document's rem. In RmlUi a rem is the document's root font size (the native
 * text size for "native-text" documents, RmlNativeText); a document on the page sits in a shadow root with no root of
 * its own, so its rem is the variable --rml-rem that rml.ts sets when the document opens. A signed length counts as
 * well ("margin-top: -6rem", "translate(-3rem, +2rem)"), also inside shorthands, lists and calc(); a rem that belongs
 * to a longer word ("w-6rem", "x6rem", "1.5.6rem") is left alone.
 */
export function remToDocumentRem(text: string): string {
  return text.replace(/(?<![\w.-])([-+]?)(\d*\.?\d+)rem\b/g, (_, sign: string, value: string) => `calc(${sign === '-' ? '-' : ''}${value} * var(--rml-rem, 12px))`);
}

/**
 * "calc(100vh - 210px)": the screen less some of the document's units. RmlUi counts both in the document's scale; on
 * the page the document is scaled as a whole (--root-scale), so the screen's part is divided by that scale.
 */
export function screenLessDocument(text: string): string {
  return text.replace(/calc\(100(v[hw]) - (\d+px)\)/g, 'calc(100$1 / var(--root-scale, 1) - $2)');
}

/** One decorator of an RCSS list: its kind, its arguments and the box it is painted on ("" for the usual one). */
export interface DecoratorPart { kind: string; args: string; area: string }

/** The decorators of a "decorator:" value, the uppermost first, as in CSS. */
export function decoratorList(value: string): DecoratorPart[] {
  return [...value.matchAll(/([\w-]+)\(([^()]*)\)\s*((?:border|padding|content)-box)?/g)]
    .map(([, kind, args, area]) => ({ kind, args, area: area ?? '' }));
}

/** The layers of a "background: ...;" declaration, each on the given paint area. */
export function onPaintArea(background: string, area: string): string {
  return background.replace(/^background:\s*|\s*;\s*$/g, '').replace(/,(?![^(]*\))/g, area ? ` ${area},` : ',') + (area ? ` ${area}` : '');
}

/**
 * RmlUi's tiled-horizontal decorator as a CSS background: the two ends at their own widths, the middle stretched
 * between them. It never lies under the ends, whose transparent edges would show it.
 */
export function tiledHorizontalCss(urls: readonly (string | null)[], leftWidth: number, rightWidth: number): string {
  const [left, middle, right] = urls;
  return `background: ${cssUrl(left)} left top / ${leftWidth}px 100% no-repeat, ${cssUrl(right)} right top / ${rightWidth}px 100% no-repeat,`
    + ` ${cssUrl(middle)} ${leftWidth}px top / calc(100% - ${leftWidth + rightWidth}px) 100% no-repeat;`;
}

/** A picture as a CSS image; one that isn't there (or didn't load) is left out, so the page never asks for a file "null". */
export function cssUrl(url: string | null | undefined): string {
  return url ? `url("${url}")` : 'none';
}

/** Parses an RCSS @spritesheet resolution value such as "4x" or "2" into a positive scale factor (default 1). */
export function parseSpriteResolution(raw: string): number {
  const n = Number.parseFloat(raw.trim().replace(/x$/i, ''));
  return Number.isFinite(n) && n > 0 ? n : 1;
}

/** Scales ninepatch CSS border-width values down by the spritesheet resolution while keeping slice rects in image px. */
export function ninepatchBorderWidths(
  top: number,
  right: number,
  bottom: number,
  left: number,
  resolution = 1,
): [number, number, number, number] {
  const scale = Number.isFinite(resolution) && resolution > 0 ? resolution : 1;
  const fmt = (v: number) => Math.round((v / scale) * 100) / 100;
  return [fmt(top), fmt(right), fmt(bottom), fmt(left)];
}

/** Converts an RCSS image-color hex/rgb tint into a CSS filter declaration so durability and stone tints render on web. */
export function imageColorCss(raw: string): string {
  const v = raw.trim().toLowerCase();
  if (!v || v === 'white' || v === '#fff' || v === '#ffffff') return '';
  let r = 255, g = 255, b = 255;
  const hex = /^#([0-9a-f]{3}|[0-9a-f]{6})$/i.exec(v);
  if (hex) {
    const h = hex[1]!.length === 3
      ? hex[1]!.split('').map((c) => c + c).join('')
      : hex[1]!;
    r = Number.parseInt(h.slice(0, 2), 16);
    g = Number.parseInt(h.slice(2, 4), 16);
    b = Number.parseInt(h.slice(4, 6), 16);
  } else {
    const rgb = /^rgba?\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)/.exec(v);
    if (!rgb) return '';
    r = Math.min(255, Number(rgb[1]));
    g = Math.min(255, Number(rgb[2]));
    b = Math.min(255, Number(rgb[3]));
  }
  if (r === 255 && g === 255 && b === 255) return '';

  const rn = r / 255, gn = g / 255, bn = b / 255;
  const max = Math.max(rn, gn, bn);
  const min = Math.min(rn, gn, bn);
  const delta = max - min;
  const brightness = Math.max(0.15, Math.min(1.5, (rn * 0.299 + gn * 0.587 + bn * 0.114) / 0.65));

  // Neutral / low-saturation tint (e.g., #9e9286 stone darkening) -> brightness only.
  if (delta < 0.12) {
    const avg = Math.max(0.15, Math.min(1, (rn + gn + bn) / 3));
    return `filter: brightness(${avg.toFixed(2)});`;
  }

  let hue = 0;
  if (max === rn) hue = (((gn - bn) / delta) % 6) * 60;
  else if (max === gn) hue = ((bn - rn) / delta + 2) * 60;
  else hue = ((rn - gn) / delta + 4) * 60;
  if (hue < 0) hue += 360;

  // CSS sepia(1) base hue is roughly 38 deg; shift relative to that.
  let hueRotate = hue - 38;
  if (hueRotate > 180) hueRotate -= 360;
  if (hueRotate < -180) hueRotate += 360;
  const sat = max === 0 ? 0 : delta / max;
  const saturate = Math.max(1, Math.min(8, 1 + sat * 5));

  return `filter: sepia(1) saturate(${saturate.toFixed(2)}) hue-rotate(${Math.round(hueRotate)}deg) brightness(${brightness.toFixed(2)});`;
}
