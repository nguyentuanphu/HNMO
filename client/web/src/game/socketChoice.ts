// The choice of a socket when a seed sphere is attached or destroyed, as the desktop client has it
// (UI/Inventory/SocketListSelection.cpp and CMixInventory::PrepareSocketMix): the list shows the sockets of the
// recipe's first item, nothing is chosen until the player clicks one, and another item or another change of its
// sockets clears the choice.

import { SOCKET_EMPTY } from './socketBytes.js';

/** Why no request may be sent; the mix window has the text of each. */
export type SocketProblem = 'sameSphere' | 'selectSocket' | 'alreadyApplied' | 'selectDestructible' | 'nothingToDestroy';

const MAX_SOCKET_OPTION = 50;
const WINGS_GROUP = 12;
const FIRST_SEED_SPHERE = 100;
/** The first seed of each of the six elements (CSocketItemMgr::GetSeedShpereSeedID). */
const FIRST_SEEDS = [0, 10, 16, 21, 29, 34];

/** The seed of a socket's byte; null for an empty socket. */
export const seedOf = (socket: number): number | null => (socket === SOCKET_EMPTY ? null : socket % MAX_SOCKET_OPTION);

/** The seed a seed sphere attaches: its element by the item number, the option by the item level. */
export function seedOfSphere(group: number, number: number, level: number): number | null {
  if (group !== WINGS_GROUP || number < FIRST_SEED_SPHERE) return null;
  return FIRST_SEEDS[(number - FIRST_SEED_SPHERE) % FIRST_SEEDS.length] + level;
}

export class SocketChoice {
  sockets: readonly number[] = [];
  /** The chosen socket, null for none. */
  selected: number | null = null;
  private mix = -1;

  /** Takes over the sockets of the item in the grid; a change clears the choice. */
  update(mix: number, sockets: readonly number[]): void {
    if (mix === this.mix && sockets.length === this.sockets.length && sockets.every((socket, i) => socket === this.sockets[i])) return;
    this.mix = mix;
    this.sockets = [...sockets];
    this.selected = null;
  }

  select(index: number): boolean {
    if (!Number.isInteger(index) || index < 0 || index >= this.sockets.length) return false;
    this.selected = index;
    return true;
  }

  clear(): void { this.selected = null; }

  /** Attaching a sphere of this seed: into the chosen empty socket, and each seed only once per item. */
  problemOfAttaching(sphereSeed: number | null): SocketProblem | null {
    if (sphereSeed !== null && this.sockets.some((socket) => seedOf(socket) === sphereSeed)) return 'sameSphere';
    if (this.selected === null) return 'selectSocket';
    return seedOf(this.sockets[this.selected]) === null ? null : 'alreadyApplied';
  }

  /** Destroying a sphere: the chosen socket must hold one. */
  problemOfDestroying(): SocketProblem | null {
    if (this.selected === null) return 'selectDestructible';
    return seedOf(this.sockets[this.selected]) === null ? 'nothingToDestroy' : null;
  }
}
