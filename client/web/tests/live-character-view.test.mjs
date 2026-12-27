// Tests the live view of the account page: pictures, texts, map, bag, the stream and the controls (i311).
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));

class FakeClassList {
  constructor(owner) { this.owner = owner; this.set = new Set(); }
  add(...names) { for (const n of names) if (n) this.set.add(n); this._sync(); }
  remove(...names) { for (const n of names) this.set.delete(n); this._sync(); }
  contains(n) { return this.set.has(n); }
  _sync() { this.owner._className = [...this.set].join(' '); }
}

class FakeElement {
  constructor(tag) {
    this.tagName = tag.toUpperCase();
    this.children = [];
    this.style = { cssText: '', backgroundImage: '', width: '', background: '', color: '' };
    this.listeners = new Map();
    this.attributes = new Map();
    this.dataset = {};
    this.classList = new FakeClassList(this);
    this._className = '';
    this.disabled = false;
    this.checked = false;
    this.hidden = false;
    this.value = '';
    this.textContent = '';
    this.id = '';
    this.type = '';
    this.title = '';
    this.src = '';
    this.alt = '';
    this.width = 0;
    this.height = 0;
    this.colSpan = 1;
  }
  get className() { return this._className; }
  set className(val) {
    this._className = String(val ?? '');
    this.classList.set = new Set(this._className.split(/\s+/).filter(Boolean));
  }
  setAttribute(k, v) { this.attributes.set(k, String(v)); }
  getAttribute(k) { return this.attributes.get(k) ?? null; }
  append(...nodes) {
    for (const n of nodes) {
      this.children.push(typeof n === 'string' ? { textContent: n, children: [], listeners: new Map() } : n);
    }
  }
  appendChild(n) { this.children.push(n); return n; }
  replaceChildren(...nodes) { this.children = []; this.append(...nodes); }
  addEventListener(type, fn) {
    if (!this.listeners.has(type)) this.listeners.set(type, []);
    this.listeners.get(type).push(fn);
  }
  dispatchEvent(type, payload = {}) {
    for (const fn of this.listeners.get(type) ?? []) fn({ target: this, ...payload });
  }
  click() {
    if (this.disabled) return;
    this.dispatchEvent('click');
  }
  focus() { globalThis.document.activeElement = this; }
  getContext(kind) {
    if (kind === '2d') {
      const points = this.points = [];
      return {
        fillStyle: '',
        strokeStyle: '',
        lineWidth: 1,
        font: '',
        clearRect() { points.length = 0; },
        fillRect() {},
        beginPath() {},
        moveTo() {},
        lineTo() {},
        strokeRect(...square) { points.square = square; },
        arc(x, y, radius) { points.push({ x, y, radius }); },
        stroke() {},
        fill() {},
        fillText() {},
      };
    }
    return null;
  }
  querySelectorAll(selector) {
    const out = [];
    const wantClass = selector.startsWith('.') ? selector.slice(1) : null;
    const walk = (el) => {
      if (!el || typeof el !== 'object') return;
      if (wantClass && el.classList?.contains(wantClass)) out.push(el);
      else if (!wantClass && el.tagName === selector.toUpperCase()) out.push(el);
      for (const c of el.children ?? []) walk(c);
    };
    walk(this);
    return out;
  }
  findAll(predicate) {
    const out = [];
    const walk = (el) => {
      if (predicate(el)) out.push(el);
      for (const c of el?.children ?? []) walk(c);
    };
    walk(this);
    return out;
  }
}

function installFakeDom() {
  const prevDoc = globalThis.document;
  const prevWin = globalThis.window;
  const prevNavDesc = Object.getOwnPropertyDescriptor(globalThis, 'navigator');
  const byId = new Map();
  globalThis.document = {
    body: new FakeElement('body'),
    head: new FakeElement('head'),
    getElementById: (id) => byId.get(id) ?? null,
    createTextNode: (text) => ({ textContent: text, children: [] }),
    createElement: (tag) => {
      const el = new FakeElement(tag);
      return new Proxy(el, {
        set(target, prop, value) {
          target[prop] = value;
          if (prop === 'id' && value) byId.set(value, target);
          return true;
        },
      });
    },
  };
  globalThis.window = {
    isSecureContext: true,
    PushManager: function FakePush() {},
    Notification: { permission: 'default' },
    confirm: () => true,
  };
  Object.defineProperty(globalThis, 'navigator', {
    configurable: true,
    writable: true,
    value: { language: 'en-US' },
  });
  return () => {
    globalThis.document = prevDoc;
    globalThis.window = prevWin;
    if (prevNavDesc) Object.defineProperty(globalThis, 'navigator', prevNavDesc);
    else delete globalThis.navigator;
  };
}

async function loadModules() {
  const base = pathToFileURL(path.resolve(__dirname, '../public/js/ui')).href;
  const art = await import(`${base}/liveItemArt.js`);
  const push = await import(`${base}/livePushAlerts.js`);
  const view = await import(`${base}/liveCharacterView.js`);
  return { art, push, view };
}

const SEASONS = ['s6', 's9', 'arena', 'classic'];

