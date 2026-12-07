#pragma once

#include <cstdint>
#include <optional>
#include <span>
#include <string_view>
#include <vector>

// The terrain files of later seasons (Season 9's EncTerrain<n>.map and .att): a 4-byte magic, then a
// ModulusCipher payload (Render/Models/BmdModulusCipher.h) whose body, from offset 34, is what MapFileDecrypt
// gives for a Season 6.3 file. The web game reads them the same way (web/src/formats.ts).
namespace Render::Terrain::ModulusTerrainFile
{
inline constexpr std::string_view MapMagic{"MAP\x01", 4};
inline constexpr std::string_view AttributeMagic{"ATT\x01", 4};

// The decrypted body of `file` when it starts with `magic`; nothing for a file without it (a Season 6.3
// file, for MapFileDecrypt). An empty body when the payload is too short to decrypt.
[[nodiscard]] std::optional<std::vector<std::uint8_t>> Decode(std::span<const std::uint8_t> file,
                                                              std::string_view magic);
} // namespace Render::Terrain::ModulusTerrainFile
