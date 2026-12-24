// Every text of the desktop client's cash shop is there in Vietnamese, with the same values in the same order.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const client = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../src');
const read = (file) => fs.readFileSync(path.join(client, file), 'utf8');
const identifier = (key) => key.replace(/&(\w+);/g, ' ').split(/[^A-Za-z0-9]+/).filter(Boolean).map((word) => word[0].toUpperCase() + word.slice(1)).join('');
const catalogue = (language) => new Map([...read(`Localization/Game.${language}.resx`)
  .matchAll(/<data\s+name="([^"]+)"[^>]*>\s*<value>([^<]*)<\/value>/g)].map(([, key, value]) => [identifier(key), value]));

test('the desktop cash shop speaks Vietnamese', () => {
  const shop = fs.readdirSync(path.join(client, 'source/GameShop'), { recursive: true }).filter((name) => /\.(cpp|h)$/.test(name))
    .map((name) => read(`source/GameShop/${name}`));
  const answers = read('source/Network/Server/WSclient.cpp').match(/\nbool ReceiveIGS_[\s\S]*?\n\}/g);
  const used = new Set([...shop, ...answers].flatMap((code) => [...code.matchAll(/I18N::Game::(\w+)/g)].map((match) => match[1])));
  assert.ok(used.size > 80, 'the texts were found');

  const english = catalogue('en');
  const vietnamese = catalogue('vi');
  const values = (text) => text.match(/%[sd]/g) ?? [];
  assert.deepEqual([...used].filter((id) => !vietnamese.get(id)), []);
  assert.deepEqual([...used].filter((id) => values(english.get(id)).join() !== values(vietnamese.get(id)).join()), []);
});
