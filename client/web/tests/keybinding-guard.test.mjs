import assert from 'node:assert/strict';
import test from 'node:test';
import {
  ACTION_LABELS,
  DEFAULT_KEYBINDINGS,
  KEYBINDINGS_STORAGE_KEY,
  KeybindingManager,
  isReservedBrowserChord,
  normalizeChord,
} from '../src/ui/keybindingGuard.ts';

function memoryStorage() {
  const store = new Map();
  return {
    getItem: (k) => (store.has(k) ? store.get(k) : null),
    setItem: (k, v) => { store.set(k, v); },
  };
}

test('DEFAULT_KEYBINDINGS covers all core shortcuts with unique chords and EN/VI labels', () => {
  const entries = Object.entries(DEFAULT_KEYBINDINGS);
  assert.equal(entries.length, 20);
  const chords = new Set(entries.map(([, c]) => c));
  assert.equal(chords.size, entries.length, 'default bindings must have zero duplicates');

  for (const [action, chord] of entries) {
    assert.equal(isReservedBrowserChord(chord), false, `${action} (${chord}) must not be reserved`);
    assert.ok(ACTION_LABELS[action].en.length > 0);
    assert.ok(ACTION_LABELS[action].vi.length > 0);
  }
  assert.equal(normalizeChord('alt+b'), 'Alt+B');
  assert.equal(normalizeChord('esc'), 'Escape');
  assert.equal(normalizeChord('f1'), 'F1');
});

test('KeybindingManager rejects reserved browser chords and duplicate conflicts', () => {
  const storage = memoryStorage();
  const mgr = new KeybindingManager(storage);

  assert.deepEqual(mgr.assign('inventory', '   '), { ok: false, reason: 'empty-chord' });
  assert.deepEqual(mgr.assign('inventory', 'ctrl+w'), { ok: false, reason: 'reserved-browser' });
  assert.deepEqual(mgr.assign('inventory', 'F12'), { ok: false, reason: 'reserved-browser' });
  assert.deepEqual(mgr.assign('inventory', 'c'), {
    ok: false,
    reason: 'duplicate-binding',
    conflictAction: 'character',
  });

  // Valid rebind persists cleanly and survives reload.
  assert.deepEqual(mgr.assign('inventory', 'b'), { ok: true, chord: 'B' });
  assert.ok(storage.getItem(KEYBINDINGS_STORAGE_KEY) !== null);
  const reloaded = new KeybindingManager(storage);
  assert.equal(reloaded.getBindings().inventory, 'B');
  assert.equal(reloaded.getLabel('inventory', 'vi'), 'Túi đồ');

  // Reset restores defaults.
  assert.deepEqual(reloaded.resetToDefaults(), DEFAULT_KEYBINDINGS);
  assert.equal(new KeybindingManager(storage).getBindings().inventory, 'I');
});

test('KeybindingManager gracefully ignores corrupted storage JSON', () => {
  const storage = memoryStorage();
  storage.setItem(KEYBINDINGS_STORAGE_KEY, '{not-valid-json');
  const mgr = new KeybindingManager(storage);
  assert.deepEqual(mgr.getBindings(), DEFAULT_KEYBINDINGS);
});
