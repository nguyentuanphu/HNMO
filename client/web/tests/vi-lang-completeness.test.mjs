// Guards Vietnamese localization completeness for the web client:
// 1. index.json's vi text count matches vi.json's actual entry count.
// 2. Every Game/Dialog.en.resx entry that has a non-empty .vi.resx translation exists in vi.json.
// 3. Player-facing world labels (World 1/2/3) exist in vi.json.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(here, '../../..');
const langDir = path.join(repoRoot, 'client/web/public/data/lang');
const locDir = path.join(repoRoot, 'client/src/Localization');

function decodeXml(value) {
  return value
    .replaceAll('&lt;', '<')
    .replaceAll('&gt;', '>')
    .replaceAll('&quot;', '"')
    .replaceAll('&apos;', "'")
    .replaceAll('&amp;', '&');
}

function readResx(filePath) {
  const map = new Map();
  if (!fs.existsSync(filePath)) return map;
  const xml = fs.readFileSync(filePath, 'utf8');
  const entryRe = /<data\s+name="([^"]+)"[^>]*>[\s\S]*?<value>([\s\S]*?)<\/value>[\s\S]*?<\/data>/g;
  for (let m; (m = entryRe.exec(xml)) !== null;) {
    map.set(decodeXml(m[1]), decodeXml(m[2]).trim());
  }
  return map;
}

test('index.json vi count matches vi.json', () => {
  const index = JSON.parse(fs.readFileSync(path.join(langDir, 'index.json'), 'utf8'));
  const vi = JSON.parse(fs.readFileSync(path.join(langDir, 'vi.json'), 'utf8'));
  const viEntry = index.languages.find((l) => l.code === 'vi');
  assert.ok(viEntry, 'index.json must list vi');
  assert.equal(viEntry.texts, Object.keys(vi.texts).length, 'index.json vi.texts count is stale');
});

test('every translated Game/Dialog resx string exists in web vi.json', () => {
  const vi = JSON.parse(fs.readFileSync(path.join(langDir, 'vi.json'), 'utf8')).texts;
  const missing = [];
  for (const group of ['Game', 'Dialog']) {
    const en = readResx(path.join(locDir, `${group}.en.resx`));
    const viResx = readResx(path.join(locDir, `${group}.vi.resx`));
    for (const [key, enText] of en) {
      const viText = viResx.get(key) ?? '';
      if (enText && viText && !(enText in vi)) {
        missing.push(`${group}:${key}: ${enText}`);
      }
    }
  }
  assert.deepEqual(missing, [], `Missing Vietnamese texts in vi.json:\n${missing.join('\n')}`);
});

test('world selector labels have Vietnamese translations in vi.json', () => {
  const vi = JSON.parse(fs.readFileSync(path.join(langDir, 'vi.json'), 'utf8')).texts;
  for (const label of ['World 1', 'World 2', 'World 3']) {
    assert.ok(vi[label], `Missing Vietnamese text for ${label}`);
  }
});
