import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import {
  MODAL_ARIA_LABELS,
  applyDialogAria,
  handleModalKeydown,
  nextTrapFocusIndex,
} from '../src/ui/a11yModal.ts';

const HERE = path.dirname(fileURLToPath(import.meta.url));

function fakeAriaElement(initial = {}) {
  const attrs = new Map(Object.entries(initial));
  return {
    attrs,
    setAttribute(name, value) { attrs.set(name, value); },
    getAttribute(name) { return attrs.has(name) ? attrs.get(name) : null; },
  };
}

function fakeKeyEvent(key, shiftKey = false) {
  let prevented = false;
  let stopped = false;
  return {
    key,
    shiftKey,
    get prevented() { return prevented; },
    get stopped() { return stopped; },
    preventDefault() { prevented = true; },
    stopPropagation() { stopped = true; },
  };
}

test('applyDialogAria applies role=dialog, aria-modal=true, tabindex, and EN/VI labels for all 7 modals', () => {
  const expectedKeys = ['settings', 'trade', 'vault', 'shop', 'armory', 'liveEvents', 'autoPlay'];
  assert.deepEqual(Object.keys(MODAL_ARIA_LABELS), expectedKeys);

  for (const key of expectedKeys) {
    const enEl = fakeAriaElement();
    applyDialogAria(enEl, key, 'en');
    assert.equal(enEl.getAttribute('role'), 'dialog');
    assert.equal(enEl.getAttribute('aria-modal'), 'true');
    assert.equal(enEl.getAttribute('tabindex'), '-1');
    assert.equal(enEl.getAttribute('aria-label'), MODAL_ARIA_LABELS[key].en);

    const viEl = fakeAriaElement({ tabindex: '0' });
    applyDialogAria(viEl, key, 'vi');
    assert.equal(viEl.getAttribute('aria-label'), MODAL_ARIA_LABELS[key].vi);
    assert.equal(viEl.getAttribute('tabindex'), '0');
  }
});

test('nextTrapFocusIndex and handleModalKeydown handle Escape, Tab, and Shift+Tab cleanly', () => {
  assert.equal(nextTrapFocusIndex(0, 0, false), -1);
  assert.equal(nextTrapFocusIndex(-1, 3, false), 0);
  assert.equal(nextTrapFocusIndex(-1, 3, true), 2);
  assert.equal(nextTrapFocusIndex(2, 3, false), 0);
  assert.equal(nextTrapFocusIndex(0, 3, true), 2);

  let closed = 0;
  let focused = -1;
  const esc = fakeKeyEvent('Escape');
  const escRes = handleModalKeydown(esc, {
    onClose: () => { closed += 1; },
    focusableCount: 3,
    currentIndex: 1,
    focusIndex: (i) => { focused = i; },
  });
  assert.equal(escRes, 'closed');
  assert.equal(closed, 1);
  assert.equal(esc.prevented, true);
  assert.equal(esc.stopped, true);

  const tab = fakeKeyEvent('Tab', false);
  const tabRes = handleModalKeydown(tab, {
    onClose: () => { closed += 1; },
    focusableCount: 3,
    currentIndex: 2,
    focusIndex: (i) => { focused = i; },
  });
  assert.equal(tabRes, 'focused');
  assert.equal(focused, 0);

  const shiftTab = fakeKeyEvent('Tab', true);
  handleModalKeydown(shiftTab, {
    onClose: () => { closed += 1; },
    focusableCount: 3,
    currentIndex: 0,
    focusIndex: (i) => { focused = i; },
  });
  assert.equal(focused, 2);

  const other = fakeKeyEvent('a');
  assert.equal(
    handleModalKeydown(other, { onClose: () => { closed += 1; }, focusableCount: 3, currentIndex: 0, focusIndex: () => {} }),
    'ignored',
  );
  assert.equal(closed, 1);
});

test('settingsWindow.ts exposes role=dialog, aria-modal=true, and Escape-to-close', () => {
  const src = fs.readFileSync(path.join(HERE, '..', 'src', 'ui', 'settingsWindow.ts'), 'utf8');
  assert.match(src, /event\.key === 'Escape'/);
  assert.match(src, /setAttribute\('role',\s*'dialog'\)/);
  assert.match(src, /setAttribute\('aria-modal',\s*'true'\)/);
  assert.match(src, /setAttribute\('aria-label'/);
});
