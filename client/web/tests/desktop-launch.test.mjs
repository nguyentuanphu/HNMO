import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { resolveDesktopLaunchTarget, buildClientDownloadHref, applyDesktopDownloadLinks } from '../public/js/desktopLaunch.js';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webDir = path.resolve(__dirname, '..');

const sampleInfo = {
  connectPort: 44406,
  seasons: [
    { id: 's6', name: 'Season 6.3', port: 44406, online: true },
    { id: 's9', name: 'Season 9', port: 44506, online: true },
    { id: 'classic', name: 'Classic 0.97d', port: 44706, online: true },
  ],
};

test('resolveDesktopLaunchTarget selects requested valid season and its port', () => {
  assert.deepEqual(resolveDesktopLaunchTarget('?season=s9', sampleInfo), { season: 's9', port: 44506 });
  assert.deepEqual(resolveDesktopLaunchTarget('?from=launcher&season=S9', sampleInfo), { season: 's9', port: 44506 });
  assert.deepEqual(resolveDesktopLaunchTarget('?season=classic', sampleInfo), { season: 'classic', port: 44706 });
  assert.deepEqual(resolveDesktopLaunchTarget('?season=classic', null), { season: 'classic', port: 44406 });
  assert.deepEqual(resolveDesktopLaunchTarget('?season=s6', sampleInfo), { season: 's6', port: 44406 });
  assert.deepEqual(resolveDesktopLaunchTarget('', sampleInfo), { season: 's6', port: 44406 });
  assert.deepEqual(resolveDesktopLaunchTarget('?season=s9', null), { season: 's9', port: 44406 });
  assert.deepEqual(resolveDesktopLaunchTarget('?season=arena', null), { season: 'arena', port: 44406 });
  assert.deepEqual(resolveDesktopLaunchTarget('?season=classic', null), { season: 'classic', port: 44406 });
});

test('resolveDesktopLaunchTarget fails closed to s6 on invalid or unknown season and invalid ports', () => {
  for (const query of ['?season=', '?season=unknown', '?season=//evil.com', '?season=s9;alert(1)', '?season=../s9', '?season=s99']) {
    assert.deepEqual(resolveDesktopLaunchTarget(query, sampleInfo), { season: 's6', port: 44406 });
    assert.deepEqual(resolveDesktopLaunchTarget(query, null), { season: 's6', port: 44406 });
  }

  assert.deepEqual(
    resolveDesktopLaunchTarget('?season=s9', { connectPort: 55536, seasons: [{ id: 's9', port: 99999 }] }),
    { season: 's9', port: 55536 },
  );
  assert.deepEqual(
    resolveDesktopLaunchTarget('?season=s9', { connectPort: -1, seasons: [{ id: 's9', port: '44506' }] }),
    { season: 's9', port: 44406 },
  );
});

test('resolveDesktopLaunchTarget selects S9 when S6 is absent or offline in seasons list', () => {
  const s9OnlyInfo = {
    connectPort: 44506,
    seasons: [{ id: 's9', name: 'Season 9', port: 44506, online: true }],
  };
  assert.deepEqual(resolveDesktopLaunchTarget('', s9OnlyInfo), { season: 's9', port: 44506 });
  assert.deepEqual(resolveDesktopLaunchTarget('?season=s6', s9OnlyInfo), { season: 's9', port: 44506 });

  const s6OfflineInfo = {
    connectPort: 44406,
    seasons: [
      { id: 's6', name: 'Season 6.3', port: 44406, online: false },
      { id: 's9', name: 'Season 9', port: 44506, online: true },
    ],
  };
  assert.deepEqual(resolveDesktopLaunchTarget('', s6OfflineInfo), { season: 's9', port: 44506 });
  assert.deepEqual(resolveDesktopLaunchTarget('?season=s9', s6OfflineInfo), { season: 's9', port: 44506 });
});

test('buildClientDownloadHref and applyDesktopDownloadLinks rewrite download links with active season', () => {
  assert.equal(buildClientDownloadHref('?season=s9', sampleInfo), '/download/client?season=s9');
  assert.equal(buildClientDownloadHref('?season=arena', null), '/download/client?season=arena');
  assert.equal(buildClientDownloadHref('?season=classic', null), '/download/client?season=classic');
  assert.equal(buildClientDownloadHref('?season=evil', sampleInfo), '/download/client?season=s6');

  const attrs = new Map();
  const makeLink = (key) => ({ setAttribute: (name, value) => attrs.set(`${key}:${name}`, value) });
  const fakeDoc = {
    getElementById: (id) => (id === 'downloadDesktopLink' ? makeLink('primary') : null),
    querySelector: (sel) => (sel === '#desktopFallbackNotice a' ? makeLink('fallback') : null),
  };

  const { season } = resolveDesktopLaunchTarget('?season=s9', sampleInfo);
  const rewritten = applyDesktopDownloadLinks(fakeDoc, season);
  assert.equal(rewritten, '/download/client?season=s9');
  assert.equal(attrs.get('primary:href'), '/download/client?season=s9');
  assert.equal(attrs.get('fallback:href'), '/download/client?season=s9');
});

test('account.html renders desktop season selector and delegates desktop launch to accountPlay.js and desktopLaunch.js', () => {
  const html = fs.readFileSync(path.join(webDir, 'public', 'account.html'), 'utf8');
  const accountPlay = fs.readFileSync(path.join(webDir, 'public', 'js', 'accountPlay.js'), 'utf8');
  const accountPage = fs.readFileSync(path.join(webDir, 'src', 'accountPage.ts'), 'utf8');
  assert.match(html, /id="desktopSeasonSelect"/);
  assert.match(accountPage, /import\(['"]\.\/accountPlay\.js['"]\)/);
  assert.match(html, /<a id="downloadDesktopLink" href="\/download\/client"/);
  assert.doesNotMatch(html, /hnmo\.au\/downloads\/#players/);
  assert.match(accountPlay, /import\s*\{\s*resolveDesktopLaunchTarget\s*\}\s*from\s*'\.\/desktopLaunch\.js'/);
  assert.match(accountPlay, /resolveDesktopLaunchTarget\(location\.search,\s*info\)/);
  assert.match(accountPlay, /desktopSeasonSelect/);
  assert.match(accountPlay, /applyDesktopDownloadLinks\(document,\s*season\)/);
  assert.match(accountPlay, /'X-HNMO-Session':\s*'1'/);
  assert.match(accountPlay, /\/portal\/desktop-ticket/);
  assert.match(accountPlay, /new URLSearchParams\(location\.search\)\.get\('season'\)/);
  assert.doesNotMatch(html, /const season = 's6';/);
});

test('resolveDesktopLaunchTarget selects classic solo target 44706 and account.html propagates ?season to download link', () => {
  const classicSoloInfo = {
    connectPort: 44706,
    seasons: [{ id: 'classic', name: 'Classic 0.97d', badge: '0.97d', port: 44706, online: true }],
  };
  assert.deepEqual(resolveDesktopLaunchTarget('', classicSoloInfo), { season: 'classic', port: 44706 });
  assert.deepEqual(resolveDesktopLaunchTarget('?season=s6', classicSoloInfo), { season: 'classic', port: 44706 });
  assert.deepEqual(resolveDesktopLaunchTarget('?season=classic', classicSoloInfo), { season: 'classic', port: 44706 });

  const html = fs.readFileSync(path.join(webDir, 'public', 'account.html'), 'utf8');
  assert.match(html, /downloadDesktopLink.*\/download\/client|\/download\/client\?season=/);
});
