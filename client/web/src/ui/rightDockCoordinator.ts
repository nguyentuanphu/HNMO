// Coordinates mutually exclusive right-docked and Group A windows so `itemWindows.dockedRight`
// and HUD right clearance (`BuffStrip`, `PartyList`) never drift negative or stale across opens,
// closes, Escape, async mount races, map transitions, or all 4 seasons (`s6`, `s9`, `arena`, `classic`).

export type DockWindowId =
  | 'character'
  | 'pet'
  | 'party'
  | 'command'
  | 'command_list'
  | 'guild_info'
  | 'guild_make'
  | 'gens_ranking'
  | 'mu_helper'
  | 'my_quest'
  | 'npc_dialogue'
  | 'quest_progress'
  | 'quest_progress_etc'
  | 'npc_quest'
  | 'guard'
  | 'gatekeeper'
  | 'gate_switch'
  | 'catapult'
  | 'duel_watch'
  | 'blood_castle_enter'
  | 'doppelganger_enter'
  | 'empire_guardian_enter'
  | 'inventory'
  | 'inventory_extension'
  | 'inventory_secondary'
  | 'cash_shop'
  | 'master_level'
  | 'kanturu_enter'
  | 'cursed_temple_entry';

export interface DockWindowEntry {
  /** Right-to-left column order for right-docked panels (0 = rightmost). Omit for overlays / inventory itself. */
  readonly slotOrder?: number;
  readonly isOpen: () => boolean;
  readonly dockedWidth?: () => number;
  readonly dockedHeight?: () => number;
  readonly close: (fromPlayer?: boolean) => void;
  readonly place?: () => void;
}

export interface RightDockCoordinatorOptions {
  /** Updates `ItemWindows.dockedRight` and `dockedRightWidth`, then places item windows & HUD strips. */
  applyToItemWindows: (dockedRight: number, widthPx: () => number) => void;
  /** Width in reference px of inventory-column windows (bag + extension + vault/shop/trade/mix/personalShop). */
  leftColumnsWidth: () => number;
  /** Closes onboarding if open when quest/helper windows open. */
  closeOnboarding?: () => void;
  /** Closes external (non-coordinator) Group A/NPC panels (e.g. `castle_window`) respecting `fromPlayer`. */
  closeExternal?: (fromPlayer: boolean) => void;
}

const DEFAULT_DOCK_WIDTH = 190;

/**
 * Windows kept open when `openingId` opens (Desktop `workspace.rml` `data-closes` & `WindowSystem.cpp` rules).
 * Anything not listed here closes every other registered window (`HideAllGroupA`).
 */
const KEEP_ON_OPEN: Partial<Record<DockWindowId, ReadonlySet<DockWindowId>>> = {
  // Character keeps Inventory (+ Extension, Secondary vault/shop/trade/mix/store), Pet, MyQuest, and QuestProgressEtc open (Character sits at slot 0; workspace.rml).
  character: new Set<DockWindowId>(['inventory', 'inventory_extension', 'inventory_secondary', 'pet', 'my_quest', 'quest_progress_etc']),
  // Pet stands in slot 2 beside Character (PetInfoWindow opens Character itself).
  pet: new Set<DockWindowId>(['character']),
  // MyQuest closes Inventory, Pet, and all Group A except Character (`workspace.rml`).
  my_quest: new Set<DockWindowId>(['character']),
  // QuestProgressEtc closes Inventory and MyQuest (`workspace.rml`), keeping Character if open.
  quest_progress_etc: new Set<DockWindowId>(['character']),
  // Inventory closes Party/GuildInfo/Command/CommandList/Gens/MuHelper/MyQuest/BloodCastle/IllusionTemple + modals; keeps Character, Pet, GuildMake, and coexisting NPC slots to its right (`workspace.rml`).
  inventory: new Set<DockWindowId>([
    'character',
    'pet',
    'inventory_extension',
    'inventory_secondary',
    'npc_dialogue',
    'quest_progress',
    'quest_progress_etc',
    'npc_quest',
    'guard',
    'gatekeeper',
    'gate_switch',
    'catapult',
    'duel_watch',
    'doppelganger_enter',
    'empire_guardian_enter',
    'guild_make',
  ]),
  // Inventory extension closes Character, MyQuest, QuestProgressEtc, Pet (`workspace.rml`).
  inventory_extension: new Set<DockWindowId>(['inventory', 'inventory_secondary']),
  // Mix / Vault / Shop / Trade / PersonalShop call `HideAllGroupA()` while keeping Inventory (+ Extension).
  inventory_secondary: new Set<DockWindowId>(['inventory', 'inventory_extension']),
};

