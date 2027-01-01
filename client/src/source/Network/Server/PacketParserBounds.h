// <copyright file="PacketParserBounds.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include <cstddef>
#include <cstdint>
#include <optional>
#include <span>

namespace Network::PacketBounds
{
inline constexpr int kMaxCharacterListSlots = 5;
inline constexpr int kMaxTradeSlots = 32;
// A shop lists up to 120 slots, a vault with its extension 2 x 120 (one item per slot).
inline constexpr int kMaxShopOrVaultSlots = 240;
inline constexpr int kMaxMixSlots = 32;

/// Safely slices `buffer` starting at `offset`; returns `std::nullopt` if `offset > buffer.size()`.
[[nodiscard]] std::optional<std::span<const std::uint8_t>> TrySliceSubspan(
    std::span<const std::uint8_t> buffer,
    std::size_t offset) noexcept;

/// Safely slices a variable-length item payload at `offset` with computed length `calcLength`.
/// Rejects `offset > buffer.size()`, `calcLength <= 0`, and `calcLength > remaining`.
[[nodiscard]] std::optional<std::span<const std::uint8_t>> TrySliceBoundedItem(
    std::span<const std::uint8_t> buffer,
    std::size_t offset,
    int calcLength) noexcept;

/// Clamps a packet-supplied item/entry count into `[0, maxItems]`.
[[nodiscard]] int ClampItemListCount(int rawCount, int maxItems) noexcept;

/// Returns true if `slotIndex` is within `[0, maxSlots)`.
[[nodiscard]] bool IsValidSlotIndex(int slotIndex, int maxSlots) noexcept;

/// Validates C1/C3 (1-byte length at [1]) or C2/C4 (2-byte big-endian length at [1..2]) packet framing.
[[nodiscard]] bool ValidateEnvelopeLength(
    std::span<const std::uint8_t> packet,
    std::size_t minHeaderSize) noexcept;
} // namespace Network::PacketBounds
