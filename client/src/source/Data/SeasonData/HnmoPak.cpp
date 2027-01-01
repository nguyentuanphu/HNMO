#include "Data/SeasonData/HnmoPak.h"

#include <algorithm>
#include <cctype>
#include <cstring>
#include <fstream>
#include <set>
#include "json.hpp"
#include <openssl/bio.h>
#include <openssl/evp.h>
#include <openssl/pem.h>
#include <openssl/sha.h>
#include <zlib.h>

namespace Data::SeasonData
{
namespace
{
std::vector<uint8_t> ReadAllBytes(const std::filesystem::path& p, bool& ok)
{
    std::error_code ec;
    if (!std::filesystem::is_regular_file(p, ec) || ec)
    {
        ok = false;
        return {};
    }
    std::ifstream in(p, std::ios::binary | std::ios::ate);
    if (!in)
    {
        ok = false;
        return {};
    }
    const auto size = in.tellg();
    if (size < 0)
    {
        ok = false;
        return {};
    }
    std::vector<uint8_t> buf(static_cast<std::size_t>(size));
    in.seekg(0, std::ios::beg);
    if (size > 0 && !in.read(reinterpret_cast<char*>(buf.data()), size))
    {
        ok = false;
        return {};
    }
    ok = true;
    return buf;
}

bool Base64Decode(std::string_view input, std::vector<uint8_t>& out)
{
    std::string clean;
    clean.reserve(input.size());
    for (char c : input)
    {
        if (!std::isspace(static_cast<unsigned char>(c)))
        {
            clean.push_back(c);
        }
    }
    if (clean.empty())
    {
        return false;
    }

    BIO* b64 = BIO_new(BIO_f_base64());
    BIO_set_flags(b64, BIO_FLAGS_BASE64_NO_NL);
    BIO* bmem = BIO_new_mem_buf(clean.data(), static_cast<int>(clean.size()));
    bmem = BIO_push(b64, bmem);

    out.resize(clean.size());
    int decodedLen = BIO_read(bmem, out.data(), static_cast<int>(out.size()));
    BIO_free_all(bmem);
    if (decodedLen <= 0)
    {
        out.clear();
        return false;
    }
    out.resize(static_cast<std::size_t>(decodedLen));
    return true;
}

std::string ToLowerHex(const uint8_t* data, std::size_t len)
{
    static constexpr char Hex[] = "0123456789abcdef";
    std::string out(len * 2, '\0');
    for (std::size_t i = 0; i < len; ++i)
    {
        out[i * 2] = Hex[(data[i] >> 4) & 0x0F];
        out[i * 2 + 1] = Hex[data[i] & 0x0F];
    }
    return out;
}

bool VerifyEd25519(
    std::string_view publicKeyPem,
    const std::vector<uint8_t>& message,
    const std::vector<uint8_t>& signature)
{
    BIO* bio = BIO_new_mem_buf(publicKeyPem.data(), static_cast<int>(publicKeyPem.size()));
    if (!bio)
    {
        return false;
    }
    EVP_PKEY* pkey = PEM_read_bio_PUBKEY(bio, nullptr, nullptr, nullptr);
    BIO_free(bio);
    if (!pkey)
    {
        return false;
    }

    EVP_MD_CTX* ctx = EVP_MD_CTX_new();
    bool ok = false;
    if (ctx && EVP_DigestVerifyInit(ctx, nullptr, nullptr, nullptr, pkey) == 1)
    {
        ok = EVP_DigestVerify(ctx, signature.data(), signature.size(), message.data(), message.size()) == 1;
    }
    EVP_MD_CTX_free(ctx);
    EVP_PKEY_free(pkey);
    return ok;
}

template <typename T>
T ReadLE(const uint8_t* p)
{
    T val{};
    std::memcpy(&val, p, sizeof(T));
    return val;
}
std::string NormalizeDirectoryPrefix(std::string_view directoryPrefix)
{
    std::string prefix = HnmoPak::NormalizeKey(directoryPrefix);
    while (!prefix.empty() && prefix.back() == '/')
    {
        prefix.pop_back();
    }
    return prefix;
}

template <typename Callback>
void ForEachEntryUnderPrefix(
    const std::unordered_map<std::string, PakEntry>& layer0,
    const std::unordered_map<std::string, PakEntry>& layer1,
    bool seasonNine,
    std::string_view prefix,
    Callback&& callback)
{
    auto scanLayer = [&](const std::unordered_map<std::string, PakEntry>& layer)
    {
        for (const auto& [key, entry] : layer)
        {
            (void)entry;
            if (!prefix.empty())
            {
                if (key.size() <= prefix.size() + 1 || key.compare(0, prefix.size(), prefix) != 0 ||
                    key[prefix.size()] != '/')
                {
                    continue;
                }
            }
            const std::size_t start = prefix.empty() ? 0 : prefix.size() + 1;
            const std::string_view rel(key.data() + start, key.size() - start);
            if (!callback(rel))
            {
                return false;
            }
        }
        return true;
    };

    if (!scanLayer(layer0))
    {
        return;
    }
    if (seasonNine)
    {
        scanLayer(layer1);
    }
}
} // namespace

std::string HnmoPak::NormalizeKey(std::string_view path)
{
    std::string out;
    out.reserve(path.size());
    for (char c : path)
    {
        out.push_back(c == '\\' ? '/' : static_cast<char>(std::tolower(static_cast<unsigned char>(c))));
    }
    while (out.size() >= 2 && out[0] == '.' && out[1] == '/')
    {
        out.erase(0, 2);
    }
    return out;
}

bool HnmoPak::IsSafeKey(std::string_view path)
{
    if (path.empty() || path.find('\0') != std::string_view::npos || path.find('\\') != std::string_view::npos)
    {
        return false;
    }
    if (path.front() == '/' || path.back() == '/')
    {
        return false;
    }
    if (path.size() >= 2 && path[1] == ':')
    {
        return false;
    }
    std::size_t start = 0;
    while (start <= path.size())
    {
        const std::size_t slash = path.find('/', start);
        const std::size_t end = (slash == std::string_view::npos) ? path.size() : slash;
        const std::string_view segment = path.substr(start, end - start);
        if (segment.empty() || segment == "." || segment == "..")
        {
            return false;
        }
        if (slash == std::string_view::npos)
        {
            break;
        }
        start = slash + 1;
    }
    return true;
}

std::optional<HnmoPak> HnmoPak::Open(
    const std::filesystem::path& pakPath,
    const std::filesystem::path& manifestPath,
    const std::filesystem::path& sigPath,
    std::string_view publicKeyPem,
    std::string& errorOut)
{
    bool ok = false;
    auto manifestBytes = ReadAllBytes(manifestPath, ok);
    if (!ok || manifestBytes.empty())
    {
        errorOut = "Data files failed verification (missing manifest). Please run Repair files in HNMO Launcher.";
        return std::nullopt;
    }

    auto sigBytes = ReadAllBytes(sigPath, ok);
    if (!ok || sigBytes.empty())
    {
        errorOut = "Data files failed verification (missing signature). Please run Repair files in HNMO Launcher.";
        return std::nullopt;
    }

    if (!VerifySignedManifest(SignDomain, manifestBytes, sigBytes, publicKeyPem, errorOut))
    {
        return std::nullopt;
    }

    std::string expectedIndexSha;
    uint32_t expectedCount = 0;
    uint64_t expectedIndexOffset = 0;
    try
    {
        auto mjson = nlohmann::json::parse(manifestBytes.begin(), manifestBytes.end());
        expectedCount = mjson.at("entryCount").get<uint32_t>();
        expectedIndexOffset = mjson.at("indexOffset").get<uint64_t>();
        expectedIndexSha = mjson.at("indexSha256").get<std::string>();
    }
    catch (...)
    {
        errorOut = "Data files failed verification (corrupt manifest). Please run Repair files in HNMO Launcher.";
        return std::nullopt;
    }

    std::error_code pakEc;
    if (!std::filesystem::is_regular_file(pakPath, pakEc) || pakEc)
    {
        errorOut = "Data files failed verification (missing hnmo.pak). Please run Repair files in HNMO Launcher.";
        return std::nullopt;
    }

    std::ifstream pakIn(pakPath, std::ios::binary);
    if (!pakIn)
    {
        errorOut = "Data files failed verification (missing hnmo.pak). Please run Repair files in HNMO Launcher.";
        return std::nullopt;
    }

    uint8_t hdr[24]{};
    if (!pakIn.read(reinterpret_cast<char*>(hdr), sizeof(hdr)))
    {
        errorOut = "Data files failed verification (truncated header). Please run Repair files in HNMO Launcher.";
        return std::nullopt;
    }

    if (std::memcmp(hdr, Magic.data(), Magic.size()) != 0)
    {
        errorOut = "Data files failed verification (invalid pack magic). Please run Repair files in HNMO Launcher.";
        return std::nullopt;
    }

    const uint32_t version = ReadLE<uint32_t>(hdr + 8);
    const uint32_t count = ReadLE<uint32_t>(hdr + 12);
    const uint64_t indexOffset = ReadLE<uint64_t>(hdr + 16);
    if (version != FormatVersion || count != expectedCount || indexOffset != expectedIndexOffset)
    {
        errorOut = "Data files failed verification (header mismatch). Please run Repair files in HNMO Launcher.";
        return std::nullopt;
    }

    pakIn.seekg(0, std::ios::end);
    const auto fileSize = static_cast<uint64_t>(pakIn.tellg());
    if (indexOffset > fileSize)
    {
        errorOut = "Data files failed verification (invalid index offset). Please run Repair files in HNMO Launcher.";
        return std::nullopt;
    }

    const auto indexSize = static_cast<std::size_t>(fileSize - indexOffset);
    std::vector<uint8_t> indexBuf(indexSize);
    pakIn.seekg(static_cast<std::streamoff>(indexOffset), std::ios::beg);
    if (indexSize > 0 && !pakIn.read(reinterpret_cast<char*>(indexBuf.data()), static_cast<std::streamsize>(indexSize)))
    {
        errorOut = "Data files failed verification (cannot read index). Please run Repair files in HNMO Launcher.";
        return std::nullopt;
    }

    uint8_t digest[SHA256_DIGEST_LENGTH]{};
    SHA256(indexBuf.data(), indexBuf.size(), digest);
    if (ToLowerHex(digest, SHA256_DIGEST_LENGTH) != expectedIndexSha)
    {
        errorOut = "Data files failed verification (index tampered). Please run Repair files in HNMO Launcher.";
        return std::nullopt;
    }

    HnmoPak pak;
    pak.m_pakPath = pakPath;

    std::size_t pos = 0;
    constexpr std::size_t FixedEntrySize = 1 + 1 + 2 + 8 + 8 + 8 + 32;
    for (uint32_t i = 0; i < count; ++i)
    {
        if (pos + FixedEntrySize > indexBuf.size())
        {
            errorOut = "Data files failed verification (corrupt index). Please run Repair files in HNMO Launcher.";
            return std::nullopt;
        }
        const uint8_t layer = indexBuf[pos];
        const uint8_t flags = indexBuf[pos + 1];
        const uint16_t pathLen = ReadLE<uint16_t>(indexBuf.data() + pos + 2);
        const uint64_t offset = ReadLE<uint64_t>(indexBuf.data() + pos + 4);
        const uint64_t compSize = ReadLE<uint64_t>(indexBuf.data() + pos + 12);
        const uint64_t rawSize = ReadLE<uint64_t>(indexBuf.data() + pos + 20);
        std::array<uint8_t, 32> sha{};
        std::memcpy(sha.data(), indexBuf.data() + pos + 28, 32);
        pos += FixedEntrySize;

        if (pos + pathLen > indexBuf.size())
        {
            errorOut = "Data files failed verification (corrupt path in index). Please run Repair files in HNMO Launcher.";
            return std::nullopt;
        }
        std::string key(reinterpret_cast<const char*>(indexBuf.data() + pos), pathLen);
        pos += pathLen;
        if (!IsSafeKey(key))
        {
            errorOut = "Data files failed verification (invalid path in index). Please run Repair files in HNMO Launcher.";
            return std::nullopt;
        }
        std::string normalizedKey = NormalizeKey(key);

        PakEntry entry{layer, (flags & 1u) != 0, offset, compSize, rawSize, sha};
        if (layer == 1)
        {
            pak.m_layer1[std::move(normalizedKey)] = entry;
        }
        else
        {
            pak.m_layer0[std::move(normalizedKey)] = entry;
        }
    }

    pak.m_ioState->stream = std::move(pakIn);
    pak.m_ioState->stream.clear();
    return pak;
}

bool HnmoPak::HasOpenStream() const
{
    std::lock_guard<std::mutex> lock(m_ioState->mutex);
    return m_ioState->stream.is_open();
}

void HnmoPak::CloseCachedStream() const
{
    std::lock_guard<std::mutex> lock(m_ioState->mutex);
    if (m_ioState->stream.is_open())
    {
        m_ioState->stream.close();
    }
}

bool HnmoPak::Contains(bool seasonNine, std::string_view path) const
{
    const auto key = NormalizeKey(path);
    if (seasonNine && m_layer1.find(key) != m_layer1.end())
    {
        return true;
    }
    return m_layer0.find(key) != m_layer0.end();
}

bool HnmoPak::HasLayer1(std::string_view path) const
{
    return m_layer1.find(NormalizeKey(path)) != m_layer1.end();
}

bool HnmoPak::DirectoryExists(std::string_view directoryPrefix, bool seasonNine) const
{
    const std::string prefix = NormalizeDirectoryPrefix(directoryPrefix);
    if (prefix.empty())
    {
        return !m_layer0.empty() || (seasonNine && !m_layer1.empty());
    }
    bool found = false;
    ForEachEntryUnderPrefix(m_layer0, m_layer1, seasonNine, prefix, [&](std::string_view) {
        found = true;
        return false;
    });
    return found;
}

std::vector<std::string> HnmoPak::ListFilesInDirectory(
    std::string_view directoryPrefix,
    std::string_view extension,
    bool seasonNine) const
{
    const std::string prefix = NormalizeDirectoryPrefix(directoryPrefix);
    const std::string lowerExt = NormalizeKey(extension);

    std::set<std::string> files;
    ForEachEntryUnderPrefix(m_layer0, m_layer1, seasonNine, prefix, [&](std::string_view rel) {
        if (rel.find('/') == std::string_view::npos &&
            (lowerExt.empty() ||
             (rel.size() >= lowerExt.size() &&
              rel.compare(rel.size() - lowerExt.size(), lowerExt.size(), lowerExt) == 0)))
        {
            files.emplace(rel);
        }
        return true;
    });

    return {files.begin(), files.end()};
}

std::vector<std::string> HnmoPak::ListSubdirectories(std::string_view directoryPrefix, bool seasonNine) const
{
    const std::string prefix = NormalizeDirectoryPrefix(directoryPrefix);

    std::set<std::string> dirs;
    ForEachEntryUnderPrefix(m_layer0, m_layer1, seasonNine, prefix, [&](std::string_view rest) {
        const std::size_t slash = rest.find('/');
        if (slash != std::string_view::npos && slash > 0)
        {
            dirs.emplace(rest.substr(0, slash));
        }
        return true;
    });

    return {dirs.begin(), dirs.end()};
}

HnmoPak HnmoPak::CreateFromLayer0KeysForTests(const std::vector<std::string>& keys)
{
    return CreateFromLayeredKeysForTests(keys, {});
}

HnmoPak HnmoPak::CreateFromLayeredKeysForTests(
    const std::vector<std::string>& layer0Keys,
    const std::vector<std::string>& layer1Keys)
{
    HnmoPak pak;
    for (const std::string& raw : layer0Keys)
    {
        pak.m_layer0.emplace(NormalizeKey(raw), PakEntry{});
    }
    for (const std::string& raw : layer1Keys)
    {
        pak.m_layer1.emplace(NormalizeKey(raw), PakEntry{1});
    }
    return pak;
}

HnmoPak HnmoPak::CreateFromEntriesForTests(const std::vector<std::pair<std::string, std::string>>& entries)
{
    HnmoPak pak;
    for (const auto& [rawPath, content] : entries)
    {
        std::string key = NormalizeKey(rawPath);
        std::vector<uint8_t> bytes(content.begin(), content.end());
        pak.m_layer0.emplace(key, PakEntry{});
        pak.m_testContents.emplace(std::move(key), std::move(bytes));
    }
    return pak;
}

HnmoPak HnmoPak::CreateFromLayer1EntriesForTests(
    const std::vector<std::pair<std::string, std::vector<uint8_t>>>& entries)
{
    HnmoPak pak;
    for (const auto& [rawPath, bytes] : entries)
    {
        std::string key = NormalizeKey(rawPath);
        pak.m_layer1.emplace(key, PakEntry{1});
        pak.m_testLayer1Contents.emplace(std::move(key), bytes);
    }
    return pak;
}

bool HnmoPak::ReadEntry(
    bool seasonNine,
    std::string_view path,
    std::vector<uint8_t>& outBytes,
    std::string& errorOut) const
{
    const auto key = NormalizeKey(path);
    if (seasonNine)
    {
        if (auto testIt = m_testLayer1Contents.find(key); testIt != m_testLayer1Contents.end())
        {
            outBytes = testIt->second;
            return true;
        }
    }
    if (!seasonNine)
    {
        if (auto testIt = m_testContents.find(key); testIt != m_testContents.end())
        {
            outBytes = testIt->second;
            return true;
        }
    }
    const PakEntry* entry = nullptr;
    if (seasonNine)
    {
        if (auto it = m_layer1.find(key); it != m_layer1.end())
        {
            entry = &it->second;
        }
    }
    if (!entry)
    {
        if (auto it = m_layer0.find(key); it != m_layer0.end())
        {
            entry = &it->second;
        }
    }
    if (!entry)
    {
        errorOut = "Entry not found in hnmo.pak.";
        return false;
    }

    std::vector<uint8_t> payload(static_cast<std::size_t>(entry->compressedSize));
    {
        std::lock_guard<std::mutex> lock(m_ioState->mutex);
        auto readSlice = [&](std::ifstream& in) -> bool
        {
            in.clear();
            in.seekg(static_cast<std::streamoff>(entry->offset), std::ios::beg);
            if (!in)
            {
                return false;
            }
            return payload.empty()
                || static_cast<bool>(in.read(reinterpret_cast<char*>(payload.data()), static_cast<std::streamsize>(payload.size())));
        };

        bool readOk = m_ioState->stream.is_open() && readSlice(m_ioState->stream);
        if (!readOk)
        {
            m_ioState->stream.close();
            m_ioState->stream.open(m_pakPath, std::ios::binary);
            readOk = m_ioState->stream.is_open() && readSlice(m_ioState->stream);
        }

        if (!readOk)
        {
            errorOut = m_ioState->stream.is_open()
                ? "Data files failed verification (read failed). Please run Repair files in HNMO Launcher."
                : "Data files failed verification (cannot open hnmo.pak). Please run Repair files in HNMO Launcher.";
            return false;
        }
    }

    if (entry->compressed)
    {
        outBytes.resize(static_cast<std::size_t>(entry->uncompressedSize));
        uLongf destLen = static_cast<uLongf>(outBytes.size());
        if (uncompress(outBytes.data(), &destLen, payload.data(), static_cast<uLong>(payload.size())) != Z_OK
            || destLen != entry->uncompressedSize)
        {
            errorOut = "Data files failed verification (decompression failed). Please run Repair files in HNMO Launcher.";
            return false;
        }
    }
    else
    {
        outBytes = std::move(payload);
    }

    uint8_t digest[SHA256_DIGEST_LENGTH]{};
    SHA256(outBytes.data(), outBytes.size(), digest);
    if (std::memcmp(digest, entry->sha256.data(), 32) != 0)
    {
        outBytes.clear();
        errorOut = "Data files failed verification (entry tampered). Please run Repair files in HNMO Launcher.";
        return false;
    }

    return true;
}

bool HnmoPak::VerifySignedManifest(
    std::string_view domain,
    const std::vector<uint8_t>& manifestBytes,
    const std::vector<uint8_t>& sigBytes,
    std::string_view publicKeyPem,
    std::string& errorOut,
    std::string_view label)
{
    if (sigBytes.empty())
    {
        errorOut = std::string(label) + " failed verification (missing signature). Please run Repair files in HNMO Launcher.";
        return false;
    }

    std::string sigText(reinterpret_cast<const char*>(sigBytes.data()), sigBytes.size());
    std::string b64Sig = sigText;
    if (!sigText.empty() && sigText.front() == '{')
    {
        try
        {
            auto parsed = nlohmann::json::parse(sigText);
            b64Sig = parsed.value("signature", std::string{});
        }
        catch (...)
        {
            errorOut = std::string(label) + " failed verification (invalid signature format). Please run Repair files in HNMO Launcher.";
            return false;
        }
    }

    std::vector<uint8_t> rawSig;
    if (!Base64Decode(b64Sig, rawSig))
    {
        errorOut = std::string(label) + " failed verification (bad signature encoding). Please run Repair files in HNMO Launcher.";
        return false;
    }

    std::vector<uint8_t> signedPayload;
    signedPayload.reserve(domain.size() + manifestBytes.size());
    signedPayload.insert(signedPayload.end(), domain.begin(), domain.end());
    signedPayload.insert(signedPayload.end(), manifestBytes.begin(), manifestBytes.end());
    if (!VerifyEd25519(publicKeyPem, signedPayload, rawSig))
    {
        errorOut = std::string(label) + " failed verification (signature check failed). Please run Repair files in HNMO Launcher.";
        return false;
    }

    return true;
}

std::string HnmoPak::ComputeFileSha256Hex(const std::filesystem::path& filePath, bool& ok)
{
    std::ifstream in(filePath, std::ios::binary);
    if (!in)
    {
        ok = false;
        return {};
    }

    SHA256_CTX ctx{};
    if (SHA256_Init(&ctx) != 1)
    {
        ok = false;
        return {};
    }

    char buf[65536];
    while (in.read(buf, sizeof(buf)) || in.gcount() > 0)
    {
        if (SHA256_Update(&ctx, buf, static_cast<std::size_t>(in.gcount())) != 1)
        {
            ok = false;
            return {};
        }
    }

    if (in.bad())
    {
        ok = false;
        return {};
    }

    uint8_t digest[SHA256_DIGEST_LENGTH]{};
    if (SHA256_Final(digest, &ctx) != 1)
    {
        ok = false;
        return {};
    }

    ok = true;
    return ToLowerHex(digest, SHA256_DIGEST_LENGTH);
}
} // namespace Data::SeasonData
