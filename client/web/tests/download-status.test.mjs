import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import {
  applyDownloadStatus,
  formatDownloadStatusNotice,
  initDownloadStatus,
  parseDownloadStatus,
} from '../public/js/downloadStatus.js';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webDir = path.resolve(__dirname, '..');

function makeElement(tagName, attrs = {}) {
  const attributes = new Map(Object.entries(attrs));
  const listeners = new Map();
  const classes = new Set();
  return {
    tagName: tagName.toUpperCase(),
    dataset: {},
    style: {},
    hidden: false,
    textContent: '',
    classList: {
      add: (c) => classes.add(c),
      remove: (c) => classes.delete(c),
      contains: (c) => classes.has(c),
    },
    getAttribute: (name) => (attributes.has(name) ? attributes.get(name) : null),
    setAttribute: (name, value) => attributes.set(name, String(value)),
    removeAttribute: (name) => attributes.delete(name),
    addEventListener: (type, fn) => {
      const list = listeners.get(type) ?? [];
      list.push(fn);
      listeners.set(type, list);
    },
    removeEventListener: (type, fn) => {
      const list = listeners.get(type) ?? [];
      listeners.set(type, list.filter((entry) => entry !== fn));
    },
    dispatchClick: (event) => {
      for (const fn of listeners.get('click') ?? []) fn(event);
    },
    closest: () => null,
  };
}

test('parseDownloadStatus fails open on malformed inputs and honors explicit toggles', () => {
  assert.deepEqual(parseDownloadStatus(null), {
    client: true,
    clientMacos: false,
    clientMacosComingSoon: false,
    clientMacosMessage: null,
    server: true,
    windows: true,
    macos: true,
    macosComingSoon: false,
    macosMessage: null,
    linux: true,
    autoUpdates: true,
  });

  const parsed = parseDownloadStatus({
    client: false,
    clientMacos: true,
    clientMacosComingSoon: false,
    server: true,
    windows: true,
    macos: true,
    macosComingSoon: true,
    macosMessage: 'macOS version coming soon',
    linux: false,
    autoUpdates: false,
  });
  assert.equal(parsed.client, false);
  assert.equal(parsed.clientMacos, false);
  assert.equal(parsed.macos, false);
  assert.equal(parsed.macosComingSoon, true);
  assert.equal(parsed.macosMessage, 'macOS version coming soon');
  assert.equal(parsed.linux, false);
  assert.equal(parsed.autoUpdates, false);

  const macClientReady = parseDownloadStatus({
    client: true,
    clientMacos: true,
    clientMacosComingSoon: false,
    macos: true,
    macosComingSoon: false,
  });
  assert.equal(macClientReady.clientMacos, true);
  assert.equal(macClientReady.clientMacosComingSoon, false);
});

test('formatDownloadStatusNotice formats EN and VI notices for paused client and macosComingSoon', () => {
  const macSoon = parseDownloadStatus({ client: true, macosComingSoon: true });
  assert.match(formatDownloadStatusNotice(macSoon, 'en').text, /macOS version coming soon/);
  assert.match(formatDownloadStatusNotice(macSoon, 'vi').text, /Phiên bản macOS sắp ra mắt/);

  const paused = parseDownloadStatus({ client: false, macosComingSoon: true });
  assert.match(formatDownloadStatusNotice(paused, 'en').text, /temporarily paused.*macOS version coming soon/);
  assert.match(formatDownloadStatusNotice(paused, 'vi').text, /tạm thời đang tạm dừng.*Phiên bản macOS sắp ra mắt/);

  const allOn = parseDownloadStatus({ client: true, clientMacos: true, clientMacosComingSoon: false, macosComingSoon: false });
  assert.equal(formatDownloadStatusNotice(allOn, 'en').text, '');

  const clientMacSoonOnly = parseDownloadStatus({ client: true, clientMacos: false, clientMacosComingSoon: true, macosComingSoon: false });
  assert.match(formatDownloadStatusNotice(clientMacSoonOnly, 'en').text, /macOS version coming soon/);
  assert.match(formatDownloadStatusNotice(clientMacSoonOnly, 'vi').text, /Phiên bản macOS sắp ra mắt/);
});

