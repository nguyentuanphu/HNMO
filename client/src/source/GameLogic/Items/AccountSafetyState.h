#pragma once

// Account safety state from the server (C2 F5 21, JSON payload) used by desktop Item Lock
// (Alt + RIGHT click on an item in the bag or vault), tooltips, and PIN prompts.

#include <cstddef>
#include <cstdint>
#include <optional>
#include <string>
#include <vector>

namespace GameLogic::Items
{
struct AccountSafetyLockEntry
{
    bool vault = false;
    int slot = -1;
    std::string name;
    std::string unlockAt;     // ISO-8601 UTC timestamp when an unlock request is waiting; empty otherwise
    std::string instantUntil; // ISO-8601 UTC timestamp while immediate unlock (first 10 min) is allowed
};

struct AccountSafetyGiftMark
{
    bool vault = false;
    int slot = -1;
    bool bound = false;
    bool funClone = false;
};

struct AccountSafetyEvent
{
    std::string type;   // "prompt" | "pin" | "lock"
    std::string action;
    std::string result;
    int triesLeft = 0;
    std::string until;
    std::string name;
};

struct PendingAccountSafetyToggle
{
    bool vault = false;
    int slot = -1;
};

enum class AccountSafetyTooltipColor
{
    White,
    Aqua,
    Yellow,
    Red,
};

struct AccountSafetyTooltipLine
{
    bool spacer = false;
    std::wstring text;
    AccountSafetyTooltipColor color = AccountSafetyTooltipColor::White;
};

enum class AccountSafetyToggleDecision
{
    RequestState,               // No C2 F5 21 snapshot yet; queue toggle & send HnmoAccountSafetyRequest
    FeatureOff,                 // itemLock.enabled is false and this slot is not locked
    ConfirmLock,                // Unlocked slot -> confirm with item name + waitHours before LockItem
    ConfirmCancelUnlock,        // Pending unlockAt -> ask "Keep waiting" / "Cancel unlocking" before LockItem
    SendUnlockNoPin,            // Locked, unlockAt empty, no PIN -> UnlockItem (0xFFFF)
    PromptPinThenUnlock,        // Locked, unlockAt empty, has PIN -> PIN dialog then UnlockItem
    SendUnlockInstantNoPin,     // Locked, unlockAt empty, instantUntil in future, no PIN -> immediate UnlockItem
    PromptPinThenUnlockInstant, // Locked, unlockAt empty, instantUntil in future, has PIN -> PIN dialog then immediate UnlockItem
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

    const std::vector<AccountSafetyLockEntry>& Locks() const { return m_locks; }
    const std::vector<AccountSafetyGiftMark>& Gifts() const { return m_gifts; }
    const std::optional<AccountSafetyEvent>& LastEvent() const { return m_event; }

    const AccountSafetyLockEntry* FindLock(bool vault, int slot) const;
    const AccountSafetyGiftMark* FindGift(bool vault, int slot) const;

    /// Queues a (vault, slot) Alt+RIGHT click that arrived before the first C2 F5 21 snapshot.
    void QueuePendingToggle(bool vault, int slot);
    bool HasPendingToggle() const { return m_pendingToggle.has_value(); }
    std::optional<PendingAccountSafetyToggle> TakePendingToggle();

    /// True once when the latest C2 F5 21 packet had event.type == "prompt" and !entered.
    bool ConsumePromptEvent();

    /// Decides what Alt+RIGHT click should do. Pass explicit UTC epoch seconds in tests.
    AccountSafetyToggleDecision DecideToggle(bool vault, int slot, std::int64_t nowEpochSeconds) const;
    AccountSafetyToggleDecision DecideToggle(bool vault, int slot) const;

    /// Builds tooltip lines for a locked and/or gift item, matching web accountSafety.ts.
    std::vector<AccountSafetyTooltipLine> BuildTooltipLines(bool vault, int slot, bool isVietnamese) const;

    /// Parses an ISO-8601 UTC timestamp ("YYYY-MM-DDTHH:MM:SS[.fff]Z") to Unix epoch seconds.
    static std::optional<std::int64_t> ParseUtcIsoSeconds(const std::string& iso);

    /// Formats an ISO-8601 UTC timestamp for display ("YYYY-MM-DD HH:MM UTC", or raw string if invalid).
    static std::string FormatUtcIsoDisplay(const std::string& iso);

    /// Formats an ISO-8601 UTC timestamp in Australia/Sydney local time (AEST/AEDT), matching web AccountSafety.sydney().
    /// Returns the raw string if invalid.
    static std::string FormatSydneyIsoDisplay(const std::string& iso);

    /// Current wall-clock UTC epoch seconds.
    static std::int64_t CurrentUtcEpochSeconds();

private:
    bool m_received = false;
    bool m_hasPin = false;
    bool m_entered = false;
    bool m_itemLockEnabled = false;
    int m_itemLockWaitHours = 0;
    bool m_promptPending = false;
    std::vector<AccountSafetyLockEntry> m_locks;
    std::vector<AccountSafetyGiftMark> m_gifts;
    std::optional<AccountSafetyEvent> m_event;
    std::optional<PendingAccountSafetyToggle> m_pendingToggle;
};

AccountSafetyState& AccountSafety();
} // namespace GameLogic::Items
