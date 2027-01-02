import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const viData = JSON.parse(fs.readFileSync(path.join(root, 'public/data/lang/vi.json'), 'utf8'));
const viTexts = viData.texts;

function installDomStub() {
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
  return () => Object.assign(globalThis, saved);
}

test('mapNameEn stays English for /move commands while mapName translates in Vietnamese mode', async () => {
  const restore = installDomStub();
  try {
    const { setLanguage } = await import('../public/js/i18n.js');
    const { mapName, mapNameEn } = await import('../public/js/mapNames.js');
    await setLanguage('vi');

    assert.equal(`/move ${mapNameEn(37).toLowerCase()}`, '/move kanturu');
    assert.equal(`/move ${mapNameEn(1).toLowerCase()}`, '/move dungeon');
    assert.equal(`/move ${mapNameEn(4).toLowerCase()}`, '/move lost tower');

    assert.equal(mapName(37), viTexts['Kanturu']);
    assert.equal(mapName(1), viTexts['Dungeon']);
    assert.equal(mapName(4), viTexts['Lost Tower']);

    const mainSrc = fs.readFileSync(path.join(root, 'src/main.ts'), 'utf8');
    assert.match(mainSrc, /mapWarpName:\s*\(map\)\s*=>\s*mapNameEn\(map\)\.toLowerCase\(\)/);

    await setLanguage('en');
  } finally {
    restore();
  }
});

test('QuestLog.dialogText() and QuestWindows.legacyDialog() translate LEGACY_DIALOGS text and answers in Vietnamese', async () => {
  const restore = installDomStub();
  try {
    const { setLanguage } = await import('../public/js/i18n.js');
    const { LEGACY_DIALOGS } = await import('../public/js/game/legacyQuestDialog.generated.js');
    const { QuestLog } = await import('../public/js/game/quests.js');

    await setLanguage('vi');
    const quests = new QuestLog({
      onChanged: () => {},
      onMessage: () => {},
    });
    quests.showDialogText(0);
    assert.equal(quests.dialogText(), viTexts[LEGACY_DIALOGS[0].text]);
    assert.notEqual(quests.dialogText(), LEGACY_DIALOGS[0].text);

    // Find a legacy dialog with at least one answer whose text is in vi.json
    const answerEntry = Object.entries(LEGACY_DIALOGS).find(([, d]) => d.numAnswer > 0 && d.answers?.[0]?.text && viTexts[d.answers[0].text]);
    assert.ok(answerEntry, 'Expected a LEGACY_DIALOGS entry with a Vietnamese-translated answer');
    const [idx, rawDialog] = answerEntry;
    quests.showDialogText(Number(idx));
    assert.equal(quests.dialogAnswers()[0], `1) ${viTexts[rawDialog.answers[0].text]}`);

    const qwSrc = fs.readFileSync(path.join(root, 'src/ui/questWindows.ts'), 'utf8');
    assert.match(qwSrc, /text:\s*localText\(dialog\.text\)/);
    assert.match(qwSrc, /text:\s*localText\(a\.text\)/);

    await setLanguage('en');
    quests.showDialogText(0);
    assert.equal(quests.dialogText(), LEGACY_DIALOGS[0].text);
  } finally {
    restore();
  }
});
