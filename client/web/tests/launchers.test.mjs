// Verification tests for unified Windows launcher, macOS .command, Linux scripts, and package-hnmo.sh.
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFile, execFileSync, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';

const execFileAsync = promisify(execFile);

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

function runStopHnmoScenario({
  curlMode,
  httpStatus = '200',
  httpBody = '{"ok":true}',
  pgCtlExitCode = 0,
  pgCtlDeletesPostmaster = true,
  dbSubdir = 'database',
  createDatabasePid = false,
  realmPidFiles = ['server.pid'],
  keepProcessAliveAfterKill = false,
  exitAliveAfterPolls = null,
  pidCommands = {},
}) {
  const bash = process.platform === 'win32' ? 'C:\\Program Files\\Git\\bin\\bash.exe' : 'bash';
  if (process.platform === 'win32' && !fs.existsSync(bash)) {
    return null;
  }

  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-stop-cli-'));
  try {
    const fakeBin = path.join(root, 'fake-bin');
    const saveDir = path.join(root, 'save');
    const dbDir = path.join(saveDir, dbSubdir);
    const pgBin = path.join(root, 'postgres', 'bin');
    fs.mkdirSync(fakeBin, { recursive: true });
    fs.mkdirSync(dbDir, { recursive: true });
    fs.mkdirSync(pgBin, { recursive: true });

    const scriptSrc = fs.readFileSync(path.join(HNMO_DIR, 'stop-hnmo.sh'), 'utf8').replace(/\r\n/g, '\n');
    const scriptDest = path.join(root, 'stop-hnmo.sh');
    fs.writeFileSync(scriptDest, scriptSrc, 'utf8');
    fs.chmodSync(scriptDest, 0o755);

    fs.writeFileSync(path.join(saveDir, 'hnmo-settings.json'), '{"WebPort":59999}\n', 'utf8');
    fs.writeFileSync(path.join(saveDir, 'host-setup.token'), 'test-token\n', 'utf8');
    fs.writeFileSync(path.join(saveDir, 'hnmo.pid'), '41001\n', 'utf8');
    let nextPid = 41002;
    for (const rel of realmPidFiles) {
      fs.writeFileSync(path.join(saveDir, rel), `${nextPid++}\n`, 'utf8');
    }
    if (createDatabasePid) {
      fs.writeFileSync(path.join(dbDir, 'postmaster.pid'), '41999\n', 'utf8');
    }

    const logFile = path.join(root, 'calls.log');
    const pollFile = path.join(root, 'poll.count');
    const killedFile = path.join(root, 'killed.pids');

    const curlScript = `#!/usr/bin/env bash
out=""
has_fail_flag=0
while [ $# -gt 0 ]; do
  case "$1" in
    -o) out="$2"; shift 2 ;;
    -f|-fsS|-fs|-fS) has_fail_flag=1; shift ;;
    -*)
      if [ "$1" = "--max-time" ] || [ "$1" = "-w" ] || [ "$1" = "-X" ] || [ "$1" = "-H" ] || [ "$1" = "--noproxy" ]; then
        shift 2
      else
        shift
      fi
      ;;
    *) shift ;;
  esac
done
printf 'curl mode=%s fail_flag=%s\\n' '${curlMode}' "$has_fail_flag" >> "${logFile.replace(/\\/g, '/')}"
case "${curlMode}" in
  409)
    [ -n "$out" ] && printf '%s' '${httpBody.replace(/'/g, "'\\''")}' > "$out"
    printf '409'
    exit 0
    ;;
  403)
    [ -n "$out" ] && printf '%s' '${httpBody.replace(/'/g, "'\\''")}' > "$out"
    printf '403'
    exit 0
    ;;
  timeout)
    [ -n "$out" ] && : > "$out"
    printf '000'
    exit 28
    ;;
  down)
    [ -n "$out" ] && : > "$out"
    printf '000'
    exit 7
    ;;
  ok)
    [ -n "$out" ] && printf '%s' '${httpBody.replace(/'/g, "'\\''")}' > "$out"
    printf '${httpStatus}'
    exit 0
    ;;
esac
`;
    const curlPath = path.join(fakeBin, 'curl');
    fs.writeFileSync(curlPath, curlScript, 'utf8');
    fs.chmodSync(curlPath, 0o755);

    const pgCtlScript = `#!/usr/bin/env bash
printf 'pg_ctl %s\\n' "$*" >> "${logFile.replace(/\\/g, '/')}"
if [ "${pgCtlExitCode}" -eq 0 ] && [ "${pgCtlDeletesPostmaster ? 1 : 0}" -eq 1 ]; then
  rm -f "${dbDir.replace(/\\/g, '/')}/postmaster.pid"
fi
if [ "${pgCtlExitCode}" -ne 0 ]; then
  echo "pg_ctl: could not stop server" >&2
fi
exit ${pgCtlExitCode}
`;
    const pgCtlPath = path.join(pgBin, 'pg_ctl');
    fs.writeFileSync(pgCtlPath, pgCtlScript, 'utf8');
    fs.chmodSync(pgCtlPath, 0o755);

    const pidCases = Object.entries(pidCommands)
      .map(([pid, cmd]) => `    ${pid}) printf '%s\\n' '${cmd.replace(/'/g, "'\\''")}' ;;`)
      .join('\n');
    const psScript = `#!/usr/bin/env bash
pid=""
while [ $# -gt 0 ]; do
  case "$1" in
    -p) pid="$2"; shift 2 ;;
    *) shift ;;
  esac
done
case "$pid" in
${pidCases}
  *) printf '%s/web/HNMO.dll\\n' '${root.replace(/\\/g, '/')}' ;;
esac
exit 0
`;
    const psPath = path.join(fakeBin, 'ps');
    fs.writeFileSync(psPath, psScript, 'utf8');
    fs.chmodSync(psPath, 0o755);

    const sleepScript = `#!/usr/bin/env bash
exit 0
`;
    const sleepPath = path.join(fakeBin, 'sleep');
    fs.writeFileSync(sleepPath, sleepScript, 'utf8');
    fs.chmodSync(sleepPath, 0o755);

    // Override bash's kill builtin and prepend fake-bin inside BASH_ENV (after MSYS2 profile PATH setup).
    const toPosix = (p) => {
      const normalized = p.replace(/\\/g, '/');
      return process.platform === 'win32' && /^[A-Za-z]:/.test(normalized)
        ? `/${normalized[0].toLowerCase()}${normalized.slice(2)}`
        : normalized;
    };
    const fakeBinPosix = toPosix(fakeBin);
    const bashEnvPath = path.join(root, 'kill-env.sh');
    const bashEnvScript = `export PATH="${fakeBinPosix}:$PATH"
kill() {
  local sig="-TERM"
  if [ "\${1:-}" = "-0" ] || [ "\${1:-}" = "-TERM" ] || [ "\${1:-}" = "-KILL" ] || [ "\${1:-}" = "-9" ] || [ "\${1:-}" = "-15" ]; then
    sig="$1"
    shift
  fi
  local pid="\${1:-}"
  printf 'kill %s %s\\n' "$sig" "$pid" >> "${logFile.replace(/\\/g, '/')}"
  if [ "$sig" = "-0" ]; then
    if [ -n "${exitAliveAfterPolls === null ? '' : exitAliveAfterPolls}" ]; then
      local c=0
      if [ -f "${pollFile.replace(/\\/g, '/')}" ]; then c="$(cat "${pollFile.replace(/\\/g, '/')}")"; fi
      c=$((c + 1))
      printf '%s' "$c" > "${pollFile.replace(/\\/g, '/')}"
      if [ "$c" -gt ${exitAliveAfterPolls === null ? 999 : exitAliveAfterPolls} ]; then
        return 1
      fi
      return 0
    fi
    if [ "${keepProcessAliveAfterKill ? 1 : 0}" -eq 1 ]; then
      return 0
    fi
    if [ -f "${killedFile.replace(/\\/g, '/')}" ] && grep -qx "$pid" "${killedFile.replace(/\\/g, '/')}"; then
      return 1
    fi
    return 0
  fi
  if [ "${keepProcessAliveAfterKill ? 1 : 0}" -eq 1 ]; then
    return 1
  fi
  printf '%s\\n' "$pid" >> "${killedFile.replace(/\\/g, '/')}"
  return 0
}
`;
    fs.writeFileSync(bashEnvPath, bashEnvScript, 'utf8');

    const childEnv = {
      ...process.env,
      PATH: `${fakeBin}${path.delimiter}${process.env.PATH ?? process.env.Path ?? ''}`,
      BASH_ENV: bashEnvPath,
      HNMO_STOP_WAIT_ATTEMPTS: '3',
      HNMO_STOP_TERM_ATTEMPTS: '2',
      HNMO_STOP_POLL_INTERVAL: '0.01',
    };
    delete childEnv.Path;

    const res = spawnSync(bash, [scriptDest], {
      cwd: root,
      encoding: 'utf8',
      env: childEnv,
      timeout: 15000,
    });

    const pidState = {};
    for (const rel of ['hnmo.pid', ...realmPidFiles]) {
      pidState[rel] = fs.existsSync(path.join(saveDir, rel));
    }

    return {
      status: res.status ?? -1,
      stdout: res.stdout ?? '',
      stderr: res.stderr ?? '',
      output: `${res.stdout ?? ''}\n${res.stderr ?? ''}`,
      calls: fs.existsSync(logFile) ? fs.readFileSync(logFile, 'utf8') : '',
      hnmoPidExists: fs.existsSync(path.join(saveDir, 'hnmo.pid')),
      serverPidExists: fs.existsSync(path.join(saveDir, 'server.pid')),
      postmasterPidExists: fs.existsSync(path.join(dbDir, 'postmaster.pid')),
      pidState,
    };
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
}

test('stop-hnmo.sh surfaces HTTP 409 failure, skips force kill, preserves PID files, exits non-zero', () => {
  const result = runStopHnmoScenario({
    curlMode: '409',
    httpBody: '{"ok":false,"summaryEn":"Season 6.3 failed to save players."}',
  });
  if (!result) return;

  assert.notEqual(result.status, 0, `Expected non-zero exit on HTTP 409. Output:\n${result.output}`);
  assert.doesNotMatch(result.output, /HNMO has stopped/i);
  assert.match(result.output, /409/);
  assert.match(result.output, /Season 6\.3 failed to save players/);
  assert.equal(result.hnmoPidExists, true, 'save/hnmo.pid must be preserved on HTTP 409 shutdown failure');
  assert.equal(result.serverPidExists, true, 'save/server.pid must be preserved on HTTP 409 shutdown failure');
  assert.doesNotMatch(result.calls, /kill -(TERM|KILL)/, 'HTTP 409 must not fall through to TERM/KILL');
});

test('stop-hnmo.sh treats curl timeout (28) as still stopping, preserves PID files and exits non-zero when stalled', () => {
  const result = runStopHnmoScenario({
    curlMode: 'timeout',
    keepProcessAliveAfterKill: true,
    createDatabasePid: true,
    pgCtlExitCode: 0,
  });
  if (!result) return;

  assert.notEqual(result.status, 0, `Expected non-zero exit when timeout shutdown remains stalled. Output:\n${result.output}`);
  assert.doesNotMatch(result.output, /HNMO has stopped/i);
  assert.match(result.output, /still stopping|timed out/i);
  assert.equal(result.hnmoPidExists, true, 'save/hnmo.pid must stay preserved while process remains alive');
  assert.equal(result.serverPidExists, true, 'save/server.pid must stay preserved while process remains alive');
  const pollsBeforeTerm = result.calls.split('kill -TERM')[0];
  assert.ok((pollsBeforeTerm.match(/kill -0 /g) ?? []).length >= 2, `Expected wait/re-check before fallback TERM. Calls:\n${result.calls}`);
});

test('stop-hnmo.sh treats curl timeout (28) that finishes during wait as clean stop without KILL', () => {
  const result = runStopHnmoScenario({
    curlMode: 'timeout',
    exitAliveAfterPolls: 2,
  });
  if (!result) return;

  assert.equal(result.status, 0, `Expected clean exit when shutdown finishes during wait. Output:\n${result.output}`);
  assert.match(result.output, /HNMO has stopped/i);
  assert.equal(result.hnmoPidExists, false);
  assert.equal(result.serverPidExists, false);
  assert.doesNotMatch(result.calls, /kill -KILL/);
});

test('stop-hnmo.sh fails non-zero and preserves PID files when fallback pg_ctl stop fails (rc != 0)', () => {
  const result = runStopHnmoScenario({
    curlMode: 'down',
    createDatabasePid: true,
    pgCtlExitCode: 3,
    pgCtlDeletesPostmaster: false,
  });
  if (!result) return;

  assert.notEqual(result.status, 0, `Expected non-zero exit when pg_ctl stop fails. Output:\n${result.output}`);
  assert.doesNotMatch(result.output, /HNMO has stopped/i);
  assert.match(result.output, /pg_ctl/i);
  assert.equal(result.hnmoPidExists, true, 'save/hnmo.pid must be preserved when pg_ctl stop fails');
  assert.equal(result.postmasterPidExists, true, 'postmaster.pid must remain preserved when pg_ctl stop fails');
});

test('stop-hnmo.sh uses save/database, stops all server-{season}.pid realms, surfaces 403 summaryEn, and skips reused unrelated PIDs', () => {
  // Missing realms (server-s6, server-s9, server-arena, server-classic) + save/database + HTTP 403 summaryEn
  const realmsResult = runStopHnmoScenario({
    curlMode: '403',
    httpBody: '{"ok":false,"summaryEn":"Invalid host token provided (HTTP 403)."}',
    dbSubdir: 'database',
    createDatabasePid: true,
    realmPidFiles: ['server.pid', 'server-s6.pid', 'server-s9.pid', 'server-arena.pid', 'server-classic.pid'],
  });
  if (realmsResult) {
    assert.equal(realmsResult.status, 0, `Expected local fallback after HTTP 403 to stop owned realms & database. Output:\n${realmsResult.output}`);
    assert.match(realmsResult.output, /403/);
    assert.match(realmsResult.output, /Invalid host token provided/);
    assert.match(realmsResult.calls, /pg_ctl stop -D save\/database/);
    for (const killedPid of ['41001', '41002', '41003', '41004', '41005', '41006']) {
      assert.match(realmsResult.calls, new RegExp(`kill -TERM ${killedPid}`), `Expected realm/launcher PID ${killedPid} to be stopped`);
    }
    assert.equal(realmsResult.postmasterPidExists, false);
  }

  // PID reuse check: PID belonging to an unrelated process must NEVER be killed
  const reusedResult = runStopHnmoScenario({
    curlMode: 'down',
    realmPidFiles: ['server.pid', 'server-classic.pid'],
    pidCommands: { 41003: '/usr/sbin/nginx -g daemon off;' },
  });
  if (reusedResult) {
    assert.equal(reusedResult.status, 0, reusedResult.output);
    assert.doesNotMatch(reusedResult.calls, /kill -(TERM|KILL) 41003/, 'Unrelated reused PID must not receive TERM or KILL');
    assert.match(reusedResult.calls, /kill -TERM 41002/, 'Owned HNMO server PID should still be stopped');
    assert.equal(reusedResult.pidState['server-classic.pid'], false, 'Stale reused-PID file should be cleared');
  }
});

test('Windows stop scripts (smoke-windows-package.ps1 and hnmo-tray.ps1) enforce shutdown outcome checks', () => {
  const smokeWin = fs.readFileSync(path.join(HNMO_DIR, 'smoke-windows-package.ps1'), 'utf8');
  assert.doesNotMatch(smokeWin, /\/api\/control\/shutdown[^\r\n]*\|\s*Out-Null/);
  assert.match(smokeWin, /databaseStopped/);
  assert.match(smokeWin, /realmsSaved/);

  const trayPs1 = fs.readFileSync(path.join(HNMO_DIR, 'launcher/hnmo-tray.ps1'), 'utf8');
  assert.doesNotMatch(trayPs1, /-TimeoutSec\s+6\b/, 'hnmo-tray.ps1 must wait long enough for graceful shutdown instead of 6s timeout');
  assert.match(trayPs1, /server-classic\.pid/, 'hnmo-tray.ps1 must include Classic realm PID');
  assert.match(trayPs1, /LASTEXITCODE/, 'hnmo-tray.ps1 must check pg_ctl exit code instead of ignoring failures');
});

test('hnmo-tray.ps1 Stop-HnmoTree live tests: honors HTTP 409 without taskkill, stops server-classic.pid, surfaces pg_ctl failures', async () => {
  if (process.platform !== 'win32') return;
  const csc = 'C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\csc.exe';
  if (!fs.existsSync(csc)) return;

  const trayPath = path.join(HNMO_DIR, 'launcher/hnmo-tray.ps1');
  const traySource = fs.readFileSync(trayPath, 'utf8');
  assert.match(traySource, /SkipUiLoop/, 'hnmo-tray.ps1 must support -SkipUiLoop for headless Stop-HnmoTree verification');

  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-tray-test-'));
  const server = http.createServer((req, res) => {
    const body = Buffer.from('{"ok":false,"summaryEn":"Season 6.3 failed to save."}');
    res.writeHead(409, { 'Content-Type': 'application/json', 'Content-Length': body.length });
    res.end(body);
  });
  await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
  const address = server.address();
  const port409 = typeof address === 'object' && address ? address.port : 0;

  try {
    const pgBin = path.join(tmpDir, 'postgres', 'bin');
    fs.mkdirSync(pgBin, { recursive: true });
    const stubCs = path.join(tmpDir, 'pg_ctl.cs');
    const stubExe = path.join(pgBin, 'pg_ctl.exe');
    fs.writeFileSync(
      stubCs,
      'using System; class P { static int Main(string[] a) { Console.Error.WriteLine("pg_ctl: simulated stop failure"); return 3; } }',
      'utf8',
    );
    execFileSync(csc, ['/nologo', `/out:${stubExe}`, stubCs], { stdio: 'pipe' });

    const scriptFile = path.join(tmpDir, 'run-tray-test.ps1');
    const psScript = `$ErrorActionPreference = 'Stop'
$env:HNMO_TRAY_HEADLESS = '1'
$rootDir = '${tmpDir.replace(/'/g, "''")}'
$trayScript = '${trayPath.replace(/'/g, "''")}'
. $trayScript -SkipUiLoop
$script:root = $rootDir

# Scenario A: HTTP 409 aborts honestly without taskkill or killing server-classic.pid
$saveDir = Join-Path $rootDir 'save'
New-Item -ItemType Directory -Force -Path (Join-Path $saveDir 'database') | Out-Null
[System.IO.File]::WriteAllText((Join-Path $saveDir 'host-setup.token'), 'tok-409')

$launcherProc = Start-Process powershell.exe -ArgumentList '-NoProfile','-Command','Start-Sleep -Seconds 20' -WindowStyle Hidden -PassThru
$classicProc = Start-Process powershell.exe -ArgumentList '-NoProfile','-Command','Start-Sleep -Seconds 20' -WindowStyle Hidden -PassThru
[System.IO.File]::WriteAllText((Join-Path $saveDir 'server-classic.pid'), "$($classicProc.Id) 1")
try {
  $res409 = Stop-HnmoTree $launcherProc ${port409}
  $launcherProc.Refresh(); $classicProc.Refresh()
  if ($launcherProc.HasExited) { throw 'HTTP 409 must NOT taskkill launcher mid-save' }
  if ($classicProc.HasExited) { throw 'HTTP 409 must NOT force-stop server-classic.pid mid-save' }
  if ($res409.Ok -ne $false -or $res409.HttpStatus -ne 409) { throw "Expected Ok=false, HttpStatus=409; got $($res409 | ConvertTo-Json -Compress)" }
  if ($res409.Message -notmatch 'Season 6\\.3 failed to save') { throw "Expected 409 message in result; got $($res409.Message)" }
} finally {
  if (-not $launcherProc.HasExited) { Stop-Process -Id $launcherProc.Id -Force -ErrorAction SilentlyContinue }
  if (-not $classicProc.HasExited) { Stop-Process -Id $classicProc.Id -Force -ErrorAction SilentlyContinue }
}

# Scenario B: fallback stops server-classic.pid and propagates pg_ctl exit code 3 (does not swallow)
$classic2 = Start-Process powershell.exe -ArgumentList '-NoProfile','-Command','Start-Sleep -Seconds 20' -WindowStyle Hidden -PassThru
$launcher2 = Start-Process powershell.exe -ArgumentList '-NoProfile','-Command','Start-Sleep -Seconds 20' -WindowStyle Hidden -PassThru
[System.IO.File]::WriteAllText((Join-Path $saveDir 'server-classic.pid'), "$($classic2.Id) 1")
[System.IO.File]::WriteAllText((Join-Path $saveDir 'database\\postmaster.pid'), "999999")
try {
  $tcpDead = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
  $tcpDead.Start(); $deadPort = $tcpDead.LocalEndpoint.Port; $tcpDead.Stop()
  $resPg = Stop-HnmoTree $launcher2 $deadPort
  $classic2.Refresh()
  if (-not $classic2.HasExited) { throw 'Fallback Stop-HnmoTree must stop server-classic.pid process' }
  if (-not (Test-Path (Join-Path $saveDir 'database\\postmaster.pid'))) { throw 'postmaster.pid must be preserved when pg_ctl fails' }
  if ($resPg.Ok -ne $false -or ($resPg.Message -notmatch 'pg_ctl')) { throw "Expected Ok=false with pg_ctl error; got $($resPg | ConvertTo-Json -Compress)" }
} finally {
  if (-not $launcher2.HasExited) { Stop-Process -Id $launcher2.Id -Force -ErrorAction SilentlyContinue }
  if (-not $classic2.HasExited) { Stop-Process -Id $classic2.Id -Force -ErrorAction SilentlyContinue }
}
`;
    fs.writeFileSync(scriptFile, psScript, 'utf8');
    await execFileAsync('powershell.exe', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', scriptFile], {
      encoding: 'utf8',
      timeout: 20000,
    });
  } finally {
    server.close();
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});
