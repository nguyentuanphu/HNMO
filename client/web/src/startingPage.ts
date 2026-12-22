import { claimHostFromHash } from './hostClaim.js';

// Kept only in module closure memory to hand off once to the loopback AdminPanel first-run setup page.
let pendingHostToken = claimHostFromHash();

interface StartingCopy {
  title: string;
  ready: string;
  failedTitle: string;
  lang: string;
  note: string;
  readyNote: string;
  elapsed: string;
  waiting: string;
  phases: Record<string, string>;
  errHead: string;
  errPublic: string;
  errLog: string;
  errLink: string;
  credit: string;
}

interface StartingProgress {
  percent?: number;
  ready?: boolean;
  failed?: boolean;
  phase?: string;
  text?: string;
  elapsedSeconds?: number;
  error?: string;
  logHint?: string;
  firstRun?: boolean;
  nextUrl?: string;
}

const STRINGS: Record<'en' | 'vi', StartingCopy> = {
  en: {
    title: '{name} is starting',
    ready: '{name} is ready',
    failedTitle: '{name} could not start',
    lang: 'VI',
    note: 'The first start can take several minutes (about 5). Later starts take about a minute. This page opens the game by itself when it is ready; you can keep it open.',
    readyNote: 'Opening now…',
    elapsed: 'Time so far',
    waiting: 'Waiting for HNMO…',
    phases: {
      preparing: 'Preparing',
      creatingDatabase: 'Creating the save game database',
      startingDatabase: 'Starting the database',
      startingServer: 'Setting up the game server',
      waitingPorts: 'Opening the connect server and the other ports',
      ready: 'Ready',
      failed: 'The start failed',
    },
    errHead: 'The start failed:',
    errPublic: 'The game could not start. The person who runs it has been shown the reason. Please try again later.',
    errLog: 'Logs: the {log} folder in the HNMO folder.',
    errLink: 'Open the admin panel',
    credit: 'Powered by HNMO, developed by HenryN · HNMO Developments only develops the software; this server is run by its host.',
  },
  vi: {
    title: '{name} đang khởi động',
    ready: '{name} đã sẵn sàng',
    failedTitle: '{name} không khởi động được',
    lang: 'EN',
    note: 'Lần khởi động đầu có thể mất vài phút (khoảng 5 phút). Các lần sau chỉ khoảng một phút. Trang này tự mở game khi đã xong; bạn cứ để nó mở.',
    readyNote: 'Đang mở…',
    elapsed: 'Đã chạy',
    waiting: 'Đang chờ HNMO…',
    phases: {
      preparing: 'Đang chuẩn bị',
      creatingDatabase: 'Đang tạo cơ sở dữ liệu lưu game',
      startingDatabase: 'Đang khởi động cơ sở dữ liệu',
      startingServer: 'Đang cài đặt máy chủ game',
      waitingPorts: 'Đang mở máy chủ kết nối và các cổng khác',
      ready: 'Sẵn sàng',
      failed: 'Khởi động thất bại',
    },
    errHead: 'Khởi động thất bại:',
    errPublic: 'Game không khởi động được. Người điều hành đã thấy lý do. Vui lòng thử lại sau.',
    errLog: 'Nhật ký: thư mục {log} trong thư mục HNMO.',
    errLink: 'Mở trang quản trị',
    credit: 'Vận hành bởi HNMO, phát triển bởi HenryN · HNMO Developments chỉ phát triển phần mềm; máy chủ này do chủ máy chủ vận hành.',
  },
};

const PROGRESS_URL = '/starting/progress';
const POLL_MS = 3000;
const DEFAULT_GAME_NAME = 'HenryN Mu Online';
const byId = <T extends HTMLElement = HTMLElement>(id: string): T | null => document.getElementById(id) as T | null;

function formatDisplayName(rawName: string): string {
  const trimmed = rawName.trim();
  if (!trimmed || /^hnmo$/i.test(trimmed) || trimmed.toLowerCase() === DEFAULT_GAME_NAME.toLowerCase()) {
    return 'HNMO';
  }
  if (/^HNMO\s+[\u2014-]\s+/i.test(trimmed)) {
    return trimmed;
  }
  return `HNMO — ${trimmed}`;
}

const initialTitle = byId('title')?.textContent?.trim() || '';
const initialMatch = /^HNMO\s+\u2014\s+(.+?)\s+is starting$/i.exec(initialTitle);
let gameName = initialMatch ? formatDisplayName(initialMatch[1]) : 'HNMO';
let lang: 'en' | 'vi' = 'en';
let last: StartingProgress | null = null;
let misses = 0;
let leaving = false;

try {
  const saved = localStorage.getItem('hnmo-starting-lang');
  if (saved === 'vi' || saved === 'en') {
    lang = saved;
  } else if ((navigator.language || '').toLowerCase().startsWith('vi')) {
    lang = 'vi';
  }
} catch {
  if ((navigator.language || '').toLowerCase().startsWith('vi')) {
    lang = 'vi';
  }
}

function t(): StartingCopy {
  return STRINGS[lang];
}

