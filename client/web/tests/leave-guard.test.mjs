import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');

test('game files have no direct location.reload, location.href assignment, or location.assign outside leaveGuard.ts', () => {
  const files = ['src/main.ts', 'src/ui/mobileHud.ts', 'src/ui/pwaInstall.ts', 'src/webglGuard.ts']; // mobileBridge.ts stays the same file as in mobile/, which has no leaveGuard
  for (const rel of files) {
    const content = fs.readFileSync(path.join(root, rel), 'utf8');
    assert.equal(/\blocation\.reload\s*\(/.test(content), false, `${rel} calls location.reload() directly`);
    assert.equal(/\blocation\.href\s*=/.test(content), false, `${rel} assigns location.href directly`);
    assert.equal(/\blocation\.assign\s*\(/.test(content), false, `${rel} calls location.assign() directly`);
  }
});

test('autoErrors.ts only marks leaving=true on pagehide, not beforeunload', () => {
  const content = fs.readFileSync(path.join(root, 'src/autoErrors.ts'), 'utf8');
  assert.equal(/addEventListener\(\s*'beforeunload'[^;]*leaving\s*=\s*true/.test(content), false);
  assert.equal(/addEventListener\(\s*'pagehide'[^;]*leaving\s*=\s*true/.test(content), true);
});

test('leaveGuard arms and disarms beforeunload and prevents default when active', async () => {
  const listeners = new Map();
  const prevWindow = globalThis.window;
  globalThis.window = {
    location: { reload: () => { reloaded = true; }, href: '/index.html' },
    addEventListener: (type, fn) => listeners.set(type, fn),
    removeEventListener: (type, fn) => { if (listeners.get(type) === fn) listeners.delete(type); },
  };
  let reloaded = false;
  try {
    const { isLeaveGuardActive, leavePageReload, leavePageTo, setLeaveGuardActive } = await import('../public/js/ui/leaveGuard.js');
    assert.equal(isLeaveGuardActive(), false);
    assert.equal(listeners.has('beforeunload'), false);

    setLeaveGuardActive(true);
    assert.equal(isLeaveGuardActive(), true);
    assert.equal(listeners.has('beforeunload'), true);

    let prevented = false;
    const ev = { preventDefault: () => { prevented = true; }, returnValue: 'unset' };
    listeners.get('beforeunload')(ev);
    assert.equal(prevented, true);
    assert.equal(ev.returnValue, '');

    leavePageReload();
    assert.equal(reloaded, true);
    assert.equal(isLeaveGuardActive(), false);
    assert.equal(listeners.has('beforeunload'), false);

    globalThis.window.location.href = 'https://hnmo.example/index.html';
    setLeaveGuardActive(true);
    leavePageTo('https://hnmo.example/index.html#ticket=abc');
    assert.equal(globalThis.window.location.href, 'https://hnmo.example/index.html#ticket=abc');
    assert.equal(isLeaveGuardActive(), true);
    assert.equal(listeners.has('beforeunload'), true);

    leavePageTo('/index.html?session=ended');
    assert.equal(globalThis.window.location.href, '/index.html?session=ended');
    assert.equal(isLeaveGuardActive(), false);
    assert.equal(listeners.has('beforeunload'), false);
  } finally {
    globalThis.window = prevWindow;
  }
});
