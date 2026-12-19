import { resolveDesktopLaunchTarget, type LauncherInfoSummary } from './desktopLaunch.js';
import { applyDesktopDownloadLinks } from './desktopLaunch.js';

const PLAY_TEXT: Record<'en' | 'vi', Record<string, string>> = {
  en: {
    title: 'Play in browser',
    intro: 'Sign in here once, then click Play now to open the game straight at server selection without typing your password again.',
    account: 'Account name',
    password: 'Password',
    login: 'Sign in',
    signedInAs: 'Signed in as',
    playNow: 'Play now',
    signOut: 'Sign out',
    backToLauncher: 'Back to the launcher',
    playDesktop: 'Play on desktop',
    downloadDesktop: 'Get the desktop client',
    seasonLabel: 'Season',
    pressDesktopAgain: 'then press Play on desktop again.',
    signedInMsg: 'Signed in. Click Play now to enter the game.',
    loginWrong: 'Wrong account name or password.',
    blocked: 'This account is blocked.',
    busy: 'Too many requests from your address. Wait a minute.',
    setup: "The website isn't connected yet. On the host computer: open the admin panel (the private address on /control), API keys, create an Operator + CashShop key and paste it at localhost:8080/account.html.",
    server: "The game server didn't answer. Try again later.",
  },
  vi: {
    title: 'Chơi trên trình duyệt',
    intro: 'Đăng nhập tại đây một lần, rồi bấm Chơi ngay để vào thẳng phần chọn máy chủ mà không cần nhập lại mật khẩu.',
    account: 'Tên tài khoản',
    password: 'Mật khẩu',
    login: 'Đăng nhập',
    signedInAs: 'Đang đăng nhập:',
    playNow: 'Chơi ngay',
    signOut: 'Đăng xuất',
    backToLauncher: 'Quay lại trình khởi chạy',
    playDesktop: 'Chơi trên máy tính',
    downloadDesktop: 'Tải game máy tính',
    seasonLabel: 'Phiên bản',
    pressDesktopAgain: 'sau đó bấm Chơi trên máy tính lại.',
    signedInMsg: 'Đã đăng nhập. Bấm Chơi ngay để vào game.',
    loginWrong: 'Sai tên tài khoản hoặc mật khẩu.',
    blocked: 'Tài khoản này đang bị khóa.',
    busy: 'Quá nhiều yêu cầu từ địa chỉ của bạn. Hãy đợi một phút.',
    setup: 'Trang web chưa được kết nối. Trên máy chủ: mở trang quản trị (địa chỉ riêng trên /control), mục API keys, tạo khóa Administrator rồi dán tại localhost:8080/account.html.',
    server: 'Máy chủ game không trả lời. Hãy thử lại sau.',
  },
};

const byId = <T extends HTMLElement = HTMLElement>(id: string): T => document.getElementById(id) as T;
let playLang: 'en' | 'vi' = (() => {
  try {
    return localStorage.getItem('hnmo.language') === 'vi' ? 'vi' : 'en';
  } catch {
    return 'en';
  }
})();
const pt = (k: string): string => (PLAY_TEXT[playLang] ?? PLAY_TEXT.en)[k] ?? k;

let signedInAccount: string | null = null;
let fallbackCreds: { loginName: string; password: string } | null = null;
let lastPlayStatus: { key: string; ok: boolean } | null = null;

function sayPlay(text: string, ok: boolean): void {
  const el = byId('playMessage');
  el.textContent = text;
  el.className = text ? `message ${ok ? 'ok' : 'error'}` : 'message';
}

