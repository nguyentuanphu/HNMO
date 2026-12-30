import assert from 'node:assert/strict';
import test from 'node:test';
import { buildGoogleSignInCookieHint } from '../public/js/ui/googleSignInCookieHint.js';

test('shows concise EN and VI cookie-blocked helper hint when cookies are blocked or embedded', () => {
  const hidden = buildGoogleSignInCookieHint({ cookiesBlocked: false }, 'en');
  assert.equal(hidden.visible, false);

  const en = buildGoogleSignInCookieHint({ cookiesBlocked: true }, 'en');
  assert.equal(en.visible, true);
  assert.equal(en.ariaLive, 'polite');
  assert.equal(
    en.message,
    'Enable cookies or open in a standard browser window if Google sign-in says cookies are disabled.',
  );

  const vi = buildGoogleSignInCookieHint(
    { cookiesBlocked: false, isEmbeddedOrPrivate: true },
    'vi',
  );
  assert.equal(vi.visible, true);
  assert.ok(vi.message.includes('bật cookie'));
  assert.ok(vi.message.includes('cửa sổ trình duyệt thông thường'));
});
