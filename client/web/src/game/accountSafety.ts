// HNMO's account safety in the web game, and the vault's lock as the desktop client has it (CStorageInventory):
//  - The vault's lock button: without a PIN it asks a new 4-digit PIN, the PIN again and the account password
//    (SetVaultPin, C1 83 01); with one it asks the account password to remove it (RemoveVaultPin, C1 83 02). Taking
//    an item out of a locked vault asks the PIN first (UnlockVault, C1 83 00). The server answers with
//    VaultProtectionInformation (C1 83): unprotected, locked, wrong PIN, already locked, unlocked, wrong password.
//    The title says "Storage (Close)" while it's protected, as on the desktop.
//  - The second password is that PIN: the server asks for it (HnmoAccountSafetyState, C2 F5 21, after the game asked
//    once with HnmoAccountSafetyRequest, F5 20) when a trade, the personal store, the vault or a valuable item needs it;
//    the web game shows the desktop's PIN box (generic_confirm_dialog with its number field) and sends it with
//    HnmoAccountSafetyAction (F5 22), which also locks an item or asks its unlock. The server answers in the chat.
//  - Locked items get a line in their tooltip. Alt + right click on an item of the bag or the vault locks it (or asks
//    its unlock with the PIN); /lockitem and /unlockitem do the same from the chat (the desktop has only those).

import { read, type PacketValues } from '../net/packets.js';
import { getHostTimeZone } from '../hostTimeZone.js';
import { Storage } from './inventory.js';
import { currentLanguage, translate } from '../i18n.js';
import { showConfirm } from '../ui/gameDialogs.js';
import type { TooltipLine } from './itemTooltip.js';

/** A locked item of the state. */
export interface SafetyLock { storage: 'inventory' | 'vault'; slot: number; name: string; unlockAt?: string; unlockAtText?: string; unlockAtTextVi?: string; instantUntil?: string }

/** A gift item marker at a storage slot (K3). */
export interface GiftMark { storage: 'inventory' | 'vault'; slot: number; bound: boolean; funClone?: boolean }

/** The account safety state from the server. */
export interface SafetyState {
  v: number; enabled: boolean; hasPin: boolean; entered: boolean; lockedOutUntil?: string;
  required: { vault: boolean; trade: boolean; store: boolean; valuable: boolean };
  valuableLevel: number; itemLock: { enabled: boolean; waitHours: number }; locks: SafetyLock[];
  gifts?: GiftMark[];
  event?: { type: 'prompt' | 'pin' | 'lock'; action?: string; result?: string; triesLeft?: number; until?: string; name?: string };
}

/** The vault's protection state (VaultProtectionInformation). */
export const VaultProtection = { Unprotected: 0, Locked: 1, WrongPin: 10, AlreadyLocked: 11, Unlocked: 12, WrongPassword: 13 } as const;

/** The actions of HnmoAccountSafetyAction. */
export const SAFETY_ACTION = { EnterPin: 1, LockItem: 2, UnlockItem: 3 } as const;

export interface AccountSafetyOptions {
  /** Sends a client packet (ClientToServer). */
  send: (name: string, fields: PacketValues) => void;
  /** An OK box (CreateOkMessageBox). */
  message: (text: string) => void;
  /** The vault's lock state changed (redraw the vault window). */
  changed: () => void;
  /** Optional display name lookup for an item at a storage slot (for the lock confirm dialog). */
  itemName?: (storage: number, slot: number) => string | null;
}

/** A text of the game in the player's language (the desktop's English text is the key). */
export function text(english: string): string {
  return translate(english) ?? english;
}

export class AccountSafety {
  private current: SafetyState | null = null;
  /** CStorageInventory::m_bLock: the vault has a PIN. */
  vaultProtected = false;
  /** CStorageInventory::m_bCorrectPassword: the PIN was entered. */
  vaultUnlocked = false;
  /** A PIN box is open (only one at a time). */
  private asking = false;
  /** First Alt+right-click before the server state arrived; replayed once C2 F5 21 lands (expires after 3s). */
  private pendingToggle: { storage: number; slot: number } | null = null;
  private pendingTimer: ReturnType<typeof setTimeout> | null = null;

