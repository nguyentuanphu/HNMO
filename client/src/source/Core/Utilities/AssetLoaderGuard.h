#pragma once

#include <cstddef>
#include <cstdint>
#include <span>

namespace Core::Utilities
{
enum class AssetValidationStatus : std::uint8_t
{
    Ok = 0,
    EmptyOrMissing,
    TruncatedHeader,
    InvalidMagic,
    CountOutOfBounds,
    IntegerOverflow,
    TruncatedPayload,
    InvalidDimensions,
    InvalidChannels,
    CorruptTextPayload,
};

struct AssetValidationResult
{
    AssetValidationStatus status = AssetValidationStatus::Ok;
    std::size_t requiredBytes = 0;

    [[nodiscard]] constexpr bool ok() const noexcept
    {
        return status == AssetValidationStatus::Ok;
    }
};

[[nodiscard]] AssetValidationResult ValidateBinaryFileHeader(std::span<const std::uint8_t> bytes,
                                                             std::span<const std::uint8_t> expectedMagic,
                                                             std::size_t minPayloadBytes) noexcept;

[[nodiscard]] AssetValidationResult ValidateCheckedRecordCount(std::int64_t count, std::size_t recordSize,
                                                               std::size_t remainingBytes,
                                                               std::int64_t maxCount) noexcept;

[[nodiscard]] AssetValidationResult ValidateTextureHeader(int width, int height, int maxWidth, int maxHeight,
                                                          int channels, std::size_t availablePixelBytes) noexcept;

[[nodiscard]] AssetValidationResult ValidateTextAssetBytes(std::span<const std::uint8_t> bytes,
                                                           std::size_t maxBytes) noexcept;
} // namespace Core::Utilities
