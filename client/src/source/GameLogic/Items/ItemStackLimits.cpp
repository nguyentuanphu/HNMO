#include "stdafx.h"
#include "GameLogic/Items/ItemStackLimits.h"

#include "json.hpp"

#include <algorithm>
#include <cstring>
#include <string>
#include <utility>

namespace GameLogic::Items
{
namespace
{
using nlohmann::json;

constexpr std::size_t JsonOffset = 5;
constexpr int MostPieces = 255;

struct ItemRange
{
    int group = 0;
    int first = 0;
    int last = 0;
};

// Reads `group:number` or `group:from-to`.
std::optional<ItemRange> ParseRange(const std::string& text)
{
    ItemRange range;
    char rest = 0;
    if (std::sscanf(text.c_str(), " %d : %d - %d %c", &range.group, &range.first, &range.last, &rest) != 3)
    {
        if (std::sscanf(text.c_str(), " %d : %d %c", &range.group, &range.first, &rest) != 2)
            return std::nullopt;
        range.last = range.first;
    }

    if (range.group < 0 || range.group >= MAX_ITEM_TYPE || range.first < 0 || range.last >= MAX_ITEM_INDEX)
        return std::nullopt;
    return range;
}

std::string Text(const json& object, const char* name)
{
    const auto value = object.find(name);
    return value != object.end() && value->is_string() ? value->get<std::string>() : std::string();
}

long long Number(const json& object, const char* name)
{
    const auto value = object.find(name);
    return value != object.end() && value->is_number() ? value->get<long long>() : 0;
}
} // namespace

void ItemStackLimits::Reset()
{
    m_entries.clear();
    m_kinds.clear();
    m_coinType.clear();
    m_balance = 0;
    m_message.clear();
}

std::string ItemStackLimits::TakeMessage()
{
    return std::exchange(m_message, {});
}

bool ItemStackLimits::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    if (data == nullptr || size <= JsonOffset || data[0] != 0xC2 || data[3] != 0xF5 || data[4] != 0x51)
        return false;

    const char* begin = reinterpret_cast<const char*>(data + JsonOffset);
    const char* end = std::find(begin, begin + (size - JsonOffset), '\0');
    const json state = json::parse(begin, end, nullptr, false);
    if (!state.is_object())
        return false;

    Reset();
    m_message = Text(state, "message");
    const auto enabled = state.find("enabled");
    const auto kinds = state.find("kinds");
    if (enabled == state.end() || !enabled->is_boolean() || !enabled->get<bool>() || kinds == state.end() ||
        !kinds->is_array())
    {
        return true;
    }

    m_coinType = Text(state, "coinType");
    m_balance = Number(state, "balance");
    for (const json& kind : *kinds)
    {
        if (!kind.is_object() || !kind.contains("items") || !kind["items"].is_array())
            continue;

        const auto limit = kind.find("limit");
        const auto unlocked = kind.find("unlocked");
        Entry entry;
        entry.limit = limit != kind.end() && limit->is_number_integer() ? std::clamp(limit->get<int>(), 1, MostPieces) : 1;
        entry.unlocked = unlocked != kind.end() && unlocked->is_boolean() && unlocked->get<bool>();
        m_kinds.push_back({Text(kind, "key"), Text(kind, "name"), entry.limit,
                           static_cast<int>(std::clamp<long long>(Number(kind, "price"), 0, 2'000'000'000)),
                           entry.unlocked, kind.contains("free") && kind["free"] == true});
        for (const json& item : kind["items"])
        {
            const auto range = item.is_string() ? ParseRange(item.get<std::string>()) : std::nullopt;
            if (!range)
                continue;
            for (int number = range->first; number <= range->last; ++number)
                m_entries.emplace(range->group * MAX_ITEM_INDEX + number, entry);
        }
    }
    return true;
}

std::optional<int> ItemStackLimits::LimitFor(int itemType) const
{
    const auto entry = m_entries.find(itemType);
    if (entry == m_entries.end() || !entry->second.unlocked)
        return std::nullopt;
    return entry->second.limit;
}

bool ItemStackLimits::CountsPieces(int itemType) const
{
    return m_entries.contains(itemType);
}

std::optional<bool> ItemStackLimits::CanStack(int sourceType, int sourceLevel, int targetType, int targetLevel,
                                              int targetPieces) const
{
    if (sourceType != targetType)
        return false;
    const std::optional<int> limit = LimitFor(sourceType);
    if (!limit)
        return std::nullopt;
    return sourceLevel == targetLevel && targetPieces < *limit;
}

ItemStackLimits& StackLimits()
{
    static ItemStackLimits limits;
    return limits;
}
} // namespace GameLogic::Items
