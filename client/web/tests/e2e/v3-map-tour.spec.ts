import { test, expect } from '@playwright/test';
import { mkdirSync } from 'node:fs';
import path from 'node:path';
import { enterWorld, expectNoPageErrors, moveAndLand } from './helpers.js';
// @ts-expect-error ESM helper without d.ts
import { analyzePngFile, buildContactSheet } from '../../tools/v3-pixel-audit.mjs';

const SHOTS_DIR = process.env.V3_SHOTS ?? 'test-results/v3/maps';
const SHEETS_DIR = process.env.V3_SHEETS ?? 'test-results/v3-contact-sheets';
mkdirSync(SHOTS_DIR, { recursive: true });
mkdirSync(SHEETS_DIR, { recursive: true });

interface MapTourStop {
  map: string;
  viewpoints: { name: string; x: number; y: number }[];
}

const MAP_STOPS: MapTourStop[] = [
  { map: 'lorencia', viewpoints: [{ name: 'town', x: 138, y: 128 }, { name: 'east-bridge', x: 185, y: 128 }, { name: 'north-gate', x: 138, y: 80 }] },
  { map: 'noria', viewpoints: [{ name: 'town', x: 174, y: 112 }, { name: 'east', x: 198, y: 112 }] },
  { map: 'devias', viewpoints: [{ name: 'town', x: 212, y: 40 }, { name: 'castle', x: 222, y: 74 }] },
  { map: 'dungeon', viewpoints: [{ name: 'gate', x: 108, y: 245 }] },
  { map: 'losttower', viewpoints: [{ name: 'entry', x: 208, y: 78 }] },
  { map: 'atlans', viewpoints: [{ name: 'safe', x: 22, y: 22 }] },
  { map: 'tarkan', viewpoints: [{ name: 'safe', x: 196, y: 66 }] },
  { map: 'aida', viewpoints: [{ name: 'safe', x: 84, y: 14 }] },
  { map: 'elbeland', viewpoints: [{ name: 'town', x: 54, y: 220 }] },
];

test('V3 map tour checks pure-black, missing-texture surfaces, and __viewer missingAssets', async ({ page }) => {
  test.setTimeout(30 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (err) => errors.push(err.message));

  await enterWorld(page, process.env.ACCOUNT ?? 'test400');

  const failures: string[] = [];
  for (const stop of MAP_STOPS) {
    await moveAndLand(page, stop.map);
    const tiles: { path: string; label: string }[] = [];

    for (const vp of stop.viewpoints) {
      await page.evaluate(({ x, y }) => {
        const g = (window as unknown as { __game?: { online?: { walkTo(cell: { x: number; y: number }): boolean } } }).__game;
        g?.online?.walkTo({ x, y });
      }, vp);
      await page.waitForTimeout(2_500);

      const shotPath = path.join(SHOTS_DIR, `${stop.map}-${vp.name}.png`);
      await page.screenshot({ path: shotPath });
      tiles.push({ path: shotPath, label: `${stop.map}:${vp.name}` });

      const audit = await analyzePngFile(shotPath);
      if (!audit.ok) {
        failures.push(`${stop.map}/${vp.name}: ${audit.issues.join(', ')}`);
      }
    }

    const missing = await page.evaluate(() => {
      const v = (window as unknown as { __viewer?: { missingAssets?: readonly { map: number; objectId: number; file: string }[] } }).__viewer;
      return v?.missingAssets ?? [];
    });
    if (missing.length > 0) {
      failures.push(`${stop.map}: ${missing.length} missingAssets (${missing.slice(0, 5).map((m) => m.file).join(', ')})`);
    }

    await buildContactSheet(tiles, path.join(SHEETS_DIR, `map-${stop.map}.png`), { cols: 3 });
  }

  await expectNoPageErrors(errors);
  expect(failures, `V3 map tour failures:\n${failures.join('\n')}`).toEqual([]);
});
