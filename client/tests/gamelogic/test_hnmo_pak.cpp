#include "doctest.h"

#include "Data/SeasonData/HnmoPak.h"
#include "Data/SeasonData/SeasonDataRoot.h"

#include <algorithm>
#include <array>
#include <cstring>
#include <filesystem>
#include <fstream>
#include "json.hpp"
#include <openssl/bio.h>
#include <openssl/evp.h>
#include <openssl/pem.h>
#include <openssl/sha.h>
#include <string>
#include <vector>

namespace
{
void AppendLE32(std::vector<uint8_t>& buf, uint32_t v)
{
    for (int i = 0; i < 4; ++i)
    {
        buf.push_back(static_cast<uint8_t>((v >> (i * 8)) & 0xFF));
    }
}

void AppendLE16(std::vector<uint8_t>& buf, uint16_t v)
{
    buf.push_back(static_cast<uint8_t>(v & 0xFF));
    buf.push_back(static_cast<uint8_t>((v >> 8) & 0xFF));
}

void AppendLE64(std::vector<uint8_t>& buf, uint64_t v)
{
    for (int i = 0; i < 8; ++i)
    {
        buf.push_back(static_cast<uint8_t>((v >> (i * 8)) & 0xFF));
    }
}

std::string ToHex(const uint8_t* p, std::size_t n)
{
    static constexpr char Hex[] = "0123456789abcdef";
    std::string s(n * 2, '\0');
    for (std::size_t i = 0; i < n; ++i)
    {
        s[i * 2] = Hex[(p[i] >> 4) & 0x0F];
        s[i * 2 + 1] = Hex[p[i] & 0x0F];
    }
    return s;
}

std::string Base64Encode(const std::vector<uint8_t>& data)
{
    BIO* b64 = BIO_new(BIO_f_base64());
    BIO_set_flags(b64, BIO_FLAGS_BASE64_NO_NL);
    BIO* bmem = BIO_new(BIO_s_mem());
    b64 = BIO_push(b64, bmem);
    BIO_write(b64, data.data(), static_cast<int>(data.size()));
    BIO_flush(b64);
    BUF_MEM* bptr = nullptr;
    BIO_get_mem_ptr(b64, &bptr);
    std::string res(bptr->data, bptr->length);
    BIO_free_all(b64);
    return res;
}

std::string Sha256Hex(const std::vector<uint8_t>& bytes)
{
    uint8_t digest[SHA256_DIGEST_LENGTH]{};
    SHA256(bytes.data(), bytes.size(), digest);
    return ToHex(digest, SHA256_DIGEST_LENGTH);
}

void WriteBytes(const std::filesystem::path& path, const std::vector<uint8_t>& bytes)
{
    std::filesystem::create_directories(path.parent_path());
    std::ofstream out(path, std::ios::binary);
    out.write(reinterpret_cast<const char*>(bytes.data()), static_cast<std::streamsize>(bytes.size()));
}

void WriteText(const std::filesystem::path& path, const std::string& text)
{
    WriteBytes(path, {text.begin(), text.end()});
}

std::vector<uint8_t> ReadBytes(const std::filesystem::path& path)
{
    std::ifstream in(path, std::ios::binary);
    return {std::istreambuf_iterator<char>(in), std::istreambuf_iterator<char>()};
}

class SigningKey
{
public:
    SigningKey()
    {
        EVP_PKEY_CTX* kctx = EVP_PKEY_CTX_new_id(EVP_PKEY_ED25519, nullptr);
        REQUIRE(kctx != nullptr);
        REQUIRE(EVP_PKEY_keygen_init(kctx) == 1);
        REQUIRE(EVP_PKEY_keygen(kctx, &m_key) == 1);
        EVP_PKEY_CTX_free(kctx);
        BIO* pubBio = BIO_new(BIO_s_mem());
        REQUIRE(PEM_write_bio_PUBKEY(pubBio, m_key) == 1);
        BUF_MEM* pubMem = nullptr;
        BIO_get_mem_ptr(pubBio, &pubMem);
        m_publicPem.assign(pubMem->data, pubMem->length);
        BIO_free(pubBio);
    }
    SigningKey(const SigningKey&) = delete;
    SigningKey& operator=(const SigningKey&) = delete;
    ~SigningKey() { EVP_PKEY_free(m_key); }

    const std::string& PublicPem() const { return m_publicPem; }

