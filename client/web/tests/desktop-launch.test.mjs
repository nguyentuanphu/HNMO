import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { resolveDesktopLaunchTarget } from '../public/js/desktopLaunch.js';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webDir = path.resolve(__dirname, '..');

const sampleInfo = {
  connectPort: 44406,
  seasons: [
    { id: 's6', name: 'Season 6.3', port: 44406, online: true },
    { id: 's9', name: 'Season 9', port: 44506, online: true },
  ],
};

test('resolveDesktopLaunchTarget selects requested valid season and its port', () => {
  assert.deepEqual(resolveDesktopLaunchTarget('?season=s9', sampleInfo), { season: 's9', port: 44506 });
  assert.deepEqual(resolveDesktopLaunchTarget('?from=launcher&season=S9', sampleInfo), { season: 's9', port: 44506 });
  assert.deepEqual(resolveDesktopLaunchTarget('?season=s6', sampleInfo), { season: 's6', port: 44406 });
  assert.deepEqual(resolveDesktopLaunchTarget('', sampleInfo), { season: 's6', port: 44406 });
  assert.deepEqual(resolveDesktopLaunchTarget('?season=s9', null), { season: 's9', port: 44406 });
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

test('account.html delegates desktop launch season/port resolution to accountPlay.js and desktopLaunch.js', () => {
  const html = fs.readFileSync(path.join(webDir, 'public', 'account.html'), 'utf8');
  const accountPlay = fs.readFileSync(path.join(webDir, 'public', 'js', 'accountPlay.js'), 'utf8');
  assert.match(html, /<script type="module" src="\/js\/accountPlay\.js"><\/script>/);
  assert.match(accountPlay, /import\s*\{\s*resolveDesktopLaunchTarget\s*\}\s*from\s*'\.\/desktopLaunch\.js'/);
  assert.match(accountPlay, /resolveDesktopLaunchTarget\(location\.search,\s*info\)/);
  assert.match(accountPlay, /'X-HNMO-Session':\s*'1'/);
  assert.match(accountPlay, /\/portal\/desktop-ticket/);
  assert.doesNotMatch(html, /const season = 's6';/);
});
