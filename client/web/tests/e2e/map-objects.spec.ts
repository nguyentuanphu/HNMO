// The world objects' textures (world.ts, objectTextureFolders), checked without a game server: the map is built
// with the game's own code. Devias's weapon racks (Object3) name item textures (sword14, hound_shield1, shield05, ...)
// that only Item/ has; the desktop finds them by name, the web drew them grey until the map check of 2026-11-20.
import { test, expect, type Page } from '@playwright/test';

const PAGE = '/map-objects.html';

async function openPage(page: Page): Promise<void> {
  await page.route(`**${PAGE}`, (route) => route.fulfill({
    contentType: 'text/html',
    body: '<!doctype html><html><head><script type="importmap">{"imports":{"three":"/vendor/three/build/three.module.js","three/":"/vendor/three/"}}</script></head><body></body></html>',
  }));
  await page.goto(PAGE);
}

/** The object meshes of a map drawn without a texture, by model file. */
const untexturedObjects = (page: Page, map: number): Promise<{ meshes: number; untextured: Record<string, number> }> => page.evaluate(async (mapNumber) => {
  const THREE = await import('three');
  // The built game module (public/js), loaded by the page itself: typed here by what this test uses.
  type Object3 = { userData: { model?: unknown } };
  type World = {
    loadWorldData(map: number): Promise<unknown>;
    createWorld(data: unknown, fog: { color: unknown; near: number; far: number }): Promise<{ group: { children: Object3[] } }>;
  };
  const world = (await import('/js/world.js' as string)) as World;
  const data = await world.loadWorldData(mapNumber);
  const built = await world.createWorld(data, { color: new THREE.Color(0), near: 2600, far: 4200 });
  const untextured: Record<string, number> = {};
  let meshes = 0;
  for (const child of built.group.children) {
    const model = child.userData.model as string | undefined;
    if (!model) continue;
    meshes++;
    const material = (child as unknown as { material: { visible: boolean; map: unknown } }).material;
    if (material.visible && !material.map) untextured[model] = (untextured[model] ?? 0) + 1;
  }
  return { meshes, untextured };
}, map);

test('Devias\'s weapon racks are drawn with the items\' textures', async ({ page }) => {
  test.setTimeout(3 * 60_000);
  page.on('pageerror', (error) => { throw error; });
  await openPage(page);
  const devias = await untexturedObjects(page, 2);
  expect(devias.meshes).toBeGreaterThan(100);
  expect(devias.untextured).toEqual({});
});

// i385: bones lie in the grass of Crywolf and three other maps, and the statues of map 102 wear a player's armour. Their
// textures are in Monster/, Skill/, Player/ and NPC/ only; the desktop finds them by name, the web drew them grey.
for (const { map, models } of [
  { map: 34, models: ['Object43.bmd', 'Object44.bmd'] },
  { map: 63, models: ['Object09.bmd', 'Object10.bmd'] },
  { map: 102, models: ['Object04.bmd'] },
]) {
  test(`The objects of map ${map} are drawn with the textures of other folders`, async ({ page }) => {
    test.setTimeout(3 * 60_000);
    page.on('pageerror', (error) => { throw error; });
    await openPage(page);
    const built = await untexturedObjects(page, map);
    expect(built.meshes).toBeGreaterThan(10);
    for (const model of models) {
      expect(Object.keys(built.untextured).filter((name) => name.endsWith(model)), model).toEqual([]);
    }
  });
}

// The same texture name stands for two pictures: the objects of a Season 9 map keep the one of their own folder.
for (const { season, map, name, own } of [
  { season: 's6', map: 100, name: 'skull', own: 'object101' },
  { season: 's9', map: 100, name: 'skull', own: 'object101' },
  { season: 's6', map: 102, name: 'kni00', own: 'object103' },
  { season: 's9', map: 102, name: 'kni00', own: 'object103' },
]) {
  test(`Map ${map} in ${season} draws ${name} from its own folder`, async ({ page }) => {
    test.setTimeout(3 * 60_000);
    const asked: string[] = [];
    page.on('response', (response) => {
      const parts = new URL(response.url()).pathname.toLowerCase().split('/');
      if (response.ok() && parts.at(-1)!.replace(/\.\w+$/, '') === name) asked.push(parts.at(-2)!);
    });
    await openPage(page);
    await page.evaluate(async (key) => {
      // The page's own modules load the manifest once, before the season is picked, as the game does.
      await ((await import('/js/bmd.js' as string)) as { loadTexture(dir: string, file: string): Promise<unknown> }).loadTexture('Item', 'sword14.jpg');
      ((await import('/js/dataRoot.js' as string)) as { setSeason(season: string): void }).setSeason(key);
    }, season);
    await untexturedObjects(page, map);
    expect([...new Set(asked)]).toEqual([own]);
  });
}
