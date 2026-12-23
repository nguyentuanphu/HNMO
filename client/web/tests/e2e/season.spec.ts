// The season of a world (S6.3 or S9): players pick it on the website and see it in the game's server list;
// the game then loads that season's data. Needs only the web client (no game server).
import { expect, test, type Page } from '@playwright/test';

function world(worldId: string, nameEn: string, nameVi: string, serverId: number, season?: 's6' | 's9') {
  return {
    worldId, nameEn, nameVi,
    ...(season ? { season, seasonBadge: season === 's9' ? 'S9' : 'S6.3' } : {}),
    isOpen: true, isRunning: true, openingDateSydney: '', totalPlayers: 1,
    experienceMultiplier: 1, dropMultiplier: 1, zenMultiplier: 1, eventPresetEn: 'Standard', eventPresetVi: 'Chuẩn',
    servers: [{ id: serverId, players: 1, capacity: 100, isRunning: true }],
  };
}

function server(id: number, description: string) {
  return {
    id, description, vipOnly: false, pvpEnabled: true, players: 1, capacity: 100,
    experienceRate: 1, masterExperienceRate: 1, dropRate: 1, zenRate: 1,
    maximumLevel: 400, maximumMasterLevel: 200, maximumCharactersPerAccount: 5, maximumPartySize: 5,
    classes: [], maps: [], events: [],
  };
}

const TWO_SEASONS = {
  updatedAt: new Date().toISOString(),
  worlds: [world('main', 'Origin', 'Khởi Nguyên', 0, 's6'), world('nine', 'Acheron', 'Acheron Mới', 5, 's9')],
  servers: [server(0, 'Classic'), server(5, 'New lands')],
};

// A server from before worlds had a season sends no season at all.
const OLD_SERVER = {
  updatedAt: new Date().toISOString(),
  worlds: [world('main', 'Origin', 'Khởi Nguyên', 0), world('second', 'Second', 'Thứ Hai', 1)],
  servers: [server(0, 'Classic'), server(1, 'Classic 2')],
};

async function routeWebsite(page: Page, snapshot: unknown): Promise<void> {
  await page.route('**/game-name.json', (route) => route.fulfill({ json: { name: 'HNMO', links: {} } }));
  await page.route('**/website/settings', (route) => route.fulfill({ json: { googleClientId: '' } }));
  await page.route('**/website/data', (route) => route.fulfill({ json: snapshot }));
  await page.route('**/data/seasons.json', (route) => route.fulfill({ status: 503 }));
  await page.route('**/website/details', (route) => route.fulfill({ status: 503 }));
  await page.route('**/website/news', (route) => route.fulfill({ json: { v: 1, enabled: false, posts: [] } }));
}

test('the website shows each world with its season and lets players pick S6.3 or S9, in EN and VI', async ({ page }) => {
  await routeWebsite(page, TWO_SEASONS);
  await page.goto('/home.html');
  await page.locator('#en').click();

  const worlds = page.locator('#worlds-group');
  await expect(worlds.locator('.world-card')).toHaveCount(2);
  await expect(worlds.locator('.world-card', { hasText: 'Origin' }).locator('.season-badge')).toHaveText('S6.3');
  await expect(worlds.locator('.world-card', { hasText: 'Acheron' }).locator('.season-badge')).toHaveText('S9');

  const picker = worlds.locator('.season-picker');
  await expect(picker.locator('button')).toHaveText(['All', 'S6.3', 'S9']);
  await expect(picker.locator('button[data-season="all"]')).toHaveAttribute('aria-pressed', 'true');

  await picker.locator('button[data-season="s9"]').click();
  await expect(worlds.locator('.world-card')).toHaveCount(1);
  await expect(worlds.locator('.world-card')).toContainText('Acheron');
  await expect(worlds.locator('.season-picker button[data-season="s9"]')).toHaveAttribute('aria-pressed', 'true');

  await worlds.locator('.season-picker button[data-season="s6"]').click();
  await expect(worlds.locator('.world-card')).toHaveCount(1);
  await expect(worlds.locator('.world-card')).toContainText('Origin');

  await page.locator('#vi').click();
  await expect(worlds.locator('.season-picker')).toContainText('Phiên bản');
  await expect(worlds.locator('.season-picker button[data-season="all"]')).toHaveText('Tất cả');
  await expect(worlds.locator('.world-card')).toContainText('Khởi Nguyên');
});

