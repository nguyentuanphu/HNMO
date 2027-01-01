#pragma once

namespace mu::ui::window
{
    constexpr bool ShouldSendInventoryMove(int sourceStorageType, int sourceIndex,
                                           int targetStorageType, int targetIndex) noexcept
    {
        return targetIndex != sourceIndex || sourceStorageType != targetStorageType;
    }

    constexpr bool IsPersonalShopSourceInventory(bool isMainInventory, bool isExtInventory, bool isNullOwner) noexcept
    {
        return isMainInventory || isExtInventory || isNullOwner;
    }
} // namespace mu::ui::window
