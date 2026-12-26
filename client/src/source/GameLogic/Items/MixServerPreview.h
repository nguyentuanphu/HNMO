#pragma once

#include <algorithm>
#include <cstdint>
#include <optional>
#include <tuple>
#include <utility>
#include <vector>

namespace GameLogic::Items
{
// The zen a mix costs with the castle's tax. The server takes the tax only at the Chaos Goblin.
constexpr std::uint32_t MixPriceWithTax(std::uint32_t price, int taxRate, bool atChaosGoblin)
{
    return atChaosGoblin ? static_cast<std::uint32_t>(price + static_cast<std::uint64_t>(price) * taxRate / 100) : price;
}

// The server's answer to the items in the mix window (ItemCraftingPreviewExtended): the success rate with
// every bonus and the price without the tax. It counts only for the items it was sent for.
class MixServerPreview
{
public:
    using Item = std::tuple<int, int, int>; // type, level, durability

    struct Values
    {
        int successRate = 0;
        std::uint32_t price = 0;
    };

    void Set(std::vector<Item> items, int mixId, Values values)
    {
        std::ranges::sort(items);
        m_Items = std::move(items);
        m_MixId = mixId;
        m_Values = values;
    }

    // The server's values when it means the same mix of the same items.
    std::optional<Values> Find(std::vector<Item> items, int mixId) const
    {
        std::ranges::sort(items);
        if (m_MixId <= 0 || mixId != m_MixId || items != m_Items)
            return std::nullopt;
        return m_Values;
    }

private:
    std::vector<Item> m_Items;
    int m_MixId = 0;
    Values m_Values;
};
}
