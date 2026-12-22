// Every name and every line of a description in the cash shop's script files has a Vietnamese text.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const scripts = path.resolve(root, '../src/bin/Data/InGameShopScript');
const load = (file) => import(pathToFileURL(path.join(root, 'public/js', file)).href);
const element = () => ({ style: {}, dataset: {}, classList: { add() {}, remove() {}, toggle() {} }, setAttribute() {}, appendChild() {}, querySelectorAll: () => [], childNodes: [] });
globalThis.window = { addEventListener() {}, removeEventListener() {}, dispatchEvent() {}, innerWidth: 1280, innerHeight: 720 };
globalThis.document = { addEventListener() {}, documentElement: { ...element(), lang: 'en' }, body: element(), head: element(), createElement: element, querySelectorAll: () => [], querySelector: () => null, title: '' };
globalThis.location = { origin: 'https://play.example.com', search: '', href: 'https://play.example.com/' };
globalThis.localStorage = { getItem: () => null, setItem() {} };
globalThis.Text = class {};
globalThis.Element = class {};
globalThis.Document = class {};
globalThis.DocumentFragment = class {};
globalThis.HTMLElement = class {};
globalThis.MutationObserver = class { observe() {} disconnect() {} };
globalThis.fetch = async (url) => {
  const name = String(url).split('?')[0];
  const file = name.startsWith('/data/InGameShopScript/') ? path.join(scripts, name.slice('/data/InGameShopScript/'.length)) : path.join(root, 'public', name);
  if (!fs.existsSync(file)) return { ok: false, status: 404 };
  const bytes = fs.readFileSync(file);
  return { ok: true, status: 200, json: async () => JSON.parse(bytes.toString('utf8')), arrayBuffer: async () => bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.length) };
};

const { loadCashShopScript } = await load('game/cashShopScript.js');
const { setLanguage, translate } = await load('i18n.js');

for (const folder of fs.readdirSync(scripts).filter((name) => fs.existsSync(path.join(scripts, name, 'IBSPackage.txt')))) {
  test(`every text of the shop's script ${folder} is there in Vietnamese`, async () => {
    const script = await loadCashShopScript(folder);
    await setLanguage('vi');
    const texts = new Set();
    for (const pack of script.packages.values()) {
      texts.add(pack.name.trim());
      for (const line of pack.description.split('#')) texts.add(line.trim());
    }
    assert.ok(texts.size > 100, 'the script was read');
    assert.deepEqual([...texts].filter((text) => /[a-z]{2}/i.test(text) && translate(text) === null), []);
    assert.deepEqual([...texts].filter((text) => /[¡¯]/.test(text)), [], 'apostrophes are readable');
  });
}
