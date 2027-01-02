import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const viData = JSON.parse(fs.readFileSync(path.join(root, 'public/data/lang/vi.json'), 'utf8'));
const viTexts = viData.texts;

const WRAPPED_FILES = [
  'src/ui/castleSiegeWindows.ts',
  'src/game/castleSiege.ts',
  'src/game/instanceEvents.ts',
  'src/game/kalima.ts',
  'src/game/duel.ts',
  'src/game/crywolf.ts',
  'src/game/gens.ts',
  'src/game/petHealing.ts',
  'src/game/social.ts',
  'src/ui/luckyItemWindow.ts',
  'src/ui/masterLevelWindow.ts',
  'src/ui/mixWindow.ts',
  'src/game/mixRecipes.ts',
  'src/game/itemTooltip.ts',
];

test('all 14 game text table files wrap their tables in localizedTable()', () => {
  for (const rel of WRAPPED_FILES) {
    const src = fs.readFileSync(path.join(root, rel), 'utf8');
    assert.match(src, /localizedTable\(\{/, `${rel} must wrap its text table with localizedTable()`);
  }
});

test('DuelText, CrywolfText, and GensText translate live when language switches en -> vi -> en', async () => {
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
    if (String(url).endsWith('/data/lang/vi.json')) return { ok: true, json: async () => viData };
    return { ok: false, status: 404, json: async () => ({}) };
  };

  try {
    const { setLanguage } = await import('../public/js/i18n.js');
    const { DuelText } = await import('../public/js/game/duel.js');
    const { CrywolfText } = await import('../public/js/game/crywolf.js');
    const { GensText } = await import('../public/js/game/gens.js');

    await setLanguage('vi');
    assert.equal(DuelText.Finished, viTexts['Duel Finished']);
    assert.notEqual(DuelText.Finished, 'Duel Finished');
    assert.equal(CrywolfText.Rank, viTexts['Rank']);
    assert.notEqual(CrywolfText.Rank, 'Rank');
    assert.equal(GensText.Ranking, viTexts['Gens Ranking']);
    assert.notEqual(GensText.Ranking, 'Gens Ranking');

    await setLanguage('en');
    assert.equal(DuelText.Finished, 'Duel Finished');
    assert.equal(CrywolfText.Rank, 'Rank');
    assert.equal(GensText.Ranking, 'Gens Ranking');
  } finally {
    Object.assign(globalThis, saved);
  }
});