const CLOSE_ONBOARDING_ON_OPEN = new Set<DockWindowId>([
  'mu_helper',
  'my_quest',
  'npc_dialogue',
  'quest_progress',
  'quest_progress_etc',
  'npc_quest',
]);

/** Windows initiated directly by a player action (`fromPlayer = true` by default). */
const DEFAULT_FROM_PLAYER = new Set<DockWindowId>([
  'character',
  'pet',
  'party',
  'command',
  'command_list',
  'guild_info',
  'gens_ranking',
  'mu_helper',
  'my_quest',
  'inventory',
  'inventory_extension',
  'cash_shop',
  'master_level',
]);

const NPC_AND_ZONE_CLOSE_IDS: readonly DockWindowId[] = [
  'my_quest',
  'npc_dialogue',
  'quest_progress',
  'quest_progress_etc',
  'npc_quest',
  'guard',
  'gatekeeper',
  'gate_switch',
  'catapult',
  'duel_watch',
  'blood_castle_enter',
  'doppelganger_enter',
  'empire_guardian_enter',
  'guild_make',
  'kanturu_enter',
  'cursed_temple_entry',
  'inventory_secondary',
];

export class RightDockCoordinator {
  private readonly entries = new Map<DockWindowId, DockWindowEntry>();
  private readonly openRightWidths = new Map<DockWindowId, number>();
  private syncing = false;
  private pendingPlace = false;

  constructor(private readonly options: RightDockCoordinatorOptions) {}

  register(id: DockWindowId, entry: DockWindowEntry): void {
    this.entries.set(id, entry);
    if (entry.slotOrder !== undefined && entry.isOpen()) {
      this.openRightWidths.set(id, Math.max(0, entry.dockedWidth?.() ?? DEFAULT_DOCK_WIDTH));
    }
  }

  /** Number of distinct right-docked slots currently open (`openWidths` tracks IDs idempotently). */
  get openRightCount(): number {
    this.reconcileClosed();
    return this.openRightWidths.size;
  }

  /** Closes conflicting windows before `openingId` mounts (`CloseForOpening` / `HideAllGroupA`). */
  willOpen(openingId: DockWindowId, fromPlayer = DEFAULT_FROM_PLAYER.has(openingId)): void {
    const keep = KEEP_ON_OPEN[openingId];
    this.options.closeExternal?.(fromPlayer);
    for (const [id, entry] of this.entries) {
      if (id === openingId || keep?.has(id)) continue;
      this.openRightWidths.delete(id);
      entry.close(fromPlayer);
    }
    if (CLOSE_ONBOARDING_ON_OPEN.has(openingId)) this.options.closeOnboarding?.();
    this.syncLayout();
  }

  /** Idempotently records a right-docked or overlay window opening or closing. */
  setOpen(id: DockWindowId, open: boolean, widthPx?: number): void {
    const entry = this.entries.get(id);
    if (entry?.slotOrder !== undefined || widthPx !== undefined) {
      if (open) {
        this.openRightWidths.set(id, Math.max(0, widthPx ?? entry?.dockedWidth?.() ?? DEFAULT_DOCK_WIDTH));
      } else {
        this.openRightWidths.delete(id);
      }
    }
    this.syncLayout();
  }

  /** Updates the measured width of an already-open right-docked window (e.g., MU Helper detail pane toggle). */
  refreshWidth(id: DockWindowId, widthPx: number): void {
    if (!this.openRightWidths.has(id)) return;
    this.openRightWidths.set(id, Math.max(0, widthPx));
    this.syncLayout();
  }

