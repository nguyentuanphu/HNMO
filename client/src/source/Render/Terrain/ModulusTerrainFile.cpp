#include "Render/Terrain/ModulusTerrainFile.h"

#include "Render/Models/BmdModulusCipher.h"

#include <algorithm>

namespace Render::Terrain::ModulusTerrainFile
{
std::optional<std::vector<std::uint8_t>> Decode(std::span<const std::uint8_t> file, std::string_view magic)
{
    if (file.size() < magic.size() ||
        !std::equal(magic.begin(), magic.end(), file.begin(),
                    [](char expected, std::uint8_t actual) { return static_cast<std::uint8_t>(expected) == actual; }))
    {
        return std::nullopt;
    }

    std::vector<std::uint8_t> payload(file.begin() + static_cast<std::ptrdiff_t>(magic.size()), file.end());
    if (!Render::Models::BmdModulusCipher::DecryptRawInPlace(payload.data(), payload.size()))
    {
        return std::vector<std::uint8_t>{};
    }
    payload.erase(payload.begin(),
                  payload.begin() + static_cast<std::ptrdiff_t>(Render::Models::BmdModulusCipher::BodyOffset));
    return payload;
}
} // namespace Render::Terrain::ModulusTerrainFile
