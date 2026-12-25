// Unit tests of src/ui/serverAnswer.ts: no window stays on "Loading…" for ever. In the Arena the windows of the home
// server don't open and say why; elsewhere a system that's switched off is told after a few seconds.
// Run: node --test client/web/tests/*.test.mjs (after npm run build).
import test from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import { AnswerWait, ANSWER_WAIT_MS, refusedInArena, setHomeOnlyWindows } from '../public/js/ui/serverAnswer.js';

test('a window without an answer says so after a while; an answer ends the wait', (t) => {
  t.mock.timers.enable({ apis: ['setTimeout'] });
  let drawn = 0;
  const wait = new AnswerWait(() => { drawn += 1; });
  wait.start();
  assert.equal(wait.label, 'Loading...');
  t.mock.timers.tick(ANSWER_WAIT_MS);
  assert.equal(drawn, 1, 'the window is drawn again');
  assert.equal(wait.label, 'Not available on this server right now.');
  wait.start();
  assert.equal(wait.label, 'Loading...', 'opened again: it asks again');
  wait.stop();
  t.mock.timers.tick(ANSWER_WAIT_MS * 2);
  assert.equal(drawn, 1, 'answered in time');
});

test('in the Arena a window of the home server is refused with a line in the chat', () => {
  const lines = [];
  setHomeOnlyWindows(true, (text) => lines.push(text));
  assert.equal(refusedInArena(), true);
  assert.match(lines[0], /home server.*Alt\+A/);
  assert.equal(refusedInArena(true), true);
  assert.equal(lines.length, 1, 'a panel that opens along with another window stays quiet');
  setHomeOnlyWindows(false);
  assert.equal(refusedInArena(), false);
  assert.equal(lines.length, 1);
});

test('every window that shows "Loading" for an HNMO state gives up after a while', () => {
  const folder = new URL('../src/ui/', import.meta.url);
  const forever = readdirSync(folder).filter((name) => name.endsWith('.ts') && name !== 'serverAnswer.ts').filter((name) => {
    const source = readFileSync(new URL(name, folder), 'utf8');
    return /'Hnmo[A-Za-z]+(Request|Command)'/.test(source) && /['"`]Loading/.test(source) && !/AnswerWait\(|loadingLine\(|loadTimedOut/.test(source);
  });
  assert.deepEqual(forever, []);
});

test('every window that asks for an HNMO state asks the Arena rule first', () => {
  // The Arena answers only the ticket login, its own window and bug reports (ArenaRules.AllowsHnmoMessage). The others
  // here have no window of their own that waits: the stacks and pages of the bag and vault, the add stats panel (which
  // shows its fields at once) and the teleport NPC's list (opened by an NPC which the Arena doesn't have).
  const own = new Set(['arenaWindow.ts', 'bugReportWindow.ts', 'itemStacks.ts', 'vaultPages.ts', 'addStatsWindow.ts', 'teleportNpcWindow.ts']);
  const folder = new URL('../src/ui/', import.meta.url);
  const missing = readdirSync(folder).filter((name) => name.endsWith('.ts') && !own.has(name)).filter((name) => {
    const source = readFileSync(new URL(name, folder), 'utf8');
    return /'Hnmo[A-Za-z]+(Request|Command)'/.test(source) && !source.includes('refusedInArena(');
  });
  assert.deepEqual(missing, []);
});
