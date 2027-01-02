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
#include <utility>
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
    uint8_t pack{0}; // index into HnmoPak::PackNames
};

// A pack as the signed manifest names it.
struct PackFile
{
    std::string name; // file name below Data
    uint64_t size{0};
    std::string sha256; // of the whole file, lower case
};

// The data of the installed game: the packs Data/hnmo*.pak and the one signed manifest which names them all, so
// that an update downloads only the packs which changed and packs of two releases never go together.
class HnmoPak
{
public:
    static constexpr std::string_view Magic = "HNMOPAK1";
    static constexpr uint32_t FormatVersion = 1;
    static constexpr uint32_t ManifestSchemaVersion = 1;
    static constexpr std::string_view ManifestFormat = "HNMOPAK1";
    static constexpr std::string_view ManifestName = "hnmo.pak.manifest.json";
    static constexpr std::string_view SignatureName = "hnmo.pak.manifest.json.sig";
    static constexpr std::string_view SignDomain = "HNMO-PAK-MANIFEST-V1\n";
    // All packs, in the order of the manifest. PACKS in web/tools/hnmo/pack-client-data.py makes them.
    // The first has the name of the only pack of 1.0.9 and older, which an update replaces by it.
    static constexpr std::array<std::string_view, 6> PackNames = {
        "hnmo.pak", "hnmo-monster.pak", "hnmo-character.pak", "hnmo-map.pak", "hnmo-sound.pak", "hnmo-season9.pak"};

    // Opens all packs of a Data folder: the manifest's signature, then size, header and index of every pack against it.
    // The index holds the SHA-256 of every entry, which ReadEntry checks. The hash of the whole files (Packs) is the
    // caller's to check.
    static std::optional<HnmoPak> Open(
        const std::filesystem::path& dataDir,
        std::string_view publicKeyPem,
        std::string& errorOut);

    // The pack (index into PackNames) an entry belongs to: Season 9's layer, else its first folder below data/.
    static std::size_t PackOfEntry(uint8_t layer, std::string_view key);

    // The opened packs as the manifest names them; empty for the packs the tests make up.
    const std::vector<PackFile>& Packs() const { return m_packs; }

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
    // The SHA-256 of every file, in the order of the paths, computed on a few threads; empty for a file that cannot be read.
    static std::vector<std::string> ComputeFileSha256Hex(const std::vector<std::filesystem::path>& filePaths);

private:
    struct IoState
    {
        std::filesystem::path path;
        std::mutex mutex;
        std::ifstream stream;
    };

    bool OpenPack(
        const std::filesystem::path& pakPath,
        std::size_t pack,
        uint32_t expectedCount,
        uint64_t expectedIndexOffset,
        const std::string& expectedIndexSha,
        std::string& errorOut);

    std::vector<PackFile> m_packs;
    std::unordered_map<std::string, PakEntry> m_layer0;
    std::unordered_map<std::string, PakEntry> m_layer1;
    std::unordered_map<std::string, std::vector<uint8_t>> m_testContents;
    std::unordered_map<std::string, std::vector<uint8_t>> m_testLayer1Contents;
    std::vector<std::unique_ptr<IoState>> m_ioStates; // one per pack
};
} // namespace Data::SeasonData
