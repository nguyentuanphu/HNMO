// Unit tests for web coverage items 243 and 248:
// - 243: client/web/src/game/quests.ts :: setRequestReward
// - 248: client/web/src/vietqr.ts :: buildCodewords
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const load = (file) => import(pathToFileURL(path.resolve(here, '../public/js', file)).href);

const { encodeQrMatrix, buildVietQrPayload, renderVietQrSvgDataUrl } = await load('vietqr.js');
const { QuestLog } = await load('game/quests.js');

test('248: vietqr buildCodewords encodes short and multi-block QR matrices and SVG data URLs', () => {
  const shortMat = encodeQrMatrix('HELLO');
  assert.notDeepEqual(shortMat, encodeQrMatrix('WORLD'));
  assert.equal(shortMat.length, shortMat[0].length);
  assert.ok(shortMat.length >= 21);
  assert.ok(shortMat.flat().every((v) => v === 0 || v === 1));

  // Multi-block payload (> 150 bytes) exercises block interleaving & RS remainder in buildCodewords
  const payload = buildVietQrPayload({
    bin: '970415',
    account: '123456789012',
    accountName: 'NGUYEN VAN A',
    amount: 250000,
    message: 'HNMO ESCROW REF 123456789012345678901234567890',
  });
  const longMat = encodeQrMatrix(payload);
  assert.equal(longMat.length, longMat[0].length);
  assert.ok(longMat.length > shortMat.length);
  assert.deepEqual(encodeQrMatrix(payload), longMat);

  const svg = renderVietQrSvgDataUrl(payload);
  assert.ok(svg.startsWith('data:image/svg+xml'));
});

test('243: quests setRequestReward decodes extended C2 F6 0C quest request and reward entries', () => {
  let progressChanged = 0;
  const log = new QuestLog(
    { send: () => undefined },
    { progress: new Map(), words: new Map(), quest: () => undefined, questState: () => undefined },
    { classIndex: 1, level: 400 },
    {
      questList: () => undefined,
      questListChanged: () => undefined,
      selectedRewardChanged: () => undefined,
      hideProgress: () => undefined,
      progressChanged: () => { progressChanged++; },
    },
  );

  // Build C2 F6 0C packet: extended head (rewards at 152, rewSize 24, length >= 176)
  const buf = new Uint8Array(180);
  const view = new DataView(buf.buffer);
  buf[0] = 0xc2;
  buf[1] = 0;
  buf[2] = buf.length;
  buf[3] = 0xf6;
  buf[4] = 0x0c;
  buf[5] = 1; // requestCount
  buf[6] = 1; // rewardCount
  buf[7] = 0; // randomCount
  view.setUint16(8, 3, true); // number = 3
  view.setUint16(10, 1, true); // group = 1

  // Condition 0 at offset 12: MONSTER (1), id=17 (Cyclops), value=5, current=2
  buf[12] = 1;
  view.setUint16(14, 17, true);
  view.setUint32(16, 5, true);
  view.setUint32(20, 2, true);

  // Reward 0 at offset 152: ZEN (2), value=50000
  buf[152] = 2;
  view.setUint16(154, 0, true);
  view.setUint32(156, 50000, true);

  log.handle(buf);

  const entry = [...log.requestRewards.values()][0];
  assert.ok(entry);
  assert.equal(entry.requestCount, 1);
  assert.equal(entry.requests[0].index, 17);
  assert.equal(entry.requests[0].value, 5);
  assert.equal(entry.requests[0].current, 2);
  assert.equal(entry.rewards[0].value, 50000);
});
