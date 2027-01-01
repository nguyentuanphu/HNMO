import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import { classDisplayName } from '../public/js/net/session.js';
import { setSeason } from '../public/js/dataRoot.js';
import { setLanguage } from '../public/js/i18n.js';
import { loadSkillData } from '../public/js/game/skills.js';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const viJson = readFileSync(path.join(__dirname, '../public/data/lang/vi.json'), 'utf8');
const viTexts = JSON.parse(viJson).texts;

const ALL_18_CLASSES = [
  [0, 0, 'Dark Wizard'],
  [2, 0, 'Soul Master'],
  [3, 0, 'Grand Master'],
  [4, 1, 'Dark Knight'],
  [6, 1, 'Blade Knight'],
  [7, 1, 'Blade Master'],
  [8, 2, 'Fairy Elf'],
  [10, 2, 'Muse Elf'],
  [11, 2, 'High Elf'],
  [12, 3, 'Magic Gladiator'],
  [13, 3, 'Duel Master'],
  [16, 4, 'Dark Lord'],
  [17, 4, 'Lord Emperor'],
  [20, 5, 'Summoner'],
  [22, 5, 'Bloody Summoner'],
  [23, 5, 'Dimension Master'],
  [24, 6, 'Rage Fighter'],
  [25, 6, 'Fist Master'],
];

test('classDisplayName matches EN and public/data/lang/vi.json for all 18 classes', async () => {
  const prevFetch = globalThis.fetch;
  const prevDoc = globalThis.document;
  const prevText = globalThis.Text;
  const prevElement = globalThis.Element;
  const prevDocument = globalThis.Document;
  const prevDocumentFragment = globalThis.DocumentFragment;
  const prevShadowRoot = globalThis.ShadowRoot;
  const prevMO = globalThis.MutationObserver;
  globalThis.Text = class Text {};
  globalThis.Element = class Element {};
  globalThis.Document = class Document {};
  globalThis.DocumentFragment = class DocumentFragment {};
  globalThis.ShadowRoot = class ShadowRoot {};
  globalThis.MutationObserver = class MutationObserver { observe() {} disconnect() {} };
  globalThis.document = {
    documentElement: { lang: 'en', setAttribute() {}, dataset: {} },
    body: { childNodes: [] },
    querySelectorAll: () => [],
  };
  globalThis.fetch = async (url) => {
    const p = String(url);
    if (p.includes('vi.json')) return new Response(viJson, { status: 200 });
    return new Response('{}', { status: 404 });
  };
  try {
    await setLanguage('en');
    for (const [raw, base, expectedEn] of ALL_18_CLASSES) {
      assert.equal(classDisplayName(raw, base, 'en'), expectedEn, `EN mismatch for class ${raw}`);
    }

    await setLanguage('vi');
    for (const [raw, base, expectedEn] of ALL_18_CLASSES) {
      assert.equal(classDisplayName(raw, base, 'vi'), viTexts[expectedEn], `VI mismatch vs vi.json for class ${raw} (${expectedEn})`);
    }
  } finally {
    await setLanguage('en');
    globalThis.fetch = prevFetch;
    globalThis.document = prevDoc;
    globalThis.Text = prevText;
    globalThis.Element = prevElement;
    globalThis.Document = prevDocument;
    globalThis.DocumentFragment = prevDocumentFragment;
    globalThis.ShadowRoot = prevShadowRoot;
    globalThis.MutationObserver = prevMO;
  }
});

test('loadSkillData uses shared /data/Local/Eng/skill_eng.bmd on classic and arena (no season 404)', async () => {
  const prevFetch = globalThis.fetch;
  const requested = [];
  globalThis.fetch = async (url) => {
    requested.push(String(url));
    return new Response(new Uint8Array(104), { status: 200 });
  };
  try {
    setSeason('classic');
    await loadSkillData();
    assert.equal(requested.includes('/data/Local/Eng/skill_eng.bmd'), true);
    assert.equal(requested.some((u) => u.includes('/classic/Local/Eng/skill_eng.bmd')), false);

    requested.length = 0;
    setSeason('arena');
    await loadSkillData();
    assert.equal(requested.includes('/data/Local/Eng/skill_eng.bmd'), true);
    assert.equal(requested.some((u) => u.includes('/arena/Local/Eng/skill_eng.bmd')), false);
  } finally {
    setSeason('s6');
    globalThis.fetch = prevFetch;
  }
});
