// A collecting pet picks up zen (PetActionCollecter): the game master gets a Panda (/item 13 80), wears it
// in the helper slot, and a real zen drop next to the hero makes the Panda fly to it, ask the server for
// it (PickupItemRequest), remove the drop from the ground, and raise the hero's zen balance once.
import { test, expect, type Page } from '@playwright/test';
import { enterWorld, ensureLorenciaSafeZone, expectNoPageErrors } from './helpers.js';

interface PetGame {
  mapNumber: number;
  hero: {
    name: string;
    cell: { x: number; y: number };
    companions: { kind: string; position: { x: number; y: number } }[];
  };
  inventory: {
    items: Map<number, { group: number; number: number }>;
    money: number;
    pendingMove: unknown;
    move(a: number, b: number, c: number, d: number): void;
    dropToGround(slot: number, cell: { x: number; y: number }): void;
  };
  ground: {
    drops: Map<number, { id: number; zen: number; item: { group: number; number: number } | null }>;
    pickUp(drop: unknown): void;
  };
  online: {
    say(text: string): void;
  };
  connection: {
    send(group: string, name: string, fields: Record<string, unknown>): void;
    onPacket(fn: (bytes: Uint8Array) => void): () => void;
  };
}
type Win = Window & {
  __game: PetGame;
  __pickups: number[];
  __zenDrops: { id: number; amount: number }[];
};
const game = <T>(page: Page, f: (g: PetGame) => T) => page.evaluate(`(${f.toString()})(window.__game)`) as Promise<T>;
const OPEN = { timeout: 60_000 };

