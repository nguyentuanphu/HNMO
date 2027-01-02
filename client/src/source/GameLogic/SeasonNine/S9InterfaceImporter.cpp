#include "GameLogic/SeasonNine/S9InterfaceImporter.h"

#include "Data/SeasonData/SeasonDataRoot.h"
#include "GameLogic/SeasonNine/MetadataEndpoint.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "GameLogic/SeasonNine/S9DdsDecoder.h"
#include "GameLogic/SeasonNine/S9GfxParser.h"
#include "Render/Models/BmdModulusCipher.h"

#include "json.hpp"
#include <openssl/evp.h>

#include <algorithm>
#include <array>
#include <atomic>
#include <cctype>
#include <chrono>
#include <condition_variable>
#include <cstdlib>
#include <cstring>
#include <fcntl.h>
#include <fstream>
#include <functional>
#include <map>
#include <mutex>
#include <set>
#include <string_view>
#include <thread>
#include <unordered_map>

#ifdef _WIN32
#include <io.h>
#include <process.h>
#include <share.h>
#include <sys/stat.h>
#else
#include <unistd.h>
#endif

namespace GameLogic::SeasonNine
{
namespace
{
using json = nlohmann::json;

std::string ToLowerAscii(std::string_view input)
{
    std::string out(input);
    for (char& ch : out)
    {
        ch = static_cast<char>(std::tolower(static_cast<unsigned char>(ch)));
    }
    return out;
}

std::string Sha256Hex(std::span<const std::uint8_t> data)
{
    EVP_MD_CTX* ctx = EVP_MD_CTX_new();
    if (!ctx)
    {
        return {};
    }
    std::array<std::uint8_t, EVP_MAX_MD_SIZE> digest{};
    unsigned int digestLen = 0;
    const bool ok = EVP_DigestInit_ex(ctx, EVP_sha256(), nullptr) == 1 &&
                    (data.empty() || EVP_DigestUpdate(ctx, data.data(), data.size()) == 1) &&
                    EVP_DigestFinal_ex(ctx, digest.data(), &digestLen) == 1;
    EVP_MD_CTX_free(ctx);
    if (!ok)
    {
        return {};
    }
    static constexpr char kHex[] = "0123456789abcdef";
    std::string hex;
    hex.reserve(static_cast<std::size_t>(digestLen) * 2u);
    for (unsigned int i = 0; i < digestLen; ++i)
    {
        hex.push_back(kHex[(digest[i] >> 4) & 0xFu]);
        hex.push_back(kHex[digest[i] & 0xFu]);
    }
    return hex;
}

std::string Sha256HexString(std::string_view text)
{
    return Sha256Hex(std::span<const std::uint8_t>(reinterpret_cast<const std::uint8_t*>(text.data()), text.size()));
}

bool IsSymlinkOrReparsePoint(const std::filesystem::path& path)
{
    std::error_code ec;
    const auto status = std::filesystem::symlink_status(path, ec);
    if (ec)
    {
        return false;
    }
    return status.type() == std::filesystem::file_type::symlink;
}

bool NormalizeRelativeSegments(std::string_view relativeUtf8, std::vector<std::string>& outSegments,
                               std::string* outError)
{
    outSegments.clear();
    if (relativeUtf8.empty())
    {
        if (outError) *outError = "empty_relative_path";
        return false;
    }
    if (relativeUtf8.find('\0') != std::string_view::npos)
    {
        if (outError) *outError = "nul_in_path";
        return false;
    }
    if (relativeUtf8.front() == '/' || relativeUtf8.front() == '\\' ||
        (relativeUtf8.size() >= 2 && relativeUtf8[1] == ':'))
    {
        if (outError) *outError = "absolute_path_rejected";
        return false;
    }

    std::size_t start = 0;
    while (start < relativeUtf8.size())
    {
        const std::size_t slash = relativeUtf8.find_first_of("/\\", start);
        const std::size_t end = (slash == std::string_view::npos) ? relativeUtf8.size() : slash;
        const std::string_view seg = relativeUtf8.substr(start, end - start);
        if (!seg.empty())
        {
            if (seg == "." || seg == "..")
            {
                if (outError) *outError = "path_traversal_rejected";
                return false;
            }
            outSegments.emplace_back(seg);
        }
        if (slash == std::string_view::npos)
        {
            break;
        }
        start = slash + 1;
    }
    if (outSegments.empty())
    {
        if (outError) *outError = "empty_relative_path";
        return false;
    }
    return true;
}

bool ReadBoundedFile(const std::filesystem::path& path, std::size_t maxBytes, std::vector<std::uint8_t>& outBytes,
                     std::string* outError)
{
    outBytes.clear();
    if (IsSymlinkOrReparsePoint(path))
    {
        if (outError) *outError = "symlink_rejected";
        return false;
    }
    std::error_code ec;
    const auto status = std::filesystem::status(path, ec);
    if (ec || !std::filesystem::is_regular_file(status))
    {
        if (outError) *outError = "missing_or_not_regular_file";
        return false;
    }
    const auto fileSize = std::filesystem::file_size(path, ec);
    if (ec || fileSize == 0 || fileSize > maxBytes)
    {
        if (outError) *outError = "file_size_out_of_bounds";
        return false;
    }
    std::ifstream in(path, std::ios::binary);
    if (!in)
    {
        if (outError) *outError = "file_open_failed";
        return false;
    }
    outBytes.resize(static_cast<std::size_t>(fileSize));
    if (!in.read(reinterpret_cast<char*>(outBytes.data()), static_cast<std::streamsize>(outBytes.size())))
    {
        outBytes.clear();
        if (outError) *outError = "file_read_failed";
        return false;
    }
    return true;
}

bool ReadBoundedPakOrFile(const std::filesystem::path& path, bool fromPak, std::size_t maxBytes,
                          std::vector<std::uint8_t>& outBytes, std::string* outError)
{
    if (!fromPak)
    {
        return ReadBoundedFile(path, maxBytes, outBytes, outError);
    }
    outBytes.clear();
    if (!Data::SeasonData::ReadPakOrDiskBytes(path.wstring(), outBytes, outError))
    {
        outBytes.clear();
        if (outError && outError->empty())
        {
            *outError = "pak_read_failed";
        }
        return false;
    }
    if (outBytes.empty() || outBytes.size() > maxBytes)
    {
        outBytes.clear();
        if (outError)
        {
            *outError = "file_size_out_of_bounds";
        }
        return false;
    }
    return true;
}

std::optional<std::filesystem::path> ResolvePakAssetPath(const std::filesystem::path& root,
                                                           const std::string& relativeUtf8,
                                                           std::string* outError)
{
    std::vector<std::string> segments;
    if (!NormalizeRelativeSegments(relativeUtf8, segments, outError))
    {
        return std::nullopt;
    }
    std::filesystem::path candidate = root;
    for (const auto& seg : segments)
    {
        candidate /= std::filesystem::u8path(seg);
    }
    return candidate;
}

bool WriteBinaryFile(const std::filesystem::path& path, std::span<const std::uint8_t> bytes, std::string* outError)
{
    std::error_code ec;
    std::filesystem::create_directories(path.parent_path(), ec);
    if (ec)
    {
        if (outError) *outError = "mkdir_failed";
        return false;
    }
    std::ofstream out(path, std::ios::binary | std::ios::trunc);
    if (!out)
    {
        if (outError) *outError = "write_open_failed";
        return false;
    }
    if (!bytes.empty())
    {
        out.write(reinterpret_cast<const char*>(bytes.data()), static_cast<std::streamsize>(bytes.size()));
    }
    out.flush();
    if (!out.good())
    {
        if (outError) *outError = "write_flush_failed";
        return false;
    }
    return true;
}

bool WriteTextFile(const std::filesystem::path& path, std::string_view text, std::string* outError)
{
    return WriteBinaryFile(
        path, std::span<const std::uint8_t>(reinterpret_cast<const std::uint8_t*>(text.data()), text.size()),
        outError);
}

std::string ReplaceExtensionLower(std::string_view relPath, std::string_view newExt)
{
    std::string normalized(relPath);
    std::replace(normalized.begin(), normalized.end(), '\\', '/');
    const std::size_t slash = normalized.find_last_of('/');
    const std::size_t dot = normalized.find_last_of('.');
    if (dot != std::string::npos && (slash == std::string::npos || dot > slash))
    {
        normalized.resize(dot);
    }
    normalized += newExt;
    return ToLowerAscii(normalized);
}

std::string CanonicalRecipeString(const S9ImportRecipe& recipe)
{
    json j;
    j["schemaVersion"] = recipe.schemaVersion;
    j["recipeVersion"] = recipe.recipeVersion;
    j["gfxSubdir"] = recipe.gfxSubdir;
    json frames = json::array();
    for (const auto& f : recipe.frames)
    {
        frames.push_back({{"id", f.id}, {"ozgFile", f.ozgFile}});
    }
    j["frames"] = std::move(frames);
    return j.dump();
}

json SerializeGfxLayout(const ParsedGfxLayout& layout)
{
    auto rectToJson = [](const GfxRect& r) {
        return json{{"xMin", r.xMin}, {"yMin", r.yMin}, {"xMax", r.xMax}, {"yMax", r.yMax}};
    };
    auto matrixToJson = [](const GfxMatrix& m) {
        return json{{"sx", m.sx}, {"sy", m.sy}, {"r0", m.r0}, {"r1", m.r1}, {"tx", m.tx}, {"ty", m.ty}};
    };
    auto placementToJson = [&](const GfxPlacement& p) {
        return json{{"depth", p.depth},
                    {"charId", p.charId},
                    {"clipDepth", p.clipDepth},
                    {"name", p.name},
                    {"alphaMul", p.alphaMul},
                    {"hasMatrix", p.hasMatrix},
                    {"hasDropShadow", p.hasDropShadow},
                    {"frame", p.frame},
                    {"hasCharacter", p.hasCharacter},
                    {"matrix", matrixToJson(p.matrix)}};
    };

    json extImgs = json::array();
    for (const auto& img : layout.externalImages)
    {
        extImgs.push_back({{"charId", img.charId},
                           {"imgFormat", img.imgFormat},
                           {"gfxWidth", img.gfxWidth},
                           {"gfxHeight", img.gfxHeight},
                           {"exportName", img.exportName},
                           {"fileName", img.fileName},
                           {"normalizedPng", ReplaceExtensionLower(img.fileName, ".png")}});
    }

    json subImages = json::array();
    for (const auto& sub : layout.subImages)
    {
        subImages.push_back({{"charId", sub.charId},
                             {"imageCharId", sub.imageCharId},
                             {"x", sub.x1},
                             {"y", sub.y1},
                             {"width", sub.x2 - sub.x1},
                             {"height", sub.y2 - sub.y1}});
    }

    json shapes = json::array();
    for (const auto& s : layout.shapes)
    {
        json fills = json::array();
        for (const auto& fill : s.bitmapFills)
        {
            json entry{{"bitmapCharId", fill.bitmapCharId},
                       {"isBitmap", fill.isBitmap},
                       {"smoothed", fill.smoothed},
                       {"repeat", fill.repeat},
                       {"matrix", matrixToJson(fill.matrix)}};
            if (fill.hasExtent)
                entry["extent"] = rectToJson(fill.extent);
            fills.push_back(std::move(entry));
        }
        shapes.push_back({{"charId", s.charId}, {"bounds", rectToJson(s.bounds)}, {"bitmapFills", std::move(fills)}});
    }

    json sprites = json::array();
    for (const auto& sp : layout.sprites)
    {
        json placements = json::array();
        for (const auto& pl : sp.placements)
        {
            placements.push_back(placementToJson(pl));
        }
        json removals = json::array();
        for (const auto& removal : sp.removals)
        {
            removals.push_back({{"depth", removal.depth}, {"frame", removal.frame}});
        }
        json labels = json::array();
        for (const auto& label : sp.labels)
        {
            labels.push_back({{"frame", label.frame}, {"name", label.name}});
        }
        sprites.push_back({{"charId", sp.charId},
                           {"frameCount", sp.frameCount},
                           {"placements", std::move(placements)},
                           {"removals", std::move(removals)},
                           {"labels", std::move(labels)}});
    }

    json grids = json::array();
    for (const auto& g : layout.scalingGrids)
    {
        grids.push_back({{"charId", g.charId}, {"splitter", rectToJson(g.splitter)}});
    }

    json editTexts = json::array();
    for (const auto& t : layout.editTexts)
    {
        json entry{{"charId", t.charId},
                   {"bounds", rectToJson(t.bounds)},
                   {"fontHeight", t.fontHeight},
                   {"align", t.align},
                   {"leftMargin", t.leftMargin},
                   {"rightMargin", t.rightMargin},
                   {"leading", t.leading},
                   {"multiline", t.multiline},
                   {"wordWrap", t.wordWrap}};
        if (t.hasColor)
            entry["color"] = t.color;
        editTexts.push_back(std::move(entry));
    }

    json rootPlacements = json::array();
    for (const auto& pl : layout.rootPlacements)
    {
        rootPlacements.push_back(placementToJson(pl));
    }

    return json{{"version", layout.version},
                {"canvasRect", rectToJson(layout.canvasRect)},
                {"fps", layout.fps},
                {"frameCount", layout.frameCount},
                {"usesClientTtfFallback", layout.usesClientTtfFallback},
                {"externalImages", std::move(extImgs)},
                {"subImages", std::move(subImages)},
                {"shapes", std::move(shapes)},
                {"sprites", std::move(sprites)},
                {"scalingGrids", std::move(grids)},
                {"editTexts", std::move(editTexts)},
                {"rootPlacements", std::move(rootPlacements)}};
}

class ScopedFileLock
{
public:
    explicit ScopedFileLock(std::filesystem::path lockPath) : m_path(std::move(lockPath)) {}
    ~ScopedFileLock() { Release(); }

