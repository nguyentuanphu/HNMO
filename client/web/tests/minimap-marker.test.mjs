import assert from 'node:assert/strict';
import test from 'node:test';
import {
  clampMuCoord,
  getMapTitle,
  normalizeMinimapMarkers,
  pickTopMarkerAt,
} from '../src/ui/minimapMarkerHelper.ts';
import { elementToQuad, rotateQuad90Cw } from '../public/js/ui/miniMap.js';

test('clamps MU coordinates strictly to 0..255', () => {
  assert.equal(clampMuCoord(-10), 0);
  assert.equal(clampMuCoord(0), 0);
  assert.equal(clampMuCoord(125.6), 126);
  assert.equal(clampMuCoord(255), 255);
  assert.equal(clampMuCoord(999), 255);
  assert.equal(clampMuCoord(Number.NaN), 0);
});

test('prioritizes overlapping markers as Self > Party > Boss > NPC > Portal', () => {
  const markers = [
    { id: 'portal-1', kind: 'portal', x: 120, y: 120 },
    { id: 'boss-1', kind: 'boss', x: 120, y: 120 },
    { id: 'self-1', kind: 'self', x: 120, y: 120 },
    { id: 'npc-1', kind: 'npc', x: 120, y: 120 },
    { id: 'party-1', kind: 'party', x: 120, y: 120 },
  ];

  const sorted = normalizeMinimapMarkers(markers);
  assert.deepEqual(
    sorted.map((m) => m.kind),
    ['portal', 'npc', 'boss', 'party', 'self'],
  );

  // Top marker at (120, 120) must be self, then party if self removed, etc.
  assert.equal(pickTopMarkerAt(markers, 120, 120)?.kind, 'self');
  assert.equal(
    pickTopMarkerAt(
      markers.filter((m) => m.kind !== 'self'),
      120,
      120,
    )?.kind,
    'party',
  );
  assert.equal(
    pickTopMarkerAt(
      markers.filter((m) => m.kind !== 'self' && m.kind !== 'party'),
      120,
      120,
    )?.kind,
    'boss',
  );
  assert.equal(pickTopMarkerAt(markers, 10, 10), null);
});

test('returns localized EN and VI map titles with season gating across Classic, S6.3, S9, and Arena', () => {
  assert.equal(getMapTitle(0, 'classic', 'en'), 'Lorencia');
  assert.equal(getMapTitle(1, 'classic', 'vi'), 'Hầm Ngục');
  assert.equal(getMapTitle(6, 'arena', 'vi'), 'Đấu Trường Arena');

  // S6.3 and S9 maps hidden on Classic.
  assert.equal(getMapTitle(51, 'classic', 'en'), 'Map #51');
  assert.equal(getMapTitle(51, 's6.3', 'en'), 'Elbeland');
  assert.equal(getMapTitle(91, 's6.3', 'vi'), 'Bản đồ #91');
  assert.equal(getMapTitle(91, 's9', 'en'), 'Acheron');
});

test('rotateQuad90Cw turns the Season 9 NaviMap quad 90 degrees clockwise in place', () => {
  const base = {
    topLeft: { x: 100, y: 200 },
    topRight: { x: 300, y: 200 },
    bottomLeft: { x: 100, y: 400 },
  };
  const rotated = rotateQuad90Cw(base);
  assert.deepEqual(rotated, {
    topLeft: { x: 300, y: 200 },
    topRight: { x: 300, y: 400 },
    bottomLeft: { x: 100, y: 200 },
  });
  const m = elementToQuad(rotated, 200, 200);
  // Texture (0,0) -> topRight (300, 200); texture (200, 0) -> bottomRight (300, 400); texture (0, 200) -> topLeft (100, 200).
  assert.equal(m.e, 300);
  assert.equal(m.f, 200);
  assert.equal(m.a, 0);
  assert.equal(m.b, 1);
  assert.equal(m.c, -1);
  assert.equal(m.d, 0);
});
