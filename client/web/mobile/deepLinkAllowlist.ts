/**
 * Strict `hnmo://` deep-link validator aligned with `deepLinkConfig`
 * in `mobile-hud-and-power-saver.schema.json`.
 *
 * Zero dependencies; rejects open redirects, non-HTTPS target URLs, raw IP
 * literals, credentials/tokens in URLs, and strips unrecognized query params.
 */

export type AllowedDeepLinkRoute = 'connect' | 'server-bookmark' | 'arena-invite' | 'planner';

export interface DeepLinkValidationOptions {
  allowedHostSuffixes?: readonly string[];
  maxUrlLength?: number;
}

export type DeepLinkRejectReason =
  | 'empty'
  | 'too-long'
  | 'invalid-scheme'
  | 'invalid-url'
  | 'disallowed-route'
  | 'credentials-in-url'
  | 'open-redirect'
  | 'insecure-target-url'
  | 'raw-ip-literal'
  | 'host-not-allowlisted';

export interface DeepLinkValidationResult {
  ok: boolean;
  route?: AllowedDeepLinkRoute;
  params?: Record<string, string>;
  requiresUserConfirmation?: boolean;
  reason?: DeepLinkRejectReason;
  message: { en: string; vi: string };
}

export const DEEP_LINK_SCHEME = 'hnmo';
export const DEEP_LINK_URI_PREFIX = 'hnmo://';
export const DEEP_LINK_MAX_URL_LENGTH = 512;

export const ALLOWED_DEEP_LINK_ROUTES: readonly AllowedDeepLinkRoute[] = [
  'connect',
  'server-bookmark',
  'arena-invite',
  'planner',
];

const REDIRECT_PARAM_NAMES = new Set(['redirect', 'next', 'return', 'returnurl', 'goto', 'callback', 'continue']);
const CREDENTIAL_PARAM_NAMES = new Set([
  'token',
  'ticket',
  'password',
  'passwd',
  'secret',
  'apikey',
  'api_key',
  'auth',
  'authorization',
  'session',
  'sessionid',
  'code',
  'hnmo_login_ticket',
]);

const ROUTE_ALLOWED_PARAMS: Readonly<Record<AllowedDeepLinkRoute, ReadonlySet<string>>> = Object.freeze({
  connect: new Set(['host', 'url', 'realm']),
  'server-bookmark': new Set(['host', 'url', 'name', 'realm']),
  'arena-invite': new Set(['host', 'url', 'realm', 'room']),
  planner: new Set(['code', 'class', 'realm']),
});

