// Unit tests of the bug report shortcut (src/game/windowKeys.ts): Alt+B on a PC and Option+B on a Mac, where the key
// gives "∫" (so the shortcut goes by the key's place, event.code), and never with Ctrl, Cmd or Shift.
// Run: node --test client/web/tests/*.test.mjs (after npm run build).
import test from 'node:test';
import assert from 'node:assert/strict';
import { windowForKey } from '../public/js/game/windowKeys.js';

const press = (letter, mods = {}) => ({ key: letter.toLowerCase(), code: `Key${letter}`, altKey: false, ctrlKey: false, metaKey: false, shiftKey: false, ...mods });
const opens = (event) => windowForKey(event)?.entry.name;

test('Alt+B on a PC and Option+B on a Mac open the window', () => {
  assert.equal(opens(press('B', { altKey: true })), 'bugReport');
  // A Mac's Option+B gives key "∫" but the same code.
  assert.equal(opens({ ...press('B', { altKey: true }), key: '∫' }), 'bugReport');
});

test('other keys and modifiers do not', () => {
  assert.notEqual(opens(press('B')), 'bugReport');
  assert.notEqual(opens(press('N', { altKey: true })), 'bugReport');
  for (const other of ['ctrlKey', 'metaKey', 'shiftKey']) assert.equal(opens(press('B', { altKey: true, [other]: true })), undefined);
});
