// Handles non-mix, non-shop NpcWindowResponse (C3 30) kinds and Golden Archer (C1 94)
// so the server's NPC dialog never stays open without a web UI or clean CloseNpcRequest:
//   0x09  Lahap (256/546)              -> jewel mix menu (LahapJewelMixRequest) + CloseNpcRequest
//   0x19  Stat Re-Initializer          -> notice + CloseNpcRequest
//   0x25  Julia (547)                  -> warp confirmation (EnterMarketPlaceRequest) or CloseNpcRequest
//   0x26  Lucky Item Combination (579) -> notice + CloseNpcRequest
//   C1 94 EventChipRegistrationResult  -> Golden Archer dialog (EventChipRegistrationRequest / EventChipExitDialog)

import { read, type PacketValues } from '../net/packets.js';
import { BAG, type Inventory } from '../game/inventory.js';
import { itemDefinition } from '../game/items.js';
import { confirmInGame } from './confirmDialog.js';
import { chooseInGame } from './mixWindow.js';

export const EXTRA_NPC_WINDOW = {
  LAHAP: 0x09,
  STAT_REINITIALIZER: 0x19,
  JULIA: 0x25,
  LUCKY_ITEM: 0x26,
} as const;

export const LUCKY_ITEM_STORAGE = { TRADE: 15, REFINERY: 16 } as const;
export const LUCKY_ITEM_MIX_TYPE = { TRADE: 51, REFINERY: 52 } as const;

export const LAHAP_JEWEL_MIXES = [
  { id: 0, name: 'Jewel of Bless', packedGroup: 12, packedNumber: 30 },
  { id: 1, name: 'Jewel of Soul', packedGroup: 12, packedNumber: 31 },
  { id: 2, name: 'Jewel of Life', packedGroup: 12, packedNumber: 136 },
  { id: 3, name: 'Jewel of Creation', packedGroup: 12, packedNumber: 137 },
  { id: 4, name: 'Jewel of Guardian', packedGroup: 12, packedNumber: 138 },
  { id: 5, name: 'Gemstone', packedGroup: 12, packedNumber: 139 },
  { id: 6, name: 'Jewel of Harmony', packedGroup: 12, packedNumber: 140 },
  { id: 7, name: 'Jewel of Chaos', packedGroup: 12, packedNumber: 141 },
  { id: 8, name: 'Lower Refining Stone', packedGroup: 12, packedNumber: 142 },
  { id: 9, name: 'Higher Refining Stone', packedGroup: 12, packedNumber: 143 },
] as const;

const LAHAP_COMPRESS_TEXTS: Record<string, { label: string; lines: [string] }> = {
  '0:0': { label: 'Compress Jewel of Bless x10', lines: ['Combine 10 Jewels of Bless into 1 bundle.'] },
  '0:1': { label: 'Compress Jewel of Bless x20', lines: ['Combine 20 Jewels of Bless into 1 bundle.'] },
  '0:2': { label: 'Compress Jewel of Bless x30', lines: ['Combine 30 Jewels of Bless into 1 bundle.'] },
  '1:0': { label: 'Compress Jewel of Soul x10', lines: ['Combine 10 Jewels of Soul into 1 bundle.'] },
  '1:1': { label: 'Compress Jewel of Soul x20', lines: ['Combine 20 Jewels of Soul into 1 bundle.'] },
  '1:2': { label: 'Compress Jewel of Soul x30', lines: ['Combine 30 Jewels of Soul into 1 bundle.'] },
};

export const CLIENT_DIALOG_NPC = {
  QUARREL: 407,
  GATEKEEPER: 408,
} as const;

const WEREWOLF_BARRACKS_ZEN = 3_000_000;

const EVENT_CHIP_REGISTRATION_RESULT_CODE = 0x94;

export interface NpcWindowCoordinatorOptions {
  inventory: Inventory;
  send: (name: string, fields: PacketValues) => void;
  onPacket: (listener: (bytes: Uint8Array) => void) => () => void;
  message: (text: string) => void;
  confirm?: (text: string) => Promise<boolean>;
  choose?: (title: string, options: { label: string; lines: readonly string[] }[], cancelLabel: string) => Promise<number | null>;
}

