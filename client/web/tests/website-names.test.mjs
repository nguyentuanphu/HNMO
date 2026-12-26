import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';

const webRoot = path.resolve(import.meta.dirname, '..');

test('brand home links are named by the server name which they show', () => {
  for (const page of ['information.html', 'jewel-history.html', 'pvp-history.html', 'tracker.html']) {
    const html = fs.readFileSync(path.join(webRoot, 'public', page), 'utf8');
    const link = html.match(/<a\b[^>]*href="\/home\.html"[^>]*>(?:(?!<\/a>)[\s\S])*data-game-name[\s\S]*?<\/a>/)?.[0];
    assert.ok(link, `${page} has a brand link with the server's name`);
    assert.doesNotMatch(link, /aria-label/, `${page}: another name would hide the server's name from screen readers`);
  }
});

test('topup VIP link has an English and Vietnamese accessible name', () => {
  const html = fs.readFileSync(path.join(webRoot, 'public', 'topup.html'), 'utf8');
  assert.match(
    html,
    /<a\b[^>]*data-test-vip[^>]*aria-label="Review VIP offers in your account"[^>]*>/,
    'topup.html VIP link must have a default aria-label',
  );

  const topupPage = fs.readFileSync(path.join(webRoot, 'src', 'topupPage.ts'), 'utf8');
  assert.match(topupPage, /\[data-test-vip\][\s\S]*setAttribute\('aria-label',[\s\S]*'Xem gói VIP trong tài khoản'[\s\S]*'Review VIP offers in your account'/);

  const testPackages = fs.readFileSync(path.join(webRoot, 'src', 'topupTestPackages.ts'), 'utf8');
  assert.match(testPackages, /setAttribute\('aria-label',\s*text\.vip\)/);
});

test('websiteCombatGuide server picker has English and Vietnamese accessible names', () => {
  const src = fs.readFileSync(path.join(webRoot, 'src', 'websiteCombatGuide.ts'), 'utf8');
  assert.match(src, /picker\.setAttribute\('aria-label',\s*label\('Game server',\s*'Máy chủ'\)\)/);
  assert.match(src, /serverLabel\.setAttribute\('for',\s*picker\.id\)/);
});

test('calculator slot controls have English and Vietnamese aria-labels', () => {
  const src = fs.readFileSync(path.join(webRoot, 'src', 'calculator.ts'), 'utf8');
  assert.match(src, /sel\.setAttribute\('aria-label',\s*sel\.title\)/);
  assert.match(src, /lvlIn\.setAttribute\('aria-label',\s*t\(`\$\{s\.en\} upgrade level \(\+0\.\.\+15\)`,\s*`Cấp cường hóa \$\{s\.vi\} \(\+0\.\.\+15\)`\)\)/);
  assert.match(src, /optIn\.setAttribute\('aria-label',\s*t\(`\$\{s\.en\} option level \(0\.\.7\)`,\s*`Cấp Option \$\{s\.vi\} \(0\.\.7\)`\)\)/);
});