function fill(text: string): string {
  return text.replace('{name}', gameName);
}

function clock(seconds: number): string {
  const m = Math.floor(seconds / 60);
  const s = seconds % 60;
  return `${m}:${s < 10 ? '0' : ''}${s}`;
}

function isAllowedLoopbackAdminUrl(url: string): boolean {
  return /^http:\/\/(?:127\.0\.0\.1|localhost|\[::1\]):[0-9]{1,5}\/(?:create-host-account|server-control|login)$/.test(url);
}

function safeNext(url?: string): string {
  if (typeof url !== 'string') return '/';
  if (url.charAt(0) === '/' && url.charAt(1) !== '/' && url.charAt(1) !== '\\') return url;
  return isAllowedLoopbackAdminUrl(url) ? url : '/';
}

function render(): void {
  const s = t();
  document.documentElement.lang = lang;
  const langBtn = byId('langBtn');
  const noteEl = byId('note');
  const waitingEl = byId('waiting');
  if (langBtn) langBtn.textContent = s.lang;
  if (noteEl) noteEl.textContent = s.note;
  if (waitingEl) {
    waitingEl.textContent = s.waiting;
    waitingEl.hidden = misses < 2;
  }

  let title = fill(s.title);
  if (last) {
    const percent = Math.max(0, Math.min(100, (last.percent ?? 0) | 0));
    const fillEl = byId('fill');
    const barEl = byId('bar');
    const pctEl = byId('pct');
    const phaseEl = byId('phase');
    const elapsedEl = byId('elapsed');
    const errBox = byId('errBox');
    const errHead = byId('errHead');
    const errText = byId('errText');
    const errLog = byId('errLog');
    const errLink = byId<HTMLAnchorElement>('errLink');

    if (fillEl) {
      fillEl.style.width = `${percent}%`;
      fillEl.className = `fill${last.ready ? ' done' : last.failed ? ' bad' : ''}`;
    }
    barEl?.setAttribute('aria-valuenow', String(percent));
    if (pctEl) pctEl.textContent = `${percent}%`;
    if (phaseEl) phaseEl.textContent = (last.phase ? s.phases[last.phase] : undefined) || last.text || '';
    if (elapsedEl) elapsedEl.textContent = `${s.elapsed}: ${clock((last.elapsedSeconds ?? 0) | 0)}`;
    if (last.ready && noteEl) {
      title = fill(s.ready);
      noteEl.textContent = s.readyNote;
    }
    if (errBox) {
      if (last.failed) {
        title = fill(s.failedTitle);
        errBox.hidden = false;
        if (errHead) errHead.textContent = last.error ? s.errHead : s.errPublic;
        if (errText) {
          errText.hidden = !last.error;
          errText.textContent = last.error || '';
        }
        if (errLog) {
          errLog.hidden = !last.logHint;
          errLog.textContent = last.logHint ? s.errLog.replace('{log}', last.logHint) : '';
        }
        if (errLink) {
          errLink.textContent = s.errLink;
          errLink.href = safeNext(last.nextUrl);
          errLink.hidden = safeNext(last.nextUrl) === '/';
        }
      } else {
        errBox.hidden = true;
      }
    }
  }

  const titleEl = byId('title');
  if (titleEl) titleEl.textContent = title;
  document.title = title;
  const creditEl = byId('hnmo-dev-credit');
  if (creditEl) creditEl.textContent = s.credit;
}

function poll(): void {
  fetch(PROGRESS_URL, { cache: 'no-store', credentials: 'same-origin' })
    .then((r) => {
      if (!r.ok) throw new Error('progress_unavailable');
      return r.json() as Promise<StartingProgress>;
    })
    .then((info) => {
      last = info;
      misses = 0;
      render();
      if (info.ready && !leaving) {
        leaving = true;
        let target = safeNext(info.nextUrl);
        if (info.firstRun && isAllowedLoopbackAdminUrl(target) && target.endsWith('/create-host-account') && pendingHostToken) {
          target = `${target}#host=${pendingHostToken}`;
          pendingHostToken = null;
        }
        setTimeout(() => {
          window.location.replace(target);
        }, 800);
      }
    })
    .catch(() => {
      misses++;
      render();
    })
    .finally(() => {
      if (!leaving) {
        setTimeout(poll, POLL_MS);
      }
    });
}

byId('langBtn')?.addEventListener('click', () => {
  lang = lang === 'en' ? 'vi' : 'en';
  try {
    localStorage.setItem('hnmo-starting-lang', lang);
  } catch {
    // storage unavailable
  }
  render();
});

fetch('/game-name.json', { cache: 'no-store' })
  .then((r) => (r.ok ? (r.json() as Promise<{ name?: unknown }>) : null))
  .then((d) => {
    if (d && typeof d.name === 'string' && d.name.trim()) {
      const formatted = formatDisplayName(d.name);
      if (formatted !== 'HNMO' || gameName === 'HNMO') {
        gameName = formatted;
        render();
      }
    }
  })
  .catch(() => {
    // HNMO stays the name
  });

render();
poll();
