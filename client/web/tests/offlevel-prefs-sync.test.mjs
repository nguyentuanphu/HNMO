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

test('syncOffLevelSettings omits townTripForPotionsAndRepair when undefined and includes it when boolean', () => {
  const sent = [];
  const client = new AutoPlayPrefsClient((bytes) => { sent.push(bytes); return true; });

  client.syncOffLevelSettings({
    retreatBelowHpPercent: 120,
    returnAfterDeath: true,
    autoStopMinutes: 2000,
    jewelsToVault: true,
    useSdPotion: false,
  });
  assert.equal(sent.length, 1);
  const p1 = JSON.parse(new TextDecoder().decode(sent[0].subarray(5)));
  assert.equal('townTripForPotionsAndRepair' in p1, false);
  assert.deepEqual(p1, {
    retreatBelowHpPercent: 95,
    returnAfterDeath: true,
    autoStopMinutes: 1440,
    jewelsToVault: true,
    useSdPotion: false,
  });

  client.syncOffLevelSettings({
    retreatBelowHpPercent: 25,
    returnAfterDeath: false,
    townTripForPotionsAndRepair: true,
    autoStopMinutes: 30,
    jewelsToVault: false,
    useSdPotion: true,
  });
  const p2 = JSON.parse(new TextDecoder().decode(sent[1].subarray(5)));
  assert.equal(p2.townTripForPotionsAndRepair, true);
});

test('decodeAutoPlayPrefsResponse keeps missing townTripForPotionsAndRepair as undefined', () => {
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

  const missingTown = decodeAutoPlayPrefsResponse(makeResponse({ ok: true }));
  assert.equal(missingTown?.state.townTripForPotionsAndRepair, undefined);
  assert.equal(missingTown?.state.retreatBelowHpPercent, 0);
  assert.equal(missingTown?.state.returnAfterDeath, false);
  assert.equal(missingTown?.state.autoStopMinutes, 0);
  assert.equal(missingTown?.state.jewelsToVault, false);
  assert.equal(missingTown?.state.useSdPotion, false);
});