    std::string Sign(std::string_view domain, const std::string& body) const
    {
        std::vector<uint8_t> payload(domain.begin(), domain.end());
        payload.insert(payload.end(), body.begin(), body.end());
        EVP_MD_CTX* mctx = EVP_MD_CTX_new();
        REQUIRE(EVP_DigestSignInit(mctx, nullptr, nullptr, nullptr, m_key) == 1);
        size_t sigLen = 0;
        REQUIRE(EVP_DigestSign(mctx, nullptr, &sigLen, payload.data(), payload.size()) == 1);
        std::vector<uint8_t> raw(sigLen);
        REQUIRE(EVP_DigestSign(mctx, raw.data(), &sigLen, payload.data(), payload.size()) == 1);
        raw.resize(sigLen);
        EVP_MD_CTX_free(mctx);
        return nlohmann::json{{"schemaVersion", 1}, {"algorithm", "Ed25519"}, {"signature", Base64Encode(raw)}}.dump();
    }

private:
    EVP_PKEY* m_key = nullptr;
    std::string m_publicPem;
};

struct TestEntry
{
    uint8_t layer;
    std::string key;
    std::string content;
};

using HnmoPak = Data::SeasonData::HnmoPak;

// The bytes of one pack with these entries (stored, not compressed) and its line of the manifest.
std::pair<std::vector<uint8_t>, nlohmann::json> MakePack(std::string_view name, const std::vector<TestEntry>& entries)
{
    std::vector<uint8_t> bytes(24, 0);
    std::vector<uint8_t> index;
    for (const TestEntry& entry : entries)
    {
        uint8_t sha[SHA256_DIGEST_LENGTH]{};
        SHA256(reinterpret_cast<const uint8_t*>(entry.content.data()), entry.content.size(), sha);
        index.push_back(entry.layer);
        index.push_back(0);
        AppendLE16(index, static_cast<uint16_t>(entry.key.size()));
        AppendLE64(index, bytes.size());
        AppendLE64(index, entry.content.size());
        AppendLE64(index, entry.content.size());
        index.insert(index.end(), sha, sha + 32);
        index.insert(index.end(), entry.key.begin(), entry.key.end());
        bytes.insert(bytes.end(), entry.content.begin(), entry.content.end());
    }
    const uint64_t indexOffset = bytes.size();
    bytes.insert(bytes.end(), index.begin(), index.end());
    std::vector<uint8_t> header(HnmoPak::Magic.begin(), HnmoPak::Magic.end());
    AppendLE32(header, 1);
    AppendLE32(header, static_cast<uint32_t>(entries.size()));
    AppendLE64(header, indexOffset);
    std::copy(header.begin(), header.end(), bytes.begin());
    nlohmann::json line = {
        {"name", name},
        {"size", bytes.size()},
        {"sha256", Sha256Hex(bytes)},
        {"entryCount", entries.size()},
        {"indexOffset", indexOffset},
        {"indexSha256", Sha256Hex(index)},
    };
    return {std::move(bytes), std::move(line)};
}

// Writes one pack per entry of `packs` (in the order of PackNames; missing ones are empty) and returns the manifest.
nlohmann::json WritePacks(const std::filesystem::path& dataDir, std::vector<std::vector<TestEntry>> packs)
{
    packs.resize(HnmoPak::PackNames.size());
    nlohmann::json manifest = {
        {"schemaVersion", 1}, {"format", "HNMOPAK1"}, {"packs", nlohmann::json::array()}};
    for (std::size_t i = 0; i < packs.size(); ++i)
    {
        auto [bytes, line] = MakePack(HnmoPak::PackNames[i], packs[i]);
        WriteBytes(dataDir / HnmoPak::PackNames[i], bytes);
        manifest["packs"].push_back(line);
    }
    return manifest;
}

void WriteManifest(const std::filesystem::path& dataDir, const nlohmann::json& manifest, const SigningKey& key)
{
    const std::string body = manifest.dump();
    WriteText(dataDir / HnmoPak::ManifestName, body);
    WriteText(dataDir / HnmoPak::SignatureName, key.Sign(HnmoPak::SignDomain, body));
}

std::filesystem::path FreshDir(const char* name)
{
    const auto dir = std::filesystem::temp_directory_path() / name;
    std::filesystem::remove_all(dir);
    std::filesystem::create_directories(dir);
    return dir;
}

std::vector<std::vector<TestEntry>> SamplePacks(const std::string& itemText = "season6-sword")
{
    return {
        {{0, "data/interface/button.ozt", "button"}, {0, "shaders/basic.vert", "shader"}},
        {{0, "data/monster/monster01.bmd", "monster"}},
        {{0, "data/item/sword.bmd", itemText}},
        {{0, "data/object1/tree.bmd", "tree"}, {0, "data/world1/terrain.map", "terrain"}},
        {{0, "data/sound/hit.ogg", "hit"}},
        {{1, "data/item/sword.bmd", "season9-sword"}},
    };
}
} // namespace

