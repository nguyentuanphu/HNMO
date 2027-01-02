#pragma once

// Account safety state from the server (C2 F5 21, JSON payload) used by desktop Item Lock
// (Alt + RIGHT click on an item in the bag or vault).
//
// Additive optional fields (grace window / PIN state) are accepted when present so AE's
// upcoming extended state packet works without breaking the existing schema.

#include <cstddef>
#include <cstdint>
#include <string>
#include <vector>

namespace GameLogic::Items
{
struct AccountSafetyLockEntry
{
    bool vault = false;
    int slot = -1;
    std::string name;
    std::string unlockAt; // ISO-8601 UTC timestamp when an unlock request is waiting; empty otherwise
};

enum class AccountSafetyToggleDecision
{
    RequestState,        // No C2 F5 21 snapshot received yet; send HnmoAccountSafetyRequest (C1 04 F5 20)
    FeatureOff,          // itemLock.enabled is false and this slot is not locked
    SendLock,            // Slot is unlocked -> SendHnmoAccountSafetyAction(LockItem, vault, slot, 0xFFFF)
    SendCancelUnlock,    // Slot has a pending unlockAt -> LockItem again cancels the waiting unlock
    SendUnlockNoPin,     // Slot is locked and account has no PIN -> UnlockItem with 0xFFFF
    PromptPinThenUnlock, // Slot is locked and account has a PIN -> show 4-digit PIN dialog, then UnlockItem
};

class AccountSafetyState
{
public:
    /// Clears cached state (e.g. when switching characters/accounts or disconnecting).
    void Reset();

    /// Parses a C2 F5 21 HnmoAccountSafetyState packet. Returns false if not a valid C2 F5 21 JSON packet.
    bool HandleStatePacket(const std::uint8_t* data, std::size_t size);

    /// Whether at least one state snapshot has been received from the server.
    bool HasState() const { return m_received; }
    bool HasPin() const { return m_hasPin; }
    bool PinEntered() const { return m_entered; }
    bool IsItemLockEnabled() const { return m_itemLockEnabled; }
    int ItemLockWaitHours() const { return m_itemLockWaitHours; }

    /// Additive grace-window fields for AE's upcoming extended state packet (zero/empty when absent).
    int GraceWindowSeconds() const { return m_graceSeconds; }
    const std::string& GraceUntil() const { return m_graceUntil; }

    const std::vector<AccountSafetyLockEntry>& Locks() const { return m_locks; }

    const AccountSafetyLockEntry* FindLock(bool vault, int slot) const;

    AccountSafetyToggleDecision DecideToggle(bool vault, int slot) const;

private:
    bool m_received = false;
    bool m_hasPin = false;
    bool m_entered = false;
    bool m_itemLockEnabled = false;
    int m_itemLockWaitHours = 0;
    int m_graceSeconds = 0;
    std::string m_graceUntil;
    std::vector<AccountSafetyLockEntry> m_locks;
};

AccountSafetyState& AccountSafety();
} // namespace GameLogic::Items