test('a Panda picks up zen next to the hero', async ({ page }) => {
  test.setTimeout(6 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  await enterWorld(page, 'testgm');
  await ensureLorenciaSafeZone(page);

  const isPanda = (g: PetGame) => { const it = g.inventory.items.get(8); return !!it && it.group === 13 && it.number === 80; };
  if (!(await game(page, isPanda))) {
    const old = await game(page, (g) => g.inventory.items.has(8));
    if (old) {
      // Something else is worn there: into the bag first, before the Panda comes. The game master's bag can have
      // room for one big item only (the demo's testgm wears a 2x2 Fenrir and has one 2x2 gap): the Panda,
      // picked up first, took that gap and the worn item had nowhere to go.
      const free = await page.evaluate(async () => {
        const { BAG } = await import('/js/game/inventory.js' as string) as { BAG: unknown };
        const inventory = (window as unknown as { __game: { inventory: { items: Map<number, unknown>; firstEmptySlot(s: unknown, g: unknown, i: unknown): number | null; move(a: number, b: number, c: number, d: number): void } } }).__game.inventory;
        const free = inventory.firstEmptySlot(inventory.items, BAG, inventory.items.get(8));
        if (free !== null) inventory.move(0, 8, 0, free);
        return free;
      });
      expect(free, 'the bag has room for the item worn in the helper slot').not.toBeNull();
      await expect.poll(() => game(page, (g) => !g.inventory.items.has(8) && g.inventory.pendingMove === null), OPEN).toBe(true);
    }
    // A fresh Panda from the game master's command, picked up with a single pickUp call and worn in slot 8.
    // All in the page, with no round trips between the command, the drop and the pickup: a drop lies 20 s on the
    // ground, and on a slow test machine one page round trip took longer than that (the drop was gone when picked up).
    // A drop that went anyway is asked for again, a few times.
    const inBag = await page.evaluate(async () => {
      const g = (window as unknown as Win).__game;
      const sleep = (ms: number) => new Promise((resolve) => setTimeout(resolve, ms));
      const pandaInBag = () => [...g.inventory.items].some(([slot, it]) => slot >= 12 && it.group === 13 && it.number === 80);
      for (let attempt = 0; attempt < 4 && !pandaInBag(); attempt++) {
        const seen = new Set(g.ground.drops.keys());
        g.online.say('/item 13 80');
        let picked = false;
        for (let waited = 0; waited < 15_000 && !pandaInBag(); waited += 100) {
          const drop = [...g.ground.drops.values()].find((d) => !seen.has(d.id) && d.item?.group === 13 && d.item.number === 80);
          if (drop && !picked) { g.ground.pickUp(drop); picked = true; }
          if (picked && !drop) picked = false; // gone (picked up, or expired): the bag tells which
          await sleep(100);
        }
      }
      return pandaInBag();
    });
    expect(inBag, 'a Panda from /item 13 80 picked up into the bag').toBe(true);
    await game(page, (g) => { const slot = [...g.inventory.items].find(([s, it]) => s >= 12 && it.group === 13 && it.number === 80)![0]; g.inventory.move(0, slot, 0, 8); });
    await expect.poll(() => game(page, isPanda), OPEN).toBe(true);
  }
  await expect.poll(() => game(page, (g) => g.hero.companions.map((c) => c.kind)), OPEN).toContain('panda');

  if (await game(page, (g) => g.inventory.money) > 1_900_000_000) {
    await game(page, (g) => g.online.say(`/setmoney ${g.hero.name} 1000000`));
    await expect.poll(() => game(page, (g) => g.inventory.money), OPEN).toBe(1_000_000);
  }

  // Record PickupItemRequest packets and real MoneyDroppedExtended packets from here on.
  await page.evaluate(async () => {
    const { read } = await import('/js/net/packets.js' as string) as { read<T>(g: string, n: string, b: Uint8Array): T };
    const w = window as unknown as Win;
    w.__pickups = [];
    w.__zenDrops = [];
    const connection = w.__game.connection;
    const send = connection.send.bind(connection);
    connection.send = (group, name, fields) => { if (name === 'PickupItemRequest') w.__pickups.push(Number(fields.ItemId)); return send(group, name, fields); };
    connection.onPacket((bytes) => {
      if (bytes[0] === 0xc1 && bytes[2] === 0x2f) {
        const p = read<{ Id: number; Amount: number }>('ServerToClient', 'MoneyDroppedExtended', bytes);
        w.__zenDrops.push({ id: p.Id & 0x7fff, amount: p.Amount });
      }
    });
  });

  const moneyBefore = await game(page, (g) => g.inventory.money);

  // Drop Box of Luck (14/11 +0, 50% chance to drop real zen via ItemBoxDroppedPlugIn) until a real zen drop appears.
  for (let attempt = 0; attempt < 15; attempt++) {
    if (await page.evaluate(() => (window as unknown as Win).__zenDrops.length > 0)) break;
    const seen = await game(page, (g) => [...g.ground.drops.keys()]);
    await game(page, (g) => g.online.say('/item 14 11'));
    await expect.poll(() => page.evaluate((prev) => {
      const g = (window as unknown as Win).__game;
      const drop = [...g.ground.drops.values()].find((d) => !prev.includes(d.id) && d.item?.group === 14 && d.item.number === 11);
      if (!drop) return false;
      g.ground.pickUp(drop);
      return true;
    }, seen), OPEN).toBe(true);
    await expect.poll(() => game(page, (g) => [...g.inventory.items].some(([s, it]) => s >= 12 && it.group === 14 && it.number === 11)), OPEN).toBe(true);
    const boxSlot = await game(page, (g) => [...g.inventory.items].find(([s, it]) => s >= 12 && it.group === 14 && it.number === 11)![0]);
    await page.evaluate((slot) => { const g = (window as unknown as Win).__game; g.inventory.dropToGround(slot, g.hero.cell); }, boxSlot);
    await expect.poll(() => page.evaluate((slot) => !(window as unknown as Win).__game.inventory.items.has(slot), boxSlot), OPEN).toBe(true);
    await page.waitForTimeout(400);
  }

  await expect.poll(() => page.evaluate(() => (window as unknown as Win).__zenDrops.length), OPEN).toBeGreaterThan(0);
  const zenDrop = await page.evaluate(() => (window as unknown as Win).__zenDrops[0]);
  await expect.poll(() => page.evaluate(() => (window as unknown as Win).__pickups), OPEN).toContain(zenDrop.id);
  await expect.poll(() => page.evaluate((id) => (window as unknown as Win).__game.ground.drops.has(id), zenDrop.id), OPEN).toBe(false);
  await expect.poll(() => game(page, (g) => g.inventory.money), OPEN).toBe(moneyBefore + zenDrop.amount);
  await page.screenshot({ path: 'test-results/pet-zen.png' });
  await expectNoPageErrors(errors);
});
