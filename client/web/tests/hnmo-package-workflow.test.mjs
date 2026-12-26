import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '../../..');
const packageWorkflowPath = path.join(repoRoot, '.github/workflows/hnmo-package.yml');
const desktopWorkflowPath = path.join(repoRoot, '.github/workflows/desktop-client.yml');

const MACOS_JOBS = new Set([
  'postgres-macos',
  'package-macos-folder',
  'sign-macos',
  'pack-macos-folder',
  'macos-package',
  'macos-start',
  'release-macos',
]);

const NON_MACOS_JOBS = [
  'postgres',
  'package',
  'package-per-os',
  'client',
  'sign-client',
  'sign',
  'sign-per-os',
  'unsigned',
  'pack-per-os-archives',
  'windows-start',
  'per-os-start',
  'linux-start',
  'linux-container-start',
  'release',
];

function stripQuotes(s) {
  const t = s.trim();
  if (t.length >= 2 && ((t.startsWith("'") && t.endsWith("'")) || (t.startsWith('"') && t.endsWith('"')))) {
    return t.slice(1, -1);
  }
  return t;
}

function parseWorkflowJobs(text) {
  const jobs = new Map();
  const topPermissions = {};
  let section = '';
  let currentJob = null;
  let inNeedsList = false;
  let inJobPermissions = false;
  let inTopPermissions = false;
  let jobLines = [];

  const finishJob = () => {
    if (currentJob) {
      jobs.get(currentJob).raw = jobLines.join('\n');
    }
    currentJob = null;
    jobLines = [];
  };

  for (const rawLine of text.split(/\r?\n/)) {
    const stripped = rawLine.trim();
    if (!stripped || stripped.startsWith('#')) {
      if (currentJob) jobLines.push(rawLine);
      continue;
    }
    const indent = rawLine.length - rawLine.replace(/^ +/, '').length;
    if (indent === 0) {
      finishJob();
      inNeedsList = false;
      inJobPermissions = false;
      inTopPermissions = false;
      section = stripped.split(':', 1)[0].trim();
      if (section === 'permissions') inTopPermissions = true;
      continue;
    }
    if (section === 'permissions' && inTopPermissions && indent === 2 && stripped.includes(':')) {
      const idx = stripped.indexOf(':');
      topPermissions[stripped.slice(0, idx).trim()] = stripQuotes(stripped.slice(idx + 1));
      continue;
    }
    if (section !== 'jobs') continue;

    if (indent === 2 && stripped.endsWith(':')) {
      finishJob();
      currentJob = stripped.slice(0, -1).trim();
      jobs.set(currentJob, { needs: [], runsOn: '', environment: '', permissions: {}, raw: '' });
      inNeedsList = false;
      inJobPermissions = false;
      continue;
    }
    if (!currentJob) continue;
    jobLines.push(rawLine);
    const job = jobs.get(currentJob);

    if (indent === 4) {
      inNeedsList = false;
      inJobPermissions = false;
      const idx = stripped.indexOf(':');
      if (idx >= 0) {
        const k = stripped.slice(0, idx).trim();
        const v = stripped.slice(idx + 1).trim();
        if (k === 'needs') {
          if (!v) {
            inNeedsList = true;
          } else if (v.startsWith('[') && v.endsWith(']')) {
            job.needs = v.slice(1, -1).split(',').map(stripQuotes).filter(Boolean);
          } else {
            job.needs = [stripQuotes(v)];
          }
        } else if (k === 'runs-on') {
          job.runsOn = stripQuotes(v);
        } else if (k === 'environment') {
          job.environment = stripQuotes(v);
        } else if (k === 'permissions' && !v) {
          inJobPermissions = true;
        }
      }
    } else if (indent === 6) {
      if (inNeedsList && stripped.startsWith('- ')) {
        job.needs.push(stripQuotes(stripped.slice(2)));
      } else if (inJobPermissions && stripped.includes(':')) {
        const idx = stripped.indexOf(':');
        job.permissions[stripped.slice(0, idx).trim()] = stripQuotes(stripped.slice(idx + 1));
      }
    }
  }
  finishJob();
  return { topPermissions, jobs };
}

function transitiveNeeds(jobs, start) {
  const visited = new Set();
  const stack = [...jobs.get(start).needs];
  while (stack.length > 0) {
    const dep = stack.pop();
    if (visited.has(dep)) continue;
    assert.ok(jobs.has(dep), `Job ${start} references unknown dependency ${dep}`);
    visited.add(dep);
    stack.push(...jobs.get(dep).needs);
  }
  return visited;
}

