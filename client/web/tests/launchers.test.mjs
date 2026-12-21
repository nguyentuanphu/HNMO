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

function resolveBashExecutable() {
  if (process.platform !== 'win32') return 'bash';
  return path.join(process.env.ProgramFiles || process.env['ProgramFiles(x86)'] || '', 'Git', 'bin', 'bash.exe');
}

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
  assert.match(script, /let pendingHostToken = claimHostFromHash\(\);/);
  assert.match(script, /let target = safeNext\(info\.nextUrl\);/);
  assert.match(
    script,
    /if \(info\.firstRun && isAllowedLoopbackAdminUrl\(target\) && target\.endsWith\('\/create-host-account'\) && pendingHostToken\) \{\s*target = `\$\{target\}#host=\$\{pendingHostToken\}`;\s*pendingHostToken = null;\s*\}/,
  );
  assert.match(script, /window\.location\.replace\(target\);/);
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

  assert.equal(fs.existsSync(path.resolve(__dirname, '../public/control.html')), false);
  const createHostRazor = fs.readFileSync(path.resolve(__dirname, '../../../server/src/Web/AdminPanel/Pages/CreateHostAccount.razor'), 'utf8');
  assert.match(createHostRazor, /HNMO Developments/);
  assert.match(createHostRazor, /LoginLayout/);

  const recoveryHtml = fs.readFileSync(path.resolve(__dirname, '../public/control-recovery.html'), 'utf8');
  assert.match(recoveryHtml, /Powered by HNMO, developed by HenryN/);

  const retiredCredit = new RegExp('made ' + 'by HenryN');
  const themeEntry = fs.readFileSync(path.resolve(__dirname, '../src/websiteThemeEntry.ts'), 'utf8');
  assert.match(themeEntry, /Powered by HNMO, developed by HenryN/);
  assert.doesNotMatch(themeEntry, retiredCredit);

  const resx = fs.readFileSync(path.resolve(__dirname, '../../../server/src/Web/AdminPanel/Properties/Resources.resx'), 'utf8');
  assert.match(resx, /Powered by HNMO, developed by HenryN/);
  assert.doesNotMatch(resx, retiredCredit);
});

function runStopHnmoScenario({
  curlMode,
  httpStatus = '200',
  httpBody = '{"ok":true}',
  statusHttp = '200',
  statusBody = '{"gameServer":{"running":false},"database":{"running":false}}',
  statusCurlExit = 0,
  extraArgs = [],
  waitSeconds = '1',
  pgCtlExitCode = 0,
  pgCtlDeletesPostmaster = true,
  dbSubdir = 'database',
  createDatabasePid = false,
  realmPidFiles = ['server.pid'],
  keepProcessAliveAfterKill = false,
  exitAliveAfterPolls = null,
  pidCommands = {},
  deadPids = [],
  psExitCode = 0,
  omitFastTestWaitAttempts = false,
}) {
  const bash = resolveBashExecutable();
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
url=""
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
    *) url="$1"; shift ;;
  esac
done
case "$url" in
  */api/control/status*)
    printf 'curl GET /api/control/status\\n' >> "${logFile.replace(/\\/g, '/')}"
    if [ ${statusCurlExit} -ne 0 ]; then
      [ -n "$out" ] && : > "$out"
      printf '000'
      exit ${statusCurlExit}
    fi
    [ -n "$out" ] && printf '%s' '${statusBody.replace(/'/g, "'\\''")}' > "$out"
    printf '${statusHttp}'
    exit 0
    ;;
