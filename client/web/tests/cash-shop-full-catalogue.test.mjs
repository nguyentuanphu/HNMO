import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

import { CashShopScript, PACKAGES_PER_PAGE, GIFT_ENABLED } from '../public/js/game/cashShopScript.js';

const here = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.join(here, '../../..');

const CATALOGUES = [
  {
    season: 's6',
    version: '512.2012.084',
    dir: path.join(repoRoot, 'client/src/bin/Data/InGameShopScript/512.2012.084'),
    expectedPlacements: 199,
    expectedUniquePackages: 197,
  },
  {
    season: 's9',
    version: '512.2014.124',
    dir: path.join(repoRoot, 'client/src/bin/Data_S9/InGameShopScript/512.2014.124'),
    expectedPlacements: 161,
    expectedUniquePackages: 154,
  },
];

function readScript(dir, name) {
  return fs.readFileSync(path.join(dir, name), 'utf8');
}

function clean(value) {
  return String(value ?? '').replace(/[\t\r\n]+/g, ' ').trim();
}

test('full S6.3 (199 entries / 197 unique) and S9 (161 entries / 154 unique) Cash Shop catalogues parse cleanly', () => {
  const rows = [
    'season\tversion\tzone\tcategory\tcategoryEvent\tpage\tpackageSeq\tname\tcashType\tpriceUnit\tprice\tpriceOptions\tproductCount\tgiftable\teventFlag\tdeleteFlag',
  ];

  for (const cat of CATALOGUES) {
    const categoryText = readScript(cat.dir, 'IBSCategory.txt');
    const packageText = readScript(cat.dir, 'IBSPackage.txt');
    const productText = readScript(cat.dir, 'IBSProduct.txt');

    const shop = CashShopScript.parse(categoryText, packageText, productText);
    assert.ok(shop.categories.size > 0, `${cat.season} must have categories`);
    assert.equal(shop.packages.size, cat.expectedUniquePackages, `${cat.season} expected ${cat.expectedUniquePackages} unique packages`);

    const zones = shop.zones();
    assert.ok(zones.length > 0, `${cat.season} must have at least one root zone`);

    const seenPackages = new Set();
    let placements = 0;
    let eventOnlyPackages = 0;

    for (const zone of zones) {
      assert.ok(clean(zone.name).length > 0, `${cat.season} zone ${zone.seq} has empty name`);
      const categories = shop.categoriesOf(zone);
      for (const category of categories) {
        assert.ok(clean(category.name).length > 0, `${cat.season} category ${category.seq} has empty name`);
        const packs = shop.packagesOf(category);
        packs.forEach((pack, idx) => {
          const page = Math.floor(idx / PACKAGES_PER_PAGE) + 1;
          seenPackages.add(pack.seq);
          placements += 1;
          if (pack.eventFlag === 1) {
            eventOnlyPackages += 1;
          }
          rows.push([
            cat.season,
            cat.version,
            clean(zone.name),
            clean(category.name),
            category.eventFlag,
            page,
            pack.seq,
            clean(pack.name),
            pack.cashType,
            clean(pack.priceUnit),
            pack.price,
            pack.priceSeqs.length,
            pack.productSeqs.length,
            pack.giftFlag === GIFT_ENABLED ? 'yes' : 'no',
            pack.eventFlag,
            pack.deleteFlag,
          ].join('\t'));
        });
      }
    }

    assert.ok(eventOnlyPackages < placements, `${cat.season} should not have all packages flagged event-only`);

    // Ensure any unmapped packages are also surfaced in the TSV rather than silently dropped.
    for (const pack of shop.packages.values()) {
      if (seenPackages.has(pack.seq)) continue;
      placements += 1;
      const catEntry = shop.categories.get(pack.displaySeq);
      const zoneEntry = catEntry ? shop.categories.get(catEntry.parentSeq) : undefined;
      rows.push([
        cat.season,
        cat.version,
        clean(zoneEntry?.name ?? '(unlisted-zone)'),
        clean(catEntry?.name ?? `(missing-cat:${pack.displaySeq})`),
        catEntry?.eventFlag ?? '',
        '',
        pack.seq,
        clean(pack.name),
        pack.cashType,
        clean(pack.priceUnit),
        pack.price,
        pack.priceSeqs.length,
        pack.productSeqs.length,
        pack.giftFlag === GIFT_ENABLED ? 'yes' : 'no',
        pack.eventFlag,
        pack.deleteFlag,
      ].join('\t'));
    }

    assert.equal(seenPackages.size, cat.expectedUniquePackages, `${cat.season} should cover all unique packages in zones/categories`);
    assert.equal(placements, cat.expectedPlacements, `${cat.season} expected ${cat.expectedPlacements} total category placements`);
  }

  assert.equal(rows.length - 1, 199 + 161, 'Expected 360 total catalogue rows (199 S6.3 + 161 S9)');

  const outPath = process.env.HNMO_CASH_SHOP_TSV;
  if (outPath) {
    fs.writeFileSync(outPath, rows.join('\n') + '\n', 'utf8');
  }
});
