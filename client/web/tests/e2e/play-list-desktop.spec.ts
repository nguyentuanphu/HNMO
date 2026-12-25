import { expect, test } from '@playwright/test';
import net from 'node:net';

/**
 * Desktop client play-list checks (first 3 steps: Log in, Warp, Fight) driven via
 * the desktop client's local control socket (`MU_CONTROL_SOCKET`).
 *
 * Skipped unless `MU_CONTROL_SOCKET` points to a running desktop client's control socket.
 */
const CONTROL_SOCKET = process.env.MU_CONTROL_SOCKET?.trim() ?? '';
const ACCOUNT = process.env.HNMO_DESKTOP_ACCOUNT?.trim() || 'test6';
const PASSWORD = process.env.HNMO_DESKTOP_PASSWORD?.trim() || ACCOUNT;
const SERVER_NAME = process.env.HNMO_DESKTOP_SERVER?.trim() || 'Season 6.3';

async function sendControlCommand(
  socketPath: string,
  cmd: string,
  args: Record<string, unknown> = {},
): Promise<Record<string, unknown>> {
  return await new Promise((resolve, reject) => {
    const client = net.createConnection(socketPath);
    let buffer = '';
    const id = `${cmd}-${Date.now()}-${Math.random().toString(36).slice(2, 8)}`;
    const timer = setTimeout(() => {
      client.destroy();
      reject(new Error(`Desktop control command '${cmd}' timed out`));
    }, 65_000);

    client.on('connect', () => {
      client.write(`${JSON.stringify({ id, cmd, ...args })}\n`, 'utf8');
    });

    client.on('data', (chunk) => {
      buffer += chunk.toString('utf8');
      const lines = buffer.split(/\r?\n/);
      buffer = lines.pop() ?? '';
      for (const line of lines) {
        if (!line.trim()) continue;
        try {
          const msg = JSON.parse(line) as Record<string, unknown>;
          if (msg.id === id && msg.type !== 'progress') {
            clearTimeout(timer);
            client.end();
            resolve(msg);
            return;
          }
        } catch {
          // Wait for complete JSON line.
        }
      }
    });

    client.on('error', (err) => {
      clearTimeout(timer);
      reject(err);
    });
  });
}

test.describe('Desktop Play List (first 3 steps via MU_CONTROL_SOCKET)', () => {
  test.skip(!CONTROL_SOCKET, 'Set MU_CONTROL_SOCKET to a running desktop client control socket to run desktop play-list checks.');

  test('1. Log in, 3. Warp, and 4. Fight on desktop client', async () => {
    const ping = await sendControlCommand(CONTROL_SOCKET, 'ping');
    expect(ping.ok).toBe(true);

    // Step 1: Log in and enter world with the first character.
    const login = await sendControlCommand(CONTROL_SOCKET, 'login', {
      account: ACCOUNT,
      password: PASSWORD,
      server: SERVER_NAME,
    });
    expect(login.ok, `login failed: ${JSON.stringify(login)}`).toBe(true);

    // Step 2 (guard): create-char must refuse a character name already in the list before sending to server.
    const existingChars = Array.isArray(login.characters) ? (login.characters as Array<Record<string, unknown>>) : [];
    const firstExistingName = typeof existingChars[0]?.name === 'string' ? existingChars[0].name : '';
    if (firstExistingName) {
      const dupCreate = await sendControlCommand(CONTROL_SOCKET, 'create-char', { name: firstExistingName });
      expect(dupCreate.ok, `duplicate create-char should fail: ${JSON.stringify(dupCreate)}`).toBe(false);
    }

    const selectChar = await sendControlCommand(CONTROL_SOCKET, 'select-char', { slot: 1 });
    expect(selectChar.ok, `select-char failed: ${JSON.stringify(selectChar)}`).toBe(true);

    const stateAfterLogin = await sendControlCommand(CONTROL_SOCKET, 'state');
    expect(stateAfterLogin.ok).toBe(true);

    // Step 3: Warp to Devias (map 2) and back to Lorencia (map 0).
    const warpDevias = await sendControlCommand(CONTROL_SOCKET, 'warp', { map: 'Devias' });
    expect(warpDevias.ok, `warp Devias failed: ${JSON.stringify(warpDevias)}`).toBe(true);

    const warpLorencia = await sendControlCommand(CONTROL_SOCKET, 'warp', { map: 'Lorencia' });
    expect(warpLorencia.ok, `warp Lorencia failed: ${JSON.stringify(warpLorencia)}`).toBe(true);

    // Step 4: Find a nearby monster and attack it.
    const nearby = await sendControlCommand(CONTROL_SOCKET, 'nearby');
    expect(nearby.ok).toBe(true);
    const monsters = Array.isArray(nearby.monsters) ? (nearby.monsters as Array<Record<string, unknown>>) : [];
    expect(monsters.length).toBeGreaterThan(0);

    const target = monsters[0]!;
    const attack = await sendControlCommand(CONTROL_SOCKET, 'attack', { target: target.id });
    expect(attack.ok, `attack failed: ${JSON.stringify(attack)}`).toBe(true);
  });
});
