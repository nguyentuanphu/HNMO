#include "GameLogic/SeasonNine/S9InterfaceImporter.h"

#include "GameLogic/SeasonNine/MetadataEndpoint.h"
#include "GameLogic/SeasonNine/RealmDiscovery.h"
#include "GameLogic/SeasonNine/S9DdsDecoder.h"
#include "GameLogic/SeasonNine/S9GfxParser.h"
#include "Render/Models/BmdModulusCipher.h"

#include "json.hpp"
#include <openssl/evp.h>

#include <algorithm>
#include <array>
#include <cctype>
#include <chrono>
#include <condition_variable>
#include <cstdlib>
#include <cstring>
#include <fcntl.h>
#include <fstream>
#include <map>
#include <mutex>
#include <set>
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
    std::filesystem::path gfxRoot = options.sourceRoot;
    if (!recipe.gfxSubdir.empty() && recipe.gfxSubdir != ".")
    {
        auto resolvedSubdir = ResolveContainedAssetPath(options.sourceRoot, recipe.gfxSubdir, &result.errorCode);
        if (!resolvedSubdir)
        {
            return result;
        }
        gfxRoot = *resolvedSubdir;
    }

    std::vector<DecodedOzgFrame> decodedFrames;
    decodedFrames.reserve(recipe.frames.size());
    std::map<std::string, OzdDependency> depByPngRel;

    for (const auto& frame : recipe.frames)
    {
        const auto resolvedOzg = ResolveContainedAssetPath(gfxRoot, frame.ozgFile, &result.errorCode);
        if (!resolvedOzg)
        {
            return result;
        }
        std::vector<std::uint8_t> ozgBytes;
        if (!ReadBoundedFile(*resolvedOzg, kMaxS9OzgFileBytes, ozgBytes, &result.errorCode))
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
            const auto resolvedOzd = ResolveContainedAssetPath(gfxRoot, ozdRel, &result.errorCode);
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
        if (!ReadBoundedFile(dep.resolvedPath, kMaxS9OzdFileBytes, dep.rawBytes, &result.errorCode))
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

    json texturesManifest = json::array();
    for (auto& [pngRel, dep] : depByPngRel)
    {
        if (!Render::Models::BmdModulusCipher::DecryptRawInPlace(dep.rawBytes.data(), dep.rawBytes.size()) ||
            dep.rawBytes.size() <= 34u)
        {
            cleanupStaging();
            result.errorCode = "ozd_decrypt_failed";
            return result;
        }
        dep.rawBytes.erase(dep.rawBytes.begin(), dep.rawBytes.begin() + 34);
        DecodedDdsImage decoded = DecodeDdsToRgba(dep.rawBytes);
        if (!decoded.ok)
        {
            cleanupStaging();
            result.errorCode = decoded.errorCode.empty() ? "dds_decode_failed" : decoded.errorCode;
            return result;
        }
        // The texture is the art rescaled to a power of two: scale it back to the GFx size.
        DecodedDdsImage cropped = ResampleRgbaImage(decoded, dep.gfxWidth, dep.gfxHeight);
        if (!cropped.ok)
        {
            cleanupStaging();
            result.errorCode = cropped.errorCode.empty() ? "dds_resample_failed" : cropped.errorCode;
            return result;
        }
        std::vector<std::uint8_t> pngBytes;
        if (!EncodeRgbaToPng(cropped.width, cropped.height, cropped.rgba, pngBytes))
        {
            cleanupStaging();
            result.errorCode = "png_encode_failed";
            return result;
        }
        const std::string relOut = "tex/" + pngRel;
        if (!WriteBinaryFile(stagingDir / relOut, pngBytes, &result.errorCode))
        {
            cleanupStaging();
            return result;
        }
        texturesManifest.push_back({{"key", pngRel},
                                    {"relativePath", relOut},
                                    {"width", cropped.width},
                                    {"height", cropped.height},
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

    WriteTextFile(activePointer, cacheKey, nullptr);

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

bool IsSafeSingleFileName(const std::string& name)
{
    return !name.empty() && name.find("..") == std::string::npos &&
           name.find('/') == std::string::npos && name.find('\\') == std::string::npos;
}

bool WriteRawBytes(const std::filesystem::path& targetPath, const std::string& bytes)
{
    std::error_code ec;
    std::filesystem::create_directories(targetPath.parent_path(), ec);
    if (ec)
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

namespace
{
struct InFlightS9Import
{
    std::mutex mu;
    std::condition_variable cv;
    bool done = false;
    S9ImportResult result;
};

std::mutex g_inFlightS9ImportsMutex;
std::unordered_map<std::string, std::shared_ptr<InFlightS9Import>> g_inFlightS9Imports;

S9ImportResult RunEnsureS9BundleUncached(const MetadataEndpoint* endpoint,
                                         const std::filesystem::path& localDataS9Dir,
                                         const std::filesystem::path& root,
                                         const S9ImportRecipe& recipe)
{
    std::error_code ec;
    if (!localDataS9Dir.empty() &&
        std::filesystem::is_directory(localDataS9Dir / "Interface" / "GFx", ec))
    {
        S9ImportOptions opts;
        opts.sourceRoot = localDataS9Dir;
        opts.cacheRoot = root;
        opts.realmId = "s9";
        auto localResult = ImportS9InterfaceAssets(opts);
        if (localResult.ok)
        {
            return localResult;
        }
    }

    S9ImportResult res;
    if (!endpoint || !endpoint->ok)
    {
        res.errorCode = "no_s9_source";
        return res;
    }

    const auto fetcher = MakeAssetFetcher(*endpoint, kMaxS9OzdFileBytes);
    const std::string base = endpoint->BaseUrl() + "/data/s9/Interface/GFx/";
    const std::filesystem::path stageGfx = root / "host_pack" / "Interface" / "GFx";

    std::set<std::string> ozdFiles;
    for (const auto& frame : recipe.frames)
    {
        if (!IsSafeSingleFileName(frame.ozgFile))
        {
            res.errorCode = "unsafe_ozg_name";
            return res;
        }
        const HttpFetchResult ozgResp = fetcher(base + frame.ozgFile, 10000);
        if (!ozgResp.ok || ozgResp.body.size() <= 34u || ozgResp.body.size() > kMaxS9OzgFileBytes)
        {
            res.errorCode = "host_ozg_fetch_failed:" + frame.ozgFile;
            return res;
        }
        if (!WriteRawBytes(stageGfx / frame.ozgFile, ozgResp.body))
        {
            res.errorCode = "host_ozg_write_failed";
            return res;
        }
        std::vector<std::uint8_t> decrypted(ozgResp.body.begin(), ozgResp.body.end());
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
            const std::string ozdName = ReplaceExtensionLower(ext.fileName, ".ozd");
            if (!IsSafeSingleFileName(ozdName))
            {
                res.errorCode = "unsafe_ozd_name";
                return res;
            }
            ozdFiles.insert(ozdName);
        }
    }

    for (const auto& ozdName : ozdFiles)
    {
        const HttpFetchResult ozdResp = fetcher(base + ozdName, 10000);
        if (!ozdResp.ok || ozdResp.body.empty() || ozdResp.body.size() > kMaxS9OzdFileBytes)
        {
            res.errorCode = "host_ozd_fetch_failed:" + ozdName;
            return res;
        }
        if (!WriteRawBytes(stageGfx / ozdName, ozdResp.body))
        {
            res.errorCode = "host_ozd_write_failed";
            return res;
        }
    }

    S9ImportOptions opts;
    opts.sourceRoot = root / "host_pack";
    opts.cacheRoot = root;
    opts.realmId = "s9";
    return ImportS9InterfaceAssets(opts);
}
} // namespace

#ifndef HNMO_S9_IMPORT_CLI
S9ImportResult EnsureS9BundleFromLocalOrHost(const MetadataEndpoint* endpoint,
                                             const std::filesystem::path& localDataS9Dir,
                                             const std::filesystem::path& cacheRoot)
{
    const std::filesystem::path root = cacheRoot.empty() ? DefaultS9CacheRoot() : cacheRoot;
    const S9ImportRecipe recipe = DefaultS9Recipe();
    if (auto existing = FindActiveS9BundleDir(root, "s9");
        existing && BundleHasAllRecipeFrames(*existing, recipe))
    {
        S9ImportResult hit;
        hit.ok = true;
        hit.cacheHit = true;
        hit.bundleDir = *existing;
        hit.manifestPath = *existing / "manifest.json";
        return hit;
    }

    const std::string slotKey = root.lexically_normal().generic_string();
    std::shared_ptr<InFlightS9Import> ownSlot;
    while (true)
    {
        std::shared_ptr<InFlightS9Import> activeSlot;
        {
            std::lock_guard<std::mutex> lock(g_inFlightS9ImportsMutex);
            if (auto existing = FindActiveS9BundleDir(root, "s9");
                existing && BundleHasAllRecipeFrames(*existing, recipe))
            {
                S9ImportResult hit;
                hit.ok = true;
                hit.cacheHit = true;
                hit.bundleDir = *existing;
                hit.manifestPath = *existing / "manifest.json";
                return hit;
            }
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

    S9ImportResult finalResult;
    struct PublishSlotOnExit
    {
        const std::string& key;
        std::shared_ptr<InFlightS9Import>& slot;
        S9ImportResult& res;
        ~PublishSlotOnExit()
        {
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
        }
    } publish{slotKey, ownSlot, finalResult};

    finalResult = RunEnsureS9BundleUncached(endpoint, localDataS9Dir, root, recipe);
    return finalResult;
}
#endif
} // namespace GameLogic::SeasonNine
