import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { mountLuckyNumberWidget } from '../public/js/ui/luckyNumberWidget.js';

function makeFakeDom() {
  class FakeNode {
    tagName;
    textContent = '';
    type = '';
    min = '';
    max = '';
    disabled = false;
    value = '';
    className = '';
    children = [];
    listeners = {};
    constructor(tag) { this.tagName = String(tag).toUpperCase(); }
    addEventListener(ev, fn) { (this.listeners[ev] ??= []).push(fn); }
    append(...kids) { this.children.push(...kids); }
    replaceChildren(...kids) { this.children = [...kids]; }
    textTree() {
      return [this.textContent, ...this.children.map((c) => (typeof c === 'string' ? c : c.textTree()))].filter(Boolean).join(' | ');
    }
    findAll(pred) {
      const out = [];
      if (pred(this)) out.push(this);
      for (const c of this.children) if (c instanceof FakeNode) out.push(...c.findAll(pred));
      return out;
    }
  }
  const prevDoc = globalThis.document;
  globalThis.document = {
    createElement: (tag) => new FakeNode(tag),
  };
  return {
    FakeNode,
    container: new FakeNode('div'),
    restore: () => { globalThis.document = prevDoc; },
  };
}

function makePayload(entryCostZen) {
  return {
    v: 1,
    enabled: true,
    allowWebsite: true,
    now: Date.now(),
    timeZone: 'Australia/Sydney',
    drawTime: '20:00',
    roundKey: '2026-12-27',
    nextDrawAt: Date.now() + 3600_000,
    minNumber: 0,
    maxNumber: 99,
    maxPicksPerDay: 2,
    entryCostZen,
    odds: { exactPercent: 1, lastDigitPercent: 9 },
    prizes: {
      exact: { coins: 0, coinType: 'WCoinC', jewelCount: 2, jewelName: 'Jewel of Bless' },
      lastDigit: { enabled: false, coins: 0, coinType: 'GoblinPoints', jewelCount: 0, jewelName: '' },
    },
    totalPicksToday: 3,
    myPicks: [],
    owed: [],
    recentDraws: [],
  };
}

test('luckyNumberWidget displays the Zen fee before submitting in EN and VI (and Free when 0)', async () => {
  const dom = makeFakeDom();
  const prevFetch = globalThis.fetch;
  try {
    let payload = makePayload(50000);
    const posted = [];
    globalThis.fetch = async (url) => {
      posted.push(String(url));
      return { ok: true, json: async () => payload };
    };

    const refresh = mountLuckyNumberWidget(dom.container, () => ({ loginName: 'p1', password: 'pw', language: 'en' }));
    await new Promise((r) => setImmediate(r));
    let tree = dom.container.textTree();
    assert.match(tree, /Fee:\s*50,000\s*Zen/);
    assert.match(tree, /paid by the character with the most Zen/);
    assert.match(tree, /Pick number \(50,000 Zen\)/);
    assert.equal(dom.container.findAll((n) => n.tagName === 'BUTTON').length, 1, 'pick button shown with Zen fee');
    assert.equal(posted.filter((u) => u.endsWith('/pick')).length, 0, 'fee must show before picking');

    // Switch to Vietnamese
    const refreshVi = mountLuckyNumberWidget(dom.container, () => ({ loginName: 'p1', password: 'pw', language: 'vi' }));
    await new Promise((r) => setImmediate(r));
    tree = dom.container.textTree();
    assert.match(tree, /Phí:\s*50\.000\s*Zen/);
    assert.match(tree, /trừ từ nhân vật có nhiều Zen nhất/);
    assert.match(tree, /Chọn số \(50\.000 Zen\)/);
    assert.equal(dom.container.findAll((n) => n.tagName === 'BUTTON').length, 1, 'pick button shown in VI with Zen fee');

    // Zero entry cost shows Free / Miễn phí and keeps the pick form
    payload = makePayload(0);
    await refresh();
    assert.match(dom.container.textTree(), /Free/);
    assert.equal(dom.container.findAll((n) => n.tagName === 'BUTTON').length, 1);
    await refreshVi();
    assert.match(dom.container.textTree(), /Miễn phí/);
    assert.equal(dom.container.findAll((n) => n.tagName === 'BUTTON').length, 1);
  } finally {
    globalThis.fetch = prevFetch;
    dom.restore();
  }
});

test('website.ts and luckyNumberWidget.ts format entryCostZen with vi-VN / en-US locale', () => {
  const src = readFileSync(new URL('../src/website.ts', import.meta.url), 'utf8');
  assert.match(src, /interface PublicLuckyNumber[\s\S]*entryCostZen\?:\s*number/);
  assert.match(src, /luckyFee:/);
  assert.match(src, /luckyFree:/);
  assert.match(src, /entryCostZen\.toLocaleString\(/);
  assert.match(src, /'vi-VN'\s*:\s*'en-US'|"vi-VN"\s*:\s*"en-US"/);
  const widgetSrc = readFileSync(new URL('../src/ui/luckyNumberWidget.ts', import.meta.url), 'utf8');
  assert.match(widgetSrc, /vi\s*\?\s*'vi-VN'\s*:\s*'en-US'/);
});
