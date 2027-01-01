#pragma once

#include <array>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <memory>
#include <mutex>
#include <optional>
#include <string>
#include <string_view>
#include <unordered_map>
#include <vector>

namespace Data::SeasonData
{
struct PakEntry
{
    uint8_t layer{0};
    bool compressed{false};
    uint64_t offset{0};
    uint64_t compressedSize{0};
    uint64_t uncompressedSize{0};
    std::array<uint8_t, 32> sha256{};
};

class HnmoPak
{
public:
    static constexpr std::string_view Magic = "HNMOPAK1";
    static constexpr uint32_t FormatVersion = 1;
    static constexpr std::string_view SignDomain = "HNMO-PAK-MANIFEST-V1\n";

    static std::optional<HnmoPak> Open(
        const std::filesystem::path& pakPath,
        const std::filesystem::path& manifestPath,
        const std::filesystem::path& sigPath,
        std::string_view publicKeyPem,
        std::string& errorOut);

    bool Contains(bool seasonNine, std::string_view path) const;
    bool HasLayer1(std::string_view path) const;
    bool DirectoryExists(std::string_view directoryPrefix, bool seasonNine = false) const;
    std::vector<std::string> ListFilesInDirectory(
        std::string_view directoryPrefix,
        std::string_view extension = {},
        bool seasonNine = false) const;
    std::vector<std::string> ListSubdirectories(
        std::string_view directoryPrefix,
        bool seasonNine = false) const;

    static HnmoPak CreateFromLayer0KeysForTests(const std::vector<std::string>& keys);
    static HnmoPak CreateFromLayeredKeysForTests(
        const std::vector<std::string>& layer0Keys,
        const std::vector<std::string>& layer1Keys);
    static HnmoPak CreateFromEntriesForTests(const std::vector<std::pair<std::string, std::string>>& entries);
    static HnmoPak CreateFromLayer1EntriesForTests(
        const std::vector<std::pair<std::string, std::vector<uint8_t>>>& entries);

    bool ReadEntry(
        bool seasonNine,
        std::string_view path,
        std::vector<uint8_t>& outBytes,
        std::string& errorOut) const;

    std::size_t EntryCount() const { return m_layer0.size() + m_layer1.size(); }

    bool HasOpenStream() const;
    void CloseCachedStream() const;

    static std::string NormalizeKey(std::string_view path);
    static bool IsSafeKey(std::string_view path);

    static bool VerifySignedManifest(
        std::string_view domain,
        const std::vector<uint8_t>& manifestBytes,
        const std::vector<uint8_t>& sigBytes,
        std::string_view publicKeyPem,
        std::string& errorOut,
        std::string_view label = "Data files");

    static std::string ComputeFileSha256Hex(const std::filesystem::path& filePath, bool& ok);

private:
    struct IoState
    {
        std::mutex mutex;
        std::ifstream stream;
    };

    std::filesystem::path m_pakPath;
    std::unordered_map<std::string, PakEntry> m_layer0;
    std::unordered_map<std::string, PakEntry> m_layer1;
    std::unordered_map<std::string, std::vector<uint8_t>> m_testContents;
    std::unordered_map<std::string, std::vector<uint8_t>> m_testLayer1Contents;
    mutable std::unique_ptr<IoState> m_ioState = std::make_unique<IoState>();
};
} // namespace Data::SeasonData
