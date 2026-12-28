#!/usr/bin/env node
// 6-hour bot soak monitor (i459): starts (optional) server, records memory, online players, and error lines every minute,
// and writes a final Markdown + JSON report at the end (or on SIGINT/SIGTERM).
//
// Usage:
//   node tools/local-checks/bot-soak.mjs [--hours 6] [--interval-sec 60]
//     [--admin-url http://127.0.0.1:8095] [--start-cmd "dotnet run ..."] [--pid 1234]
//     [--log-file path/to/server.log] [--process-name HNMO.Startup] [--out-dir C:/hnmo-work/bot-soak/run1]
import fs from 'node:fs';
import path from 'node:path';
import { execFileSync, spawn } from 'node:child_process';

function parseArgs(argv) {
  const opts = {
    hours: 6,
    minutes: null,
    intervalSec: 60,
    adminUrl: 'http://127.0.0.1:8095',
    startCmd: null,
    startCwd: process.cwd(),
    pid: null,
    processName: 'HNMO.Startup',
    logFile: null,
    outDir: null,
    help: false,
  };
  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    const next = () => argv[++i];
    if (arg === '--help' || arg === '-h') opts.help = true;
    else if (arg === '--hours') opts.hours = Number(next());
    else if (arg === '--minutes') opts.minutes = Number(next());
    else if (arg === '--interval-sec') opts.intervalSec = Number(next());
    else if (arg === '--admin-url') opts.adminUrl = next().replace(/\/+$/, '');
    else if (arg === '--start-cmd') opts.startCmd = next();
    else if (arg === '--start-cwd') opts.startCwd = next();
    else if (arg === '--pid') opts.pid = Number(next());
    else if (arg === '--process-name') opts.processName = next();
    else if (arg === '--log-file') opts.logFile = next();
    else if (arg === '--out-dir') opts.outDir = next();
    else throw new Error(`Unknown argument: ${arg}`);
  }
  return opts;
}

const ERROR_LINE = /\b(ERR|ERROR|FATAL|Unhandled exception|Exception:)\b/i;

function readProcessMemoryMb(pid, processName) {
  try {
    if (process.platform === 'win32') {
      const filter = pid
        ? `Get-Process -Id ${pid} -ErrorAction SilentlyContinue`
        : `Get-Process -Name '${processName.replace(/'/g, "''")}' -ErrorAction SilentlyContinue | Select-Object -First 1`;
      const ps = `${filter} | ForEach-Object { "$($_.Id)|$($_.WorkingSet64)|$($_.PrivateMemorySize64)" }`;
      const out = execFileSync('powershell', ['-NoProfile', '-Command', ps], { encoding: 'utf8', timeout: 5000 }).trim();
      if (!out) return null;
      const [id, ws, priv] = out.split('|').map(Number);
      return { pid: id, rssMb: +(ws / 1048576).toFixed(2), privateMb: +(priv / 1048576).toFixed(2) };
    }
    const targetPid = pid || Number(execFileSync('pgrep', ['-f', processName], { encoding: 'utf8', timeout: 5000 }).trim().split('\n')[0]);
    if (!targetPid) return null;
    const out = execFileSync('ps', ['-o', 'rss=', '-p', String(targetPid)], { encoding: 'utf8', timeout: 5000 }).trim();
    const kb = Number(out);
    if (!Number.isFinite(kb)) return null;
    return { pid: targetPid, rssMb: +(kb / 1024).toFixed(2), privateMb: null };
  } catch {
    return null;
  }
}

async function fetchServerStatus(adminUrl) {
  try {
    const res = await fetch(`${adminUrl}/api/status`, { signal: AbortSignal.timeout(5000) });
    if (!res.ok) return { ok: false, statusCode: res.status, state: `HTTP ${res.status}`, players: null };
    const data = await res.json();
    return {
      ok: true,
      statusCode: res.status,
      state: String(data.state ?? 'Online'),
      players: typeof data.players === 'number' ? data.players : null,
    };
  } catch (err) {
    return { ok: false, statusCode: 0, state: err instanceof Error ? err.message : String(err), players: null };
  }
}