test('items have the picture of their season, and their name when the game has no picture', async () => {
  const restore = installFakeDom();
  try {
    const { art } = await loadModules();
    for (const season of SEASONS) {
      assert.equal(art.liveItemIconUrl(13, 189, season), `/website/game-pictures/item_13_189_0.png?season=${season}`);
      assert.equal(art.liveInventoryBackUrl(season), `/website/game-pictures/inventory_back.png?season=${season}`);
    }
    const item = {
      group: 12, number: 39, level: 13, durability: 220, maxDurability: 255,
      nameEn: 'Wing of Storm', nameVi: 'Cánh Bão Tố', isExcellent: true, hasLuck: true, additionalLevel: 16,
      optionsEn: ['Luck', '+16', 'Exc:Ignore Defense'],
    };
    const en = art.buildLiveItemTooltipLines(item, 'en');
    assert.equal(en[0], '[Excellent] Wing of Storm +13');
    assert.ok(en.includes('Excellent: Ignore Defense'));
    assert.ok(!en.includes('Luck') && !en.includes('+16'), 'nothing twice');
    const vi = art.buildLiveItemTooltipLines(item, 'vi');
    assert.equal(vi[0], '[Hoàn Hảo] Cánh Bão Tố +13');
    assert.ok(vi.includes('Hoàn Hảo: Ignore Defense'));

    const jewel = { group: 14, number: 13, durability: 7, maxDurability: 1, isStackable: true, nameEn: 'Jewel of Bless' };
    assert.deepEqual(art.buildLiveItemTooltipLines(jewel, 'vi').slice(1), ['Số lượng: 7']);
    assert.deepEqual(art.buildLiveItemTooltipLines({ ...jewel, durability: 1 }, 'vi').slice(1), []);
    assert.ok(vi.includes('Độ bền: 220/255'));

    const tile = art.createLiveItemTile(item, 'vi', { season: 's9' });
    const img = tile.querySelectorAll('img')[0];
    const name = tile.querySelectorAll('.hnmo-live-item-name')[0];
    assert.equal(name.hidden, true);
    img.dispatchEvent('error');
    assert.equal(img.hidden, true);
    assert.equal(name.hidden, false);
    assert.equal(name.textContent, '[Hoàn Hảo] Cánh Bão Tố +13');
  } finally {
    restore();
  }
});

test('the map picture shows y to the right and x downwards, like the map of the game', async () => {
  const restore = installFakeDom();
  try {
    const { createLiveMap, liveMapPlace } = await import(pathToFileURL(path.resolve(__dirname, '../public/js/ui/liveMap.js')).href);
    const place = liveMapPlace(200, 10);
    assert.ok(place.top > 0.78 && place.left < 0.05);
    const map = createLiveMap();
    const state = { mapNumber: 0, mapNameEn: 'Lorencia', mapNameVi: 'Lorencia (VI)', heroX: 200, heroY: 10, entities: [{ kind: 'monster', x: 0, y: 255 }] };
    for (const season of SEASONS) {
      map.update(state, season, 'en');
      assert.equal(map.root.querySelectorAll('img')[0].src, `/website/game-pictures/map_0.webp?season=${season}`);
    }
    const canvas = map.root.querySelectorAll('canvas')[0];
    assert.equal(canvas.points.length, 2);
    assert.ok(canvas.points[0].x > 630 && canvas.points[0].y < 10);
    assert.ok(canvas.points[1].x < 40 && canvas.points[1].y > 490);

    const picture = map.root.querySelectorAll('img')[0];
    picture.dispatchEvent('error');
    assert.equal(picture.hidden, true);
    map.update(state, 'classic', 'vi');
    assert.equal(picture.hidden, true, 'the same missing picture is not asked for again');
    assert.match(map.root.querySelectorAll('p')[0].textContent, /không có hình/);
    assert.match(map.root.querySelectorAll('h3')[0].textContent, /Lorencia \(VI\) \(200, 10\)/);
    map.update({ ...state, mapNumber: 2 }, 'classic', 'vi');
    assert.equal(picture.hidden, false);
  } finally {
    restore();
  }
});

test('evaluateLivePushCapability enforces HTTPS requirement clearly in EN and VI', async () => {
  const { push } = await loadModules();
  const insecure = push.evaluateLivePushCapability({
    isSecureContext: false,
    hasServiceWorker: true,
    hasPushManager: true,
    hasNotification: true,
  });
  assert.equal(insecure.supported, false);
  assert.match(insecure.reasonEn, /HTTPS/);
  assert.match(insecure.reasonVi, /HTTPS/);

  const noPush = push.evaluateLivePushCapability({
    isSecureContext: true,
    hasServiceWorker: true,
    hasPushManager: false,
    hasNotification: true,
  });
  assert.equal(noPush.supported, false);

  const ok = push.evaluateLivePushCapability({
    isSecureContext: true,
    hasServiceWorker: true,
    hasPushManager: true,
    hasNotification: true,
  });
  assert.equal(ok.supported, true);
});

test('formatZenRunway formats null, depleted, minutes, hours, and days in EN and VI', async () => {
  const { view } = await loadModules();
  assert.equal(view.formatZenRunway(null, 'en'), 'Not available');
  assert.equal(view.formatZenRunway(0, 'vi'), 'Đã hết Zen');
  assert.equal(view.formatZenRunway(1800, 'en'), '~30m');
  assert.equal(view.formatZenRunway(3 * 3600 + 15 * 60, 'vi'), '~3 giờ 15 phút');
  assert.equal(view.formatZenRunway(2 * 86400 + 4 * 3600, 'en'), '~2d 4h');
});

function apiState(changes = {}, bag = undefined) {
  return {
    realm: 's6',
    character: {
      characterName: 'Hero', mode: 'offlevel', level: 400, masterLevel: 20, mapId: 0, mapName: 'Lorencia', mapNameVi: 'Lorencia VI', x: 125, y: 130,
      currentHealth: 4500, maxHealth: 5000, currentMana: 100, maxMana: 200, currentZen: 54000000, pickupEnabled: true,
      expGained: 1, expPerHour: 1250000.4, kills: 3, deaths: 1, timeRemainingSeconds: 7200,
      zenGained: 77000, rareDrops: 6, healingPotions: 255, experiencePercent: 37.46, huntingArea: { x: 124, y: 131, range: 6 }, ...changes,
    },
    ...(bag ? { bag } : {}),
    isAlive: true,
    vipLevel: 1,
  };
}

const BAG = {
  cols: 8, rows: 8, usedSlots: 7, totalSlots: 64, full: false,
  items: [
    { slot: 14, gridX: 2, gridY: 0, width: 2, height: 3, group: 0, index: 19, level: 13, nameEn: 'Sword', nameVi: 'Kiếm' },
    { slot: 20, gridX: 0, gridY: 1, width: 1, height: 1, group: 14, index: 13, nameEn: 'Jewel of Bless', nameVi: 'Ngọc Ước Nguyện' },
  ],
};

const loot = sequence => ({ timestampUtc: '2026-12-20T02:00:00Z', sequence, filterTags: ['jewels'], item: { group: 14, index: 13, nameEn: `Jewel ${sequence}`, nameVi: `Ngọc ${sequence}` } });

