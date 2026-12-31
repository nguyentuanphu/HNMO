// Tests for CL-121c: Desktop C++ Packet-Parser Bounds & Truncation Fuzz/Unit Harness.

#include "doctest.h"

#include "Network/Server/PacketParserBounds.h"

#include <array>
#include <cstdint>
#include <vector>

using namespace Network::PacketBounds;

TEST_CASE("CL121c ValidateEnvelopeLength rejects all truncated 0..N-1 prefixes for C1 and C2 packets")
{
    const std::vector<std::uint8_t> validC1{0xC1u, 0x06u, 0xF5u, 0x61u, 0x01u, 0x02u};
    for (std::size_t len = 0; len < validC1.size(); ++len)
    {
        CHECK_FALSE(ValidateEnvelopeLength(std::span<const std::uint8_t>(validC1.data(), len), 4u));
    }
    CHECK(ValidateEnvelopeLength(validC1, 4u));

    const std::vector<std::uint8_t> validC2{0xC2u, 0x00u, 0x07u, 0x31u, 0x00u, 0x01u, 0x02u};
    for (std::size_t len = 0; len < validC2.size(); ++len)
    {
        CHECK_FALSE(ValidateEnvelopeLength(std::span<const std::uint8_t>(validC2.data(), len), 5u));
    }
    CHECK(ValidateEnvelopeLength(validC2, 5u));

    // Invalid frame type
    const std::array<std::uint8_t, 5> badType{0xFFu, 0x05u, 0x00u, 0x00u, 0x00u};
    CHECK_FALSE(ValidateEnvelopeLength(badType, 4u));
}

TEST_CASE("CL121c TrySliceSubspan and TrySliceBoundedItem reject OOB offsets, negative/zero, and oversized lengths")
{
    const std::array<std::uint8_t, 10> buf{0, 1, 2, 3, 4, 5, 6, 7, 8, 9};

    CHECK(TrySliceSubspan(buf, 10u).has_value());
    CHECK_FALSE(TrySliceSubspan(buf, 11u).has_value());
    CHECK_FALSE(TrySliceSubspan(buf, 9999u).has_value());

    CHECK(TrySliceBoundedItem(buf, 4u, 6).has_value());
    CHECK(TrySliceBoundedItem(buf, 4u, 6)->size() == 6u);

    // Zero, negative, or oversized CalcItemLength must fail safely.
    CHECK_FALSE(TrySliceBoundedItem(buf, 4u, 0).has_value());
    CHECK_FALSE(TrySliceBoundedItem(buf, 4u, -1).has_value());
    CHECK_FALSE(TrySliceBoundedItem(buf, 4u, 7).has_value());
    CHECK_FALSE(TrySliceBoundedItem(buf, 11u, 1).has_value());
}

TEST_CASE("CL121c ClampItemListCount and IsValidSlotIndex enforce Trade, Vault, Shop, Mix, and CharacterList bounds")
{
    CHECK(ClampItemListCount(-10, kMaxShopOrVaultSlots) == 0);
    CHECK(ClampItemListCount(0, kMaxShopOrVaultSlots) == 0);
    CHECK(ClampItemListCount(50, kMaxShopOrVaultSlots) == 50);
    // An extended vault holds 240 single-slot items; each of them has to be listed.
    CHECK(ClampItemListCount(240, kMaxShopOrVaultSlots) == 240);
    CHECK(ClampItemListCount(65535, kMaxShopOrVaultSlots) == kMaxShopOrVaultSlots);

    CHECK(IsValidSlotIndex(0, kMaxCharacterListSlots));
    CHECK(IsValidSlotIndex(4, kMaxCharacterListSlots));
    CHECK_FALSE(IsValidSlotIndex(-1, kMaxCharacterListSlots));
    CHECK_FALSE(IsValidSlotIndex(5, kMaxCharacterListSlots));

    CHECK(IsValidSlotIndex(31, kMaxTradeSlots));
    CHECK_FALSE(IsValidSlotIndex(32, kMaxTradeSlots));
    CHECK_FALSE(IsValidSlotIndex(255, kMaxTradeSlots));

    CHECK(IsValidSlotIndex(31, kMaxMixSlots));
    CHECK_FALSE(IsValidSlotIndex(32, kMaxMixSlots));
}
