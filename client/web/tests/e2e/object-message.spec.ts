// NPC speech (ObjectMessage, C1 01): a balloon over the speaker, nothing in the chat window.
import { test, expect, type Page } from '@playwright/test';
import { enterWorld, expectNoPageErrors, chatText } from './helpers.js';

interface Bubble { id: number; name: string; kind: string; lines: string[]; text: string; remainingMs: number }
interface Game {
  mapNumber: number | null;
  camera: import('three').PerspectiveCamera;
  online: {
    hero: { name: string; cell: { x: number; y: number } };
    characters: Map<number, { id: number; name: string; kind: string; monsterNumber: number | null; cell: { x: number; y: number }; pickBounds(box: import('three').Box3): import('three').Box3 }>;
    connection: { dispatch(bytes: Uint8Array): void };
    say(text: string): void;
    walkTo(cell: { x: number; y: number }): boolean;
  };
  debug: { speechBubbles(): Bubble[]; lastPick: { seq: number; id: number | null; kind: string | null } | null };
}

/** The game's label range (main.ts LABEL_RANGE_CELLS): a balloon is only drawn over a speaker this near the hero. */
const LABEL_RANGE = 18;

async function nearestNpc(page: Page): Promise<{ id: number; name: string }> {
  return await page.waitForFunction((range) => {
    const g = (window as unknown as { __game: Game }).__game;
    const hero = g.online?.hero;
    if (!hero) return null;
    let best: { id: number; name: string; d: number } | null = null;
    for (const c of g.online.characters.values()) {
      if (c.kind !== 'npc') continue;
      const d = Math.hypot(c.cell.x - hero.cell.x, c.cell.y - hero.cell.y);
      if (d <= range && (!best || d < best.d)) best = { id: c.id, name: c.name, d };
    }
    return best ? { id: best.id, name: best.name } : null;
  }, LABEL_RANGE, { timeout: 90_000 }).then((h) => h.jsonValue()) as { id: number; name: string };
}

/** Feeds the page a server C1 01 for an object, as the connection would deliver it. */
/**
 * Feeds the game ObjectMessage packets as if the server sent them, all in one go, and returns the balloon's remaining
 * lifetime read right after: on a slow test machine a page round trip can take longer than a balloon lives (7 s).
 */
function dispatchObjectMessage(page: Page, id: number, text: string | string[]): Promise<number> {
  return page.evaluate(async ({ id: objectId, texts }) => {
    const { write } = await import('/js/net/packets.js' as string) as { write(g: string, n: string, v: Record<string, unknown>): Uint8Array };
    const g = (window as unknown as { __game: Game }).__game;
    for (const message of texts) g.online.connection.dispatch(write('ServerToClient', 'ObjectMessage', { ObjectId: 0x8000 | objectId, Message: message }));
    return g.debug.speechBubbles().find((b) => b.id === objectId)?.remainingMs ?? 0;
  }, { id, texts: Array.isArray(text) ? text : [text] });
}

const bubbleOf = (page: Page, id: number) =>
  page.evaluate((objectId) => (window as unknown as { __game: Game }).__game.debug.speechBubbles().find((b) => b.id === objectId) ?? null, id);