async function mounted(run, { season = 's6', fetchState, controlResult = { ok: true }, tab = '', transport = {} } = {}) {
  const restore = installFakeDom();
  try {
    const { view } = await loadModules();
    const setup = { language: 'en', confirm: true, sent: [], streams: [], closed: 0, questions: [], tabs: [] };
    const host = globalThis.document.createElement('div');
    const page = view.mountLiveCharacterView(host, {
      getLanguage: () => setup.language,
      getCharacters: () => ['Hero', 'Other'],
      fetchState: fetchState ?? (async (_, name) => view.normalizeLivePortalState({
        state: { ...apiState({ characterName: name ?? 'Hero' }, BAG), realm: season },
        minimap: { mapId: 0, mapName: 'Lorencia', centerX: 125, centerY: 130, markers: [{ kind: 'monster', x: 128, y: 131, label: 'Budge Dragon' }] },
        loot: { items: [loot(2), loot(1)] },
        history: { days: [{ dateSydney: '2026-12-20', expGained: 9, zenGained: 1, zenSpent: 2, kills: 4, deaths: 0, rareDrops: 5, activeSeconds: 3600 }] },
        resets: 12,
        className: 'Blade Master',
        classNameVi: 'Kiếm Sư',
      })),
      sendSafeControl: async payload => { setup.sent.push(payload); return controlResult; },
      subscribePush: async () => {},
      unsubscribePush: async () => {},
      subscribeStream: (streamSeason, name, events) => { setup.streams.push({ season: streamSeason, name, events }); return () => { setup.closed++; }; },
      getSeasonName: key => `Realm ${key}`,
      readTab: () => tab,
      writeTab: id => { setup.tabs.push(id); },
      ...transport,
      confirmAction: text => { setup.questions.push(text); return setup.confirm; },
    });
    await page.refresh(season, 'Hero');
    const find = (tag, pattern) => host.findAll(el => el.tagName === tag && pattern.test(el.textContent ?? ''));
    await run({ view, host, page, setup, find, wait: () => new Promise(resolve => setTimeout(resolve, 5)) });
    page.dispose();
  } finally {
    restore();
  }
}

for (const season of SEASONS) {
  test(`shows the character with the bag as in the game (${season})`, async () => {
    await mounted(async ({ host, setup, find, page }) => {
      const bag = host.querySelectorAll('.hnmo-live-bag')[0];
      assert.equal(bag.style.backgroundImage, `url("/website/game-pictures/inventory_back.png?season=${season}")`);
      assert.equal(bag.children.length, 2);
      assert.equal(bag.children[0].style.gridColumn, '3 / span 2');
      assert.equal(bag.children[0].style.gridRow, '1 / span 3');
      assert.equal(setup.streams[0].season, season);
      assert.equal(find('STRONG', /^Hero$/).length, 1);
      assert.equal(find('SPAN', new RegExp(`^Blade Master · Realm ${season} · Reset 12$`)).length, 1);
      assert.equal(find('P', /^Lorencia \(125, 130\) · Offline levelling$/).length, 1);
      assert.equal(find('SPAN', /^Level 400 \+ 20$/).length, 1);
      assert.equal(find('STRONG', /^37\.5% EXP$/).length, 1);
      for (const value of [/^77,000$/, /^6$/, /^255$/]) assert.equal(find('STRONG', value).length, 1);
      assert.equal(find('TD', /^60$/).length, 1);

      setup.language = 'vi';
      page.setLanguage('vi');
      assert.equal(host.querySelectorAll('.hnmo-beta-badge')[0].textContent, 'Thử nghiệm');
      assert.equal(find('SPAN', /^Cấp 400 \+ 20$/).length, 1);
      assert.equal(find('SPAN', /^Kiếm Sư · /).length, 1);
      assert.deepEqual(host.findAll(el => el.getAttribute?.('role') === 'tab').map(el => el.textContent), ['Chỉ số', 'Đồ nhặt', 'Bản đồ', 'Xem live', 'Điều khiển', 'Thông báo']);
      assert.equal(find('SPAN', /Ngọc 2/).length > 0, true);
      assert.equal(find('BUTTON', /^(Refresh|Stop|All)$/).length, 0);
    }, { season });
  });
}

test('an update without the bag keeps the bag, and only changed parts are drawn again', async () => {
  await mounted(async ({ host, setup, find }) => {
    const { events } = setup.streams[0];
    const tile = host.querySelectorAll('.hnmo-live-bag')[0].children[0];
    const stop = find('BUTTON', /^Stop$/)[0];
    events.onState(apiState({ currentHealth: 10, x: 126 }));
    assert.equal(find('STRONG', /^10 \/ 5,000$/).length, 1);
    assert.equal(host.querySelectorAll('.hnmo-live-bag')[0].children[0], tile, 'the bag stays as it is');
    assert.equal(find('BUTTON', /^Stop$/)[0], stop, 'the button stays under the mouse');
    assert.equal(host.querySelectorAll('.hnmo-live-map')[0].querySelectorAll('canvas')[0].points.length, 2, 'the monsters stay');

    events.onState(apiState({}, { ...BAG, items: [] }));
    assert.equal(host.querySelectorAll('.hnmo-live-bag')[0].children.length, 0);
    events.onState(apiState({ mapId: 2, mapName: 'Devias' }));
    assert.equal(host.querySelectorAll('canvas')[0].points.length, 1, 'no monsters of the map before');
  });
});

test('new loot, map and alerts of the stream appear; loot never twice', async () => {
  await mounted(async ({ host, setup, find }) => {
    const { events } = setup.streams[0];
    events.onLoot([loot(2), loot(3), loot(4)]);
    const rows = host.findAll(el => el.tagName === 'LI' && el.children[0]?.tagName === 'BUTTON');
    assert.deepEqual(rows.map(row => row.children[0].title.split('\n')[0]), ['Jewel 4', 'Jewel 3', 'Jewel 2', 'Jewel 1']);
    events.onMinimap({ mapId: 0, mapName: 'Lorencia', centerX: 1, centerY: 2, markers: [] });
    assert.equal(host.querySelectorAll('canvas')[0].points.length, 1);
    events.onAlert({ type: 'BagFull', titleEn: 'Bag full', titleVi: 'Túi đầy', bodyEn: 'Hero', bodyVi: 'Hero' });
    assert.equal(find('P', /Bag full: Hero/).length, 1);
    events.onEnd('duration_limit');
    assert.equal(setup.closed, 1);
    assert.equal(find('P', /Press Refresh/).length, 1);
    events.onLoot([loot(9)]);
    assert.equal(find('SPAN', /Jewel 9/).length, 0, 'nothing after the end');
  });
});

