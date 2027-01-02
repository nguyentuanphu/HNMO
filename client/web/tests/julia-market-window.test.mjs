import test from 'node:test';
import assert from 'node:assert/strict';

import { buildJuliaMarketLines, LOREN_MARKET_MAP_NUMBER } from '../public/js/ui/juliaMarketWindow.js';

test('Julia market window emits 7 lines matching desktop for Lorencia -> Market and Market -> Town', () => {
  const toMarket = buildJuliaMarketLines(0);
  assert.equal(toMarket.length, 7);
  assert.match(toMarket[0], /market in Lorencia/i);
  assert.match(toMarket[6], /go to the market/i);

  const toTown = buildJuliaMarketLines(LOREN_MARKET_MAP_NUMBER);
  assert.equal(toTown.length, 7);
  assert.match(toTown[0], /back to town/i);
  assert.equal(toTown[3], '');
  assert.equal(toTown[4], '');
  assert.equal(toTown[5], '');
  assert.match(toTown[6], /go to town/i);
});
