// Safe text sanitization, control/bidi stripping, length clamping, and HTML escaping
// for chat, whisper, guild/party messages, character/guild names, and server notices (strict TS).

export const DEFAULT_MAX_CHAT_LENGTH = 256;
export const DEFAULT_MAX_NAME_LENGTH = 16;
export const DEFAULT_MAX_NOTICE_LENGTH = 512;

// ASCII C0/C1 control chars + Unicode directional formatting/override/isolate characters.
const CONTROL_AND_BIDI_RE = /[\u0000-\u001F\u007F-\u009F\u061C\u200E\u200F\u202A-\u202E\u2066-\u2069]/g;

export function stripControlAndBidi(raw: string): string {
  return raw.replace(CONTROL_AND_BIDI_RE, '');
}

export function escapeHtmlText(raw: string): string {
  return raw
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;')
    .replaceAll("'", '&#39;');
}

function clampCodePoints(text: string, maxLength: number): string {
  if (maxLength <= 0) return '';
  if (text.length <= maxLength) return text;
  // Avoid splitting a UTF-16 surrogate pair across the truncation boundary.
  const sliced = text.slice(0, maxLength);
  const last = sliced.charCodeAt(sliced.length - 1);
  if (last >= 0xd800 && last <= 0xdbff) {
    return sliced.slice(0, -1);
  }
  return sliced;
}

export function sanitizeChatText(
  raw: string | null | undefined,
  maxLength = DEFAULT_MAX_CHAT_LENGTH,
): string {
  if (typeof raw !== 'string') return '';
  const flattened = raw.replace(/\r?\n/g, ' ');
  return clampCodePoints(stripControlAndBidi(flattened).trim(), maxLength);
}

export function sanitizeEntityName(
  raw: string | null | undefined,
  maxLength = DEFAULT_MAX_NAME_LENGTH,
): string {
  return sanitizeChatText(raw, maxLength);
}

export function sanitizeServerNotice(
  raw: string | null | undefined,
  maxLength = DEFAULT_MAX_NOTICE_LENGTH,
): string {
  return sanitizeChatText(raw, maxLength);
}

export function formatSafeChatLine(sender: string | null | undefined, message: string | null | undefined): string {
  const safeSender = sanitizeEntityName(sender);
  const safeMessage = sanitizeChatText(message);
  return safeSender.length > 0 ? `${safeSender}: ${safeMessage}` : safeMessage;
}
