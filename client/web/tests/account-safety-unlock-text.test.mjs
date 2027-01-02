import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const src = fs.readFileSync(path.join(__dirname, '../src/game/accountSafety.ts'), 'utf8');

test('accountSafety reads unlockAtTextVi for Vietnamese and falls back to unlockAtText', () => {
  assert.match(src, /unlockAtTextVi\?: string/);
  assert.match(src, /if \(language === 'vi' && itemLock\.unlockAtTextVi\) return itemLock\.unlockAtTextVi;/);
  assert.match(src, /if \(itemLock\.unlockAtText\) return itemLock\.unlockAtText;/);

  const formatUnlockAt = (itemLock, language) => {
    if (language === 'vi' && itemLock.unlockAtTextVi) return itemLock.unlockAtTextVi;
    if (itemLock.unlockAtText) return itemLock.unlockAtText;
    return '';
  };

  const lock = {
    storage: 'inventory',
    slot: 12,
    name: 'Dragon Sword',
    unlockAt: '2027-01-03T12:00:00Z',
    unlockAtText: 'Sun 3 Jan 23:00',
    unlockAtTextVi: 'Chủ nhật, 3/1, 23:00',
  };
  assert.equal(formatUnlockAt(lock, 'vi'), 'Chủ nhật, 3/1, 23:00');
  assert.equal(formatUnlockAt(lock, 'en'), 'Sun 3 Jan 23:00');
  assert.equal(formatUnlockAt({ ...lock, unlockAtTextVi: undefined }, 'vi'), 'Sun 3 Jan 23:00');
});