TEST_CASE("HnmoPak opens all packs under one signed manifest and reads each entry from its pack")
{
    const SigningKey key;
    const auto dir = FreshDir("hnmo_pak_test");
    WriteManifest(dir, WritePacks(dir, SamplePacks()), key);

    std::string err;
    auto pak = HnmoPak::Open(dir, key.PublicPem(), err);
    REQUIRE_MESSAGE(pak.has_value(), err);
    CHECK(pak->EntryCount() == 8);
    CHECK(pak->Packs().size() == HnmoPak::PackNames.size());
    CHECK(pak->HasOpenStream());

    const auto read = [&](bool seasonNine, std::string_view path)
    {
        std::vector<uint8_t> bytes;
        REQUIRE_MESSAGE(pak->ReadEntry(seasonNine, path, bytes, err), err);
        return std::string(bytes.begin(), bytes.end());
    };
    CHECK(read(false, "Data\\Item\\Sword.bmd") == "season6-sword");
    CHECK(read(true, "Data\\Item\\Sword.bmd") == "season9-sword");
    CHECK(read(true, "Data\\Monster\\Monster01.bmd") == "monster");
    CHECK(read(false, "Data/Sound/hit.ogg") == "hit");
    CHECK(read(false, "shaders/basic.vert") == "shader");

    // Closing the handles still permits a transparent reopen of the right pack.
    pak->CloseCachedStream();
    CHECK_FALSE(pak->HasOpenStream());
    CHECK(read(false, "Data/World1/terrain.map") == "terrain");
    CHECK(pak->HasOpenStream());

    pak.reset();
    std::filesystem::remove_all(dir);
}

TEST_CASE("HnmoPak: the pack of an entry follows its season and first folder")
{
    const auto packOf = [](uint8_t layer, std::string_view path) { return HnmoPak::PackNames[HnmoPak::PackOfEntry(layer, path)]; };
    CHECK(packOf(0, "data/interface/a.ozt") == "hnmo.pak");
    CHECK(packOf(0, "data/local/eng/text.bmd") == "hnmo.pak");
    CHECK(packOf(0, "data/monsters/table.json") == "hnmo.pak");
    CHECK(packOf(0, "data/items/table.json") == "hnmo.pak");
    CHECK(packOf(0, "data/item") == "hnmo.pak");
    CHECK(packOf(0, "fonts/a.ttf") == "hnmo.pak");
    CHECK(packOf(0, "data/monster/a.bmd") == "hnmo-monster.pak");
    CHECK(packOf(0, "data/npc/a.bmd") == "hnmo-monster.pak");
    CHECK(packOf(0, "data/item/a.bmd") == "hnmo-character.pak");
    CHECK(packOf(0, "data/player/a.bmd") == "hnmo-character.pak");
    CHECK(packOf(0, "data/object12/a.bmd") == "hnmo-map.pak");
    CHECK(packOf(0, "data/world1/a.map") == "hnmo-map.pak");
    CHECK(packOf(0, "data/music/a.mp3") == "hnmo-sound.pak");
    CHECK(packOf(0, "data/sound/a.ogg") == "hnmo-sound.pak");
    CHECK(packOf(1, "data/interface/a.ozt") == "hnmo-season9.pak");
}

