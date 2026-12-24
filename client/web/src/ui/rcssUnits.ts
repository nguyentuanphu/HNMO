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
