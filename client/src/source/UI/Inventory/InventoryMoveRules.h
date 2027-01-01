#pragma once

namespace mu::ui::window
{
    constexpr bool ShouldSendInventoryMove(int sourceStorageType, int sourceIndex,
                                           int targetStorageType, int targetIndex) noexcept
    {
        return targetIndex != sourceIndex || sourceStorageType != targetStorageType;
    }
} // namespace mu::ui::window
