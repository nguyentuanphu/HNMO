import test from 'node:test';
import assert from 'node:assert/strict';
import { shouldHideClassicGuideRows } from '../public/js/websiteGuide.js';

test('guide Classic row visibility matches realm query and launcher-info seasons', () => {
  assert.equal(shouldHideClassicGuideRows('', [{ id: 'classic' }]), true);
  assert.equal(shouldHideClassicGuideRows('', [{ id: 's6' }, { id: 'classic' }]), false);
  assert.equal(shouldHideClassicGuideRows('?realm=classic', [{ id: 's6' }]), true);
  assert.equal(shouldHideClassicGuideRows('', null), false);
  assert.equal(shouldHideClassicGuideRows('', []), false);
});
