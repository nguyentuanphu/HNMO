import assert from 'node:assert/strict';
import test from 'node:test';
import {
  SCREENSHOT_TOASTS,
  buildScreenshotFilename,
  captureCanvasScreenshot,
  sanitizeFilenamePart,
} from '../src/ui/screenshotHelper.ts';

test('sanitizeFilenamePart and buildScreenshotFilename prevent path traversal and produce deterministic PNG names', () => {
  assert.equal(sanitizeFilenamePart('../../etc/passwd'), 'etcpasswd');
  assert.equal(sanitizeFilenamePart('Hero: <Dark> *Knight*?'), 'Hero-Dark-Knight');
  assert.equal(sanitizeFilenamePart('   ', 'hero'), 'hero');
  assert.equal(sanitizeFilenamePart('a'.repeat(80)).length, 32);

  const fixed = new Date('2026-12-30T02:55:07Z');
  const name = buildScreenshotFilename({
    realmName: 'Origin-2',
    characterName: 'AmTrial/Dw',
    now: fixed,
  });
  assert.equal(name, 'HNMO_Origin-2_AmTrialDw_20261230-025507.png');
});

test('captureCanvasScreenshot handles success, empty canvas, tainted SecurityError, and generic errors', () => {
  const fixed = new Date('2026-12-30T02:55:07Z');
  const input = { realmName: 'S6', characterName: 'Hero', now: fixed };

  const ok = captureCanvasScreenshot(
    { width: 1280, height: 720, toDataURL: () => 'data:image/png;base64,iVBORw0KGgo=' },
    input,
  );
  assert.equal(ok.ok, true);
  assert.equal(ok.reason, null);
  assert.equal(ok.toastEn, SCREENSHOT_TOASTS.en.saved);
  assert.equal(ok.toastVi, SCREENSHOT_TOASTS.vi.saved);

  const zero = captureCanvasScreenshot({ width: 0, height: 0, toDataURL: () => '' }, input);
  assert.equal(zero.ok, false);
  assert.equal(zero.reason, 'empty-canvas');

  const emptyUrl = captureCanvasScreenshot({ width: 800, height: 600, toDataURL: () => 'data:,' }, input);
  assert.equal(emptyUrl.ok, false);
  assert.equal(emptyUrl.reason, 'empty-canvas');

  const tainted = captureCanvasScreenshot(
    {
      width: 800,
      height: 600,
      toDataURL() { throw Object.assign(new Error('tainted'), { name: 'SecurityError' }); },
    },
    input,
  );
  assert.equal(tainted.ok, false);
  assert.equal(tainted.reason, 'tainted-canvas');
  assert.equal(tainted.toastVi, SCREENSHOT_TOASTS.vi.tainted);

  const generic = captureCanvasScreenshot(
    {
      width: 800,
      height: 600,
      toDataURL() { throw new Error('webgl lost'); },
    },
    input,
  );
  assert.equal(generic.ok, false);
  assert.equal(generic.reason, 'export-failed');
});