test('what belongs to another character is not mixed in', async () => {
  await mounted(async ({ setup, page, find }) => {
    const old = setup.streams[0].events;
    await page.refresh('s6', 'Other');
    assert.equal(setup.closed, 1);
    assert.equal(setup.streams[1].name, 'Other');
    old.onLoot([loot(7)]);
    old.onState(apiState({ level: 1 }));
    assert.equal(find('SPAN', /Jewel 7/).length, 0);
    assert.equal(find('STRONG', /^Other$/).length, 1);
    assert.equal(find('SPAN', /^Level 400/).length, 1);
  });
});

test('stopping asks first; picking up items does not', async () => {
  await mounted(async ({ setup, find, wait }) => {
    setup.confirm = false;
    find('BUTTON', /Return to town/)[0].click();
    await wait();
    assert.equal(setup.sent.length, 0);
    setup.confirm = true;
    find('BUTTON', /Return to town/)[0].click();
    await wait();
    assert.deepEqual(setup.sent[0], { season: 's6', characterName: 'Hero', action: 'return_to_town', pickupEnabled: undefined, confirm: true });
    find('BUTTON', /Stop picking up/)[0].click();
    await wait();
    assert.equal(setup.questions.length, 2);
    assert.deepEqual([setup.sent[1].action, setup.sent[1].pickupEnabled, setup.sent[1].confirm], ['toggle_pickup', false, false]);
  });
});

test('a refusal is told in both languages', async () => {
  await mounted(async ({ setup, page, find, wait }) => {
    find('BUTTON', /^Stop$/)[0].click();
    await wait();
    assert.equal(find('P', /in an event/).length, 1);
    setup.language = 'vi';
    page.setLanguage('vi');
    assert.equal(find('P', /trong sự kiện/).length, 1);
  }, { controlResult: { ok: false, errorCode: 'character_in_event' } });
});

test('a character which is not in the game still has its history, and no stream', async () => {
  const { view } = await loadModules();
  await mounted(async ({ host, setup, find }) => {
    assert.equal(setup.streams.length, 0);
    assert.equal(find('P', /not in the game now/).length, 1);
    assert.equal(find('TD', /2026-12-20/).length, 1);
    assert.equal(host.querySelectorAll('.hnmo-live-vitals')[0].hidden, true);
  }, {
    fetchState: async () => ({
      ...view.emptyLiveSnapshot('s6', 'Hero', 'The character is not in the game now.', 'Nhân vật hiện không ở trong game.'),
      history30d: view.normalizeLiveHistoryDays({ days: [{ dateSydney: '2026-12-20', expGained: 9, zenSpent: 2, activeSeconds: 60 }] }, 's6', 'Hero'),
    }),
  });
});

const tabOf = (host, id) => host.findAll(el => el.id === `hnmoLiveTab-${id}`)[0];
const openPanel = host => host.findAll(el => el.getAttribute?.('role') === 'tabpanel' && !el.hidden).map(el => el.getAttribute('aria-labelledby'));

test('one tab is open; the one of the address after a reload', async () => {
  await mounted(async ({ host, setup }) => {
    assert.deepEqual(openPanel(host), ['hnmoLiveTab-map']);
    assert.equal(tabOf(host, 'map').getAttribute('aria-selected'), 'true');
    tabOf(host, 'loot').click();
    assert.deepEqual(openPanel(host), ['hnmoLiveTab-loot']);
    assert.deepEqual(setup.tabs, ['loot']);
  }, { tab: 'map' });
  await mounted(async ({ host }) => { assert.deepEqual(openPanel(host), ['hnmoLiveTab-stats']); }, { tab: 'unknown' });
});

test('the arrow keys move between the tabs without opening them', async () => {
  await mounted(async ({ host, setup }) => {
    const list = host.findAll(el => el.getAttribute?.('role') === 'tablist')[0];
    const press = key => list.dispatchEvent('keydown', { key, preventDefault() {} });
    tabOf(host, 'stats').focus();
    press('ArrowLeft');
    assert.equal(document.activeElement.id, 'hnmoLiveTab-alerts');
    press('Home');
    press('ArrowRight');
    assert.equal(document.activeElement.id, 'hnmoLiveTab-loot');
    assert.deepEqual([openPanel(host), setup.tabs], [['hnmoLiveTab-stats'], []]);
    list.dispatchEvent('focusout', { relatedTarget: null });
    assert.deepEqual([tabOf(host, 'stats').tabIndex, tabOf(host, 'loot').tabIndex], [0, -1]);
  });
});

test('the live picture is only loaded when its tab is open, and closed with it', async () => {
  const calls = [];
  let end;
  let answer = { ok: false, messageEn: 'Too many people', messageVi: 'Quá nhiều người' };
  const transport = {
    checkWatch: async (season, name) => { calls.push(`ask ${season} ${name}`); return answer; },
    loadWatch: async () => ({ mountLiveWatch: (stage, options) => { calls.push(`open ${options.realm} ${options.character}`); end = options.onEnd; return { dispose: () => calls.push('close') }; } }),
  };
  await mounted(async ({ host, page, setup, find, wait }) => {
    assert.deepEqual(calls, []);
    tabOf(host, 'watch').click();
    await wait();
    assert.deepEqual(calls.splice(0), ['ask s6 Hero']);
    assert.equal(find('P', /^Too many people$/).length, 1);
    answer = { ok: true };
    find('BUTTON', /^Try again$/)[0].click();
    await wait();
    assert.deepEqual(calls.splice(0), ['ask s6 Hero', 'open s6 Hero']);
    assert.equal(host.querySelectorAll('.hnmo-live-stage')[0].hidden, false);
    setup.streams[0].events.onState(apiState({ level: 401 }));
    await page.refresh('s6', 'Hero');
    assert.deepEqual(calls, [], 'goes on while the page is refreshed');
    tabOf(host, 'stats').click();
    assert.deepEqual(calls.splice(0), ['close']);
    tabOf(host, 'watch').click();
    await wait();
    calls.length = 0;
    const old = end;
    await page.refresh('s6', 'Other');
    await wait();
    assert.deepEqual(calls.splice(0), ['close', 'ask s6 Other', 'open s6 Other']);
    old('error');
    assert.equal(calls.length, 0, 'the end of the old picture does not touch the new one');
    end('time_over');
    assert.deepEqual(calls.splice(0), ['close']);
    assert.equal(find('P', /time for one view is over/).length, 1);
    page.stopStream();
    assert.equal(calls.length, 0);
  }, { transport });
});

