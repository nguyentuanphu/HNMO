export type DownloadStatusLanguage = 'en' | 'vi';

export interface DownloadStatusState {
  client: boolean;
  clientMacos?: boolean;
  clientMacosComingSoon?: boolean;
  clientMacosMessage?: string | null;
  server: boolean;
  windows: boolean;
  macos: boolean;
  macosComingSoon: boolean;
  macosMessage: string | null;
  linux: boolean;
  autoUpdates: boolean;
}

export interface DownloadStatusNotice {
  clientPaused: boolean;
  macosComingSoon: boolean;
  text: string;
}

const DEFAULT_STATUS: DownloadStatusState = {
  client: true,
  clientMacos: false,
  clientMacosComingSoon: false,
  clientMacosMessage: null,
  server: true,
  windows: true,
  macos: true,
  macosComingSoon: false,
  macosMessage: null,
  linux: true,
  autoUpdates: true,
};

const LINK_SELECTOR = 'a[href="/download/client"], a#downloadDesktopLink, #desktopFallbackNotice a[data-pt="downloadDesktop"]';
const NOTE_SELECTOR = '[data-download-status-note]';

function cleanMessage(raw: unknown): string | null {
  if (typeof raw !== 'string') return null;
  const cleaned = raw.replace(/[\u0000-\u001F\u007F]/g, '').trim();
  return cleaned.length > 0 ? cleaned.slice(0, 200) : null;
}

/** Parses `/api/download-status` with fail-open defaults when missing or malformed. */
export function parseDownloadStatus(raw: unknown): DownloadStatusState {
  if (!raw || typeof raw !== 'object' || Array.isArray(raw)) {
    return { ...DEFAULT_STATUS };
  }

  const record = raw as Record<string, unknown>;
  const client = record.client !== false;
  const server = record.server !== false;
  const macosFlag = record.macos !== false;
  const macosComingSoon = record.macosComingSoon === true;
  const clientMacosComingSoon = record.clientMacosComingSoon === true;
  const clientMacos = client && macosFlag && !clientMacosComingSoon && record.clientMacos === true;
  return {
    client,
    clientMacos,
    clientMacosComingSoon,
    clientMacosMessage: clientMacosComingSoon ? (cleanMessage(record.clientMacosMessage) ?? 'macOS version coming soon') : null,
    server,
    windows: server && record.windows !== false,
    macos: server && macosFlag && !macosComingSoon,
    macosComingSoon,
    macosMessage: macosComingSoon ? (cleanMessage(record.macosMessage) ?? 'macOS version coming soon') : null,
    linux: server && record.linux !== false,
    autoUpdates: record.autoUpdates !== false,
  };
}

/** Formats the bilingual status note shown beside desktop download actions. */
export function formatDownloadStatusNotice(
  status: DownloadStatusState,
  lang: DownloadStatusLanguage,
): DownloadStatusNotice {
  const vi = lang === 'vi';
  const clientPaused = !status.client;
  const macosComingSoon = !status.clientMacos && (status.macosComingSoon || status.clientMacosComingSoon === true);

  if (clientPaused) {
    const base = vi
      ? 'Tải bản game cho máy tính tạm thời đang tạm dừng. Vui lòng thử lại sau hoặc chơi ngay trên trình duyệt.'
      : 'Desktop game client download is temporarily paused. Please try again later or play directly in your browser.';
    const macNote = macosComingSoon
      ? (vi ? ' Phiên bản macOS sắp ra mắt.' : ' macOS version coming soon.')
      : '';
    return { clientPaused: true, macosComingSoon, text: base + macNote };
  }

  if (macosComingSoon) {
    return {
      clientPaused: false,
      macosComingSoon: true,
      text: vi
        ? 'Bản máy tính (Windows x64) · Phiên bản macOS sắp ra mắt'
        : 'Desktop client (Windows x64) · macOS version coming soon',
    };
  }

  return { clientPaused: false, macosComingSoon: false, text: '' };
}