esac
printf 'curl POST /api/control/shutdown mode=%s fail_flag=%s\\n' '${curlMode}' "$has_fail_flag" >> "${logFile.replace(/\\/g, '/')}"
case "${curlMode}" in
  409)
    [ -n "$out" ] && printf '%s' '${httpBody.replace(/'/g, "'\\''")}' > "$out"
    printf '409'
    exit 0
    ;;
  401|403|500)
    [ -n "$out" ] && printf '%s' '${httpBody.replace(/'/g, "'\\''")}' > "$out"
    printf '${curlMode}'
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

    const rootPosix = root.replace(/\\/g, '/');
    const pidCases = Object.entries(pidCommands)
      .map(([pid, cmd]) => `    ${pid}) printf '%s\\n' '${cmd.replaceAll('__ROOT__', rootPosix).replace(/'/g, "'\\''")}' ;;`)
      .join('\n');
    const psScript = `#!/usr/bin/env bash
if [ ${psExitCode} -ne 0 ]; then
  exit ${psExitCode}
fi
pid=""
while [ $# -gt 0 ]; do
  case "$1" in
    -p) pid="$2"; shift 2 ;;
    *) shift ;;
  esac
done
case "$pid" in
${pidCases}
  41999) printf '%s/postgres/bin/postgres -D %s/save/database\\n' '${root.replace(/\\/g, '/')}' '${root.replace(/\\/g, '/')}' ;;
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
    case " ${deadPids.join(' ')} " in
      *" $pid "*) return 1 ;;
    esac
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
      HNMO_STOP_WAIT_SECONDS: String(waitSeconds),
      HNMO_STOP_TERM_ATTEMPTS: '2',
      HNMO_STOP_POLL_INTERVAL: '0.01',
    };
    if (!omitFastTestWaitAttempts) {
      childEnv.HNMO_STOP_WAIT_ATTEMPTS = '3';
    }
    delete childEnv.Path;

    const res = spawnSync(bash, [scriptDest, ...extraArgs], {
      cwd: root,
      encoding: 'utf8',
      env: childEnv,
      timeout: 30000,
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
    fs.rmSync(root, { recursive: true, force: true, maxRetries: 5, retryDelay: 100 });
  }
}

test('stop-hnmo.sh uses LF line endings and documents default wait-seconds + --force', () => {
  const raw = fs.readFileSync(path.join(HNMO_DIR, 'stop-hnmo.sh'), 'utf8');
  assert.equal(raw.includes('\r\n'), false, 'stop-hnmo.sh must keep LF line endings');
  assert.match(raw, /--wait-seconds/);
  assert.match(raw, /--force/);
  assert.match(raw, /-t\s+"?\$pg_timeout"?/);
  assert.match(raw, /HNMO_STOP_PG_TIMEOUT:-300\}/);
});

test('stop-hnmo.sh surfaces HTTP 409 failure, skips force kill and pg_ctl, preserves PID files, exits non-zero', () => {
  const result = runStopHnmoScenario({
    curlMode: '409',
    httpBody: '{"ok":false,"summaryEn":"Season 6.3 failed to save players."}',
    createDatabasePid: true,
  });
  if (!result) return;

  assert.notEqual(result.status, 0, `Expected non-zero exit on HTTP 409. Output:\n${result.output}`);
  assert.doesNotMatch(result.output, /HNMO has stopped/i);
  assert.match(result.output, /409/);
  assert.match(result.output, /Season 6\.3 failed to save players/);
  assert.equal(result.hnmoPidExists, true, 'save/hnmo.pid must be preserved on HTTP 409 shutdown failure');
  assert.equal(result.serverPidExists, true, 'save/server.pid must be preserved on HTTP 409 shutdown failure');
  assert.equal(result.postmasterPidExists, true, 'postmaster.pid must be preserved on HTTP 409 shutdown failure');
  assert.doesNotMatch(result.calls, /kill -(TERM|KILL)/, 'HTTP 409 must not fall through to TERM/KILL');
  assert.doesNotMatch(result.calls, /pg_ctl/, 'HTTP 409 must not run pg_ctl');
});

test('stop-hnmo.sh on HTTP 401/403/500 or connection refused NEVER auto-kills or runs pg_ctl, preserves PIDs, exits non-zero', () => {
  for (const mode of ['401', '403', '500', 'down']) {
    const result = runStopHnmoScenario({
      curlMode: mode,
      httpBody: mode === 'down' ? '' : `{"ok":false,"summaryEn":"Denied or failed (${mode})."}`,
      createDatabasePid: true,
      realmPidFiles: ['server.pid', 'server-classic.pid'],
    });
    if (!result) return;

    assert.notEqual(result.status, 0, `[mode=${mode}] Expected non-zero exit without --force. Output:\n${result.output}`);
    assert.doesNotMatch(result.output, /HNMO has stopped/i, `[mode=${mode}] Must never print stopped banner`);
    assert.doesNotMatch(result.calls, /kill -(TERM|KILL)/, `[mode=${mode}] Must NEVER auto-send TERM or KILL without --force. Calls:\n${result.calls}`);
    assert.doesNotMatch(result.calls, /pg_ctl/, `[mode=${mode}] Must NEVER auto-run pg_ctl without --force. Calls:\n${result.calls}`);
    assert.equal(result.hnmoPidExists, true, `[mode=${mode}] save/hnmo.pid must be preserved`);
    assert.equal(result.serverPidExists, true, `[mode=${mode}] save/server.pid must be preserved`);
    assert.equal(result.pidState['server-classic.pid'], true, `[mode=${mode}] server-classic.pid must be preserved`);
    assert.equal(result.postmasterPidExists, true, `[mode=${mode}] postmaster.pid must be preserved`);
    assert.match(result.output, /--force/, `[mode=${mode}] Output should warn and mention --force`);
  }
});

test('stop-hnmo.sh on curl timeout (28) polls /api/control/status & PIDs and NEVER auto-kills when stalled', () => {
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
  assert.match(result.output, /--force/);
  assert.match(result.calls, /curl GET \/api\/control\/status/, `Expected polling /api/control/status during wait. Calls:\n${result.calls}`);
  assert.ok((result.calls.match(/kill -0 /g) ?? []).length >= 2, `Expected PID liveness polling during wait. Calls:\n${result.calls}`);
  assert.doesNotMatch(result.calls, /kill -(TERM|KILL)/, `Timeout must NEVER auto-send TERM/KILL without --force. Calls:\n${result.calls}`);
  assert.doesNotMatch(result.calls, /pg_ctl/, `Timeout must NEVER auto-run pg_ctl without --force. Calls:\n${result.calls}`);
  assert.equal(result.hnmoPidExists, true, 'save/hnmo.pid must stay preserved while process remains alive');
  assert.equal(result.serverPidExists, true, 'save/server.pid must stay preserved while process remains alive');
  assert.equal(result.postmasterPidExists, true, 'postmaster.pid must stay preserved while stalled');
});

test('stop-hnmo.sh treats curl timeout (28) that finishes during wait as clean stop without KILL or pg_ctl', () => {
  const result = runStopHnmoScenario({
    curlMode: 'timeout',
    exitAliveAfterPolls: 2,
  });
  if (!result) return;

  assert.equal(result.status, 0, `Expected clean exit when shutdown finishes during wait. Output:\n${result.output}`);
  assert.match(result.output, /HNMO has stopped/i);
  assert.match(result.calls, /curl GET \/api\/control\/status/);
  assert.equal(result.hnmoPidExists, false);
  assert.equal(result.serverPidExists, false);
  assert.doesNotMatch(result.calls, /kill -(TERM|KILL)/);
});

test('stop-hnmo.sh --force fails non-zero and preserves PID files when fallback pg_ctl -t 300 fails (rc != 0)', () => {
  const result = runStopHnmoScenario({
    curlMode: 'down',
    extraArgs: ['--force'],
    createDatabasePid: true,
    pgCtlExitCode: 3,
    pgCtlDeletesPostmaster: false,
  });
  if (!result) return;

  assert.notEqual(result.status, 0, `Expected non-zero exit when pg_ctl stop fails. Output:\n${result.output}`);
  assert.doesNotMatch(result.output, /HNMO has stopped/i);
  assert.match(result.output, /pg_ctl/i);
  assert.match(result.calls, /pg_ctl stop -D save\/database -m fast -w -t 300/);
  assert.equal(result.hnmoPidExists, true, 'save/hnmo.pid must be preserved when pg_ctl stop fails');
  assert.equal(result.postmasterPidExists, true, 'postmaster.pid must remain preserved when pg_ctl stop fails');
});

test('stop-hnmo.sh --force stops owned realms + save/database, and pid_belongs_to_hnmo rejects external postgres & empty cmdline', () => {
  // Missing realms (server-s6, server-s9, server-arena, server-classic) + save/database + explicit --force after HTTP 403
  const realmsResult = runStopHnmoScenario({
    curlMode: '403',
    extraArgs: ['--force'],
    httpBody: '{"ok":false,"summaryEn":"Invalid host token provided (HTTP 403)."}',
    dbSubdir: 'database',
    createDatabasePid: true,
    realmPidFiles: ['server.pid', 'server-s6.pid', 'server-s9.pid', 'server-arena.pid', 'server-classic.pid'],
  });
  if (realmsResult) {
    assert.equal(realmsResult.status, 0, `Expected --force cleanup to stop owned realms & database. Output:\n${realmsResult.output}`);
    assert.match(realmsResult.calls, /pg_ctl stop -D save\/database -m fast -w -t 300/);
    for (const killedPid of ['41001', '41002', '41003', '41004', '41005', '41006']) {
      assert.match(realmsResult.calls, new RegExp(`kill -TERM ${killedPid}`), `Expected owned PID ${killedPid} to be stopped`);
    }
    assert.equal(realmsResult.postmasterPidExists, false);
  }

  // Verified foreign ownership check: external unrelated nginx, external postgres outside install dir,
  // AND sibling prefix path (root-old/...) must NEVER be matched or killed, and their stale PID files are cleared.
  const reusedResult = runStopHnmoScenario({
    curlMode: 'down',
    extraArgs: ['--force'],
    realmPidFiles: ['server.pid', 'server-s6.pid', 'server-s9.pid', 'server-arena.pid'],
    pidCommands: {
      41003: '__ROOT__-old/postgres/bin/postgres -D __ROOT__-old/save/database',
      41004: '/usr/sbin/nginx -g daemon off;',
      41005: '/usr/bin/postgres -D /var/lib/other/pgdata',
    },
  });
  if (reusedResult) {
    assert.equal(reusedResult.status, 0, reusedResult.output);
    assert.doesNotMatch(reusedResult.calls, /kill -(TERM|KILL) 41003/, 'Sibling <root>-old PID must not receive TERM or KILL');
    assert.doesNotMatch(reusedResult.calls, /kill -(TERM|KILL) 41004/, 'Unrelated nginx PID must not receive TERM or KILL');
    assert.doesNotMatch(reusedResult.calls, /kill -(TERM|KILL) 41005/, 'External *postgres* outside HNMO install dir must NOT be matched or killed');
    assert.match(reusedResult.calls, /kill -TERM 41002/, 'Owned HNMO server PID should still be stopped');
    assert.equal(reusedResult.pidState['server-s6.pid'], false, 'Verified sibling <root>-old PID file should be cleared');
    assert.equal(reusedResult.pidState['server-s9.pid'], false, 'Verified foreign nginx PID file should be cleared');
    assert.equal(reusedResult.pidState['server-arena.pid'], false, 'Verified external postgres PID file should be cleared without killing');
  }
});

test('stop-hnmo.sh preserves unverified live PID files and exits non-zero in both default and --force modes', () => {
  const unverifiedScenarios = [
    { label: 'default + empty ps', extraArgs: [], pidCommands: { 41001: '', 41002: '', 41999: '' }, psExitCode: 0 },
    { label: 'default + ps unavailable', extraArgs: [], pidCommands: {}, psExitCode: 1 },
    { label: '--force + empty ps', extraArgs: ['--force'], pidCommands: { 41001: '', 41002: '', 41999: '' }, psExitCode: 0 },
    { label: '--force + ps unavailable', extraArgs: ['--force'], pidCommands: {}, psExitCode: 1 },
  ];

  for (const scenario of unverifiedScenarios) {
    const res = runStopHnmoScenario({
      curlMode: 'down',
      extraArgs: scenario.extraArgs,
      realmPidFiles: ['server.pid'],
      createDatabasePid: true,
      pidCommands: scenario.pidCommands,
      psExitCode: scenario.psExitCode,
    });
    if (!res) return;

    assert.notEqual(res.status, 0, `[${scenario.label}] Live unverified PID must exit non-zero. Output:\n${res.output}`);
    assert.doesNotMatch(res.calls, /kill -(TERM|KILL)/, `[${scenario.label}] Must never TERM/KILL unverified live PIDs. Calls:\n${res.calls}`);
    assert.doesNotMatch(res.calls, /pg_ctl/, `[${scenario.label}] Must never run pg_ctl for unverified live postgres PID. Calls:\n${res.calls}`);
    assert.doesNotMatch(res.output, /HNMO doesn't seem to run|HNMO has stopped/i, `[${scenario.label}] Must not claim HNMO is stopped/not running`);
    assert.match(res.output, /could not be verified|not verified|preserv/i, `[${scenario.label}] Should report unverified live PID preserved`);
    assert.equal(res.hnmoPidExists, true, `[${scenario.label}] save/hnmo.pid must be preserved`);
    assert.equal(res.serverPidExists, true, `[${scenario.label}] save/server.pid must be preserved`);
    assert.equal(res.postmasterPidExists, true, `[${scenario.label}] postmaster.pid must be preserved`);
  }

  // Distinct verified foreign PID path remains preserved: verified nginx PID is skipped, cleared, and exits 0.
  const verifiedForeign = runStopHnmoScenario({
    curlMode: 'down',
    extraArgs: [],
    realmPidFiles: ['server-s9.pid'],
    deadPids: ['41001'],
    pidCommands: { 41002: '/usr/sbin/nginx -g daemon off;' },
  });
  if (verifiedForeign) {
    assert.equal(verifiedForeign.status, 0, verifiedForeign.output);
    assert.doesNotMatch(verifiedForeign.calls, /kill -(TERM|KILL) 41002/);
    assert.equal(verifiedForeign.pidState['server-s9.pid'], false, 'Verified foreign PID file should still be cleared');
  }

  // Container zombie (<defunct>) HNMO PID after HTTP 200 shutdown must be treated as exited and its stale save/hnmo.pid removed!
  const zombieAfterShutdown = runStopHnmoScenario({
    curlMode: '200',
    extraArgs: [],
    realmPidFiles: [],
    deadPids: [],
    pidCommands: { 41001: '[HNMO] <defunct>' },
  });
  if (zombieAfterShutdown) {
    assert.equal(zombieAfterShutdown.status, 0, zombieAfterShutdown.output);
    assert.doesNotMatch(zombieAfterShutdown.output, /could not be verified/i);
    assert.equal(zombieAfterShutdown.hnmoPidExists, false, 'Exited zombie save/hnmo.pid must be cleaned up');
  }
});

test('stop-hnmo.sh enforces path-prefix boundary so <root>-old never matches <root>, and ignores stale postmaster.pid', () => {
  const bash = resolveBashExecutable();
  if (process.platform === 'win32' && !fs.existsSync(bash)) return;

  // Test A: exact root-old sibling directory collision check using actual temp root path.
  const tmpCheck = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-prefix-'));
  try {
    const fakeBin = path.join(tmpCheck, 'fake-bin');
    const saveDir = path.join(tmpCheck, 'save');
    fs.mkdirSync(fakeBin, { recursive: true });
    fs.mkdirSync(path.join(saveDir, 'database'), { recursive: true });
    const scriptSrc = fs.readFileSync(path.join(HNMO_DIR, 'stop-hnmo.sh'), 'utf8').replace(/\r\n/g, '\n');
    const scriptDest = path.join(tmpCheck, 'stop-hnmo.sh');
    fs.writeFileSync(scriptDest, scriptSrc, 'utf8');
    fs.chmodSync(scriptDest, 0o755);
    fs.writeFileSync(path.join(saveDir, 'hnmo-settings.json'), '{"WebPort":59999}\n', 'utf8');
    fs.writeFileSync(path.join(saveDir, 'hnmo.pid'), '42001\n', 'utf8');
    fs.writeFileSync(path.join(saveDir, 'server.pid'), '42002\n', 'utf8');
    const logFile = path.join(tmpCheck, 'calls.log');
    const killedFile = path.join(tmpCheck, 'killed.pids');
    const rootPosix = tmpCheck.replace(/\\/g, '/');
    const psScript = `#!/usr/bin/env bash
