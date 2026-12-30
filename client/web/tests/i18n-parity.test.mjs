import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const VI_PATH = path.join(HERE, '..', 'public', 'data', 'lang', 'vi.json');
const LANG_DIR = path.join(HERE, '..', 'public', 'data', 'lang');

const BRACE_PLACEHOLDER = /\{[A-Za-z0-9_]+\}/g;
const PRINTF_PLACEHOLDER = /(?<![\d.%])%(?:\d+\$)?[diuxXfes]\b/g;

function sortedTokens(text, pattern) {
  return (text.match(pattern) ?? []).slice().sort();
}

test('vi.json has zero empty values and 100% brace placeholder parity', () => {
  const doc = JSON.parse(fs.readFileSync(VI_PATH, 'utf8'));
  assert.equal(doc.language, 'vi');
  const entries = Object.entries(doc.texts ?? {});
  assert.ok(entries.length > 8000, `expected > 8000 vi.json entries, got ${entries.length}`);

  const empties = [];
  const braceMismatches = [];
  for (const [en, vi] of entries) {
    if (typeof vi !== 'string' || vi.trim().length === 0) {
      empties.push(en);
      continue;
    }
    const enTokens = sortedTokens(en, BRACE_PLACEHOLDER);
    const viTokens = sortedTokens(vi, BRACE_PLACEHOLDER);
    if (JSON.stringify(enTokens) !== JSON.stringify(viTokens)) {
      braceMismatches.push({ en, vi, enTokens, viTokens });
    }
  }

  assert.deepEqual(empties, [], `Empty VI values: ${empties.slice(0, 5).join(', ')}`);
  assert.deepEqual(braceMismatches, [], `Brace placeholder mismatches: ${JSON.stringify(braceMismatches.slice(0, 5))}`);
});

test('vi.json keeps printf placeholder counts aligned with English keys', () => {
  const doc = JSON.parse(fs.readFileSync(VI_PATH, 'utf8'));
  const countMismatches = [];
  for (const [en, vi] of Object.entries(doc.texts ?? {})) {
    const enCount = (en.match(PRINTF_PLACEHOLDER) ?? []).length;
    const viCount = (vi.match(PRINTF_PLACEHOLDER) ?? []).length;
    if (enCount !== viCount) {
      // Allow attached-unit or dot-prefixed English tokens like "%ddays" / "No.%d" when VI inserts a space.
      const enLoose = (en.match(/(?<!%)%(?:\d+\$)?[diuxXfes]/g) ?? []).length;
      if (enLoose !== viCount) {
        countMismatches.push({ en, vi, enCount, viCount });
      }
    }
  }
  assert.deepEqual(countMismatches, [], `Printf placeholder count mismatches: ${JSON.stringify(countMismatches.slice(0, 5))}`);
});

test('vi.json keeps critical mobile/desktop button and settings labels concise', () => {
  const doc = JSON.parse(fs.readFileSync(VI_PATH, 'utf8'));
  const texts = doc.texts ?? {};
  const maxLengths = {
    '<AM> <PM>': 12,
    'Please wait': 18,
    'Start Auto Play': 24,
    'UI Scale': 20,
    'UI Theme': 20,
  };
  for (const [en, maxLen] of Object.entries(maxLengths)) {
    const vi = texts[en];
    assert.equal(typeof vi, 'string', `Missing key: ${en}`);
    assert.ok(vi.length <= maxLen, `"${en}" -> "${vi}" (${vi.length} chars) exceeds ${maxLen}`);
  }
});

test('all language JSON files under public/data/lang parse cleanly and have non-empty texts', () => {
  for (const file of fs.readdirSync(LANG_DIR).sort()) {
    if (!file.endsWith('.json') || file === 'index.json') continue;
    const doc = JSON.parse(fs.readFileSync(path.join(LANG_DIR, file), 'utf8'));
    assert.equal(typeof doc.texts, 'object', `${file}: missing texts map`);
    assert.ok(Object.keys(doc.texts).length > 0, `${file}: empty texts map`);
  }
});
