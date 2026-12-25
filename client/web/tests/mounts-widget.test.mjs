import test from 'node:test';
import assert from 'node:assert/strict';

function makeElement(tag) {
  return {
    tagName: String(tag).toUpperCase(),
    children: [],
    _text: '',
    title: '',
    get textContent() { return this._text; },
    set textContent(v) { this._text = String(v); },
    set innerHTML(v) {
      if (v === '') {
        this.children.length = 0;
        this._text = '';
      }
    },
    append(...nodes) {
      this.children.push(...nodes);
    },
    appendChild(node) {
      this.children.push(node);
      return node;
    },
  };
}

test('renderMountCollectionWidget forwards ?login= and reads nested publicState tiers cleanly', async () => {
  const prevFetch = globalThis.fetch;
  const prevDoc = globalThis.document;
  const calls = [];
  const container = makeElement('div');

  try {
    globalThis.document = {
      createElement: (tag) => makeElement(tag),
      documentElement: { lang: 'en', dataset: {} },
    };
    globalThis.fetch = async (url) => {
      calls.push(String(url));
      return new Response(JSON.stringify({
        v: 1,
        enabled: true,
        accountShards: 14,
        accountActiveTierId: 'dinorant',
        accountUnlocked: ['uniria', 'dinorant'],
        publicState: {
          v: 1,
          enabled: true,
          tiers: [
            { id: 'uniria', nameEn: 'Uniria', nameVi: 'Uniria', shardsRequired: 5, pveDefenseBonus: 12, bonusExpPercent: 2, bonusZenPercent: 3, collectorsCount: 8 },
            { id: 'fenrir', nameEn: 'Fenrir', nameVi: 'Sói Tinh', shardsRequired: 25, pveDefenseBonus: 40, bonusExpPercent: 5, bonusZenPercent: 6, collectorsCount: 2 },
          ],
        },
      }), { status: 200 });
    };

    const { renderMountCollectionWidget } = await import('../public/js/ui/mountWidget.js');
    await renderMountCollectionWidget(container, 'hero 1', 'en');
    assert.equal(calls[0], '/website/mounts?login=hero%201');
    assert.equal(container.children.length, 2);
    assert.equal(container.children[0].textContent, 'Mount Shards: 14 · Unlocked: 2/2');
    assert.match(container.children[1].children[0].textContent, /^Uniria \[Unlocked\]/);
    assert.doesNotMatch(container.children[1].children[1].textContent, /\[Unlocked\]/);

    await renderMountCollectionWidget(container, 'hero 1', 'vi');
    assert.equal(container.children[0].textContent, 'Mảnh Thú Cưỡi hiện có: 14 · Đã mở: 2/2');
    assert.match(container.children[1].children[0].textContent, /^Uniria \[Đã sở hữu\]/);
    assert.match(container.children[1].children[1].textContent, /^Sói Tinh —/);
  } finally {
    globalThis.fetch = prevFetch;
    globalThis.document = prevDoc;
  }
});
