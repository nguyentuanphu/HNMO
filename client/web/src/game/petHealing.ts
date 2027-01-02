// The pet trainer's "Restore life (durability)", as the desktop has it (npcBreeder.cpp, ShowTrainerRecoverDialog): the
// price for the worn Dark Horse and Dark Raven, and the repair of the one the player chooses. The server takes the
// price it works out itself (ItemRepairAction); the texts here only say it beforehand.

import { localizedTable } from '../i18n.js';
import { Equipment, type Item } from './inventory.js';
import { calcRepairCost, itemValue, maxDurability } from './itemValue.js';
import { format } from './mixRecipes.js';
import type { PacketValues } from '../net/packets.js';

const STORAGE_INVENTORY = 0;
/** How long the trainer waits for the levels of the pets, which only the server knows. */
const ANSWER_WAIT_MS = 3000;

const TEXT = localizedTable({
  choose: 'Select the pet to recover life', close: 'Close', notEquipped: 'Pet is not equipped.', healthy: 'Life has been recovered',
  price: '%s zen is required to recover life.', lacking: '%s zen is lacking to recover life.',
});

/** The two pets the trainer heals: PetType of the packets, and where they are worn. */
const PETS = [
  { name: 'Dark Horse', type: 1, slot: Equipment.PET, number: 4 },
  { name: 'Dark Raven', type: 0, slot: Equipment.LEFT_HAND, number: 5 },
] as const;

export interface PetHealingOptions {
  items: ReadonlyMap<number, Item>;
  money: () => number;
  send: (name: string, fields: PacketValues) => void;
  onPacket: (listener: (bytes: Uint8Array) => void) => () => void;
  choose: (title: string, options: { label: string; lines: readonly string[] }[], closeLabel: string) => Promise<number | null>;
  waitMs?: number;
}

/** What the trainer takes for the pet's lost life (CalcRecoveryZen): 0 when nothing is lost. */
export function petHealingPrice(item: Item, petLevel: number): number {
  const max = maxDurability(item);
  return item.durability >= max ? 0 : calcRepairCost(itemValue(item, 2, petLevel), item.durability, max, true, false);
}

/** Asks which pet to heal and sends the repair. The caller closes the conversation. */
export async function healPetAtTrainer(options: PetHealingOptions): Promise<void> {
  const worn = PETS.map((pet) => {
    const item = options.items.get(pet.slot);
    return item?.group === 13 && item.number === pet.number ? item : null;
  });
  const levels = await petLevels(options, worn);
  const prices = PETS.map((_, i) => {
    const item = worn[i], level = levels.get(PETS[i].type);
    return item && level !== undefined ? petHealingPrice(item, level) : null;
  });
  const line = (price: number | null): string => {
    if (price === null) return TEXT.notEquipped;
    if (price === 0) return TEXT.healthy;
    const missing = price - options.money();
    return missing > 0 ? format(TEXT.lacking, missing.toLocaleString('en-US')) : format(TEXT.price, price.toLocaleString('en-US'));
  };
  const choice = await options.choose(TEXT.choose, PETS.map((pet, i) => ({ label: pet.name, lines: [line(prices[i])] })), TEXT.close);
  if (choice === null) return;
  const price = prices[choice];
  if (price && price <= options.money()) options.send('RepairItemRequest', { ItemSlot: PETS[choice].slot, IsSelfRepair: false });
}

/** The levels of the worn pets (PetInfoResponse), by PetType; a pet the server doesn't answer for is left out. */
function petLevels(options: PetHealingOptions, worn: readonly (Item | null)[]): Promise<Map<number, number>> {
  const levels = new Map<number, number>();
  const asked = PETS.filter((_, i) => worn[i]);
  if (asked.length === 0) return Promise.resolve(levels);
  return new Promise((resolve) => {
    const finish = (): void => { clearTimeout(timer); stop(); resolve(levels); };
    const timer = setTimeout(finish, options.waitMs ?? ANSWER_WAIT_MS);
    const stop = options.onPacket((bytes) => {
      if (bytes[0] !== 0xc1 || bytes[2] !== 0xa9 || bytes.length < 13 || bytes[4] !== STORAGE_INVENTORY) return;
      levels.set(bytes[3], Math.max(1, bytes[6]));
      if (asked.every((pet) => levels.has(pet.type))) finish();
    });
    for (const pet of asked) options.send('PetInfoRequest', { Pet: pet.type, Storage: STORAGE_INVENTORY, ItemSlot: pet.slot });
  });
}