export function summarizeSamples(samples, { startedAt, endedAt, targetMinutes, exitReason }) {
  const mems = samples.map((s) => s.rssMb).filter((v) => typeof v === 'number');
  const players = samples.map((s) => s.players).filter((v) => typeof v === 'number');
  const totalErrors = samples.length ? samples[samples.length - 1].totalErrors : 0;
  const startMem = mems[0] ?? null;
  const endMem = mems[mems.length - 1] ?? null;
  return {
    startedAt,
    endedAt,
    durationMinutes: +((new Date(endedAt) - new Date(startedAt)) / 60000).toFixed(2),
    targetMinutes,
    exitReason,
    sampleCount: samples.length,
    memoryMb: {
      start: startMem,
      min: mems.length ? Math.min(...mems) : null,
      max: mems.length ? Math.max(...mems) : null,
      end: endMem,
      delta: startMem !== null && endMem !== null ? +(endMem - startMem).toFixed(2) : null,
    },
    players: {
      min: players.length ? Math.min(...players) : null,
      max: players.length ? Math.max(...players) : null,
      avg: players.length ? +(players.reduce((a, b) => a + b, 0) / players.length).toFixed(2) : null,
    },
    totalErrors,
    statusFailures: samples.filter((s) => !s.statusOk).length,
  };
}

export function formatMarkdownReport(summary, uniqueErrors) {
  const lines = [
    '# Bot Soak Report (i459)',
    '',
    `- **Started:** ${summary.startedAt}`,
    `- **Ended:** ${summary.endedAt}`,
    `- **Duration:** ${summary.durationMinutes} min (target: ${summary.targetMinutes} min)`,
    `- **Exit reason:** ${summary.exitReason}`,
    `- **Samples:** ${summary.sampleCount}`,
    `- **Memory (RSS MB):** start=${summary.memoryMb.start ?? 'n/a'}, min=${summary.memoryMb.min ?? 'n/a'}, max=${summary.memoryMb.max ?? 'n/a'}, end=${summary.memoryMb.end ?? 'n/a'}, delta=${summary.memoryMb.delta ?? 'n/a'} MB`,
    `- **Online players:** min=${summary.players.min ?? 'n/a'}, max=${summary.players.max ?? 'n/a'}, avg=${summary.players.avg ?? 'n/a'}`,
    `- **Errors recorded:** ${summary.totalErrors}`,
    `- **Status probe failures:** ${summary.statusFailures}`,
    '',
  ];
  if (uniqueErrors.length > 0) {
    lines.push('## Unique Error Samples (first 25)', '');
    for (const err of uniqueErrors.slice(0, 25)) lines.push(`- \`${err}\``);
    lines.push('');
  }
  return lines.join('\n');
}

