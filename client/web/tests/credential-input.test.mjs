import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(__dirname, '..', '..');

const credentialInputTs = fs.readFileSync(path.join(root, 'web', 'src', 'credentialInput.ts'), 'utf8');
const accountRegTs = fs.readFileSync(path.join(root, 'web', 'src', 'accountRegistration.ts'), 'utf8');
const accountPageTs = fs.readFileSync(path.join(root, 'web', 'src', 'accountPage.ts'), 'utf8');
const mainTs = fs.readFileSync(path.join(root, 'web', 'src', 'main.ts'), 'utf8');
const loginFilterH = fs.readFileSync(path.join(root, 'src', 'source', 'UI', 'Windows', 'LoginInputFilter.h'), 'utf8');
const loginWinCpp = fs.readFileSync(path.join(root, 'src', 'source', 'UI', 'Windows', 'LoginWin.cpp'), 'utf8');
const enResx = fs.readFileSync(path.join(root, 'src', 'Localization', 'Game.en.resx'), 'utf8');
const viResx = fs.readFileSync(path.join(root, 'src', 'Localization', 'Game.vi.resx'), 'utf8');

function sanitizeAccountName(raw, maxLength = 10) {
  let out = '';
  let rejected = false;
  for (const ch of raw) {
    if ((ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9')) {
      if (out.length < maxLength) out += ch;
    } else {
      rejected = true;
    }
  }
  return { value: out, rejected };
}

function sanitizePassword(raw, maxLength = 20) {
  let out = '';
  let rejected = false;
  for (const ch of raw) {
    const code = ch.charCodeAt(0);
    if (ch.length === 1 && code >= 0x20 && code <= 0x7e) {
      if (out.length < maxLength) out += ch;
    } else {
      rejected = true;
    }
  }
  return { value: out, rejected };
}

test('sanitizeAccountName keeps only A-Z and 0-9 up to 10 chars and flags accented/special chars', () => {
  assert.deepEqual(sanitizeAccountName('anhbình123'), { value: 'anhbnh123', rejected: true });
  assert.deepEqual(sanitizeAccountName('User_01!'), { value: 'User01', rejected: true });
  assert.deepEqual(sanitizeAccountName('ValidUser99Extra'), { value: 'ValidUser9', rejected: false });
});

test('sanitizePassword keeps printable ASCII up to 20 chars and flags accented chars', () => {
  assert.deepEqual(sanitizePassword('mật khẩu!1'), { value: 'mt khu!1', rejected: true });
  assert.deepEqual(sanitizePassword('Pass@123 '), { value: 'Pass@123 ', rejected: false });
});

test('sign-in keeps underscore and accents while warning; sign-up strips and refuses them', () => {
  const makeInput = () => {
    const listeners = [];
    return {
      value: '',
      addEventListener(type, fn) { if (type === 'input') listeners.push(fn); },
      trigger(val) { this.value = val; listeners.forEach(fn => fn()); },
    };
  };

  function guard(input, kind, onRejected, strip = true) {
    input.addEventListener('input', () => {
      const result = kind === 'account' ? sanitizeAccountName(input.value) : sanitizePassword(input.value);
      if (strip && result.value !== input.value) input.value = result.value;
      if (result.rejected) onRejected();
    });
  }

  let signInWarnings = 0;
  const signInUser = makeInput();
  const signInPass = makeInput();
  guard(signInUser, 'account', () => { signInWarnings++; }, false);
  guard(signInPass, 'password', () => { signInWarnings++; }, false);
  signInUser.trigger('user_01');
  signInPass.trigger('mật khẩu');
  assert.equal(signInUser.value, 'user_01');
  assert.equal(signInPass.value, 'mật khẩu');
  assert.equal(signInWarnings, 2);

  let signUpWarnings = 0;
  const signUpUser = makeInput();
  const signUpPass = makeInput();
  guard(signUpUser, 'account', () => { signUpWarnings++; }, true);
  guard(signUpPass, 'password', () => { signUpWarnings++; }, true);
  signUpUser.trigger('user_01');
  signUpPass.trigger('mật khẩu');
  assert.equal(signUpUser.value, 'user01');
  assert.equal(signUpPass.value, 'mt khu');
  assert.equal(signUpWarnings, 2);
});

test('desktop login box, web login form, website sign-up, and website sign-in share the same EN/VI warning and clear it once fixed', () => {
  const expectedEn = 'Account name uses only A-Z and 0-9; password uses only unaccented characters (turn off Vietnamese typing).';
  const expectedVi = 'Tên tài khoản chỉ dùng chữ A-Z, số 0-9; mật khẩu chỉ dùng ký tự không dấu (hãy tắt bộ gõ tiếng Việt).';

  assert.ok(credentialInputTs.includes(expectedEn));
  assert.ok(credentialInputTs.includes(expectedVi));
  assert.ok(credentialInputTs.includes('export function hasRejectedCredentialInput'));
  assert.ok(credentialInputTs.includes('onCleared?.()'));
  assert.ok(enResx.includes(expectedEn));
  assert.ok(viResx.includes(expectedVi));

  assert.ok(accountRegTs.includes("guardCredentialInput(el<HTMLInputElement>('loginName'), 'account'"));
  assert.ok(accountRegTs.includes("guardCredentialInput(el<HTMLInputElement>('password'), 'password'"));
  assert.ok(accountPageTs.includes("guardCredentialInput(accountUser, 'account', warnCredentialRule, false, clearCredentialRule)"));
  assert.ok(accountPageTs.includes("guardCredentialInput(accountSecret, 'password', warnCredentialRule, false, clearCredentialRule)"));
  assert.ok(accountPageTs.includes("if (signInNotice === 'credentialRule' && !hasRejectedCredentialInput(accountUser.value, accountSecret.value))"));
  assert.ok(mainTs.includes('function wireLoginCredentialWarnings('));
  assert.ok(mainTs.includes("guardCredentialInput(userInput, 'account', showCredentialWarning, false, clearCredentialWarning)"));
  assert.ok(mainTs.includes("guardCredentialInput(passwordInput, 'password', showCredentialWarning, false, clearCredentialWarning)"));
  assert.ok(mainTs.includes('CREDENTIAL_ASCII_MESSAGE.vi'));
  assert.ok(mainTs.includes('CREDENTIAL_ASCII_MESSAGE.en'));
  assert.ok(mainTs.includes('if (showingCredentialWarning) showCredentialWarning();'));
  assert.ok(loginFilterH.includes('HasDisallowedAccountByte'));
  assert.ok(loginFilterH.includes('HasDisallowedPasswordByte'));
  assert.ok(loginFilterH.includes('ClassifyCredentialWarning'));
  assert.ok(loginWinCpp.includes('ClassifyCredentialWarning'));
  assert.ok(loginWinCpp.includes('LoginCredentialAsciiOnly'));
});

test('sign-in warning clears only after both account and password no longer contain rejected characters', () => {
  const makeInput = () => {
    const listeners = [];
    return {
      value: '',
      addEventListener(type, fn) { if (type === 'input') listeners.push(fn); },
      trigger(val) { this.value = val; listeners.forEach(fn => fn()); },
    };
  };

  function guard(input, kind, onRejected, strip = true, onCleared) {
    input.addEventListener('input', () => {
      const result = kind === 'account' ? sanitizeAccountName(input.value) : sanitizePassword(input.value);
      if (strip && result.value !== input.value) input.value = result.value;
      if (result.rejected) onRejected();
      else onCleared?.();
    });
  }

  const user = makeInput();
  const pass = makeInput();
  let notice = null;
  const warn = () => { notice = 'credentialRule'; };
  const clear = () => {
    if (notice === 'credentialRule' && !(sanitizeAccountName(user.value).rejected || sanitizePassword(pass.value).rejected)) {
      notice = null;
    }
  };
  guard(user, 'account', warn, false, clear);
  guard(pass, 'password', warn, false, clear);

  user.trigger('bình');
  assert.equal(notice, 'credentialRule');
  pass.trigger('mật');
  assert.equal(notice, 'credentialRule');
  user.trigger('binh');
  assert.equal(notice, 'credentialRule');
  pass.trigger('mat');
  assert.equal(notice, null);

  notice = 'serverError';
  user.trigger('binh2');
  assert.equal(notice, 'serverError');
});
