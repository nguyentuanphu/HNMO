import { claimHostFromHash } from './hostClaim.js';

claimHostFromHash();

interface RecoveryStrings {
  title: string;
  restart: string;
  showLog: string;
  hideLog: string;
  downloadLog: string;
  open: string;
  online: string;
  offline: string;
  restarting: string;
  unavailable: string;
  reasonPrefix: string;
  noLog: string;
  untrusted: string;
  lang: string;
  credit: string;
}

interface ControlStatus {
  launcherEnabled?: boolean;
  isLaunching?: boolean;
  adminPanel?: boolean;
  adminUrl?: string;
  lastError?: string;
  gameServerDownReason?: string;
}

const strings: Record<'en' | 'vi', RecoveryStrings> = {
  en: {
    title: 'Admin panel rescue',
    restart: 'Restart',
    showLog: 'Show the log',
    hideLog: 'Hide the log',
    downloadLog: 'Download log',
    open: 'Open admin panel',
    online: 'Admin panel is available. Opening Server control…',
    offline: 'The admin panel could not start or is offline.',
    restarting: 'Restarting services…',
    unavailable: 'Unable to contact the launcher.',
    reasonPrefix: 'Why: ',
    noLog: 'No log lines yet.',
    untrusted: 'Open HNMO from the HNMO icon next to the clock → Open admin panel.',
    lang: 'Language',
    credit: 'Powered by HNMO, developed by HenryN · HNMO Developments only develops the software; this server is run by its host.',
  },
  vi: {
    title: 'Khôi phục trang quản trị',
    restart: 'Khởi động lại',
    showLog: 'Xem nhật ký',
    hideLog: 'Ẩn nhật ký',
    downloadLog: 'Tải nhật ký',
    open: 'Mở trang quản trị',
    online: 'Trang quản trị đã sẵn sàng. Đang mở Điều khiển máy chủ…',
    offline: 'Trang quản trị không khởi động được hoặc đang tắt.',
    restarting: 'Đang khởi động lại dịch vụ…',
    unavailable: 'Không liên hệ được trình khởi chạy.',
    reasonPrefix: 'Lý do: ',
    noLog: 'Chưa có dòng nhật ký nào.',
    untrusted: 'Mở HNMO từ biểu tượng HNMO cạnh đồng hồ → Mở trang quản trị.',
    lang: 'Ngôn ngữ',
    credit: 'Vận hành bởi HNMO, phát triển bởi HenryN · HNMO Developments chỉ phát triển phần mềm; máy chủ này do chủ máy chủ vận hành.',
  },
};

const language = document.getElementById('language') as HTMLSelectElement;
const navLang = navigator.language.slice(0, 2);
language.value = navLang === 'vi' || navLang === 'en' ? navLang : 'en';
const heading = document.getElementById('heading')!;
const untrustedCard = document.getElementById('untrustedCard')!;
const actions = document.getElementById('actions')!;
const restart = document.getElementById('restart') as HTMLButtonElement;
const showLog = document.getElementById('showLog') as HTMLButtonElement;
const downloadLog = document.getElementById('downloadLog') as HTMLAnchorElement;
const statusEl = document.getElementById('status')!;
const reason = document.getElementById('reason')!;
const admin = document.getElementById('admin') as HTMLAnchorElement;
const logView = document.getElementById('logView')!;
const rescueFooter = document.getElementById('hnmo-dev-credit');
let logVisible = false;
let untrusted = false;

const RAW_HTTP_STATUS_RE = /\bHTTP\s+[45]\d{2}\b|\b(?:status|code|returned|answered|trả về|trả lời)\s+[45]\d{2}\b/i;

function isUntrustedStatus(status: number): boolean {
  return status === 401 || status === 403;
}

function sanitizeErrorText(raw: string | undefined, fallback: string): string {
  const trimmed = (raw ?? '').trim();
  if (!trimmed || RAW_HTTP_STATUS_RE.test(trimmed)) {
    return fallback;
  }
  return trimmed;
}

function showUntrusted(copy: RecoveryStrings): void {
  untrusted = true;
  untrustedCard.textContent = copy.untrusted;
  untrustedCard.hidden = false;
  statusEl.textContent = '';
  statusEl.hidden = true;
  reason.textContent = '';
  reason.hidden = true;
  actions.hidden = true;
  restart.disabled = true;
  restart.hidden = true;
  showLog.disabled = true;
  showLog.hidden = true;
  downloadLog.hidden = true;
  admin.hidden = true;
  logVisible = false;
  logView.textContent = '';
  logView.hidden = true;
}

function showControls(): void {
  untrusted = false;
  untrustedCard.hidden = true;
  statusEl.hidden = false;
  actions.hidden = false;
  restart.hidden = false;
  showLog.hidden = false;
}

