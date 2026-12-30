import assert from 'node:assert/strict';
import test from 'node:test';
import {
  autocompleteChatCommands,
  getCommandsForSeason,
  resolveChatCommand,
} from '../src/ui/chatCommandHelper.ts';

test('filters slash commands strictly by season (Classic, S6.3, S9)', () => {
  const classic = getCommandsForSeason('classic').map((c) => c.command);
  assert.deepEqual(classic, ['/post', '/trade', '/party', '/war', '/reset', '/pkclear']);
  assert.equal(classic.includes('/clearmaster'), false);
  assert.equal(classic.includes('/muun'), false);
  assert.equal(classic.includes('/pentagram'), false);

  const s63 = getCommandsForSeason('s6.3').map((c) => c.command);
  assert.equal(s63.includes('/clearmaster'), true);
  assert.equal(s63.includes('/muun'), false);
  assert.equal(s63.includes('/pentagram'), false);

  const s9 = getCommandsForSeason('s9').map((c) => c.command);
  assert.equal(s9.includes('/clearmaster'), true);
  assert.equal(s9.includes('/muun'), true);
  assert.equal(s9.includes('/pentagram'), true);
  assert.equal(s9.length, 9);
});

test('autocomplete matches prefixes, ignores non-slash text, and respects limit and locale', () => {
  assert.deepEqual(autocompleteChatCommands('hello world', 's9', 'en'), []);
  assert.deepEqual(autocompleteChatCommands('/p', 'classic', 'en').map((s) => s.command), [
    '/post',
    '/party',
    '/pkclear',
  ]);
  assert.deepEqual(autocompleteChatCommands('/p', 's9', 'en').map((s) => s.command), [
    '/post',
    '/party',
    '/pkclear',
    '/pentagram',
  ]);
  assert.deepEqual(autocompleteChatCommands('/P', 's9', 'en', 2).map((s) => s.command), [
    '/post',
    '/party',
  ]);

  const viSuggestions = autocompleteChatCommands('/post hi', 'classic', 'vi');
  assert.equal(viSuggestions.length, 1);
  assert.equal(viSuggestions[0].usage, '/post <nội dung>');
  assert.ok(viSuggestions[0].description.length > 0);
});

test('resolveChatCommand rejects disallowed commands for older seasons', () => {
  assert.equal(resolveChatCommand('/muun', 'classic'), null);
  assert.equal(resolveChatCommand('/muun', 's6.3'), null);
  assert.equal(resolveChatCommand('/muun', 's9')?.command, '/muun');

  assert.equal(resolveChatCommand('/pentagram', 's6.3'), null);
  assert.equal(resolveChatCommand('/pentagram', 's9')?.command, '/pentagram');

  assert.equal(resolveChatCommand('/clearmaster', 'classic'), null);
  assert.equal(resolveChatCommand('/clearmaster', 's6.3')?.command, '/clearmaster');
});
