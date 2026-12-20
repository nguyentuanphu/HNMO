// Tests Live Character View artwork fallback, EN/VI tooltips, push HTTPS gating, Zen runway formatting,
// and confirmation-gated safe OffLevel controls (i311).
import test from 'node:test';
import assert from 'node:assert/strict';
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
  getContext(kind) {
    if (kind === '2d') {
      return {
        fillStyle: '',
        strokeStyle: '',
        lineWidth: 1,
        font: '',
        clearRect() {},
        fillRect() {},
        beginPath() {},
        moveTo() {},
        lineTo() {},
        arc() {},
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

test('liveItemArt builds per-realm URLs, fallback glyph on PNG error, and full EN/VI tooltips', async () => {
  const restore = installFakeDom();
  try {
    const { art } = await loadModules();
    for (const season of ['s6', 's9', 'arena', 'classic']) {
      assert.equal(
        art.liveItemIconUrl(13, 189, season),
        `/website/item-icons/item_13_189_0.png?season=${season}`,
      );
      assert.equal(
        art.liveInventoryBackUrl(season),
        `/website/item-icons/inventory_back.png?season=${season}`,
      );
    }

    const glyphS9Socket = art.fallbackGlyphForItem(12, 60);
    assert.equal(glyphS9Socket.shortCode, 'ORB');

    const item = {
      group: 12,
      number: 39,
      level: 13,
      durability: 220,
      maxDurability: 255,
      nameEn: 'Wing of Storm',
      nameVi: 'Cánh Bão Tố',
      isExcellent: true,
      hasLuck: true,
      optionsEn: ['+Ignore Opponent Defense 5%'],
      optionsVi: ['+Loại bỏ phòng thủ đối phương 5%'],
    };

    const enLines = art.buildLiveItemTooltipLines(item, 'en');
    assert.match(enLines[0], /^\[Excellent\] Wing of Storm \+13$/);
    assert.ok(enLines.some(l => l.includes('Ignore Opponent Defense')));

    const viLines = art.buildLiveItemTooltipLines(item, 'vi');
    assert.match(viLines[0], /^\[Hoàn Hảo\] Cánh Bão Tố \+13$/);
    assert.ok(viLines.some(l => l.includes('Loại bỏ phòng thủ')));

    const tile = art.createLiveItemTile(item, 'vi', { season: 's9' });
    const img = tile.findAll(el => el.tagName === 'IMG')[0];
    const fallback = tile.findAll(el => el.classList?.contains('hnmo-live-item-fallback'))[0];
    assert.ok(img && fallback);
    assert.equal(fallback.hidden, true);
    assert.equal(fallback.textContent, 'WNG');

    img.dispatchEvent('error');
    assert.equal(img.hidden, true);
    assert.equal(fallback.hidden, false);
    assert.equal(tile.classList.contains('is-fallback'), true);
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

test('mountLiveCharacterView renders Beta badge, 200-loot cap display, WebGL->2D fallback, and safe confirmations', async () => {
  const restore = installFakeDom();
  try {
    const { view } = await loadModules();
    const sent = [];
    let allowConfirm = false;

    const lootRing = Array.from({ length: 200 }, (_, i) => ({
      atIso: '2026-12-20T02:00:00Z',
      pickedUp: i % 2 === 0,
      item: { group: 14, number: 13, nameEn: `Jewel #${i}`, nameVi: `Ngọc #${i}` },
    }));

    const sampleSnapshot = {
      enabled: true,
      beta: true,
      season: 's6',
      characterName: 'DarkLord01',
      isOffLevel: true,
      pickupEnabled: true,
      level: 400,
      masterLevel: 120,
      resets: 12,
      hp: 4500,
      maxHp: 5000,
      mp: 1200,
      maxMp: 2000,
      sd: 9000,
      maxSd: 10000,
      ag: 800,
      maxAg: 1000,
      expPerHour: 1250000,
      zen: 54000000,
      zenRunwaySeconds: 7200,
      canControl: true,
      canSpectate: true,
      canPush: true,
      frame: {
        mapNumber: 0,
        mapNameEn: 'Lorencia',
        mapNameVi: 'Lorencia',
        heroX: 125,
        heroY: 130,
        entities: [{ id: 1, kind: 'monster', x: 128, y: 131, name: 'Budge Dragon' }],
        pulses: [{ x: 125, y: 130, targetX: 128, targetY: 131, skillNumber: 9, atMs: Date.now() }],
      },
      equipped: [{ group: 0, number: 19, level: 13, nameEn: 'Sword of Archangel', nameVi: 'Kiếm Thiên Sứ' }],
      inventory: [],
      lootRing,
      history30d: [
        { startedAtIso: '2026-12-19T12:00:00Z', season: 's6', characterName: 'DarkLord01', durationMinutes: 180, expGained: 9000000, zenSpent: 500000 },
      ],
    };

    let currentLang = 'en';
    const host = globalThis.document.createElement('div');
    const handle = view.mountLiveCharacterView(host, {
      getLanguage: () => currentLang,
      fetchState: async () => sampleSnapshot,
      sendSafeControl: async (payload) => {
        sent.push(payload);
        return { ok: true };
      },
      subscribePush: async () => {},
      unsubscribePush: async () => {},
      confirmAction: () => allowConfirm,
    });

    await handle.refresh('s6', 'DarkLord01');

    const badges = host.querySelectorAll('.hnmo-beta-badge');
    assert.equal(badges.length, 1);
    assert.match(badges[0].textContent, /Beta/);

    const lootItems = host.findAll(el => el.tagName === 'LI');
    assert.equal(lootItems.length, 25);

    // WebGL unavailable in headless stub -> clicking WebGL Scene falls back cleanly to 2D with note
    const glBtn = host.findAll(el => el.tagName === 'BUTTON' && el.textContent === 'WebGL Scene')[0];
    assert.ok(glBtn);
    glBtn.click();
    const note = host.findAll(el => el.tagName === 'P' && el.hidden === false && /2D/i.test(el.textContent));
    assert.equal(note.length, 1);

    // Confirm cancelled -> no server call
    const townBtn = host.findAll(el => el.tagName === 'BUTTON' && el.textContent === 'Return to Town & Stop')[0];
    townBtn.click();
    await new Promise(r => setTimeout(r, 10));
    assert.equal(sent.length, 0);

    // Confirm accepted -> sends return_to_town with confirmed: true
    allowConfirm = true;
    townBtn.click();
    await new Promise(r => setTimeout(r, 10));
    assert.equal(sent.length, 1);
    assert.deepEqual(sent[0], {
      season: 's6',
      characterName: 'DarkLord01',
      action: 'return_to_town',
      pickupEnabled: undefined,
      confirmed: true,
    });

    // Pickup toggle needs no confirmation
    const pickupBtn = host.findAll(el => el.tagName === 'BUTTON' && /Auto Pickup/.test(el.textContent))[0];
    pickupBtn.click();
    await new Promise(r => setTimeout(r, 10));
    assert.equal(sent.length, 2);
    assert.equal(sent[1].action, 'toggle_pickup');
    assert.equal(sent[1].pickupEnabled, false);

    // VI switch updates Beta badge and labels
    currentLang = 'vi';
    handle.setLanguage('vi');
    const viBadges = host.querySelectorAll('.hnmo-beta-badge');
    assert.match(viBadges[0].textContent, /Thử nghiệm/);
    handle.dispose();
  } finally {
    restore();
  }
});
