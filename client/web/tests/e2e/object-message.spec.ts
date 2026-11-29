// NPC speech (ObjectMessage, C1 01): a balloon over the speaker, nothing in the chat window.
import { test, expect } from '@playwright/test';
import { enterWorld, expectNoPageErrors, chatText } from './helpers.js';

interface Bubble { id: number; name: string; kind: string; text: string; remainingMs: number }
interface Game {
  online: { characters: Map<number, { id: number; name: string; kind: string }>; connection: { dispatch(bytes: Uint8Array): void } };
  debug: { speechBubbles(): Bubble[] };
}

test('ObjectMessage shows a balloon over the NPC and does not touch the chat window', async ({ page }) => {
  test.setTimeout(240_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await enterWorld(page, 'test0');
  await page.evaluate(() => { void (window as unknown as { __game: { chat: unknown } }).__game.chat; });
  const npc = await page.waitForFunction(() => {
    const g = (window as unknown as { __game: Game }).__game;
    const found = [...g.online.characters.values()].find((c) => c.kind === 'npc');
    return found ? { id: found.id, name: found.name } : null;
  }, null, { timeout: 90_000 }).then((h) => h.jsonValue()) as { id: number; name: string };
  const before = await chatText(page);

  const text = 'Good luck on your adventure!';
  await page.evaluate(async ({ id, text }) => {
    const { write } = await import('/js/net/packets.js' as string) as { write(g: string, n: string, v: Record<string, unknown>): Uint8Array };
    const g = (window as unknown as { __game: Game }).__game;
    g.online.connection.dispatch(write('ServerToClient', 'ObjectMessage', { ObjectId: 0x8000 | id, Message: text }));
  }, { id: npc.id, text });

  const bubbles = await page.evaluate(() => (window as unknown as { __game: Game }).__game.debug.speechBubbles());
  const mine = bubbles.find((b) => b.id === npc.id);
  expect(mine?.text).toBe(text);
  expect(mine?.remainingMs).toBeGreaterThan(6000);
  expect(await chatText(page)).toBe(before);
  // The balloon is drawn once the NPC is near enough (label range); only check it when it is.
  if (await page.locator('.label-speech').count()) await expect(page.locator('.label-speech').first()).toContainText(text);
  await expectNoPageErrors(errors);
});