TEST_CASE("HnmoPak refuses missing, changed, swapped and mixed packs")
{
    const SigningKey key;
    const auto dir = FreshDir("hnmo_pak_mix_test");
    const nlohmann::json good = WritePacks(dir, SamplePacks());
    WriteManifest(dir, good, key);
    const auto oldRelease = FreshDir("hnmo_pak_mix_old");
    WritePacks(oldRelease, SamplePacks("another-sword"));

    // InitializePak, as the game calls it at the start: it also hashes every pack as a whole.
    const auto refused = [&](const char* what)
    {
        CAPTURE(what);
        std::string err;
        CHECK_FALSE(Data::SeasonData::InitializePak(err, dir, true, key.PublicPem()));
        CHECK_MESSAGE(err.find("Repair files") != std::string::npos, err);
        CHECK_FALSE(Data::SeasonData::IsPakActive());
        return err;
    };
    const auto accepted = [&]
    {
        std::string err;
        CHECK_MESSAGE(Data::SeasonData::InitializePak(err, dir, true, key.PublicPem()), err);
        Data::SeasonData::ResetPakForTests();
    };
    accepted();

    for (const std::string_view name : HnmoPak::PackNames)
    {
        CAPTURE(name);
        const auto path = dir / name;
        const auto bytes = ReadBytes(path);

        std::filesystem::remove(path);
        CHECK(refused("missing").find(name) != std::string::npos);
        std::filesystem::create_directory(path);
        refused("a folder of that name");
        std::filesystem::remove(path);

        auto changed = bytes;
        changed.back() ^= 0xFF;
        WriteBytes(path, changed);
        CHECK(refused("index changed").find(name) != std::string::npos);

        // The first byte of the content: the index is as signed, only the hash of the whole file tells.
        changed = bytes;
        changed[24] ^= 0xFF;
        WriteBytes(path, changed);
        CHECK(refused("content changed").find(name) != std::string::npos);

        changed = bytes;
        changed.push_back(0);
        WriteBytes(path, changed);
        refused("longer");

        WriteBytes(path, bytes);
        accepted();
    }

    // A pack of another release, and one pack under the name of another.
    const auto character = dir / "hnmo-character.pak";
    const auto characterBytes = ReadBytes(character);
    WriteBytes(character, ReadBytes(oldRelease / "hnmo-character.pak"));
    refused("pack of another release");
    WriteBytes(character, ReadBytes(dir / "hnmo-map.pak"));
    refused("swapped pack");
    WriteBytes(character, characterBytes);

    // Signed, but not the list of packs this game knows.
    const auto refusedManifest = [&](const char* what, const nlohmann::json& manifest)
    {
        WriteManifest(dir, manifest, key);
        refused(what);
    };
    nlohmann::json bad = good;
    bad["packs"].erase(5);
    refusedManifest("a pack left out", bad);
    bad = good;
    std::swap(bad["packs"][0], bad["packs"][1]);
    refusedManifest("another order", bad);
    bad = good;
    bad["packs"][5]["name"] = "hnmo-map.pak";
    refusedManifest("a pack twice", bad);
    bad = good;
    bad["packs"][0]["name"] = "../hnmo.pak";
    refusedManifest("a path as name", bad);
    bad = good;
    bad["packs"][0]["sha256"] = std::string(64, '0');
    refusedManifest("another hash", bad);
    bad = good;
    bad["schemaVersion"] = 2;
    refusedManifest("a later version", bad);
    bad = good;
    bad["schemaVersion"] = "1";
    refusedManifest("a wrong type", bad);
    // The manifest of 1.0.9, which names hnmo.pak only.
    bad = good;
    bad.erase("packs");
    bad["entryCount"] = good["packs"][0]["entryCount"];
    bad["indexOffset"] = good["packs"][0]["indexOffset"];
    bad["indexSha256"] = good["packs"][0]["indexSha256"];
    bad["pakSize"] = good["packs"][0]["size"];
    refusedManifest("the manifest of 1.0.9", bad);

    // Signed by another key, and changed after the signature.
    WriteManifest(dir, good, SigningKey{});
    refused("another key");
    WriteManifest(dir, good, key);
    WriteText(dir / HnmoPak::ManifestName, good.dump(1));
    refused("manifest changed after the signature");
    WriteManifest(dir, good, key);
    accepted();

    std::filesystem::remove_all(dir);
    std::filesystem::remove_all(oldRelease);
}

