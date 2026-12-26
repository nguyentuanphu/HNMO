#include "doctest.h"

#include "Data/SeasonData/HnmoPak.h"
#include "Data/SeasonData/SeasonDataRoot.h"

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
} // namespace

TEST_CASE("HnmoPak verifies Ed25519 signature, selects S9 overlay, and rejects tampered packs")
{
    EVP_PKEY_CTX* kctx = EVP_PKEY_CTX_new_id(EVP_PKEY_ED25519, nullptr);
    REQUIRE(kctx != nullptr);
    REQUIRE(EVP_PKEY_keygen_init(kctx) == 1);
    EVP_PKEY* pkey = nullptr;
    REQUIRE(EVP_PKEY_keygen(kctx, &pkey) == 1);
    EVP_PKEY_CTX_free(kctx);

    BIO* pubBio = BIO_new(BIO_s_mem());
    REQUIRE(PEM_write_bio_PUBKEY(pubBio, pkey) == 1);
    BUF_MEM* pubMem = nullptr;
    BIO_get_mem_ptr(pubBio, &pubMem);
    std::string publicPem(pubMem->data, pubMem->length);
    BIO_free(pubBio);

    const auto tmpDir = std::filesystem::temp_directory_path() / "hnmo_pak_test";
    std::filesystem::remove_all(tmpDir);
    std::filesystem::create_directories(tmpDir);

    const std::string s6Data = "season6-sword-bytes";
    const std::string s9Data = "season9-sword-bytes";
    const std::string pathKey = "data/item/sword.bmd";

    std::vector<uint8_t> pakBytes(24, 0);
    std::memcpy(pakBytes.data(), "HNMOPAK1", 8);

    const uint64_t off0 = pakBytes.size();
    pakBytes.insert(pakBytes.end(), s6Data.begin(), s6Data.end());
    const uint64_t off1 = pakBytes.size();
    pakBytes.insert(pakBytes.end(), s9Data.begin(), s9Data.end());

    const uint64_t indexOffset = pakBytes.size();
    std::vector<uint8_t> indexBuf;

    auto addEntry = [&](uint8_t layer, uint64_t off, const std::string& raw)
    {
        uint8_t sha[SHA256_DIGEST_LENGTH]{};
        SHA256(reinterpret_cast<const uint8_t*>(raw.data()), raw.size(), sha);
        indexBuf.push_back(layer);
        indexBuf.push_back(0); // raw
        AppendLE16(indexBuf, static_cast<uint16_t>(pathKey.size()));
        AppendLE64(indexBuf, off);
        AppendLE64(indexBuf, raw.size());
        AppendLE64(indexBuf, raw.size());
        indexBuf.insert(indexBuf.end(), sha, sha + 32);
        indexBuf.insert(indexBuf.end(), pathKey.begin(), pathKey.end());
    };
    addEntry(0, off0, s6Data);
    addEntry(1, off1, s9Data);

    uint8_t idxSha[SHA256_DIGEST_LENGTH]{};
    SHA256(indexBuf.data(), indexBuf.size(), idxSha);
    pakBytes.insert(pakBytes.end(), indexBuf.begin(), indexBuf.end());

    std::vector<uint8_t> hdrPatch;
    AppendLE32(hdrPatch, 1);
    AppendLE32(hdrPatch, 2);
    AppendLE64(hdrPatch, indexOffset);
    std::memcpy(pakBytes.data() + 8, hdrPatch.data(), hdrPatch.size());

    const auto pakPath = tmpDir / "hnmo.pak";
    const auto manifestPath = tmpDir / "hnmo.pak.manifest.json";
    const auto sigPath = tmpDir / "hnmo.pak.manifest.json.sig";

    {
        std::ofstream out(pakPath, std::ios::binary);
        out.write(reinterpret_cast<const char*>(pakBytes.data()), static_cast<std::streamsize>(pakBytes.size()));
    }

    nlohmann::json mjson = {
        {"schemaVersion", 1},
        {"entryCount", 2},
        {"indexOffset", indexOffset},
        {"indexSha256", ToHex(idxSha, SHA256_DIGEST_LENGTH)},
    };
    const std::string manifestStr = mjson.dump();
    {
        std::ofstream out(manifestPath, std::ios::binary);
        out.write(manifestStr.data(), static_cast<std::streamsize>(manifestStr.size()));
    }

    std::vector<uint8_t> toSign;
    const std::string_view domain = Data::SeasonData::HnmoPak::SignDomain;
    toSign.insert(toSign.end(), domain.begin(), domain.end());
    toSign.insert(toSign.end(), manifestStr.begin(), manifestStr.end());

    EVP_MD_CTX* mctx = EVP_MD_CTX_new();
    REQUIRE(EVP_DigestSignInit(mctx, nullptr, nullptr, nullptr, pkey) == 1);
    size_t sigLen = 0;
    REQUIRE(EVP_DigestSign(mctx, nullptr, &sigLen, toSign.data(), toSign.size()) == 1);
    std::vector<uint8_t> sigRaw(sigLen);
    REQUIRE(EVP_DigestSign(mctx, sigRaw.data(), &sigLen, toSign.data(), toSign.size()) == 1);
    sigRaw.resize(sigLen);
    EVP_MD_CTX_free(mctx);

    {
        nlohmann::json sjson = {{"schemaVersion", 1}, {"algorithm", "ed25519"}, {"signature", Base64Encode(sigRaw)}};
        std::ofstream out(sigPath, std::ios::binary);
        const auto s = sjson.dump();
        out.write(s.data(), static_cast<std::streamsize>(s.size()));
    }

    std::string err;
    auto pak = Data::SeasonData::HnmoPak::Open(pakPath, manifestPath, sigPath, publicPem, err);
    REQUIRE(pak.has_value());
    REQUIRE(pak->EntryCount() == 2);
    REQUIRE(pak->HasOpenStream());

    std::vector<uint8_t> readBytes;
    REQUIRE(pak->ReadEntry(false, "Data\\Item\\Sword.bmd", readBytes, err));
    REQUIRE(std::string(readBytes.begin(), readBytes.end()) == s6Data);
    REQUIRE(pak->HasOpenStream());

    REQUIRE(pak->ReadEntry(true, "Data\\Item\\Sword.bmd", readBytes, err));
    REQUIRE(std::string(readBytes.begin(), readBytes.end()) == s9Data);

    // Explicit handle close still permits transparent reopen on subsequent ReadEntry calls.
    pak->CloseCachedStream();
    REQUIRE_FALSE(pak->HasOpenStream());
    REQUIRE(pak->ReadEntry(false, "Data\\Item\\Sword.bmd", readBytes, err));
    REQUIRE(std::string(readBytes.begin(), readBytes.end()) == s6Data);
    REQUIRE(pak->HasOpenStream());

    // Release cached handle before overwriting or removing pakPath on Windows.
    pak.reset();

    // Negative control 1: tampered index byte -> Open refuses with Repair files
    auto badPak = pakBytes;
    badPak[indexOffset + 5] ^= 0xFF;
    {
        std::ofstream out(pakPath, std::ios::binary);
        out.write(reinterpret_cast<const char*>(badPak.data()), static_cast<std::streamsize>(badPak.size()));
    }
    auto tampered = Data::SeasonData::HnmoPak::Open(pakPath, manifestPath, sigPath, publicPem, err);
    REQUIRE_FALSE(tampered.has_value());
    REQUIRE(err.find("Repair files") != std::string::npos);

    // Negative control 2: invalid signature -> Open refuses with Repair files
    {
        std::ofstream out(pakPath, std::ios::binary);
        out.write(reinterpret_cast<const char*>(pakBytes.data()), static_cast<std::streamsize>(pakBytes.size()));
    }
    {
        nlohmann::json badSig = {{"schemaVersion", 1}, {"algorithm", "ed25519"}, {"signature", "AAAA"}};
        std::ofstream out(sigPath, std::ios::binary);
        const auto s = badSig.dump();
        out.write(s.data(), static_cast<std::streamsize>(s.size()));
    }
    auto badSigPak = Data::SeasonData::HnmoPak::Open(pakPath, manifestPath, sigPath, publicPem, err);
    REQUIRE_FALSE(badSigPak.has_value());
    REQUIRE(err.find("Repair files") != std::string::npos);

    EVP_PKEY_free(pkey);
    std::filesystem::remove_all(tmpDir);
}