interface EventChipResultPacket {
  Result: number;
  RegisteredCount: number;
  RemainingInventoryCount: number;
}

export interface ClientNpcDialogOptions {
  inventory: Inventory;
  send: (name: string, fields: PacketValues) => void;
  message: (text: string) => void;
  confirm?: (text: string) => Promise<boolean>;
  heroMoney?: () => number;
}

/** Handles client-side NPC confirmation dialogs (Werewolf Quarrel 407, Gatekeeper 408) where the server leaves dialog open without sending NpcWindowResponse. */
export async function openClientNpcDialog(npcNumber: number, options: ClientNpcDialogOptions): Promise<boolean> {
  const { inventory, send, message, heroMoney } = options;
  const confirm = options.confirm ?? confirmInGame;
  const closeNpc = () => {
    send('CloseNpcRequest', {});
    inventory.openWindow = null;
  };

  if (npcNumber === CLIENT_DIALOG_NPC.QUARREL) {
    const ok = await confirm('Werewolf Guardsman\n\nEnter the Barracks of Balgass? (3,000,000 Zen)');
    if (!ok) {
      closeNpc();
      return true;
    }
    if (heroMoney && heroMoney() < WEREWOLF_BARRACKS_ZEN) {
      message('You are short of Zen (3,000,000 required).');
      closeNpc();
      return true;
    }
    send('EnterOnWerewolfRequest', {});
    inventory.openWindow = null;
    return true;
  }

  if (npcNumber === CLIENT_DIALOG_NPC.GATEKEEPER) {
    const ok = await confirm('Gatekeeper\n\nEnter the Refuge of Balgass?');
    if (ok) {
      send('EnterOnGatekeeperRequest', {});
      inventory.openWindow = null;
    } else {
      closeNpc();
    }
    return true;
  }

  return false;
}

