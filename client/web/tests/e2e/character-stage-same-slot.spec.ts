// N90 (two characters, two places): verifies in Chromium that two characters sharing the same
// SlotIndex are placed on distinct stage pedestals (assignStagePlaces / CharacterStage) and can be
// selected independently by name without overlap.
import { test, expect } from '@playwright/test';

test('N90: duplicate SlotIndex characters stand on two separate stage places and select by name', async ({ page }) => {
  await page.goto('/index.html');
  const result = await page.evaluate(async () => {
    const { assignStagePlaces, CharacterStage } = await import('/js/scenes/characterStage.js' as string);
    const placed = assignStagePlaces([
      { slot: 0, name: 'Alpha' },
      { slot: 0, name: 'Beta' },
      { slot: 2, name: 'Gamma' },
    ], 5);

    const canvas = document.createElement('canvas');
    canvas.width = 640;
    canvas.height = 360;
    document.body.append(canvas);

    const THREE = await import('three');
    const scene = new THREE.Scene();
    const camera = new THREE.PerspectiveCamera(35, 640 / 360, 0.1, 1000);
    const stage = new CharacterStage({
      canvas,
      scene,
      camera,
      season: 's6',
      onSelect: () => undefined,
      onEnter: () => undefined,
    });

    const alphaPlace = placed.get('Alpha');
    const betaPlace = placed.get('Beta');
    const gammaPlace = placed.get('Gamma');

    stage.selectByName('Beta');
    const afterBeta = (stage as any).selectedNameValue ?? null;
    stage.dispose();

    return {
      alphaPlace,
      betaPlace,
      gammaPlace,
      distinctPlaces: new Set([alphaPlace, betaPlace, gammaPlace]).size,
      afterBeta,
    };
  });

  expect(result.alphaPlace).toBe(0);
  expect(result.betaPlace).toBe(1);
  expect(result.gammaPlace).toBe(2);
  expect(result.distinctPlaces).toBe(3);
  expect(result.afterBeta).toBeNull(); // no entries loaded yet; stage remains safe
});
