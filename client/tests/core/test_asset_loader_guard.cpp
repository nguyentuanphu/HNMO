#include <doctest/doctest.h>

#include "Core/Utilities/AssetLoaderGuard.h"

#include <array>
#include <cstdint>
#include <limits>
#include <vector>

using Core::Utilities::AssetValidationStatus;
using Core::Utilities::ValidateBinaryFileHeader;
using Core::Utilities::ValidateCheckedRecordCount;
using Core::Utilities::ValidateTextAssetBytes;
using Core::Utilities::ValidateTextureHeader;

TEST_CASE("AssetLoaderGuard rejects empty or missing binary files")
{
    const std::array<std::uint8_t, 3> bmdMagic{'B', 'M', 'D'};
    const std::vector<std::uint8_t> emptyBytes;

    const auto result = ValidateBinaryFileHeader(emptyBytes, bmdMagic, 1);
    CHECK_FALSE(result.ok());
    CHECK(result.status == AssetValidationStatus::EmptyOrMissing);
}

TEST_CASE("AssetLoaderGuard rejects truncated BMD header and invalid magic")
{
    const std::array<std::uint8_t, 3> bmdMagic{'B', 'M', 'D'};
    const std::array<std::uint8_t, 2> shortHeader{'B', 'M'};
    const std::array<std::uint8_t, 4> badMagic{'B', 'A', 'D', 0x0A};

    const auto shortRes = ValidateBinaryFileHeader(shortHeader, bmdMagic, 1);
    CHECK_FALSE(shortRes.ok());
    CHECK(shortRes.status == AssetValidationStatus::TruncatedHeader);

    const auto badMagicRes = ValidateBinaryFileHeader(badMagic, bmdMagic, 1);
    CHECK_FALSE(badMagicRes.ok());
    CHECK(badMagicRes.status == AssetValidationStatus::InvalidMagic);
}

TEST_CASE("AssetLoaderGuard rejects truncated BMD payload after valid magic")
{
    const std::array<std::uint8_t, 3> bmdMagic{'B', 'M', 'D'};
    const std::array<std::uint8_t, 4> headerOnly{'B', 'M', 'D', 0x0A};

    const auto result = ValidateBinaryFileHeader(headerOnly, bmdMagic, 39);
    CHECK_FALSE(result.ok());
    CHECK(result.status == AssetValidationStatus::TruncatedPayload);
    CHECK(result.requiredBytes == 42);
}

TEST_CASE("AssetLoaderGuard accepts valid BMD header and payload")
{
    const std::array<std::uint8_t, 3> bmdMagic{'B', 'M', 'D'};
    std::vector<std::uint8_t> valid(48, 0);
    valid[0] = 'B';
    valid[1] = 'M';
    valid[2] = 'D';
    valid[3] = 0x0A;

    const auto result = ValidateBinaryFileHeader(valid, bmdMagic, 39);
    CHECK(result.ok());
    CHECK(result.status == AssetValidationStatus::Ok);
}

TEST_CASE("AssetLoaderGuard rejects negative, oversized, overflowing, and truncated record counts")
{
    CHECK(ValidateCheckedRecordCount(-1, 80, 800, 4096).status == AssetValidationStatus::CountOutOfBounds);
    CHECK(ValidateCheckedRecordCount(4097, 80, 400000, 4096).status == AssetValidationStatus::CountOutOfBounds);
    CHECK(ValidateCheckedRecordCount(1000000, std::numeric_limits<std::size_t>::max() / 16, 1024,
                                     10000000).status == AssetValidationStatus::IntegerOverflow);
    CHECK(ValidateCheckedRecordCount(10, 80, 799, 4096).status == AssetValidationStatus::TruncatedPayload);

    const auto okRes = ValidateCheckedRecordCount(10, 80, 800, 4096);
    CHECK(okRes.ok());
    CHECK(okRes.requiredBytes == 800);
}

TEST_CASE("AssetLoaderGuard rejects corrupt OZJ/OZT texture dimensions, channels, and truncated pixels")
{
    CHECK(ValidateTextureHeader(0, 64, 2048, 2048, 4, 16384).status == AssetValidationStatus::InvalidDimensions);
    CHECK(ValidateTextureHeader(64, -1, 2048, 2048, 4, 16384).status == AssetValidationStatus::InvalidDimensions);
    CHECK(ValidateTextureHeader(4096, 64, 2048, 2048, 4, 1048576).status == AssetValidationStatus::InvalidDimensions);
    CHECK(ValidateTextureHeader(64, 64, 2048, 2048, 0, 16384).status == AssetValidationStatus::InvalidChannels);
    CHECK(ValidateTextureHeader(64, 64, 2048, 2048, 5, 32768).status == AssetValidationStatus::InvalidChannels);
    CHECK(ValidateTextureHeader(64, 64, 2048, 2048, 4, 16383).status == AssetValidationStatus::TruncatedPayload);

    const auto okRes = ValidateTextureHeader(64, 64, 2048, 2048, 4, 16384);
    CHECK(okRes.ok());
    CHECK(okRes.requiredBytes == 16384);
}

TEST_CASE("AssetLoaderGuard rejects empty, oversized, or NUL-corrupted text/localization files")
{
    const std::vector<std::uint8_t> emptyText;
    CHECK(ValidateTextAssetBytes(emptyText, 65536).status == AssetValidationStatus::EmptyOrMissing);

    const std::array<std::uint8_t, 5> tooBig{'a', 'b', 'c', 'd', 'e'};
    CHECK(ValidateTextAssetBytes(tooBig, 4).status == AssetValidationStatus::CountOutOfBounds);

    const std::array<std::uint8_t, 5> nulCorrupt{'h', 'e', '\0', 'l', 'o'};
    CHECK(ValidateTextAssetBytes(nulCorrupt, 64).status == AssetValidationStatus::CorruptTextPayload);

    const std::array<std::uint8_t, 4> validText{'T', 'e', 's', 't'};
    CHECK(ValidateTextAssetBytes(validText, 64).ok());
}