test('without the live picture, and for a character outside of the game, the tab says so', async () => {
  const { view } = await loadModules();
  await mounted(async ({ host, find }) => {
    tabOf(host, 'watch').click();
    assert.equal(find('P', /not available here yet/).length, 1);
  });
  await mounted(async ({ host, find }) => {
    assert.deepEqual(host.findAll(el => el.getAttribute?.('role') === 'tab' && !el.hidden).map(el => el.textContent), ['Watch live', 'Alerts']);
    assert.equal(find('P', /Nothing to watch/).length, 1);
  }, { tab: 'watch', fetchState: async () => ({ ...view.emptyLiveSnapshot('s6', 'Hero', 'Out', 'Ra', 'character_not_found'), canPush: true }) });
});

test('the chart has the last seven days, also those without a session', async () => {
  const { view } = await loadModules();
  assert.deepEqual(view.lastSydneyDays(3, new Date('2026-12-31T14:00:00Z')), ['2026-12-30', '2026-12-31', '2027-01-01']);
  const today = view.lastSydneyDays(1)[0];
  await mounted(async ({ host }) => {
    const chart = host.querySelectorAll('.hnmo-live-chart')[0];
    assert.equal(chart.children.length, 7);
    assert.deepEqual(host.querySelectorAll('.hnmo-live-chart-bar').map(bar => bar.style.height), ['0%', '0%', '0%', '0%', '0%', '0%', '100%']);
    assert.match(chart.getAttribute('aria-label'), /: 5,000$/);
  }, { fetchState: async () => view.normalizeLivePortalState({ state: apiState(), history: { days: [{ dateSydney: today, expGained: 5000, zenSpent: 0, activeSeconds: 60 }] } }) });
});

test('the map has the square in which the character hunts, also after an update', async () => {
  await mounted(async ({ host, setup, find }) => {
    const canvas = host.querySelectorAll('canvas')[0];
    const cell = 640 / 256;
    assert.deepEqual(canvas.points.square, [125 * cell, 118 * cell, 13 * cell, 13 * cell]);
    assert.equal(find('SPAN', /Where it looks for monsters/).length, 1);
    canvas.points.square = null;
    setup.streams[0].events.onMinimap({ mapId: 0, mapName: 'Lorencia', centerX: 1, centerY: 2, markers: [] });
    assert.notEqual(canvas.points.square, null);
    setup.streams[0].events.onState(apiState({ huntingArea: null }));
    assert.equal(find('SPAN', /Where it looks for monsters/).length, 0);
  });
});

test('the character itself is not counted as another player', async () => {
  const { view } = await loadModules();
  const { entities } = view.normalizeLiveMinimap({ mapId: 0, mapName: 'Lorencia', centerX: 160, centerY: 95, markers: [
    { kind: 'player', x: 160, y: 95, label: 'Hero' }, { kind: 'player', x: 161, y: 95, label: 'Other' }, { kind: 'monster', x: 160, y: 95, label: 'Bull Fighter' },
  ] });
  assert.deepEqual(entities.map(entity => entity.nameEn), ['Other', 'Bull Fighter']);
});

test('a server without the live view shows one sentence and nothing else of it', async () => {
  const { view } = await loadModules();
  await mounted(async ({ host, setup, page, find }) => {
    const texts = { en: 'This server does not offer the live view.', vi: 'Server này không có phần xem trực tiếp.' };
    for (const language of ['en', 'vi']) {
      setup.language = language;
      page.setLanguage(language);
      const [top, tabs] = host.children;
      assert.equal(tabs.hidden, true, 'no tabs');
      const shown = top.children.filter(part => !part.hidden && part.children.length);
      assert.equal(shown.length, 2, 'the head and the sentence');
      assert.equal(shown[1].children[0].textContent, texts[language]);
    }
    assert.equal(setup.streams.length, 0);
    assert.equal(find('BUTTON', /Bật|Enable/).filter(button => !host.children.some(part => part.hidden && part.findAll(el => el === button).length)).length, 0);
  }, {
    fetchState: async () => view.emptyLiveSnapshot('s6', 'Hero', view.formatLiveErrorMessage('feature_not_licensed', 'en'), view.formatLiveErrorMessage('feature_not_licensed', 'vi')),
  });
});

test('each season has its own subscription of the browser, apart from the event alerts', async () => {
  const restore = installFakeDom();
  try {
    const { push } = await loadModules();
    const scopes = [];
    globalThis.navigator.serviceWorker = { getRegistration: async scope => { scopes.push(scope); return null; } };
    for (const season of SEASONS) {
      const host = globalThis.document.createElement('div');
      push.mountLivePushAlertsControl(host, { getLanguage: () => 'en', getVapidPublicKey: () => 'key', getSeason: () => season, subscribe: async () => {}, unsubscribe: async () => {} });
      host.findAll(el => el.tagName === 'BUTTON' && el.textContent === 'Turn off alerts')[0].click();
      await new Promise(resolve => setTimeout(resolve, 5));
    }
    assert.deepEqual(scopes, SEASONS.map(season => `/sw-alerts/live/${season}/`));
  } finally {
    restore();
  }
});