    ScopedFileLock(const ScopedFileLock&) = delete;
    ScopedFileLock& operator=(const ScopedFileLock&) = delete;

    bool Acquire(std::chrono::milliseconds timeout)
    {
        std::error_code ec;
        std::filesystem::create_directories(m_path.parent_path(), ec);
        const auto deadline = std::chrono::steady_clock::now() + timeout;
        while (true)
        {
#ifdef _WIN32
            int fd = -1;
            const errno_t err = _wsopen_s(&fd, m_path.c_str(), _O_CREAT | _O_EXCL | _O_RDWR, _SH_DENYNO, _S_IREAD | _S_IWRITE);
            if (err == 0 && fd >= 0)
            {
                _close(fd);
                m_locked = true;
                return true;
            }
#else
            const int fd = ::open(m_path.c_str(), O_CREAT | O_EXCL | O_RDWR, 0600);
            if (fd >= 0)
            {
                ::close(fd);
                m_locked = true;
                return true;
            }
#endif
            if (std::chrono::steady_clock::now() >= deadline)
            {
                return false;
            }
            std::this_thread::sleep_for(std::chrono::milliseconds(15));
        }
    }

    void Release()
    {
        if (m_locked)
        {
            std::error_code ec;
            std::filesystem::remove(m_path, ec);
            m_locked = false;
        }
    }

private:
    std::filesystem::path m_path;
    bool m_locked = false;
};

struct DecodedOzgFrame
{
    S9RecipeFrame recipeFrame;
    std::string ozgRelPath;
    std::string ozgSha256;
    ParsedGfxLayout layout;
};

struct OzdDependency
{
    std::string normalizedPngRel; // e.g. "mainframe_i1.png"
    std::string ozdRelPath;       // relative to gfxDir
    std::uint16_t gfxWidth = 0;
    std::uint16_t gfxHeight = 0;
    std::filesystem::path resolvedPath;
    std::vector<std::uint8_t> rawBytes;
    std::string sha256;
};

std::string MakeUniqueStagingSuffix()
{
    const auto now = std::chrono::steady_clock::now().time_since_epoch().count();
#ifdef _WIN32
    const int pid = _getpid();
#else
    const int pid = static_cast<int>(::getpid());
#endif
    return std::to_string(pid) + "_" + std::to_string(now);
}
} // namespace

S9ImportRecipe DefaultS9Recipe()
{
    S9ImportRecipe recipe;
    recipe.schemaVersion = kS9ImportSchemaVersion;
    recipe.recipeVersion = kS9ImportRecipeVersion;
    recipe.gfxSubdir = "Interface/GFx";
    recipe.frames = {
        {"MainFrame", "MainFrame.ozg"},
        {"InventoryFrame", "InventoryFrame.ozg"},
        {"CharacterFrame", "CharacterFrame.ozg"},
        {"NpcShop", "NpcShop.ozg"},
        {"StorageInven", "StorageInven.ozg"},
        {"ChatWindow", "ChatWindow.ozg"},
        {"Trade", "Trade.ozg"},
        {"PrivateStoreFrame", "PrivateStoreFrame.ozg"},
        {"PurchaseInven", "PurchaseInven.ozg"},
        {"MixInventoryFrame", "MixInventoryFrame.ozg"},
        {"PetInfo", "PetInfo.ozg"},
        {"GensFrame", "GensFrame.ozg"},
        {"HelpWindow", "HelpWindow.ozg"},
        {"Caution", "Caution.ozg"},
        {"CommandWindow", "CommandWindow.ozg"},
        {"Duel", "Duel.ozg"},
        {"Option", "Option.ozg"},
        {"PartyFrame", "PartyFrame.ozg"},
        {"MoveCommand", "MoveCommand.ozg"},
        {"SystemMenu", "SystemMenu.ozg"},
        {"MyQuestInfo", "MyQuestInfo.ozg"},
        {"NpcDialogue", "NpcDialogue.ozg"},
        {"NpcQuestProgress", "NpcQuestProgress.ozg"},
        {"GuildCreateFrame", "GuildCreateFrame.ozg"},
        {"GuildInfoFrame", "GuildInfoFrame.ozg"},
        {"ExtensionBagFrame", "ExtensionBagFrame.ozg"},
        // S9-only & event/HUD frames (i129, Windows).
        {"PetInventoryFrame", "PetInventoryFrame.ozg"},
        {"Pentagram", "Pentagram.ozg"},
        {"GremoryCase", "GremoryCase.ozg"},
        {"NaviMap", "NaviMap.ozg"},
        {"MapName", "MapName.ozg"},
        {"HeroPosition", "HeroPosition.ozg"},
        {"EventInventoryFrame", "EventInventoryFrame.ozg"},
        {"MiniGameRummy", "MiniGameRummy.ozg"},
        {"MatchingParty", "MatchingParty.ozg"},
        {"MatchingGuild", "MatchingGuild.ozg"},
        {"SearchPrivateStore", "SearchPrivateStore.ozg"},
        {"EnterBloodCastle", "EnterBloodCastle.ozg"},
        {"EnterEmpireGuardian", "EnterEmpireGuardian.ozg"},
        {"CursedTempleinfo", "CursedTempleinfo.ozg"},
        {"CursedTempleResult", "CursedTempleResult.ozg"},
        {"DuelWatch", "DuelWatch.ozg"},
        {"GoldArcher", "GoldArcher.ozg"},
        {"BuffFrame", "BuffFrame.ozg"},
        {"MacroMain", "MacroMain.ozg"},
        {"QuickCommand", "QuickCommand.ozg"},
        {"EquipDurabilityInfo", "EquipDurabilityInfo.ozg"},
        {"SnsWindow", "SnsWindow.ozg"},
        {"NpcGateKeeper", "NpcGateKeeper.ozg"},
        {"ItemInfo", "ItemInfo.ozg"},
        {"SelectMenu", "SelectMenu.ozg"},
        {"MacroSub", "MacroSub.ozg"},
        {"CursedTempleMatchMenu", "CursedTempleMatchMenu.ozg"},
        {"OrdealSquareEnterMenu", "OrdealSquareEnterMenu.ozg"},
        {"EventMapProgressInfo", "EventMapProgressInfo.ozg"},
        {"NpcJobChangeQuest", "NpcJobChangeQuest.ozg"},
    };
    return recipe;
}

std::optional<S9ImportRecipe> LoadS9Recipe(const std::filesystem::path& recipePath, std::string* outError)
{
    std::vector<std::uint8_t> bytes;
    if (!ReadBoundedFile(recipePath, kMaxS9RecipeBytes, bytes, outError))
    {
        return std::nullopt;
    }
    const json parsed = json::parse(bytes.begin(), bytes.end(), nullptr, false);
    if (parsed.is_discarded() || !parsed.is_object())
    {
        if (outError) *outError = "invalid_recipe_json";
        return std::nullopt;
    }
    S9ImportRecipe recipe;
    recipe.schemaVersion = parsed.value("schemaVersion", 0u);
    recipe.recipeVersion = parsed.value("recipeVersion", 0u);
    recipe.gfxSubdir = parsed.value("gfxSubdir", std::string("Interface/GFx"));
    if (recipe.schemaVersion != kS9ImportSchemaVersion || recipe.recipeVersion == 0)
    {
        if (outError) *outError = "unsupported_recipe_version";
        return std::nullopt;
    }
    if (!parsed.contains("frames") || !parsed["frames"].is_array() || parsed["frames"].empty())
    {
        if (outError) *outError = "recipe_missing_frames";
        return std::nullopt;
    }
    for (const auto& item : parsed["frames"])
    {
        if (!item.is_object() || !item.contains("id") || !item.contains("ozgFile") ||
            !item["id"].is_string() || !item["ozgFile"].is_string())
        {
            if (outError) *outError = "invalid_recipe_frame";
            return std::nullopt;
        }
        S9RecipeFrame frame{item["id"].get<std::string>(), item["ozgFile"].get<std::string>()};
        if (frame.id.empty() || frame.ozgFile.empty())
        {
            if (outError) *outError = "empty_recipe_frame";
            return std::nullopt;
        }
        recipe.frames.push_back(std::move(frame));
    }
    return recipe;
}

std::filesystem::path DefaultS9CacheRoot()
{
#ifdef _WIN32
    if (const wchar_t* localAppData = _wgetenv(L"LOCALAPPDATA"); localAppData && localAppData[0] != L'\0')
    {
        return std::filesystem::path(localAppData) / "HNMO" / "s9_cache";
    }
    return std::filesystem::temp_directory_path() / "HNMO" / "s9_cache";
#elif defined(__APPLE__)
    if (const char* home = std::getenv("HOME"); home && home[0] != '\0')
    {
        return std::filesystem::path(home) / "Library" / "Application Support" / "HNMO" / "s9_cache";
    }
    return std::filesystem::temp_directory_path() / "HNMO" / "s9_cache";
#else
    if (const char* xdg = std::getenv("XDG_CACHE_HOME"); xdg && xdg[0] != '\0')
    {
        return std::filesystem::path(xdg) / "HNMO" / "s9_cache";
    }
    if (const char* home = std::getenv("HOME"); home && home[0] != '\0')
    {
        return std::filesystem::path(home) / ".cache" / "HNMO" / "s9_cache";
    }
    return std::filesystem::temp_directory_path() / "HNMO" / "s9_cache";
#endif
}

std::optional<std::filesystem::path> ResolveContainedAssetPath(const std::filesystem::path& root,
                                                               const std::string& relativeUtf8,
                                                               std::string* outError)
{
    std::vector<std::string> segments;
    if (!NormalizeRelativeSegments(relativeUtf8, segments, outError))
    {
        return std::nullopt;
    }

    if (IsSymlinkOrReparsePoint(root))
    {
        if (outError) *outError = "root_symlink_rejected";
        return std::nullopt;
    }

    std::error_code ec;
    const std::filesystem::path canonicalRoot = std::filesystem::weakly_canonical(root, ec);
    if (ec || !std::filesystem::is_directory(canonicalRoot, ec))
    {
        if (outError) *outError = "invalid_source_root";
        return std::nullopt;
    }

    std::filesystem::path current = canonicalRoot;
    for (std::size_t i = 0; i < segments.size(); ++i)
    {
        const std::string targetLower = ToLowerAscii(segments[i]);
        std::filesystem::path matchedPath;
        std::size_t matchCount = 0;

        for (const auto& entry : std::filesystem::directory_iterator(current, ec))
        {
            if (ec)
            {
                if (outError) *outError = "dir_iter_failed";
                return std::nullopt;
            }
            const auto nameUtf8 = entry.path().filename().u8string();
            const std::string entryName(nameUtf8.begin(), nameUtf8.end());
            if (ToLowerAscii(entryName) == targetLower)
            {
                matchedPath = entry.path();
                ++matchCount;
            }
        }
        if (ec)
        {
            if (outError) *outError = "dir_iter_failed";
            return std::nullopt;
        }
        if (matchCount == 0)
        {
            if (outError) *outError = "asset_not_found";
            return std::nullopt;
        }
        if (matchCount > 1)
        {
            if (outError) *outError = "case_collision_rejected";
            return std::nullopt;
        }
        if (IsSymlinkOrReparsePoint(matchedPath))
        {
            if (outError) *outError = "symlink_rejected";
            return std::nullopt;
        }
        current = matchedPath;
    }

    const std::filesystem::path canonicalTarget = std::filesystem::weakly_canonical(current, ec);
    if (ec)
    {
        if (outError) *outError = "canonicalize_failed";
        return std::nullopt;
    }
    const auto rel = canonicalTarget.lexically_relative(canonicalRoot);
    if (rel.empty())
    {
        if (outError) *outError = "path_escapes_root";
        return std::nullopt;
    }
    for (const auto& part : rel)
    {
        if (part == "..")
        {
            if (outError) *outError = "path_escapes_root";
            return std::nullopt;
        }
    }
    return canonicalTarget;
}

S9ImportResult ImportS9InterfaceAssets(const S9ImportOptions& options)
{
    S9ImportResult result;

    S9ImportRecipe recipe;
    if (options.recipePath.empty())
    {
        recipe = DefaultS9Recipe();
    }
    else
    {
        auto loaded = LoadS9Recipe(options.recipePath, &result.errorCode);
        if (!loaded)
        {
            return result;
        }
        recipe = std::move(*loaded);
    }

    const std::filesystem::path cacheRoot = options.cacheRoot.empty() ? DefaultS9CacheRoot() : options.cacheRoot;
    std::error_code rootEc;
    // The verified pak first: a Data_S9 folder an older installation left behind must not give another look.
    const bool hiddenByPak =
        Data::SeasonData::IsHiddenByPak((options.sourceRoot / "Interface" / "GFx" / "MainFrame.ozg").wstring());
    const bool hasPakRoot = Data::SeasonData::IsPakActive() &&
                            (hiddenByPak || Data::SeasonData::PakDirectoryExists(options.sourceRoot));
    const bool hasDiskRoot = !hasPakRoot && !IsSymlinkOrReparsePoint(options.sourceRoot) &&
                             std::filesystem::is_directory(options.sourceRoot, rootEc);
    bool usePak = false;
    std::filesystem::path gfxRoot = options.sourceRoot;
    if (hasDiskRoot)
    {
        if (!recipe.gfxSubdir.empty() && recipe.gfxSubdir != ".")
        {
            auto resolvedSubdir = ResolveContainedAssetPath(options.sourceRoot, recipe.gfxSubdir, &result.errorCode);
            if (!resolvedSubdir)
            {
                return result;
            }
            gfxRoot = *resolvedSubdir;
        }
    }
    else if (Data::SeasonData::IsPakActive())
    {
        if (!recipe.gfxSubdir.empty() && recipe.gfxSubdir != ".")
        {
            auto resolvedSubdir = ResolvePakAssetPath(options.sourceRoot, recipe.gfxSubdir, &result.errorCode);
            if (!resolvedSubdir)
            {
                return result;
            }
            gfxRoot = *resolvedSubdir;
        }
        if (!Data::SeasonData::PakDirectoryExists(gfxRoot))
        {
            result.errorCode = "invalid_source_root";
            return result;
        }
        usePak = true;
    }
    else
    {
        if (!recipe.gfxSubdir.empty() && recipe.gfxSubdir != ".")
        {
            auto resolvedSubdir = ResolveContainedAssetPath(options.sourceRoot, recipe.gfxSubdir, &result.errorCode);
            if (!resolvedSubdir)
            {
                return result;
            }
            gfxRoot = *resolvedSubdir;
        }
        else if (IsSymlinkOrReparsePoint(options.sourceRoot))
        {
            result.errorCode = "root_symlink_rejected";
            return result;
        }
        else
        {
            result.errorCode = "invalid_source_root";
            return result;
        }
    }

    auto resolveAsset = [&](const std::string& relUtf8) -> std::optional<std::filesystem::path> {
        if (!usePak)
        {
            return ResolveContainedAssetPath(gfxRoot, relUtf8, &result.errorCode);
        }
        auto candidate = ResolvePakAssetPath(gfxRoot, relUtf8, &result.errorCode);
        if (!candidate)
        {
            return std::nullopt;
        }
        if (!Data::SeasonData::PakContains(candidate->wstring()))
        {
            result.errorCode = "asset_not_found";
            return std::nullopt;
        }
        return candidate;
    };

    std::vector<DecodedOzgFrame> decodedFrames;
    decodedFrames.reserve(recipe.frames.size());
    std::map<std::string, OzdDependency> depByPngRel;

    for (const auto& frame : recipe.frames)
    {
        const auto resolvedOzg = resolveAsset(frame.ozgFile);
        if (!resolvedOzg)
        {
            return result;
        }
        std::vector<std::uint8_t> ozgBytes;
        if (!ReadBoundedPakOrFile(*resolvedOzg, usePak, kMaxS9OzgFileBytes, ozgBytes, &result.errorCode))
        {
            return result;
        }
        const std::string ozgSha = Sha256Hex(ozgBytes);
        if (!Render::Models::BmdModulusCipher::DecryptRawInPlace(ozgBytes.data(), ozgBytes.size()) ||
            ozgBytes.size() <= 34u)
        {
            result.errorCode = "ozg_decrypt_failed";
            return result;
        }
        ozgBytes.erase(ozgBytes.begin(), ozgBytes.begin() + 34);
        ParsedGfxLayout layout = ParseGfxLayout(ozgBytes);
        if (!layout.ok)
        {
            result.errorCode = layout.errorCode.empty() ? "gfx_parse_failed" : layout.errorCode;
            return result;
        }

        for (const auto& ext : layout.externalImages)
        {
            if (ext.fileName.empty())
            {
                result.errorCode = "empty_external_image_name";
                return result;
            }
            const std::string pngRel = ReplaceExtensionLower(ext.fileName, ".png");
            const std::string ozdRel = ReplaceExtensionLower(ext.fileName, ".ozd");
            const auto resolvedOzd = resolveAsset(ozdRel);
            if (!resolvedOzd)
            {
                return result;
            }
            auto [it, inserted] = depByPngRel.try_emplace(pngRel);
            if (inserted)
            {
                it->second.normalizedPngRel = pngRel;
                it->second.ozdRelPath = ozdRel;
                it->second.gfxWidth = ext.gfxWidth;
                it->second.gfxHeight = ext.gfxHeight;
                it->second.resolvedPath = *resolvedOzd;
            }
            else if (it->second.gfxWidth == 0 || it->second.gfxHeight == 0)
            {
                it->second.gfxWidth = ext.gfxWidth;
                it->second.gfxHeight = ext.gfxHeight;
            }
        }

        decodedFrames.push_back(DecodedOzgFrame{frame, ToLowerAscii(frame.ozgFile), ozgSha, std::move(layout)});
        if (decodedFrames.size() + depByPngRel.size() > kMaxS9OutputCount)
        {
            result.errorCode = "output_count_limit_exceeded";
            return result;
        }
    }

    if (decodedFrames.size() + depByPngRel.size() > kMaxS9OutputCount)
    {
        result.errorCode = "output_count_limit_exceeded";
        return result;
    }

    // Read and hash all unique .ozd inputs in sorted order. Never key off file mtimes.
    std::vector<std::pair<std::string, std::string>> sortedInputHashes;
    sortedInputHashes.reserve(decodedFrames.size() + depByPngRel.size());
    for (const auto& df : decodedFrames)
    {
        sortedInputHashes.emplace_back("ozg:" + df.ozgRelPath, df.ozgSha256);
    }
    for (auto& [pngRel, dep] : depByPngRel)
    {
        if (!ReadBoundedPakOrFile(dep.resolvedPath, usePak, kMaxS9OzdFileBytes, dep.rawBytes, &result.errorCode))
        {
            return result;
        }
        dep.sha256 = Sha256Hex(dep.rawBytes);
        sortedInputHashes.emplace_back("ozd:" + dep.ozdRelPath, dep.sha256);
    }
    std::sort(sortedInputHashes.begin(), sortedInputHashes.end());

    std::string keyMaterial;
    keyMaterial += "schema=" + std::to_string(kS9ImportSchemaVersion) + "\n";
    keyMaterial += "recipe=" + std::to_string(recipe.recipeVersion) + "\n";
    keyMaterial += "converter=" + std::to_string(kS9ImportConverterVersion) + "\n";
    keyMaterial += "recipeHash=" + Sha256HexString(CanonicalRecipeString(recipe)) + "\n";
    for (const auto& [name, hash] : sortedInputHashes)
    {
        keyMaterial += name + "=" + hash + "\n";
    }

    const std::string cacheKey = Sha256HexString(keyMaterial);
    const std::filesystem::path bundleDir = cacheRoot / "bundles" / cacheKey;
    const std::filesystem::path activePointer = cacheRoot / "active" / (options.realmId + ".txt");

    if (ValidateS9BundleManifest(bundleDir, nullptr))
    {
        ScopedFileLock activeLock(cacheRoot / "locks" / ("active_" + options.realmId + ".lock"));
        if (!activeLock.Acquire(std::chrono::milliseconds(5000)))
        {
            result.errorCode = "active_lock_timeout";
            return result;
        }
        WriteTextFile(activePointer, cacheKey, nullptr);
        result.ok = true;
        result.cacheHit = true;
        result.cacheKey = cacheKey;
        result.bundleDir = bundleDir;
        result.manifestPath = bundleDir / "manifest.json";
        result.convertedGfxCount = decodedFrames.size();
        result.convertedPngCount = depByPngRel.size();
        return result;
    }

    ScopedFileLock lock(cacheRoot / "locks" / (cacheKey + ".lock"));
    // Cold S9 imports can exceed 5s (~7.7s+ on slow disks), so wait up to 60s for an active importer to publish.
    if (!lock.Acquire(std::chrono::milliseconds(60000)))
    {
        result.errorCode = "cache_lock_timeout";
        return result;
    }

    if (ValidateS9BundleManifest(bundleDir, nullptr))
    {
        ScopedFileLock activeLock(cacheRoot / "locks" / ("active_" + options.realmId + ".lock"));
        if (!activeLock.Acquire(std::chrono::milliseconds(5000)))
        {
            result.errorCode = "active_lock_timeout";
            return result;
        }
        WriteTextFile(activePointer, cacheKey, nullptr);
        result.ok = true;
        result.cacheHit = true;
        result.cacheKey = cacheKey;
        result.bundleDir = bundleDir;
        result.manifestPath = bundleDir / "manifest.json";
        result.convertedGfxCount = decodedFrames.size();
        result.convertedPngCount = depByPngRel.size();
        return result;
    }

    const std::filesystem::path stagingDir = cacheRoot / "staging" / (cacheKey + "_" + MakeUniqueStagingSuffix());
    auto cleanupStaging = [&]() {
        std::error_code ec;
        std::filesystem::remove_all(stagingDir, ec);
    };

    json manifest;
    manifest["schemaVersion"] = kS9ImportSchemaVersion;
    manifest["recipeVersion"] = recipe.recipeVersion;
    manifest["converterVersion"] = kS9ImportConverterVersion;
    manifest["realmId"] = options.realmId;
    manifest["cacheKey"] = cacheKey;

    json framesManifest = json::array();
    for (const auto& df : decodedFrames)
    {
        const std::string layoutJson = SerializeGfxLayout(df.layout).dump(2);
        const std::string relOut = "gfx/" + df.recipeFrame.id + ".json";
        if (!WriteTextFile(stagingDir / relOut, layoutJson, &result.errorCode))
        {
            cleanupStaging();
            return result;
        }
        framesManifest.push_back({{"id", df.recipeFrame.id},
                                  {"relativePath", relOut},
                                  {"sha256", Sha256HexString(layoutJson)}});
    }
    manifest["frames"] = std::move(framesManifest);

    struct PreparedTexture
    {
        std::string pngRel;
        DecodedDdsImage cropped;
        std::string errorCode;
    };
    std::vector<OzdDependency*> depList;
    depList.reserve(depByPngRel.size());
    for (auto& [pngRel, dep] : depByPngRel)
    {
        depList.push_back(&dep);
    }
    std::vector<PreparedTexture> prepared(depList.size());
    if (!depList.empty())
    {
        const std::size_t workerCount = (std::min<std::size_t>)(depList.size(), 6u);
        std::atomic<std::size_t> nextTex{0};
        auto decodeWorker = [&]() {
            while (true)
            {
                const std::size_t idx = nextTex.fetch_add(1u, std::memory_order_relaxed);
                if (idx >= depList.size())
                {
                    break;
                }
                OzdDependency& dep = *depList[idx];
                PreparedTexture& out = prepared[idx];
                out.pngRel = dep.normalizedPngRel;
                if (!Render::Models::BmdModulusCipher::DecryptRawInPlace(dep.rawBytes.data(), dep.rawBytes.size()) ||
                    dep.rawBytes.size() <= 34u)
                {
                    out.errorCode = "ozd_decrypt_failed";
                    continue;
                }
                dep.rawBytes.erase(dep.rawBytes.begin(), dep.rawBytes.begin() + 34);
                DecodedDdsImage decoded = DecodeDdsToRgba(dep.rawBytes);
                if (!decoded.ok)
                {
                    out.errorCode = decoded.errorCode.empty() ? "dds_decode_failed" : decoded.errorCode;
                    continue;
                }
                // The texture is the art rescaled to a power of two: scale it back to the GFx size.
                out.cropped = ResampleRgbaImage(decoded, dep.gfxWidth, dep.gfxHeight);
                if (!out.cropped.ok)
                {
                    out.errorCode = out.cropped.errorCode.empty() ? "dds_resample_failed" : out.cropped.errorCode;
                }
            }
        };
        std::vector<std::thread> workers;
        workers.reserve(workerCount > 1u ? workerCount - 1u : 0u);
        for (std::size_t w = 1; w < workerCount; ++w)
        {
            workers.emplace_back(decodeWorker);
        }
        decodeWorker();
        for (auto& t : workers)
        {
            t.join();
        }
    }

    json texturesManifest = json::array();
    for (const auto& item : prepared)
    {
        if (!item.errorCode.empty())
        {
            cleanupStaging();
            result.errorCode = item.errorCode;
            return result;
        }
        std::vector<std::uint8_t> pngBytes;
        if (!EncodeRgbaToPng(item.cropped.width, item.cropped.height, item.cropped.rgba, pngBytes))
        {
            cleanupStaging();
            result.errorCode = "png_encode_failed";
            return result;
        }
        const std::string relOut = "tex/" + item.pngRel;
        if (!WriteBinaryFile(stagingDir / relOut, pngBytes, &result.errorCode))
        {
            cleanupStaging();
            return result;
        }
        texturesManifest.push_back({{"key", item.pngRel},
                                    {"relativePath", relOut},
                                    {"width", item.cropped.width},
                                    {"height", item.cropped.height},
                                    {"sha256", Sha256Hex(pngBytes)}});
    }
    manifest["textures"] = std::move(texturesManifest);

    if (!WriteTextFile(stagingDir / "manifest.json", manifest.dump(2), &result.errorCode))
    {
        cleanupStaging();
        return result;
    }

    std::error_code ec;
    std::filesystem::create_directories(bundleDir.parent_path(), ec);
    if (std::filesystem::exists(bundleDir, ec))
    {
        std::filesystem::remove_all(bundleDir, ec);
    }
    std::filesystem::rename(stagingDir, bundleDir, ec);
    if (ec)
    {
        cleanupStaging();
        result.errorCode = "atomic_publish_failed";
        return result;
    }

    {
        ScopedFileLock activeLock(cacheRoot / "locks" / ("active_" + options.realmId + ".lock"));
        if (!activeLock.Acquire(std::chrono::milliseconds(5000)))
        {
            result.errorCode = "active_lock_timeout";
            return result;
        }
        WriteTextFile(activePointer, cacheKey, nullptr);
    }

    result.ok = true;
    result.cacheHit = false;
    result.cacheKey = cacheKey;
    result.bundleDir = bundleDir;
    result.manifestPath = bundleDir / "manifest.json";
    result.convertedGfxCount = decodedFrames.size();
    result.convertedPngCount = depByPngRel.size();
    return result;
}

bool ValidateS9BundleManifest(const std::filesystem::path& bundleDir, std::string* outError)
{
    const std::filesystem::path manifestPath = bundleDir / "manifest.json";
    std::vector<std::uint8_t> bytes;
    if (!ReadBoundedFile(manifestPath, 4u * 1024u * 1024u, bytes, outError))
    {
        return false;
    }
    const json manifest = json::parse(bytes.begin(), bytes.end(), nullptr, false);
    if (manifest.is_discarded() || !manifest.is_object())
    {
        if (outError) *outError = "invalid_manifest_json";
        return false;
    }
    if (manifest.value("schemaVersion", 0u) != kS9ImportSchemaVersion ||
        manifest.value("converterVersion", 0u) != kS9ImportConverterVersion)
    {
        if (outError) *outError = "manifest_version_mismatch";
        return false;
    }
    if (!manifest.contains("frames") || !manifest["frames"].is_array() || manifest["frames"].empty() ||
        !manifest.contains("textures") || !manifest["textures"].is_array())
    {
        if (outError) *outError = "manifest_missing_entries";
        return false;
    }

    auto verifyEntries = [&](const json& entries, std::size_t maxBytes) -> bool {
        for (const auto& entry : entries)
        {
            if (!entry.is_object() || !entry.contains("relativePath") || !entry.contains("sha256") ||
                !entry["relativePath"].is_string() || !entry["sha256"].is_string())
            {
                if (outError) *outError = "manifest_bad_entry";
                return false;
            }
            const auto rel = entry["relativePath"].get<std::string>();
            const auto expectedSha = entry["sha256"].get<std::string>();
            const auto resolved = ResolveContainedAssetPath(bundleDir, rel, outError);
            if (!resolved)
            {
                return false;
            }
            std::vector<std::uint8_t> content;
            if (!ReadBoundedFile(*resolved, maxBytes, content, outError))
            {
                return false;
            }
            if (Sha256Hex(content) != expectedSha)
            {
                if (outError) *outError = "manifest_sha256_mismatch";
                return false;
            }
        }
        return true;
    };

    return verifyEntries(manifest["frames"], kMaxS9OzgFileBytes) &&
           verifyEntries(manifest["textures"], kMaxS9OzdFileBytes);
}

std::optional<std::filesystem::path> FindActiveS9BundleDir(const std::filesystem::path& cacheRoot,
                                                           const std::string& realmId, std::string* outError)
{
    const std::filesystem::path root = cacheRoot.empty() ? DefaultS9CacheRoot() : cacheRoot;
    const std::filesystem::path pointerPath = root / "active" / (realmId + ".txt");
    std::vector<std::uint8_t> bytes;
    if (!ReadBoundedFile(pointerPath, 256u, bytes, nullptr))
    {
        if (outError) *outError = "no_active_bundle (" + pointerPath.generic_string() + ")";
        return std::nullopt;
    }
    std::string key(bytes.begin(), bytes.end());
    while (!key.empty() && (key.back() == '\r' || key.back() == '\n' || key.back() == ' '))
    {
        key.pop_back();
    }
    if (key.size() != 64)
    {
        if (outError) *outError = "bad_active_pointer";
        return std::nullopt;
    }
    const std::filesystem::path bundleDir = root / "bundles" / key;
    std::string reason;
    if (!ValidateS9BundleManifest(bundleDir, &reason))
    {
        if (outError) *outError = (reason.empty() ? std::string("invalid_bundle") : reason) + " (" + key + ")";
        return std::nullopt;
    }
    return bundleDir;
}

std::optional<std::filesystem::path> ResolveS9BundleTexture(const std::filesystem::path& bundleDir,
                                                            const std::string& relativePng)
{
    std::string normalized = ToLowerAscii(relativePng);
    std::replace(normalized.begin(), normalized.end(), '\\', '/');
    if (normalized.rfind("tex/", 0) != 0)
    {
        normalized = "tex/" + normalized;
    }
    return ResolveContainedAssetPath(bundleDir, normalized, nullptr);
}

namespace
{
bool BundleHasAllRecipeFrames(const std::filesystem::path& bundleDir, const S9ImportRecipe& recipe)
{
    std::error_code ec;
    for (const auto& frame : recipe.frames)
    {
        if (!std::filesystem::is_regular_file(bundleDir / "gfx" / (frame.id + ".json"), ec))
        {
            return false;
        }
    }
    return true;
}

} // namespace

bool IsSafeSingleFileName(std::string_view name)
{
    if (name.empty() || name.size() > 255u || name == "." || name == "..")
    {
        return false;
    }
    if (name.front() == ' ' || name.front() == '.' || name.back() == ' ' || name.back() == '.')
    {
        return false;
    }
    if (name.find("..") != std::string_view::npos)
    {
        return false;
    }
    for (unsigned char ch : name)
    {
        if (ch < 0x20u || ch == 0x7Fu)
        {
            return false;
        }
        switch (ch)
        {
        case '/':
        case '\\':
        case ':':
        case '*':
        case '?':
        case '"':
        case '<':
        case '>':
        case '|':
            return false;
        default:
            break;
        }
    }

    const std::size_t dotPos = name.find('.');
    std::string_view stem = (dotPos == std::string_view::npos) ? name : name.substr(0, dotPos);
    while (!stem.empty() && stem.back() == ' ')
    {
        stem.remove_suffix(1);
    }
    if (stem.empty())
    {
        return false;
    }

    std::string upperStem;
    upperStem.reserve(stem.size());
    for (unsigned char ch : stem)
    {
        upperStem.push_back(static_cast<char>(std::toupper(ch)));
    }
    for (const std::string_view reserved :
         {"CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6",
          "COM7", "COM8", "COM9", "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"})
    {
        if (upperStem == reserved)
        {
            return false;
        }
    }
    return true;
}

std::optional<std::filesystem::path> ResolveSafeStagingFilePath(const std::filesystem::path& stagingDir,
                                                                std::string_view fileName)
{
    if (!IsSafeSingleFileName(fileName) || stagingDir.empty())
    {
        return std::nullopt;
    }

    const std::filesystem::path normalizedDir = stagingDir.lexically_normal();
    const std::string fileNameCopy(fileName);
    const std::filesystem::path relFile(fileNameCopy);
    if (relFile.is_absolute() || relFile.has_root_name() || relFile.has_root_directory() ||
        !relFile.parent_path().empty())
    {
        return std::nullopt;
    }

    const std::filesystem::path candidate = (normalizedDir / relFile).lexically_normal();
    if (candidate.parent_path() != normalizedDir || candidate.filename() != relFile)
    {
        return std::nullopt;
    }

    std::error_code ec;
    const std::filesystem::path canonicalDir = std::filesystem::weakly_canonical(normalizedDir, ec);
    if (ec)
    {
        return std::nullopt;
    }
    const std::filesystem::path canonicalParent = std::filesystem::weakly_canonical(candidate.parent_path(), ec);
    if (ec || canonicalParent != canonicalDir)
    {
        return std::nullopt;
    }
    const std::filesystem::path relToRoot = candidate.lexically_relative(normalizedDir);
    if (relToRoot.empty() || relToRoot == "." || relToRoot == ".." || !relToRoot.parent_path().empty() ||
        relToRoot != relFile)
    {
        return std::nullopt;
    }
    return candidate;
}

namespace
{
bool WriteRawBytes(const std::filesystem::path& targetPath, const std::string& bytes)
{
    std::error_code ec;
    std::filesystem::create_directories(targetPath.parent_path(), ec);
    if (ec)
    {
        return false;
    }
    const auto status = std::filesystem::symlink_status(targetPath, ec);
    if (!ec && status.type() == std::filesystem::file_type::symlink)
    {
        return false;
    }
    std::ofstream out(targetPath, std::ios::binary | std::ios::trunc);
    if (!out)
    {
        return false;
    }
    out.write(bytes.data(), static_cast<std::streamsize>(bytes.size()));
    return out.good();
}
} // namespace

#ifndef HNMO_S9_IMPORT_CLI
namespace
{
bool ExtractCacheKeyFromBundleDir(const std::filesystem::path& bundleDir, std::string& outKey)
{
    const std::string key = bundleDir.filename().string();
    if (key.size() != 64u)
    {
        return false;
    }
    outKey = key;
    return true;
}

bool PublishGlobalS9Pointer(const std::filesystem::path& root, const std::string& cacheKey)
{
    if (cacheKey.size() != 64u)
    {
        return false;
    }
    ScopedFileLock activeLock(root / "locks" / "active_s9.lock");
    if (!activeLock.Acquire(std::chrono::milliseconds(5000)))
    {
        return false;
    }
    return WriteTextFile(root / "active" / "s9.txt", cacheKey, nullptr);
}

struct InFlightS9Import
{
    std::mutex mu;
    std::condition_variable cv;
    bool done = false;
    S9ImportResult result;
};

std::mutex g_inFlightS9ImportsMutex;
std::unordered_map<std::string, std::shared_ptr<InFlightS9Import>> g_inFlightS9Imports;

S9ImportResult RunEnsureS9BundleUncached(
    const MetadataEndpoint* endpoint,
    const std::filesystem::path& localDataS9Dir,
    const std::filesystem::path& root,
    const S9ImportRecipe& recipe,
    const std::filesystem::path& recipePath,
    const std::function<HttpFetchResult(const std::string&, long)>& fetcher)
{
    S9ImportResult res;
    std::error_code ec;
    const std::filesystem::path pakLocalS9Dir =
        localDataS9Dir.empty() ? std::filesystem::path("Data_S9") : localDataS9Dir;
    const bool hasPakLocal = Data::SeasonData::IsPakActive() &&
                             Data::SeasonData::PakDirectoryExists(pakLocalS9Dir / "Interface" / "GFx");
    const bool hasLooseLocal =
        !hasPakLocal && !localDataS9Dir.empty() &&
        !Data::SeasonData::IsHiddenByPak((localDataS9Dir / "Interface" / "GFx" / "MainFrame.ozg").wstring()) &&
        std::filesystem::is_directory(localDataS9Dir / "Interface" / "GFx", ec);
    if (hasLooseLocal || hasPakLocal)
    {
        S9ImportOptions opts;
        opts.sourceRoot = hasLooseLocal ? localDataS9Dir : pakLocalS9Dir;
        opts.cacheRoot = root;
        opts.recipePath = recipePath;
        opts.realmId = "s9";
        auto localResult = ImportS9InterfaceAssets(opts);
        if (localResult.ok)
        {
            return localResult;
        }
        if (!endpoint || !endpoint->ok || !fetcher)
        {
            return localResult;
        }
    }

    if (!endpoint || !endpoint->ok || !fetcher)
    {
        if (auto existing = FindActiveS9BundleDir(root, "s9");
            existing && BundleHasAllRecipeFrames(*existing, recipe))
        {
            S9ImportResult hit;
            hit.ok = true;
            hit.cacheHit = true;
            hit.bundleDir = *existing;
            hit.manifestPath = *existing / "manifest.json";
            ExtractCacheKeyFromBundleDir(*existing, hit.cacheKey);
            return hit;
        }
        res.errorCode = "no_s9_source";
        return res;
    }

    if (recipe.frames.empty())
    {
        res.errorCode = "empty_recipe";
        return res;
    }

    const std::string hostScope = "s9_" + Sha256HexString(endpoint->BaseUrl()).substr(0, 16);
    const std::string base = endpoint->BaseUrl() + "/data/s9/Interface/GFx/";

    for (const auto& frame : recipe.frames)
    {
        if (!IsSafeSingleFileName(frame.ozgFile))
        {
            res.errorCode = "unsafe_ozg_name";
            return res;
        }
    }

    struct FetchedBlob
    {
        bool ok = false;
        std::string body;
    };
    std::vector<FetchedBlob> fetchedOzg(recipe.frames.size());

    // Fetch index 0 synchronously first so curl_global_init runs once before spawning worker threads.
    {
        const HttpFetchResult first = fetcher(base + recipe.frames[0].ozgFile, 10000);
        if (!first.ok)
        {
            if (auto hostExisting = FindActiveS9BundleDir(root, hostScope);
                hostExisting && BundleHasAllRecipeFrames(*hostExisting, recipe))
            {
                std::string key;
                if (ExtractCacheKeyFromBundleDir(*hostExisting, key))
                {
                    PublishGlobalS9Pointer(root, key);
                }
                S9ImportResult hit;
                hit.ok = true;
                hit.cacheHit = true;
                hit.cacheKey = key;
                hit.bundleDir = *hostExisting;
                hit.manifestPath = *hostExisting / "manifest.json";
                return hit;
            }
            res.errorCode = "host_ozg_fetch_failed:" + recipe.frames[0].ozgFile;
            return res;
        }
        fetchedOzg[0] = {true, first.body};
    }

    if (recipe.frames.size() > 1u)
    {
        const std::size_t ozgWorkers = (std::min<std::size_t>)(recipe.frames.size() - 1u, 6u);
        std::atomic<std::size_t> nextOzg{1u};
        std::vector<std::thread> workers;
        workers.reserve(ozgWorkers);
        for (std::size_t w = 0; w < ozgWorkers; ++w)
        {
            workers.emplace_back([&]() {
                while (true)
                {
                    const std::size_t idx = nextOzg.fetch_add(1u, std::memory_order_relaxed);
                    if (idx >= recipe.frames.size())
                    {
                        break;
                    }
                    const HttpFetchResult resp = fetcher(base + recipe.frames[idx].ozgFile, 10000);
                    fetchedOzg[idx].ok = resp.ok;
                    fetchedOzg[idx].body = resp.body;
                }
            });
        }
        for (auto& t : workers)
        {
            t.join();
        }
    }

    std::set<std::string> ozdFiles;
    for (std::size_t i = 0; i < recipe.frames.size(); ++i)
    {
        const auto& frame = recipe.frames[i];
        if (!fetchedOzg[i].ok || fetchedOzg[i].body.size() <= 34u ||
            fetchedOzg[i].body.size() > kMaxS9OzgFileBytes)
        {
            if (auto hostExisting = FindActiveS9BundleDir(root, hostScope);
                !fetchedOzg[i].ok && hostExisting && BundleHasAllRecipeFrames(*hostExisting, recipe))
            {
                std::string key;
                if (ExtractCacheKeyFromBundleDir(*hostExisting, key))
                {
                    PublishGlobalS9Pointer(root, key);
                }
                S9ImportResult hit;
                hit.ok = true;
                hit.cacheHit = true;
                hit.cacheKey = key;
                hit.bundleDir = *hostExisting;
                hit.manifestPath = *hostExisting / "manifest.json";
                return hit;
            }
            res.errorCode = "host_ozg_fetch_failed:" + frame.ozgFile;
            return res;
        }
        std::vector<std::uint8_t> decrypted(fetchedOzg[i].body.begin(), fetchedOzg[i].body.end());
        if (!Render::Models::BmdModulusCipher::DecryptRawInPlace(decrypted.data(), decrypted.size()) ||
            decrypted.size() <= 34u)
        {
            res.errorCode = "ozg_decrypt_failed";
            return res;
        }
        decrypted.erase(decrypted.begin(), decrypted.begin() + 34);
        const ParsedGfxLayout layout = ParseGfxLayout(decrypted);
        if (!layout.ok)
        {
            res.errorCode = layout.errorCode.empty() ? "gfx_parse_failed" : layout.errorCode;
            return res;
        }
        for (const auto& ext : layout.externalImages)
        {
            if (!IsSafeSingleFileName(ext.fileName))
            {
                res.errorCode = "unsafe_ozd_name";
                return res;
            }
            const std::string ozdName = ReplaceExtensionLower(ext.fileName, ".ozd");
            if (!IsSafeSingleFileName(ozdName))
            {
                res.errorCode = "unsafe_ozd_name";
                return res;
            }
            ozdFiles.insert(ozdName);
        }
    }

    if (recipe.frames.size() + ozdFiles.size() > kMaxS9OutputCount)
    {
        res.errorCode = "output_count_limit_exceeded";
        return res;
    }

    std::vector<std::string> ozdList(ozdFiles.begin(), ozdFiles.end());
    std::vector<FetchedBlob> fetchedOzd(ozdList.size());
    if (!ozdList.empty())
    {
        const std::size_t ozdWorkers = (std::min<std::size_t>)(ozdList.size(), 6u);
        std::atomic<std::size_t> nextOzd{0u};
        std::vector<std::thread> workers;
        workers.reserve(ozdWorkers);
        for (std::size_t w = 0; w < ozdWorkers; ++w)
        {
            workers.emplace_back([&]() {
                while (true)
                {
                    const std::size_t idx = nextOzd.fetch_add(1u, std::memory_order_relaxed);
                    if (idx >= ozdList.size())
                    {
                        break;
                    }
                    const HttpFetchResult resp = fetcher(base + ozdList[idx], 10000);
                    fetchedOzd[idx].ok = resp.ok;
                    fetchedOzd[idx].body = resp.body;
                }
            });
        }
        for (auto& t : workers)
        {
            t.join();
        }
    }

    for (std::size_t i = 0; i < ozdList.size(); ++i)
    {
        if (!fetchedOzd[i].ok || fetchedOzd[i].body.empty() || fetchedOzd[i].body.size() > kMaxS9OzdFileBytes)
        {
            res.errorCode = "host_ozd_fetch_failed:" + ozdList[i];
            return res;
        }
    }

    ScopedFileLock hostLock(root / "locks" / (hostScope + ".lock"));
    if (!hostLock.Acquire(std::chrono::milliseconds(15000)))
    {
        res.errorCode = "host_lock_timeout";
        return res;
    }

    const std::filesystem::path hostPackRoot = root / "host_pack" / hostScope;
    const std::filesystem::path stageGfx = hostPackRoot / "Interface" / "GFx";
    std::filesystem::remove_all(stageGfx, ec);
    std::filesystem::create_directories(stageGfx, ec);
    if (ec)
    {
        res.errorCode = "host_pack_mkdir_failed";
        return res;
    }

    for (std::size_t i = 0; i < recipe.frames.size(); ++i)
    {
        const auto safePath = ResolveSafeStagingFilePath(stageGfx, recipe.frames[i].ozgFile);
        if (!safePath || !WriteRawBytes(*safePath, fetchedOzg[i].body))
        {
            res.errorCode = safePath ? "host_ozg_write_failed" : "unsafe_ozg_name";
            return res;
        }
    }
    for (std::size_t i = 0; i < ozdList.size(); ++i)
    {
        const auto safePath = ResolveSafeStagingFilePath(stageGfx, ozdList[i]);
        if (!safePath || !WriteRawBytes(*safePath, fetchedOzd[i].body))
        {
            res.errorCode = safePath ? "host_ozd_write_failed" : "unsafe_ozd_name";
            return res;
        }
    }

    S9ImportOptions opts;
    opts.sourceRoot = hostPackRoot;
    opts.cacheRoot = root;
    opts.recipePath = recipePath;
    opts.realmId = hostScope;
    S9ImportResult imported = ImportS9InterfaceAssets(opts);
    if (imported.ok)
    {
        PublishGlobalS9Pointer(root, imported.cacheKey);
    }
    return imported;
}
} // namespace

S9ImportResult EnsureS9BundleFromLocalOrHostWithFetcher(
    const MetadataEndpoint* endpoint, const std::filesystem::path& localDataS9Dir,
    const std::filesystem::path& cacheRoot,
    const std::function<HttpFetchResult(const std::string&, long)>& fetcher,
    const std::filesystem::path& recipePath)
{
    const std::filesystem::path root = cacheRoot.empty() ? DefaultS9CacheRoot() : cacheRoot;
    S9ImportResult res;
    S9ImportRecipe recipe;
    if (recipePath.empty())
    {
        recipe = DefaultS9Recipe();
    }
    else
    {
        auto loaded = LoadS9Recipe(recipePath, &res.errorCode);
        if (!loaded)
        {
            return res;
        }
        recipe = std::move(*loaded);
    }

    const std::string hostTag = (endpoint != nullptr && endpoint->ok) ? endpoint->BaseUrl() : std::string{};
    const std::string slotKey =
        root.lexically_normal().generic_string() + "|" + hostTag + "|" + recipePath.lexically_normal().generic_string();
    std::shared_ptr<InFlightS9Import> ownSlot;
    while (true)
    {
        std::shared_ptr<InFlightS9Import> activeSlot;
        {
            std::lock_guard<std::mutex> lock(g_inFlightS9ImportsMutex);
            const auto it = g_inFlightS9Imports.find(slotKey);
            if (it != g_inFlightS9Imports.end())
            {
                activeSlot = it->second;
            }
            else
            {
                ownSlot = std::make_shared<InFlightS9Import>();
                g_inFlightS9Imports.emplace(slotKey, ownSlot);
                break;
            }
        }

        std::unique_lock<std::mutex> waitLock(activeSlot->mu);
        activeSlot->cv.wait(waitLock, [&]() { return activeSlot->done; });
        if (activeSlot->result.ok)
        {
            S9ImportResult reused = activeSlot->result;
            reused.cacheHit = true;
            return reused;
        }
        // Prior worker failed; retry under a fresh slot.
    }

    struct SlotGuard
    {
        const std::string& key;
        std::shared_ptr<InFlightS9Import>& slot;
        bool published = false;

        void Publish(const S9ImportResult& res)
        {
            if (published)
                return;
            {
                std::lock_guard<std::mutex> mapLock(g_inFlightS9ImportsMutex);
                g_inFlightS9Imports.erase(key);
            }
            {
                std::lock_guard<std::mutex> slotLock(slot->mu);
                slot->result = res;
                slot->done = true;
            }
            slot->cv.notify_all();
            published = true;
        }

        ~SlotGuard()
        {
            if (!published)
                Publish(S9ImportResult{});
        }
    } slotGuard{slotKey, ownSlot};

    const S9ImportResult finalResult =
        RunEnsureS9BundleUncached(endpoint, localDataS9Dir, root, recipe, recipePath, fetcher);
    slotGuard.Publish(finalResult);
    return finalResult;
}

S9ImportResult EnsureS9BundleFromLocalOrHost(const MetadataEndpoint* endpoint,
                                             const std::filesystem::path& localDataS9Dir,
                                             const std::filesystem::path& cacheRoot)
{
    const std::filesystem::path root = cacheRoot.empty() ? DefaultS9CacheRoot() : cacheRoot;
    const S9ImportRecipe recipe = DefaultS9Recipe();
    const std::string warmScope = (endpoint != nullptr && endpoint->ok)
        ? ("s9_" + Sha256HexString(endpoint->BaseUrl()).substr(0, 16))
        : std::string("s9");
    if (auto existing = FindActiveS9BundleDir(root, warmScope);
        existing && BundleHasAllRecipeFrames(*existing, recipe))
    {
        S9ImportResult hit;
        hit.ok = true;
        hit.cacheHit = true;
        hit.bundleDir = *existing;
        hit.manifestPath = *existing / "manifest.json";
        ExtractCacheKeyFromBundleDir(*existing, hit.cacheKey);
        return hit;
    }

    std::function<HttpFetchResult(const std::string&, long)> fetcher;
    if (endpoint != nullptr && endpoint->ok)
    {
        fetcher = MakeAssetFetcher(*endpoint, kMaxS9OzdFileBytes);
    }
    return EnsureS9BundleFromLocalOrHostWithFetcher(endpoint, localDataS9Dir, root, fetcher);
}
#endif
} // namespace GameLogic::SeasonNine
