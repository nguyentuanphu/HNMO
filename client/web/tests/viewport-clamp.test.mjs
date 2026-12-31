import assert from 'node:assert/strict';
import test from 'node:test';
import { clampOverlayPosition } from '../src/ui/viewportClampHelper.ts';

function assertInsideViewport(res, width, height, vpW, vpH, margin = 8) {
  const effectiveW = Math.min(width, res.maxWidth);
  const effectiveH = Math.min(height, res.maxHeight);
  assert.ok(res.left >= margin, `left ${res.left} < margin ${margin}`);
  assert.ok(res.top >= margin, `top ${res.top} < margin ${margin}`);
  assert.ok(res.left + effectiveW + margin <= vpW, `right edge overflows ${vpW}`);
  assert.ok(res.top + effectiveH + margin <= vpH, `bottom edge overflows ${vpH}`);
}

test('clampOverlayPosition stays inside viewport across mobile, laptop, and 4K', () => {
  const viewports = [
    [390, 844],
    [1280, 720],
    [3840, 2160],
  ];

  for (const [vpW, vpH] of viewports) {
    // Center anchor: default right/below placement.
    const center = clampOverlayPosition({
      anchorX: vpW / 2,
      anchorY: vpH / 2,
      width: 240,
      height: 180,
      viewportWidth: vpW,
      viewportHeight: vpH,
    });
    assertInsideViewport(center, 240, 180, vpW, vpH);

    // Bottom-right corner: must flip both X and Y.
    const corner = clampOverlayPosition({
      anchorX: vpW - 4,
      anchorY: vpH - 4,
      width: 240,
      height: 180,
      viewportWidth: vpW,
      viewportHeight: vpH,
    });
    assert.equal(corner.flippedX, true);
    assert.equal(corner.flippedY, true);
    assertInsideViewport(corner, 240, 180, vpW, vpH);

    // Top-left edge: stays clamped at margin.
    const topLeft = clampOverlayPosition({
      anchorX: -20,
      anchorY: -20,
      width: 200,
      height: 150,
      viewportWidth: vpW,
      viewportHeight: vpH,
    });
    assert.equal(topLeft.left, 8);
    assert.equal(topLeft.top, 8);
    assertInsideViewport(topLeft, 200, 150, vpW, vpH);
  }
});

test('clampOverlayPosition caps maxWidth and maxHeight when popover exceeds mobile viewport', () => {
  const res = clampOverlayPosition({
    anchorX: 195,
    anchorY: 422,
    width: 600,
    height: 1000,
    viewportWidth: 390,
    viewportHeight: 844,
    margin: 10,
  });
  assert.equal(res.maxWidth, 370);
  assert.equal(res.maxHeight, 824);
  assert.equal(res.left, 10);
  assert.equal(res.top, 10);
});