TEST_CASE("SeasonDataRoot InitializePak handles loose mode and rejects partial pak")
{
    const auto tmpDir = std::filesystem::temp_directory_path() / "hnmo_pak_init_test";
    std::filesystem::remove_all(tmpDir);
    std::filesystem::create_directories(tmpDir);

    std::string err;
    REQUIRE(Data::SeasonData::InitializePak(err, tmpDir));
    REQUIRE_FALSE(Data::SeasonData::IsPakActive());

    // Partial pak without manifest/sig must fail with Repair files message.
    {
        std::ofstream out(tmpDir / "hnmo.pak", std::ios::binary);
        out << "HNMOPAK1";
    }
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

    EVP_PKEY_CTX* kctx = EVP_PKEY_CTX_new_id(EVP_PKEY_ED25519, nullptr);
    REQUIRE(kctx != nullptr);
    REQUIRE(EVP_PKEY_keygen_init(kctx) == 1);
    EVP_PKEY* pkey = nullptr;
    REQUIRE(EVP_PKEY_keygen(kctx, &pkey) == 1);
    EVP_PKEY_CTX_free(kctx);

    BIO* pubBio = BIO_new(BIO_s_mem());
    REQUIRE(PEM_write_bio_PUBKEY(pubBio, pkey) == 1);
    BUF_MEM* pubMem = nullptr;
    BIO_get_mem_ptr(pubBio, &pubMem);
    std::string publicPem(pubMem->data, pubMem->length);
    BIO_free(pubBio);

    const auto tmpRoot = std::filesystem::temp_directory_path() / "hnmo_client_integrity_test";
    std::filesystem::remove_all(tmpRoot);
    std::filesystem::create_directories(tmpRoot / "Data");
    std::filesystem::create_directories((tmpRoot / gameRel).parent_path());

    auto signPayload = [&](std::string_view domain, const std::string& body) -> std::string
    {
        std::vector<uint8_t> buf;
        buf.insert(buf.end(), domain.begin(), domain.end());
        buf.insert(buf.end(), body.begin(), body.end());
        EVP_MD_CTX* mctx = EVP_MD_CTX_new();
        REQUIRE(EVP_DigestSignInit(mctx, nullptr, nullptr, nullptr, pkey) == 1);
        size_t sigLen = 0;
        REQUIRE(EVP_DigestSign(mctx, nullptr, &sigLen, buf.data(), buf.size()) == 1);
        std::vector<uint8_t> rawSig(sigLen);
        REQUIRE(EVP_DigestSign(mctx, rawSig.data(), &sigLen, buf.data(), buf.size()) == 1);
        rawSig.resize(sigLen);
        EVP_MD_CTX_free(mctx);
        return nlohmann::json{{"schemaVersion", 1}, {"algorithm", "Ed25519"}, {"keyId", "0000000000000000"}, {"signature", Base64Encode(rawSig)}}.dump();
    };

    auto sha256Hex = [](const std::filesystem::path& p) -> std::string
    {
        std::ifstream f(p, std::ios::binary);
        std::vector<uint8_t> b((std::istreambuf_iterator<char>(f)), std::istreambuf_iterator<char>());
        uint8_t digest[SHA256_DIGEST_LENGTH]{};
        SHA256(b.data(), b.size(), digest);
        return ToHex(digest, SHA256_DIGEST_LENGTH);
    };

    // Write minimal loose files + signed hnmo.pak containing credit & themes/s9 entries.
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

    {
        std::ofstream(tmpRoot / "Data" / "hnmo.pak", std::ios::binary) << "HNMOPAK1stub";
        std::ofstream(tmpRoot / "Data" / "hnmo.pak.manifest.json", std::ios::binary) << "{}";
        std::ofstream(tmpRoot / "Data" / "hnmo.pak.manifest.json.sig", std::ios::binary) << "{}";
    }

    auto files = nlohmann::json::array();
    std::vector<std::string> listed = programs;
    listed.insert(listed.end(), {"Data/hnmo.pak", "Data/hnmo.pak.manifest.json", "Data/hnmo.pak.manifest.json.sig"});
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
            << signPayload("HNMO-CLIENT-INTEGRITY-V1\n", body);
    };

    // A signed list without this platform's game program is refused.
    std::string err;
    nlohmann::json withoutGame = integrityDoc;
    withoutGame["files"].erase(programs.size() - 1);
    writeIntegrity(withoutGame);
    REQUIRE_FALSE(Data::SeasonData::VerifyClientIntegrity(err, tmpRoot, publicPem));
    CHECK(err.find("missing required entry") != std::string::npos);

    writeIntegrity(integrityDoc);
    REQUIRE(Data::SeasonData::VerifyClientIntegrity(err, tmpRoot, publicPem));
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
    EVP_PKEY_free(pkey);
    std::filesystem::remove_all(tmpRoot);
}