test('buildLivePortalUrl, normalizeLivePortalState, and formatLiveErrorMessage align with Portal.cs and LiveCharacterViewContracts.cs', async () => {
  const { view, push } = await loadModules();

  assert.equal(view.buildLivePortalUrl('state', { season: 's9' }), '/portal/account/live/state?season=s9');
  assert.equal(view.buildLivePortalUrl('control', { season: 's6' }), '/portal/account/live/control?season=s6');
  assert.equal(view.buildLivePortalUrl('minimap', { season: 'arena' }), '/portal/account/live/minimap?season=arena');
  assert.equal(view.buildLivePortalUrl('loot', { season: 'classic' }), '/portal/account/live/loot?season=classic');
  assert.equal(view.buildLivePortalUrl('history', { season: 's6' }), '/portal/account/live/history?season=s6');
  assert.equal(view.buildLivePortalUrl('alerts/state', { season: 's6' }), '/portal/account/live/alerts/state?season=s6');
  assert.equal(view.buildLivePortalUrl('alerts/subscribe', { season: 's6' }), '/portal/account/live/alerts/subscribe?season=s6');
  assert.equal(view.buildLivePortalUrl('alerts/unsubscribe', { season: 's6' }), '/portal/account/live/alerts/unsubscribe?season=s6');
  assert.equal(
    view.buildLivePortalUrl('stream', { season: 's9', characterName: 'Elf01' }),
    '/portal/account/live/stream?season=s9&character=Elf01',
  );

  const normalized = view.normalizeLivePortalState({
    state: {
      realm: 's9',
      character: {
        characterName: 'Sum01',
        realm: 's9',
        mode: 'offlevel',
        level: 400,
        masterLevel: 90,
        mapId: 6,
        mapName: 'Arena',
        x: 50,
        y: 60,
        currentHealth: 3200,
        maxHealth: 4000,
        currentMana: 1500,
        maxMana: 2000,
        currentZen: 12000000,
        pickupEnabled: false,
        expGained: 500000,
        expPerHour: 2400000,
        zenGained: 200000,
        zenSpent: 40000,
        kills: 88,
        deaths: 1,
        timeRemainingSeconds: 1500,
        timeRemainingSource: 'zen_runway',
        offlineTimeEnding: true,
      },
      bag: {
        cols: 8,
        rows: 8,
        usedSlots: 2,
        totalSlots: 64,
        full: false,
        items: [
          {
            slot: 12,
            group: 5,
            index: 18,
            level: 13,
            optionLevel: 4,
            excellentFlags: 2,
            hasLuck: true,
            rarity: 'excellent',
            nameEn: 'Mystery Stick',
            nameVi: 'Gậy Huyền Bí',
            options: ['+Excellent Damage +10%'],
            socketOptions: [],
            harmonyOption: 'Critical Damage +12',
          },
          {
            slot: 14,
            group: 14,
            index: 14,
            level: 0,
            rarity: 'jewel',
            nameEn: 'Jewel of Soul',
            nameVi: 'Ngọc Tâm Linh',
          },
        ],
      },
      isAlive: true,
      vipLevel: 2,
      offline: { pickupEnabled: false },
    },
    minimap: {
      mapId: 6,
      mapName: 'Arena',
      centerX: 52,
      centerY: 64,
      markers: [
        { kind: 'monster', x: 55, y: 66, label: 'Queen Rainier' },
        { kind: 'drop', x: 53, y: 62, label: 'Jewel of Bless' },
      ],
    },
    loot: {
      filter: 'all',
      items: [
        {
          timestampUtc: '2026-12-20T03:00:00Z',
          filterTags: ['jewels'],
          item: { slot: -1, group: 14, index: 13, nameEn: 'Jewel of Bless', nameVi: 'Ngọc Ước Nguyện' },
        },
      ],
    },
    history: {
      realm: 's9',
      characterName: 'Sum01',
      days: [
        { dateSydney: '2026-12-20', expGained: 999999, zenGained: 150000, zenSpent: 30000, kills: 120, deaths: 0, rareDrops: 2, activeSeconds: 3600 },
      ],
    },
    resets: 5,
    vapidPublicKey: 'BElDummyVapidKey',
  });

  assert.equal(normalized.season, 's9');
  assert.equal(normalized.isOffLevel, true);
  assert.equal(normalized.pickupEnabled, false);
  assert.equal(normalized.offlineTimeEnding, true);
  assert.equal(normalized.resets, 5);
  assert.equal(normalized.inventory.length, 2);
  assert.equal(normalized.inventory[0].number, 18);
  assert.equal(normalized.inventory[0].additionalLevel, 16);
  assert.equal(normalized.inventory[0].isExcellent, true);
  assert.equal(normalized.inventory[0].harmonyEn, 'Critical Damage +12');
  assert.equal(normalized.inventory[1].number, 14);
  assert.equal(normalized.map.heroX, 52);
  assert.equal(normalized.map.entities.length, 2);
  assert.equal(normalized.lootRing.length, 1);
  assert.equal(normalized.lootRing[0].atIso, '2026-12-20T03:00:00Z');
  assert.equal(normalized.history30d[0].durationMinutes, 60);
  assert.equal(normalized.history30d[0].dateSydney, '2026-12-20');

  assert.doesNotMatch(view.formatLiveErrorMessage('google_auth_required', 'en'), /Google/i);
  assert.doesNotMatch(view.formatLiveErrorMessage('google_auth_required', 'vi'), /Google/i);
  assert.equal(view.formatLiveErrorMessage('login', 'en'), view.formatLiveErrorMessage('google_auth_required', 'en'));
  assert.match(view.formatLiveErrorMessage('login', 'en'), /Sign in to your account/);
  assert.match(view.formatLiveErrorMessage('login', 'vi'), /Hãy đăng nhập tài khoản/);
  assert.match(view.formatLiveErrorMessage('vip_tier_required', 'vi', { requiredVipLevel: 2, currentVipLevel: 0 }), /VIP 2/);
  assert.match(view.formatLiveErrorMessage('rate_limited', 'en', { retryAfterSeconds: 5 }), /5s/);
  assert.match(view.formatLiveErrorMessage('live_view_disabled', 'vi'), /chủ server/);
  assert.match(view.formatLiveErrorMessage('switched_off', 'vi'), /Chủ server/);
  for (const code of ['login', 'google_auth_required', 'vip_tier_required', 'feature_not_licensed', 'live_view_disabled', 'not_offlevel', 'confirm_required', 'invalid_request',
    'character_not_found', 'rate_limited', 'invalid_push_endpoint', 'subscription_limit_reached', 'control_busy', 'character_dead', 'character_in_event',
    'spectator_limit_reached', 'spectator_stream_unavailable', 'duration_limit', 'session_expired', 'setup', 'temporary', 'server', 'forbidden']) {
    assert.notEqual(view.formatLiveErrorMessage(code, 'en'), view.formatLiveErrorMessage('unknown', 'en'), code);
    assert.notEqual(view.formatLiveErrorMessage(code, 'en'), view.formatLiveErrorMessage(code, 'vi'), code);
  }

  const canonicalEvents = Object.keys(push.LIVE_ALERT_LABELS);
  assert.deepEqual(canonicalEvents, [
    'Died',
    'PkKilled',
    'BagFull',
    'RareDrop',
    'Disconnected',
    'PotionsLow',
    'OfflineTimeEnding',
    'VipEnding',
    'LevelUp',
    'Stopped',
  ]);
  assert.deepEqual(push.normalizeLiveAlertEvents(['died', 'RareDrop', 'unknown', 'STOPPED']), ['Died', 'RareDrop', 'Stopped']);
});

