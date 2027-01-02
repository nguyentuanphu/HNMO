import test from 'node:test';
import assert from 'node:assert/strict';

import { brandMonogram } from '../public/js/websiteBrand.js';

test('brandMonogram uses the first letter or digit of the server name instead of hardcoded H', () => {
  assert.equal(brandMonogram('Storm MU'), 'S');
  assert.equal(brandMonogram('  đế chế mu'), 'Đ');
  assert.equal(brandMonogram('★ Arena 97'), 'A');
  assert.equal(brandMonogram('777 Online'), '7');
  assert.equal(brandMonogram(''), 'H');
  assert.equal(brandMonogram(undefined), 'H');
});
