import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const js = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../public/js');
const load = (file) => import(pathToFileURL(path.join(js, file)).href);

const { REALM_KEYS, RealmDiscovery, parseSeasons } = await load('net/realmDiscovery.js');
const { RealmServers } = await load('net/realmServers.js');
const { write } = await load('net/packets.js');
const { formatMyRankSummaryHtml } = await load('ui/rankingWindow.js');
const { NO_VIP_CLASS, syncVipBodyClass, websiteSettingsUrlForSeason } = await load('ui/vipWindow.js');
const dataRoot = await load('dataRoot.js');
const seasonNineClient = await load('game/seasonNineClient.js');
const sessionRequest = await load('websiteSessionRequest.js');

test('realmDiscovery parses optional classic port while keeping legacy s6/s9/arena compatibility', () => {
  assert.deepEqual(REALM_KEYS, ['s9', 'arena', 'classic']);

  const legacy = parseSeasons({ connect: { s6: 44406, s9: 44506, arena: false } });
  assert.equal('classic' in legacy, false);
  assert.deepEqual(legacy.s9, { kind: 'active', port: 44506 });
  assert.deepEqual(legacy.arena, { kind: 'disabled' });

  const withClassic = parseSeasons({ connect: { s6: 44406, s9: false, arena: false, classic: 44706 } });
  assert.deepEqual(withClassic.classic, { kind: 'active', port: 44706 });

  const disabledClassic = parseSeasons({ connect: { s6: 44406, s9: false, arena: false, classic: false } });
  assert.deepEqual(disabledClassic.classic, { kind: 'disabled' });

  const duplicatePort = parseSeasons({ connect: { s6: 44406, s9: false, arena: false, classic: 44406 } });
  assert.deepEqual(duplicatePort.classic, { kind: 'unknown', reason: { kind: 'duplicate-port' } });
});

test('seasonNineClient requests and applies Classic 0.97d feature flags via F5 59', () => {
  dataRoot.setSeason('classic');
  seasonNineClient.resetRealmFeatures('classic');
  assert.deepEqual(seasonNineClient.realmFeatures(), {
    season: 'classic',
    isClassic: true,
    minimap: true,
    cashShop: false,
    muHelper: false,
    masterLevel: false,
    sdShield: false,
    gens: false,
    sockets: false,
  });

  const sent = [];
  seasonNineClient.requestSeasonNineClientState((name) => sent.push(name));
  assert.deepEqual(sent, ['HnmoSeasonNineClientRequest']);

  const packet = write('ServerToClient', 'HnmoSeasonNineClientState', {
    Json: '{"v":2,"season":"classic","isClassic":true,"minimap":false,"cashShop":false,"muHelper":true,"masterLevel":false,"sdShield":false,"gens":false,"sockets":false}',
  });
  assert.equal(seasonNineClient.handleSeasonNineClientState(packet), true);
  assert.deepEqual(seasonNineClient.realmFeatures(), {
    season: 'classic',
    isClassic: true,
    minimap: false,
    cashShop: false,
    muHelper: true,
    masterLevel: false,
    sdShield: false,
    gens: false,
    sockets: false,
  });

  dataRoot.setSeason('s6');
  seasonNineClient.resetRealmFeatures('s6');
  assert.equal(seasonNineClient.realmFeatures().isClassic, false);
  assert.equal(seasonNineClient.realmFeatures().sdShield, true);
});

test('websiteSessionRequest marks per-season /portal routes for ?season=classic propagation', () => {
  const origin = 'https://play.example.com';
  assert.equal(sessionRequest.isPerSeasonPortalRequest(new URL('/portal/account/overview', origin), origin), true);
  assert.equal(sessionRequest.isPerSeasonPortalRequest(new URL('/portal/resets/characters', origin), origin), true);
  assert.equal(sessionRequest.isPerSeasonPortalRequest(new URL('/portal/login-ticket', origin), origin), false);
});

