import test from 'node:test';
import assert from 'node:assert/strict';
import { isPerSeasonPortalRequest, isWebsiteSessionRequest, websiteSessionBody } from '../public/js/websiteSessionRequest.js';

test('session transport strips only current identity, preserving the requested action and new password', () => {
  const payload = { LoginName: 'another-account', PASSWORD: 'current-secret', newPassword: 'replacement', operationId: 'stable-retry', code: 'ABC', characterName: 'Knight' };
  const result = JSON.parse(websiteSessionBody(JSON.stringify(payload)));
  assert.deepEqual(result, { newPassword: 'replacement', operationId: 'stable-retry', code: 'ABC', characterName: 'Knight' });
  assert.equal(payload.PASSWORD, 'current-secret');
  assert.equal(JSON.stringify(result).includes('current-secret'), false);
});

test('session metadata stays on account routes of this exact origin', () => {
  const origin = 'https://host.test';
  for (const path of ['/portal/account/email/confirm', '/portal/gift-box/collect', '/portal/login-ticket', '/portal/desktop-ticket', '/portal/market/buy', '/portal/inspect', '/portal/events/timetable', '/portal/account/inspect-privacy']) assert.equal(isWebsiteSessionRequest(new URL(path, origin), origin), true);
  for (const path of ['/portal/inspect', '/portal/events/timetable', '/portal/account/inspect-privacy']) assert.equal(isPerSeasonPortalRequest(new URL(path, origin), origin), true);
  for (const path of ['/portal/session', '/portal/register', '/portal/setup', '/portal/google', '/portal/desktop-ticket/redeem', '/website/data']) assert.equal(isWebsiteSessionRequest(new URL(path, origin), origin), false);
  assert.equal(isWebsiteSessionRequest(new URL('https://outside.test/portal/account/overview'), origin), false);
  assert.equal(isWebsiteSessionRequest(new URL('https://outside.test/portal/desktop-ticket'), origin), false);
  assert.equal(isWebsiteSessionRequest(new URL('https://host.test:8443/portal/account/overview'), origin), false);
});

test('malformed and non-object bodies remain errors for the server instead of becoming invented actions', () => {
  for (const value of ['[', 'null', '[]', '5']) assert.equal(websiteSessionBody(value), value);
  assert.equal(websiteSessionBody(undefined), undefined);
});

test('installSessionTransport preserves activePortalSeason query pinning for all seasons including s6', async () => {
  const seenUrls = [];
  const originalGlobals = {
    window: globalThis.window,
    location: globalThis.location,
    sessionStorage: globalThis.sessionStorage,
    localStorage: globalThis.localStorage,
    Event: globalThis.Event,
    BroadcastChannel: globalThis.BroadcastChannel,
  };
  globalThis.BroadcastChannel = undefined;
  const fakeWindow = {
    fetch: async (input) => {
      seenUrls.push(String(input instanceof Request ? input.url : input));
      return new Response('{}', { status: 200, headers: { 'content-type': 'application/json' } });
    },
    dispatchEvent() {},
    addEventListener() {},
    removeEventListener() {},
  };
  globalThis.window = fakeWindow;
  globalThis.location = new URL('https://host.test/account.html?season=s6');
  globalThis.sessionStorage = { getItem: () => null, setItem() {}, removeItem() {} };
  globalThis.localStorage = { getItem: () => null, setItem() {}, removeItem() {} };
  if (typeof globalThis.Event !== 'function') {
    globalThis.Event = class FakeEvent { constructor(type) { this.type = type; } };
  }
  try {
    const mod = await import(`../public/js/websiteSession.js?case=${Date.now()}`);
    mod.installSessionTransport();

    await fakeWindow.fetch('/portal/account/vip/state', { method: 'POST', body: '{}' });
    mod.setWebsitePortalSeason('classic');
    await fakeWindow.fetch('/portal/account/vip/state', { method: 'POST', body: '{}' });
    mod.setWebsitePortalSeason('s6');
    await fakeWindow.fetch('/portal/account/vip/purchase', { method: 'POST', body: '{}' });
    await fakeWindow.fetch('/portal/account/vip/daily?season=season6.3', { method: 'POST', body: '{}' });

    assert.equal(seenUrls[0], 'https://host.test/portal/account/vip/state?season=s6');
    assert.equal(seenUrls[1], 'https://host.test/portal/account/vip/state?season=classic');
    assert.equal(seenUrls[2], 'https://host.test/portal/account/vip/purchase?season=s6');
    assert.equal(seenUrls[3], 'https://host.test/portal/account/vip/daily?season=season6.3');
  } finally {
    globalThis.window = originalGlobals.window;
    globalThis.location = originalGlobals.location;
    globalThis.sessionStorage = originalGlobals.sessionStorage;
    globalThis.localStorage = originalGlobals.localStorage;
    globalThis.Event = originalGlobals.Event;
    globalThis.BroadcastChannel = originalGlobals.BroadcastChannel;
  }
});

test('a session without a password (Google sign-in) leads to the sign-in form, not into an error', async () => {
  const names = ['window', 'location', 'sessionStorage', 'localStorage', 'BroadcastChannel', 'fetch'];
  const originals = Object.fromEntries(names.map(name => [name, globalThis[name]]));
  let session = { authenticated: true, authMethod: 'google' };
  const answer = async input => (String(input).endsWith('/portal/session')
    ? new Response(JSON.stringify(session), { status: 200 })
    : new Response('{"error":"password_required"}', { status: 403 }));
  const storage = { getItem: () => null, setItem() {}, removeItem() {} };
  Object.assign(globalThis, { BroadcastChannel: undefined, sessionStorage: storage, localStorage: storage, fetch: answer });
  globalThis.window = { fetch: answer, dispatchEvent() {}, addEventListener() {}, removeEventListener() {} };
  globalThis.location = new URL('https://host.test/account.html');
  try {
    const mod = await import(`../public/js/websiteSession.js?google=${Date.now()}`);
    assert.equal(await mod.hasWebsiteSession(), false);
    assert.equal(await mod.requestLoginTicket(), 'signed-out');
    session = { authenticated: true, authMethod: 'password' };
    assert.equal(await mod.hasWebsiteSession(), true);
  } finally {
    Object.assign(globalThis, originals);
  }
});
