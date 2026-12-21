import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { runInNewContext } from 'node:vm';

const script = readFileSync(new URL('../public/js/controlPage.js', import.meta.url), 'utf8');
const helperStart = script.indexOf('class ApiError extends Error');
const helperEnd = script.indexOf('/** The realms a backup holds');
const { ApiError, postRestoreWithConfirmations } = runInNewContext(
  `${script.slice(helperStart, helperEnd)}\n({ ApiError, postRestoreWithConfirmations })`,
);

test('postRestoreWithConfirmations chains legacyBackupUnverified and restoreMissingRealms in either order', async () => {
  const sent = [];
  const prompts = [];
  const result = await postRestoreWithConfirmations(
    { fileName: 'hnmo-107.zip', installId: 'keepThisFolder' },
    async (body) => {
      sent.push({ ...body });
      if (sent.length === 1) throw new ApiError('older', 'legacyBackupUnverified', 'format 1');
      if (sent.length === 2) throw new ApiError('missing', 'restoreMissingRealms', 'hnmo_s9');
      return { dbRestored: true };
    },
    (msg) => {
      prompts.push(msg);
      return true;
    },
    (key, detail) => `${key}:${detail}`,
  );
  assert.deepEqual(result, { dbRestored: true });
  assert.deepEqual(prompts, ['restoreLegacyAnyway:format 1', 'restoreAnyway:hnmo_s9']);
  assert.deepEqual(sent, [
    { fileName: 'hnmo-107.zip', installId: 'keepThisFolder' },
    { fileName: 'hnmo-107.zip', installId: 'keepThisFolder', allowLegacyUnverified: true },
    { fileName: 'hnmo-107.zip', installId: 'keepThisFolder', allowLegacyUnverified: true, allowMissingRealms: true },
  ]);

  const reverseSent = [];
  const reverseResult = await postRestoreWithConfirmations(
    { fileName: 'hnmo-107.zip', installId: 'takeBackup' },
    async (body) => {
      reverseSent.push({ ...body });
      if (reverseSent.length === 1) throw new ApiError('missing', 'restoreMissingRealms', 'hnmo_s9');
      if (reverseSent.length === 2) throw new ApiError('older', 'legacyBackupUnverified', 'format 1');
      return { dbRestored: true };
    },
    () => true,
    (key, detail) => `${key}:${detail}`,
  );
  assert.deepEqual(reverseResult, { dbRestored: true });
  assert.deepEqual(reverseSent[2], {
    fileName: 'hnmo-107.zip',
    installId: 'takeBackup',
    allowMissingRealms: true,
    allowLegacyUnverified: true,
  });
});

test('postRestoreWithConfirmations cancels cleanly and rethrows non-confirmable errors', async () => {
  let calls = 0;
  const cancelled = await postRestoreWithConfirmations(
    { fileName: 'hnmo-107.zip' },
    async () => {
      calls++;
      throw new ApiError('older', 'legacyBackupUnverified', 'format 1');
    },
    () => false,
    (key, detail) => `${key}:${detail}`,
  );
  assert.equal(cancelled, null);
  assert.equal(calls, 1);

  let prompted = false;
  await assert.rejects(
    () =>
      postRestoreWithConfirmations(
        { fileName: 'bad.zip' },
        async () => {
          throw new ApiError('tampered', 'restoreFailed', 'bad hash');
        },
        () => {
          prompted = true;
          return true;
        },
        (key, detail) => `${key}:${detail}`,
      ),
    (err) => err instanceof ApiError && err.messageKey === 'restoreFailed',
  );
  assert.equal(prompted, false);
});
