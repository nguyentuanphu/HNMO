import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, '..');

test('Website auctions section in home.html, Website.cs bridge, and website.ts covers EN/VI, options, seller guard, read-only hint, and all seasons', () => {
  const homeHtml = fs.readFileSync(path.join(webRoot, 'public/home.html'), 'utf8');
  assert.match(homeHtml, /href="#auctions"[^>]*data-t="auctionNav"/);
  assert.match(homeHtml, /<section id="auctions">/);
  assert.match(homeHtml, /data-t="auctionReadOnlyHint"/);
  assert.match(homeHtml, /id="auction-notice"/);
  assert.match(homeHtml, /id="auction-list"/);

  const bridgeWebsite = fs.readFileSync(path.join(webRoot, 'bridge/Website.cs'), 'utf8');
  assert.match(bridgeWebsite, /Forward\(app,\s*"\/website\/auction",\s*"api\/website\/auction"[^;]*resolveBySeason/);

  const websiteTs = fs.readFileSync(path.join(webRoot, 'src/website.ts'), 'utf8');
  assert.match(websiteTs, /seasonUrl\("\/website\/auction"\)/);
  assert.match(websiteTs, /auctionReadOnlyHint:\s*"Read-only: bidding stays in the game — type \/auction in chat\."/);
  assert.match(websiteTs, /auctionReadOnlyHint:\s*"Chỉ xem: đặt giá thực hiện trong game — gõ \/auction trong khung chat\."/);
  assert.match(websiteTs, /data\?\.showSeller\s*&&\s*entry\.seller/);
  assert.match(websiteTs, /item_\$\{entry\.item\.group\}_\$\{entry\.item\.number\}_\$\{entry\.item\.level\}\.png/);

  const homeCss = fs.readFileSync(path.join(webRoot, 'public/home.css'), 'utf8');
  assert.match(homeCss, /\.auction-item-head\s*\{/);
  assert.match(homeCss, /\.auction-icon\s*\{/);
});
