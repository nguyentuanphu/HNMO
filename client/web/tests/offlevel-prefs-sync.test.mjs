import test from 'node:test';
import assert from 'node:assert/strict';

const {
  AutoPlayPrefsClient,
  decodeAutoPlayPrefsResponse,
  AUTO_PLAY_PREFS_GROUP,
  AUTO_PLAY_PREFS_REQUEST,
  AUTO_PLAY_PREFS_RESPONSE,
} = await import('../public/js/game/autoPlayPrefs.js');

function makeResponse(obj) {
  const json = new TextEncoder().encode(JSON.stringify(obj));
  const frame = new Uint8Array(5 + json.length);
  frame[0] = 0xc2;
  frame[1] = (frame.length >> 8) & 0xff;
  frame[2] = frame.length & 0xff;
  frame[3] = AUTO_PLAY_PREFS_GROUP;
  frame[4] = AUTO_PLAY_PREFS_RESPONSE;
  frame.set(json, 5);
  return frame;
}

test('syncOffLevelSettings encodes all 6 AE fields clamped to valid bounds in C2 F5 84', () => {
  const sent = [];
  const client = new AutoPlayPrefsClient((bytes) => { sent.push(bytes); return true; });
  client.syncOffLevelSettings({
    retreatBelowHpPercent: 120,
    returnAfterDeath: true,
    townTripForPotionsAndRepair: true,
    autoStopMinutes: 2000,
    jewelsToVault: true,
    useSdPotion: false,
  });
  assert.equal(sent.length, 1);
  assert.equal(sent[0][0], 0xc2);
  assert.equal(sent[0][3], AUTO_PLAY_PREFS_GROUP);
  assert.equal(sent[0][4], AUTO_PLAY_PREFS_REQUEST);
  const payload = JSON.parse(new TextDecoder().decode(sent[0].subarray(5)));
  assert.deepEqual(payload, {
    retreatBelowHpPercent: 95,
    returnAfterDeath: true,
    townTripForPotionsAndRepair: true,
    autoStopMinutes: 1440,
    jewelsToVault: true,
    useSdPotion: false,
  });
});

test('decodeAutoPlayPrefsResponse decodes all 6 optional AE fields and preserves defaults when omitted', () => {
  const decoded = decodeAutoPlayPrefsResponse(makeResponse({
    ok: true,
    retreatBelowHpPercent: 30,
    returnAfterDeath: true,
    townTripForPotionsAndRepair: true,
    autoStopMinutes: 90,
    jewelsToVault: true,
    useSdPotion: true,
  }));
  assert.equal(decoded?.ok, true);
  assert.equal(decoded?.state.retreatBelowHpPercent, 30);
  assert.equal(decoded?.state.returnAfterDeath, true);
  assert.equal(decoded?.state.townTripForPotionsAndRepair, true);
  assert.equal(decoded?.state.autoStopMinutes, 90);
  assert.equal(decoded?.state.jewelsToVault, true);
  assert.equal(decoded?.state.useSdPotion, true);

  const fallback = decodeAutoPlayPrefsResponse(makeResponse({ ok: true }));
  assert.equal(fallback?.state.retreatBelowHpPercent, 0);
  assert.equal(fallback?.state.returnAfterDeath, false);
  assert.equal(fallback?.state.townTripForPotionsAndRepair, false);
  assert.equal(fallback?.state.autoStopMinutes, 0);
  assert.equal(fallback?.state.jewelsToVault, false);
  assert.equal(fallback?.state.useSdPotion, false);
});
