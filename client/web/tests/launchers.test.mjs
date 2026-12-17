// Verification tests for unified Windows launcher, macOS .command, Linux scripts, and package-hnmo.sh.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const HNMO_DIR = path.resolve(__dirname, '../tools/hnmo');
const PACKAGE_SH = path.resolve(__dirname, '../tools/package-hnmo.sh');

test('single Windows Start HNMO.bat exists without duplicate window bat', () => {
  assert.equal(fs.existsSync(path.join(HNMO_DIR, 'Start HNMO.bat')), true);
  assert.equal(fs.existsSync(path.join(HNMO_DIR, 'Start HNMO (window).bat')), false);

  const bat = fs.readFileSync(path.join(HNMO_DIR, 'Start HNMO.bat'), 'utf8');
  assert.match(bat, /\/window/i);
  assert.match(bat, /--window/i);
  assert.match(bat, /HNMO_WINDOW/);
  assert.match(bat, /ConsoleWindow/);
  assert.match(bat, /start-hidden\.vbs/);
});

test('Start HNMO.bat takes off the downloaded-file mark once (never in save) and shows progress', () => {
  const bat = fs.readFileSync(path.join(HNMO_DIR, 'Start HNMO.bat'), 'utf8');
  assert.match(bat, /Zone\.Identifier/);
  assert.match(bat, /Unblock-File/);
  assert.match(bat, /'save'/, 'the save folder is left out of the unblock');
  assert.match(bat, /HNMO is starting/);
  const sh = fs.readFileSync(path.join(HNMO_DIR, 'start-hnmo.sh'), 'utf8');
  assert.match(sh, /HNMO is starting/);
});

test('macOS Start HNMO.command and Linux start/stop scripts exist and have valid bash syntax', () => {
  const macCmd = path.join(HNMO_DIR, 'Start HNMO.command');
  const startSh = path.join(HNMO_DIR, 'start-hnmo.sh');
  const stopSh = path.join(HNMO_DIR, 'stop-hnmo.sh');
  assert.equal(fs.existsSync(macCmd), true);
  assert.equal(fs.existsSync(startSh), true);
  assert.equal(fs.existsSync(stopSh), true);

  const macText = fs.readFileSync(macCmd, 'utf8');
  assert.match(macText, /start-hnmo\.sh/);
  assert.ok(!macText.includes('\r\n'), 'macOS .command file must use LF line endings');

  const stopText = fs.readFileSync(stopSh, 'utf8');
  assert.match(stopText, /\/api\/control\/shutdown/);
  assert.match(stopText, /pg_ctl stop/);

  const bash = process.platform === 'win32' ? 'C:\\Program Files\\Git\\bin\\bash.exe' : 'bash';
  if (fs.existsSync(bash) || process.platform !== 'win32') {
    for (const script of [macCmd, startSh, stopSh]) {
      execFileSync(bash, ['-n', script], { stdio: 'pipe' });
    }
  }
});

test('package-hnmo.sh ships Start HNMO.bat and Start HNMO.command cleanly', () => {
  const pkg = fs.readFileSync(PACKAGE_SH, 'utf8');
  assert.match(pkg, /Start HNMO\.bat/);
  assert.match(pkg, /Start HNMO\.command/);
  assert.doesNotMatch(pkg, /Start HNMO \(window\)\.bat/);
  assert.match(pkg, /chmod \+x .*Start HNMO\.command/);
});

test('hnmo-tray.ps1 supports full process-tree and child cleanup on Stop HNMO', () => {
  const tray = fs.readFileSync(path.join(HNMO_DIR, 'launcher/hnmo-tray.ps1'), 'utf8');
  assert.match(tray, /\/api\/control\/shutdown/);
  assert.match(tray, /taskkill\.exe/);
  assert.match(tray, /pg_ctl\.exe/);
  assert.match(tray, /server\.pid/);
});