function applyPlayLanguage(): void {
  for (const element of document.querySelectorAll<HTMLElement>('#play [data-pt]')) {
    const key = element.dataset.pt;
    if (key) element.textContent = pt(key);
  }
  const desktopSeasonEl = document.getElementById('desktopSeasonSelect');
  if (desktopSeasonEl) {
    desktopSeasonEl.setAttribute('aria-label', pt('seasonLabel'));
    desktopSeasonEl.title = pt('seasonLabel');
  }
  for (const b of document.querySelectorAll<HTMLElement>('[data-play-lang]')) {
    b.setAttribute('aria-pressed', String(b.dataset.playLang === playLang));
  }
  if (lastPlayStatus) sayPlay(pt(lastPlayStatus.key), lastPlayStatus.ok);
}

for (const b of document.querySelectorAll<HTMLElement>('[data-play-lang]')) {
  b.addEventListener('click', () => {
    playLang = b.dataset.playLang === 'vi' ? 'vi' : 'en';
    try {
      localStorage.setItem('hnmo.language', playLang);
    } catch {
      // storage unavailable
    }
    applyPlayLanguage();
  });
}

function showSignedIn(loginName: string, showNotice: boolean): void {
  signedInAccount = loginName;
  byId('playSignedName').textContent = loginName;
  byId('playLogin').hidden = true;
  byId('playSignedIn').hidden = false;
  if (showNotice) {
    lastPlayStatus = { key: 'signedInMsg', ok: true };
    sayPlay(pt('signedInMsg'), true);
  }
}

function showSignedOut(): void {
  signedInAccount = null;
  fallbackCreds = null;
  byId('playSignedIn').hidden = true;
  byId('playLogin').hidden = false;
  lastPlayStatus = null;
  sayPlay('', true);
}

async function restoreCookieSession(): Promise<void> {
  try {
    const sessionRes = await fetch('/portal/session', { cache: 'no-store', credentials: 'same-origin' });
    if (!sessionRes.ok) return;
    const sessionData = (await sessionRes.json().catch(() => ({}))) as { authenticated?: boolean };
    if (!sessionData.authenticated) return;

    const ovRes = await fetch('/portal/account/overview', {
      method: 'POST',
      credentials: 'same-origin',
      headers: { 'Content-Type': 'application/json', 'X-HNMO-Session': '1' },
      body: '{}',
      cache: 'no-store',
    });
    if (!ovRes.ok) return;
    const ov = (await ovRes.json().catch(() => ({}))) as { loginName?: string };
    if (ov.loginName) {
      showSignedIn(ov.loginName, false);
    }
  } catch {
    // stay on form
  }
}

async function requestTicketFromSession(): Promise<{ ticket?: string; loginName?: string; error?: string }> {
  const hasCookieSession = signedInAccount !== null && fallbackCreds === null;
  const response = await fetch('/portal/login-ticket', {
    method: 'POST',
    credentials: 'same-origin',
    headers: hasCookieSession
      ? { 'Content-Type': 'application/json', 'X-HNMO-Session': '1' }
      : { 'Content-Type': 'application/json' },
    body: JSON.stringify(hasCookieSession ? {} : (fallbackCreds ?? {})),
  });
  const data = (await response.json().catch(() => ({}))) as { ticket?: string; loginName?: string; error?: string };
  if (!response.ok) {
    const key =
      response.status === 401
        ? 'loginWrong'
        : response.status === 403
          ? 'blocked'
          : response.status === 429
            ? 'busy'
            : data.error === 'setup'
              ? 'setup'
              : 'server';
    throw new Error(key);
  }
  return data;
}

type LauncherInfoPayload = LauncherInfoSummary & { name?: string; serverId?: string };

async function fetchLauncherInfoAsync(): Promise<LauncherInfoPayload | null> {
  try {
    const res = await fetch('/api/website/launcher-info', { cache: 'no-store' });
    if (res.ok) {
      const info = (await res.json()) as LauncherInfoPayload;
      syncDesktopSeasonOptions(info);
      return info;
    }
  } catch {
    // offline fallback
  }

  return null;
}

