// Redacted diagnostic snapshot builder for Report a bug (Alt+B)
// (zero dependencies, strict TypeScript).

export const MAX_CONSOLE_ERRORS = 20;

export interface BugReportInput {
  clientVersion: string;
  realmName: string;
  seasonId: string;
  viewportWidth: number;
  viewportHeight: number;
  webglRenderer: string;
  language: 'en' | 'vi';
  recentErrors: readonly string[];
}

export interface BugReportSnapshot {
  clientVersion: string;
  realmName: string;
  seasonId: string;
  viewport: string;
  webglRenderer: string;
  language: 'en' | 'vi';
  recentErrors: string[];
  summaryLabel: string;
}

export const BUG_REPORT_LABELS = {
  en: {
    title: 'Report a bug (Alt+B)',
    summaryPrefix: 'Diagnostic snapshot ready',
  },
  vi: {
    title: 'Báo lỗi (Alt+B)',
    summaryPrefix: 'Bản chụp chẩn đoán đã sẵn sàng',
  },
} as const;

const BEARER_RE = /Authorization\s*:\s*Bearer\s+[A-Za-z0-9\-._~+/]+=*/gi;
const COOKIE_RE = /\b(?:Set-)?Cookie\s*:\s*[^\r\n]+/gi;
const SECRET_KV_RE = /\b(password|passwd|session|sessionid|token|hnmo_login_ticket|apikey|api_key|secret)\s*[:=]\s*[^\s;,&"']+/gi;
const EMAIL_RE = /[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}/g;

export function redactBugReportSecrets(raw: string): string {
  return raw
    .replace(BEARER_RE, 'Authorization: Bearer <redacted>')
    .replace(COOKIE_RE, 'Cookie: <redacted>')
    .replace(SECRET_KV_RE, (_match, key: string) => `${key}=<redacted>`)
    .replace(EMAIL_RE, '<email>');
}

export class ConsoleErrorRingBuffer {
  private readonly capacity: number;
  private entries: string[] = [];

  constructor(capacity = MAX_CONSOLE_ERRORS) {
    this.capacity = Math.max(1, capacity);
  }

  push(message: string): void {
    const clean = redactBugReportSecrets(message.trim());
    if (clean.length === 0) return;
    this.entries.push(clean);
    if (this.entries.length > this.capacity) {
      this.entries.splice(0, this.entries.length - this.capacity);
    }
  }

  snapshot(): string[] {
    return [...this.entries];
  }

  clear(): void {
    this.entries = [];
  }
}

export function buildBugReportSnapshot(input: BugReportInput): BugReportSnapshot {
  const sanitizedErrors = input.recentErrors
    .map((err) => redactBugReportSecrets(err.trim()))
    .filter((err) => err.length > 0)
    .slice(-MAX_CONSOLE_ERRORS);

  const lang = input.language === 'vi' ? 'vi' : 'en';
  const viewport = `${Math.max(0, Math.round(input.viewportWidth))}x${Math.max(0, Math.round(input.viewportHeight))}`;

  return {
    clientVersion: redactBugReportSecrets(input.clientVersion),
    realmName: redactBugReportSecrets(input.realmName),
    seasonId: input.seasonId,
    viewport,
    webglRenderer: redactBugReportSecrets(input.webglRenderer),
    language: lang,
    recentErrors: sanitizedErrors,
    summaryLabel: `${BUG_REPORT_LABELS[lang].summaryPrefix}: ${input.realmName} (${input.seasonId}, ${viewport}, ${sanitizedErrors.length} err)`,
  };
}
