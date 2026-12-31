import test from 'node:test';
import assert from 'node:assert/strict';
import {
  bagFullAlertText,
  computeLootDelta,
  countJewels,
  DoubleTapTracker,
  formatPowerSaverMetrics,
  isPowerSaverAllowed,
  shouldRenderPowerSaverFrame,
} from '../public/js/ui/powerSaverOverlay.js';
import {
  buildAutoPlayPowerSaverOverlay,
  POWER_SAVER_TARGET_FPS,
} from '../public/js/ui/mobileHudAndPowerSaver.js';

test('row 84: Power Saver is allowed in Classic 0.97d and all other realms', () => {
  assert.equal(isPowerSaverAllowed('classic'), true);
  assert.equal(isPowerSaverAllowed(' Classic '), true);
  assert.equal(isPowerSaverAllowed('s6'), true);
  assert.equal(isPowerSaverAllowed('s9'), true);
  assert.equal(isPowerSaverAllowed('arena'), true);

  const en = buildAutoPlayPowerSaverOverlay({
    realmKey: 'classic',
    enabled: true,
    level: 200,
    expPercent: 55.2,
    zenLooted: 12000,
    jewelsLooted: 3,
  }, 'en');
  assert.equal(en.enabled, true);
  assert.equal(en.classicLockedOff, false);
  assert.equal(en.targetFps, POWER_SAVER_TARGET_FPS);
  assert.ok(en.dimOpacity >= 0.65 && en.dimOpacity <= 0.92);
});

test('row 84: 15 FPS render gate skips 75% of draws at 60 Hz while simulation ticks stay 100%', () => {
  const frameStepMs = 1000 / 60;
  let lastRenderMs = -Infinity;
  let ticks = 0;
  let drawn = 0;
  let skipped = 0;

  for (let i = 0; i < 600; i++) {
    const now = i * frameStepMs;
    ticks++;
    if (shouldRenderPowerSaverFrame(now, lastRenderMs, true, POWER_SAVER_TARGET_FPS)) {
      lastRenderMs = now;
      drawn++;
    } else {
      skipped++;
    }
  }

  assert.equal(ticks, 600);
  assert.ok(drawn >= 145 && drawn <= 155, `expected ~150 drawn frames, got ${drawn}`);
  const savedPct = (skipped / ticks) * 100;
  assert.ok(savedPct >= 74 && savedPct <= 76, `expected ~75% skipped, got ${savedPct.toFixed(1)}%`);

  const summaryEn = formatPowerSaverMetrics({
    drawn,
    skipped,
    elapsedMs: 10000,
    savedPercent: savedPct,
    effectiveDrawFps: drawn / 10,
  }, 'en');
  assert.match(summaryEn, /Draw:/);
  assert.match(summaryEn, /75%/);
});

test('row 84: inactive power saver never skips frames', () => {
  assert.equal(shouldRenderPowerSaverFrame(10, 10, false), true);
  assert.equal(shouldRenderPowerSaverFrame(16, 15, false), true);
});

test('row 84: double-tap exits within 400ms and rejects slow taps', () => {
  const taps = new DoubleTapTracker();
  assert.equal(taps.registerTap(1000), false);
  assert.equal(taps.registerTap(1250), true);
  // Third tap immediately after exit must start a new pair
  assert.equal(taps.registerTap(1350), false);
  assert.equal(taps.registerTap(1900), false);
  assert.equal(taps.registerTap(2299), true);
});

test('row 84: jewel counting, loot delta, and EN/VI bag-full alert', () => {
  const items = [
    { group: 14, number: 13, name: 'Jewel of Bless' },
    { group: 12, number: 15, name: 'Jewel of Chaos' },
    { name: 'Gemstone' },
    { name: 'Ngọc tâm linh' },
    { group: 0, number: 1, name: 'Short Sword' },
  ];
  assert.equal(countJewels(items), 4);
  assert.equal(computeLootDelta(55000, 50000), 5000);
  assert.equal(computeLootDelta(40000, 50000), 0);

  assert.match(bagFullAlertText('en'), /Bag is full/i);
  assert.match(bagFullAlertText('vi'), /Túi đồ đã đầy/i);
});

test('row 84: PowerSaverOverlay starts with display:none and toggles display with hidden', async () => {
  const { PowerSaverOverlay } = await import('../public/js/ui/powerSaverOverlay.js');
  const makeEl = () => ({
    id: '',
    hidden: false,
    textContent: '',
    style: { cssText: '', display: '', background: '', whiteSpace: '' },
    children: [],
    setAttribute() {},
    addEventListener() {},
    append(...nodes) { this.children.push(...nodes); },
    appendChild(node) { this.children.push(node); },
    remove() {},
  });
  const parent = makeEl();
  const prevDoc = globalThis.document;
  globalThis.document = { createElement: () => makeEl(), body: parent };
  try {
    const overlay = new PowerSaverOverlay({ parent });
    const root = parent.children[0];
    assert.equal(root.hidden, true);
    assert.match(root.style.cssText, /display:\s*none\b/);
    assert.doesNotMatch(root.style.cssText, /display:\s*flex\b/);

    const entered = overlay.enter({
      realmKey: 's6',
      locale: 'en',
      autoPlayActive: true,
      heroDead: false,
      level: 10,
      expPercent: 50,
      zen: 0,
      jewels: 0,
      freeBagCells: 5,
    }, 0);
    assert.equal(entered, true);
    assert.equal(root.hidden, false);
    assert.equal(root.style.display, 'flex');

    overlay.exit('manual');
    assert.equal(root.hidden, true);
    assert.equal(root.style.display, 'none');
  } finally {
    globalThis.document = prevDoc;
  }
});
