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

const { loadCashShopScript, productLabel } = await load('game/cashShopScript.js');
const { IGS_TEXT } = await load('ui/cashShop.js');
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
    assert.deepEqual([...script.products.values()].flat().filter((product) => product.unitName.includes('&')), [], 'a unit is a word or nothing');
    assert.deepEqual([...texts].filter((text) => /[a-z]{2}/i.test(text) && translate(text) === null), []);
    assert.deepEqual([...texts].filter((text) => /[¡¯]/.test(text)), [], 'apostrophes are readable');
    // After a purchase the player sees the products' own names, in the storage and in its questions.
    const products = new Set();
    for (const pack of script.packages.values()) {
      for (const seq of pack.productSeqs) for (const product of [script.products.get(seq) ?? []].flat()) products.add(product.name.trim());
    }
    assert.ok(products.size > 50, 'the products were read');
    assert.deepEqual([...products].filter((name) => /[a-z]{2}/i.test(name) && productLabel(name, translate) === name), []);
  });
}

test('every line the shop itself says is there in Vietnamese', async () => {
  await setLanguage('vi');
  const lines = Object.values(IGS_TEXT).flatMap((text) => text.split('\n')).map((line) => line.trim().replaceAll('%s', 'Xyz').replaceAll('%d', '7'));
  assert.ok(lines.length > 60);
  assert.deepEqual(lines.filter((line) => /[a-z]{2}/i.test(line) && translate(line) === null), []);
});

test('a product name loses the marks of the script file only in Vietnamese', () => {
  const said = { 'Scroll of Wrath': 'Cuộn giận dữ', 'Chaos Card Mini': 'Thẻ Hỗn Nguyên Mini', 'Gold Channel Ticket': 'Vé Kênh Vàng', Day: 'Ngày' };
  const say = (text) => said[text] ?? null;
  assert.equal(productLabel('Scroll of Wrath-P', say), 'Cuộn giận dữ');
  assert.equal(productLabel('Chaos Card  Mini_Bonus(3)', say), 'Thẻ Hỗn Nguyên Mini');
  assert.equal(productLabel('[[Gold Channel Ticket_30 Day]]', say), 'Vé Kênh Vàng (30 ngày)');
  assert.equal(productLabel('Gold Channel Ticket**', say), 'Vé Kênh Vàng');
  assert.equal(productLabel('Something-P', say), 'Something-P');
  assert.equal(productLabel('Scroll of Wrath-P', () => null), 'Scroll of Wrath-P');
});
