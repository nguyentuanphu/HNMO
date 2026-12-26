#pragma once

// How many pieces of an item one slot holds, as the server announces it (C2 F5 51). The original client knows only
// the limits of its potions; jewels, tickets, boxes and crafting materials stack on this server too, some of them
// after the account unlocked their kind.
#include <cstddef>
#include <cstdint>
#include <optional>
#include <unordered_map>

namespace GameLogic::Items
{
class ItemStackLimits
{
public:
    /// Forgets the limits: they belong to the account which just entered.
    void Reset();

    /// Reads the server's answer. False when it isn't one, the limits stay as they were then.
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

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
};

ItemStackLimits& StackLimits();
} // namespace GameLogic::Items
