const COPY = {
    haTitle: ['Create the host account', 'Tạo tài khoản chủ máy'],
    haHint: [
        'This account signs in to the admin panel. Nothing is made for you: choose a name and a password of 12 or more characters. The e-mail stays private on this computer (only for password resets); no mail is sent to check it.',
        'Tài khoản này dùng để đăng nhập trang quản trị. Không có mật khẩu mặc định: hãy chọn tên và mật khẩu tối thiểu 12 ký tự. E-mail chỉ lưu riêng trên máy này (dùng để đặt lại mật khẩu), không gửi đi đâu.',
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
    haEmail: ['E-mail (private)', 'E-mail (riêng tư)'],
    haPassword: ['Password (12 or more characters)', 'Mật khẩu (tối thiểu 12 ký tự)'],
    haConfirm: ['Password again', 'Nhập lại mật khẩu'],
    haHostName: ['Host name (optional)', 'Tên chủ máy (tùy chọn)'],
    haHostContact: ['Contact (optional, Discord/Telegram/e-mail)', 'Liên hệ (tùy chọn, Discord/Telegram/e-mail)'],
    haHeardFrom: ['How did you hear about HNMO? (optional)', 'Bạn biết đến HNMO qua đâu? (tùy chọn)'],
    haHeardFromNone: ['Prefer not to say', 'Không muốn trả lời'],
    haHeardFromFb: ['Facebook', 'Mạng xã hội Facebook'],
    haHeardFromYt: ['YouTube', 'Kênh YouTube'],
    haHeardFromGoogle: ['Google', 'Tìm kiếm Google'],
    haHeardFromFriend: ['Friend / word of mouth', 'Bạn bè giới thiệu'],
    haHeardFromOther: ['Other', 'Khác'],
    cfgSetupGameAddress: ['Game address (optional, public / DNS / IP)', 'Địa chỉ game (tùy chọn, public / tên miền / IP)'],
    cfgSetupGameAddressRefresh: ['Address refresh (sec, optional)', 'Chu kỳ tra lại địa chỉ (giây, tùy chọn)'],
    haPrivacyNote: [
        'Privacy: your e-mail stays on this computer. If you pick an answer for “How did you hear about HNMO?”, only that tag (together with your optional host name/contact and basic server info) is sent in the one-time setup report.',
        'Quyền riêng tư: e-mail chỉ lưu trên máy tính này. Nếu bạn chọn câu trả lời cho mục “Bạn biết đến HNMO qua đâu?”, chỉ thẻ đó (cùng tên/liên hệ chủ máy tùy chọn và thông tin cơ bản của máy chủ) được gửi trong báo cáo thiết lập một lần.',
    ],
    haBrandStepTitle: ['Server Brand (optional)', 'Thương hiệu máy chủ (tùy chọn)'],
    haBrandStepHint: [
        'Set one server name, description, and accent color used across all surfaces while Season 6.3, Season 9, Arena, and 0.97d keep their own realm names. Saved and included in backups.',
        'Đặt một tên máy chủ, mô tả ngắn và màu nhấn dùng chung trên mọi giao diện. Season 6.3, Season 9, Arena và 0.97d vẫn giữ tên cụm riêng.',
    ],
    haBrandName: ['Server name', 'Tên máy chủ'],
    haBrandAccent: ['Accent color (#RRGGBB)', 'Màu nhấn (#RRGGBB)'],
    haBrandDesc: ['Short description (optional)', 'Mô tả ngắn (tùy chọn)'],
    haDisclaimerCheck: ['I have read and accept this', 'Tôi đã đọc và đồng ý với nội dung trên'],
    haSubmit: ['Create account and continue setup', 'Tạo tài khoản và tiếp tục thiết lập'],
    haShort: ['The password needs 12 or more characters.', 'Mật khẩu cần tối thiểu 12 ký tự.'],
    haDifferent: ['The two passwords differ.', 'Hai mật khẩu không khớp.'],
    haInvalidName: ['The name needs 3 to 100 characters.', 'Tên cần từ 3 đến 100 ký tự.'],
    haInvalidEmail: ['The e-mail address does not look valid.', 'Địa chỉ e-mail không hợp lệ.'],
    haDisclaimerRequired: ['Please accept the host disclaimer first.', 'Vui lòng đồng ý với lưu ý chủ máy chủ trước.'],
    haInvalidGameAddress: ['Game address must be empty, "public", a DNS name, or an IPv4 address.', 'Địa chỉ game phải để trống, "public", tên miền hoặc IPv4.'],
    haInvalidGameAddressRefresh: ['Address refresh interval must be 0 or between 30 and 86400 seconds.', 'Chu kỳ tra lại địa chỉ phải là 0 hoặc từ 30 đến 86400 giây.'],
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
    haBrandSaveFailed: ['Initial brand settings could not be saved.', 'Không thể lưu cài đặt thương hiệu ban đầu.'],
    haNetworkFailed: ['Could not reach the admin panel.', 'Không kết nối được tới trang quản trị.'],
    haFailed: ['Could not create the account. Check the admin panel log.', 'Không tạo được tài khoản. Hãy xem nhật ký trang quản trị.'],
};
let initialized = false;
let lang = 'en';
let busy = false;
let pollTimer = 0;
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
    const enBtn = byId('langEn');
    const viBtn = byId('langVi');
    if (enBtn && viBtn) {
        enBtn.className = `btn ${lang === 'en' ? 'btn-primary' : 'btn-outline-secondary'}`;
        viBtn.className = `btn ${lang === 'vi' ? 'btn-primary' : 'btn-outline-secondary'}`;
    }
}
function showMsg(message, isError) {
    const el = byId('haStatusMsg');
    if (!el)
        return;
    el.textContent = message;
    el.className = `alert ${isError ? 'alert-danger' : 'alert-success'}`;
}
function hideEl(id, hide) {
    const el = byId(id);
    if (!el)
        return;
    el.classList.toggle('d-none', hide);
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
        hideEl('haForm', true);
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
            hideEl('haForm', true);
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
            hideEl('haRefusedBox', true);
            hideEl('haWaitBox', true);
            hideEl('haForm', false);
            return;
        }
        hideEl('haRefusedBox', true);
        hideEl('haWaitBox', false);
        hideEl('haForm', true);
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
async function handleSubmit(event) {
    event.preventDefault();
    if (busy)
        return;
    const check = byId('haDisclaimerCheck');
    if (!check?.checked) {
        showMsg(text('haDisclaimerRequired'), true);
        return;
    }
    const name = byId('haName')?.value.trim() ?? '';
    const email = byId('haEmail')?.value.trim() ?? '';
    const passwordEl = byId('haPassword');
    const confirmEl = byId('haConfirm');
    const password = passwordEl?.value ?? '';
    const confirmation = confirmEl?.value ?? '';
    if (password.length < 12) {
        showMsg(text('haShort'), true);
        return;
    }
    if (password !== confirmation) {
        showMsg(text('haDifferent'), true);
        return;
    }
    const gameAddress = byId('cfgSetupGameAddress')?.value.trim() ?? '';
    const refreshRaw = byId('cfgSetupGameAddressRefresh')?.value.trim() ?? '';
    const refreshSeconds = refreshRaw ? Number(refreshRaw) : 300;
    if (refreshRaw && (!Number.isInteger(refreshSeconds) || (refreshSeconds !== 0 && (refreshSeconds < 30 || refreshSeconds > 86400)))) {
        showMsg(text('haInvalidGameAddressRefresh'), true);
        return;
    }
    busy = true;
    const submitBtn = byId('haSubmit');
    if (submitBtn)
        submitBtn.disabled = true;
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
                email,
                password,
                confirmation,
                disclaimerAccepted: true,
                disclaimerVersion: '2026-12-10',
                hostName: byId('haHostName')?.value.trim() ?? '',
                hostContact: byId('haHostContact')?.value.trim() ?? '',
                heardFrom: byId('haHeardFrom')?.value ?? '',
                brandName: byId('haBrandName')?.value.trim() ?? '',
                brandDescription: byId('haBrandDesc')?.value.trim() ?? '',
                brandAccent: byId('haBrandAccent')?.value.trim() ?? '',
                language: lang,
                ...(gameAddress ? { gameAddress, gameAddressRefreshSeconds: refreshSeconds } : {}),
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
            const brandNotice = data.brandSaved === false ? ` (${text('haBrandSaveFailed')})` : '';
            showMsg(text(siteKey) + brandNotice, siteKey === 'haWebsiteManual' || data.brandSaved === false);
            const target = typeof data.redirectUrl === 'string' && data.redirectUrl.startsWith('/') && !data.redirectUrl.startsWith('//') && !data.redirectUrl.startsWith('/\\')
                ? data.redirectUrl
                : '/finish-setup';
            window.setTimeout(() => {
                location.assign(target);
            }, siteKey === 'haWebsiteManual' || data.brandSaved === false ? 6000 : 800);
            return;
        }
        if (res.status === 403) {
            hideEl('haForm', true);
            hideEl('haRefusedBox', false);
            return;
        }
        if (res.status === 409 || data.status === 'NotAllowed') {
            showMsg(text('haExists'), true);
            window.setTimeout(() => location.replace('/login'), 1000);
            return;
        }
        const map = {
            InvalidName: 'haInvalidName',
            InvalidEmail: 'haInvalidEmail',
            WeakPassword: 'haShort',
            PasswordsDiffer: 'haDifferent',
            DisclaimerRequired: 'haDisclaimerRequired',
            InvalidGameAddress: 'haInvalidGameAddress',
            InvalidGameAddressRefresh: 'haInvalidGameAddressRefresh',
            DatabaseNotReady: 'haNotReady',
            RateLimited: 'haRate',
        };
        const msg = data.message || (data.status && map[data.status] ? text(map[data.status]) : text('haFailed'));
        showMsg(msg, true);
    }
    catch {
        if (passwordEl)
            passwordEl.value = '';
        if (confirmEl)
            confirmEl.value = '';
        showMsg(text('haNetworkFailed'), true);
    }
    finally {
        busy = false;
        if (submitBtn && check)
            submitBtn.disabled = !check.checked;
    }
}
export function initCreateHostAccount() {
    if (initialized)
        return;
    initialized = true;
    lang = detectLocale();
    applyLang();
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
    const submit = byId('haSubmit');
    if (check && submit) {
        submit.disabled = !check.checked;
        check.addEventListener('change', () => {
            submit.disabled = !check.checked || busy;
        });
    }
    byId('haForm')?.addEventListener('submit', (ev) => {
        void handleSubmit(ev);
    });
    void checkStatus();
}
