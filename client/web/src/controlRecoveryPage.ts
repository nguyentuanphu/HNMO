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
  interrupted: string;
  undo: string;
  undoing: string;
  undone: string;
  keep: string;
  keepConfirm: string;
  kept: string;
  lang: string;
  credit: string;
}

interface ControlStatus {
  launcherEnabled?: boolean;
  isLaunching?: boolean;
  adminPanel?: boolean;
  adminUrl?: string;
  restoreSnapshots?: { id: string; createdSydney?: string; canRollback?: boolean }[];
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
    interrupted: 'The last restore stopped halfway ({0}), so the realms can\'t start. Your data from before it is safe.',
    undo: 'Get my data back',
    undoing: 'Putting your data back… this can take a few minutes. Don\'t close HNMO.',
    undone: 'Your data from before the restore is back. Starting HNMO…',
    keep: 'Delete the rescue copy',
    keepConfirm: 'This deletes the copy of your game data from before the restore for good. HNMO then starts with the half-restored data. Delete it?',
    kept: 'The rescue copy is deleted.',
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
    interrupted: 'Lần khôi phục trước bị dừng giữa chừng ({0}) nên chưa bật được cụm nào. Dữ liệu trước đó vẫn còn.',
    undo: 'Lấy lại dữ liệu',
    undoing: 'Đang đưa dữ liệu cũ về… có thể mất vài phút. Đừng tắt HNMO.',
    undone: 'Đã lấy lại dữ liệu trước khi khôi phục. Đang bật HNMO…',
    keep: 'Xóa bản cứu',
    keepConfirm: 'Thao tác này xóa hẳn bản dữ liệu game trước khi khôi phục. HNMO sẽ chạy với dữ liệu mới khôi phục một nửa. Xóa chứ?',
    kept: 'Đã xóa bản cứu.',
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
const interrupted = document.getElementById('interruptedRestore')!;
const interruptedText = document.getElementById('interruptedText')!;
const undoRestore = document.getElementById('undoRestore') as HTMLButtonElement;
const keepCurrent = document.getElementById('keepCurrent') as HTMLButtonElement;
let logVisible = false;
let untrusted = false;
let interruptedId = '';
let interruptedTime = '';
let rescueBusy = false;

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
  interrupted.hidden = true;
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
  interruptedText.textContent = copy.interrupted.replace('{0}', interruptedTime);
  undoRestore.textContent = copy.undo;
  keepCurrent.textContent = copy.keep;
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

async function rescueAction(action: 'rollback' | 'discard'): Promise<void> {
  const copy = t();
  if (rescueBusy || !interruptedId || (action === 'discard' && !window.confirm(copy.keepConfirm))) return;
  rescueBusy = true;
  undoRestore.disabled = keepCurrent.disabled = restart.disabled = true;
  statusEl.textContent = action === 'rollback' ? copy.undoing : '';
  let done = false;
  try {
    const response = await fetch(`/api/control/restore-snapshots/${action}`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ snapshotId: interruptedId, confirm: action === 'discard' }),
    });
    if (isUntrustedStatus(response.status)) {
      showUntrusted(copy);
      return;
    }
    const data = (await response.json().catch(() => ({}))) as { ok?: boolean; message?: string };
    if (!response.ok || data.ok === false) throw new Error(sanitizeErrorText(data.message, copy.unavailable));
    done = true;
    interruptedId = '';
    interrupted.hidden = true;
    statusEl.textContent = action === 'rollback' ? copy.undone : copy.kept;
  } catch (err) {
    statusEl.textContent = sanitizeErrorText(err instanceof Error ? err.message : undefined, copy.unavailable);
  } finally {
    rescueBusy = false;
    undoRestore.disabled = keepCurrent.disabled = restart.disabled = false;
  }
  if (done && action === 'rollback') restart.click();
}

async function refresh(): Promise<void> {
  // The text of a running or failed rescue stays until the host does something.
  if (rescueBusy) return;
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
    const pending = state.restoreSnapshots?.find((s) => s.canRollback);
    interruptedId = pending?.id ?? '';
    interruptedTime = pending?.createdSydney ?? '';
    interruptedText.textContent = copy.interrupted.replace('{0}', interruptedTime);
    interrupted.hidden = !pending;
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

undoRestore.addEventListener('click', () => void rescueAction('rollback'));
keepCurrent.addEventListener('click', () => void rescueAction('discard'));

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
