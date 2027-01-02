import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const viData = JSON.parse(fs.readFileSync(path.join(root, 'public/data/lang/vi.json'), 'utf8'));
const viTexts = viData.texts;

test('vi.json contains Magic stone of %s and %s of %s matching Game.vi.resx', () => {
  assert.equal(viTexts['Magic stone of %s'], 'Viên đá ma thuật của %s');
  assert.equal(viTexts['%s of %s'], '%s của %s');
});

test('all 4 game text tables are wrapped in localizedTable() so no entry bypasses translate()', () => {
  for (const rel of [
    'src/ui/castleSiegeWindows.ts',
    'src/game/castleSiege.ts',
    'src/game/instanceEvents.ts',
    'src/game/kalima.ts',
  ]) {
    const src = fs.readFileSync(path.join(root, rel), 'utf8');
    assert.match(src, /localizedTable\(\{/, `${rel} must wrap its text table with localizedTable()`);
  }
});

test('localizedTable translates strings present in vi.json through translate()', async () => {
  const { setLanguage, localizedTable } = await import('../public/js/i18n.js');
  const saved = {
    fetch: globalThis.fetch,
    document: globalThis.document,
    MutationObserver: globalThis.MutationObserver,
    Text: globalThis.Text,
    Element: globalThis.Element,
    Document: globalThis.Document,
    DocumentFragment: globalThis.DocumentFragment,
    NodeFilter: globalThis.NodeFilter,
  };
  globalThis.Text = class {};
  globalThis.Element = class {};
  globalThis.Document = class {};
  globalThis.DocumentFragment = class {};
  globalThis.NodeFilter = { SHOW_TEXT: 4, SHOW_ELEMENT: 1 };
  globalThis.document = {
    body: { nodeType: 1, childNodes: [], hasAttribute: () => false, getAttribute: () => null, querySelectorAll: () => [] },
    documentElement: { lang: 'en' },
    createTreeWalker: () => ({ nextNode: () => null }),
  };
  globalThis.MutationObserver = class { observe() {} disconnect() {} };
  globalThis.fetch = async (url) => {
    const u = String(url);
    if (u.endsWith('/data/lang/vi.json')) return { ok: true, json: async () => viData };
    return { ok: false, status: 404, json: async () => ({}) };
  };
  try {
    await setLanguage('vi');
    const sample = localizedTable({
      Repair: 'Repair',
      Improve: 'Improve',
      Processing: 'Processing',
      DefendingTeam: 'Defending team',
      InvadingTeam: 'Invading team',
      GuardianStatue: 'Guardian Statue',
      AdjustTaxRate: 'Adjust tax rate',
      HasNotBeenConfirmedYet: 'Has not been confirmed yet.',
      MagicStoneOfOwner: 'Magic stone of %s',
      SummonedMonsterOwner: '%s of %s',
    });
    for (const [k, raw] of Object.entries({
      Repair: 'Repair',
      Improve: 'Improve',
      Processing: 'Processing',
      DefendingTeam: 'Defending team',
      InvadingTeam: 'Invading team',
      GuardianStatue: 'Guardian Statue',
      AdjustTaxRate: 'Adjust tax rate',
      HasNotBeenConfirmedYet: 'Has not been confirmed yet.',
      MagicStoneOfOwner: 'Magic stone of %s',
      SummonedMonsterOwner: '%s of %s',
    })) {
      assert.equal(sample[k], viTexts[raw], `${k} must translate to vi.json value`);
      assert.notEqual(sample[k], raw, `${k} must not stay English in vi mode`);
    }
  } finally {
    Object.assign(globalThis, saved);
  }
});