  constructor(private readonly options: AccountSafetyOptions) {}

  /** The last state from the server (for tests and the guide). */
  get state(): SafetyState | null { return this.current; }

  /** Asks the server for the state once; from then on it sends the changes. */
  start(): void {
    this.options.send('HnmoAccountSafetyRequest', {});
  }

  /** Whether moving things out of the vault needs the PIN first (CStorageInventory's IsStorageLocked && !IsCorrectPassword). */
  get vaultNeedsPin(): boolean { return this.vaultProtected && !this.vaultUnlocked; }

  /** The lock of an item at a storage's slot, if it's locked. */
  lockAt(storage: number, slot: number): SafetyLock | null {
    const kind = storage === Storage.VAULT ? 'vault' : storage === Storage.INVENTORY ? 'inventory' : null;
    return kind ? this.current?.locks.find((l) => l.storage === kind && l.slot === slot) ?? null : null;
  }

  /** The gift tag of an item at a storage's slot, if it's a gift item (K3). */
  giftAt(storage: number, slot: number): GiftMark | null {
    const kind = storage === Storage.VAULT ? 'vault' : storage === Storage.INVENTORY ? 'inventory' : null;
    return kind ? this.current?.gifts?.find((g) => g.storage === kind && g.slot === slot) ?? null : null;
  }

  /** The tooltip lines of a locked or gift item. */
  tooltipLines(storage: number, slot: number): TooltipLine[] {
    const itemLock = this.lockAt(storage, slot);
    const gift = this.giftAt(storage, slot);
    if (!itemLock && !gift) return [];
    const line = (value: string, color: string): TooltipLine => ({ text: value, color, bold: false, background: null, spacer: false });
    const lines: TooltipLine[] = [];
    if (gift) {
      lines.push(line('', 'white'));
      lines[lines.length - 1].spacer = true;
      if (gift.funClone) {
        lines.push(line(text('[Fun/Clone]'), 'aqua'));
      }
      if (!gift.funClone || gift.bound) {
        lines.push(line(gift.bound ? text('Gift (bound)') : text('Gift'), gift.bound ? 'yellow' : 'aqua'));
      }
    }
    if (itemLock) {
      lines.push(line('', 'white'));
      lines[lines.length - 1].spacer = true;
      lines.push(line(text('Locked (account safety)'), 'red'));
      if (itemLock.unlockAt) {
        const display = AccountSafety.formatUnlockAt(itemLock);
        lines.push(line(text('Unlocks at %s (server time)').replace('%s', display), 'yellow'));
      } else if (itemLock.instantUntil && Date.parse(itemLock.instantUntil) > Date.now()) {
        lines.push(line(text('Can unlock immediately (10-minute grace)'), 'aqua'));
      }
    }
    return lines;
  }

  /** A packet from the server: the state (C2 F5 21) or the vault's protection (C1 83). Returns whether it was one. */
  handle(bytes: Uint8Array): boolean {
    if (bytes[0] === 0xc1 && bytes[2] === 0x83 && bytes.length >= 4) {
      this.vaultState(bytes[3]);
      return true;
    }
    if (bytes[0] !== 0xc2 || bytes[3] !== 0xf5 || bytes[4] !== 0x21) return false;
    const { Json } = read<{ Json: string }>('ServerToClient', 'HnmoAccountSafetyState', bytes);
    let state: SafetyState;
    try {
      state = JSON.parse(Json) as SafetyState;
    } catch {
      console.warn('Account safety: unreadable state');
      return true;
    }
    this.current = state;
    if (state.entered && state.hasPin) this.vaultUnlocked = true;
    if (!state.hasPin) { this.vaultProtected = false; this.vaultUnlocked = false; }
    else this.vaultProtected = true;
    this.options.changed();
    if (this.pendingTimer !== null) {
      clearTimeout(this.pendingTimer);
      this.pendingTimer = null;
    }
    if (this.pendingToggle) {
      const pending = this.pendingToggle;
      this.pendingToggle = null;
      void this.toggleLock(pending.storage, pending.slot);
    }
    if (state.event?.type === 'prompt' && !state.entered) void this.askPin();
    return true;
  }