test('accountPage.ts uses aligned /portal/account/live/* Portal.cs routes without legacy /portal/live-view/', async () => {
  const accountPageSrc = await fs.readFile(path.resolve(__dirname, '../src/accountPage.ts'), 'utf8');
  assert.equal(accountPageSrc.includes('/portal/live-view/'), false);
  for (const endpoint of ['state', 'control', 'minimap', 'loot', 'history', 'alerts/state', 'alerts/subscribe', 'alerts/unsubscribe', 'spectate', 'stream']) {
    assert.ok(accountPageSrc.includes(`'${endpoint}'`), `Expected accountPage.ts to wire live endpoint '${endpoint}'`);
  }
});

test('Live View CSS and frame handle 1024x768, phone sideways (landscape), and theme contrast safely', async () => {
  const css = await fs.readFile(path.resolve(__dirname, '../public/account-dashboard.css'), 'utf8');
  const watchHtml = await fs.readFile(path.resolve(__dirname, '../public/live-watch.html'), 'utf8');
  const watchPageSrc = await fs.readFile(path.resolve(__dirname, '../src/live/liveWatchPage.ts'), 'utf8');

  // Phone sideways (short landscape viewports like 844x390 / 932x430) collapses 4-col metrics, stacks controls, and converts history to cards.
  assert.match(css, /@media\s*\(max-width:\s*760px\),\s*\(max-width:\s*960px\)\s+and\s+\(max-height:\s*520px\)\s*\{[\s\S]*?\.hnmo-live-metrics\s*\{\s*grid-template-columns:\s*repeat\(2,\s*minmax\(0,\s*1fr\)\);/);
  assert.match(css, /@media\s*\(max-width:\s*760px\),\s*\(max-width:\s*960px\)\s+and\s+\(max-height:\s*520px\)\s*\{[\s\S]*?\.hnmo-live-history table/);
  // Short landscape viewports cap stage and square map height so they fit without overflowing a phone sideways.
  assert.match(css, /@media\s*\(max-height:\s*520px\)\s+and\s+\(orientation:\s*landscape\)\s*\{[\s\S]*?\.hnmo-live-stage\s*\{\s*max-height:\s*calc\(100dvh - 64px\);/);
  assert.match(css, /@media\s*\(max-height:\s*520px\)\s+and\s+\(orientation:\s*landscape\)\s*\{[\s\S]*?\.hnmo-live-map-frame\s*\{\s*max-width:\s*min\(480px,\s*calc\(100dvh - 80px\)\);/);
  // Portrait 4/5 ratio stays gated strictly to narrow portrait phones, not phone sideways or 1024x768.
  assert.match(css, /@media\s*\(max-width:\s*600px\)\s+and\s+\(orientation:\s*portrait\)\s*\{\s*\.hnmo-live-stage\s*\{\s*aspect-ratio:\s*4 \/ 5;/);
  // 1024x768 4-col metrics shrink long numeric strings cleanly and stat cards/item names honor theme contrast.
  assert.match(css, /\.hnmo-live-metrics\s+\.coin\s+strong\s*\{[^}]*overflow-wrap:\s*anywhere/);
  assert.match(css, /\.hnmo-live-stat-card\s*\{[^}]*background:\s*var\(--bg,\s*#151a26\)/);
  assert.match(css, /\.hnmo-live-item-name\s*\{[^}]*color:\s*inherit/);

  // Live watch iframe supports safe-area insets and updates orientation prompt on resize as well as orientation change.
  assert.match(watchHtml, /viewport-fit=cover/);
  assert.match(watchHtml, /#liveLine\s*\{[^}]*env\(safe-area-inset-left\)[^}]*max-width:\s*calc\(100% - 20px\)/);
  assert.match(watchHtml, /#liveButtons\s*\{[^}]*env\(safe-area-inset-right\)[^}]*env\(safe-area-inset-bottom\)/);
  assert.match(watchPageSrc, /window\.addEventListener\('resize',\s*\(\)\s*=>\s*this\.showTexts\(\)\)/);

  // Subpage .website-back-home docks in document flow at all widths so it never overlaps text on 1024x768 or 1280x720.
  const shellCss = await fs.readFile(path.resolve(__dirname, '../public/website-shell.css'), 'utf8');
  assert.match(shellCss, /^body:is\(\[data-website-page=account\][^)]*\)>\.website-back-home\{[^}]*position:\s*static/m);

  // Bag grid tracks use minmax(0, 1fr) so long fallback item names cannot stretch columns.
  await mounted(async ({ host }) => {
    const bag = host.querySelectorAll('.hnmo-live-bag')[0];
    assert.equal(bag.style.gridTemplateColumns, 'repeat(8, minmax(0, 1fr))');
    assert.equal(bag.style.gridTemplateRows, 'repeat(8, minmax(0, 1fr))');
  });
});

test('immediate WebSocket refusal re-queries checkWatch to show 429 spectator limit reason in EN and VI', async () => {
  const { view } = await loadModules();
  let checks = 0;
  let triggerEnd;
  let probeReply = {
    ok: false,
    messageEn: view.formatLiveErrorMessage('spectator_limit_reached', 'en'),
    messageVi: view.formatLiveErrorMessage('spectator_limit_reached', 'vi'),
  };
  await mounted(async ({ host, page, setup, find, wait }) => {
    assert.equal(checks, 1);
    triggerEnd('spectator_stream_unavailable');
    await wait(20);
    assert.equal(checks, 2, 'immediate WS refusal must re-query checkWatch for the HTTP refusal reason');
    assert.equal(find('P', /Too many people are watching/).length, 1);
    setup.language = 'vi';
    page.setLanguage('vi');
    assert.equal(find('P', /Đang có quá nhiều người xem nhân vật hoặc server này/).length, 1);

    // If re-query shows no HTTP block (transient socket drop), fall back to unavailable message.
    probeReply = { ok: true };
    find('BUTTON', /^Thử lại$/)[0].click();
    await wait(20);
    triggerEnd('spectator_stream_unavailable');
    await wait(20);
    assert.equal(find('P', /Hiện không xem trực tiếp được nhân vật này/).length, 1);
  }, {
    tab: 'watch',
    transport: {
      checkWatch: async () => (++checks === 1 ? { ok: true } : probeReply),
      loadWatch: async () => ({
        mountLiveWatch: (_stage, options) => {
          triggerEnd = options.onEnd;
          return { dispose() {} };
        },
      }),
    },
  });
});

test('selectTab switches live view tabs without page reload and stops watch when leaving watch', async () => {
  let closed = 0;
  await mounted(async ({ host, page, wait }) => {
    await wait(10);
    assert.deepEqual(openPanel(host), ['hnmoLiveTab-watch']);
    page.selectTab('map');
    assert.deepEqual(openPanel(host), ['hnmoLiveTab-map']);
    assert.equal(closed, 1);
  }, {
    tab: 'watch',
    transport: {
      checkWatch: async () => ({ ok: true }),
      loadWatch: async () => ({
        mountLiveWatch: () => ({ dispose() { closed++; } }),
      }),
    },
  });
});

test('Season 9, Arena, and Classic map artwork, bag artwork, and routes stay distinct per season', async () => {
  const { art, view } = await loadModules();
  const cases = [
    ['s6', 0, 'Lorencia'],
    ['s9', 95, 'Debenter'],
    ['arena', 6, 'Arena'],
    ['classic', 0, 'Lorencia'],
  ];
  for (const [season, mapId, mapName] of cases) {
    const state = view.normalizeLivePortalState({
      state: { ...apiState({ mapId, mapName }), realm: season },
      minimap: { mapId, mapName, centerX: 125, centerY: 130, markers: [] },
    });
    assert.equal(state.season, season);
    assert.equal(state.map.mapNumber, mapId);
    assert.equal(art.liveGamePictureUrl(`map_${mapId}.webp`, season), `/website/game-pictures/map_${mapId}.webp?season=${season}`);
    assert.equal(art.liveInventoryBackUrl(season), `/website/game-pictures/inventory_back.png?season=${season}`);
    assert.equal(view.buildLivePortalUrl('state', { season }), `/portal/account/live/state?season=${season}`);
  }
});

test('below PushVipTier hides Alerts tab and shows one VIP sentence; independent PushVipTier controls Alerts tab', async () => {
  const { view } = await loadModules();

  // Case 1: VIP 0 when both stats and push require VIP 1 -> one sentence and zero tabs (no clickable Alerts tab).
  await mounted(async ({ host, find }) => {
    const [top, tabs] = host.children;
    assert.equal(tabs.hidden, true, 'all tabs incl. Alerts must stay hidden when VIP < PushVipTier');
    assert.equal(find('P', /VIP 1 is required/).length, 1);
    assert.equal(top.children[3].children[0].textContent, 'VIP 1 is required for this Live View feature (current: VIP 0).');
  }, {
    fetchState: async () => ({
      ...view.emptyLiveSnapshot(
        's6',
        'Hero',
        view.formatLiveErrorMessage('vip_tier_required', 'en', { requiredVipLevel: 1, currentVipLevel: 0 }),
        view.formatLiveErrorMessage('vip_tier_required', 'vi', { requiredVipLevel: 1, currentVipLevel: 0 }),
        'vip_tier_required',
      ),
      canPush: false,
    }),
  });

  // Case 2: PushVipTier = 0 while StatsLootVipTier = 1 -> VIP 0 sees sentence AND Alerts tab.
  await mounted(async ({ host, find }) => {
    assert.equal(find('P', /VIP 1 is required/).length, 1);
    assert.deepEqual(
      host.findAll(el => el.getAttribute?.('role') === 'tab' && !el.hidden).map(el => el.textContent),
      ['Alerts'],
    );
  }, {
    fetchState: async () => ({
      ...view.emptyLiveSnapshot(
        's6',
        'Hero',
        view.formatLiveErrorMessage('vip_tier_required', 'en', { requiredVipLevel: 1, currentVipLevel: 0 }),
        view.formatLiveErrorMessage('vip_tier_required', 'vi', { requiredVipLevel: 1, currentVipLevel: 0 }),
        'vip_tier_required',
      ),
      canPush: true,
    }),
  });

  // Case 3: StatsLootVipTier = 0, PushVipTier = 2 (VIP 1 player) -> Alerts tab hidden while live tabs remain available.
  await mounted(async ({ host }) => {
    assert.deepEqual(
      host.findAll(el => el.getAttribute?.('role') === 'tab' && !el.hidden).map(el => el.textContent),
      ['Stats', 'Loot', 'Map', 'Watch live', 'Controls'],
    );
  }, {
    fetchState: async () => view.normalizeLivePortalState({
      state: apiState(),
      minimap: { mapId: 0, mapName: 'Lorencia', centerX: 125, centerY: 130, markers: [] },
      loot: { items: [] },
      canPush: false,
    }),
  });
});