test('the website shows every season which is on, Arena too, and numbers the servers like the game', async ({ page }) => {
  const names = { s6: 'S6.3', s9: 'S9', arena: 'Arena', classic: 'Classic' } as const;
  const own = (season: keyof typeof names, experienceRate: number) => ({
    updatedAt: new Date().toISOString(),
    worlds: [{ ...world('main', 'Origin', 'Khởi Nguyên', 0), season, seasonBadge: names[season], servers: [0, 1].map((id) => ({ id, players: 1, capacity: 100, isRunning: true })) }],
    servers: [0, 1].map((id) => ({ ...server(id, `Server ${id}`), season, experienceRate: experienceRate + id })),
  });
  const asked: string[] = [];
  await routeWebsite(page, own('s6', 10));
  await page.route('**/data/seasons.json', (route) => route.fulfill({ json: { connect: { s6: 1, s9: 2, arena: 3, classic: 4 } } }));
  for (const [season, rate] of [['s9', 20], ['arena', 30], ['classic', 40]] as const)
    await page.route(`**/website/data/${season}`, (route) => { asked.push(season); return route.fulfill({ json: own(season, rate) }); });
  await page.goto('/home.html');
  await page.locator('#en').click();

  const worlds = page.locator('#worlds-group');
  await expect(worlds.locator('.season-picker button')).toHaveText(['All', 'S6.3', 'S9', 'Arena', 'Classic']);
  await expect(worlds.locator('.season-badge.season-arena')).toHaveText('Arena');
  await expect(worlds.locator('.world-servers button')).toHaveText(Array(4).fill(['Server 1 (1/100)', 'Server 2 (1/100)']).flat());

  // The second server of Arena: its own numbers, not those of another season's server with the same id.
  await worlds.locator('.world-card').nth(2).locator('.world-servers button').nth(1).click();
  await expect(page.locator('#stats .stat').nth(1)).toContainText('31×');
  await expect(worlds.locator('[aria-current="true"]')).toHaveCount(1);
  await expect(page.locator('#server-guide-season')).toHaveText('Arena');
  await expect(page.locator('#server option:checked')).toHaveText('Origin · Arena · Server 2');
  await page.locator('#server').selectOption({ label: 'Origin · S9 · Server 1' });
  await expect(page.locator('#stats .stat').nth(1)).toContainText('20×');
  await expect(page.locator('#server-guide-season')).toHaveText('S9');

  await page.locator('#vi').click();
  await expect(worlds.locator('.world-servers button').first()).toHaveText('Máy chủ 1 (1/100)');
  expect(asked.sort()).toEqual(['arena', 'classic', 's9']);
});

test('a Season 9 world inside the Season 6.3 server does not hide the real Season 9', async ({ page }) => {
  await routeWebsite(page, { ...TWO_SEASONS, servers: [{ ...server(0, 'Classic'), season: 's6' }, { ...server(5, 'New lands'), season: 's9' }] });
  await page.route('**/data/seasons.json', (route) => route.fulfill({ json: { connect: { s6: 1, s9: 2 } } }));
  await page.route('**/website/data/s9', (route) => route.fulfill({ json: {
    updatedAt: new Date().toISOString(), worlds: [world('main', 'Elveland', 'Elveland', 0, 's9')], servers: [{ ...server(0, 'Server 0'), season: 's9' }],
  } }));
  await page.goto('/home.html');
  await page.locator('#en').click();
  await expect(page.locator('#worlds-group .world-card')).toHaveCount(3);
  await expect(page.locator('#worlds-group')).toContainText('Elveland');
});

