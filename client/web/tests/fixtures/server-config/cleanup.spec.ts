import { expect, request, test as legacy, type APIRequestContext, type TestInfo } from '@playwright/test';
import { injectConfigFault, test } from '../../e2e/server-config-fixture.js';

const baseURL = process.env.HNMO_FIXTURE_URL!;
const entity = process.env.HNMO_FIXTURE_ENTITY!;
const fault = process.env.HNMO_FIXTURE_FAULT!;
const legacyMode = process.env.HNMO_FIXTURE_LEGACY === '1';

async function read(admin: APIRequestContext) {
  const response = await admin.get(`${baseURL}/${entity}`);
  expect(response.ok()).toBe(true);
  return await response.json() as { target: number; claimed: boolean } | { bosses: string[]; alive: boolean };
}

async function write(admin: APIRequestContext, state: Awaited<ReturnType<typeof read>>) {
  const response = await admin.put(`${baseURL}/${entity}`, { data: state });
  expect(response.ok(), 'state write accepted').toBe(true);
}

async function faultAfterWrite(info: TestInfo, state: Awaited<ReturnType<typeof read>>) {
  if (fault === 'claimed') {
    expect('claimed' in state && state.claimed, 'daily-kill was already claimed').toBe(false);
  }
  await injectConfigFault('setup', info);
  await injectConfigFault('timeout', info);
}

function changed(state: Awaited<ReturnType<typeof read>>) {
  if ('target' in state) return { ...state, target: 1 };
  return { bosses: [...state.bosses, 'e2e-test-boss'], alive: fault === 'timeout' };
}

if (legacyMode) {
  legacy('legacy cleanup relies on the test body and uses a fixed mission target', async ({ request: admin }, info) => {
    const initial = await read(admin);
    // The old mission applies the target outside its try block.
    await write(admin, changed(initial));
    if (entity === 'mission' && fault === 'setup') await injectConfigFault('setup', info);
    try {
      // The previous mission branch silently accepts a claimed account.
      if (fault !== 'claimed') await faultAfterWrite(info, initial);
    } finally {
      await write(admin, 'target' in initial ? { ...initial, target: 300 } : initial);
    }
  });
} else {
  test('fixture restores verified server state after the injected fault', async ({ request: admin, serverConfig }, info) => {
    const initial = await read(admin);
    serverConfig.register(async () => {
      const independent = await request.newContext({ timeout: 5_000 });
      try {
        if (JSON.stringify(await read(independent)) !== JSON.stringify(initial)) await write(independent, initial);
        expect(await read(independent)).toEqual(initial);
      } finally {
        await independent.dispose();
      }
    });
    if (fault === 'unchanged') return;
    if (fault === 'inflight') {
      const independent = await request.newContext({ timeout: 5_000 });
      const pending = serverConfig.write(async () => {
        try {
          await write(independent, changed(initial));
        } finally {
          await independent.dispose();
        }
      });
      await expect.poll(async () => 'target' in initial && (await admin.get(`${baseURL}/started`)).ok()).toBe(true);
      await injectConfigFault('timeout', info);
      await pending;
      return;
    }
    await serverConfig.write(async () => {
      await write(admin, changed(initial));
      await injectConfigFault('setup', info);
    });
    await faultAfterWrite(info, initial);
  });
}