test('applyDownloadStatus disables paused client links and restores them when re-enabled', () => {
  const link = makeElement('a', { href: '/download/client' });
  const note = makeElement('p');
  note.hidden = true;
  const doc = {
    documentElement: { lang: 'en' },
    querySelectorAll: (sel) => (sel.includes('download-status-note') ? [note] : [link]),
  };

  applyDownloadStatus(doc, parseDownloadStatus({ client: false, macosComingSoon: true }));
  assert.equal(link.getAttribute('aria-disabled'), 'true');
  assert.equal(link.getAttribute('href'), null);
  assert.equal(link.classList.contains('is-disabled'), true);
  let prevented = false;
  link.dispatchClick({ preventDefault: () => { prevented = true; } });
  assert.equal(prevented, true);
  assert.equal(note.hidden, false);
  assert.match(note.textContent, /temporarily paused/);
  assert.match(note.textContent, /macOS version coming soon/);

  applyDownloadStatus(doc, parseDownloadStatus({ client: true, macosComingSoon: false }), 'vi');
  assert.equal(link.getAttribute('aria-disabled'), null);
  assert.equal(link.getAttribute('href'), '/download/client');
  assert.equal(link.classList.contains('is-disabled'), false);
  assert.equal(note.hidden, true);
  assert.equal(note.textContent, '');
});

test('initDownloadStatus fetches /api/download-status once and fails open silently on errors', async () => {
  const link = makeElement('a', { href: '/download/client' });
  const note = makeElement('p');
  note.hidden = true;
  const doc = {
    readyState: 'complete',
    documentElement: { lang: 'vi' },
    querySelector: () => note,
    querySelectorAll: (sel) => (sel.includes('download-status-note') ? [note] : [link]),
    addEventListener: () => {},
  };

  let calls = 0;
  initDownloadStatus(async () => {
    calls++;
    return {
      ok: true,
      json: async () => ({ client: true, macosComingSoon: true }),
    };
  }, doc);

  await new Promise((resolve) => setTimeout(resolve, 10));
  assert.equal(calls, 1);
  assert.equal(note.hidden, false);
  assert.match(note.textContent, /Phiên bản macOS sắp ra mắt/);
  assert.equal(link.getAttribute('href'), '/download/client');

  // Outage fails open silently without hiding/disabling the link.
  const okLink = makeElement('a', { href: '/download/client' });
  const emptyNote = makeElement('p');
  emptyNote.hidden = true;
  const outageDoc = {
    readyState: 'complete',
    documentElement: { lang: 'en' },
    querySelector: () => emptyNote,
    querySelectorAll: (sel) => (sel.includes('download-status-note') ? [emptyNote] : [okLink]),
    addEventListener: () => {},
  };
  initDownloadStatus(async () => { throw new Error('offline'); }, outageDoc);
  await new Promise((resolve) => setTimeout(resolve, 10));
  assert.equal(okLink.getAttribute('href'), '/download/client');
  assert.equal(emptyNote.hidden, true);
});

test('home.html and account.html include data-download-status-note and websiteShellEntry.js', () => {
  const home = fs.readFileSync(path.join(webDir, 'public/home.html'), 'utf8');
  const account = fs.readFileSync(path.join(webDir, 'public/account.html'), 'utf8');
  const entry = fs.readFileSync(path.join(webDir, 'src/websiteShellEntry.ts'), 'utf8');

  assert.match(home, /data-download-status-note/);
  assert.match(home, /\/js\/websiteShellEntry\.js/);
  assert.match(account, /data-download-status-note/);
  assert.match(account, /\/js\/websiteShellEntry\.js/);
  assert.match(entry, /initDownloadStatus/);
});