test('RealmServers.waitForRealm waits for async classic list after settled discovery', async () => {
  const discovery = new RealmDiscovery({
    events: null,
    isOnline: () => true,
    fetchFn: async () => new Response(JSON.stringify({
      connect: { s6: 44406, s9: false, arena: false, classic: 44706 },
    }), { status: 200 }),
  });
  await discovery.refresh({ force: true });
  assert.equal(discovery.settled, true);

  const source = new RealmServers({
    discovery,
    seasonSix: { host: '127.0.0.1', port: 44406 },
    base: [{ id: 0, connect: { host: '127.0.0.1', port: 44406 }, season: 's6' }],
    loadRealm: async (key) => {
      await new Promise((r) => setTimeout(r, 25));
      return key === 'classic' ? [{ id: 10, connect: { host: '127.0.0.1', port: 44706 }, season: 'classic' }] : [];
    },
  });

  try {
    assert.equal(source.realm('classic').state, 'loading');
    assert.equal(source.servers().length, 1);

    await source.waitForRealm('arena', 2_000);
    assert.equal(source.realm('arena').state, 'disabled');

    await source.waitForRealm('classic', 2_000);
    assert.equal(source.realm('classic').state, 'active');
    assert.deepEqual(source.servers().filter((s) => s.season === 'classic').map((s) => s.id), [10]);
  } finally {
    source.dispose();
  }
});

test('formatMyRankSummaryHtml omits master level in Classic mode while keeping it for non-Classic', () => {
  const sample = { name: 'DarkHero', rank: 2, level: 350, masterLevel: 0, resets: 4, levelUpPoints: 0 };
  const classicHtml = formatMyRankSummaryHtml(sample, true);
  assert.match(classicHtml, /<strong>DarkHero<\/strong>/);
  assert.match(classicHtml, /#2/);
  assert.match(classicHtml, /RS 4 · Lv 350$/);
  assert.doesNotMatch(classicHtml, /\+ML/);

  const nonClassicHtml = formatMyRankSummaryHtml({ ...sample, masterLevel: 25 }, false);
  assert.match(nonClassicHtml, /RS 4 · Lv 350 \(\+ML 25\)$/);
});

test('vipWindow helpers build season-scoped settings URL and toggle hnmo-no-vip body class', () => {
  assert.equal(websiteSettingsUrlForSeason('s6'), '/website/settings');
  assert.equal(websiteSettingsUrlForSeason(null), '/website/settings');
  assert.equal(websiteSettingsUrlForSeason('classic'), '/website/settings?season=classic');
  assert.equal(websiteSettingsUrlForSeason('s9'), '/website/settings?season=s9');

  const classes = new Set();
  const prevDocument = globalThis.document;
  globalThis.document = {
    body: {
      classList: {
        toggle(name, force) {
          if (force) classes.add(name);
          else classes.delete(name);
          return force;
        },
      },
    },
  };
  try {
    syncVipBodyClass(false);
    assert.equal(classes.has(NO_VIP_CLASS), true);
    syncVipBodyClass(true);
    assert.equal(classes.has(NO_VIP_CLASS), false);
  } finally {
    globalThis.document = prevDocument;
  }
});

test('Classic 4-surface checks: #season=classic without ticket, touchControls jewel-bank guard, and calculator Classic support', () => {
  const srcRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../src');
  const pubRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../public');
  const mainTs = fs.readFileSync(path.join(srcRoot, 'main.ts'), 'utf8');
  const touchTs = fs.readFileSync(path.join(srcRoot, 'ui/touchControls.ts'), 'utf8');
  const calcTs = fs.readFileSync(path.join(srcRoot, 'calculator.ts'), 'utf8');
  const calcHtml = fs.readFileSync(path.join(pubRoot, 'calculator.html'), 'utf8');

  assert.match(mainTs, /readLaunchParamsFromUrl\(location\.hash,\s*location\.search\)\.season/, 'main.ts must resolve #season=classic even without login ticket');
  assert.match(touchTs, /hnmo-classic-realm #touchMore button\[data-event="hnmo-jewel-bank-open"\]/);
  assert.match(calcHtml, /calc-season/);
  assert.match(calcTs, /\?season=/);
  assert.match(calcTs, /var\(--gold\)/);
  assert.doesNotMatch(calcTs, /#f1cf7a/);
});