test('first-run console shows a progress bar and ends with the address to open', () => {
  const bar = fs.readFileSync(path.resolve(__dirname, '../bridge/LaunchProgress.cs'), 'utf8');
  assert.match(bar, /static int Percent\(LaunchPhase phase, ServerMarker marker/);
  assert.match(bar, /is getting \(re-\)initialized/);
  const launcher = fs.readFileSync(path.resolve(__dirname, '../bridge/GameLauncher.cs'), 'utf8');
  assert.match(launcher, /Open \{controlUrl\} to finish the setup/);
  assert.match(launcher, /cmd\.exe/);
  assert.match(launcher, /explorer\.exe/);
  const bat = fs.readFileSync(path.join(HNMO_DIR, 'Start HNMO.bat'), 'utf8');
  assert.match(bat, /\d+%%\s+Preparing the HNMO files/);
  assert.match(bat, /percentage/);
  assert.match(fs.readFileSync(path.join(HNMO_DIR, 'start-hnmo.sh'), 'utf8'), /percentage/);
});

test('starting page: EN/VI strings, polling URL, redirect, and the launcher opens it early', () => {
  const page = fs.readFileSync(path.resolve(__dirname, '../public/starting.html'), 'utf8');
  assert.match(page, /<script type="module" src="\/js\/startingPage\.js"><\/script>/);
  const script = fs.readFileSync(path.resolve(__dirname, '../src/startingPage.ts'), 'utf8');
  assert.match(script, /\/starting\/progress/);
  assert.match(script, /window\.location\.replace\(safeNext\(info\.nextUrl\)\)/);
  for (const text of ['is starting', 'The first start can take several minutes', 'đang khởi động', 'Lần khởi động đầu có thể mất vài phút', 'Waiting for HNMO', 'Đang chờ HNMO']) {
    assert.ok(script.includes(text), text);
  }
  for (const key of ['preparing', 'creatingDatabase', 'startingDatabase', 'startingServer', 'waitingPorts', 'ready', 'failed']) {
    assert.ok((script.match(new RegExp(`\\b${key}:`, 'g')) ?? []).length >= 2, `phase ${key} in both languages`);
  }
  assert.doesNotMatch(script, /innerHTML/, 'server text is only ever set as text');
  assert.doesNotMatch(page, /innerHTML/, 'server text is only ever set as text');
  const launcher = fs.readFileSync(path.resolve(__dirname, '../bridge/GameLauncher.cs'), 'utf8');
  assert.match(launcher, /ApplicationStarted\.Register\(this\.OpenStartingPageOnce\)/);
  assert.match(launcher, /StartingPage\.PagePath/);
  const program = fs.readFileSync(path.resolve(__dirname, '../bridge/Program.cs'), 'utf8');
  assert.match(program, /StartingPage\.UseRedirect\(app, startingLauncher\)/);
  const bridgePage = fs.readFileSync(path.resolve(__dirname, '../bridge/StartingPage.cs'), 'utf8');
  assert.match(bridgePage, /\/starting\/progress/);
  assert.match(bridgePage, /HasHostToken/);
});

test('U4: starting page formats configured host name as HNMO — {realm} is starting and keeps Powered by HNMO credit + control disclaimer', () => {
  const startingHtml = fs.readFileSync(path.resolve(__dirname, '../public/starting.html'), 'utf8');
  assert.match(startingHtml, /Powered by HNMO, developed by HenryN/);

  // Test tracked TypeScript source directly so CI works without pre-building gitignored public/js/*.js.
  const startingSource = fs.readFileSync(path.resolve(__dirname, '../src/startingPage.ts'), 'utf8');
  assert.match(startingSource, /HNMO — /);

  const controlHtml = fs.readFileSync(path.resolve(__dirname, '../public/control.html'), 'utf8');
  assert.match(controlHtml, /Powered by HNMO, developed by HenryN/);
  const footerStart = controlHtml.indexOf('<footer');
  assert.ok(footerStart >= 0, 'control.html must render footer');
  const footerSlice = controlHtml.slice(footerStart);
  assert.match(footerSlice, /Powered by HNMO, developed by HenryN/);
  assert.match(footerSlice, /HNMO Developments/);

  const recoveryHtml = fs.readFileSync(path.resolve(__dirname, '../public/control-recovery.html'), 'utf8');
  assert.match(recoveryHtml, /Powered by HNMO, developed by HenryN/);

  const themeEntry = fs.readFileSync(path.resolve(__dirname, '../src/websiteThemeEntry.ts'), 'utf8');
  assert.match(themeEntry, /Powered by HNMO, developed by HenryN/);
  assert.doesNotMatch(themeEntry, /made by HenryN/);

  const resx = fs.readFileSync(path.resolve(__dirname, '../../../server/src/Web/AdminPanel/Properties/Resources.resx'), 'utf8');
  assert.match(resx, /Powered by HNMO, developed by HenryN/);
  assert.doesNotMatch(resx, /made by HenryN/);
});
