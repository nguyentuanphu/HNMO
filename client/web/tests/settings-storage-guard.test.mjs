import assert from 'node:assert/strict';
import test from 'node:test';
import {
  DEFAULT_CLIENT_SETTINGS,
  SETTINGS_SCHEMA_VERSION,
  SETTINGS_STORAGE_KEY,
  parseAndMigrateSettings,
  safeReadSettings,
  safeWriteSettings,
  subscribeCrossTabSettings,
} from '../src/storage/settingsStorageGuard.ts';

test('parseAndMigrateSettings falls back to defaults on corrupted or non-object payloads', () => {
  for (const bad of [null, undefined, '', '{broken-json', '[]', '123', '"str"']) {
    assert.deepEqual(parseAndMigrateSettings(bad), DEFAULT_CLIENT_SETTINGS);
  }
});

test('parseAndMigrateSettings migrates v1 schema and clamps out-of-range numbers', () => {
  const v1 = JSON.stringify({
    lang: 'vi',
    cameraLocked: 1,
    sfxVolume: 2.5,
    musicVolume: -0.4,
    uiScale: 125,
    savedServers: [
      { key: 's6', name: 'Origin', host: '127.0.0.1', port: 44406 },
      { key: '', name: 'Bad', host: '127.0.0.1', port: 44406 },
      { key: 'bad-port', name: 'BadPort', host: '127.0.0.1', port: 99999 },
    ],
  });

  const migrated = parseAndMigrateSettings(v1);
  assert.deepEqual(migrated, {
    version: SETTINGS_SCHEMA_VERSION,
    language: 'vi',
    cameraLocked: true,
    volume: 1,
    musicVolume: 0,
    hudScale: 1.25,
    savedServers: [{ key: 's6', name: 'Origin', host: '127.0.0.1', port: 44406 }],
  });
});

test('safeReadSettings and safeWriteSettings survive QuotaExceededError and SecurityError', () => {
  const throwingStorage = {
    getItem() { throw new Error('SecurityError'); },
    setItem() { throw new Error('QuotaExceededError'); },
  };
  assert.deepEqual(safeReadSettings(throwingStorage), DEFAULT_CLIENT_SETTINGS);
  assert.deepEqual(safeReadSettings(null), DEFAULT_CLIENT_SETTINGS);
  assert.equal(safeWriteSettings(throwingStorage, DEFAULT_CLIENT_SETTINGS), false);
  assert.equal(safeWriteSettings(undefined, DEFAULT_CLIENT_SETTINGS), false);

  const map = new Map();
  const okStorage = {
    getItem: (k) => (map.has(k) ? map.get(k) : null),
    setItem: (k, v) => { map.set(k, v); },
  };
  assert.equal(safeWriteSettings(okStorage, { ...DEFAULT_CLIENT_SETTINGS, language: 'vi' }), true);
  assert.equal(safeReadSettings(okStorage).language, 'vi');
});

test('subscribeCrossTabSettings syncs matching key events and unsubscribes cleanly', () => {
  const listeners = new Set();
  const target = {
    addEventListener(type, fn) { if (type === 'storage') listeners.add(fn); },
    removeEventListener(type, fn) { if (type === 'storage') listeners.delete(fn); },
    emit(event) { for (const fn of listeners) fn(event); },
  };

  const received = [];
  const unsubscribe = subscribeCrossTabSettings(target, (s) => received.push(s));

  target.emit({ key: 'unrelated.key', newValue: JSON.stringify({ language: 'vi' }) });
  assert.equal(received.length, 0);

  target.emit({ key: SETTINGS_STORAGE_KEY, newValue: JSON.stringify({ language: 'vi', hudScale: 1.1 }) });
  assert.equal(received.length, 1);
  assert.equal(received[0].language, 'vi');
  assert.equal(received[0].hudScale, 1.1);

  target.emit({ key: SETTINGS_STORAGE_KEY, newValue: '{corrupted' });
  assert.equal(received.length, 2);
  assert.deepEqual(received[1], DEFAULT_CLIENT_SETTINGS);

  unsubscribe();
  assert.equal(listeners.size, 0);
});
