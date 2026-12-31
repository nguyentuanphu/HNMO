// <copyright file="PacketParserBounds.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "Network/Server/PacketParserBounds.h"

#include <algorithm>

namespace Network::PacketBounds
{
std::optional<std::span<const std::uint8_t>> TrySliceSubspan(
    std::span<const std::uint8_t> buffer,
    std::size_t offset) noexcept
{
    if (offset > buffer.size())
    {
        return std::nullopt;
    }
    return buffer.subspan(offset);
}

std::optional<std::span<const std::uint8_t>> TrySliceBoundedItem(
    std::span<const std::uint8_t> buffer,
    std::size_t offset,
    int calcLength) noexcept
{
    if (offset > buffer.size() || calcLength <= 0)
    {
        return std::nullopt;
    }
    const std::size_t remaining = buffer.size() - offset;
    const auto len = static_cast<std::size_t>(calcLength);
    if (len > remaining)
    {
        return std::nullopt;
    }
    return buffer.subspan(offset, len);
}

int ClampItemListCount(int rawCount, int maxItems) noexcept
{
    if (maxItems <= 0)
    {
        return 0;
    }
    return std::clamp(rawCount, 0, maxItems);
}

bool IsValidSlotIndex(int slotIndex, int maxSlots) noexcept
{
    return maxSlots > 0 && slotIndex >= 0 && slotIndex < maxSlots;
}

bool ValidateEnvelopeLength(
    std::span<const std::uint8_t> packet,
    std::size_t minHeaderSize) noexcept
{
    if (packet.empty() || packet.size() < minHeaderSize)
    {
        return false;
    }

    const std::uint8_t type = packet[0];
    if (type == 0xC1u || type == 0xC3u)
    {
        if (packet.size() < 3u)
        {
            return false;
        }
        const std::size_t declared = packet[1];
        return declared >= minHeaderSize && declared <= packet.size();
    }
    if (type == 0xC2u || type == 0xC4u)
    {
        if (packet.size() < 4u)
        {
            return false;
        }
        const std::size_t declared = (static_cast<std::size_t>(packet[1]) << 8) | packet[2];
        return declared >= minHeaderSize && declared <= packet.size();
    }

    return false;
}
} // namespace Network::PacketBounds