test('choosing a season on the website also chooses one of its servers', async ({ page }) => {
  await routeWebsite(page, {
    updatedAt: new Date().toISOString(),
    worlds: [
      { ...world('main', 'Origin', 'Khởi Nguyên', 0, 's6'), servers: [0, 1, 2].map((id) => ({ id, players: 1, capacity: 100, isRunning: true })) },
      world('nine', 'Acheron', 'Acheron Mới', 0, 's9'),
    ],
    servers: [...[0, 1, 2].map((id) => ({ ...server(id, `Server ${id}`), season: 's6', experienceRate: 10 + id })), { ...server(0, 'Server 0'), season: 's9', experienceRate: 90 }],
  });
  await page.goto('/home.html');
  await page.locator('#en').click();
  const worlds = page.locator('#worlds-group');
  await worlds.locator('.world-servers button').nth(2).click();
  await expect(page.locator('#stats .stat').nth(1)).toContainText('12×');
  await worlds.locator('.season-picker button[data-season="s9"]').click();
  await expect(page.locator('#stats .stat').nth(1)).toContainText('90×');
  await expect(page.locator('#server option:checked')).toHaveText('Acheron · S9 · Server 1');
  await expect(worlds.locator('[aria-current="true"]')).toHaveCount(1);
});

test('a server without seasons shows every world as S6.3 and no season choice', async ({ page }) => {
  await routeWebsite(page, OLD_SERVER);
  await page.goto('/home.html');
  await page.locator('#en').click();

  const worlds = page.locator('#worlds-group');
  await expect(worlds.locator('.world-card')).toHaveCount(2);
  await expect(worlds.locator('.season-badge')).toHaveText(['S6.3', 'S6.3']);
  await expect(worlds.locator('.season-picker')).toHaveCount(0);
});

test("the game's server list shows the season and the game loads the picked world's data", async ({ page }) => {
  await routeWebsite(page, TWO_SEASONS);
  await page.goto('/index.html');

  const result = await page.evaluate(async () => {
    const { describeServerChoice } = await import('/js/main.js' as string) as {
      describeServerChoice(id: number, load: number, meta?: Record<string, unknown>, vi?: boolean): string;
    };
    const { setSeason, currentSeason, seasonDataUrl } = await import('/js/dataRoot.js' as string) as {
      setSeason(key: 's6' | 's9'): void; currentSeason(): string; seasonDataUrl(url: string): string;
    };
    const { resolveDataUrl } = await import('/js/bmd.js' as string) as { resolveDataUrl(url: string): string };
    const { dataUrl } = await import('/js/audio/audioSystem.js' as string) as { dataUrl(file: string): string };

    const six = describeServerChoice(0, 10, { worldLabel: 'Origin', season: 's6', description: 'Classic' }, false);
    const nine = describeServerChoice(5, 10, { worldLabel: 'Acheron', season: 's9', description: 'New lands' }, false);
    const alone = describeServerChoice(0, 10, undefined, false);

    const before = { season: currentSeason(), model: resolveDataUrl('/data/Monster/Monster01.bmd'), sound: dataUrl('Data/Sound/a.wav') };
    setSeason('s9');
    const inNine = {
      season: currentSeason(),
      model: resolveDataUrl('/data/Monster/Monster01.bmd'),
      map: resolveDataUrl('/data/World83/EncTerrain83.map'),
      sound: dataUrl('Data/Sound/a.wav'),
      twice: seasonDataUrl('/data/s9/Monster/Monster01.bmd'),
      other: resolveDataUrl('/website/data'),
    };
    setSeason('s6');
    const after = { season: currentSeason(), model: resolveDataUrl('/data/Monster/Monster01.bmd') };
    return { six, nine, alone, before, inNine, after };
  });

  expect(result.six).toContain('season-badge season-s6');
  expect(result.six).toContain('>S6.3<');
  expect(result.nine).toContain('season-badge season-s9');
  expect(result.nine).toContain('>S9<');
  expect(result.alone).not.toContain('season-badge');

  expect(result.before).toEqual({ season: 's6', model: '/data/Monster/Monster01.bmd', sound: '/data/Sound/a.wav' });
  expect(result.inNine).toEqual({
    season: 's9',
    model: '/data/s9/Monster/Monster01.bmd',
    map: '/data/s9/World83/EncTerrain83.map',
    sound: '/data/s9/Sound/a.wav',
    twice: '/data/s9/Monster/Monster01.bmd',
    other: '/website/data',
  });
  expect(result.after).toEqual({ season: 's6', model: '/data/Monster/Monster01.bmd' });
});

