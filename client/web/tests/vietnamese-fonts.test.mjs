import test from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

// Georgia on Windows has no letters like "ắ", "ầ" or "ề": the browser puts the accent beside the letter ("Bă ́t đâ ̀u").
// The round help button shows only the letter "i" and may keep it.
const ONLY_LATIN = /#guideButton \{[^}]*\}/;

test('No website or game text uses a font without the Vietnamese letters', () => {
  const root = fileURLToPath(new URL('../public/', import.meta.url));
  const files = readdirSync(root).filter(name => /\.(css|html)$/.test(name)).map(name => root + name);
  files.push(fileURLToPath(new URL('../../../server/src/Web/AdminPanel/Pages/WebsiteAppearance.razor.css', import.meta.url)));
  assert.ok(files.length > 10);
  const found = files.filter(file => /\bGeorgia\b/.test(readFileSync(file, 'utf8').replace(ONLY_LATIN, '')));
  assert.deepEqual(found, []);
});

test('No page, style or script loads a font from another site, and every font file is delivered with its licence', () => {
  const root = fileURLToPath(new URL('../', import.meta.url));
  const files = ['public', 'src'].flatMap(folder => readdirSync(root + folder, { recursive: true }).map(name => `${folder}/${name}`.replaceAll('\\', '/')))
    .filter(name => /\.(css|html|ts)$/.test(name) && !name.startsWith('public/vendor/'));
  const outside = files.filter(name => {
    const text = readFileSync(root + name, 'utf8');
    return /fonts\.(?:googleapis|gstatic)\.com|use\.typekit|fonts\.bunny/.test(text)
      || /@import\s+(?:url\()?["']?(?:https?:)?\/\//.test(text)
      || [...text.matchAll(/@font-face\s*\{[^}]*\}/g)].some(([rule]) => /url\(["']?(?:https?:)?\/\//.test(rule));
  });
  assert.deepEqual(outside, []);

  const css = readFileSync(root + 'public/website-fonts.css', 'utf8');
  const rules = css.match(/@font-face \{[^}]*\}/g);
  assert.equal(rules.length, 12);
  for (const rule of rules) {
    assert.match(rule, /font-display: swap;/);
    const [, path, family] = /url\("(\/fonts\/(\w+)-[\w-]+\.woff2)"\)/.exec(rule);
    assert.equal(readFileSync(root + 'public' + path).toString('latin1', 0, 4), 'wOF2', path);
    assert.match(readFileSync(`${root}public/fonts/${family}-LICENSE`, 'utf8'), /SIL OPEN FONT LICENSE Version 1\.1/, family);
  }
  // The Vietnamese letters have a file of their own for each weight.
  for (const file of css.match(/\w+-[\w-]+(?=-latin\.woff2)/g)) assert.ok(css.includes(`${file}-vietnamese.woff2`), file);

  // Every page which has the website's look gets the fonts with it (live-watch.html is the 3D frame, not a website page, and loads DejaVu Sans via loadThemeFonts()).
  for (const name of ['website-themes.css', 'account-profile-preview.css']) assert.ok(readFileSync(root + 'public/' + name, 'utf8').startsWith('@import url("/website-fonts.css");'), name);
  for (const name of readdirSync(root + 'public').filter(file => file.endsWith('.html') && file !== 'live-watch.html')) {
    assert.match(readFileSync(root + 'public/' + name, 'utf8'), /href="\/(?:website-themes|account-profile-preview)\.css"/, name);
  }
});