export function installExtraNpcWindows(options: NpcWindowCoordinatorOptions): () => void {
  const { inventory, send, onPacket, message } = options;
  const confirm = options.confirm ?? confirmInGame;
  const choose = options.choose ?? chooseInGame;
  let busy = false;

  const closeNpc = () => {
    send('CloseNpcRequest', {});
    inventory.openWindow = null;
  };

  const handleExtraWindow = async (kind: number) => {
    if (busy) return;
    busy = true;
    try {
      if (kind === EXTRA_NPC_WINDOW.JULIA) {
        const ok = await confirm('Market Union Member Julia\n\nWarp to Loren Market?');
        if (ok) {
          send('EnterMarketPlaceRequest', {});
          inventory.openWindow = null;
        } else {
          closeNpc();
        }
        return;
      }

      if (kind === EXTRA_NPC_WINDOW.LAHAP) {
        const actions: Array<{ label: string; lines: string[]; sendFields: PacketValues }> = [];
        for (const mix of LAHAP_JEWEL_MIXES) {
          for (const [stackIdx, count] of ([10, 20, 30] as const).entries()) {
            const preset = LAHAP_COMPRESS_TEXTS[`${mix.id}:${stackIdx}`];
            actions.push({
              label: preset?.label ?? `Compress ${mix.name} x${count}`,
              lines: preset?.lines ?? [`Combine ${count} ${mix.name} into 1 bundle.`],
              sendFields: { Operation: 0, Item: mix.id, MixingStackSize: stackIdx, UnmixingSourceSlot: 0 },
            });
          }
        }
        for (const [slot, item] of options.inventory.items ?? []) {
          const mix = LAHAP_JEWEL_MIXES.find((m) => m.packedGroup === item.group && m.packedNumber === item.number);
          if (!mix) continue;
          const stackIdx = Math.max(0, Math.min(2, item.level));
          const count = (stackIdx + 1) * 10;
          actions.push({
            label: `Unmix ${mix.name} x${count} (slot ${slot})`,
            lines: [`Split bundle in slot ${slot} into ${count} single jewels.`],
            sendFields: { Operation: 1, Item: mix.id, MixingStackSize: stackIdx, UnmixingSourceSlot: slot },
          });
        }

        const choice = await choose('Lahap — Jewel Mix', actions.map(({ label, lines }) => ({ label, lines })), 'Close');
        if (choice !== null && actions[choice]) {
          send('LahapJewelMixRequest', actions[choice].sendFields);
        }
        closeNpc();
        return;
      }

      if (kind === EXTRA_NPC_WINDOW.STAT_REINITIALIZER) {
        message('Stat Re-Initializer is not yet supported in the web client.');
        closeNpc();
        return;
      }

      if (kind === EXTRA_NPC_WINDOW.LUCKY_ITEM) {
        const actions: Array<{ label: string; lines: string[]; slot: number; storage: number; mixType: number }> = [];
        for (const [slot, item] of options.inventory.items ?? []) {
          if (slot < BAG.firstSlot) continue;
          const def = itemDefinition(item.group, item.number);
          const tags = def?.tags ?? [];
          const name = def?.name ?? `Item ${item.group}:${item.number}`;
          if (tags.includes('luckyItemTicket')) {
            actions.push({
              label: `Exchange ${name} (slot ${slot})`,
              lines: ['100% chance to exchange Lucky Item Ticket for a class Lucky Item.'],
              slot,
              storage: LUCKY_ITEM_STORAGE.TRADE,
              mixType: LUCKY_ITEM_MIX_TYPE.TRADE,
            });
          } else if (tags.includes('luckyItem')) {
            actions.push({
              label: `Refine ${name} +${item.level} (slot ${slot})`,
              lines: ['50% chance to refine Lucky Item into Jewel of Extension / Elevation.'],
              slot,
              storage: LUCKY_ITEM_STORAGE.REFINERY,
              mixType: LUCKY_ITEM_MIX_TYPE.REFINERY,
            });
          }
        }
        if (actions.length === 0) {
          message('David — Lucky Item: No Lucky Item Ticket or Lucky Item in inventory.');
          send('CraftingDialogCloseRequest', {});
          closeNpc();
          return;
        }
        const choice = await choose('David — Lucky Item', actions.map(({ label, lines }) => ({ label, lines })), 'Close');
        if (choice !== null && actions[choice]) {
          const picked = actions[choice];
          send('ItemMoveRequestExtended', {
            FromStorage: 0,
            FromSlot: picked.slot,
            ToStorage: picked.storage,
            ToSlot: 0,
          });
          send('ChaosMachineMixRequest', { MixType: picked.mixType, SocketSlot: 0 });
        }
        send('CraftingDialogCloseRequest', {});
        closeNpc();
      }
    } finally {
      busy = false;
    }
  };

  const handleGoldenArcher = async (pkt: EventChipResultPacket) => {
    if (busy) return;
    busy = true;
    try {
      if (pkt.Result === 1) {
        message(`Golden Archer: No Rena found in inventory (Registered: ${pkt.RegisteredCount}).`);
        send('EventChipExitDialog', {});
        return;
      }
      const choice = await choose('Golden Archer', [
        {
          label: 'Register Rena',
          lines: [`Registered: ${pkt.RegisteredCount}`, `In inventory: ${pkt.RemainingInventoryCount}`],
        },
      ], 'Close');
      if (choice === 0) {
        send('EventChipRegistrationRequest', { Type: 0, ItemIndex: 0 });
      } else {
        send('EventChipExitDialog', {});
      }
    } finally {
      busy = false;
    }
  };

  const offInv = inventory.onChange((what) => {
    if (what !== 'window' || inventory.openWindow === null) return;
    const kind = inventory.openWindow;
    if (
      kind === EXTRA_NPC_WINDOW.LAHAP
      || kind === EXTRA_NPC_WINDOW.STAT_REINITIALIZER
      || kind === EXTRA_NPC_WINDOW.JULIA
      || kind === EXTRA_NPC_WINDOW.LUCKY_ITEM
    ) {
      void handleExtraWindow(kind);
    }
  });

  const offPkt = onPacket((bytes) => {
    if (bytes.length >= 4 && bytes[0] === 0xc1 && bytes[2] === EVENT_CHIP_REGISTRATION_RESULT_CODE) {
      const pkt = read<EventChipResultPacket>('ServerToClient', 'EventChipRegistrationResult', bytes);
      void handleGoldenArcher(pkt);
    }
  });

  return () => {
    offInv();
    offPkt();
  };
}