function findMacosRunnerJobs(jobs) {
  const found = new Set();
  for (const [name, info] of jobs) {
    if (/macos/i.test(info.runsOn) || (/matrix\./i.test(info.runsOn) && /["'[\s:]macos-\d/i.test(info.raw))) {
      found.add(name);
    }
  }
  return found;
}

test('hnmo-package.yml decouples macOS from all Windows/Linux build, sign, and release jobs', () => {
  const raw = fs.readFileSync(packageWorkflowPath, 'utf8');
  const { topPermissions, jobs } = parseWorkflowJobs(raw);

  assert.deepEqual(topPermissions, { contents: 'read' });

  for (const m of raw.matchAll(/fromJSON\('([^']*)'\)/g)) {
    JSON.parse(m[1]);
  }

  const macosJobs = new Set([...MACOS_JOBS, ...findMacosRunnerJobs(jobs)]);
  for (const macJob of MACOS_JOBS) {
    assert.ok(jobs.has(macJob), `Expected macOS job ${macJob}`);
  }
  assert.deepEqual([...findMacosRunnerJobs(jobs)].sort(), ['macos-package', 'macos-start', 'postgres-macos']);

  for (const jobName of NON_MACOS_JOBS) {
    assert.ok(jobs.has(jobName), `Expected non-macOS job ${jobName}`);
    const closure = transitiveNeeds(jobs, jobName);
    const overlap = [...closure].filter((dep) => macosJobs.has(dep));
    assert.deepEqual(overlap, [], `${jobName} must not transitively depend on macOS jobs`);
  }

  assert.doesNotMatch(jobs.get('postgres').raw, /macos/i);
  assert.doesNotMatch(jobs.get('package-per-os').raw, /macos/i);
  assert.doesNotMatch(jobs.get('per-os-start').raw, /macos/i);
  assert.match(jobs.get('release').raw, /HNMO_SKIP_MACOS:\s*"1"/);
  assert.doesNotMatch(jobs.get('release').raw, /name:\s*HNMO-macos\b/);
  assert.doesNotMatch(jobs.get('release').raw, /files=\([^)]*HNMO-macos\.zip/);
  assert.equal(jobs.get('release').environment, 'release-signing');
  assert.deepEqual(jobs.get('release').permissions, { contents: 'write', 'id-token': 'write' });
  for (const [jname, jinfo] of jobs) {
    if (jname !== 'release' && jname !== 'release-macos') {
      assert.ok(!('id-token' in jinfo.permissions), `${jname} must not grant id-token`);
    }
  }

  const signMacos = jobs.get('sign-macos');
  assert.equal(signMacos.environment, 'release-signing');
  assert.match(signMacos.raw, /github\.ref == 'refs\/heads\/main'/);
  assert.match(signMacos.raw, /github\.event_name == 'push' \|\| github\.event_name == 'workflow_dispatch'/);
  assert.match(signMacos.raw, /--target macos/);

  const releaseMacos = jobs.get('release-macos');
  assert.equal(releaseMacos.environment, 'release-signing');
  assert.deepEqual(releaseMacos.permissions, { contents: 'write', 'id-token': 'write' });
  assert.match(releaseMacos.raw, /github\.ref == 'refs\/heads\/main'/);
  assert.match(releaseMacos.raw, /github\.event_name == 'push' \|\| github\.event_name == 'workflow_dispatch'/);
  assert.match(releaseMacos.raw, /HNMO_MACOS_ONLY:\s*"1"/);
  assert.match(releaseMacos.raw, /verify-macos-zip\.py --zip HNMO-macos\.zip --folder per-os\/macos\/HNMO/);
  assert.match(releaseMacos.raw, /publish-latest-macos\.sh/);
  assert.match(releaseMacos.raw, /per-os\/macos\/HNMO\/manifest\.json/);
  assert.match(releaseMacos.raw, /steps\.hub\.outcome == 'success' && steps\.hub\.outputs\.hub_accepted == 'true'/);
  assert.match(releaseMacos.raw, /mirror-macos-release\.sh/);
  assert.match(releaseMacos.raw, /steps\.hub\.outputs\.accepted_manifest_sha256/);
  const hubScript = fs.readFileSync(path.join(repoRoot, 'client/web/tools/hnmo/publish-latest-macos.sh'), 'utf8');
  const mirrorScript = fs.readFileSync(path.join(repoRoot, 'client/web/tools/hnmo/mirror-macos-release.sh'), 'utf8');
  const publishScript = fs.readFileSync(path.join(repoRoot, 'client/web/tools/hnmo/publish-latest.sh'), 'utf8');
  assert.match(hubScript, /publish-latest\.sh/);
  assert.match(hubScript, /--macos-manifest-sha256/);
  assert.match(hubScript, /--commit-sha/);
  assert.match(publishScript, /resp_commit_sha/);
  assert.match(mirrorScript, /gh release upload|release upload/);
  assert.match(mirrorScript, /--clobber/);
  assert.match(mirrorScript, /behind\|ahead\|diverged/);
  assert.match(mirrorScript, /accepted_manifest_sha256/);
  assert.match(mirrorScript, /verify-macos-zip\.py/);
  const relMacClosure = transitiveNeeds(jobs, 'release-macos');
  for (const dep of ['sign-macos', 'macos-package', 'macos-start']) {
    assert.ok(relMacClosure.has(dep), `release-macos must depend on ${dep}`);
  }
});

test('desktop-client.yml windows-x64 does not depend on macos job', () => {
  const raw = fs.readFileSync(desktopWorkflowPath, 'utf8');
  const { jobs } = parseWorkflowJobs(raw);
  const macosJobs = findMacosRunnerJobs(jobs);
  assert.deepEqual([...macosJobs].sort(), ['mac-intel-trial', 'macos']);
  const overlap = [...transitiveNeeds(jobs, 'windows-x64')].filter((dep) => macosJobs.has(dep));
  assert.deepEqual(overlap, []);
});

test('negative control catches transitive dependency on macOS job', () => {
  const fakeJobs = new Map([
    ['postgres-macos', { needs: [] }],
    ['package', { needs: ['postgres-macos'] }],
    ['release', { needs: ['package'] }],
  ]);
  assert.ok(transitiveNeeds(fakeJobs, 'release').has('postgres-macos'));
});