function syncDesktopSeasonOptions(info: LauncherInfoPayload | null): void {
  const select = document.getElementById('desktopSeasonSelect') as HTMLSelectElement | null;
  if (!select) return;
  const list = Array.isArray(info?.seasons)
    ? info.seasons.filter((s) => s && typeof s.id === 'string' && s.online !== false)
    : [];
  if (list.length <= 1) {
    select.replaceChildren();
    select.hidden = true;
    return;
  }

  const currentValue = select.value;
  const resolved = resolveDesktopLaunchTarget(currentValue ? `?season=${encodeURIComponent(currentValue)}` : location.search, info);
  select.replaceChildren(
    ...list.map((s) => {
      const option = document.createElement('option');
      option.value = s.id;
      option.textContent = (s as { name?: string }).name || s.id;
      return option;
    }),
  );
  select.value = list.some((s) => s.id === resolved.season) ? resolved.season : list[0].id;
  select.hidden = false;
}

async function launchDesktopAsync(): Promise<void> {
  byId('desktopFallbackNotice').hidden = true;
  const info = await fetchLauncherInfoAsync();

  const host = location.hostname || 'localhost';
  const select = document.getElementById('desktopSeasonSelect') as HTMLSelectElement | null;
  const selected = select && !select.hidden && select.value ? select.value : '';
  const { season, port } = selected
    ? resolveDesktopLaunchTarget(`?season=${encodeURIComponent(selected)}`, info)
    : resolveDesktopLaunchTarget(location.search, info);
  applyDesktopDownloadLinks(document, season);
  const name = info?.name || document.title || 'HNMO Server';
  const serverId = info?.serverId || '';
  const params = new URLSearchParams({ host, port: String(port), name, season, url: location.origin });
  if (serverId) params.set('serverId', serverId);

  if (signedInAccount || fallbackCreds) {
    try {
      const useCookie = signedInAccount !== null && fallbackCreds === null;
      const ticketRes = await fetch('/portal/desktop-ticket', {
        method: 'POST',
        credentials: 'same-origin',
        cache: 'no-store',
        headers: useCookie
          ? { 'Content-Type': 'application/json', 'X-HNMO-Session': '1' }
          : { 'Content-Type': 'application/json' },
        body: JSON.stringify(
          useCookie
            ? { serverId: serverId || 'default', season }
            : {
                loginName: fallbackCreds!.loginName,
                password: fallbackCreds!.password,
                serverId: serverId || 'default',
                season,
              },
        ),
      });
      if (ticketRes.ok) {
        const ticketData = (await ticketRes.json()) as { ticket?: string; loginName?: string };
        if (ticketData?.ticket) {
          params.set('user', ticketData.loginName || signedInAccount || fallbackCreds?.loginName || '');
          params.set('ticket', ticketData.ticket);
        }
      }
    } catch {
      // ignore desktop ticket failure and launch bare protocol link
    }
  } else {
    try {
      const sessionRes = await fetch('/portal/session', { credentials: 'same-origin', cache: 'no-store' });
      const sessionData = (sessionRes.ok ? await sessionRes.json().catch(() => null) : null) as { authenticated?: boolean } | null;
      if (sessionData?.authenticated === true) {
        const ticketRes = await fetch('/portal/desktop-ticket', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json', 'X-HNMO-Session': '1' },
          credentials: 'same-origin',
          cache: 'no-store',
          body: JSON.stringify({
            serverId: serverId || 'default',
            season,
          }),
        });
        if (ticketRes.ok) {
          const ticketData = (await ticketRes.json().catch(() => null)) as { ticket?: string; loginName?: string } | null;
          if (ticketData?.ticket && ticketData?.loginName) {
            params.set('user', ticketData.loginName);
            params.set('ticket', ticketData.ticket);
          }
        }
      }
    } catch {
      // ignore desktop ticket failure and launch bare protocol link
    }
  }

  let handled = false;
  const markHandled = (): void => {
    handled = true;
  };
  window.addEventListener('blur', markHandled, { once: true });
  window.addEventListener('pagehide', markHandled, { once: true });
  document.addEventListener(
    'visibilitychange',
    () => {
      if (document.hidden) handled = true;
    },
    { once: true },
  );

  location.href = `hnmo://join?${params.toString()}`;
  setTimeout(() => {
    window.removeEventListener('blur', markHandled);
    window.removeEventListener('pagehide', markHandled);
    if (!handled && !document.hidden) {
      byId('desktopFallbackNotice').hidden = false;
    }
  }, 2500);
}

