const COPY = {
    haTitle: ['Create the host account', 'Tạo tài khoản chủ máy'],
    haHint: [
        'This account signs in to the admin panel. Nothing is made for you: choose a name and a password of 12 or more characters.',
        'Tài khoản này dùng để đăng nhập trang quản trị. Không có mật khẩu mặc định: hãy chọn tên đăng nhập và mật khẩu tối thiểu 12 ký tự.',
    ],
    haDisclaimer: [
        'HNMO Developments only develops the HNMO software. You, the host, run this server. For anything about the game – accounts, characters, items, payments, events, rules, complaints or anything else – your players must contact you, not HNMO Developments. HNMO Developments does not manage accounts, take payments, or answer for how any server is run.',
        'HNMO Developments chỉ phát triển phần mềm HNMO. Bạn, chủ máy chủ, là người vận hành máy chủ này. Mọi vấn đề về trò chơi – tài khoản, nhân vật, vật phẩm, nạp tiền, sự kiện, quy định, khiếu nại – người chơi phải liên hệ với bạn, không phải HNMO Developments.',
    ],
    haDisclaimerShort: [
        'HNMO Developments only develops the HNMO software; this server is run by its host.',
        'HNMO Developments chỉ phát triển phần mềm HNMO; máy chủ này do chủ máy chủ vận hành.',
    ],
    haRefusedTitle: ['Host verification required', 'Cần xác minh từ máy chủ'],
    haRefusedBody: [
        'The host verification token is missing or invalid. Open this page from HNMO (the tray icon, Start HNMO, or start-hnmo.sh).',
        'Không tìm thấy hoặc không hợp lệ mã xác thực chủ máy. Hãy mở trang này từ HNMO (biểu tượng khay hệ thống, Start HNMO, hoặc start-hnmo.sh).',
    ],
    haWait: [
        'The database is starting. This takes a few minutes the first time; the form appears when it is ready.',
        'Cơ sở dữ liệu đang khởi động. Lần đầu sẽ mất vài phút; biểu mẫu sẽ hiện ra khi sẵn sàng.',
    ],
    haName: ['Name', 'Tên đăng nhập'],
    haPassword: ['Password (12 or more characters)', 'Mật khẩu (tối thiểu 12 ký tự)'],
    haConfirm: ['Password again', 'Nhập lại mật khẩu'],
    haDisclaimerCheck: ['I have read and accept this', 'Tôi đã đọc và đồng ý với nội dung trên'],
    haSubmit: ['Create account and continue setup', 'Tạo tài khoản và tiếp tục thiết lập'],
    haSubmitTitle: [
        'Create the local host account and continue setup',
        'Tạo tài khoản cục bộ và tiếp tục thiết lập',
    ],
    haGoogleBtn: ['Continue with Google', 'Tiếp tục với Google'],
    haGoogleBtnTitle: [
        'Create the first host account using Google via HNMO Hub',
        'Tạo tài khoản chủ máy đầu tiên bằng Google qua HNMO Hub',
    ],
    haGoogleConnecting: ['Redirecting to Google…', 'Đang chuyển tới Google…'],
    haOfflineToggle: ['No internet? Sign up here', 'Không có mạng? Đăng ký tại đây'],
    haOfflineToggleTitle: [
        'Show the local username and password sign-up form',
        'Mở biểu mẫu đăng ký bằng tên đăng nhập và mật khẩu cục bộ',
    ],
    haPasswordSafeNotice: [
        "Keep your password safe: it can't be recovered online.",
        'Hãy giữ kỹ mật khẩu: bạn không thể khôi phục mật khẩu trực tuyến.',
    ],
    haGoogleHubAccountDisabled: [
        'This HNMO Hub / Google account is disabled. Contact HNMO support or use another account.',
        'Tài khoản HNMO Hub / Google này đã bị vô hiệu hóa. Hãy liên hệ hỗ trợ HNMO hoặc dùng tài khoản khác.',
    ],
    haGoogleMachineOwned: [
        'This machine is already linked to a different HNMO Hub account. Sign in with that Google account or contact HNMO support.',
        'Máy này đã được liên kết với một tài khoản HNMO Hub khác. Hãy đăng nhập bằng đúng tài khoản Google đó hoặc liên hệ hỗ trợ HNMO.',
    ],
    haGoogleUnavailable: [
        'Could not reach Google / HNMO Hub right now. Try again or use the offline sign-up option right below.',
        'Không thể kết nối Google / HNMO Hub lúc này. Bạn có thể thử lại hoặc dùng mục đăng ký ngoại tuyến ngay bên dưới.',
    ],
    haGoogleCancelled: [
        'Google sign-in was cancelled.',
        'Đã hủy đăng nhập Google.',
    ],
    haGoogleRequiresHttps: [
        'Remote Google Sign-In requires HTTPS. Open over HTTPS or use the offline sign-up below.',
        'Đăng nhập Google từ xa yêu cầu kết nối HTTPS. Hãy mở bằng HTTPS hoặc dùng đăng ký ngoại tuyến bên dưới.',
    ],
    haShort: ['The password needs 12 or more characters.', 'Mật khẩu cần tối thiểu 12 ký tự.'],
    haDifferent: ['The two passwords differ.', 'Hai mật khẩu không khớp.'],
    haInvalidName: ['The name needs 3 to 100 characters.', 'Tên cần từ 3 đến 100 ký tự.'],
    haDisclaimerRequired: ['Please accept the host disclaimer first.', 'Vui lòng đồng ý với lưu ý chủ máy chủ trước.'],
    haExists: ['An admin account already exists. Redirecting to sign in…', 'Đã có tài khoản quản trị. Đang chuyển về trang đăng nhập…'],
    haNotReady: ['The database is not ready yet. Wait a moment and try again.', 'Cơ sở dữ liệu chưa sẵn sàng. Hãy chờ một chút rồi thử lại.'],
    haRate: ['Too many attempts. Wait a minute.', 'Quá nhiều lần thử. Vui lòng đợi một phút.'],
    haWebsiteCreated: [
        'The account and website connection were created. Continuing to setup…',
        'Đã tạo tài khoản và kết nối trang web. Đang chuyển sang bước thiết lập…',
    ],
    haWebsiteKept: [
        'The account was created. Existing save/api-key.txt was kept. Continuing to setup…',
        'Đã tạo tài khoản. Đã giữ nguyên save/api-key.txt hiện có. Đang chuyển sang bước thiết lập…',
    ],
    haWebsiteManual: [
        'The account was created, but the website connection key could not be created automatically. Open Server control or API keys in the admin panel to create an Operator + CashShop key.',
        'Đã tạo tài khoản nhưng chưa tự tạo được khóa kết nối trang web. Hãy mở Server control hoặc mục API keys trong trang quản trị để tạo khóa Operator + CashShop.',
    ],
    haNetworkFailed: ['Could not reach the admin panel.', 'Không kết nối được tới trang quản trị.'],
    haFailed: ['Could not create the account. Check the admin panel log.', 'Không tạo được tài khoản. Hãy xem nhật ký trang quản trị.'],
};
let initialized = false;
let lang = 'en';
let busy = false;
let dbReady = false;
let pollTimer = 0;
let activeStatusKey = null;
function byId(id) {
    return document.getElementById(id);
}
function text(key) {
    const entry = COPY[key];
    if (!entry)
        return key;
    return lang === 'vi' ? entry[1] : entry[0];
}
function detectLocale() {
    try {
        const param = new URLSearchParams(location.search).get('lang');
        if (param === 'vi' || param === 'en')
            return param;
        const stored = localStorage.getItem('hnmo_lang');
        if (stored === 'vi' || stored === 'en')
            return stored;
    }
    catch {
        // ignore storage errors
    }
    return (document.documentElement.lang || '').toLowerCase().startsWith('vi') ? 'vi' : 'en';
}
function applyLang() {
    document.documentElement.lang = lang;
    document.title = text('haTitle');
    document.querySelectorAll('[data-copy]').forEach((el) => {
        const key = el.dataset.copy;
        if (key && COPY[key]) {
            el.textContent = text(key);
        }
    });
    const credit = byId('hnmo-dev-credit');
    if (credit) {
        credit.textContent = lang === 'vi'
            ? 'Vận hành bởi HNMO, phát triển bởi HenryN'
            : 'Powered by HNMO, developed by HenryN';
    }
    const googleBtn = byId('haGoogleBtn');
    if (googleBtn) {
        googleBtn.setAttribute('title', text('haGoogleBtnTitle'));
    }
    const offlineToggle = byId('haOfflineToggle');
    if (offlineToggle) {
        offlineToggle.setAttribute('title', text('haOfflineToggleTitle'));
    }
    const submitBtn = byId('haSubmit');
    if (submitBtn) {
        submitBtn.setAttribute('title', text('haSubmitTitle'));
    }
    const enBtn = byId('langEn');
    const viBtn = byId('langVi');
    if (enBtn && viBtn) {
        enBtn.className = `btn ${lang === 'en' ? 'btn-primary' : 'btn-outline-secondary'}`;
        viBtn.className = `btn ${lang === 'vi' ? 'btn-primary' : 'btn-outline-secondary'}`;
        enBtn.setAttribute('title', lang === 'vi' ? 'Chuyển sang tiếng Anh' : 'Switch interface to English');
        viBtn.setAttribute('title', lang === 'vi' ? 'Chuyển sang tiếng Việt' : 'Switch interface to Vietnamese');
    }
    if (activeStatusKey && COPY[activeStatusKey]) {
        const el = byId('haStatusMsg');
        if (el && !el.classList.contains('d-none')) {
            el.textContent = text(activeStatusKey);
        }
    }
}
function mapErrorCodeToCopyKey(rawCode) {
    switch (rawCode.trim().toLowerCase()) {
        case 'google-hub-account-disabled':
        case 'google-account-disabled':
        case 'account-disabled':
        case 'account_disabled':
            return 'haGoogleHubAccountDisabled';
        case 'google-machine-owned':
        case 'machine-owned':
        case 'machine_owned':
            return 'haGoogleMachineOwned';
        case 'google-cancelled':
            return 'haGoogleCancelled';
        case 'google-requires-https':
            return 'haGoogleRequiresHttps';
        default:
            return 'haGoogleUnavailable';
    }
}
function showMsg(message, isError, copyKey = null) {
    const el = byId('haStatusMsg');
    if (!el)
        return;
    activeStatusKey = copyKey;
    el.textContent = message;
    el.className = `alert ${isError ? 'alert-danger' : 'alert-success'}`;
}
function hideEl(id, hide) {
    const el = byId(id);
    if (!el)
        return;
    el.classList.toggle('d-none', hide);
}
function setOfflineExpanded(expanded) {
    const section = byId('haOfflineSection');
    const toggle = byId('haOfflineToggle');
    if (section) {
        section.classList.toggle('d-none', !expanded);
        section.setAttribute('aria-hidden', expanded ? 'false' : 'true');
    }
    if (toggle) {
        toggle.setAttribute('aria-expanded', expanded ? 'true' : 'false');
    }
}
function isSafeRedirectUrl(raw) {
    try {
        const parsed = new URL(raw, location.origin);
        if (parsed.protocol === 'https:')
            return true;
        if (parsed.protocol === 'http:' && (parsed.hostname === '127.0.0.1' || parsed.hostname === 'localhost' || parsed.hostname === '[::1]')) {
            return true;
        }
        return false;
    }
    catch {
        return false;
    }
}
function setActionButtonsEnabled() {
    const googleBtn = byId('haGoogleBtn');
    if (googleBtn) {
        googleBtn.disabled = !dbReady || busy;
    }
    const check = byId('haDisclaimerCheck');
    const submitBtn = byId('haSubmit');
    if (submitBtn) {
        submitBtn.disabled = !dbReady || busy || !check?.checked;
    }
}
async function waitForClaim() {
    const claim = window.__hnmoHostClaim;
    if (!claim)
        return null;
    try {
        return await claim;
    }
    catch {
        return false;
    }
}
async function checkStatus() {
    const claimOutcome = await waitForClaim();
    if (claimOutcome === false) {
        hideEl('haWaitBox', true);
        hideEl('haGoogleSection', true);
        hideEl('haOfflineSection', true);
        hideEl('haRefusedBox', false);
        return;
    }
    try {
        const res = await fetch('/api/host-setup/browser-status', {
            cache: 'no-store',
            credentials: 'same-origin',
        });
        if (res.status === 403) {
            hideEl('haWaitBox', true);
            hideEl('haGoogleSection', true);
            hideEl('haOfflineSection', true);
            hideEl('haRefusedBox', false);
            return;
        }
        if (!res.ok) {
            schedulePoll();
            return;
        }
        const data = (await res.json());
        if (data.hostAccountReady || (data.databaseReady && !data.needsFirstAccount)) {
            location.replace('/login');
            return;
        }
        if (data.databaseReady && data.needsFirstAccount) {
            dbReady = true;
            hideEl('haRefusedBox', true);
            hideEl('haWaitBox', true);
            hideEl('haGoogleSection', false);
            setActionButtonsEnabled();
            return;
        }
        dbReady = false;
        hideEl('haRefusedBox', true);
        hideEl('haWaitBox', false);
        setActionButtonsEnabled();
        schedulePoll();
    }
    catch {
        schedulePoll();
    }
}
function schedulePoll() {
    if (pollTimer)
        return;
    pollTimer = window.setTimeout(() => {
        pollTimer = 0;
        void checkStatus();
    }, 3000);
}
function readDisclaimerVersion() {
    return byId('hostAccountCard')?.dataset.disclaimerVersion?.trim() ?? '';
}
function isUnavailableError(rawCode) {
    const normalized = rawCode.trim().toLowerCase();
    return normalized === 'google-unavailable' || normalized === 'unavailable';
}
async function handleGoogleStart(event) {
    event.preventDefault();
    if (busy)
        return;
    const check = byId('haDisclaimerCheck');
    if (!check?.checked) {
        showMsg(text('haDisclaimerRequired'), true, 'haDisclaimerRequired');
        check?.focus();
        return;
    }
    busy = true;
    const googleBtn = byId('haGoogleBtn');
    if (googleBtn)
        googleBtn.textContent = text('haGoogleConnecting');
    setActionButtonsEnabled();
    try {
        const res = await fetch('/auth/google/first-host/start', {
            method: 'POST',
            credentials: 'same-origin',
            cache: 'no-store',
            headers: {
                'Content-Type': 'application/json',
                'X-HNMO-Host-Request': '1',
            },
            body: JSON.stringify({
                disclaimerAccepted: true,
                ...(readDisclaimerVersion() ? { disclaimerVersion: readDisclaimerVersion() } : {}),
                language: lang,
            }),
        });
        const data = (await res.json().catch(() => ({})));
        if (res.ok && typeof data.redirectUrl === 'string' && isSafeRedirectUrl(data.redirectUrl)) {
            location.assign(data.redirectUrl);
            return;
        }
        if (res.status === 403 && !data.error) {
            hideEl('haGoogleSection', true);
            hideEl('haOfflineSection', true);
            hideEl('haRefusedBox', false);
            return;
        }
        if (res.status === 409 && !data.error) {
            showMsg(text('haExists'), true, 'haExists');
            window.setTimeout(() => location.replace('/login'), 1000);
            return;
        }
        if (data.error) {
            const key = mapErrorCodeToCopyKey(data.error);
            if (isUnavailableError(data.error) || res.status === 502 || res.status === 503 || res.status === 504) {
                setOfflineExpanded(true);
            }
            showMsg(data.message || text(key), true, key);
            return;
        }
        const map = {
            DisclaimerRequired: 'haDisclaimerRequired',
            DatabaseNotReady: 'haNotReady',
            GoogleUnavailable: 'haGoogleUnavailable',
        };
        const copyKey = data.status && map[data.status] ? map[data.status] : 'haGoogleUnavailable';
        if (copyKey === 'haGoogleUnavailable' || res.status === 502 || res.status === 503 || res.status === 504) {
            setOfflineExpanded(true);
        }
        showMsg(data.message || text(copyKey), true, data.message ? null : copyKey);
    }
    catch {
        setOfflineExpanded(true);
        showMsg(text('haGoogleUnavailable'), true, 'haGoogleUnavailable');
    }
    finally {
        busy = false;
        if (googleBtn)
            googleBtn.textContent = text('haGoogleBtn');
        setActionButtonsEnabled();
    }
}
async function handleSubmit(event) {
    event.preventDefault();
    if (busy)
        return;
    setOfflineExpanded(true);
    const check = byId('haDisclaimerCheck');
    if (!check?.checked) {
        showMsg(text('haDisclaimerRequired'), true, 'haDisclaimerRequired');
        return;
    }
    const name = byId('haName')?.value.trim() ?? '';
    const passwordEl = byId('haPassword');
    const confirmEl = byId('haConfirm');
    const password = passwordEl?.value ?? '';
    const confirmation = confirmEl?.value ?? '';
    if (password.length < 12) {
        showMsg(text('haShort'), true, 'haShort');
        return;
    }
    if (password !== confirmation) {
        showMsg(text('haDifferent'), true, 'haDifferent');
        return;
    }
    busy = true;
    setActionButtonsEnabled();
    try {
        const res = await fetch('/api/host-setup/browser-first-account', {
            method: 'POST',
            credentials: 'same-origin',
            cache: 'no-store',
            headers: {
                'Content-Type': 'application/json',
                'X-HNMO-Host-Request': '1',
            },
            body: JSON.stringify({
                name,
                password,
                confirmation,
                disclaimerAccepted: true,
                ...(readDisclaimerVersion() ? { disclaimerVersion: readDisclaimerVersion() } : {}),
                language: lang,
            }),
        });
        if (passwordEl)
            passwordEl.value = '';
        if (confirmEl)
            confirmEl.value = '';
        const data = (await res.json().catch(() => ({})));
        if (res.ok) {
            const siteKey = data.websiteConnection === 'created'
                ? 'haWebsiteCreated'
                : data.websiteConnection === 'kept'
                    ? 'haWebsiteKept'
                    : 'haWebsiteManual';
            showMsg(text(siteKey), siteKey === 'haWebsiteManual', siteKey);
            const target = typeof data.redirectUrl === 'string' && data.redirectUrl.startsWith('/') && !data.redirectUrl.startsWith('//') && !data.redirectUrl.startsWith('/\\')
                ? data.redirectUrl
                : '/finish-setup';
            window.setTimeout(() => {
                location.assign(target);
            }, siteKey === 'haWebsiteManual' ? 6000 : 800);
            return;
        }
        if (res.status === 403) {
            hideEl('haGoogleSection', true);
            hideEl('haOfflineSection', true);
            hideEl('haRefusedBox', false);
            return;
        }
        if (res.status === 409 || data.status === 'NotAllowed') {
            showMsg(text('haExists'), true, 'haExists');
            window.setTimeout(() => location.replace('/login'), 1000);
            return;
        }
        const map = {
            InvalidName: 'haInvalidName',
            WeakPassword: 'haShort',
            PasswordsDiffer: 'haDifferent',
            DisclaimerRequired: 'haDisclaimerRequired',
            DatabaseNotReady: 'haNotReady',
            RateLimited: 'haRate',
        };
        const copyKey = data.status && map[data.status] ? map[data.status] : 'haFailed';
        showMsg(data.message || text(copyKey), true, data.message ? null : copyKey);
    }
    catch {
        if (passwordEl)
            passwordEl.value = '';
        if (confirmEl)
            confirmEl.value = '';
        showMsg(text('haNetworkFailed'), true, 'haNetworkFailed');
    }
    finally {
        busy = false;
        setActionButtonsEnabled();
    }
}
export function initCreateHostAccount() {
    if (initialized)
        return;
    initialized = true;
    lang = detectLocale();
    const statusEl = byId('haStatusMsg');
    const queryError = new URLSearchParams(location.search).get('error') || statusEl?.dataset.errorCode || '';
    if (queryError) {
        const key = mapErrorCodeToCopyKey(queryError);
        showMsg(text(key), true, key);
    }
    applyLang();
    const card = byId('hostAccountCard');
    const offlineParam = new URLSearchParams(location.search).get('offline');
    if (card?.dataset.openOffline === 'true' || offlineParam === '1' || offlineParam === 'true') {
        setOfflineExpanded(true);
    }
    byId('langEn')?.addEventListener('click', () => {
        lang = 'en';
        try {
            localStorage.setItem('hnmo_lang', 'en');
        }
        catch { /* ignore */ }
        applyLang();
    });
    byId('langVi')?.addEventListener('click', () => {
        lang = 'vi';
        try {
            localStorage.setItem('hnmo_lang', 'vi');
        }
        catch { /* ignore */ }
        applyLang();
    });
    const check = byId('haDisclaimerCheck');
    if (check) {
        check.addEventListener('change', () => {
            setActionButtonsEnabled();
        });
    }
    byId('haOfflineToggle')?.addEventListener('click', () => {
        const section = byId('haOfflineSection');
        const isHidden = section ? section.classList.contains('d-none') : true;
        setOfflineExpanded(isHidden);
        if (isHidden) {
            byId('haName')?.focus();
        }
    });
    byId('haGoogleForm')?.addEventListener('submit', (ev) => {
        void handleGoogleStart(ev);
    });
    byId('haForm')?.addEventListener('submit', (ev) => {
        void handleSubmit(ev);
    });
    void checkStatus();
}
