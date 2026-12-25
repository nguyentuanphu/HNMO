// The name players see for a coin: the server's own words (GoblinPoints, WCoinC) never reach a page or a window.
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { coinName } from '../public/js/coinNames.js';

const source = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../src');

test('every coin of the server has its name, and another currency stays as it is', () => {
  assert.deepEqual(['WCoinC', 'WCoinP', 'GoblinPoints', 'Zen'].map(coinName), ['W Coin (C)', 'W Coin (P)', 'Goblin Points', 'Zen']);
});

test('no text is made of the coin type of the server without its name', () => {
  const raw = [];
  for (const name of readdirSync(source, { recursive: true })) {
    // The personal store's currency is a name already (ShopCurrencyOption.label).
    if (!name.endsWith('.ts') || name.endsWith('personalShop.ts')) continue;
    readFileSync(path.join(source, name), 'utf8').split(/\r?\n/).forEach((line, index) => {
      // ${reward.coinType}, ${l.currency} or a coin's word in the text itself.
      if (/\$\{[\w.?!]*\b(coinType|clearMasterCoinType|accessCoin|currency|selectedCurrency|priceCurrency)\}/.test(line)
        || /\$\{[^{}]*\} (WCoin[CP]|GoblinPoints)\b/.test(line)) raw.push(`${name}:${index + 1}`);
    });
  }
  assert.deepEqual(raw, []);
});