test('ObjectMessage shows a balloon over the NPC and does not touch the chat window', async ({ page }) => {
  test.setTimeout(240_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await enterWorld(page, 'test0');
  const npc = await nearestNpc(page); // inside the label range, so its balloon is drawn
  const before = await chatText(page);

  const text = `Good luck on your adventure! #${npc.id}`;
  const label = page.locator('.label-speech').filter({ hasText: text });
  await expect(label, 'no balloon with this text before the message').toHaveCount(0);
  expect(await bubbleOf(page, npc.id)).toBeNull();

  const lifetime = await dispatchObjectMessage(page, npc.id, text);
  expect(lifetime).toBeGreaterThan(6000);

  // The balloon and its label read together in the page while it lives (7 s): on a slow runner the round trips of the
  // checks below took longer than that (CI run 47107911077 shard 7).
  const shown = await page.waitForFunction(({ id, t }) => {
    const bubble = (window as unknown as { __game: Game }).__game.debug.speechBubbles().find((b) => b.id === id);
    const labels = [...document.querySelectorAll<HTMLElement>('.label-speech')].filter((l) => l.textContent?.includes(t));
    return bubble && labels.length > 0 ? { text: bubble.text, kind: bubble.kind, labels: labels.length, visible: labels[0].getClientRects().length > 0 } : null;
  }, { id: npc.id, t: text }, { timeout: 7_000, polling: 100 }).then((h) => h.jsonValue());
  expect(shown).toEqual({ text, kind: 'npc', labels: 1, visible: true });
  expect(await chatText(page)).toBe(before);
  await expectNoPageErrors(errors);
});

test('two lines: the second message stacks under the first; both are in the balloon', async ({ page }) => {
  test.setTimeout(240_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await enterWorld(page, 'test0');
  const npc = await nearestNpc(page);
  const first = `First line ${npc.id}`;
  const second = `Second line ${npc.id}`;

  // Both in one go: two page round trips could be further apart than a balloon lives, and the second would start a new one.
  await dispatchObjectMessage(page, npc.id, [first, second]);

  // The balloon's lines and its label, read together in the page while the balloon lives (on a slow runner two page
  // round trips can outlast it).
  const shown = await page.waitForFunction(({ id, lines }) => {
    const bubble = (window as unknown as { __game: Game }).__game.debug.speechBubbles().find((b) => b.id === id);
    const labels = [...document.querySelectorAll<HTMLElement>('.label-speech')].filter((l) => lines.every((line) => l.textContent?.includes(line)));
    return bubble && labels.length > 0 ? { lines: bubble.lines, labels: labels.length, visible: labels[0].getClientRects().length > 0 } : null;
  }, { id: npc.id, lines: [first, second] }, { timeout: 7_000, polling: 100 }).then((h) => h.jsonValue());
  expect(shown).toEqual({ lines: [first, second], labels: 1, visible: true });
  await expectNoPageErrors(errors);
});

test('the balloon expires: gone from the list and from the page after its lifetime', async ({ page }) => {
  test.setTimeout(240_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await enterWorld(page, 'test0');
  const npc = await nearestNpc(page);
  const text = `Short ${npc.id}`;
  const label = page.locator('.label-speech').filter({ hasText: text });

  const lifetime = await dispatchObjectMessage(page, npc.id, text);
  expect(lifetime).toBeGreaterThan(6000);
  await expect(label).toHaveCount(1, { timeout: 3_000 });

  // Each poll is a page round trip, which can take seconds on a slow machine: room for a few after the lifetime.
  await expect.poll(() => bubbleOf(page, npc.id), { timeout: lifetime + 30_000, intervals: [250] }).toBeNull();
  await expect(label).toHaveCount(0, { timeout: 3_000 });
  await expectNoPageErrors(errors);
});

test('leaving the map while a balloon is open removes it (no balloon over the next map\'s objects)', async ({ page }) => {
  test.setTimeout(300_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await enterWorld(page, 'testgm'); // the game master account can /move
  const npc = await nearestNpc(page);
  const text = `Leaving ${npc.id}`;
  const label = page.locator('.label-speech').filter({ hasText: text });
  await dispatchObjectMessage(page, npc.id, text);
  await expect(label).toHaveCount(1, { timeout: 3_000 });

  const map = await page.evaluate(() => (window as unknown as { __game: Game }).__game.mapNumber);
  const other = map === 2 ? 0 : 2; // Devias, or Lorencia when already there
  await page.evaluate((m) => {
    const g = (window as unknown as { __game: Game }).__game;
    g.online.say(`/move ${g.online.hero.name} ${m}`);
  }, other);
  await expect.poll(() => page.evaluate(() => (window as unknown as { __game: Game }).__game.mapNumber), { timeout: 60_000 }).toBe(other);

  await expect(label).toHaveCount(0, { timeout: 5_000 });
  // The old NPC's id may belong to another object on the new map: it must not carry the old balloon.
  expect((await page.evaluate(() => (window as unknown as { __game: Game }).__game.debug.speechBubbles())).some((b) => b.text === text)).toBe(false);
  if (other !== 0) {
    await page.evaluate(() => { const g = (window as unknown as { __game: Game }).__game; g.online.say(`/move ${g.online.hero.name} 0`); });
    await expect.poll(() => page.evaluate(() => (window as unknown as { __game: Game }).__game.mapNumber), { timeout: 60_000 }).toBe(0);
  }
  await expectNoPageErrors(errors);
});

test('a real click on an NPC that answers with C1 01 shows its balloon (the server\'s own reply)', async ({ page }) => {
  test.setTimeout(300_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  // A low-level account: Leo resets a character of level 350 or more for real, and the reset's warp home clears
  // every balloon, so testgm (level 400) never saw one. Below 350 Leo only says so (C1 01), with no side effects.
  await enterWorld(page, 'test0');
  // Leo the Helper (371) in Lorencia answers with a spoken line (ObjectMessage), not a window.
  if (await page.evaluate(() => (window as unknown as { __game: Game }).__game.mapNumber) !== 0) {
    await page.evaluate(() => (window as unknown as { __game: Game }).__game.online.say('/move lorencia'));
    await expect.poll(() => page.evaluate(() => (window as unknown as { __game: Game }).__game.mapNumber), { timeout: 60_000 }).toBe(0);
  }
  await page.evaluate(() => (window as unknown as { __game: Game }).__game.online.walkTo({ x: 133, y: 126 }));
  const npcId = await page.waitForFunction(() => {
    const g = (window as unknown as { __game: Game }).__game;
    return [...g.online.characters.values()].find((c) => c.kind === 'npc' && c.monsterNumber === 371)?.id ?? null;
  }, null, { timeout: 90_000 }).then((h) => h.jsonValue()) as number;

  // The NPC must be on screen and nothing (HUD, window) may cover its centre, or the canvas never gets the click:
  // look for such a point, click it, and check the game's own pick was this NPC; try again if the camera was still moving.
  const clickNpc = async (id: number): Promise<number | null> => {
    const point = await page.evaluate(async (npc) => {
      const THREE = await import('three');
      const g = (window as unknown as { __game: Game }).__game;
      const character = g.online.characters.get(npc);
      if (!character) return null;
      const box = new THREE.Box3();
      character.pickBounds(box);
      const c = box.getCenter(new THREE.Vector3()).project(g.camera);
      const rect = document.querySelector('#view')!.getBoundingClientRect();
      const x = rect.left + ((c.x + 1) / 2) * rect.width;
      const y = rect.top + ((1 - c.y) / 2) * rect.height;
      const top = document.elementFromPoint(x, y);
      return top && top === document.querySelector('#view') ? { x, y } : null;
    }, id);
    if (!point) return null;
    await page.mouse.click(point.x, point.y);
    return page.evaluate(() => (window as unknown as { __game: Game }).__game.debug.lastPick?.id ?? null);
  };
  // The game's own pick was this NPC, and the server's reply (not a dispatched one) put a balloon over it.
  await expect.poll(() => clickNpc(npcId), { timeout: 30_000, intervals: [500, 1_000, 2_000] }).toBe(npcId);
  // The first click may only walk the hero or be swallowed while the map loads: click again until the NPC speaks.
  // The balloon and its label are read together in the page: a later second read can come after the balloon's 7 s.
  const spoken = () => page.evaluate((id) => {
    const bubble = (window as unknown as { __game: Game }).__game.debug.speechBubbles().find((b) => b.id === id);
    if (!bubble) return '';
    const labels = [...document.querySelectorAll<HTMLElement>('.label-speech')].filter((l) => l.textContent?.includes(bubble.text));
    return labels.length === 1 ? bubble.text : '';
  }, npcId);
  let text = '';
  await expect.poll(async () => {
    text = await spoken();
    if (!text) {
      await clickNpc(npcId);
      text = await page.waitForFunction((id) => (window as unknown as { __game: Game }).__game.debug.speechBubbles().some((b) => b.id === id), npcId, { timeout: 5_000, polling: 100 }).then(() => spoken(), () => '');
    }
    return text;
  }, { timeout: 45_000, intervals: [1_000, 2_000, 3_000] }).not.toBe('');
  await expectNoPageErrors(errors);
});
