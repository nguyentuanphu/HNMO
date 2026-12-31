import assert from 'node:assert/strict';
import test from 'node:test';
import {
  computeDecoupledTargetSize,
  resolveSelectionOutline,
  snapRenderScale,
  validateHudSkinTokens,
} from '../src/render/renderScaleAndSkin.ts';

test('snapRenderScale maps values to exact C4 tiers', () => {
  assert.equal(snapRenderScale(0.2), 0.5);
  assert.equal(snapRenderScale(0.65), 0.67);
  assert.equal(snapRenderScale(0.84), 0.85);
  assert.equal(snapRenderScale(1.4), 1.0);
  assert.equal(snapRenderScale(Number.NaN), 1.0);
});

test('computeDecoupledTargetSize scales 3D target while keeping UI at exact 1.0x', () => {
  const size = computeDecoupledTargetSize(1280, 720, 0.67, 2);
  assert.equal(size.uiWidth, 2560);
  assert.equal(size.uiHeight, 1440);
  assert.equal(size.uiScale, 1);
  assert.equal(size.renderScale, 0.67);
  assert.equal(size.sceneWidth, 1715);
  assert.equal(size.sceneHeight, 965);
});

test('validateHudSkinTokens accepts valid vector/steel themes and rejects bad hex', () => {
  const ok = validateHudSkinTokens({
    version: 1,
    theme: 'steel',
    tokens: { panelBg: '#121820E6', accent: '#c9a24a' },
  });
  assert.equal(ok.ok, true);

  const bad = validateHudSkinTokens({
    version: 2,
    theme: 'wood',
    tokens: { accent: 'gold' },
  });
  assert.equal(bad.ok, false);
  assert.ok(bad.errors.some((e) => e.includes('version')));
  assert.ok(bad.errors.some((e) => e.includes('theme')));
  assert.ok(bad.errors.some((e) => e.includes('tokens.accent')));
});

test('resolveSelectionOutline draws only when enabled and hovered or targeted', () => {
  assert.equal(resolveSelectionOutline({ enabled: false, hovered: true, targeted: true }).draw, false);
  assert.equal(resolveSelectionOutline({ enabled: true, hovered: false, targeted: false }).draw, false);
  const hostile = resolveSelectionOutline({ enabled: true, hovered: false, targeted: true, hostile: true });
  assert.equal(hostile.draw, true);
  assert.equal(hostile.widthPx, 2.5);
  assert.equal(hostile.colour[0], 1.0);
});
