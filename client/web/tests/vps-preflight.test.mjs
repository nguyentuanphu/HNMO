// Fixture tests for VPS deployment preflight scripts (vps-preflight.sh and vps-preflight.ps1),
// Classic +300 ports, i273 combined multi-realm DB backups, EN/VI output, and exit codes 0/1/2.
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import net from 'node:net';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const REPO_ROOT = path.resolve(__dirname, '../../..');
const HNMO_TOOLS_DIR = path.resolve(__dirname, '../tools/hnmo');
const PREFLIGHT_SH = path.join(HNMO_TOOLS_DIR, 'vps-preflight.sh');
const PREFLIGHT_PS1 = path.join(HNMO_TOOLS_DIR, 'vps-preflight.ps1');

const CRC32_TABLE = (() => {
  const table = new Uint32Array(256);
  for (let i = 0; i < 256; i++) {
    let c = i;
    for (let j = 0; j < 8; j++) {
      c = (c & 1) ? (0xedb88320 ^ (c >>> 1)) : (c >>> 1);
    }
    table[i] = c >>> 0;
  }
  return table;
})();

function crc32(buf) {
  let c = 0xffffffff;
  for (let i = 0; i < buf.length; i++) {
    c = CRC32_TABLE[(c ^ buf[i]) & 0xff] ^ (c >>> 8);
  }
  return (c ^ 0xffffffff) >>> 0;
}

function createStoredZip(entries) {
  const locals = [];
  const centrals = [];
  let offset = 0;
  for (const entry of entries) {
    const nameBuf = Buffer.from(entry.name, 'utf8');
    const dataBuf = Buffer.isBuffer(entry.content) ? entry.content : Buffer.from(String(entry.content), 'utf8');
    const crc = crc32(dataBuf);

    const local = Buffer.alloc(30 + nameBuf.length);
    local.writeUInt32LE(0x04034b50, 0);
    local.writeUInt16LE(20, 4);
    local.writeUInt16LE(0x0800, 6);
    local.writeUInt16LE(0, 8);
    local.writeUInt16LE(0, 10);
    local.writeUInt16LE(0, 12);
    local.writeUInt32LE(crc, 14);
    local.writeUInt32LE(dataBuf.length, 18);
    local.writeUInt32LE(dataBuf.length, 22);
    local.writeUInt16LE(nameBuf.length, 26);
    local.writeUInt16LE(0, 28);
    nameBuf.copy(local, 30);

    const central = Buffer.alloc(46 + nameBuf.length);
    central.writeUInt32LE(0x02014b50, 0);
    central.writeUInt16LE(20, 4);
    central.writeUInt16LE(20, 6);
    central.writeUInt16LE(0x0800, 8);
    central.writeUInt16LE(0, 10);
    central.writeUInt16LE(0, 12);
    central.writeUInt16LE(0, 14);
    central.writeUInt32LE(crc, 16);
    central.writeUInt32LE(dataBuf.length, 20);
    central.writeUInt32LE(dataBuf.length, 24);
    central.writeUInt16LE(nameBuf.length, 28);
    central.writeUInt16LE(0, 30);
    central.writeUInt16LE(0, 32);
    central.writeUInt16LE(0, 34);
    central.writeUInt16LE(0, 36);
    central.writeUInt32LE(0, 38);
    central.writeUInt32LE(offset, 42);
    nameBuf.copy(central, 46);

    locals.push(local, dataBuf);
    centrals.push(central);
    offset += local.length + dataBuf.length;
  }

  const centralBuf = Buffer.concat(centrals);
  const eocd = Buffer.alloc(22);
  eocd.writeUInt32LE(0x06054b50, 0);
  eocd.writeUInt16LE(0, 4);
  eocd.writeUInt16LE(0, 6);
  eocd.writeUInt16LE(entries.length, 8);
  eocd.writeUInt16LE(entries.length, 10);
  eocd.writeUInt32LE(centralBuf.length, 12);
  eocd.writeUInt32LE(offset, 16);
  eocd.writeUInt16LE(0, 20);

  return Buffer.concat([...locals, centralBuf, eocd]);
}

function buildCombinedSql(databases) {
  return databases
    .map((db) => `-- HNMO_DB_BEGIN ${db}\nSELECT 1;\n-- HNMO_DB_END ${db}\n`)
    .join('\n');
}

function toPosixPath(p) {
  if (process.platform !== 'win32') return p;
  return p.replace(/^([A-Za-z]):[\\/]/, (_, d) => `/${d.toLowerCase()}/`).replace(/\\/g, '/');
}

