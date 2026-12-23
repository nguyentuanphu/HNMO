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
 * RmlUi's tiled-horizontal decorator as a CSS background: the two ends at their own widths, the middle stretched
 * between them. It never lies under the ends, whose transparent edges would show it.
 */
export function tiledHorizontalCss(urls: readonly (string | null)[], leftWidth: number, rightWidth: number): string {
  const [left, middle, right] = urls;
  return `background: url("${left}") left top / ${leftWidth}px 100% no-repeat, url("${right}") right top / ${rightWidth}px 100% no-repeat,`
    + ` url("${middle}") ${leftWidth}px top / calc(100% - ${leftWidth + rightWidth}px) 100% no-repeat;`;
}
