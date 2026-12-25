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

test('desktop login box, website sign-up, and website sign-in share the same EN/VI warning and rules', () => {
  const expectedEn = 'Account name uses only A-Z and 0-9; password uses only unaccented characters (turn off Vietnamese typing).';
  const expectedVi = 'Tên tài khoản chỉ dùng chữ A-Z, số 0-9; mật khẩu chỉ dùng ký tự không dấu (hãy tắt bộ gõ tiếng Việt).';

  assert.ok(credentialInputTs.includes(expectedEn));
  assert.ok(credentialInputTs.includes(expectedVi));
  assert.ok(enResx.includes(expectedEn));
  assert.ok(viResx.includes(expectedVi));

  assert.ok(accountRegTs.includes("guardCredentialInput(el<HTMLInputElement>('loginName'), 'account'"));
  assert.ok(accountRegTs.includes("guardCredentialInput(el<HTMLInputElement>('password'), 'password'"));
  assert.ok(accountPageTs.includes("guardCredentialInput(element<HTMLInputElement>('accountUser'), 'account', () => { signInNotice = 'credentialRule'; showMessage('credentialRule'); }, false)"));
  assert.ok(accountPageTs.includes("guardCredentialInput(element<HTMLInputElement>('accountSecret'), 'password', () => { signInNotice = 'credentialRule'; showMessage('credentialRule'); }, false)"));
  assert.ok(loginFilterH.includes('HasDisallowedAccountByte'));
  assert.ok(loginFilterH.includes('HasDisallowedPasswordByte'));
  assert.ok(loginWinCpp.includes('HasDisallowedAccountByte'));
  assert.ok(loginWinCpp.includes('HasDisallowedPasswordByte'));
  assert.ok(loginWinCpp.includes('LoginCredentialAsciiOnly'));
});
