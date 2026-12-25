import test from 'node:test';
import assert from 'node:assert/strict';
import { websiteServerName } from '../public/js/websiteServerName.js';

test('a server without a name of its own is numbered from 1 and in the visitor\'s language', () => {
  assert.equal(websiteServerName(0, 'Server 0', 'en'), 'Server 1');
  assert.equal(websiteServerName(2, 'Server 2', 'vi'), 'Máy chủ 3');
  assert.equal(websiteServerName(21, null, 'en'), 'Server 2');
  assert.equal(websiteServerName(0, '  ', 'vi'), 'Máy chủ 1');
});

test("the host's own name stays", () => {
  assert.equal(websiteServerName(0, 'Dragon', 'vi'), 'Dragon');
  assert.equal(websiteServerName(0, 'Server 7', 'en'), 'Server 7', 'not the default name of this server');
});