  /** CStorageInventory::ProcessToReceiveStorageStatus. */
  private vaultState(value: number): void {
    switch (value) {
      case VaultProtection.Unprotected: this.vaultProtected = false; this.vaultUnlocked = false; break;
      case VaultProtection.Locked: this.vaultProtected = true; this.vaultUnlocked = false; break;
      case VaultProtection.WrongPin: this.options.message(text('Incorrect password')); break;
      case VaultProtection.AlreadyLocked: this.options.message(text('Inventory is already locked')); break;
      case VaultProtection.Unlocked: this.vaultProtected = true; this.vaultUnlocked = true; break;
      case VaultProtection.WrongPassword: this.options.message(text('The password you have entered is incorrect.')); break;
      default: return;
    }
    this.options.changed();
  }

  /** ShowVaultPinVerifyDialog: the 4-digit PIN; it unlocks the vault (UnlockVault). */
  async verifyVaultPin(): Promise<void> {
    const pin = await this.pinBox([text('Password Verification'), text('Choose 4 digits for password')]);
    if (pin !== null) this.options.send('UnlockVault', { Pin: Number(pin), Password: '' });
  }

  /** The second password when the server asks for it (a trade, the store, a valuable item): HnmoAccountSafetyAction. */
  async askPin(): Promise<void> {
    const pin = await this.pinBox([text('Second password'), text('Choose 4 digits for password')]);
    if (pin !== null) this.options.send('HnmoAccountSafetyAction', { Action: SAFETY_ACTION.EnterPin, Vault: false, Slot: 0, Pin: Number(pin) });
  }

  /** The vault's lock button (storage_lock_click): remove the PIN with the account password, or choose a new one. */
  async lockButton(): Promise<void> {
    if (this.vaultProtected) {
      const answer = await showConfirm({
        lines: [text('Warehouse Lock/Unlock'), text('Enter your account password.')],
        input: { masked: true, maxLength: 20 }, tag: 'hnmo-vault-password',
      });
      if (answer.button === 'primary' && answer.text) this.options.send('RemoveVaultPin', { Password: answer.text });
      return;
    }
    const first = await this.pinBox([text('Choose new password'), text('Choose 4 digits for password')]);
    if (first === null) return;
    const again = await this.pinBox([text('Verify new password'), text('Enter password again')]);
    if (again === null) return;
    if (again !== first) { this.options.message(text('Password is incorrect')); return; }
    const answer = await showConfirm({
      lines: [text('Enter your account password.')], input: { masked: true, maxLength: 20 }, tag: 'hnmo-vault-password',
    });
    if (answer.button === 'primary' && answer.text) this.options.send('SetVaultPin', { Pin: Number(first), Password: answer.text });
  }