pid=""; while [ $# -gt 0 ]; do case "$1" in -p) pid="$2"; shift 2 ;; *) shift ;; esac; done
case "$pid" in
  42001) printf '%s/web/HNMO.dll\\n' '${rootPosix}' ;;
  42002) printf '%s-old/postgres/bin/postgres -D %s-old/save/database\\n' '${rootPosix}' '${rootPosix}' ;;
esac
exit 0
`;
    fs.writeFileSync(path.join(fakeBin, 'curl'), '#!/usr/bin/env bash\nprintf 000\nexit 7\n', 'utf8');
    fs.chmodSync(path.join(fakeBin, 'curl'), 0o755);
    fs.writeFileSync(path.join(fakeBin, 'ps'), psScript, 'utf8');
    fs.chmodSync(path.join(fakeBin, 'ps'), 0o755);
    fs.writeFileSync(path.join(fakeBin, 'sleep'), '#!/usr/bin/env bash\nexit 0\n', 'utf8');
    fs.chmodSync(path.join(fakeBin, 'sleep'), 0o755);

    const toPosix = (p) => {
      const n = p.replace(/\\/g, '/');
      return process.platform === 'win32' && /^[A-Za-z]:/.test(n) ? `/${n[0].toLowerCase()}${n.slice(2)}` : n;
    };
    const bashEnv = path.join(tmpCheck, 'env.sh');
    fs.writeFileSync(
      bashEnv,
      `export PATH="${toPosix(fakeBin)}:$PATH"