function findBashExecutable() {
  if (process.platform !== 'win32') {
    const res = spawnSync('bash', ['--version'], { stdio: 'ignore' });
    return res.status === 0 ? 'bash' : null;
  }
  const candidates = [];
  if (process.env.ProgramFiles) {
    candidates.push(path.join(process.env.ProgramFiles, 'Git', 'bin', 'bash.exe'));
  }
  if (process.env.LOCALAPPDATA) {
    const wingetRoot = path.join(process.env.LOCALAPPDATA, 'Microsoft', 'WinGet', 'Packages');
    if (fs.existsSync(wingetRoot)) {
      for (const entry of fs.readdirSync(wingetRoot)) {
        if (entry.startsWith('Git.')) {
          candidates.push(path.join(wingetRoot, entry, 'usr', 'bin', 'sh.exe'));
        }
      }
    }
  }
  candidates.push('bash');
  for (const candidate of candidates) {
    const res = spawnSync(candidate, ['--version'], { encoding: 'utf8', stdio: 'pipe' });
    if (res.status === 0 && /GNU bash/i.test(res.stdout || '')) {
      return candidate;
    }
  }
  return null;
}

function findPowerShellExecutable() {
  const candidates = process.platform === 'win32'
    ? ['powershell.exe', 'pwsh']
    : ['pwsh'];
  for (const cmd of candidates) {
    const res = spawnSync(cmd, ['-NoProfile', '-Command', '$PSVersionTable.PSVersion.ToString()'], { stdio: 'ignore' });
    if (res.status === 0) return cmd;
  }
  return null;
}

function writeExecutable(filePath, content) {
  fs.writeFileSync(filePath, content.replace(/\r\n/g, '\n'), { encoding: 'utf8', mode: 0o755 });
}

function setupShStubBin(binDir, { ssTcp = '', opensslOk = true, opensslNotAfter = 'Dec 31 23:59:59 2099 GMT', opensslSan = 'DNS:play.example.com' } = {}) {
  fs.mkdirSync(binDir, { recursive: true });
  writeExecutable(path.join(binDir, 'ss'), `#!/bin/sh
if [ "\${2:-}" = "-ltn" ]; then
  cat <<'EOF'
${ssTcp}
EOF
fi
exit 0
`);
  writeExecutable(path.join(binDir, 'df'), `#!/bin/sh
echo "Filesystem 1024-blocks Used Available Capacity Mounted on"
echo "/dev/root 104857600 10485760 94371840 10% /"
`);
  writeExecutable(path.join(binDir, 'pg_isready'), `#!/bin/sh
exit 0
`);
  writeExecutable(path.join(binDir, 'openssl'), `#!/bin/sh
if [ "\${1:-}" != "x509" ]; then exit 1; fi
${opensslOk ? '' : 'exit 1'}
for a in "$@"; do
  if [ "$a" = "-enddate" ]; then echo "notAfter=${opensslNotAfter}"; exit 0; fi
  if [ "$a" = "-ext" ]; then echo "X509v3 Subject Alternative Name:"; echo "    ${opensslSan}"; exit 0; fi
  if [ "$a" = "-subject" ]; then echo "subject=CN = play.example.com"; exit 0; fi
done
exit 0
`);
  writeExecutable(path.join(binDir, 'unzip'), `#!/bin/sh
if [ "\${1:-}" = "-Z" ]; then
  echo "database.sql"
  exit 0
fi
if [ "\${1:-}" = "-p" ]; then
  zipf="$2"
  # Parse stored local file entry payload from fixture zip
  awk 'BEGIN{RS=""; ORS=""} {print}' "$zipf" >/dev/null
fi
`);
}

function makeShEnv(bashExe, binDir) {
  const bashDir = path.isAbsolute(bashExe) ? [toPosixPath(path.dirname(bashExe))] : [];
  const pathParts = (process.env.PATH || '').split(path.delimiter).filter(Boolean).map(toPosixPath);
  const fullPath = [...(binDir ? [toPosixPath(binDir)] : []), ...bashDir, ...pathParts].join(':');
  return { ...process.env, PATH: fullPath };
}

function makeValidFirewallJson(outFile, ports) {
  const rules = [
    {
      Name: 'HNMO Public Allow',
      Enabled: true,
      Direction: 'Inbound',
      Action: 'Allow',
      Protocol: 'TCP',
      LocalPorts: ports.map(String),
      RemoteAddresses: ['Any'],
    },
  ];
  fs.writeFileSync(outFile, JSON.stringify(rules, null, 2), 'utf8');
}

function createSelfSignedDerCert(psCmd, outCer, dnsName, daysFromNow) {
  const psScript = `
$ErrorActionPreference = 'Stop'
$rsa = [System.Security.Cryptography.RSA]::Create(2048)
$req = [System.Security.Cryptography.X509Certificates.CertificateRequest]::new(
  'CN=${dnsName}',
  $rsa,
  [System.Security.Cryptography.HashAlgorithmName]::SHA256,
  [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
$san = [System.Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder]::new()
$san.AddDnsName('${dnsName}')
$req.CertificateExtensions.Add($san.Build())
$now = [DateTimeOffset]::UtcNow
$notBefore = $now.AddDays(-2)
$notAfter = $now.AddDays(${daysFromNow})
if ($notAfter -le $notBefore) { $notBefore = $notAfter.AddDays(-30) }
$cert = $req.CreateSelfSigned($notBefore, $notAfter)
$der = $cert.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert)
[System.IO.File]::WriteAllBytes('${outCer.replace(/'/g, "''")}', $der)
`;
  execFileSync(psCmd, ['-NoProfile', '-Command', psScript], { stdio: 'pipe' });
}

