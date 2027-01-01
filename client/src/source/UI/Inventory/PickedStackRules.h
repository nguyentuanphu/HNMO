#pragma once

namespace mu::ui::inventory
{
    constexpr bool ShouldUpdatePickedDurability(bool hasPickedItem, int sourceStorageType, int sourceSlot,
                                                int inventoryStorageType, int packetSlot) noexcept
    {
        return hasPickedItem && sourceStorageType == inventoryStorageType && sourceSlot == packetSlot;
    }

    constexpr bool ShouldRestorePickedStackOnModify(bool hasPickedItem, int sourceStorageType, int sourceSlot,
                                                     int inventoryStorageType, int modifiedSlot,
                                                     int durability) noexcept
    {
        return hasPickedItem && sourceStorageType == inventoryStorageType && sourceSlot != modifiedSlot &&
               durability > 0;
    }
} // namespace mu::ui::inventory
