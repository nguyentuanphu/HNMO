import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { DisposalBag } from '../src/ui/resourceDisposal.ts';

const HERE = path.dirname(fileURLToPath(import.meta.url));

function createFakeTarget() {
  let active = 0;
  return {
    get active() { return active; },
    addEventListener() { active += 1; },
    removeEventListener() { active -= 1; },
  };
}

function createFakeRuntime() {
  let nextId = 1;
  const intervals = new Set();
  const timeouts = new Set();
  const rafs = new Set();
  return {
    intervals,
    timeouts,
    rafs,
    setInterval() { const id = nextId++; intervals.add(id); return id; },
    clearInterval(id) { intervals.delete(id); },
    setTimeout() { const id = nextId++; timeouts.add(id); return id; },
    clearTimeout(id) { timeouts.delete(id); },
    requestAnimationFrame() { const id = nextId++; rafs.add(id); return id; },
    cancelAnimationFrame(id) { rafs.delete(id); },
  };
}

test('DisposalBag balances listeners, timers, rAF handles, and resources across repeated cycles', () => {
  const target = createFakeTarget();
  const runtime = createFakeRuntime();
  const disposedOrder = [];

  for (let cycle = 0; cycle < 5; cycle++) {
    const bag = new DisposalBag();
    bag.listen(target, 'resize', () => {});
    bag.listen(target, 'keydown', () => {});
    bag.setInterval(runtime, () => {}, 100);
    bag.setTimeout(runtime, () => {}, 50);
    bag.requestAnimationFrame(runtime, () => {});
    bag.track({ dispose: () => { disposedOrder.push(`gpu-${cycle}`); } });
    bag.track({
      dispose: () => {
        disposedOrder.push(`throw-${cycle}`);
        throw new Error('simulated failure');
      },
    });

    assert.equal(target.active, 2);
    assert.equal(runtime.intervals.size, 1);
    assert.equal(runtime.timeouts.size, 1);
    assert.equal(runtime.rafs.size, 1);

    bag.dispose();
    bag.dispose(); // idempotent

    assert.equal(target.active, 0);
    assert.equal(runtime.intervals.size, 0);
    assert.equal(runtime.timeouts.size, 0);
    assert.equal(runtime.rafs.size, 0);
    assert.equal(bag.size, 0);
    assert.equal(bag.isDisposed, true);
  }

  // LIFO ordering verified even when the top cleanup throws.
  assert.equal(disposedOrder[0], 'throw-0');
  assert.equal(disposedOrder[1], 'gpu-0');
  assert.equal(disposedOrder.length, 10);
});

test('DockedWindow in fieldEventDocs.ts exposes balanced dispose() for listeners and refreshTimer', () => {
  const src = fs.readFileSync(path.join(HERE, '..', 'src', 'ui', 'fieldEventDocs.ts'), 'utf8');
  assert.match(src, /this\.refreshTimer\s*=\s*setInterval\(/);
  assert.match(src, /window\.removeEventListener\('resize',\s*this\.onResize\)/);
  assert.match(src, /window\.removeEventListener\('keydown',\s*this\.onKeyDown\)/);
  assert.match(src, /clearInterval\(this\.refreshTimer\)/);
});