TEST_CASE("HnmoPak negative controls cover missing required pak, partial triads, directories, and traversal keys")
{
    const auto tmpDir = std::filesystem::temp_directory_path() / "hnmo_pak_nc_test";
    std::filesystem::remove_all(tmpDir);
    std::filesystem::create_directories(tmpDir);

    std::string err;

    // NC-1: requirePak=true fails closed when all 3 PAK files are missing.
    REQUIRE_FALSE(Data::SeasonData::InitializePak(err, tmpDir, true));
    CHECK(err.find("Repair files") != std::string::npos);
    CHECK_FALSE(Data::SeasonData::IsPakActive());

    // NC-2: directory masquerading as hnmo.pak / manifest / sig fails closed even when requirePak=false.
    {
        const auto dirAsPak = tmpDir / "dir_as_pak";
        std::filesystem::create_directories(dirAsPak / "hnmo.pak");
        err.clear();
        CHECK_FALSE(Data::SeasonData::InitializePak(err, dirAsPak, false));
        CHECK(err.find("Repair files") != std::string::npos);

        const auto dirWithAllNames = tmpDir / "dir_all_names";
        std::filesystem::create_directories(dirWithAllNames / "hnmo.pak");
        std::ofstream(dirWithAllNames / "hnmo.pak.manifest.json") << "{}";
        std::ofstream(dirWithAllNames / "hnmo.pak.manifest.json.sig") << "{}";
        err.clear();
        CHECK_FALSE(Data::SeasonData::InitializePak(err, dirWithAllNames, true));
        CHECK(err.find("Repair files") != std::string::npos);

        err.clear();
        auto openedDir = Data::SeasonData::HnmoPak::Open(
            dirWithAllNames / "hnmo.pak",
            dirWithAllNames / "hnmo.pak.manifest.json",
            dirWithAllNames / "hnmo.pak.manifest.json.sig",
            "invalid-pem",
            err);
        CHECK_FALSE(openedDir.has_value());
        CHECK(err.find("Repair files") != std::string::npos);
    }

    // NC-3: every incomplete regular-file triad variant fails closed with Repair files.
    {
        struct TriadVariant
        {
            const char* name;
            bool pak;
            bool manifest;
            bool sig;
        };
        for (const TriadVariant& variant : {
                 TriadVariant{"manifest_sig_only", false, true, true},
                 TriadVariant{"pak_manifest_only", true, true, false},
                 TriadVariant{"pak_sig_only", true, false, true},
                 TriadVariant{"manifest_only", false, true, false},
                 TriadVariant{"sig_only", false, false, true},
             })
        {
            CAPTURE(variant.name);
            const auto variantDir = tmpDir / variant.name;
            std::filesystem::create_directories(variantDir);
            if (variant.pak)
                std::ofstream(variantDir / "hnmo.pak", std::ios::binary) << "HNMOPAK1";
            if (variant.manifest)
                std::ofstream(variantDir / "hnmo.pak.manifest.json", std::ios::binary) << "{}";
            if (variant.sig)
                std::ofstream(variantDir / "hnmo.pak.manifest.json.sig", std::ios::binary) << "{}";

            err.clear();
            CHECK_FALSE(Data::SeasonData::InitializePak(err, variantDir, false));
            CHECK(err.find("Repair files") != std::string::npos);
        }
    }

    // NC-9: signed pack containing path-traversal / unsafe keys must be rejected by HnmoPak::Open.
    {
        EVP_PKEY_CTX* kctx = EVP_PKEY_CTX_new_id(EVP_PKEY_ED25519, nullptr);
        REQUIRE(kctx != nullptr);
        REQUIRE(EVP_PKEY_keygen_init(kctx) == 1);
        EVP_PKEY* pkey = nullptr;
        REQUIRE(EVP_PKEY_keygen(kctx, &pkey) == 1);
        EVP_PKEY_CTX_free(kctx);

        BIO* pubBio = BIO_new(BIO_s_mem());
        REQUIRE(PEM_write_bio_PUBKEY(pubBio, pkey) == 1);
        BUF_MEM* pubMem = nullptr;
        BIO_get_mem_ptr(pubBio, &pubMem);
        const std::string publicPem(pubMem->data, pubMem->length);
        BIO_free(pubBio);

        for (const char* unsafeKey :
             {"../evil.bmd", "data/../secret.bmd", "/etc/passwd", "data\\item\\sword.bmd", "data//double.bmd", "data/./x"})
        {
            CAPTURE(unsafeKey);
            const std::string payload = "dummy";
            std::vector<uint8_t> pakBytes(24, 0);
            std::memcpy(pakBytes.data(), "HNMOPAK1", 8);
            const uint64_t off0 = pakBytes.size();
            pakBytes.insert(pakBytes.end(), payload.begin(), payload.end());
            const uint64_t indexOffset = pakBytes.size();

            std::vector<uint8_t> indexBuf;
            uint8_t sha[SHA256_DIGEST_LENGTH]{};
            SHA256(reinterpret_cast<const uint8_t*>(payload.data()), payload.size(), sha);
            const std::string_view keyView(unsafeKey);
            indexBuf.push_back(0);
            indexBuf.push_back(0);
            AppendLE16(indexBuf, static_cast<uint16_t>(keyView.size()));
            AppendLE64(indexBuf, off0);
            AppendLE64(indexBuf, payload.size());
            AppendLE64(indexBuf, payload.size());
            indexBuf.insert(indexBuf.end(), sha, sha + 32);
            indexBuf.insert(indexBuf.end(), keyView.begin(), keyView.end());

            uint8_t idxSha[SHA256_DIGEST_LENGTH]{};
            SHA256(indexBuf.data(), indexBuf.size(), idxSha);
            pakBytes.insert(pakBytes.end(), indexBuf.begin(), indexBuf.end());

            std::vector<uint8_t> hdrPatch;
            AppendLE32(hdrPatch, 1);
            AppendLE32(hdrPatch, 1);
            AppendLE64(hdrPatch, indexOffset);
            std::memcpy(pakBytes.data() + 8, hdrPatch.data(), hdrPatch.size());

            const auto caseDir = tmpDir / "traversal_case";
            std::filesystem::remove_all(caseDir);
            std::filesystem::create_directories(caseDir);
            const auto pakPath = caseDir / "hnmo.pak";
            const auto manifestPath = caseDir / "hnmo.pak.manifest.json";
            const auto sigPath = caseDir / "hnmo.pak.manifest.json.sig";

            {
                std::ofstream out(pakPath, std::ios::binary);
                out.write(reinterpret_cast<const char*>(pakBytes.data()), static_cast<std::streamsize>(pakBytes.size()));
            }
            const std::string manifestStr = nlohmann::json{
                {"schemaVersion", 1},
                {"entryCount", 1},
                {"indexOffset", indexOffset},
                {"indexSha256", ToHex(idxSha, SHA256_DIGEST_LENGTH)},
            }.dump();
            {
                std::ofstream out(manifestPath, std::ios::binary);
                out.write(manifestStr.data(), static_cast<std::streamsize>(manifestStr.size()));
            }
            std::vector<uint8_t> toSign;
            const std::string_view domain = Data::SeasonData::HnmoPak::SignDomain;
            toSign.insert(toSign.end(), domain.begin(), domain.end());
            toSign.insert(toSign.end(), manifestStr.begin(), manifestStr.end());
            EVP_MD_CTX* mctx = EVP_MD_CTX_new();
            REQUIRE(EVP_DigestSignInit(mctx, nullptr, nullptr, nullptr, pkey) == 1);
            size_t sigLen = 0;
            REQUIRE(EVP_DigestSign(mctx, nullptr, &sigLen, toSign.data(), toSign.size()) == 1);
            std::vector<uint8_t> sigRaw(sigLen);
            REQUIRE(EVP_DigestSign(mctx, sigRaw.data(), &sigLen, toSign.data(), toSign.size()) == 1);
            sigRaw.resize(sigLen);
            EVP_MD_CTX_free(mctx);

            {
                std::ofstream out(sigPath, std::ios::binary);
                const std::string s = nlohmann::json{
                    {"schemaVersion", 1},
                    {"algorithm", "ed25519"},
                    {"signature", Base64Encode(sigRaw)},
                }.dump();
                out.write(s.data(), static_cast<std::streamsize>(s.size()));
            }

            err.clear();
            const auto opened = Data::SeasonData::HnmoPak::Open(pakPath, manifestPath, sigPath, publicPem, err);
            CHECK_FALSE(opened.has_value());
            CHECK(err.find("Repair files") != std::string::npos);
        }

        EVP_PKEY_free(pkey);
    }

    Data::SeasonData::ResetPakForTests();
    std::filesystem::remove_all(tmpDir);
}
