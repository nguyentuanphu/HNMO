// The Talismans of Resurrection and Mobility (CPortalMgr, CInventoryActionController::TryConsumeItem): the places the
// client remembers, the questions before they're used and the tooltip line with the place. The server remembers the
// places on its own and decides; both forget them when the character leaves the game.

import { localizedTable } from '../i18n.js';
import type { Connection } from '../net/connection.js';
import { mapName } from '../mapNames.js';
import type { Item } from './inventory.js';

const T = localizedTable({
  save: 'Would you like to save the location?',
  notHere: 'You cannot use the item at certain applicable locations.',
  inUse: "This item cannot be used along with an item that's already in use.",
  moveByClick: 'Move by a right-mouse-click.',
});

const HELPER_GROUP = 13, RESURRECTION = 69, MOBILITY = 70;
const FORGET_DEATH = 60, FORGET_SAVED = 61;
/** CPortalMgr::IsPortalUsable */
const USABLE_MAPS = new Set([0, 1, 2, 3, 4, 6, 7, 8, 10, 33, 37, 38, 51, 56, 57]);

export interface TalismanHost {
  /** The hero's map and cell. */
  place: () => { map: number; x: number; y: number };
  confirm: (text: string) => Promise<boolean>;
  message: (text: string) => void;
  /** Uses the item, when it's still at its slot. */
  use: (slot: number, item: Item) => void;
}

interface Place { map: number; x: number; y: number }

const placeText = (place: Place) => `${mapName(place.map)} (${place.x}, ${place.y})`;
const isTalisman = (item: Item, number: number) => item.group === HELPER_GROUP && item.number === number;

export class Talismans {
  private death: Place | null = null;
  private saved: Place | null = null;

  constructor(connection: Pick<Connection, 'onPacket'>, private readonly host: TalismanHost) {
    connection.onPacket((bytes) => this.handle(bytes));
    current = this;
  }

  // The server commands (C1 F3 40) which reset the places.
  private handle(bytes: Uint8Array): void {
    if (bytes[0] !== 0xc1 || bytes[2] !== 0xf3 || bytes[3] !== 0x40) return;
    if (bytes[4] === FORGET_DEATH) this.death = null;
    else if (bytes[4] === FORGET_SAVED) this.saved = null;
  }

  heroDied(): void {
    const place = this.host.place();
    if (USABLE_MAPS.has(place.map)) this.death = place;
  }

  /** A right click on a bag item; false when it isn't a talisman of these. */
  tryUse(slot: number, item: Item): boolean {
    if (isTalisman(item, RESURRECTION)) {
      if (this.death) void this.ask(slot, item);
      else this.host.use(slot, item); // the server tells that no place of death is known
      return true;
    }
    if (!isTalisman(item, MOBILITY)) return false;
    if (item.durability === 2 && this.saved) this.host.message(T.inUse);
    else void this.ask(slot, item);
    return true;
  }

  private async ask(slot: number, item: Item): Promise<void> {
    if (!USABLE_MAPS.has(this.host.place().map)) { this.host.message(T.notHere); return; }
    if (!await this.host.confirm(T.save)) return;
    // Without a remembered place (after a new login), the server saves the place again.
    if (isTalisman(item, MOBILITY) && !this.saved) this.saved = this.host.place();
    this.host.use(slot, item);
  }

  /** The lines under the item's description. */
  tooltip(item: Item): string[] {
    if (isTalisman(item, RESURRECTION) && this.death) return [T.moveByClick, placeText(this.death)];
    if (isTalisman(item, MOBILITY) && item.durability === 1 && this.saved) return [placeText(this.saved)];
    return [];
  }
}

let current: Talismans | null = null;

/** The tooltip lines of the talismans of the character in the game. */
export const talismanTooltipLines = (item: Item): string[] => current?.tooltip(item) ?? [];