test('vps-preflight scripts use expected line endings, EN/VI copy, Classic +300 ports, and i273 DB markers', () => {
  const shText = fs.readFileSync(PREFLIGHT_SH, 'utf8');
  const psText = fs.readFileSync(PREFLIGHT_PS1, 'utf8');
  assert.ok(!shText.includes('\r\n'), 'vps-preflight.sh must use LF line endings');
  for (const token of ['--include-classic', '44706', '46201', '46280', '8098', '30706', '32201', '32280', '-- HNMO_DB_BEGIN ', 'hnmo_classic', '[VI]']) {
    assert.ok(shText.includes(token), `vps-preflight.sh missing '${token}'`);
  }
  for (const token of ['-IncludeClassicPorts', '44706', '46201', '46280', '8098', '30706', '32201', '32280', '-- HNMO_DB_BEGIN ', 'hnmo_classic', '[VI]']) {
    assert.ok(psText.includes(token), `vps-preflight.ps1 missing '${token}'`);
  }
});

test('vps-preflight.sh fixture tests: bash syntax, EN/VI help, Classic +300, i273 backup zip, and exit codes 0/1/2', (t) => {
  if (process.platform === 'win32') {
    t.skip('vps-preflight.sh is Linux-only (Git Bash prepends /ucrt64/bin ahead of PATH stubs); Windows uses vps-preflight.ps1');
    return;
  }
  const bash = findBashExecutable();
  if (!bash) {
    t.skip('GNU bash is not installed on this host');
    return;
  }

  const helpEnv = makeShEnv(bash, null);
  execFileSync(bash, ['-n', toPosixPath(PREFLIGHT_SH)], { env: helpEnv, stdio: 'pipe' });

  const helpRes = spawnSync(bash, [toPosixPath(PREFLIGHT_SH), '--help'], { env: helpEnv, encoding: 'utf8' });
  assert.equal(helpRes.status, 0);
  assert.match(helpRes.stdout, /--include-classic/);
  assert.match(helpRes.stdout, /--verify-backup-realms/);
  assert.match(helpRes.stdout, /Cách dùng/);

  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-preflight-sh-'));
  try {
    const binDir = path.join(tmp, 'bin');
    const targetDir = path.join(tmp, 'hnmo');
    const backupDir = path.join(targetDir, 'save', 'backups');
    fs.mkdirSync(backupDir, { recursive: true });
    setupShStubBin(binDir);

    const certFile = path.join(tmp, 'cert.pem');
    fs.writeFileSync(certFile, '-----BEGIN CERTIFICATE-----\nAAAA\n-----END CERTIFICATE-----\n');

    const goodZip = path.join(backupDir, 'hnmo-backup-20261219-200000.zip');
    fs.writeFileSync(goodZip, createStoredZip([
      { name: 'database.sql', content: buildCombinedSql(['hnmo', 'hnmo_s9', 'hnmo_arena', 'hnmo_classic']) },
    ]));

    // 1. Exit 0: all overrides + Classic +300 + i273 4-realm zip backup
    const okRes = spawnSync(bash, [
      toPosixPath(PREFLIGHT_SH),
      '--domain', 'play.example.com',
      '--expected-ip', '203.0.113.10',
      '--public-ip-override', '203.0.113.10',
      '--dns-a-override', '203.0.113.10',
      '--cert-file', toPosixPath(certFile),
      '--skip-firewall',
      '--pg-mode', 'pg_isready',
      '--target-path', toPosixPath(targetDir),
      '--backup-dir', toPosixPath(backupDir),
      '--include-s9',
      '--include-arena',
      '--include-classic',
      '--verify-backup-realms',
      '--json',
    ], { env: makeShEnv(bash, binDir), encoding: 'utf8' });

    assert.equal(okRes.status, 0, `Expected exit 0, got ${okRes.status}: ${okRes.stderr}\n${okRes.stdout}`);
    const okReport = JSON.parse(okRes.stdout.trim());
    assert.equal(okReport.ok, true);
    assert.equal(okReport.os, 'ubuntu');
    assert.ok(okReport.publicTcpPorts.includes(44706), 'Classic +300 connect port included');
    assert.ok(okReport.publicTcpPorts.includes(46280), 'Classic +300 chat port included');
    assert.ok(okReport.internalTcpPorts.includes(8098), 'Classic admin port 8098 included');
    assert.ok(okReport.internalTcpPorts.includes(32201), 'Classic bridge port 32201 included');
    assert.deepEqual(okReport.expectedDatabases, ['hnmo', 'hnmo_s9', 'hnmo_arena', 'hnmo_classic']);
    for (const chk of okReport.checks) {
      assert.ok(chk.detail && chk.detailVi, `Check ${chk.name} must carry both EN and VI details`);
    }

    // Check bilingual human output as well
    const humanRes = spawnSync(bash, [
      toPosixPath(PREFLIGHT_SH),
      '--domain', 'play.example.com',
      '--expected-ip', '203.0.113.10',
      '--public-ip-override', '203.0.113.10',
      '--dns-a-override', '203.0.113.10',
      '--skip-tls',
      '--skip-firewall',
      '--pg-mode', 'skip',
      '--skip-existing-backup',
      '--target-path', toPosixPath(targetDir),
      '--backup-dir', toPosixPath(backupDir),
    ], { env: makeShEnv(bash, binDir), encoding: 'utf8' });
    assert.equal(humanRes.status, 0);
    assert.match(humanRes.stdout, /\[VI\]/);

    // 2. Exit 1: incomplete i273 backup missing hnmo_classic when --include-classic is passed
    const incompleteSql = path.join(backupDir, 'hnmo-backup-incomplete.sql');
    fs.writeFileSync(incompleteSql, buildCombinedSql(['hnmo', 'hnmo_s9', 'hnmo_arena']));
    const future = new Date(Date.now() + 60_000);
    fs.utimesSync(incompleteSql, future, future);
    const missingDbRes = spawnSync(bash, [
      toPosixPath(PREFLIGHT_SH),
      '--public-ip-override', '203.0.113.10',
      '--skip-firewall',
      '--skip-tls',
      '--pg-mode', 'skip',
      '--target-path', toPosixPath(targetDir),
      '--backup-dir', toPosixPath(backupDir),
      '--include-s9',
      '--include-arena',
      '--include-classic',
      '--json',
    ], { env: makeShEnv(bash, binDir), encoding: 'utf8' });
    assert.equal(missingDbRes.status, 1);
    const missingReport = JSON.parse(missingDbRes.stdout.trim());
    assert.equal(missingReport.ok, false);
    const backupCheck = missingReport.checks.find((c) => c.name === 'backup');
    assert.equal(backupCheck.status, 'FAIL');
    assert.match(backupCheck.detail, /hnmo_classic/);
    fs.rmSync(incompleteSql, { force: true });

    // 3. Exit 1: AAAA record present & expected IP mismatch & busy port without --allow-bound-ports
    const busyBin = path.join(tmp, 'bin-busy');
    setupShStubBin(busyBin, { ssTcp: 'LISTEN 0 128 0.0.0.0:44406 0.0.0.0:*' });
    const failRes = spawnSync(bash, [
      toPosixPath(PREFLIGHT_SH),
      '--domain', 'play.example.com',
      '--expected-ip', '203.0.113.99',
      '--public-ip-override', '203.0.113.10',
      '--dns-a-override', '203.0.113.99',
      '--dns-aaaa-override', '2001:db8::1',
      '--cert-file', toPosixPath(certFile),
      '--skip-firewall',
      '--pg-mode', 'skip',
      '--skip-existing-backup',
      '--target-path', toPosixPath(targetDir),
      '--backup-dir', toPosixPath(backupDir),
      '--json',
    ], { env: makeShEnv(bash, busyBin), encoding: 'utf8' });
    assert.equal(failRes.status, 1);
    const failReport = JSON.parse(failRes.stdout.trim());
    assert.equal(failReport.checks.find((c) => c.name === 'ports').status, 'FAIL');
    assert.equal(failReport.checks.find((c) => c.name === 'public-ip-dns').status, 'FAIL');

    // 4. Exit 2: invalid arguments
    const badCases = [
      ['--unknown-flag'],
      ['--tls-port', '70000'],
      ['--expected-ip', 'not-an-ip'],
      ['--expected-databases', 'not_allowlisted_db'],
      ['--domain'],
    ];
    for (const args of badCases) {
      const badRes = spawnSync(bash, [toPosixPath(PREFLIGHT_SH), ...args], { env: makeShEnv(bash, binDir), encoding: 'utf8' });
      assert.equal(badRes.status, 2, `Expected exit 2 for [${args.join(' ')}], got ${badRes.status}`);
    }
  } finally {
    fs.rmSync(tmp, { recursive: true, force: true });
  }
});

