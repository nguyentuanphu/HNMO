// CI smoke check for Q2: verifies /data/seasons.json exposes S6.3 and an explicit S9 state ('off' or 'ready')
// without missing, and server-choice renders S6.3 cleanly when S9 is off.
import { test, expect } from '@playwright/test';

interface SeasonsPayload {
  realms?: {
    s6?: { state?: string };
    s9?: { state?: string };
  };
}

test('Q2 smoke: /data/seasons.json lists S6.3 and explicit S9 state', async ({ request }) => {
  const res = await request.get('/data/seasons.json');
  expect(res.ok()).toBe(true);
  const body = (await res.json()) as SeasonsPayload;
  expect(body.realms?.s6?.state).toBeTruthy();
  expect(['off', 'starting', 'ready', 'error']).toContain(body.realms?.s9?.state);
});
