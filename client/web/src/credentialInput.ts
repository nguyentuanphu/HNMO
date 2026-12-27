export const CREDENTIAL_ASCII_MESSAGE = {
  en: 'Account name uses only A-Z and 0-9; password uses only unaccented characters (turn off Vietnamese typing).',
  vi: 'Tên tài khoản chỉ dùng chữ A-Z, số 0-9; mật khẩu chỉ dùng ký tự không dấu (hãy tắt bộ gõ tiếng Việt).',
} as const;

export function sanitizeAccountName(raw: string, maxLength = 10): { value: string; rejected: boolean } {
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

export function sanitizePassword(raw: string, maxLength = 20): { value: string; rejected: boolean } {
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

export function hasRejectedCredentialInput(accountValue: string, passwordValue: string): boolean {
  return sanitizeAccountName(accountValue).rejected || sanitizePassword(passwordValue).rejected;
}

export function guardCredentialInput(
  input: HTMLInputElement | null,
  kind: 'account' | 'password',
  onRejected: () => void,
  strip = true,
  onCleared?: () => void,
): void {
  if (!input) return;
  input.addEventListener('input', () => {
    const result = kind === 'account' ? sanitizeAccountName(input.value) : sanitizePassword(input.value);
    if (strip && result.value !== input.value) input.value = result.value;
    if (result.rejected) onRejected();
    else onCleared?.();
  });
}