async function main() {
  const opts = parseArgs(process.argv.slice(2));
  if (opts.help) {
    console.log('Usage: node tools/local-checks/bot-soak.mjs [--hours 6] [--minutes N] [--interval-sec 60] [--admin-url URL] [--start-cmd CMD] [--pid PID] [--process-name NAME] [--log-file PATH] [--out-dir DIR]');
    return;
  }

  const totalMinutes = opts.minutes ?? opts.hours * 60;
  const durationMs = totalMinutes * 60 * 1000;
  const intervalMs = opts.intervalSec * 1000;
  const workRoot = process.env.HNMO_WORK || 'C:/hnmo-work';
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const outDir = opts.outDir ?? path.join(workRoot, 'bot-soak', stamp);
  fs.mkdirSync(outDir, { recursive: true });

  const samplesPath = path.join(outDir, 'samples.jsonl');
  const errorsPath = path.join(outDir, 'errors.log');
  const startedAt = new Date().toISOString();

  let child = null;
  let childExited = false;
  let exitReason = 'completed';
  let totalErrors = 0;
  const uniqueErrors = [];
  const seenErrors = new Set();
  const bufferedErrorLines = [];
  let logOffset = opts.logFile && fs.existsSync(opts.logFile) ? fs.statSync(opts.logFile).size : 0;

  const recordErrorLine = (line) => {
    const trimmed = line.trim();
    if (!trimmed || !ERROR_LINE.test(trimmed)) return;
    totalErrors++;
    fs.appendFileSync(errorsPath, `${new Date().toISOString()} ${trimmed}\n`);
    const normalized = trimmed.replace(/\d{4}-\d{2}-\d{2}[T ]\d{2}:\d{2}:\d{2}(?:\.\d+)?Z?/g, '<TS>');
    if (!seenErrors.has(normalized)) {
      seenErrors.add(normalized);
      uniqueErrors.push(trimmed.slice(0, 240));
    }
    bufferedErrorLines.push(trimmed);
  };

  if (opts.startCmd) {
    const stdoutLog = fs.createWriteStream(path.join(outDir, 'server.out.log'), { flags: 'a' });
    child = spawn(opts.startCmd, { cwd: opts.startCwd, shell: true, stdio: ['ignore', 'pipe', 'pipe'] });
    const onChunk = (chunk) => {
      stdoutLog.write(chunk);
      for (const line of chunk.toString('utf8').split(/\r?\n/)) recordErrorLine(line);
    };
    child.stdout?.on('data', onChunk);
    child.stderr?.on('data', onChunk);
    child.on('exit', (code, signal) => {
      childExited = true;
      exitReason = `process-exited (code=${code}, signal=${signal})`;
    });
  }

  let stopping = false;
  const stop = (reason) => {
    if (!stopping) {
      stopping = true;
      exitReason = reason;
    }
  };
  process.on('SIGINT', () => stop('SIGINT'));
  process.on('SIGTERM', () => stop('SIGTERM'));

  const samples = [];
  const deadline = Date.now() + durationMs;

  while (!stopping && !childExited && Date.now() <= deadline) {
    if (opts.logFile && fs.existsSync(opts.logFile)) {
      const size = fs.statSync(opts.logFile).size;
      if (size > logOffset) {
        const fd = fs.openSync(opts.logFile, 'r');
        const buf = Buffer.alloc(size - logOffset);
        fs.readSync(fd, buf, 0, buf.length, logOffset);
        fs.closeSync(fd);
        logOffset = size;
        for (const line of buf.toString('utf8').split(/\r?\n/)) recordErrorLine(line);
      }
    }

    const mem = readProcessMemoryMb(child?.pid ?? opts.pid, opts.processName);
    const status = await fetchServerStatus(opts.adminUrl);
    const newErrors = bufferedErrorLines.length;
    bufferedErrorLines.length = 0;

    const sample = {
      ts: new Date().toISOString(),
      elapsedMin: +((Date.now() - new Date(startedAt).getTime()) / 60000).toFixed(2),
      pid: mem?.pid ?? null,
      rssMb: mem?.rssMb ?? null,
      privateMb: mem?.privateMb ?? null,
      players: status.players,
      state: status.state,
      statusOk: status.ok,
      newErrors,
      totalErrors,
    };
    samples.push(sample);
    fs.appendFileSync(samplesPath, `${JSON.stringify(sample)}\n`);
    console.log(`[${sample.ts}] +${sample.elapsedMin}m mem=${sample.rssMb ?? 'n/a'}MB players=${sample.players ?? 'n/a'} state=${sample.state} newErr=${newErrors} totalErr=${totalErrors}`);

    if (Date.now() >= deadline) break;
    await new Promise((resolve) => setTimeout(resolve, Math.min(intervalMs, Math.max(100, deadline - Date.now()))));
  }

  if (child && !childExited) {
    child.kill('SIGTERM');
    await new Promise((resolve) => setTimeout(resolve, 2000));
  }

  const summary = summarizeSamples(samples, {
    startedAt,
    endedAt: new Date().toISOString(),
    targetMinutes: totalMinutes,
    exitReason,
  });
  const reportMd = formatMarkdownReport(summary, uniqueErrors);
  fs.writeFileSync(path.join(outDir, 'summary.json'), `${JSON.stringify(summary, null, 2)}\n`);
  fs.writeFileSync(path.join(outDir, 'report.md'), `${reportMd}\n`);
  console.log(`\nReport written to ${path.join(outDir, 'report.md')}`);
  if (childExited || summary.totalErrors > 0) process.exitCode = 1;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  await main();
}

function pathToFileURL(p) {
  return new URL(`file:///${path.resolve(p).replace(/\\/g, '/')}`);
}
