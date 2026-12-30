#include "Core/Utilities/AssetLoaderGuard.h"

#include <algorithm>
#include <limits>

namespace Core::Utilities
{
namespace
{
[[nodiscard]] constexpr bool MulFits(std::size_t lhs, std::size_t rhs, std::size_t& out) noexcept
{
    if (rhs != 0 && lhs > (std::numeric_limits<std::size_t>::max)() / rhs)
    {
        return false;
    }
    out = lhs * rhs;
    return true;
}

[[nodiscard]] constexpr bool AddFits(std::size_t lhs, std::size_t rhs, std::size_t& out) noexcept
{
    if (rhs > (std::numeric_limits<std::size_t>::max)() - lhs)
    {
        return false;
    }
    out = lhs + rhs;
    return true;
}
} // namespace

AssetValidationResult ValidateBinaryFileHeader(std::span<const std::uint8_t> bytes,
                                               std::span<const std::uint8_t> expectedMagic,
                                               std::size_t minPayloadBytes) noexcept
{
    if (bytes.empty())
    {
        return {AssetValidationStatus::EmptyOrMissing, 0};
    }

    std::size_t required = 0;
    if (!AddFits(expectedMagic.size(), minPayloadBytes, required))
    {
        return {AssetValidationStatus::IntegerOverflow, 0};
    }

    if (bytes.size() < expectedMagic.size())
    {
        return {AssetValidationStatus::TruncatedHeader, required};
    }

    if (!expectedMagic.empty() && !std::equal(expectedMagic.begin(), expectedMagic.end(), bytes.begin()))
    {
        return {AssetValidationStatus::InvalidMagic, required};
    }

    if (bytes.size() < required)
    {
        return {AssetValidationStatus::TruncatedPayload, required};
    }

    return {AssetValidationStatus::Ok, required};
}

AssetValidationResult ValidateCheckedRecordCount(std::int64_t count, std::size_t recordSize,
                                                 std::size_t remainingBytes, std::int64_t maxCount) noexcept
{
    if (count < 0 || maxCount < 0 || count > maxCount)
    {
        return {AssetValidationStatus::CountOutOfBounds, 0};
    }

    std::size_t required = 0;
    if (!MulFits(static_cast<std::size_t>(count), recordSize, required))
    {
        return {AssetValidationStatus::IntegerOverflow, 0};
    }

    if (required > remainingBytes)
    {
        return {AssetValidationStatus::TruncatedPayload, required};
    }

    return {AssetValidationStatus::Ok, required};
}

AssetValidationResult ValidateTextureHeader(int width, int height, int maxWidth, int maxHeight, int channels,
                                            std::size_t availablePixelBytes) noexcept
{
    if (channels < 1 || channels > 4)
    {
        return {AssetValidationStatus::InvalidChannels, 0};
    }

    if (width <= 0 || height <= 0 || maxWidth <= 0 || maxHeight <= 0 || width > maxWidth || height > maxHeight)
    {
        return {AssetValidationStatus::InvalidDimensions, 0};
    }

    std::size_t pixelCount = 0;
    std::size_t required = 0;
    if (!MulFits(static_cast<std::size_t>(width), static_cast<std::size_t>(height), pixelCount) ||
        !MulFits(pixelCount, static_cast<std::size_t>(channels), required))
    {
        return {AssetValidationStatus::IntegerOverflow, 0};
    }

    if (availablePixelBytes < required)
    {
        return {AssetValidationStatus::TruncatedPayload, required};
    }

    return {AssetValidationStatus::Ok, required};
}

AssetValidationResult ValidateTextAssetBytes(std::span<const std::uint8_t> bytes, std::size_t maxBytes) noexcept
{
    if (bytes.empty())
    {
        return {AssetValidationStatus::EmptyOrMissing, 0};
    }

    if (bytes.size() > maxBytes)
    {
        return {AssetValidationStatus::CountOutOfBounds, maxBytes};
    }

    if (std::find(bytes.begin(), bytes.end(), std::uint8_t{0}) != bytes.end())
    {
        return {AssetValidationStatus::CorruptTextPayload, bytes.size()};
    }

    return {AssetValidationStatus::Ok, bytes.size()};
}
} // namespace Core::Utilities
