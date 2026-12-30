import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { CAPACITOR_CONFIG } from './capacitor.config.ts';
import {
  ALLOWED_DEEP_LINK_ROUTES,
  validateHnmoDeepLink,
} from './deepLinkAllowlist.ts';

test('capacitor config enforces landscape, strict TLS, direct host, and hnmo:// scheme', () => {
  assert.equal(CAPACITOR_CONFIG.appId, 'org.hnmo.mobile');
  assert.equal(CAPACITOR_CONFIG.webDir, '../dist');
  assert.equal(CAPACITOR_CONFIG.server.cleartext, false);
  assert.equal(CAPACITOR_CONFIG.android.allowMixedContent, false);
  assert.equal(CAPACITOR_CONFIG.hnmo.targetWebClientPath, 'client/web');
  assert.equal(CAPACITOR_CONFIG.hnmo.orientationLock, 'landscape');
  assert.deepEqual(CAPACITOR_CONFIG.hnmo.allowedOrientations, ['landscape-left', 'landscape-right']);
  assert.equal(CAPACITOR_CONFIG.hnmo.deepLinkScheme, 'hnmo');
  assert.equal(CAPACITOR_CONFIG.hnmo.deepLinkUriPrefix, 'hnmo://');
  assert.deepEqual(CAPACITOR_CONFIG.hnmo.allowedDeepLinkRoutes, ALLOWED_DEEP_LINK_ROUTES);
  assert.equal(CAPACITOR_CONFIG.hnmo.hostDirectConnectionOnly, true);
  assert.equal(CAPACITOR_CONFIG.hnmo.validateTlsStrict, true);
  assert.equal(CAPACITOR_CONFIG.hnmo.uiNativeScaleLocked, 1.0);
  assert.equal(CAPACITOR_CONFIG.hnmo.zeroGithubLinksInUi, true);
});

test('accepts valid hnmo:// deep links and strips unrecognized query params', () => {
  const res = validateHnmoDeepLink(
    'hnmo://connect?url=https%3A%2F%2Fplay.example.com%2F&realm=s6&utm_source=test',
  );
  assert.equal(res.ok, true);
  assert.equal(res.route, 'connect');
  assert.equal(res.params.url, 'https://play.example.com/');
  assert.equal(res.params.realm, 's6');
  assert.equal('utm_source' in res.params, false);
  assert.equal(res.requiresUserConfirmation, true);

  const allowlisted = validateHnmoDeepLink(
    'hnmo://server-bookmark?host=vn.hnmo.example&name=VN%20Server',
    { allowedHostSuffixes: ['hnmo.example'] },
  );
  assert.equal(allowlisted.ok, true);
  assert.equal(allowlisted.requiresUserConfirmation, false);

  const planner = validateHnmoDeepLink('hnmo://planner?code=hnmo-b1.YWJjZGVmZ2g_12345678&class=DK');
  assert.equal(planner.ok, true);
  assert.equal(planner.route, 'planner');
});

test('rejects invalid schemes, disallowed routes, open redirects, HTTP, raw IPs, and credentials', () => {
  assert.equal(validateHnmoDeepLink('').reason, 'empty');
  assert.equal(validateHnmoDeepLink('https://play.example.com').reason, 'invalid-scheme');
  assert.equal(validateHnmoDeepLink('hnmo://admin?host=play.example.com').reason, 'disallowed-route');
  assert.equal(validateHnmoDeepLink('hnmo://connect?redirect=https://evil.example').reason, 'open-redirect');
  assert.equal(validateHnmoDeepLink('hnmo://connect?next=https://evil.example').reason, 'open-redirect');
  assert.equal(validateHnmoDeepLink('hnmo://connect?url=http://play.example.com').reason, 'insecure-target-url');
  assert.equal(validateHnmoDeepLink('hnmo://connect?host=127.0.0.1').reason, 'raw-ip-literal');
  assert.equal(validateHnmoDeepLink('hnmo://connect?url=https://192.168.1.10/').reason, 'raw-ip-literal');
  assert.equal(validateHnmoDeepLink('hnmo://connect?url=https://[::1]/').reason, 'raw-ip-literal');
  assert.equal(validateHnmoDeepLink('hnmo://connect?host=play.example.com&token=abc').reason, 'credentials-in-url');
  assert.equal(validateHnmoDeepLink('hnmo://connect?host=play.example.com&ticket=xyz').reason, 'credentials-in-url');
  assert.equal(validateHnmoDeepLink('hnmo://user:pass@connect?host=play.example.com').reason, 'credentials-in-url');
  assert.equal(validateHnmoDeepLink('hnmo://connect?host=evil.other', { allowedHostSuffixes: ['hnmo.example'] }).reason, 'host-not-allowlisted');
  assert.equal(validateHnmoDeepLink('hnmo://connect?host=a.' + 'x'.repeat(520)).reason, 'too-long');
  assert.equal(validateHnmoDeepLink('hnmo://arena-invite?realm=javascript://alert(1)').reason, 'open-redirect');
});

test('mobile checklist contains zero GitHub links or local paths', () => {
  const md = readFileSync(new URL('./BUILD-CHECKLIST.md', import.meta.url), 'utf8');
  assert.doesNotMatch(md, /github\.com/i);
  const slash = String.fromCharCode(47);
  const bslash = String.fromCharCode(92) + String.fromCharCode(92);
  const localPathRe = new RegExp(
    [slash + 'Us' + 'ers' + slash, slash + 'ho' + 'me' + slash, 'C:' + bslash + 'Us' + 'ers' + bslash].join('|'),
    'i',
  );
  assert.doesNotMatch(md, localPathRe);
});