kill() {
  local sig="-TERM"
  if [ "\${1:-}" = "-0" ] || [ "\${1:-}" = "-TERM" ] || [ "\${1:-}" = "-KILL" ]; then sig="$1"; shift; fi
  local pid="\${1:-}"
  printf 'kill %s %s\\n' "$sig" "$pid" >> "${logFile.replace(/\\/g, '/')}"
  if [ "$sig" = "-0" ]; then
    [ -f "${killedFile.replace(/\\/g, '/')}" ] && grep -qx "$pid" "${killedFile.replace(/\\/g, '/')}" && return 1
    return 0
  fi
  printf '%s\\n' "$pid" >> "${killedFile.replace(/\\/g, '/')}"
  return 0
}
`,
      'utf8',
    );
    const childEnv = { ...process.env, BASH_ENV: bashEnv, HNMO_STOP_TERM_ATTEMPTS: '1', HNMO_STOP_POLL_INTERVAL: '0.01' };
    delete childEnv.Path;
    const res = spawnSync(bash, [scriptDest, '--force'], { cwd: tmpCheck, encoding: 'utf8', env: childEnv, timeout: 30000 });
    const calls = fs.existsSync(logFile) ? fs.readFileSync(logFile, 'utf8') : '';
    assert.equal(res.status, 0, res.stderr + res.stdout);
    assert.match(calls, /kill -TERM 42001/, `Owned root PID must be killed. Calls:\n${calls}`);
    assert.doesNotMatch(calls, /kill -(TERM|KILL) 42002/, `Sibling <root>-old PID MUST NOT match <root>. Calls:\n${calls}`);
  } finally {
    fs.rmSync(tmpCheck, { recursive: true, force: true, maxRetries: 5, retryDelay: 100 });
  }

  // Test B: Stale postmaster.pid (dead PG PID 41999) during timeout wait finishes cleanly without burning wait timeout!
  const stalePg = runStopHnmoScenario({
    curlMode: 'timeout',
    createDatabasePid: true,
    realmPidFiles: [],
    deadPids: ['41001', '41999'],
    waitSeconds: '30',
    omitFastTestWaitAttempts: true,
  });
  if (stalePg) {
    assert.equal(stalePg.status, 0, `Expected clean stop when processes exited and only stale postmaster.pid remains. Output:\n${stalePg.output}`);
    assert.match(stalePg.output, /HNMO has stopped/i);
    assert.doesNotMatch(stalePg.calls, /kill -(TERM|KILL)|pg_ctl/);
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
  assert.match(trayPs1, /-t\s+300\b/, 'hnmo-tray.ps1 pg_ctl stop timeout must match bridge (-t 300)');
  assert.match(trayPs1, /Start-StopHnmoAsync/, 'hnmo-tray.ps1 Stop menu handler must dispatch stop asynchronously instead of blocking UI thread');
  assert.doesNotMatch(trayPs1, /Stop HNMO'[\s\S]*Stop-HnmoTree\s+\$process\s+\$p/, 'Stop HNMO click handler must not call Stop-HnmoTree synchronously on the UI thread');
});

test('hnmo-tray.ps1 Stop-HnmoTree live tests: never auto-kills on 409/401/403/500/refused/timeout; verifies ownership under -Force', async () => {
  if (process.platform !== 'win32') return;
  const csc = path.join(process.env.WINDIR || process.env.SystemRoot || '', 'Microsoft.NET', 'Framework64', 'v4.0.30319', 'csc.exe');
  if (!fs.existsSync(csc)) return;

  const trayPath = path.join(HNMO_DIR, 'launcher/hnmo-tray.ps1');
  const traySource = fs.readFileSync(trayPath, 'utf8');
  assert.match(traySource, /SkipUiLoop/, 'hnmo-tray.ps1 must support -SkipUiLoop for headless Stop-HnmoTree verification');

  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-tray-test-'));
  let serverMode = '409';
  let statusPolls = 0;
  const server = http.createServer((req, res) => {
    if (req.url && req.url.startsWith('/api/control/status')) {
      statusPolls += 1;
      const body = Buffer.from('{"gameServer":{"running":false},"database":{"running":false}}');
      res.writeHead(200, { 'Content-Type': 'application/json', 'Content-Length': body.length });
      res.end(body);
      return;
    }

    if (serverMode === 'timeout-stalled') {
      setTimeout(() => {
        if (!res.writableEnded) {
          res.writeHead(200, { 'Content-Type': 'application/json' });
          res.end('{"ok":true}');
        }
      }, 1500);
      return;
    }

    const code = Number(serverMode);
    const body = Buffer.from(
      code >= 200 && code < 300
        ? JSON.stringify({ ok: true })
        : JSON.stringify({ ok: false, summaryEn: `Simulated status ${code}.` }),
    );
    res.writeHead(code, { 'Content-Type': 'application/json', 'Content-Length': body.length });
    res.end(body);
  });
  await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
  const address = server.address();
  const testPort = typeof address === 'object' && address ? address.port : 0;

  // Also test control endpoint port switching between 409 / 401 / 403 / 500 / timeout via control server
  const modeServer = http.createServer((req, res) => {
    const reqUrl = req.url ?? '/';
    if (reqUrl.startsWith('/set-mode/')) {
      serverMode = reqUrl.slice('/set-mode/'.length);
      statusPolls = 0;
      res.writeHead(200);
      res.end(serverMode);
      return;
    }
    res.writeHead(200, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify({ statusPolls }));
  });
  await new Promise((resolve) => modeServer.listen(0, '127.0.0.1', resolve));
  const modePort = modeServer.address().port;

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
$env:HNMO_TRAY_HTTP_TIMEOUT_MS = '200'
$env:HNMO_TRAY_WAIT_SECONDS = '1'
$env:HNMO_TRAY_POLL_INTERVAL_MS = '50'
$rootDir = '${tmpDir.replace(/'/g, "''")}'
$trayScript = '${trayPath.replace(/'/g, "''")}'
. $trayScript -SkipUiLoop
$script:root = $rootDir

$saveDir = Join-Path $rootDir 'save'
New-Item -ItemType Directory -Force -Path (Join-Path $saveDir 'database') | Out-Null
[System.IO.File]::WriteAllText((Join-Path $saveDir 'host-setup.token'), 'tok-test')

function Set-Mode([string]$m) {
  $wc = New-Object System.Net.WebClient
  try { $null = $wc.DownloadString("http://127.0.0.1:${modePort}/set-mode/$m") } finally { $wc.Dispose() }
}
function Get-Polls {
  $wc = New-Object System.Net.WebClient
  try { return ($wc.DownloadString("http://127.0.0.1:${modePort}/polls") | ConvertFrom-Json).statusPolls } finally { $wc.Dispose() }
}

# Scenarios A + B: 409, 401, 403, 500, timeout-stalled, and connection-refused must NEVER auto-taskkill or kill owned PIDs without -Force
$launcherProc = Start-Process powershell.exe -ArgumentList '-NoProfile','-Command',"Start-Sleep -Seconds 30 # $rootDir" -WindowStyle Hidden -PassThru
$classicProc = Start-Process powershell.exe -ArgumentList '-NoProfile','-Command',"Start-Sleep -Seconds 30 # $rootDir" -WindowStyle Hidden -PassThru
[System.IO.File]::WriteAllText((Join-Path $saveDir 'server-classic.pid'), "$($classicProc.Id) 1")
[System.IO.File]::WriteAllText((Join-Path $saveDir 'database\\postmaster.pid'), '999999')
try {
  foreach ($m in @('409', '401', '403', '500', 'timeout-stalled')) {
    Set-Mode $m
    $res = Stop-HnmoTree $launcherProc ${testPort}
    $launcherProc.Refresh(); $classicProc.Refresh()
    if ($launcherProc.HasExited) { throw "Mode '$m' MUST NOT taskkill launcher automatically" }
    if ($classicProc.HasExited) { throw "Mode '$m' MUST NOT force-kill server-classic.pid automatically" }
    if ($res.Ok -ne $false) { throw "Mode '$m' expected Ok=false; got $($res | ConvertTo-Json -Compress)" }
    if (-not (Test-Path (Join-Path $saveDir 'server-classic.pid'))) { throw "Mode '$m' must preserve server-classic.pid" }
    if (-not (Test-Path (Join-Path $saveDir 'database\\postmaster.pid'))) { throw "Mode '$m' must preserve postmaster.pid" }
    if ($m -eq 'timeout-stalled' -and (Get-Polls) -lt 1) { throw 'Timed-out Stop-HnmoTree must poll /api/control/status before aborting' }
  }

  $tcpDead = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
  $tcpDead.Start(); $deadPort = $tcpDead.LocalEndpoint.Port; $tcpDead.Stop()
  $resDown = Stop-HnmoTree $launcherProc $deadPort
  $launcherProc.Refresh(); $classicProc.Refresh()
  if ($launcherProc.HasExited) { throw 'Refused connection without -Force must NOT taskkill launcher' }
  if ($classicProc.HasExited) { throw 'Refused connection without -Force must NOT force-stop server-classic.pid' }
  if ($resDown.Ok -ne $false) { throw "Expected Ok=false on refused connection without -Force" }
} finally {
  if (-not $launcherProc.HasExited) { Stop-Process -Id $launcherProc.Id -Force -ErrorAction SilentlyContinue }
  if (-not $classicProc.HasExited) { Stop-Process -Id $classicProc.Id -Force -ErrorAction SilentlyContinue }
}

# Scenario E: explicit -Force verifies ownership + prefix boundaries, preserves live unverified PID file, rejects <root>-old, and propagates pg_ctl exit code 3 (-t 300)
$classic2 = Start-Process powershell.exe -ArgumentList '-NoProfile','-Command',"Start-Sleep -Seconds 30 # $rootDir" -WindowStyle Hidden -PassThru
$externalUnowned = Start-Process powershell.exe -ArgumentList '-NoProfile','-Command','Start-Sleep -Seconds 30 # unrelated-external-process' -WindowStyle Hidden -PassThru
$siblingOldProc = Start-Process powershell.exe -ArgumentList '-NoProfile','-Command',"Start-Sleep -Seconds 30 # $rootDir-old/server.exe" -WindowStyle Hidden -PassThru
$livePgDummy = Start-Process powershell.exe -ArgumentList '-NoProfile','-Command',"Start-Sleep -Seconds 30 # $rootDir/postgres/bin/postgres -D $rootDir/save/database" -WindowStyle Hidden -PassThru
$launcher2 = Start-Process powershell.exe -ArgumentList '-NoProfile','-Command',"Start-Sleep -Seconds 30 # $rootDir" -WindowStyle Hidden -PassThru
[System.IO.File]::WriteAllText((Join-Path $saveDir 'server-classic.pid'), "$($classic2.Id) 1")
[System.IO.File]::WriteAllText((Join-Path $saveDir 'server-s9.pid'), "$($externalUnowned.Id) 1")
[System.IO.File]::WriteAllText((Join-Path $saveDir 'server-s6.pid'), "$($siblingOldProc.Id) 1")
[System.IO.File]::WriteAllText((Join-Path $saveDir 'database\\postmaster.pid'), "$($livePgDummy.Id)\`n$rootDir\\save\\database")
try {
  $tcpDead = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
  $tcpDead.Start(); $deadPort = $tcpDead.LocalEndpoint.Port; $tcpDead.Stop()
  $resPg = Stop-HnmoTree $launcher2 $deadPort -Force
  $classic2.Refresh(); $externalUnowned.Refresh(); $siblingOldProc.Refresh()
  if (-not $classic2.HasExited) { throw 'Explicit -Force Stop-HnmoTree must stop owned server-classic.pid process' }
  if ($externalUnowned.HasExited) { throw 'Explicit -Force Stop-HnmoTree must NEVER kill unrelated process outside HNMO install path' }
  if ($siblingOldProc.HasExited) { throw 'Explicit -Force Stop-HnmoTree must NEVER match sibling <root>-old process' }
  if (-not (Test-Path (Join-Path $saveDir 'server-s9.pid'))) { throw 'Must-Fix 1: Live unverified/unowned PID file server-s9.pid MUST be preserved under -Force' }
  if (-not (Test-Path (Join-Path $saveDir 'server-s6.pid'))) { throw 'Live sibling <root>-old PID file server-s6.pid MUST be preserved under -Force' }
  if ($resPg.Message -notmatch 'preserv|verified|unrelated') { throw "Expected error mentioning preserved live unverified PID file; got $($resPg.Message)" }
  if (-not (Test-Path (Join-Path $saveDir 'database\\postmaster.pid'))) { throw 'postmaster.pid must be preserved when pg_ctl fails' }
  if ($resPg.Ok -ne $false -or ($resPg.Message -notmatch 'pg_ctl')) { throw "Expected Ok=false with pg_ctl error; got $($resPg | ConvertTo-Json -Compress)" }
} finally {
  if (-not $launcher2.HasExited) { Stop-Process -Id $launcher2.Id -Force -ErrorAction SilentlyContinue }
  if (-not $classic2.HasExited) { Stop-Process -Id $classic2.Id -Force -ErrorAction SilentlyContinue }
  if (-not $externalUnowned.HasExited) { Stop-Process -Id $externalUnowned.Id -Force -ErrorAction SilentlyContinue }
  if (-not $siblingOldProc.HasExited) { Stop-Process -Id $siblingOldProc.Id -Force -ErrorAction SilentlyContinue }
  if (-not $livePgDummy.HasExited) { Stop-Process -Id $livePgDummy.Id -Force -ErrorAction SilentlyContinue }
}

# Scenario F: Stale postmaster.pid (dead PID 999999) + dead realm PID must NOT burn the WaitSeconds timeout during graceful shutdown!
Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path $saveDir 'server-classic.pid'),(Join-Path $saveDir 'server-s9.pid'),(Join-Path $saveDir 'server-s6.pid')
[System.IO.File]::WriteAllText((Join-Path $saveDir 'database\\postmaster.pid'), '999999')
$exitedProc = Start-Process powershell.exe -ArgumentList '-NoProfile','-Command','Start-Sleep -Milliseconds 100' -WindowStyle Hidden -PassThru
$exitedProc.WaitForExit()
Set-Mode '200'
$env:HNMO_TRAY_WAIT_SECONDS = '15'
$swStale = [System.Diagnostics.Stopwatch]::StartNew()
$resStale = Stop-HnmoTree $exitedProc ${testPort}
$swStale.Stop()
if (-not $resStale.Ok) { throw "Expected stale postmaster.pid stop to succeed; got $($resStale | ConvertTo-Json -Compress)" }
if ($swStale.Elapsed.TotalSeconds -ge 4) { throw "Stale postmaster.pid burned $($swStale.Elapsed.TotalSeconds)s instead of finishing immediately" }

# Scenario G: Background stop worker does NOT block WinForms UI thread during slow 1.2s shutdown!
$env:HNMO_TRAY_HTTP_TIMEOUT_MS = '3000'
$env:HNMO_TRAY_WAIT_SECONDS = '3'
Set-Mode 'timeout-stalled'
$bgProc = Start-Process powershell.exe -ArgumentList '-NoProfile','-Command',"Start-Sleep -Seconds 30 # $rootDir" -WindowStyle Hidden -PassThru
try {
  $ticks = 0
  $bgSw = [System.Diagnostics.Stopwatch]::StartNew()
  $worker = Start-StopHnmoAsync $trayScript $rootDir $bgProc.Id ${testPort}
  $startDispatchMs = $bgSw.ElapsedMilliseconds
  if ($startDispatchMs -gt 700) { throw "Start-StopHnmoAsync blocked UI thread for $($startDispatchMs)ms on dispatch" }
  while (-not $worker.AsyncResult.IsCompleted) {
    $ticks += 1
    [System.Windows.Forms.Application]::DoEvents()
    Start-Sleep -Milliseconds 50
  }
  $bgRes = $worker.PowerShell.EndInvoke($worker.AsyncResult) | Select-Object -Last 1
  $worker.PowerShell.Dispose(); $worker.Runspace.Dispose()
  if ($ticks -lt 4) { throw "Expected UI loop to stay responsive with >=4 ticks during background stop; got $ticks ticks" }
  if (-not $bgRes -or $bgRes.Ok -ne $false -or -not $bgRes.NeedsForceConfirm) { throw "Expected NeedsForceConfirm outcome from background worker; got $($bgRes | ConvertTo-Json -Compress)" }
} finally {
  if (-not $bgProc.HasExited) { Stop-Process -Id $bgProc.Id -Force -ErrorAction SilentlyContinue }
}

# Scenario H: Explicit -Force Stop-HnmoTree verifies launcher process ownership before taskkill/.Kill so a reused PID never kills an unrelated process tree!
$foreignLauncher = Start-Process powershell.exe -ArgumentList '-NoProfile','-Command','Start-Sleep -Seconds 30 # unrelated-reused-launcher-pid' -WindowStyle Hidden -PassThru
try {
  $tcpDead2 = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
  $tcpDead2.Start(); $deadPort2 = $tcpDead2.LocalEndpoint.Port; $tcpDead2.Stop()
  $resReused = Stop-HnmoTree $foreignLauncher $deadPort2 -Force
  $foreignLauncher.Refresh()
  if ($foreignLauncher.HasExited) { throw 'Review Item 5: Explicit -Force Stop-HnmoTree must NEVER kill an unverified/unrelated launcher PID' }
  if ($resReused.Message -notmatch 'preserv|verified|unrelated') { throw "Expected warning mentioning preserved unverified launcher PID; got $($resReused.Message)" }
} finally {
  if (-not $foreignLauncher.HasExited) { Stop-Process -Id $foreignLauncher.Id -Force -ErrorAction SilentlyContinue }
}
`;
    fs.writeFileSync(scriptFile, psScript, 'utf8');
    await execFileAsync('powershell.exe', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', scriptFile], {
      encoding: 'utf8',
      timeout: 75000,
    });
  } finally {
    server.close();
    modeServer.close();
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

test('unix launcher files use LF line endings and contain no stale auto-open browser wording', () => {
  for (const name of ['start-hnmo.sh', 'Start HNMO.command', 'Start HNMO.desktop']) {
    const raw = fs.readFileSync(path.join(HNMO_DIR, name), 'utf8');
    assert.ok(!raw.includes('\r'), `${name} must use pure LF line endings`);
  }
  const startSh = fs.readFileSync(path.join(HNMO_DIR, 'start-hnmo.sh'), 'utf8');
  assert.doesNotMatch(startSh, /which opens in your browser/i);
  assert.doesNotMatch(startSh, /the game opens in your browser/i);
  assert.doesNotMatch(startSh, /Opening browser or run/i);
  assert.doesNotMatch(startSh, /sẽ mở trong trình duyệt/i);

  const desktop = fs.readFileSync(path.join(HNMO_DIR, 'Start HNMO.desktop'), 'utf8');
  assert.doesNotMatch(desktop, /open HNMO in your browser/i);
  assert.doesNotMatch(desktop, /mở HNMO trong trình duyệt/i);
});

function createFakeStartHnmoRoot({ fakeUname = null, withOpen = true, withXdgOpen = true, writeLivePid = false, port = 18080, adminPort = 18095, hostAccountReady = false, settingsExtra = {} } = {}) {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-start-sh-'));
  const fakeBin = path.join(root, 'fake-bin');
  const saveDir = path.join(root, 'save');
  const webDir = path.join(root, 'web');
  const dataPacks = path.join(root, 'Data', 'packs');
  fs.mkdirSync(fakeBin, { recursive: true });
  fs.mkdirSync(saveDir, { recursive: true });
  fs.mkdirSync(webDir, { recursive: true });
  fs.mkdirSync(dataPacks, { recursive: true });

  for (const name of ['start-hnmo.sh', 'Start HNMO.command']) {
    const dest = path.join(root, name);
    fs.copyFileSync(path.join(HNMO_DIR, name), dest);
    fs.chmodSync(dest, 0o755);
  }

  fs.writeFileSync(path.join(saveDir, 'hnmo-settings.json'), `${JSON.stringify({ WebPort: port, AdminPort: adminPort, ...settingsExtra })}\n`, 'utf8');
  fs.writeFileSync(path.join(saveDir, 'host-setup.token'), 'unix-tok\n', 'utf8');
  if (hostAccountReady) {
    fs.writeFileSync(path.join(saveDir, 'host-account-ready.json'), '{}\n', 'utf8');
  }

  const openLog = path.join(root, 'open.log');
  const argsLog = path.join(root, 'hnmo-args.log');
  const rootPosix = root.replace(/\\/g, '/');

  if (withOpen) {
    const openPath = path.join(fakeBin, 'open');
    fs.writeFileSync(openPath, `#!/usr/bin/env bash\nprintf 'open %s\\n' "$*" >> "${rootPosix}/open.log"\n`, 'utf8');
    fs.chmodSync(openPath, 0o755);
  }
  if (withXdgOpen) {
    const xdgPath = path.join(fakeBin, 'xdg-open');
    fs.writeFileSync(xdgPath, `#!/usr/bin/env bash\nprintf 'xdg-open %s\\n' "$*" >> "${rootPosix}/open.log"\n`, 'utf8');
    fs.chmodSync(xdgPath, 0o755);
  }
  if (fakeUname) {
    const unamePath = path.join(fakeBin, 'uname');
    fs.writeFileSync(
      unamePath,
      `#!/usr/bin/env bash\nif [ "\${1:-}" = "-s" ]; then echo "${fakeUname}"; else echo "x86_64"; fi\n`,
      'utf8',
    );
    fs.chmodSync(unamePath, 0o755);
  }

  const fakeHnmo = path.join(webDir, 'HNMO');
  fs.writeFileSync(
    fakeHnmo,
    `#!/usr/bin/env bash\nprintf '%s\\n' "$*" >> "${rootPosix}/hnmo-args.log"\n`,
    'utf8',
  );
  fs.chmodSync(fakeHnmo, 0o755);

  if (writeLivePid) {
    fs.writeFileSync(path.join(saveDir, 'hnmo.pid'), '0\n', 'utf8');
  }

  return { root, fakeBin, openLog, argsLog };
}

function buildStartHnmoEnv(fakeBin, extraEnv = {}) {
  const env = { ...process.env };
  let pathVal = '';
  for (const key of Object.keys(env)) {
    if (key.toLowerCase() === 'path') {
      pathVal = env[key] || '';
      delete env[key];
    }
  }
  for (const key of ['SSH_TTY', 'SSH_CONNECTION', 'SSH_CLIENT', 'DISPLAY', 'WAYLAND_DISPLAY', 'HNMO_NO_BROWSER', 'HNMO_OPEN_BROWSER', 'HNMO_FOREGROUND', 'HNMO_WINDOW']) {
    delete env[key];
  }
  env.PATH = `${fakeBin}${path.delimiter}${pathVal}`;
  Object.assign(env, extraEnv);
  return env;
}

test('start-hnmo.sh already-running PID suppresses browser by default and honors --open-browser, env, --service, and desktop checks', () => {
  const bash = resolveBashExecutable();
  if (process.platform === 'win32' && !fs.existsSync(bash)) {
    return;
  }

  const runCase = (args, extraEnv, opts = {}) => {
    const { root, fakeBin, openLog } = createFakeStartHnmoRoot({ writeLivePid: true, ...opts });
    try {
      const fakeBinArg = fakeBin.replace(/\\/g, '/');
      const res = spawnSync(
        bash,
        ['-c', 'fb="$1"; if command -v cygpath >/dev/null 2>&1; then fb="$(cygpath -u "$fb")"; fi; export PATH="$fb:$PATH"; shift; sleep 30 & pid=$!; trap "kill $pid 2>/dev/null || true; wait $pid 2>/dev/null || true" EXIT; printf "%s\\n" "$pid" > save/hnmo.pid; ./start-hnmo.sh "$@"', '--', fakeBinArg, ...args],
        {
          cwd: root,
          env: buildStartHnmoEnv(fakeBin, extraEnv),
          encoding: 'utf8',
        },
      );
      assert.equal(res.status, 0, res.stderr || res.stdout);
      const calls = fs.existsSync(openLog) ? fs.readFileSync(openLog, 'utf8').trim() : '';
      return { stdout: res.stdout, calls };
    } finally {
      fs.rmSync(root, { recursive: true, force: true });
    }
  };

  // Default (first run): no browser opened, clear EN + VI admin/game URLs printed without /control or #host token.
  const def = runCase([], {}, { fakeUname: 'Linux', withOpen: false });
  assert.equal(def.calls, '');
  assert.match(def.stdout, /http:\/\/127\.0\.0\.1:18095\/create-host-account/);
  assert.match(def.stdout, /http:\/\/localhost:18080\//);
  assert.doesNotMatch(def.stdout, /\/control\b/);
  assert.doesNotMatch(def.stdout, /unix-tok/);
  assert.match(def.stdout, /HNMO đang chạy sẵn/);

  // Default (after host account setup): prints /server-control and opens nothing.
  const defReady = runCase([], {}, { fakeUname: 'Linux', withOpen: false, hostAccountReady: true });
  assert.equal(defReady.calls, '');
  assert.match(defReady.stdout, /http:\/\/127\.0\.0\.1:18095\/server-control/);
  assert.match(defReady.stdout, /http:\/\/localhost:18080\//);
  assert.doesNotMatch(defReady.stdout, /\/control\b/);

  // Explicit --open-browser on Linux with DISPLAY picks xdg-open even when an `open` binary is also on PATH.
  const explicitFlag = runCase(['--open-browser'], { DISPLAY: ':0' }, { fakeUname: 'Linux', withOpen: true, withXdgOpen: true });
  assert.equal(explicitFlag.calls, 'xdg-open http://127.0.0.1:18095/create-host-account#host=unix-tok');

  // After host account setup, --open-browser opens /server-control without #host fragment.
  const explicitReady = runCase(['--open-browser'], { DISPLAY: ':0' }, { fakeUname: 'Linux', withOpen: true, withXdgOpen: true, hostAccountReady: true });
  assert.equal(explicitReady.calls, 'xdg-open http://127.0.0.1:18095/server-control');

  // Missing save/hnmo-settings.json still falls back to AdminPort 8095 and WebPort 8080 without failing under set -euo pipefail.
  {
    const { root, fakeBin, openLog } = createFakeStartHnmoRoot({ writeLivePid: true, fakeUname: 'Linux', withOpen: false });
    try {
      fs.unlinkSync(path.join(root, 'save', 'hnmo-settings.json'));
      const fakeBinArg = fakeBin.replace(/\\/g, '/');
      const res = spawnSync(
        bash,
        ['-c', 'fb="$1"; if command -v cygpath >/dev/null 2>&1; then fb="$(cygpath -u "$fb")"; fi; export PATH="$fb:$PATH"; shift; sleep 30 & pid=$!; trap "kill $pid 2>/dev/null || true; wait $pid 2>/dev/null || true" EXIT; printf "%s\\n" "$pid" > save/hnmo.pid; ./start-hnmo.sh "$@"', '--', fakeBinArg],
        { cwd: root, env: buildStartHnmoEnv(fakeBin), encoding: 'utf8' },
      );
      assert.equal(res.status, 0, res.stderr || res.stdout);
      assert.match(res.stdout, /http:\/\/127\.0\.0\.1:8095\/create-host-account/);
      assert.match(res.stdout, /http:\/\/localhost:8080\//);
      assert.doesNotMatch(res.stdout, /\/control\b/);
      assert.equal(fs.existsSync(openLog), false);
    } finally {
      fs.rmSync(root, { recursive: true, force: true });
    }
  }

  // Explicit HNMO_OPEN_BROWSER=1 on macOS opens via open.
  const explicitEnv = runCase([], { HNMO_OPEN_BROWSER: '1' }, { fakeUname: 'Darwin', withXdgOpen: false });
  assert.equal(explicitEnv.calls, 'open http://127.0.0.1:18095/create-host-account#host=unix-tok');

  // HNMO_NO_BROWSER=1 and --service both beat --open-browser.
  const noBrowserEnv = runCase(['--open-browser'], { DISPLAY: ':0', HNMO_NO_BROWSER: '1' }, { fakeUname: 'Linux', withOpen: false });
  assert.equal(noBrowserEnv.calls, '');
  const serviceFlag = runCase(['--open-browser', '--service'], { DISPLAY: ':0', HNMO_OPEN_BROWSER: '1' }, { fakeUname: 'Linux', withOpen: false });
  assert.equal(serviceFlag.calls, '');

  // SSH and headless Linux without DISPLAY/WAYLAND_DISPLAY suppress browser even with --open-browser.
  const ssh = runCase(['--open-browser'], { DISPLAY: ':0', SSH_CONNECTION: '198.51.100.1 22 203.0.113.1 9' }, { fakeUname: 'Linux', withOpen: false });
  assert.equal(ssh.calls, '');
  const headlessLinux = runCase(['--open-browser'], {}, { fakeUname: 'Linux', withOpen: false });
  assert.equal(headlessLinux.calls, '');

  // Live-PID graphical desktop (Linux DISPLAY=:0 and macOS Darwin): auto-opens #host=<token> while host-account-ready.json is missing,
  // suppresses auto-open once host-account-ready.json exists, and honors explicit --no-browser.
  const linuxFirstRunDesktop = runCase([], { DISPLAY: ':0' }, { fakeUname: 'Linux', withOpen: false, hostAccountReady: false });
  assert.equal(linuxFirstRunDesktop.calls, 'xdg-open http://127.0.0.1:18095/create-host-account#host=unix-tok');
  const linuxReadyDesktop = runCase([], { DISPLAY: ':0' }, { fakeUname: 'Linux', withOpen: false, hostAccountReady: true });
  assert.equal(linuxReadyDesktop.calls, '');
  const linuxExplicitNoBrowser = runCase(['--no-browser'], { DISPLAY: ':0' }, { fakeUname: 'Linux', withOpen: false, hostAccountReady: false });
  assert.equal(linuxExplicitNoBrowser.calls, '');

  const darwinFirstRunDesktop = runCase([], {}, { fakeUname: 'Darwin', withXdgOpen: false, hostAccountReady: false });
  assert.equal(darwinFirstRunDesktop.calls, 'open http://127.0.0.1:18095/create-host-account#host=unix-tok');
  const darwinReadyDesktop = runCase([], {}, { fakeUname: 'Darwin', withXdgOpen: false, hostAccountReady: true });
  assert.equal(darwinReadyDesktop.calls, '');

  // Primary realm AdminPort offset: +1 when S6 off & S9 on; +3 when S6 & S9 off & Classic on.
  const s9Only = runCase(['--open-browser'], { DISPLAY: ':0' }, {
    fakeUname: 'Linux',
    withOpen: false,
    settingsExtra: { SeasonSixEnabled: false, SeasonNineEnabled: true, ClassicEnabled: false },
  });
  assert.equal(s9Only.calls, 'xdg-open http://127.0.0.1:18096/create-host-account#host=unix-tok');

  const classicOnly = runCase(['--open-browser'], { DISPLAY: ':0' }, {
    fakeUname: 'Linux',
    withOpen: false,
    settingsExtra: { SeasonSixEnabled: false, SeasonNineEnabled: false, ClassicEnabled: true },
  });
  assert.equal(classicOnly.calls, 'xdg-open http://127.0.0.1:18098/create-host-account#host=unix-tok');
});

test('start-hnmo.sh and Start HNMO.command forward --open-browser, --no-browser, and --service in foreground and background', async () => {
  const bash = resolveBashExecutable();
  if (process.platform === 'win32' && !fs.existsSync(bash)) {
    return;
  }

  // Foreground forwarding (including zero-flag empty array path).
  for (const [args, expected] of [
    [['--foreground'], ''],
    [['--foreground', '--open-browser'], '--open-browser'],
    [['--foreground', '--no-browser'], '--no-browser'],
    [['--foreground', '--service'], '--service'],
  ]) {
    const { root, fakeBin, argsLog } = createFakeStartHnmoRoot();
    try {
      const res = spawnSync(bash, ['./start-hnmo.sh', ...args], {
        cwd: root,
        env: buildStartHnmoEnv(fakeBin),
        encoding: 'utf8',
      });
      assert.equal(res.status, 0, res.stderr || res.stdout);
      assert.equal(fs.readFileSync(argsLog, 'utf8').trim(), expected);
    } finally {
      fs.rmSync(root, { recursive: true, force: true });
    }
  }

  // Background nohup forwarding + Start HNMO.command forwarding (including zero-flag empty array path).
  const waitForArgs = async (argsLog) => {
    for (let i = 0; i < 40; i += 1) {
      if (fs.existsSync(argsLog)) {
        const content = fs.readFileSync(argsLog, 'utf8');
        if (content.includes('\n')) {
          return content.trim();
        }
      }
      await new Promise((resolve) => setTimeout(resolve, 100));
    }
    return null;
  };

  for (const [entry, args, expected] of [
    ['./start-hnmo.sh', [], ''],
    ['./start-hnmo.sh', ['--open-browser', '--no-browser'], '--open-browser --no-browser'],
    ['./Start HNMO.command', ['--open-browser'], '--open-browser'],
    ['./start-hnmo.sh', ['--service'], '--service'],
  ]) {
    const { root, fakeBin, argsLog } = createFakeStartHnmoRoot();
    try {
      const res = spawnSync(bash, [entry, ...args], {
        cwd: root,
        env: buildStartHnmoEnv(fakeBin),
        encoding: 'utf8',
      });
      assert.equal(res.status, 0, res.stderr || res.stdout);
      const forwarded = await waitForArgs(argsLog);
      assert.equal(forwarded, expected, `${entry} ${args.join(' ')}`);
    } finally {
      fs.rmSync(root, { recursive: true, force: true });
    }
  }

  // Invoking start-hnmo.sh via a relative subdirectory path in background mode resolves absolute script path before cd.
  {
    const { root, fakeBin, argsLog } = createFakeStartHnmoRoot();
    try {
      const relEntry = `./${path.basename(root)}/start-hnmo.sh`;
      const res = spawnSync(bash, [relEntry, '--open-browser'], {
        cwd: path.dirname(root),
        env: buildStartHnmoEnv(fakeBin),
        encoding: 'utf8',
      });
      assert.equal(res.status, 0, res.stderr || res.stdout);
      const forwarded = await waitForArgs(argsLog);
      assert.equal(forwarded, '--open-browser', relEntry);
    } finally {
      fs.rmSync(root, { recursive: true, force: true });
    }
  }
});