byId('playDesktopButton')?.addEventListener('click', () => {
  void launchDesktopAsync();
});
byId('backToLauncherButton')?.addEventListener('click', () => {
  void launchDesktopAsync();
});

const searchParams = new URLSearchParams(location.search);
if (searchParams.get('from') === 'launcher' || searchParams.get('return') === 'launcher') {
  byId('backToLauncherButton').hidden = false;
}

applyDesktopDownloadLinks(document, resolveDesktopLaunchTarget(location.search, null).season);
void fetchLauncherInfoAsync().then((info) => {
  if (!info) return;
  const { season } = resolveDesktopLaunchTarget(location.search, info);
  applyDesktopDownloadLinks(document, season);
});

byId('playLogin').addEventListener('submit', async (event) => {
  event.preventDefault();
  const loginName = byId<HTMLInputElement>('playAccount').value.trim();
  const password = byId<HTMLInputElement>('playPassword').value;
  try {
    // Establish HTTPOnly session cookie via /portal/session first so password is not retained in JS memory.
    const sessionRes = await fetch('/portal/session', {
      method: 'POST',
      credentials: 'same-origin',
      headers: { 'Content-Type': 'application/json', 'X-HNMO-Session': '1' },
      body: JSON.stringify({ loginName, password }),
    });
    const sessionData = (await sessionRes.json().catch(() => ({}))) as { loginName?: string; error?: string };
    if (sessionRes.ok) {
      fallbackCreds = null;
      byId<HTMLInputElement>('playPassword').value = '';
      showSignedIn(sessionData.loginName || loginName, true);
      return;
    }

    if (sessionRes.status === 401) throw new Error('loginWrong');
    if (sessionRes.status === 403) throw new Error('blocked');
    if (sessionRes.status === 429) throw new Error('busy');
    if (sessionData.error === 'setup') throw new Error('setup');
    throw new Error('server');
  } catch (err) {
    const key = err instanceof Error && PLAY_TEXT.en[err.message] ? err.message : 'server';
    lastPlayStatus = { key, ok: false };
    sayPlay(pt(key), false);
  }
});

byId('playNowButton').addEventListener('click', async () => {
  if (!signedInAccount && !fallbackCreds) return;
  const playBtn = byId<HTMLButtonElement>('playNowButton');
  playBtn.disabled = true;
  try {
    const data = await requestTicketFromSession();
    const ticket = encodeURIComponent(data.ticket ?? '');
    const account = encodeURIComponent(data.loginName || signedInAccount || fallbackCreds?.loginName || '');
    const season = new URLSearchParams(location.search).get('season');
    const seasonSuffix = season ? `&season=${encodeURIComponent(season)}` : '';
    location.href = `/index.html#ticket=${ticket}&account=${account}${seasonSuffix}`;
  } catch (err) {
    playBtn.disabled = false;
    const key = err instanceof Error && PLAY_TEXT.en[err.message] ? err.message : 'server';
    lastPlayStatus = { key, ok: false };
    sayPlay(pt(key), false);
  }
});

byId('playSignOutButton').addEventListener('click', async () => {
  try {
    await fetch('/portal/session', {
      method: 'DELETE',
      credentials: 'same-origin',
      headers: { 'X-HNMO-Session': '1' },
    });
  } catch {
    // ignore
  }
  showSignedOut();
});

applyPlayLanguage();
void restoreCookieSession();
