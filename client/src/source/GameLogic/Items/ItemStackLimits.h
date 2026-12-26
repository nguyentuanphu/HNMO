#pragma once

// How many pieces of an item one slot holds, as the server announces it (C2 F5 51). The original client knows only
// the limits of its potions; jewels, tickets, boxes and crafting materials stack on this server too, some of them
// after the account unlocked their kind.
#include <cstddef>
#include <cstdint>
#include <optional>
#include <string>
#include <unordered_map>
#include <vector>

namespace GameLogic::Items
{
/// A kind of items as the server describes it, for the unlock menu.
struct ItemStackKind
{
    std::string key;
    std::string name; // in the player's language, UTF-8
    int limit = 0;
    int price = 0; // in coins; 0 can't be bought
    bool unlocked = false;
    bool free = false; // stacks for everybody, there is nothing to unlock
};

class ItemStackLimits
{
public:
    /// Forgets the limits: they belong to the account which just entered.
    void Reset();

    /// Reads the server's answer. False when it isn't one, the limits stay as they were then.
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

    /// Every kind, in the server's order. Empty when the host switched the bigger stacks off.
    const std::vector<ItemStackKind>& Kinds() const { return m_kinds; }

    /// The coin which pays an unlock (the server's name of it), and how many of it the account has.
    const std::string& CoinType() const { return m_coinType; }
    long long Balance() const { return m_balance; }

    /// What the server says about the last split or unlock (UTF-8), once; empty when there is nothing new.
    std::string TakeMessage();

    /// The limit for this account, or nothing where the item's own limit counts (another item, or a locked kind).
    std::optional<int> LimitFor(int itemType) const;

    /// Whether the durability of the item is a number of pieces, also when this account didn't unlock its kind.
    bool CountsPieces(int itemType) const;

    /// Whether the server puts `source` on `target`, or nothing where the item's own limit counts. A target with room
    /// takes what fits; the rest stays in the source's slot. Items of another level never stack.
    std::optional<bool> CanStack(int sourceType, int sourceLevel, int targetType, int targetLevel,
                                 int targetPieces) const;

private:
    struct Entry
    {
        int limit = 0;
        bool unlocked = false;
    };

    std::unordered_map<int, Entry> m_entries;
    std::vector<ItemStackKind> m_kinds;
    std::string m_coinType;
    long long m_balance = 0;
    std::string m_message;
};

ItemStackLimits& StackLimits();
} // namespace GameLogic::Items