test('vps-preflight.ps1 fixture tests: EN/VI help, live socket port check, Classic +300, i273 backup zip, X.509 cert, and exit codes 0/1/2', async (t) => {
  const psCmd = findPowerShellExecutable();
  if (!psCmd) {
    t.skip('Neither powershell.exe nor pwsh is installed on this host');
    return;
  }

  const helpRes = spawnSync(psCmd, ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', PREFLIGHT_PS1, '-Help'], { encoding: 'utf8' });
  assert.equal(helpRes.status, 0);
  assert.match(helpRes.stdout, /-IncludeClassicPorts/);
  assert.match(helpRes.stdout, /-VerifyBackupRealms/);
  assert.match(helpRes.stdout, /Cách dùng/);

  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-preflight-ps-'));
  const server = net.createServer();
  await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
  try {
    const busyPort = server.address().port;
    const freeProbe = net.createServer();
    await new Promise((resolve) => freeProbe.listen(0, '127.0.0.1', resolve));
    const freeInternalPort = freeProbe.address().port;
    await new Promise((resolve) => freeProbe.close(resolve));

    const targetDir = path.join(tmp, 'hnmo');
    const backupDir = path.join(targetDir, 'save', 'backups');
    fs.mkdirSync(backupDir, { recursive: true });

    const fwFile = path.join(tmp, 'fw.json');
    const classicPublicPorts = [80, 443, 44406, 45901, 45902, 45903, 45904, 45905, 45906, 45980,
      44506, 46001, 46002, 46003, 46004, 46005, 46006, 46080,
      44606, 46101, 46102, 46103, 46104, 46105, 46106, 46180,
      44706, 46201, 46202, 46203, 46204, 46205, 46206, 46280];
    makeValidFirewallJson(fwFile, classicPublicPorts);

    const pemFile = path.join(tmp, 'play.example.com.cer');
    createSelfSignedDerCert(psCmd, pemFile, 'play.example.com', 60);

    const goodZip = path.join(backupDir, 'hnmo-backup-20261219-200000.zip');
    fs.writeFileSync(goodZip, createStoredZip([
      { name: 'database.sql', content: buildCombinedSql(['hnmo', 'hnmo_s9', 'hnmo_arena', 'hnmo_classic']) },
    ]));

    // 1. Exit 0: firewall JSON, real cert, Classic +300 ports, i273 4-realm zip, MinDiskGiB 0
    const okRes = spawnSync(psCmd, [
      '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', PREFLIGHT_PS1,
      '-Domain', 'play.example.com',
      '-ExpectedPublicIp', '203.0.113.10',
      '-PublicIpOverride', '203.0.113.10',
      '-DnsAOverride', '203.0.113.10',
      '-FirewallRulesJson', fwFile,
      '-CertFile', pemFile,
      '-PostgresCheckMode', 'Skip',
      '-TargetPath', targetDir,
      '-BackupDir', backupDir,
      '-MinDiskGiB', '0',
      '-IncludeSeasonNinePorts',
      '-IncludeArenaPorts',
      '-IncludeClassicPorts',
      '-VerifyBackupRealms',
      '-AllowBoundPorts',
      '-Json',
    ], { encoding: 'utf8' });

    assert.equal(okRes.status, 0, `Expected exit 0, got ${okRes.status}: ${okRes.stderr}\n${okRes.stdout}`);
    const okReport = JSON.parse(okRes.stdout.trim());
    assert.equal(okReport.ok, true);
    assert.equal(okReport.os, 'windows');
    assert.ok(okReport.publicTcpPorts.includes(44706), 'Classic +300 connect port included');
    assert.ok(okReport.publicTcpPorts.includes(46280), 'Classic +300 chat port included');
    assert.ok(okReport.internalTcpPorts.includes(8098), 'Classic admin port 8098 included');
    assert.ok(okReport.internalTcpPorts.includes(32201), 'Classic bridge port 32201 included');
    assert.deepEqual(okReport.expectedDatabases, ['hnmo', 'hnmo_s9', 'hnmo_arena', 'hnmo_classic']);
    const backupCheck = okReport.checks.find((c) => c.name === 'backup');
    assert.equal(backupCheck.status, 'PASS');
    assert.equal(backupCheck.data.realmsVerified, true);
    assert.deepEqual(backupCheck.data.foundDatabases, ['hnmo', 'hnmo_s9', 'hnmo_arena', 'hnmo_classic']);
    for (const chk of okReport.checks) {
      assert.ok(chk.detail && chk.detailVi, `Check ${chk.name} must carry both EN and VI details`);
    }

    // 2. Exit 1 when live port is bound without -AllowBoundPorts, then Exit 0 with -AllowBoundPorts
    const busyPortRes = spawnSync(psCmd, [
      '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', PREFLIGHT_PS1,
      '-PublicTcpPorts', String(busyPort),
      '-InternalTcpPorts', String(freeInternalPort),
      '-SkipFirewallCheck',
      '-SkipPublicIpCheck',
      '-SkipTlsCheck',
      '-SkipExistingBackupCheck',
      '-PostgresCheckMode', 'Skip',
      '-TargetPath', targetDir,
      '-BackupDir', backupDir,
      '-MinDiskGiB', '0',
      '-Json',
    ], { encoding: 'utf8' });
    assert.equal(busyPortRes.status, 1);
    const busyReport = JSON.parse(busyPortRes.stdout.trim());
    assert.equal(busyReport.checks.find((c) => c.name === 'ports').status, 'FAIL');

    const allowBoundRes = spawnSync(psCmd, [
      '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', PREFLIGHT_PS1,
      '-PublicTcpPorts', String(busyPort),
      '-InternalTcpPorts', String(freeInternalPort),
      '-AllowBoundPorts',
      '-SkipFirewallCheck',
      '-SkipPublicIpCheck',
      '-SkipTlsCheck',
      '-SkipExistingBackupCheck',
      '-PostgresCheckMode', 'Skip',
      '-TargetPath', targetDir,
      '-BackupDir', backupDir,
      '-MinDiskGiB', '0',
    ], { encoding: 'utf8' });
    assert.equal(allowBoundRes.status, 0);
    assert.match(allowBoundRes.stdout, /\[VI\]/);

    // 3. Exit 1: incomplete i273 backup missing hnmo_classic when -IncludeClassicPorts is set
    const incompleteSql = path.join(backupDir, 'hnmo-backup-incomplete.sql');
    fs.writeFileSync(incompleteSql, buildCombinedSql(['hnmo', 'hnmo_s9', 'hnmo_arena']));
    const future = new Date(Date.now() + 60_000);
    fs.utimesSync(incompleteSql, future, future);

    const missingDbRes = spawnSync(psCmd, [
      '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', PREFLIGHT_PS1,
      '-SkipFirewallCheck',
      '-SkipPublicIpCheck',
      '-SkipTlsCheck',
      '-PostgresCheckMode', 'Skip',
      '-TargetPath', targetDir,
      '-BackupDir', backupDir,
      '-MinDiskGiB', '0',
      '-IncludeSeasonNinePorts',
      '-IncludeArenaPorts',
      '-IncludeClassicPorts',
      '-AllowBoundPorts',
      '-Json',
    ], { encoding: 'utf8' });
    assert.equal(missingDbRes.status, 1);
    const missingReport = JSON.parse(missingDbRes.stdout.trim());
    assert.equal(missingReport.checks.find((c) => c.name === 'backup').status, 'FAIL');
    assert.match(missingReport.checks.find((c) => c.name === 'backup').detail, /hnmo_classic/);
    fs.rmSync(incompleteSql, { force: true });

    // 4. Exit 1: wrong domain against cert + AAAA record + exposed internal firewall rule
    const badFwFile = path.join(tmp, 'fw-exposed.json');
    makeValidFirewallJson(badFwFile, [80, 443, 8095]);
    const failRes = spawnSync(psCmd, [
      '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', PREFLIGHT_PS1,
      '-Domain', 'wrong.example.com',
      '-ExpectedPublicIp', '203.0.113.10',
      '-PublicIpOverride', '203.0.113.10',
      '-DnsAOverride', '203.0.113.10',
      '-DnsAaaaOverride', '2001:db8::1',
      '-FirewallRulesJson', badFwFile,
      '-CertFile', pemFile,
      '-PostgresCheckMode', 'Skip',
      '-SkipExistingBackupCheck',
      '-TargetPath', targetDir,
      '-BackupDir', backupDir,
      '-MinDiskGiB', '0',
      '-AllowBoundPorts',
      '-Json',
    ], { encoding: 'utf8' });
    assert.equal(failRes.status, 1);
    const failReport = JSON.parse(failRes.stdout.trim());
    assert.equal(failReport.checks.find((c) => c.name === 'firewall').status, 'FAIL');
    assert.equal(failReport.checks.find((c) => c.name === 'public-ip-dns').status, 'FAIL');
    assert.equal(failReport.checks.find((c) => c.name === 'tls-cert').status, 'FAIL');

    // 5. Exit 2: invalid parameter values
    const badArgCases = [
      ['-TlsPort', '70000'],
      ['-PostgresPort', '0'],
      ['-ExpectedPublicIp', 'not-an-ip'],
      ['-ExpectedDatabases', 'not_allowlisted_db'],
      ['-PublicTcpPorts', 'abc'],
    ];
    for (const args of badArgCases) {
      const badRes = spawnSync(psCmd, ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', PREFLIGHT_PS1, ...args], { encoding: 'utf8' });
      assert.equal(badRes.status, 2, `Expected exit 2 for [${args.join(' ')}], got ${badRes.status}: ${badRes.stderr}`);
    }
  } finally {
    await new Promise((resolve) => server.close(resolve));
    fs.rmSync(tmp, { recursive: true, force: true });
  }
});

test('canonical host port guidance across README, vps.md, README.txt, checklist, and preflight scripts matches server endpoint definitions (EN + VI)', () => {
  const hostSettingsCs = fs.readFileSync(path.join(REPO_ROOT, 'server/src/Interfaces/HostSettings.cs'), 'utf8');
  const seasonInstanceCs = fs.readFileSync(path.join(REPO_ROOT, 'server/src/Interfaces/HnmoSeasonInstance.cs'), 'utf8');
  const dataInitCs = fs.readFileSync(path.join(REPO_ROOT, 'server/src/Persistence/Initialization/DataInitializationBase.cs'), 'utf8');

  const webPortMatch = hostSettingsCs.match(/public int WebPort \{ get; set; \} = (\d+);/);
  const connectPortMatch = hostSettingsCs.match(/public int ConnectServerPort \{ get; set; \} = (\d+);/);
  assert.ok(webPortMatch && connectPortMatch, 'HostSettings.cs must expose WebPort and ConnectServerPort defaults');
  const baseWebPort = Number(webPortMatch[1]);
  const baseConnectPort = Number(connectPortMatch[1]);
  assert.equal(baseWebPort, 8080);
  assert.equal(baseConnectPort, 44406);

  const connectBaseMatch = dataInitCs.match(/private async ValueTask CreateConnectServerDefinitionAsync\([\s\S]*?var port = (\d+);/);
  const gameBaseMatch = dataInitCs.match(/private async ValueTask CreateGameServerDefinitionsAsync\([\s\S]*?var port = (\d+);/);
  const chatPortMatch = dataInitCs.match(/private async ValueTask CreateChatServerDefinitionAsync\([\s\S]*?endPoint\.NetworkPort = (\d+);/);
  assert.ok(connectBaseMatch && gameBaseMatch && chatPortMatch, 'DataInitializationBase.cs must define base connect, game, and chat server ports');
  const baseLegacyConnectPort = Number(connectBaseMatch[1]);
  const baseGamePort = Number(gameBaseMatch[1]);
  const baseChatPort = Number(chatPortMatch[1]);
  assert.equal(baseLegacyConnectPort, 44405);
  assert.equal(baseGamePort, 45901);
  assert.equal(baseChatPort, 45980);

  const offsets = new Map([
    ['s6', 0],
    ['s9', Number(seasonInstanceCs.match(/SeasonNinePortOffset = (\d+);/)?.[1])],
    ['arena', Number(seasonInstanceCs.match(/ArenaPortOffset = (\d+);/)?.[1])],
    ['classic', Number(seasonInstanceCs.match(/ClassicPortOffset = (\d+);/)?.[1])],
  ]);
  assert.deepEqual([...offsets.entries()], [['s6', 0], ['s9', 100], ['arena', 200], ['classic', 300]]);

  const requiredPublicTokens = [String(baseWebPort), '443'];
  const optionalClassicClientPorts = [];
  const allPublicGamePorts = [];
  for (const [, offset] of offsets) {
    const legacyConnect = baseLegacyConnectPort + offset;
    const connect = baseConnectPort + offset;
    const gameStart = baseGamePort + offset;
    const gameEnd = gameStart + 5;
    const chat = baseChatPort + offset;
    optionalClassicClientPorts.push(String(legacyConnect));
    requiredPublicTokens.push(String(connect), `${gameStart}-${gameEnd}`, String(chat));
    allPublicGamePorts.push(connect, chat);
    for (let p = gameStart; p <= gameEnd; p++) {
      allPublicGamePorts.push(p);
    }
  }

  const forbiddenGuidancePorts = [
    '8090',
    '8095', '8096', '8097', '8098', '55432',
    '30405', '30406', '31901', '31980',
    '30506', '32001', '32080',
    '30606', '32101', '32180',
    '30706', '32201', '32280',
  ];

  const expectedOptionalEn = `Only if you use an external Classic Windows client (1.04.03 / 0.97d): TCP ${optionalClassicClientPorts[0]} (+100 S9 ${optionalClassicClientPorts[1]} / +200 Arena ${optionalClassicClientPorts[2]} / +300 Classic ${optionalClassicClientPorts[3]}).`;
  const expectedOptionalVi = `Chỉ mở nếu dùng client Classic Windows bên ngoài (1.04.03 / 0.97d): TCP ${optionalClassicClientPorts[0]} (+100 S9 ${optionalClassicClientPorts[1]} / +200 Arena ${optionalClassicClientPorts[2]} / +300 Classic ${optionalClassicClientPorts[3]}).`;

  const readmeMd = fs.readFileSync(path.join(REPO_ROOT, 'README.md'), 'utf8');
  const friendsReadmeMd = fs.readFileSync(path.join(REPO_ROOT, 'friends/README.md'), 'utf8');
  const vpsMd = fs.readFileSync(path.join(REPO_ROOT, 'docs/deploy/vps.md'), 'utf8');
  const readmeTxt = fs.readFileSync(path.join(REPO_ROOT, 'client/web/tools/hnmo/README.txt'), 'utf8');
  const checklistMd = fs.readFileSync(path.join(REPO_ROOT, 'server/docs/ops/vps-deploy-checklist.md'), 'utf8');
  const shText = fs.readFileSync(PREFLIGHT_SH, 'utf8');
  const psText = fs.readFileSync(PREFLIGHT_PS1, 'utf8');

  for (const [label, text] of [
    ['README.md', readmeMd],
    ['friends/README.md', friendsReadmeMd],
    ['docs/deploy/vps.md', vpsMd],
    ['client/web/tools/hnmo/README.txt', readmeTxt],
    ['server/docs/ops/vps-deploy-checklist.md', checklistMd],
  ]) {
    for (const token of requiredPublicTokens) {
      assert.ok(text.includes(token), `${label} missing canonical public port token '${token}'`);
    }
    for (const optPort of optionalClassicClientPorts) {
      assert.ok(text.includes(optPort), `${label} missing optional external Classic Windows client port '${optPort}'`);
    }
    for (const offsetToken of ['+100', '+200', '+300']) {
      assert.ok(text.includes(offsetToken), `${label} missing realm offset '${offsetToken}'`);
    }
    const normalized = text.replace(/`/g, '').replace(/\s+/g, ' ');
    assert.ok(normalized.includes(expectedOptionalEn), `${label} missing optional external Classic Windows client EN line`);
    assert.ok(normalized.includes(expectedOptionalVi), `${label} missing optional external Classic Windows client VI line`);
    assert.match(text, /Tiếng Việt|\[VI\]|Cổng/i, `${label} must include Vietnamese (VI) port guidance`);
  }

  for (const [label, text] of [
    ['README.md', readmeMd],
    ['friends/README.md', friendsReadmeMd],
    ['docs/deploy/vps.md', vpsMd],
  ]) {
    for (const bad of forbiddenGuidancePorts) {
      assert.ok(!new RegExp(`\\b${bad}\\b`).test(text), `${label} must not list stale/loopback/admin port '${bad}'`);
    }
  }

  const readmeTxtRhelMatch = readmeTxt.match(/RHEL \/ Oracle Linux \/ Fedora:[\s\S]*?restorecon -Rv \/opt\/hnmo[\s\S]*?\)/);
  const readmeTxtVpsMatch = readmeTxt.match(/VPS \/ public server[\s\S]*?LICENSES/);
  assert.ok(readmeTxtRhelMatch && readmeTxtVpsMatch, 'README.txt must contain RHEL firewalld and VPS sections');
  for (const bad of ['8090', '31901', '30406', '55432']) {
    assert.ok(!new RegExp(`\\b${bad}\\b`).test(readmeTxt), `README.txt must not contain stale/bridge/DB port '${bad}'`);
  }
  for (const bad of forbiddenGuidancePorts) {
    assert.ok(!new RegExp(`\\b${bad}\\b`).test(readmeTxtRhelMatch[0]), `README.txt RHEL section must not contain '${bad}'`);
    assert.ok(!new RegExp(`\\b${bad}\\b`).test(readmeTxtVpsMatch[0]), `README.txt VPS section must not contain '${bad}'`);
  }
  assert.ok(!/\b44405\b/.test(readmeTxtRhelMatch[0]), 'README.txt RHEL firewalld section must stay focused on canonical required ports');

  const expectedFirewalldCmd = 'sudo firewall-cmd --permanent --add-port=8080/tcp --add-port=44406/tcp --add-port=45901-45906/tcp --add-port=45980/tcp';
  assert.ok(readmeTxt.includes(expectedFirewalldCmd), 'README.txt must contain fixed RHEL firewall-cmd line');
  assert.ok(readmeTxt.includes('sudo firewall-cmd --reload'), 'README.txt must contain firewall-cmd --reload');
  assert.ok(vpsMd.includes(expectedFirewalldCmd), 'docs/deploy/vps.md must contain fixed RHEL firewall-cmd line');
  assert.ok(vpsMd.includes('sudo firewall-cmd --reload'), 'docs/deploy/vps.md must contain firewall-cmd --reload');

  const checklistGuidance = checklistMd.replace(/`{1,3}[^`]*(?:pg_dump|psql)[^`]*`{1,3}/g, '');
  for (const bad of forbiddenGuidancePorts) {
    assert.ok(!new RegExp(`\\b${bad}\\b`).test(checklistGuidance), `vps-deploy-checklist.md port guidance must not list '${bad}'`);
  }

  for (const p of allPublicGamePorts) {
    assert.ok(shText.includes(String(p)), `vps-preflight.sh missing public port ${p}`);
    assert.ok(psText.includes(String(p)), `vps-preflight.ps1 missing public port ${p}`);
  }
  for (const stale of ['8090', '44405']) {
    assert.ok(!new RegExp(`\\b${stale}\\b`).test(shText), `vps-preflight.sh must not contain stale port '${stale}'`);
    assert.ok(!new RegExp(`\\b${stale}\\b`).test(psText), `vps-preflight.ps1 must not contain stale port '${stale}'`);
  }
});