const DNS_HOSTNAME_RE = /^([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z][a-z0-9-]{0,61}[a-z0-9]$/;
const IPV4_LITERAL_RE = /^\d{1,3}(\.\d{1,3}){3}$/;

function isRawIpLiteral(hostname: string): boolean {
  const lower = hostname.toLowerCase().trim();
  if (!lower) return false;
  if (IPV4_LITERAL_RE.test(lower)) return true;
  if (lower.startsWith('[') && lower.endsWith(']')) return true;
  if (lower.includes(':')) return true;
  return false;
}

function isAllowedDnsHost(hostname: string, suffixes: readonly string[]): boolean {
  const lower = hostname.toLowerCase().trim();
  if (!DNS_HOSTNAME_RE.test(lower)) return false;
  if (suffixes.length === 0) return true;
  return suffixes.some((rawSuffix) => {
    const suffix = rawSuffix.toLowerCase().trim();
    return lower === suffix || lower.endsWith(`.${suffix}`);
  });
}

function fail(reason: DeepLinkRejectReason, en: string, vi: string): DeepLinkValidationResult {
  return { ok: false, reason, message: { en, vi } };
}

export function validateHnmoDeepLink(
  rawUrl: string,
  options: DeepLinkValidationOptions = {},
): DeepLinkValidationResult {
  const trimmed = String(rawUrl ?? '').trim();
  if (!trimmed) {
    return fail('empty', 'Deep link is empty.', 'Liên kết mở nhanh bị trống.');
  }

  const maxLen = Math.min(2048, Math.max(64, options.maxUrlLength ?? DEEP_LINK_MAX_URL_LENGTH));
  if (trimmed.length > maxLen) {
    return fail('too-long', 'Deep link exceeds maximum length.', 'Liên kết vượt quá độ dài cho phép.');
  }

  if (!trimmed.toLowerCase().startsWith(DEEP_LINK_URI_PREFIX)) {
    return fail('invalid-scheme', 'Only hnmo:// deep links are accepted.', 'Chỉ chấp nhận liên kết hnmo://.');
  }

  let parsed: URL;
  try {
    parsed = new URL(trimmed);
  } catch {
    return fail('invalid-url', 'Malformed hnmo:// deep link.', 'Liên kết hnmo:// không đúng định dạng.');
  }

  if (parsed.protocol !== `${DEEP_LINK_SCHEME}:`) {
    return fail('invalid-scheme', 'Only hnmo:// deep links are accepted.', 'Chỉ chấp nhận liên kết hnmo://.');
  }

  if (parsed.username || parsed.password) {
    return fail('credentials-in-url', 'Credentials are forbidden in deep links.', 'Không được chứa thông tin đăng nhập trong liên kết.');
  }

  const route = parsed.hostname.toLowerCase() as AllowedDeepLinkRoute;
  if (!ALLOWED_DEEP_LINK_ROUTES.includes(route)) {
    return fail('disallowed-route', `Unsupported deep-link route: ${route || '(empty)'}.`, 'Đường dẫn liên kết không được hỗ trợ.');
  }

  // Reject any credential-like token anywhere in path segments.
  const lowerPath = parsed.pathname.toLowerCase();
  if (lowerPath.includes('token=') || lowerPath.includes('ticket=') || lowerPath.includes('password=')) {
    return fail('credentials-in-url', 'Tokens or passwords are forbidden in deep links.', 'Không được chứa mã phiên hoặc mật khẩu trong liên kết.');
  }

  const allowedParams = ROUTE_ALLOWED_PARAMS[route];
  const suffixes = options.allowedHostSuffixes ?? [];
  const sanitizedParams: Record<string, string> = {};

  for (const [rawKey, rawVal] of parsed.searchParams.entries()) {
    const key = rawKey.toLowerCase();
    const val = rawVal.trim();

    if (REDIRECT_PARAM_NAMES.has(key)) {
      return fail('open-redirect', 'Redirect parameters are rejected.', 'Tham số chuyển hướng bị từ chối.');
    }

    // Never allow credentials/tokens in query params (except planner's `hnmo-b1.` share code).
    if (CREDENTIAL_PARAM_NAMES.has(key) && !(route === 'planner' && key === 'code')) {
      return fail('credentials-in-url', 'Credentials or tokens are forbidden in deep links.', 'Không được chứa thông tin đăng nhập hoặc token trong liên kết.');
    }

    // Strip unrecognized query params per stripUnrecognizedQueryParams: true.
    if (!allowedParams.has(key)) {
      continue;
    }

    if (key === 'url') {
      let target: URL;
      try {
        target = new URL(val);
      } catch {
        return fail('insecure-target-url', 'Target server URL is invalid.', 'Địa chỉ máy chủ không hợp lệ.');
      }
      if (target.protocol !== 'https:') {
        return fail('insecure-target-url', 'Target server URL must use HTTPS.', 'Địa chỉ máy chủ bắt buộc dùng HTTPS.');
      }
      if (target.username || target.password) {
        return fail('credentials-in-url', 'Credentials are forbidden in target URL.', 'Không được chứa thông tin đăng nhập trong địa chỉ máy chủ.');
      }
      if (isRawIpLiteral(target.hostname)) {
        return fail('raw-ip-literal', 'Raw IP addresses are not allowed in deep links.', 'Không cho phép địa chỉ IP trực tiếp trong liên kết.');
      }
      if (!isAllowedDnsHost(target.hostname, suffixes)) {
        return fail('host-not-allowlisted', 'Server hostname is not valid or not allowlisted.', 'Tên miền máy chủ không hợp lệ hoặc chưa được cho phép.');
      }
      sanitizedParams.url = target.toString();
      continue;
    }

    if (key === 'host') {
      if (isRawIpLiteral(val)) {
        return fail('raw-ip-literal', 'Raw IP addresses are not allowed in deep links.', 'Không cho phép địa chỉ IP trực tiếp trong liên kết.');
      }
      if (!isAllowedDnsHost(val, suffixes)) {
        return fail('host-not-allowlisted', 'Server hostname is not valid or not allowlisted.', 'Tên miền máy chủ không hợp lệ hoặc chưa được cho phép.');
      }
      sanitizedParams.host = val.toLowerCase();
      continue;
    }

    // Reject nested schemes in any other parameter.
    if (/^[a-z][a-z0-9+.-]*:\/\//i.test(val)) {
      return fail('open-redirect', 'Nested URL schemes are rejected.', 'Không cho phép lồng giao thức URL trong liên kết.');
    }

    sanitizedParams[key] = val.slice(0, 128);
  }

  return {
    ok: true,
    route,
    params: sanitizedParams,
    requiresUserConfirmation: suffixes.length === 0 && Boolean(sanitizedParams.host || sanitizedParams.url),
    message: {
      en: 'Deep link accepted.',
      vi: 'Liên kết hợp lệ.',
    },
  };
}