TEST_CASE("HnmoPak refuses an entry of another pack, an entry twice and an unknown layer")
{
    const SigningKey key;
    const auto dir = FreshDir("hnmo_pak_group_test");
    const auto opens = [&](std::vector<std::vector<TestEntry>> packs)
    {
        WriteManifest(dir, WritePacks(dir, std::move(packs)), key);
        std::string err;
        const bool ok = HnmoPak::Open(dir, key.PublicPem(), err).has_value();
        CHECK((ok || err.find("Repair files") != std::string::npos));
        return ok;
    };
    CHECK(opens({{{0, "data/local/a.txt", "a"}}}));
    CHECK_FALSE(opens({{{0, "data/item/a.bmd", "a"}}}));
    CHECK_FALSE(opens({{{1, "data/local/a.txt", "a"}}}));
    CHECK_FALSE(opens({{{2, "data/local/a.txt", "a"}}}));
    CHECK_FALSE(opens({{{0, "data/local/a.txt", "a"}, {0, "data/local/A.txt", "b"}}}));
    std::filesystem::remove_all(dir);
}

TEST_CASE("HnmoPak hashes many files at once and gives no hash for one it cannot read")
{
    const auto dir = FreshDir("hnmo_pak_hash_test");
    std::vector<std::filesystem::path> paths;
    std::vector<std::string> expected;
    for (int i = 0; i < 20; ++i)
    {
        const std::vector<uint8_t> bytes(static_cast<std::size_t>(i) * 100'003, static_cast<uint8_t>(i));
        paths.push_back(dir / std::to_string(i));
        WriteBytes(paths.back(), bytes);
        expected.push_back(Sha256Hex(bytes));
    }
    paths.insert(paths.begin() + 7, dir / "missing");
    expected.insert(expected.begin() + 7, "");
    CHECK(HnmoPak::ComputeFileSha256Hex(paths) == expected);
    CHECK(HnmoPak::ComputeFileSha256Hex(std::vector<std::filesystem::path>{}).empty());
    std::filesystem::remove_all(dir);
}

TEST_CASE("SeasonDataRoot InitializePak handles loose mode and rejects partial pak")
{
    const auto tmpDir = FreshDir("hnmo_pak_init_test");

    std::string err;
    REQUIRE(Data::SeasonData::InitializePak(err, tmpDir));
    REQUIRE_FALSE(Data::SeasonData::IsPakActive());

    // The data of 1.0.9 alone, as after a half update by hand: an installed game, but not one this game can read.
    WriteText(tmpDir / "hnmo.pak", "HNMOPAK1");
    REQUIRE_FALSE(Data::SeasonData::InitializePak(err, tmpDir));
    REQUIRE(err.find("Repair files") != std::string::npos);

    Data::SeasonData::ResetPakForTests();
    std::filesystem::remove_all(tmpDir);
}

TEST_CASE("[data] SeasonDataRoot VerifyClientIntegrity and VerifyPreConnectCreditState enforce Ed25519 client integrity and themes/s9")
{
    // The package layout of this platform (macOS: the root is HNMO.app/Contents/Resources).
#ifdef __APPLE__
    const std::string gameRel = "HNMO-game.app/Contents/MacOS/Main";
    const std::vector<std::string> programs = {gameRel};
#else
    const std::string gameRel = "game/HNMO-game.exe";
    const std::vector<std::string> programs = {"HNMO.exe", gameRel};
#endif

    const SigningKey key;
    const std::string& publicPem = key.PublicPem();

    const auto tmpRoot = std::filesystem::temp_directory_path() / "hnmo_client_integrity_test";
    std::filesystem::remove_all(tmpRoot);
    std::filesystem::create_directories(tmpRoot / "Data");
    std::filesystem::create_directories((tmpRoot / gameRel).parent_path());

    auto sha256Hex = [](const std::filesystem::path& p) { return Sha256Hex(ReadBytes(p)); };

    // Write minimal loose files + the packs; the credit and themes/s9 entries are made up below.
    for (const auto& program : programs)
    {
        std::ofstream(tmpRoot / program, std::ios::binary) << "game-bytes";
    }

    const std::vector<std::pair<std::string, std::string>> pakItems = {
        {"data/interface/rmlui/login.rml", "<span id=\"developer_credit\">{{developer_credit}}</span>"},
        {"data/interface/rmlui/server_select.rml", "<div id=\"developer_credit\">{{developer_credit}}</div>"},
        {"data/interface/rmlui/credit_win.rml", "<div id=\"panel\">Powered by HNMO, developed by HenryN</div>"},
        {"data/interface/rmlui/themes/modern/credit_win.rcss", "#panel { display: block; }"},
        {"data/interface/rmlui/themes/legacy/credit_win.rcss", "#panel { display: block; }"},
        {"data/interface/rmlui/themes/classic/login.rml", "<span id=\"developer_credit\">{{developer_credit}}</span>"},
        {"data/interface/rmlui/themes/classic/server_select.rcss", "#developer_credit { display: block; }"},
        {"data/interface/rmlui/themes/s9/theme.ini", "[Theme]\nBase=modern\n"},
        {"data/interface/rmlui/themes/s9/tokens.ini", "[Tokens]\naccent-steel=#5c7ea8\n"},
    };
    auto pak = Data::SeasonData::HnmoPak::CreateFromEntriesForTests(pakItems);
    Data::SeasonData::SetPakForTests(std::move(pak));

    const nlohmann::json packManifest = WritePacks(tmpRoot / "Data", SamplePacks());
    WriteManifest(tmpRoot / "Data", packManifest, key);

    auto files = nlohmann::json::array();
    std::vector<std::string> listed = programs;
    for (const std::string_view name : HnmoPak::PackNames)
    {
        listed.push_back("Data/" + std::string(name));
    }
    listed.insert(listed.end(), {"Data/hnmo.pak.manifest.json", "Data/hnmo.pak.manifest.json.sig"});
    for (const auto& rel : listed)
    {
        files.push_back({{"path", rel}, {"sha256", sha256Hex(tmpRoot / rel)}, {"role", "credit"}});
    }

    nlohmann::json integrityDoc = {
        {"schemaVersion", 1},
        {"artifactType", "hnmo-desktop-client-integrity"},
        {"version", "1.0.8"},
        {"commit", "abc1234"},
        {"algorithm", "SHA-256"},
        {"files", files},
    };
    auto writeIntegrity = [&](const nlohmann::json& doc)
    {
        const auto body = doc.dump();
        std::ofstream(tmpRoot / "Data" / "hnmo.client.integrity.json", std::ios::binary) << body;
        std::ofstream(tmpRoot / "Data" / "hnmo.client.integrity.json.sig", std::ios::binary)
            << key.Sign("HNMO-CLIENT-INTEGRITY-V1\n", body);
    };

    // A signed list without this platform's game program is refused.
    std::string err;
    nlohmann::json withoutGame = integrityDoc;
    withoutGame["files"].erase(programs.size() - 1);
    writeIntegrity(withoutGame);
    REQUIRE_FALSE(Data::SeasonData::VerifyClientIntegrity(err, tmpRoot, publicPem));
    CHECK(err.find("missing required entry") != std::string::npos);

    // So is one without one of the packs.
    for (std::size_t i = 0; i < HnmoPak::PackNames.size(); ++i)
    {
        nlohmann::json withoutPack = integrityDoc;
        withoutPack["files"].erase(programs.size() + i);
        writeIntegrity(withoutPack);
        REQUIRE_FALSE(Data::SeasonData::VerifyClientIntegrity(err, tmpRoot, publicPem));
        CHECK(err.find("missing required entry") != std::string::npos);
    }

    writeIntegrity(integrityDoc);
    REQUIRE(Data::SeasonData::VerifyClientIntegrity(err, tmpRoot, publicPem));
    REQUIRE_MESSAGE(Data::SeasonData::InitializePak(err, tmpRoot / "Data", true, publicPem), err);

    // Two releases signed by the same key: the list and the pack are of one, the pack manifest of the other.
    {
        nlohmann::json otherRelease = packManifest;
        otherRelease["packs"][2]["sha256"] = std::string(64, 'a');
        WriteManifest(tmpRoot / "Data", otherRelease, key);
        nlohmann::json doc = integrityDoc;
        for (auto& line : doc["files"])
        {
            line["sha256"] = sha256Hex(tmpRoot / line["path"].get<std::string>());
        }
        writeIntegrity(doc);
        REQUIRE(Data::SeasonData::VerifyClientIntegrity(err, tmpRoot, publicPem));
        REQUIRE_FALSE(Data::SeasonData::InitializePak(err, tmpRoot / "Data", true, publicPem));
        CHECK(err.find("pack of another release") != std::string::npos);
        WriteManifest(tmpRoot / "Data", packManifest, key);
        writeIntegrity(integrityDoc);
    }
    Data::SeasonData::SetPakForTests(HnmoPak::CreateFromEntriesForTests(pakItems));
    REQUIRE(Data::SeasonData::VerifyPreConnectCreditState(err, tmpRoot, publicPem));

    // Tamper the game program -> refused pre-connect
    {
        std::ofstream(tmpRoot / gameRel, std::ios::binary) << "tampered";
    }
    REQUIRE_FALSE(Data::SeasonData::VerifyPreConnectCreditState(err, tmpRoot, publicPem));

    // Restore it, remove themes/s9/tokens.ini from pak -> refused pre-connect
    {
        std::ofstream(tmpRoot / gameRel, std::ios::binary) << "game-bytes";
    }
    REQUIRE(Data::SeasonData::VerifyPreConnectCreditState(err, tmpRoot, publicPem));

    std::vector<std::pair<std::string, std::string>> missingS9(pakItems.begin(), pakItems.end() - 1);
    Data::SeasonData::SetPakForTests(Data::SeasonData::HnmoPak::CreateFromEntriesForTests(missingS9));
    REQUIRE_FALSE(Data::SeasonData::VerifyPreConnectCreditState(err, tmpRoot, publicPem));

    Data::SeasonData::ResetPakForTests();
    std::filesystem::remove_all(tmpRoot);
}

TEST_CASE("HnmoPak negative controls cover missing required pak, incomplete sets, directories, and traversal keys")
{
    const auto tmpDir = std::filesystem::temp_directory_path() / "hnmo_pak_nc_test";
    std::filesystem::remove_all(tmpDir);
    std::filesystem::create_directories(tmpDir);

    std::string err;

    // NC-1: requirePak=true fails closed when no data pack is there.
    REQUIRE_FALSE(Data::SeasonData::InitializePak(err, tmpDir, true));
    CHECK(err.find("Repair files") != std::string::npos);
    CHECK_FALSE(Data::SeasonData::IsPakActive());

    // NC-2: a folder with the name of a pack, the manifest or the signature fails closed even when requirePak=false.
    for (const std::string_view name : {HnmoPak::PackNames[0], HnmoPak::PackNames[3], HnmoPak::ManifestName, HnmoPak::SignatureName})
    {
        CAPTURE(name);
        const auto dirAsPak = tmpDir / "dir_as_pak";
        std::filesystem::remove_all(dirAsPak);
        std::filesystem::create_directories(dirAsPak / name);
        err.clear();
        CHECK_FALSE(Data::SeasonData::InitializePak(err, dirAsPak, false));
        CHECK(err.find("Repair files") != std::string::npos);
    }

    // NC-3: every incomplete set of packs, manifest and signature fails closed with Repair files.
    const SigningKey key;
    for (int present = 1; present < 7; ++present)
    {
        CAPTURE(present);
        const auto variantDir = tmpDir / "incomplete";
        std::filesystem::remove_all(variantDir);
        WriteManifest(variantDir, WritePacks(variantDir, SamplePacks()), key);
        if (!(present & 1))
        {
            for (const std::string_view name : HnmoPak::PackNames)
            {
                std::filesystem::remove(variantDir / name);
            }
        }
        if (!(present & 2))
        {
            std::filesystem::remove(variantDir / HnmoPak::ManifestName);
        }
        if (!(present & 4))
        {
            std::filesystem::remove(variantDir / HnmoPak::SignatureName);
        }
        err.clear();
        CHECK_FALSE(Data::SeasonData::InitializePak(err, variantDir, false, key.PublicPem()));
        CHECK(err.find("Repair files") != std::string::npos);
    }

    // NC-9: a signed pack containing path-traversal / unsafe keys must be rejected by HnmoPak::Open.
    for (const char* unsafeKey :
         {"../evil.bmd", "data/../secret.bmd", "/etc/passwd", "data\\item\\sword.bmd", "data//double.bmd", "data/./x"})
    {
        CAPTURE(unsafeKey);
        const auto caseDir = tmpDir / "traversal_case";
        WriteManifest(caseDir, WritePacks(caseDir, {{{0, unsafeKey, "dummy"}}}), key);
        err.clear();
        CHECK_FALSE(HnmoPak::Open(caseDir, key.PublicPem(), err).has_value());
        CHECK(err.find("invalid path in index") != std::string::npos);
        CHECK(err.find("Repair files") != std::string::npos);
    }

    Data::SeasonData::ResetPakForTests();
    std::filesystem::remove_all(tmpDir);
}