function resolveElementLanguage(doc: Document, noteEl: Element | null): DownloadStatusLanguage {
  const section = noteEl?.closest?.('#play');
  const activePlayLang = section?.querySelector?.('[data-play-lang][aria-pressed="true"]');
  const playLang = activePlayLang?.getAttribute('data-play-lang');
  if (playLang === 'vi' || playLang === 'en') {
    return playLang;
  }

  return doc.documentElement?.lang === 'vi' ? 'vi' : 'en';
}

function preventDisabledNavigation(event: Event): void {
  event.preventDefault();
}

/** Applies the download status flags to desktop client links and status notes in `doc`. */
export function applyDownloadStatus(
  doc: Document,
  status: DownloadStatusState,
  langOverride?: DownloadStatusLanguage,
): void {
  const links = doc.querySelectorAll<HTMLAnchorElement>(LINK_SELECTOR);
  for (const link of links) {
    if (!link.dataset.originalHref) {
      const currentHref = link.getAttribute('href');
      if (currentHref) link.dataset.originalHref = currentHref;
    }

    if (!status.client) {
      link.setAttribute('aria-disabled', 'true');
      link.setAttribute('tabindex', '-1');
      link.classList?.add('is-disabled');
      link.removeAttribute('href');
      link.style.opacity = '0.55';
      link.style.pointerEvents = 'none';
      if (!link.dataset.downloadPausedBound) {
        link.addEventListener('click', preventDisabledNavigation);
        link.dataset.downloadPausedBound = '1';
      }
    } else if (link.getAttribute('aria-disabled') === 'true') {
      link.removeAttribute('aria-disabled');
      link.removeAttribute('tabindex');
      link.classList?.remove('is-disabled');
      if (link.dataset.originalHref) {
        link.setAttribute('href', link.dataset.originalHref);
      }
      link.style.opacity = '';
      link.style.pointerEvents = '';
      if (link.dataset.downloadPausedBound) {
        link.removeEventListener('click', preventDisabledNavigation);
        delete link.dataset.downloadPausedBound;
      }
    }
  }

  const notes = doc.querySelectorAll<HTMLElement>(NOTE_SELECTOR);
  for (const note of notes) {
    const lang = langOverride ?? resolveElementLanguage(doc, note);
    const formatted = formatDownloadStatusNotice(status, lang);
    note.textContent = formatted.text;
    note.hidden = formatted.text.length === 0;
  }
}

/** Fetches `/api/download-status` when the page exposes desktop client links and keeps language synced. */
export function initDownloadStatus(
  fetchImpl: typeof fetch = globalThis.fetch,
  doc: Document = globalThis.document,
): void {
  if (!doc || typeof fetchImpl !== 'function') return;

  let currentStatus: DownloadStatusState | null = null;
  const run = (): void => {
    const hasTargets = doc.querySelector(NOTE_SELECTOR) || doc.querySelector(LINK_SELECTOR);
    if (!hasTargets) return;

    const reapply = (): void => {
      if (currentStatus) applyDownloadStatus(doc, currentStatus);
    };

    if (typeof MutationObserver === 'function' && doc.documentElement) {
      new MutationObserver(reapply).observe(doc.documentElement, { attributes: true, attributeFilter: ['lang'] });
    }

    doc.addEventListener('click', (event) => {
      const target = event.target instanceof Element ? event.target.closest('[data-play-lang], [data-site-language], #en, #vi') : null;
      if (target) {
        queueMicrotask(reapply);
      }
    });

    void fetchImpl('/api/download-status', { cache: 'no-store' })
      .then((response) => (response.ok ? response.json() : null))
      .then((payload) => {
        if (!payload || typeof payload !== 'object') return;
        currentStatus = parseDownloadStatus(payload);
        applyDownloadStatus(doc, currentStatus);
      })
      .catch(() => {
        // Fail open: keep existing links active when status is unavailable.
      });
  };

  if (doc.readyState === 'loading') {
    doc.addEventListener('DOMContentLoaded', run, { once: true });
  } else {
    run();
  }
}