test("a Season 9 server is named from its own program's worlds, like a Season 6.3 server", async ({ page }) => {
  await routeWebsite(page, TWO_SEASONS);
  await page.goto('/index.html');

  const result = await page.evaluate(async () => {
    type Meta = Record<string, unknown>;
    const { describeServerChoice, seasonNineServerMeta } = await import('/js/main.js' as string) as {
      describeServerChoice(id: number, load: number, meta?: Meta, vi?: boolean, inSeasonColumn?: boolean): string;
      seasonNineServerMeta(id: number, own: Map<number, Meta>, seasonSix: Map<number, Meta>): Meta | undefined;
    };
    // Season 9's program lists its servers from id 0, in its own default world (season left out by an older one).
    const own = new Map<number, Meta>([[0, { worldLabel: 'World 1 — Origin', description: 'Server 0' }]]);
    const seasonSix = new Map<number, Meta>([[0, { worldLabel: 'World 1 — Origin', season: 's6', description: 'Server 0' }], [5, { worldLabel: 'Acheron', season: 's9', description: 'New lands' }]]);
    const named = seasonNineServerMeta(0, own, seasonSix);
    return {
      named,
      nineColumn: describeServerChoice(0, 0, named, false, true),
      sixColumn: describeServerChoice(0, 0, seasonSix.get(0), false, true),
      // Without its own program's data: only a Season 9 world of Season 6.3's data names it, else the plain fallback.
      fallback: seasonNineServerMeta(5, new Map(), seasonSix)?.worldLabel,
      notSeasonSix: describeServerChoice(0, 0, seasonNineServerMeta(0, new Map(), seasonSix), false, true),
    };
  });

  expect(result.named?.season).toBe('s9');
  // i263: an uncustomized "Server N" description falls back to "<world>-<channel>", the same as on desktop.
  expect(result.nineColumn).toContain('World 1 — Origin — World 1 — Origin-1 0%');
  expect(result.nineColumn).not.toContain('Server 0');
  expect(result.nineColumn.replace(/<small>.*$/, '')).toBe(result.sixColumn.replace(/<small>.*$/, ''));
  expect(result.fallback).toBe('Acheron');
  expect(result.notSeasonSix).toContain('World 1-1 0%');
  expect(result.notSeasonSix).not.toContain('Origin');
});

test('the web server says which seasons it has data for, and a Season 9 address falls back to the base game', async ({ request }) => {
  const seasons = await request.get('/data/seasons.json');
  expect(seasons.ok()).toBeTruthy();
  expect((await seasons.json()).s6).toBe(true);

  // Whatever a season's pack doesn't have comes from the base game: the same bytes as the Season 6 address.
  const [base, nine] = await Promise.all([request.get('/data/Local/pet.bmd'), request.get('/data/s9/Local/pet.bmd')]);
  expect(base.ok()).toBeTruthy();
  expect(nine.ok()).toBeTruthy();
  expect((await nine.body()).equals(await base.body())).toBe(true);
});