  /** Total reference px occupied on the right edge (`beforeSlotOrder` narrows to windows strictly to the right). */
  rightOccupiedWidth(beforeSlotOrder?: number): number {
    this.reconcileClosed();
    let total = 0;
    for (const [id, width] of this.openRightWidths) {
      const entry = this.entries.get(id);
      if (beforeSlotOrder !== undefined && (entry?.slotOrder ?? 0) >= beforeSlotOrder) continue;
      total += width;
    }
    return total;
  }

  /** Reference px to shift `id` left from the screen's right edge so it clears windows to its right. */
  rightOffsetFor(id: DockWindowId): number {
    const slotOrder = this.entries.get(id)?.slotOrder;
    return slotOrder === undefined ? 0 : this.rightOccupiedWidth(slotOrder);
  }

  /** Total combined reference width of right-docked windows plus inventory columns (for narrow viewport fitting). */
  totalRowWidth(): number {
    return this.rightOccupiedWidth() + this.options.leftColumnsWidth();
  }

  /** Tallest reference height among currently open right-docked panels (`429` minimum). */
  rightMaxHeight(): number {
    this.reconcileClosed();
    let max = 429;
    for (const id of this.openRightWidths.keys()) {
      const h = this.entries.get(id)?.dockedHeight?.() ?? 0;
      if (h > max) max = h;
    }
    return max;
  }

  /** Repositions already-open right-docked panels passively (safe to call from `itemWindows.onPlaced` without looping). */
  repositionRightDocked(): void {
    if (this.syncing) return;
    this.syncing = true;
    try {
      this.reconcileClosed();
      for (const id of [...this.openRightWidths.keys()]) {
        this.entries.get(id)?.place?.();
      }
    } finally {
      this.syncing = false;
    }
  }

  /** Repositions open right-docked windows and inventory/HUD strips cleanly without recursion. */
  syncLayout(): void {
    if (this.syncing) {
      this.pendingPlace = true;
      return;
    }
    this.syncing = true;
    try {
      do {
        this.pendingPlace = false;
        this.reconcileClosed();
        const hasRight = this.openRightWidths.size > 0 ? 1 : 0;
        this.options.applyToItemWindows(hasRight, () => this.rightOccupiedWidth());
        for (const id of [...this.openRightWidths.keys()]) {
          this.entries.get(id)?.place?.();
        }
      } while (this.pendingPlace);
    } finally {
      this.syncing = false;
    }
  }

  /** Closes all Group A windows except optional IDs, guaranteeing `dockedRight` drops cleanly. */
  closeGroupA(except?: DockWindowId | readonly DockWindowId[], fromPlayer = false): void {
    this.options.closeExternal?.(fromPlayer);
    const keep = except === undefined ? null : new Set(Array.isArray(except) ? except : [except]);
    for (const [id, entry] of this.entries) {
      if (keep?.has(id)) continue;
      this.openRightWidths.delete(id);
      entry.close(fromPlayer);
    }
    this.syncLayout();
  }

  /** Closes NPC / zone-bound dialogs on map warp or respawn (`UpdateSendMoveInterface`). */
  closeNpcWindows(): void {
    this.options.closeExternal?.(false);
    for (const id of NPC_AND_ZONE_CLOSE_IDS) {
      this.openRightWidths.delete(id);
      this.entries.get(id)?.close(false);
    }
    this.syncLayout();
  }

  /** Closes every coordinated window on disconnect / shutdown. */
  closeAll(): void {
    this.options.closeExternal?.(false);
    for (const [id, entry] of this.entries) {
      this.openRightWidths.delete(id);
      entry.close(false);
    }
    this.syncLayout();
  }

  private reconcileClosed(): void {
    for (const id of [...this.openRightWidths.keys()]) {
      const entry = this.entries.get(id);
      if (entry && !entry.isOpen()) this.openRightWidths.delete(id);
    }
  }
}
