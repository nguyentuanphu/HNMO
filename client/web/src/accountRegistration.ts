import { loadWebsiteSettings } from './websiteTheme.js';
import { signInWebsite } from './websiteSession.js';
import { CREDENTIAL_ASCII_MESSAGE, guardCredentialInput } from './credentialInput.js';

const copy = {
  credentialRule: [CREDENTIAL_ASCII_MESSAGE.en, CREDENTIAL_ASCII_MESSAGE.vi],
  registerHint: ['Choose a new account name and password.', 'Chọn tên tài khoản và mật khẩu mới.'], backHint: ['Return to the account sign-in screen.', 'Về màn hình đăng nhập tài khoản.'], passwordHint: ['Set the game password for your verified Google account.', 'Đặt mật khẩu game cho tài khoản Google đã xác minh.'],
  register: ['Create an account', 'Tạo tài khoản'], backSignIn: ['Back to sign in', 'Về đăng nhập'], newHere: ['No account yet?', 'Bạn chưa có tài khoản?'],
  emailLater: ['Add a verified email in your profile after registration.', 'Thêm email đã xác minh trong hồ sơ sau khi đăng ký.'],
  error: ['Check the account name and password, then try again.', 'Kiểm tra tên tài khoản và mật khẩu rồi thử lại.'],
  unavailable: ['Accounts are not available right now. Try again later.', 'Hiện chưa dùng được dịch vụ tài khoản. Vui lòng thử lại sau.'],
  busy: ['Too many attempts. Wait before trying again.', 'Bạn đã thử quá nhiều lần. Hãy đợi rồi thử lại.'],
  taken: ['That account name is already in use. Choose another.', 'Tên tài khoản này đã có người dùng. Hãy chọn tên khác.'],
  created: ['Your account was created. Sign in to open your profile.', 'Đã tạo tài khoản. Đăng nhập để mở hồ sơ của bạn.'],
  googleNew: ['Choose an account name and password to finish creating your account with Google.', 'Chọn tên tài khoản và mật khẩu để hoàn tất tạo tài khoản bằng Google.'],
  googleKnown: ['This Google account is already linked. Sign in below, or set a new game password with Google.', 'Tài khoản Google này đã liên kết. Đăng nhập bên dưới, hoặc đặt mật khẩu game mới bằng Google.'],
  newPassword: ['New game password', 'Mật khẩu game mới'], setPassword: ['Set password and open profile', 'Đặt mật khẩu và mở hồ sơ'],
  coinsFailed: ['Your account is ready. Please sign in, or click Try again to receive your welcome coins.', 'Tài khoản đã sẵn sàng, mời bạn đăng nhập, hoặc bấm Thử lại để nhận coin chào mừng.'],
  retryCoins: ['Try again', 'Thử lại'],
  startingCoins: ['New accounts receive {0} for the coin shop.', 'Tài khoản mới nhận {0} để dùng trong cửa hàng coin.'],
  startingCoinsNoShop: ['New accounts receive {0}.', 'Tài khoản mới nhận {0}.'],
} as const;
class RegistrationError extends Error { constructor(readonly key: 'error' | 'unavailable' | 'busy' | 'taken') { super(key); } }
let googleCredential = '';
let renderGoogle: (() => void) | null = null;
/** The welcome coins which the host gives a new account, e.g. "1000 WCoinC"; empty when there are none or it isn't known yet. */
let startingCoins = '';
let cashShopEnabled = false;
function vi(): boolean { return document.documentElement.lang === 'vi'; }
function t(key: keyof typeof copy): string { return copy[key][vi() ? 1 : 0]; }
function el<T extends HTMLElement>(id: string): T { return document.getElementById(id) as T; }
/** Shows a message by its key, so it follows a later language change like the labels do. */
function say(id: string, key: keyof typeof copy): void { const node = el(id); node.dataset.authText = key; node.textContent = t(key); }
function showStartingCoins(): void {
  const node = el('welcomeCoins'); node.hidden = !startingCoins;
  node.textContent = startingCoins ? t(cashShopEnabled ? 'startingCoins' : 'startingCoinsNoShop').replace('{0}', startingCoins) : '';
}
function view(register: boolean): void {
  el('accountRegistration').hidden = !register;
  el('accountLoginPanel').hidden = register;
  if (register) el<HTMLInputElement>('loginName').focus(); else el<HTMLInputElement>('accountUser').focus();
}
function translate(): void {
  renderGoogle?.(); showStartingCoins();
  for (const node of document.querySelectorAll<HTMLElement>('[data-auth-title]')) { const key = node.dataset.authTitle as keyof typeof copy; if (key in copy) node.title = t(key); }
  for (const node of document.querySelectorAll<HTMLElement>('[data-auth-text]')) {
    const key = node.dataset.authText as keyof typeof copy;
    if (key in copy) node.textContent = t(key);
  }
}
el('accountCreateButton').dataset.authTitle = 'registerHint'; el('accountReturnSignIn').dataset.authTitle = 'backHint';
translate(); new MutationObserver(translate).observe(document.documentElement, { attributes: true, attributeFilter: ['lang'] });
el('accountCreateButton').onclick = () => { googleCredential = ''; view(true); };
el('accountReturnSignIn').onclick = () => view(false);
guardCredentialInput(el<HTMLInputElement>('loginName'), 'account', () => say('registerMessage', 'credentialRule'));
guardCredentialInput(el<HTMLInputElement>('password'), 'password', () => say('registerMessage', 'credentialRule'));

