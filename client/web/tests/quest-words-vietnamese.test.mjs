// The web client shows every quest text in Vietnamese, from the file which the desktop client reads too.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { load, readWords } from '../tools/lang/quest-texts.mjs';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const data = path.resolve(root, '../src/bin/Data');
const element = () => ({ style: {}, dataset: {}, classList: { add() {}, remove() {}, toggle() {} }, setAttribute() {}, appendChild() {}, querySelectorAll: () => [], childNodes: [] });
globalThis.window = { addEventListener() {}, removeEventListener() {}, dispatchEvent() {}, innerWidth: 1280, innerHeight: 720 };
globalThis.document = { addEventListener() {}, documentElement: { ...element(), lang: 'en' }, body: element(), head: element(), createElement: element, querySelectorAll: () => [], querySelector: () => null, title: '' };
globalThis.location = { origin: 'https://play.example.com', search: '', href: 'https://play.example.com/' };
globalThis.localStorage = { getItem: () => null, setItem() {} };
globalThis.MutationObserver = class { observe() {} disconnect() {} };
for (const name of ['Text', 'Element', 'Document', 'DocumentFragment', 'HTMLElement']) globalThis[name] = class {};
const words = path.join(data, 'Local/QuestWords_vi.json');
globalThis.fetch = async (url) => {
  const name = String(url).split('?')[0];
  const file = name.startsWith('/data/Local/') ? path.join(data, name.slice('/data/'.length)) : path.join(root, 'public', name);
  if (!fs.existsSync(file)) return { ok: false, status: 404 };
  const bytes = fs.readFileSync(file);
  return { ok: true, status: 200, json: async () => JSON.parse(bytes.toString('utf8')), arrayBuffer: async () => bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.length) };
};
const module = (file) => import(pathToFileURL(path.join(root, 'public/js', file)).href);
const { loadQuestScripts } = await module('game/questData.js');
const { localText, setLanguage } = await module('i18n.js');

test('every quest text of the game is Vietnamese on the web, and English again afterwards', async () => {
  const vietnamese = JSON.parse(fs.readFileSync(words, 'utf8'));
  const used = [...load().texts.keys()];
  await setLanguage('vi');
  const { words: script, legacy } = await loadQuestScripts();
  // Some texts are only in the words of Season 9.
  const season9 = path.join(data, '../Data_S9/Local/Eng/QuestWords_eng.bmd');
  const read = new Set([...script.values(), ...legacy.map(({ name }) => name), ...readWords(new Uint8Array(fs.readFileSync(season9))).values()]);
  assert.deepEqual(used.filter((text) => !read.has(text)), [], 'the web reads the same words as the check');
  assert.deepEqual(used.filter((text) => localText(text).trim() !== vietnamese[text].trim()), []);
  await setLanguage('en');
  assert.deepEqual(used.filter((text) => localText(text) !== text), []);
});
