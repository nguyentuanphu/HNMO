const COPY = {
    haTitle: ['Create the host account', 'Tạo tài khoản chủ server'],
    haHint: [
        'This account signs in to the admin panel. Nothing is made for you: choose a name and a password of 12 or more characters.',
        'Tài khoản này dùng để đăng nhập trang quản trị. Không có mật khẩu mặc định: hãy chọn tên đăng nhập và mật khẩu tối thiểu 12 ký tự.',
    ],
    haDisclaimerShort: [
        'HNMO Developments only develops the HNMO software; this server is run by its host.',
        'HNMO Developments chỉ phát triển phần mềm HNMO; server này do chủ server vận hành.',
    ],
    haRefusedTitle: ['Host verification required', 'Cần xác minh từ server'],
    haRefusedBody: [
        'Open this page from the HNMO window (or press O in the HNMO console window, or the HNMO icon next to the clock → Open admin panel). Running without the HNMO window? On Windows run app\\web\\HNMO.exe --create-admin (on Linux/macOS run ./start-hnmo.sh --create-admin) with --server-name, --email, and --language.',
        'Hãy mở trang này từ cửa sổ HNMO (hoặc nhấn phím O trong cửa sổ console HNMO, hoặc biểu tượng HNMO cạnh đồng hồ → Mở trang quản trị). Nếu chạy không có cửa sổ HNMO: trên Windows chạy app\\web\\HNMO.exe --create-admin (trên Linux/macOS chạy ./start-hnmo.sh --create-admin) kèm --server-name, --email và --language.',
    ],
    haWait: [
        'The database is starting. This takes a few minutes the first time; the form appears when it is ready.',
        'Cơ sở dữ liệu đang khởi động. Lần đầu sẽ mất vài phút; biểu mẫu sẽ hiện ra khi sẵn sàng.',
    ],
    haName: ['Name', 'Tên đăng nhập'],
    haServerName: ['Server name', 'Tên server'],
    haServerNameHint: [
        "Your server's display name (3–40 characters, cannot use the default 'HenryN Mu Online').",
        "Tên hiển thị của server (3–40 ký tự, không dùng tên mặc định 'HenryN Mu Online').",
    ],
    haServerNameRequired: [
        "Please choose your own server name (cannot use the default 'HenryN Mu Online').",
        "Vui lòng đặt tên riêng cho server của bạn (không dùng tên mặc định 'HenryN Mu Online').",
    ],
    haServerNameLength: [
        'Server name must be 3 to 40 characters.',
        'Tên server phải từ 3 đến 40 ký tự.',
    ],
    haServerNameChars: [
        'Server name cannot contain <, >, or control characters.',
        'Tên server không được chứa ký tự <, > hoặc ký tự điều khiển.',
    ],
    haPassword: ['Password (12 or more characters)', 'Mật khẩu (tối thiểu 12 ký tự)'],
    haConfirm: ['Password again', 'Nhập lại mật khẩu'],
    haSubmit: ['Accept and create account', 'Đồng ý và tạo tài khoản'],
    haSubmitTitle: [
        'Create the local host account and continue setup',
        'Tạo tài khoản cục bộ và tiếp tục thiết lập',
    ],
    haGoogleBtn: ['Continue with Google', 'Tiếp tục với Google'],
    haGoogleBtnTitle: [
        'Create the first host account using Google via HNMO Hub',
        'Tạo tài khoản chủ server đầu tiên bằng Google qua HNMO Hub',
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
    haGoogleVerifyFailed: [
        'Google sign-in could not be verified (code: {code}). Try again; if it keeps failing, use the offline sign-up below.',
        'Không thể xác minh đăng nhập Google (mã: {code}). Hãy thử lại; nếu vẫn lỗi, hãy dùng đăng ký ngoại tuyến bên dưới.',
    ],
    haGoogleDisabled: [
        'Google sign-in is turned off on this computer.',
        'Đăng nhập Google đang tắt trên máy tính này.',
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
    haInvalidName: [
        'The name needs 3 to 100 characters: letters without accents, digits and - . _ @ +, no spaces.',
        'Tên cần từ 3 đến 100 ký tự: chữ không dấu, số và các ký tự - . _ @ +, không có dấu cách.',
    ],
    haAgreementOpenFirst: [
        'Click the title of the agreement to open and read it first; then you can tick this box.',
        'Hãy bấm vào tiêu đề bản cam kết để mở và đọc trước, sau đó bạn mới đánh dấu được ô này.',
    ],
    haDisclaimerRequired: [
        'Read the agreement and tick the box below it first.',
        'Hãy đọc bản cam kết và tích vào ô bên dưới trước.',
    ],
    haDisclaimerOutdated: [
        'The agreement has a new text. Reload this page, read the new text, then accept it.',
        'Bản cam kết đã có nội dung mới. Hãy tải lại trang này, đọc nội dung mới rồi đồng ý.',
    ],
    haAgreementNotSaved: [
        'Your acceptance could not be saved in the save folder of HNMO, so nothing was changed. Check that the disk has free space and that HNMO may write to that folder, then try again.',
        'Chưa lưu được sự đồng ý của bạn vào thư mục save của HNMO, nên chưa có gì thay đổi. Hãy kiểm tra ổ đĩa còn trống và HNMO được phép ghi vào thư mục đó, rồi thử lại.',
    ],
    haPageHelpTitle: ['Help', 'Trợ giúp'],
    haPageHelpToggleHint: [
        'Show or hide the help for this page.',
        'Hiện hoặc ẩn trợ giúp của trang này.',
    ],
    haPageHelpLine: [
        'Create the first administrator account on the host computer with Google, or with a local username and password when offline.',
        'Tạo tài khoản quản trị viên đầu tiên trên máy bằng Google hoặc tên đăng nhập và mật khẩu cục bộ khi không có mạng.',
    ],
    haPageHelpText: [
        'Create the first administrator account on the host computer with Google, or with a local username and password when offline. All other server details are configured in the setup wizard afterward.',
        'Tạo tài khoản quản trị viên đầu tiên trên máy bằng Google hoặc tên đăng nhập và mật khẩu cục bộ khi không có mạng. Các thiết lập server khác sẽ được hỏi trong trình hướng dẫn sau bước này.',
    ],
    haExists: ['An admin account already exists. Redirecting to sign in…', 'Đã có tài khoản quản trị. Đang chuyển về trang đăng nhập…'],
    haCookieBlocked: [
        'Your browser is blocking sign-in cookies, so Google sign-in cannot finish here. Use the local username and password form below.',
        'Trình duyệt đang chặn cookie đăng nhập nên không thể đăng nhập bằng Google. Hãy dùng tên đăng nhập và mật khẩu cục bộ bên dưới.',
    ],
    haExistsOffline: [
        'This server already has a host account made with a name and password (offline). Redirecting to sign in…',
        'Server này đã có tài khoản chủ server được tạo bằng tên đăng nhập và mật khẩu (ngoại tuyến). Đang chuyển về trang đăng nhập…',
    ],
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
        'The account was created, but the website connection key could not be created automatically. Open Server control or API keys in the admin panel to create an Operator key.',
        'Đã tạo tài khoản nhưng chưa tự tạo được khóa kết nối trang web. Hãy mở Server control hoặc mục API keys trong trang quản trị để tạo khóa Operator.',
    ],
    haNetworkFailed: ['Could not reach the admin panel.', 'Không kết nối được tới trang quản trị.'],
    haFailed: ['Could not create the account. Check the admin panel log.', 'Không tạo được tài khoản. Hãy xem nhật ký trang quản trị.'],
};
let initialized = false;
let lang = 'en';
let busy = false;
let dbReady = false;
let agreementOpened = false;
let pollTimer = 0;
let activeStatusKey = null;
let activeStatusReason = null;
const VERIFY_REASON_CODES = new Set([
    'nonce',
    'signature',
    'key',
    'issuer',
    'audience',
    'expired',
    'replay',
    'machine',
    'claims',
]);
function normalizeVerifyReason(raw) {
    const normalized = (raw ?? '').trim().toLowerCase();
    return VERIFY_REASON_CODES.has(normalized) ? normalized : 'claims';
}
function formatStatusText(key, reason) {
    const base = text(key);
    if (key === 'haGoogleVerifyFailed') {
        return base.replace('{code}', normalizeVerifyReason(reason));
    }
    return base;
}
function byId(id) {
    return document.getElementById(id);
}
function text(key) {
    const entry = COPY[key];
    if (!entry)
        return key;
    return lang === 'vi' ? entry[1] : entry[0];
}
// The page follows the language of the server (the shared EN/VI switch sets its cookie and reloads the page).
function detectLocale() {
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
    const pageHelp = byId('page-help');
    if (pageHelp) {
        const summary = pageHelp.querySelector('.page-help__summary');
        const label = pageHelp.querySelector('.page-help__label');
        const line = pageHelp.querySelector('.page-help__line');
        const bodyText = pageHelp.querySelector('.page-help__text');
        if (summary)
            summary.setAttribute('title', text('haPageHelpToggleHint'));
        if (label)
            label.textContent = text('haPageHelpTitle');
        if (line)
            line.textContent = text('haPageHelpLine');
        if (bodyText)
            bodyText.textContent = text('haPageHelpText');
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
    if (activeStatusKey && COPY[activeStatusKey]) {
        const el = byId('haStatusMsg');
        if (el && !el.classList.contains('d-none')) {
            el.textContent = formatStatusText(activeStatusKey, activeStatusReason);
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
        case 'google-verify-failed':
        case 'google-exchange-failed':
            return 'haGoogleVerifyFailed';
        case 'google-cancelled':
            return 'haGoogleCancelled';
        case 'agreement-not-saved':
            return 'haAgreementNotSaved';
        case 'google-requires-https':
            return 'haGoogleRequiresHttps';
        default:
            return 'haGoogleUnavailable';
    }
}
function showMsg(message, isError, copyKey = null, reason = null) {
    const el = byId('haStatusMsg');
    if (!el)
        return;
    activeStatusKey = copyKey;
    activeStatusReason = copyKey === 'haGoogleVerifyFailed' ? normalizeVerifyReason(reason) : null;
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
function agreementText() {
    return document.querySelector('#haDisclaimerBox details');
}
function isDisclaimerAccepted() {
    return agreementOpened && byId('haDisclaimerCheck')?.checked === true;
}
function updateAgreementTick() {
    const check = byId('haDisclaimerCheck');
    if (check) {
        check.disabled = !agreementOpened;
        if (agreementOpened) {
            check.removeAttribute('aria-describedby');
        }
        else {
            check.checked = false;
        }
    }
    hideEl('haAgreementHint', agreementOpened);
}
// The page arrives with the text open, for a browser without JavaScript. The tick waits until the host opened it.
function initAgreement() {
    const details = agreementText();
    agreementOpened = false;
    if (details) {
        details.open = false;
        details.addEventListener('toggle', () => {
            if (!details.open || agreementOpened)
                return;
            agreementOpened = true;
            updateAgreementTick();
            clearAgreementPrompt();
        });
    }
    updateAgreementTick();
    byId('haDisclaimerCheck')?.addEventListener('change', () => {
        if (isDisclaimerAccepted())
            clearAgreementPrompt();
    });
}
function clearAgreementPrompt() {
    if (activeStatusKey === 'haDisclaimerRequired' || activeStatusKey === 'haAgreementOpenFirst') {
        activeStatusKey = null;
        activeStatusReason = null;
        hideEl('haStatusMsg', true);
    }
}
function promptAcceptDisclaimer() {
    const key = agreementOpened ? 'haDisclaimerRequired' : 'haAgreementOpenFirst';
    showMsg(text(key), true, key);
    const target = agreementOpened
        ? byId('haDisclaimerCheck')
        : agreementText()?.querySelector('summary');
    if (target) {
        target.scrollIntoView({ behavior: 'smooth', block: 'center' });
        target.focus();
    }
}
function setActionButtonsEnabled() {
    const googleBtn = byId('haGoogleBtn');
    if (googleBtn) {
        googleBtn.disabled = !dbReady || busy;
    }
    const submitBtn = byId('haSubmit');
    if (submitBtn) {
        submitBtn.disabled = !dbReady || busy;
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
function showRefused() {
    if (pollTimer) {
        window.clearTimeout(pollTimer);
        pollTimer = 0;
    }
    activeStatusKey = null;
    activeStatusReason = null;
    hideEl('haStatusMsg', true);
    hideEl('haWaitBox', true);
    hideEl('haGoogleSection', true);
    hideEl('haOfflineSection', true);
    hideEl('haRefusedBox', false);
}
async function checkStatus() {
    const claimOutcome = await waitForClaim();
    if (claimOutcome === false) {
        showRefused();
        return;
    }
    try {
        const res = await fetch('/api/host-setup/browser-status', {
            cache: 'no-store',
            credentials: 'same-origin',
        });
        if (res.status === 403) {
            showRefused();
            return;
        }
        if (!res.ok) {
            schedulePoll();
            return;
        }
        const data = (await res.json());
        if (data.hostAccountReady || (data.databaseReady && !data.needsFirstAccount)) {
            clearDraft();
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
// The version and the language of the agreement as the server wrote it into this page, and whether the text was opened.
function readAgreement() {
    const card = byId('hostAccountCard');
    return {
        disclaimerVersion: card?.dataset.disclaimerVersion?.trim() ?? '',
        language: card?.dataset.disclaimerLanguage?.trim() ?? '',
        opened: agreementOpened,
    };
}
function isAutoOfflineError(rawCode) {
    const normalized = rawCode.trim().toLowerCase();
    return normalized === 'google-unavailable'
        || normalized === 'unavailable'
        || normalized === 'google-verify-failed'
        || normalized === 'google-exchange-failed';
}
function readValidatedServerName() {
    const input = byId('haServerName');
    const normalized = (input?.value ?? '').trim().replace(/\s+/g, ' ');
    const lower = normalized.toLowerCase();
    if (!normalized || lower === 'henryn mu online' || lower === 'hnmo') {
        showMsg(text('haServerNameRequired'), true, 'haServerNameRequired');
        input?.focus();
        return null;
    }
    if (normalized.length < 3 || normalized.length > 40) {
        showMsg(text('haServerNameLength'), true, 'haServerNameLength');
        input?.focus();
        return null;
    }
    if (/[<>]/.test(normalized)) {
        showMsg(text('haServerNameChars'), true, 'haServerNameChars');
        input?.focus();
        return null;
    }
    return normalized;
}
async function handleGoogleStart(event) {
    event.preventDefault();
    if (busy)
        return;
    if (!isDisclaimerAccepted()) {
        promptAcceptDisclaimer();
        return;
    }
    const serverName = readValidatedServerName();
    if (!serverName)
        return;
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
                serverName,
                disclaimerAccepted: true,
                ...readAgreement(),
            }),
        });
        const data = (await res.json().catch(() => ({})));
        if (res.ok && typeof data.redirectUrl === 'string' && isSafeRedirectUrl(data.redirectUrl)) {
            clearDraft();
            location.assign(data.redirectUrl);
            return;
        }
        if (res.status === 403 && !data.error) {
            showRefused();
            return;
        }
        if (res.status === 409 && !data.error) {
            const existsKey = data.offlineAccount ? 'haExistsOffline' : 'haExists';
            showMsg(text(existsKey), true, existsKey);
            window.setTimeout(() => location.replace('/login'), 1000);
            return;
        }
        if (data.error) {
            const key = mapErrorCodeToCopyKey(data.error);
            if (isAutoOfflineError(data.error) || res.status === 502 || res.status === 503 || res.status === 504) {
                setOfflineExpanded(true);
            }
            showMsg(data.message || formatStatusText(key, null), true, data.message ? null : key, null);
            return;
        }
        const map = {
            DisclaimerRequired: 'haDisclaimerRequired',
            DisclaimerOutdated: 'haDisclaimerOutdated',
            AgreementNotSaved: 'haAgreementNotSaved',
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
    if (!isDisclaimerAccepted()) {
        promptAcceptDisclaimer();
        return;
    }
    const serverName = readValidatedServerName();
    if (!serverName)
        return;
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
                serverName,
                password,
                confirmation,
                disclaimerAccepted: true,
                ...readAgreement(),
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
                clearDraft();
                location.assign(target);
            }, siteKey === 'haWebsiteManual' ? 6000 : 800);
            return;
        }
        if (res.status === 403) {
            showRefused();
            return;
        }
        if (res.status === 409 || data.status === 'NotAllowed') {
            const existsKey = data.offlineAccount ? 'haExistsOffline' : 'haExists';
            showMsg(text(existsKey), true, existsKey);
            window.setTimeout(() => location.replace('/login'), 1000);
            return;
        }
        const map = {
            InvalidName: 'haInvalidName',
            WeakPassword: 'haShort',
            PasswordsDiffer: 'haDifferent',
            DisclaimerRequired: 'haDisclaimerRequired',
            DisclaimerOutdated: 'haDisclaimerOutdated',
            AgreementNotSaved: 'haAgreementNotSaved',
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
async function runCookiePreflight() {
    try {
        const postRes = await fetch('/api/setup/cookie-preflight', {
            method: 'POST',
            credentials: 'same-origin',
            headers: { Accept: 'application/json' },
        });
        if (!postRes.ok)
            return;
        const postData = (await postRes.json());
        if (!postData.nonce)
            return;
        const getRes = await fetch(`/api/setup/cookie-preflight?nonce=${encodeURIComponent(postData.nonce)}`, { credentials: 'same-origin', headers: { Accept: 'application/json' } });
        if (!getRes.ok)
            return;
        const getData = (await getRes.json());
        if (getData.cookiesOk === false) {
            hideEl('haCookieBlockedNotice', false);
            setOfflineExpanded(true);
        }
    }
    catch {
        // Network/preflight probe failure should not block the page.
    }
}
const DRAFT_KEY = 'hnmo.createHostDraft';
function saveDraft() {
    try {
        const serverName = byId('haServerName')?.value ?? '';
        const loginName = byId('haName')?.value ?? '';
        const disclaimerChecked = byId('haDisclaimerCheck')?.checked === true;
        const section = byId('haOfflineSection');
        const offlineOpen = section ? !section.classList.contains('d-none') : false;
        const draft = { serverName, loginName, disclaimerChecked, offlineOpen };
        sessionStorage.setItem(DRAFT_KEY, JSON.stringify(draft));
    }
    catch {
        // Storage unavailable (e.g. private browsing).
    }
}
function restoreDraft() {
    try {
        const raw = sessionStorage.getItem(DRAFT_KEY);
        if (!raw)
            return;
        const draft = JSON.parse(raw);
        const serverEl = byId('haServerName');
        if (serverEl && typeof draft.serverName === 'string' && draft.serverName.length > 0 && serverEl.value === '') {
            serverEl.value = draft.serverName;
        }
        const nameEl = byId('haName');
        if (nameEl && typeof draft.loginName === 'string' && draft.loginName.length > 0) {
            nameEl.value = draft.loginName;
        }
        if (draft.offlineOpen) {
            setOfflineExpanded(true);
        }
        const checkEl = byId('haDisclaimerCheck');
        if (checkEl && draft.disclaimerChecked === true) {
            agreementOpened = true;
            checkEl.checked = true;
            setActionButtonsEnabled();
        }
    }
    catch {
        // Ignore damaged draft data.
    }
}
function clearDraft() {
    try {
        sessionStorage.removeItem(DRAFT_KEY);
    }
    catch {
        // Ignore storage errors.
    }
}
export function initCreateHostAccount() {
    if (initialized)
        return;
    initialized = true;
    lang = detectLocale();
    const statusEl = byId('haStatusMsg');
    const params = new URLSearchParams(location.search);
    const queryError = params.get('error') || statusEl?.dataset.errorCode || '';
    const queryReason = params.get('reason') || statusEl?.dataset.reasonCode || '';
    if (queryError) {
        const key = mapErrorCodeToCopyKey(queryError);
        showMsg(formatStatusText(key, queryReason), true, key, queryReason);
    }
    applyLang();
    const card = byId('hostAccountCard');
    const offlineParam = params.get('offline');
    if (card?.dataset.openOffline === 'true' || offlineParam === '1' || offlineParam === 'true' || (queryError && isAutoOfflineError(queryError))) {
        setOfflineExpanded(true);
    }
    initAgreement();
    restoreDraft();
    byId('haServerName')?.addEventListener('input', saveDraft);
    byId('haName')?.addEventListener('input', saveDraft);
    byId('haDisclaimerCheck')?.addEventListener('change', saveDraft);
    byId('haOfflineToggle')?.addEventListener('click', () => {
        const section = byId('haOfflineSection');
        const isHidden = section ? section.classList.contains('d-none') : true;
        setOfflineExpanded(isHidden);
        saveDraft();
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
    void runCookiePreflight();
}