function t(): RecoveryStrings {
  return language.value === 'vi' ? strings.vi : strings.en;
}

function applyCopy(copy: RecoveryStrings): void {
  document.documentElement.lang = language.value;
  language.setAttribute('aria-label', copy.lang);
  document.title = heading.textContent = copy.title;
  untrustedCard.textContent = copy.untrusted;
  restart.textContent = copy.restart;
  showLog.textContent = logVisible ? copy.hideLog : copy.showLog;
  downloadLog.textContent = copy.downloadLog;
  admin.textContent = copy.open;
  if (rescueFooter) rescueFooter.textContent = copy.credit;
}

async function loadLog(): Promise<void> {
  const copy = t();
  try {
    const res = await fetch('/api/control/logs?file=launcher.log', { cache: 'no-store' });
    if (isUntrustedStatus(res.status)) {
      showUntrusted(copy);
      return;
    }
    if (!res.ok) throw new Error();
    const data = (await res.json()) as { lines?: unknown };
    const lines = Array.isArray(data.lines) ? data.lines : [];
    logView.textContent = lines.length ? lines.join('\n') : copy.noLog;
  } catch {
    if (!untrusted) logView.textContent = copy.unavailable;
  }
}

async function refresh(): Promise<void> {
  const copy = t();
  applyCopy(copy);
  try {
    const response = await fetch('/api/control/status', { cache: 'no-store' });
    if (isUntrustedStatus(response.status)) {
      showUntrusted(copy);
      return;
    }
    if (!response.ok) throw new Error();
    const state = (await response.json()) as ControlStatus;
    showControls();
    restart.disabled = !state.launcherEnabled || !!state.isLaunching;
    showLog.disabled = false;
    downloadLog.hidden = false;
    admin.hidden = !state.adminPanel;
    if (state.adminPanel && state.adminUrl) {
      const target = new URL('/server-control', state.adminUrl).toString();
      admin.href = target;
      statusEl.textContent = copy.online;
      reason.hidden = true;
      location.replace(target);
      return;
    }
    statusEl.textContent = state.isLaunching ? copy.restarting : copy.offline;
    const rawWhy = state.lastError || state.gameServerDownReason || '';
    const why = rawWhy ? sanitizeErrorText(rawWhy, copy.offline) : '';
    if (why) {
      reason.textContent = copy.reasonPrefix + why;
      reason.hidden = false;
    } else {
      reason.hidden = true;
    }
    if (logVisible) await loadLog();
  } catch {
    if (untrusted) {
      showUntrusted(copy);
      return;
    }
    showControls();
    statusEl.textContent = copy.unavailable;
    reason.hidden = true;
    restart.disabled = true;
    showLog.disabled = true;
    downloadLog.hidden = true;
    admin.hidden = true;
  }
}

language.addEventListener('change', () => {
  applyCopy(t());
  void refresh();
});

restart.addEventListener('click', async () => {
  const copy = t();
  restart.disabled = true;
  try {
    const response = await fetch('/api/control/restart', { method: 'POST' });
    if (isUntrustedStatus(response.status)) {
      showUntrusted(copy);
      return;
    }
    const data = (await response.json().catch(() => ({}))) as { operationId?: string; state?: string; error?: string };
    if (!response.ok || data.state === 'failed') {
      throw new Error(sanitizeErrorText(data.error, copy.unavailable));
    }

    statusEl.textContent = data.state === 'done' ? copy.online : copy.restarting;
    if (data.state === 'accepted' && data.operationId) {
      const deadline = Date.now() + 10 * 60 * 1000;
      while (Date.now() < deadline) {
        await new Promise((r) => setTimeout(r, 500));
        const opRes = await fetch(`/api/control/operations/${encodeURIComponent(data.operationId)}`, { cache: 'no-store' });
        if (isUntrustedStatus(opRes.status)) {
          showUntrusted(copy);
          return;
        }
        if (!opRes.ok) throw new Error(copy.unavailable);
        const op = (await opRes.json().catch(() => ({}))) as { state?: string; error?: string };
        if (op.state === 'done') {
          statusEl.textContent = copy.online;
          restart.disabled = false;
          void refresh();
          return;
        }
        if (op.state === 'failed') {
          throw new Error(sanitizeErrorText(op.error, copy.unavailable));
        }
      }
    } else {
      restart.disabled = false;
    }
  } catch (err) {
    if (!untrusted) {
      statusEl.textContent = sanitizeErrorText(err instanceof Error ? err.message : undefined, copy.unavailable);
      restart.disabled = false;
    }
  }
});

showLog.addEventListener('click', async () => {
  logVisible = !logVisible;
  logView.hidden = !logVisible;
  showLog.textContent = logVisible ? t().hideLog : t().showLog;
  if (logVisible) await loadLog();
});

void refresh();
setInterval(() => {
  void refresh();
}, 4000);