async function post(path: string, body: unknown): Promise<Record<string, unknown>> {
  const response = await fetch(path, { method: 'POST', cache: 'no-store', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
  const result: unknown = await response.json().catch(() => null);
  if (!response.ok) throw new RegistrationError(response.status === 409 ? 'taken' : response.status === 429 ? 'busy' : (response.status === 502 || response.status === 503 || response.status === 504) ? 'unavailable' : 'error');
  if (!result || typeof result !== 'object' || Array.isArray(result)) throw new RegistrationError('unavailable');
  if ('error' in result && result.error) throw new RegistrationError('error');
  return result as Record<string, unknown>;
}
async function finish(loginName: string, password: string): Promise<void> {
  const response = await signInWebsite(loginName, password);
  el<HTMLFormElement>('registerForm').reset();
  if (!response.ok) { view(false); say('google-message', 'created'); return; }
  el('accountRegistration').hidden = true;
  window.dispatchEvent(new Event('hnmo-account-ready'));
}
el('registerForm').addEventListener('submit', event => {
  event.preventDefault();
  const form = el<HTMLFormElement>('registerForm'); const button = form.querySelector<HTMLButtonElement>('button[type=submit]')!;
  const loginName = el<HTMLInputElement>('loginName').value.trim(); const password = el<HTMLInputElement>('password').value;
  if (button.disabled) return;
  button.disabled = true;
  const languageIsoCode = document.documentElement.lang || undefined;
  void post(googleCredential ? '/portal/google' : '/portal/register', {
    loginName,
    password,
    ...(languageIsoCode ? { languageIsoCode } : {}),
    ...(googleCredential ? { credential: googleCredential } : {}),
  })
    .then(async answer => {
      // The account exists now: retry /portal/register once automatically so welcome coins arrive via Portal.cs:725.
      if (answer.coinsFailed === true) {
        googleCredential = '';
        const retryAnswer = await post('/portal/register', {
          loginName,
          password,
          ...(languageIsoCode ? { languageIsoCode } : {}),
        }).catch(() => ({ coinsFailed: true }));
        if (retryAnswer.coinsFailed !== true) return finish(loginName, password);
        say('registerMessage', 'coinsFailed');
        const msgEl = el('registerMessage');
        let retryBtn = document.getElementById('registerRetryCoins') as HTMLButtonElement | null;
        if (!retryBtn) {
          retryBtn = document.createElement('button');
          retryBtn.id = 'registerRetryCoins';
          retryBtn.type = 'button';
          retryBtn.className = 'secondary';
          retryBtn.dataset.authText = 'retryCoins';
          msgEl.after(retryBtn);
        }
        retryBtn.textContent = t('retryCoins');
        retryBtn.hidden = false;
        retryBtn.onclick = () => {
          retryBtn!.disabled = true;
          void post('/portal/register', { loginName, password, ...(languageIsoCode ? { languageIsoCode } : {}) })
            .then(res => {
              if (res.coinsFailed === true) { say('registerMessage', 'coinsFailed'); return; }
              retryBtn!.hidden = true;
              return finish(loginName, password);
            })
            .catch(() => say('registerMessage', 'coinsFailed'))
            .finally(() => { retryBtn!.disabled = false; });
        };
        return;
      }
      return finish(loginName, password);
    }).catch(error => say('registerMessage', error instanceof RegistrationError ? error.key : 'unavailable')).finally(() => { button.disabled = false; });
});

interface GoogleIdentity { accounts: { id: { initialize(options: { client_id: string; callback: (response: { credential: string }) => void }): void; renderButton(parent: HTMLElement, options: Record<string, string | number>): void } } }
async function setupGoogle(): Promise<void> {
  const clientId = await loadWebsiteSettings(); if (!clientId) return;
  const script = document.createElement('script'); script.src = 'https://accounts.google.com/gsi/client'; script.async = true;
  script.onload = () => {
    const google = (window as unknown as { google?: GoogleIdentity }).google; if (!google) return;
    google.accounts.id.initialize({ client_id: clientId, callback: response => {
      googleCredential = response.credential;
      void post('/portal/google', { credential: googleCredential }).then(answer => {
        if (answer.needsAccount === true) { view(true); say('registerMessage', 'googleNew'); }
        else if (typeof answer.loginName === 'string') {
          el<HTMLInputElement>('accountUser').value = answer.loginName; say('google-message', 'googleKnown');
          el('google-linked').hidden = false;
        }
      }).catch(() => { say('google-message', 'error'); });
    } });
    const root = el('google-button'); root.hidden = false;
    let previousLocale = '';
    renderGoogle = () => { const locale = vi() ? 'vi' : 'en'; if (previousLocale === locale) return; previousLocale = locale; root.replaceChildren(); google.accounts.id.renderButton(root, { theme: 'filled_black', size: 'large', text: 'signup_with', locale }); };
    renderGoogle();
  };
  document.head.append(script);
}
const reset = document.createElement('form'); reset.id = 'google-linked'; reset.hidden = true;
const label = document.createElement('label'); const text = document.createElement('span'); text.dataset.authText = 'newPassword';
const password = document.createElement('input'); password.type = 'password'; password.minLength = 3; password.maxLength = 20; password.required = true; password.autocomplete = 'new-password';
const save = document.createElement('button'); save.type = 'submit'; save.dataset.authText = 'setPassword'; save.dataset.authTitle = 'passwordHint'; password.dataset.authTitle = 'passwordHint'; label.append(text, password); reset.append(label, save); el('accountGoogle').append(reset); translate();
guardCredentialInput(password, 'password', () => say('google-message', 'credentialRule'));
reset.onsubmit = event => { event.preventDefault(); save.disabled = true; const next = password.value; void post('/portal/google', { credential: googleCredential, newPassword: next }).then(answer => {
  if (typeof answer.loginName !== 'string') throw new RegistrationError('error'); return finish(answer.loginName, next);
}).catch(() => { say('google-message', 'error'); }).finally(() => { password.value = ''; save.disabled = false; }); };
void setupGoogle();
void fetch('/portal/status').then(response => response.json()).then((status: { startingCoins?: string; cashShopEnabled?: boolean }) => {
  startingCoins = status.startingCoins ?? '';
  cashShopEnabled = status.cashShopEnabled === true;
  showStartingCoins();
}).catch(() => {});
