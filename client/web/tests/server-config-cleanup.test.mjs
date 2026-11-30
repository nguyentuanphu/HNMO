import assert from 'node:assert/strict';
import { execFile } from 'node:child_process';
import { once } from 'node:events';
import { mkdtemp, rm } from 'node:fs/promises';
import { createServer } from 'node:http';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';

const cli = fileURLToPath(new URL('../node_modules/@playwright/test/cli.js', import.meta.url));
const config = fileURLToPath(new URL('./fixtures/server-config/playwright.config.ts', import.meta.url));

function runPlaywright(env, output) {
  return new Promise((resolve, reject) => {
    execFile(process.execPath, [cli, 'test', '--config', config, '--output', output], { env, timeout: 25_000 }, (error, stdout, stderr) => {
      if (error && typeof error.code !== 'number') return reject(error);
      resolve({ status: error?.code ?? 0, text: stdout + stderr });
    });
  });
}

async function exercise(entity, fault, legacy, rejectRestore = false) {
  const initial = entity === 'mission' ? { target: 37, claimed: fault === 'claimed' } : { bosses: ['existing-boss'], alive: false };
  let current = initial;
  let writes = 0;
  const writeOrder = [];
  const server = createServer(async (request, response) => {
    if (request.url === '/started') {
      response.writeHead(writes ? 200 : 404).end();
      return;
    }
    if (request.url !== `/${entity}`) {
      response.writeHead(404).end();
      return;
    }
    if (request.method === 'PUT') {
      const parts = [];
      for await (const chunk of request) parts.push(chunk);
      writes++;
      if (rejectRestore && writes === 2) {
        response.writeHead(500).end();
        return;
      }
      const next = JSON.parse(Buffer.concat(parts).toString());
      if (fault === 'inflight' && writes === 1) {
        await new Promise(resolve => setTimeout(resolve, 600));
      }
      current = next;
      if (fault === 'inflight') writeOrder.push(current.target);
    }
    response.writeHead(200, { 'content-type': 'application/json' }).end(JSON.stringify(current));
  });
  const output = await mkdtemp(join(tmpdir(), 'hnmo-server-config-'));
  try {
    server.listen(0, '127.0.0.1');
    await once(server, 'listening');
    const result = await runPlaywright({
      ...process.env,
      HNMO_FIXTURE_URL: `http://127.0.0.1:${server.address().port}`,
      HNMO_FIXTURE_ENTITY: entity,
      HNMO_FIXTURE_FAULT: fault,
      HNMO_FIXTURE_LEGACY: legacy ? '1' : '0',
      HNMO_E2E_CONFIG_FAULT: fault === 'inflight' ? 'timeout' : fault,
    }, output);
    return { ...result, initial, current, writes, writeOrder };
  } finally {
    server.closeAllConnections();
    await new Promise(resolve => server.close(resolve));
    await rm(output, { recursive: true, force: true });
  }
}

const cases = [
  ['mission', 'timeout', /Test timeout of 1ms exceeded/, true],
  ['world-boss', 'timeout', /Test timeout of 1ms exceeded/, true],
  ['mission', 'setup', /Injected setup failure after confirmed save/, true],
  ['world-boss', 'setup', /Injected setup failure after confirmed save/, false],
  ['mission', 'claimed', /daily-kill was already claimed/, true],
];

for (const [entity, fault, expected, legacyLeaks] of cases) {
  test(`${entity}: ${fault} before and after independent cleanup`, async () => {
    const baseline = await exercise(entity, fault, true);
    assert.equal(baseline.status, fault === 'claimed' ? 0 : 1, baseline.text);
    assert.equal(JSON.stringify(baseline.current) !== JSON.stringify(baseline.initial), legacyLeaks, baseline.text);
    const patched = await exercise(entity, fault, false);
    assert.equal(patched.status, 1, patched.text);
    assert.match(patched.text, expected);
    assert.match(patched.text, /restored and verified/);
    assert.deepEqual(patched.current, patched.initial);
    assert.equal(patched.writes, 2);
  });
}

test('restore errors fail the run and remain visible alongside the setup failure', async () => {
  const result = await exercise('mission', 'setup', false, true);
  assert.equal(result.status, 1, result.text);
  assert.match(result.text, /state write accepted/);
  assert.match(result.text, /Injected setup failure/);
  assert.doesNotMatch(result.text, /restored and verified/);
  assert.notDeepEqual(result.current, result.initial);
});

test('restore is a no-op when the snapshot is already present', async () => {
  const result = await exercise('mission', 'unchanged', false);
  assert.equal(result.status, 0, result.text);
  assert.match(result.text, /restored and verified/);
  assert.deepEqual(result.current, result.initial);
  assert.equal(result.writes, 0);
});

test('restore waits for an in-flight admin write when the test times out', async () => {
  const result = await exercise('mission', 'inflight', false);
  assert.equal(result.status, 1, result.text);
  assert.match(result.text, /Test timeout of 1ms exceeded/);
  assert.match(result.text, /restored and verified/);
  assert.deepEqual(result.current, result.initial);
  assert.deepEqual(result.writeOrder, [1, 37]);
});
