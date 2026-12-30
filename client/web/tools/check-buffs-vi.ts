// Checks buff tooltip translations without needing a running game or a browser.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';

export interface LocalizedText {
  en?: string;
  vi?: string;
}

export interface BuffEntry {
  number: number;
  displayName?: LocalizedText;
  description?: LocalizedText;
}

export interface BuffsFile {
  buffs?: BuffEntry[];
}

export interface BuffCheckSummary {
  count: number;
  nameOnlyDescriptions: number;
}

const DEFAULT_FILE = new URL('../../src/bin/Data/Buffs/Buffs.json', import.meta.url);
const FORMAT = /%%|(?<![\d.%])%(?:\d+\$)?[-+ #0]*(?:\d+|\*)?(?:\.\d+)?(?:I64|ll|l|h)?[diuoxXfFeEgGcs%]|\{[A-Za-z0-9_]+(?:,[+-]?\d+)?(?::[^{}]*)?\}/g;
const NUMBERS_AND_PERCENT = /[+-]?\d+(?:[.,]\d+)?%?|%/g;

export function checkText(english: unknown, vietnamese: unknown, label: string): void {
  assert.equal(typeof vietnamese, 'string', `${label}: missing Vietnamese text`);
  const viText = vietnamese as string;
  assert.ok(viText.trim(), `${label}: empty Vietnamese text`);
  assert.equal(typeof english, 'string', `${label}: English text must be a string`);
  const enText = english as string;
  assert.deepEqual(viText.match(FORMAT) ?? [], enText.match(FORMAT) ?? [], `${label}: placeholders changed`);
  const numbers = (text: string): string[] => text.replace(FORMAT, '').match(NUMBERS_AND_PERCENT) ?? [];
  assert.deepEqual(numbers(viText), numbers(enText), `${label}: numbers or percentages changed`);
}

export function validateBuffsFile(file: BuffsFile): BuffCheckSummary {
  const buffs = file.buffs;
  if (!Array.isArray(buffs) || buffs.length === 0) {
    throw new assert.AssertionError({ message: 'Expected a nonempty buffs array' });
  }
  let nameOnlyDescriptions = 0;
  for (const buff of buffs) {
    checkText(buff.displayName?.en, buff.displayName?.vi, `Buff ${buff.number} displayName.vi`);
    const englishDescription = buff.description?.en ?? '';
    if (!englishDescription) nameOnlyDescriptions++;
    checkText(englishDescription, buff.description?.vi, `Buff ${buff.number} description.vi`);
  }
  return { count: buffs.length, nameOnlyDescriptions };
}

const isMain = process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href;
if (isMain) {
  const file = JSON.parse(readFileSync(process.argv[2] ?? DEFAULT_FILE, 'utf8')) as BuffsFile;
  const summary = validateBuffsFile(file);
  console.log(
    `Checked ${summary.count} Vietnamese buff names and descriptions `
    + `(${summary.nameOnlyDescriptions} name-only descriptions); numbers and placeholders match.`,
  );
}
