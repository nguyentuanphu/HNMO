import test from 'node:test';
import assert from 'node:assert/strict';
import {
  parseArgs,
  detectOffscreen,
  detectOverlaps,
  buildSweepPlan,
  launchOptionsForEngine,
  DEFAULT_ENGINES,
  DEFAULT_VIEWPORTS,
  AUDIT_WINDOWS,
} from '../../../tools/local-checks/web-player-layout-sweep.mjs';

test('parseArgs reads --url, HNMO_TRIAL_URL, --engines, --viewports, and --dry-run', () => {
  const opts = parseArgs(['--dry-run', '--url', 'https://trial.example.com/', '--engines', 'webkit,chromium', '--viewports', '844x390,390x844,1366x768']);
  assert.equal(opts.dryRun, true);
  assert.equal(opts.url, 'https://trial.example.com');
  assert.deepEqual(opts.engines, ['webkit', 'chromium']);
  assert.equal(opts.viewports.length, 3);
  assert.equal(opts.viewports[0].isMobile, true);
  assert.equal(opts.viewports[2].isMobile, false);

  const fromEnv = parseArgs(['--dry-run'], { HNMO_TRIAL_URL: 'http://192.168.1.10:18080' });
  assert.equal(fromEnv.url, 'http://192.168.1.10:18080');
  assert.deepEqual(fromEnv.engines, DEFAULT_ENGINES);
  assert.equal(fromEnv.viewports.length, DEFAULT_VIEWPORTS.length);
});

test('detectOffscreen reports left/top/right/bottom overflow and ignores in-bounds panels', () => {
  const vp = { width: 390, height: 844 };
  const issues = detectOffscreen([
    { id: 'ok-panel', left: 10, top: 20, right: 380, bottom: 500, width: 370, height: 480 },
    { id: 'wide-panel', left: -8, top: 10, right: 420, bottom: 900, width: 428, height: 890 },
  ], vp);
  assert.equal(issues.length, 1);
  assert.equal(issues[0].target, 'wide-panel');
  assert.deepEqual(issues[0].sides, ['left(-8px)', 'right(+30px)', 'bottom(+56px)']);
});

test('detectOverlaps flags covering panels across groups and ignores same-group elements', () => {
  const issues = detectOverlaps([
    { id: 'rml-my_inventory', group: 'rml-my_inventory', left: 100, top: 50, right: 300, bottom: 400, width: 200, height: 350 },
    { id: 'hud-bar', group: 'hud', left: 0, top: 360, right: 390, bottom: 420, width: 390, height: 60 },
    { id: 'rml-my_inventory-child', group: 'rml-my_inventory', left: 120, top: 80, right: 200, bottom: 160, width: 80, height: 80 },
  ]);
  assert.equal(issues.length, 1);
  assert.equal(issues[0].kind, 'overlap');
  assert.equal(issues[0].target, 'rml-my_inventory');
  assert.equal(issues[0].other, 'hud-bar');
  assert.deepEqual(issues[0].overlapPx, { width: 200, height: 40, area: 8000 });
});

test('buildSweepPlan covers both engines, all three viewports, and every audit window', () => {
  const opts = parseArgs(['--dry-run', '--url', 'http://127.0.0.1:18080']);
  const plan = buildSweepPlan(opts);
  assert.equal(plan.mode, 'dry-run');
  assert.equal(plan.engineCount, 2);
  assert.equal(plan.viewportCount, 3);
  assert.equal(plan.windowCount, AUDIT_WINDOWS.length);
  assert.equal(plan.totalCaptures, 2 * 3 * AUDIT_WINDOWS.length);
  assert.equal(plan.matrix.length, 6);
  assert.equal(plan.matrix[0].windows[0].screenshot, 'screenshots/webkit-844x390-character_info.png');
});

test('launchOptionsForEngine uses installed Chrome channel for chromium only', () => {
  assert.deepEqual(launchOptionsForEngine('chromium', false), { headless: true, channel: 'chrome' });
  assert.deepEqual(launchOptionsForEngine('chromium', true), { headless: false, channel: 'chrome' });
  assert.deepEqual(launchOptionsForEngine('webkit', false), { headless: true });
});
