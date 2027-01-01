import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const builtPath = path.resolve(__dirname, '../public/js/websiteWorldRates.js');
const srcPath = path.resolve(__dirname, '../src/websiteWorldRates.ts');
const modPath = fs.existsSync(builtPath) ? builtPath : srcPath;
const { formatWorldRateRange, resolveWorldCardRates } = await import(pathToFileURL(modPath).href);

test('world card uses live server rates even when world was saved with 1', () => {
  const world = {
    season: 's6',
    experienceMultiplier: 1,
    dropMultiplier: 1,
    zenMultiplier: 1,
    servers: [{ id: 0 }, { id: 1 }],
  };
  const servers = [
    { id: 0, season: 's6', experienceRate: 900, dropRate: 3, zenRate: 1000 },
    { id: 1, season: 's6', experienceRate: 900, dropRate: 3, zenRate: 1000 },
  ];

  const resolved = resolveWorldCardRates(world, servers);
  assert.deepEqual(resolved, {
    expMin: 900,
    expMax: 900,
    dropMin: 3,
    dropMax: 3,
    zenMin: 1000,
    zenMax: 1000,
  });
  assert.equal(formatWorldRateRange(resolved.expMin, resolved.expMax, 'en'), '×900');
  assert.equal(formatWorldRateRange(resolved.expMin, resolved.expMax, 'vi'), '×900');
});

test('world card formats differing server rates as a range in EN and VI', () => {
  const world = {
    season: 's6',
    experienceMultiplier: 1,
    dropMultiplier: 1,
    zenMultiplier: 1,
    servers: [{ id: 0 }, { id: 1 }],
  };
  const servers = [
    { id: 0, season: 's6', experienceRate: 100, dropRate: 2, zenRate: 500 },
    { id: 1, season: 's6', experienceRate: 900, dropRate: 3, zenRate: 1000 },
  ];

  const resolved = resolveWorldCardRates(world, servers);
  assert.equal(formatWorldRateRange(resolved.expMin, resolved.expMax, 'en'), '×100 to ×900');
  assert.equal(formatWorldRateRange(resolved.expMin, resolved.expMax, 'vi'), '×100 đến ×900');
  assert.equal(formatWorldRateRange(resolved.dropMin, resolved.dropMax, 'en'), '×2 to ×3');
  assert.equal(formatWorldRateRange(resolved.zenMin, resolved.zenMax, 'vi'), '×500 đến ×1000');
});

test('world card matches servers by season across all four realms', () => {
  const servers = [
    { id: 0, season: 's6', experienceRate: 900, dropRate: 3, zenRate: 1000 },
    { id: 0, season: 's9', experienceRate: 50, dropRate: 2, zenRate: 100 },
    { id: 0, season: 'arena', experienceRate: 200, dropRate: 4, zenRate: 300 },
    { id: 0, season: 'classic', experienceRate: 5, dropRate: 1.5, zenRate: 10 },
  ];

  for (const [season, expectedExp] of [['s6', 900], ['s9', 50], ['arena', 200], ['classic', 5]]) {
    const resolved = resolveWorldCardRates(
      { season, experienceMultiplier: 1, dropMultiplier: 1, zenMultiplier: 1, servers: [{ id: 0 }] },
      servers,
    );
    assert.equal(resolved.expMin, expectedExp);
  }
});

test('world card falls back to world multiplier max when no server list is present', () => {
  const resolved = resolveWorldCardRates(
    {
      season: 's6',
      experienceMultiplier: 100,
      experienceMultiplierMax: 900,
      dropMultiplier: 3,
      zenMultiplier: 1000,
      servers: [{ id: 0 }, { id: 1 }],
    },
    undefined,
  );
  assert.equal(formatWorldRateRange(resolved.expMin, resolved.expMax, 'en'), '×100 to ×900');
  assert.equal(formatWorldRateRange(resolved.dropMin, resolved.dropMax, 'en'), '×3');
});
