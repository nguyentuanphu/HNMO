// Entrance gates: the server's list decides, the client's file stands in until it is there.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { GateWatcher, gateAt, loadGates } from '../public/js/game/gates.js';

const file = await readFile(new URL('../../src/bin/Data/gate.bmd', import.meta.url));
const settle = () => new Promise((resolve) => setTimeout(resolve, 20));

function useServer(t, answer) {
  const asked = [];
  t.mock.method(globalThis, 'fetch', async (url) => {
    if (String(url).includes('gate.bmd')) return new Response(file);
    asked.push(String(url));
    return answer();
  });
  return asked;
}

function watch(hero) {
  const entered = [];
  const messages = [];
  const watcher = new GateWatcher({
    hero: () => hero, busy: () => false, enter: (gate) => entered.push(gate), message: (text) => messages.push(text), realm: 's9',
  });
  return { watcher, entered, messages };
}

const heroAt = (x, y, level = 400) => ({ map: 0, x, y, level, classIndex: 1, helper: undefined, wings: undefined });
const placed = { number: 512, map: 0, x1: 50, y1: 50, x2: 52, y2: 52, level: 80 };

test('a gate the host placed works, a removed one is not asked for, and the host\'s level counts', async (t) => {
  const asked = useServer(t, () => Response.json({ v: 1, gates: [placed] }));
  const hero = heroAt(1, 1, 79);
  const { watcher, entered, messages } = watch(hero);
  watcher.update(10_000);
  await settle();
  Object.assign(hero, { x: 122, y: 232 }); // Lorencia's gate 1 of the client's file, not in the server's list
  watcher.update(20_000);
  assert.deepEqual([entered, messages], [[], []]);
  Object.assign(hero, { x: 51, y: 51 });
  watcher.update(30_000);
  assert.deepEqual([entered, messages], [[], ['Only characters over level 80 can enter.']]);
  Object.assign(hero, { x: 50, level: 80 });
  watcher.update(40_000);
  assert.deepEqual(entered, [512]);
  assert.deepEqual(asked, ['/website/gates?season=s9']);
  hero.map = 3;
  watcher.update(50_000);
  assert.equal(asked.length, 2, 'the next map asks again');
});

for (const [name, answer] of [
  ['an older server', () => new Response('', { status: 404 })],
  ['no answer', () => { throw new TypeError('offline'); }],
  ['a broken list', () => Response.json({ gates: [{ number: 'x' }] })],
]) {
  test(`${name}: the gates of the client's file stay`, async (t) => {
    useServer(t, answer);
    const { watcher, entered } = watch(heroAt(122, 232));
    await settle();
    watcher.update(10_000);
    await settle();
    watcher.update(20_000);
    assert.deepEqual(entered, [1]);
  });
}

test('the file\'s gates keep their targets\' levels', async (t) => {
  useServer(t, () => new Response('', { status: 404 }));
  const gates = await loadGates();
  assert.equal(gates.length, 116);
  assert.deepEqual(gateAt(gates, heroAt(122, 232, 19)), { kind: 'message', text: 'Only characters over level 20 can enter.' });
});
