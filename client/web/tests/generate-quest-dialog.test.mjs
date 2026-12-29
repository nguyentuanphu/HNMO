import assert from 'node:assert/strict';
import test from 'node:test';
import {
  formatDialogsModule,
  parseDialogStructure,
  resxKeyOf,
} from '../tools/generate-quest-dialog.mjs';

test('resxKeyOf maps C++ I18N keys to resx names', () => {
  assert.equal(resxKeyOf('Text50'), 'Text_50');
  assert.equal(resxKeyOf('Answer53Slot1'), 'Answer_53_Slot_1');
  assert.equal(resxKeyOf(null), null);
});

test('parseDialogStructure parses CRLF lines, answers, and reports missing keys', () => {
  const cpp = [
    '{2, {{51, 1, &I18N::Dialog::Answer50Slot1}, {-1, -1, &I18N::Dialog::Answer50Slot2}}, &I18N::Dialog::Text50}, // idx 50',
    '{0, {}, nullptr}, // idx 99',
  ].join('\r\n');
  const texts = new Map([
    ['Text_50', 'Welcome, warrior.'],
    ['Answer_50_Slot_1', 'Accept'],
  ]);

  const { dialogs, missingKeys } = parseDialogStructure(cpp, texts);
  assert.deepEqual(dialogs, {
    50: {
      numAnswer: 2,
      text: 'Welcome, warrior.',
      answers: [
        { link: 51, returnCode: 1, text: 'Accept' },
        { link: -1, returnCode: -1, text: '' },
      ],
    },
  });
  assert.deepEqual(missingKeys, ['Answer_50_Slot_2']);
});

test('parseDialogStructure rejects duplicate dialog indices', () => {
  const cpp = [
    '{0, {}, &I18N::Dialog::Text50}, // idx 50',
    '{0, {}, &I18N::Dialog::Text50}, // idx 50',
  ].join('\n');
  assert.throws(
    () => parseDialogStructure(cpp, new Map([['Text_50', 'Hi']])),
    /Duplicate dialog index 50/,
  );
});

test('formatDialogsModule emits expected TypeScript interface and export', () => {
  const source = formatDialogsModule({ 50: { numAnswer: 0, text: 'Hi', answers: [] } });
  assert.match(source, /export interface LegacyDialogAnswer/);
  assert.match(source, /export const LEGACY_DIALOGS: Record<number, LegacyDialog>/);
});