  /** Alt + right click on an item: ask before locking, offer instant unlock in 10m grace, or ask before cancelling a waiting unlock. */
  async toggleLock(storage: number, slot: number): Promise<void> {
    if (!this.current) {
      // State hasn't arrived from the server yet: remember the click and replay it once C2 F5 21 lands.
      // If the server has Account Safety turned off (doesn't answer F5 20), drop the click after 3s and tell the player.
      this.pendingToggle = { storage, slot };
      if (this.pendingTimer !== null) clearTimeout(this.pendingTimer);
      this.pendingTimer = setTimeout(() => {
        this.pendingTimer = null;
        if (!this.current && this.pendingToggle) {
          this.pendingToggle = null;
          this.options.message(text('The item lock isn\'t on for this server.'));
        }
      }, 3000);
      this.start();
      return;
    }
    const existing = this.lockAt(storage, slot);
    if (!this.current.itemLock.enabled && !existing) {
      this.options.message(text('The item lock isn\'t on for this server.'));
      return;
    }
    const vault = storage === Storage.VAULT;
    if (!existing) {
      const hours = this.current.itemLock.waitHours;
      const displayName = this.options.itemName?.(storage, slot) || text('This item');
      const waitLine = hours > 0
        ? text('After the first 10 minutes, unlocking takes %s hours.').replace('%s', String(hours))
        : text('Unlocking takes effect immediately.');
      const confirm = await showConfirm({
        title: text('Lock item'),
        lines: [displayName, waitLine],
        primaryLabel: text('Lock'),
        showCancel: true,
        tag: 'hnmo-lock-confirm',
      });
      if (confirm.button !== 'primary') return;
      this.options.send('HnmoAccountSafetyAction', { Action: SAFETY_ACTION.LockItem, Vault: vault, Slot: slot, Pin: 0xffff });
      return;
    }
    if (existing.unlockAt) {
      // Never cancel a waiting unlock directly: ask first.
      const display = AccountSafety.formatUnlockAt(existing);
      const answer = await showConfirm({
        title: text('Unlocking in progress'),
        lines: [existing.name, text('Unlocks at %s (server time)').replace('%s', display)],
        primaryLabel: text('Keep waiting'),
        secondaryLabel: text('Cancel unlocking'),
        showCancel: false,
        tag: 'hnmo-lock-waiting',
      });
      if (answer.button !== 'secondary') return;
      this.options.send('HnmoAccountSafetyAction', { Action: SAFETY_ACTION.LockItem, Vault: vault, Slot: slot, Pin: 0xffff });
      return;
    }
    const isInstant = Boolean(existing.instantUntil && Date.parse(existing.instantUntil) > Date.now());
    const waitNote = isInstant
      ? text('Within 10 minutes of locking: unlocks immediately.')
      : this.current.itemLock.waitHours > 0
        ? text('Unlocking waits %s hours.').replace('%s', String(this.current.itemLock.waitHours))
        : text('Unlocking takes effect immediately.');
    if (this.current.hasPin) {
      const pin = await this.pinBox([text('Unlock the item'), existing.name, waitNote, text('Choose 4 digits for password')]);
      if (pin === null) return;
      this.options.send('HnmoAccountSafetyAction', { Action: SAFETY_ACTION.UnlockItem, Vault: vault, Slot: slot, Pin: Number(pin) });
      return;
    }
    const confirm = await showConfirm({
      title: text('Unlock the item'),
      lines: [existing.name, waitNote],
      primaryLabel: text('Unlock'),
      showCancel: true,
      tag: 'hnmo-unlock-confirm',
    });
    if (confirm.button !== 'primary') return;
    this.options.send('HnmoAccountSafetyAction', { Action: SAFETY_ACTION.UnlockItem, Vault: vault, Slot: slot, Pin: 0xffff });
  }

  /** A 4-digit number box (Mode::NumericKeypad); null when cancelled. */
  private async pinBox(lines: string[]): Promise<string | null> {
    if (this.asking) return null;
    this.asking = true;
    try {
      const answer = await showConfirm({
        lines, input: { masked: true, maxLength: 4, numericOnly: true }, tag: 'hnmo-safety-pin',
        accept: (value) => /^[0-9]{4}$/.test(value),
      });
      return answer.button === 'primary' && /^[0-9]{4}$/.test(answer.text) ? answer.text : null;
    } finally {
      this.asking = false;
    }
  }

  /** Formats a lock's unlock time using the server-provided localized text (VI preferred when active, fallback to EN, then local host-zone formatting). */
  static formatUnlockAt(itemLock: SafetyLock, language: string = currentLanguage()): string {
    if (language === 'vi' && itemLock.unlockAtTextVi) return itemLock.unlockAtTextVi;
    if (itemLock.unlockAtText) return itemLock.unlockAtText;
    return itemLock.unlockAt ? AccountSafety.serverTime(itemLock.unlockAt) : '';
  }

  /** A time in the server's (host's) time zone. */
  static serverTime(iso: string): string {
    return new Intl.DateTimeFormat(undefined, { timeZone: getHostTimeZone(), weekday: 'short', day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit', hour12: false }).format(Date.parse(iso));
  }

  /** @deprecated Use serverTime. */
  static sydney(iso: string): string {
    return AccountSafety.serverTime(iso);
  }
}
