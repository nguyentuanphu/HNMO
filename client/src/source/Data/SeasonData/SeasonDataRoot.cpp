#include "Data/SeasonData/SeasonDataRoot.h"
#include "Data/SeasonData/HnmoPak.h"

#include <algorithm>
#include <atomic>
#include <cctype>
#include <cstring>
#include <fstream>
#include "json.hpp"
#include <map>
#include <system_error>
#include <utility>

#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <fcntl.h>
#include <io.h>
#include <windows.h>
#else
#include "Core/Platform/PathResolve.h"
#endif

namespace Data::SeasonData
{
namespace
{
constexpr std::wstring_view DataFolder = L"Data";
constexpr std::wstring_view SeasonNineFolder = L"Data_S9";

bool IsSeparator(wchar_t c)
{
    return c == L'\\' || c == L'/';
}

wchar_t ToLowerAscii(wchar_t c)
{
    return (c >= L'A' && c <= L'Z') ? static_cast<wchar_t>(c - L'A' + L'a') : c;
}

bool EqualsIgnoreCase(std::wstring_view text, std::wstring_view expected)
{
    return text.size() == expected.size() &&
           std::equal(text.begin(), text.end(), expected.begin(),
                      [](wchar_t a, wchar_t b) { return ToLowerAscii(a) == ToLowerAscii(b); });
}

bool StartsWithIgnoreCase(std::wstring_view text, std::wstring_view prefix)
{
    return text.size() >= prefix.size() && EqualsIgnoreCase(text.substr(0, prefix.size()), prefix);
}

// Splits off the first path component; `rest` keeps what follows its separator.
std::wstring_view TakeComponent(std::wstring_view& rest)
{
    const auto separator = std::find_if(rest.begin(), rest.end(), IsSeparator);
    const auto length = static_cast<std::size_t>(separator - rest.begin());
    const std::wstring_view component = rest.substr(0, length);
    rest = separator == rest.end() ? std::wstring_view{} : rest.substr(length + 1u);
    return component;
}

// The part of `path` below its leading folder named `folder`, or nothing.
std::optional<std::wstring_view> Below(std::wstring_view path, std::wstring_view folder)
{
    std::wstring_view rest = path;
    if (!EqualsIgnoreCase(TakeComponent(rest), folder) || rest.empty())
    {
        return std::nullopt;
    }
    return rest;
}

bool IsDigits(std::wstring_view text)
{
    return !text.empty() && std::all_of(text.begin(), text.end(), [](wchar_t c) { return c >= L'0' && c <= L'9'; });
}

std::wstring MakeKey(std::wstring_view path)
{
    std::wstring key(path);
    std::transform(key.begin(), key.end(), key.begin(),
                   [](wchar_t c) { return c == L'\\' ? L'/' : ToLowerAscii(c); });
    return key;
}

std::wstring WithBackslashes(std::wstring path)
{
    std::replace(path.begin(), path.end(), L'/', L'\\');
    return path;
}

std::atomic<Season> s_activeSeason{Season::SeasonSix};

std::mutex s_rootMutex;
std::shared_ptr<const SeasonRoot> s_root;

std::mutex s_pakMutex;
std::shared_ptr<const HnmoPak> s_pak;
std::vector<std::string> s_pakRoots;

#ifdef MU_USE_TEST_PAK_KEY
#include "hnmo_test_pak_key.h"
constexpr std::string_view DefaultPakPublicKeyPem = kMuTestPakPublicKeyPem;
#else
constexpr std::string_view DefaultPakPublicKeyPem =
    "-----BEGIN PUBLIC KEY-----\n"
    "MCowBQYDK2VwAyEAu7y+sRIV51zCl+kWL0ffJhnJA+f6ixPmHUHQlFOvKCw=\n"
    "-----END PUBLIC KEY-----\n";
#endif

struct PakSnapshot
{
    std::shared_ptr<const HnmoPak> pak;
    std::vector<std::string> roots;
};

PakSnapshot CurrentPakSnapshot()
{
    std::lock_guard<std::mutex> lock(s_pakMutex);
    return {s_pak, s_pakRoots};
}

std::shared_ptr<const HnmoPak> CurrentPak()
{
    std::lock_guard<std::mutex> lock(s_pakMutex);
    return s_pak;
}

std::string WideToUtf8(std::wstring_view text)
{
    const auto u8 = std::filesystem::path(text).u8string();
    return std::string(reinterpret_cast<const char*>(u8.data()), u8.size());
}

std::string NormalizeRootPrefix(const std::filesystem::path& rootDir)
{
    if (rootDir.empty())
    {
        return {};
    }
    std::string norm = HnmoPak::NormalizeKey(WideToUtf8(rootDir.wstring()));
    while (norm.size() > 1 && norm.back() == '/')
    {
        // Keep Windows drive roots (single ASCII letter followed by ":/") intact so root-level installs strip cleanly.
        if (norm.size() == 3 && std::isalpha(static_cast<unsigned char>(norm[0])) != 0 && norm[1] == ':')
        {
            break;
        }
        norm.pop_back();
    }
    return norm;
}

struct PakKeyCandidate
{
    bool seasonNine = false;
    std::string key;
};

bool HasTraversalSegment(std::string_view key)
{
    std::size_t pos = 0;
    while (pos <= key.size())
    {
        const std::size_t slash = key.find('/', pos);
        const std::size_t end = (slash == std::string_view::npos) ? key.size() : slash;
        if (key.substr(pos, end - pos) == "..")
        {
            return true;
        }
        if (slash == std::string_view::npos)
        {
            break;
        }
        pos = slash + 1;
    }
    return false;
}

bool IsAbsoluteNormalizedPath(std::string_view norm)
{
    if (!norm.empty() && norm.front() == '/')
    {
        return true;
    }
    return norm.size() >= 3 && std::isalpha(static_cast<unsigned char>(norm[0])) != 0 && norm[1] == ':' &&
           norm[2] == '/';
}

bool TryMatchLeadingTopLevel(std::string_view rel, bool& seasonNine, std::string& pakKey)
{
    if (rel == "data_s9")
    {
        seasonNine = true;
        pakKey = "data";
        return true;
    }
    if (rel.rfind("data_s9/", 0) == 0)
    {
        seasonNine = true;
        pakKey = std::string("data/") + std::string(rel.substr(8));
        return true;
    }
    if (rel == "data" || rel.rfind("data/", 0) == 0 || rel == "shaders" || rel.rfind("shaders/", 0) == 0 ||
        rel == "fonts" || rel.rfind("fonts/", 0) == 0)
    {
        seasonNine = false;
        pakKey = std::string(rel);
        return true;
    }
    return false;
}

std::vector<PakKeyCandidate> ExtractPakKeyCandidates(
    std::wstring_view path,
    const std::vector<std::string>& pakRoots)
{
    std::string norm = HnmoPak::NormalizeKey(WideToUtf8(path));
    // Strictly reject any ".." traversal segment anywhere in the input before stripping prefixes.
    if (HasTraversalSegment(norm))
    {
        return {};
    }
    while (!norm.empty() && norm.back() == '/')
    {
        norm.pop_back();
    }
    if (norm.empty())
    {
        return {};
    }

    // 1. Prefer the known client root recorded by InitializePak / SetPakRootForTests so ancestor
    //    folders named data/data_s9/shaders and nested data/fonts/... paths resolve unambiguously.
    if (!pakRoots.empty())
    {
        for (const std::string& root : pakRoots)
        {
            if (root.empty())
            {
                continue;
            }
            std::string_view rel;
            if (root.back() == '/')
            {
                if (norm.size() <= root.size() || norm.compare(0, root.size(), root) != 0)
                {
                    continue;
                }
                rel = std::string_view(norm).substr(root.size());
            }
            else if (norm.size() > root.size() && norm.compare(0, root.size(), root) == 0 && norm[root.size()] == '/')
            {
                rel = std::string_view(norm).substr(root.size() + 1);
            }
            else
            {
                continue;
            }

            bool seasonNine = false;
            std::string key;
            if (TryMatchLeadingTopLevel(rel, seasonNine, key))
            {
                return {{seasonNine, std::move(key)}};
            }
            return {};
        }
    }

    // 2. Relative path directly rooted at a valid top-level pak prefix.
    if (!IsAbsoluteNormalizedPath(norm))
    {
        bool seasonNine = false;
        std::string key;
        if (TryMatchLeadingTopLevel(norm, seasonNine, key))
        {
            return {{seasonNine, std::move(key)}};
        }
    }

    // When a client root is known, never guess a pak key from an unrelated absolute path outside it.
    if (!pakRoots.empty() && IsAbsoluteNormalizedPath(norm))
    {
        return {};
    }

    // 3. Fallback when no client root is registered (e.g. SetPakForTests without InitializePak):
    //    enumerate valid top-level pak prefixes at path-segment boundaries from left to right and
    //    let the caller pick the first candidate actually present in the pak.
    std::vector<PakKeyCandidate> candidates;
    std::size_t pos = 0;
    while (pos < norm.size())
    {
        while (pos < norm.size() && norm[pos] == '/')
        {
            ++pos;
        }
        if (pos >= norm.size())
        {
            break;
        }
        bool seasonNine = false;
        std::string key;
        if (TryMatchLeadingTopLevel(std::string_view(norm).substr(pos), seasonNine, key))
        {
            candidates.push_back({seasonNine, std::move(key)});
        }
        const std::size_t nextSlash = norm.find('/', pos);
        if (nextSlash == std::string_view::npos)
        {
            break;
        }
        pos = nextSlash + 1;
    }
    return candidates;
}

template <typename Predicate>
bool TryFindMatchingPakKey(
    std::wstring_view path,
    const std::vector<std::string>& pakRoots,
    Predicate&& predicate,
    bool& seasonNine,
    std::string& pakKey)
{
    for (PakKeyCandidate& candidate : ExtractPakKeyCandidates(path, pakRoots))
    {
        if (predicate(candidate.seasonNine, candidate.key))
        {
            seasonNine = candidate.seasonNine;
            pakKey = std::move(candidate.key);
            return true;
        }
    }
    return false;
}

// What stays loose beside the pak, as pak keys; a key ending in '/' is a folder. The same list with the reasons is
// LOOSE_FILES in web/tools/hnmo/pack-client-data.py (its test compares the two).
constexpr std::string_view LooseBesidePak[] = {
    "data/hnmo.pak",
    "data/hnmo-monster.pak",
    "data/hnmo-character.pak",
    "data/hnmo-map.pak",
    "data/hnmo-sound.pak",
    "data/hnmo-season9.pak",
    "data/hnmo.pak.manifest.json",
    "data/hnmo.pak.manifest.json.sig",
    "data/hnmo.client.integrity.json",
    "data/hnmo.client.integrity.json.sig",
    "data/macro.txt",
    "data/texturepacks/",
    "data/ingameshopscript/",
    "data/ingameshopbanner/",
};
constexpr std::string_view ThemesKey = "data/interface/rmlui/themes/";

bool StaysLooseBesidePak(const HnmoPak& pak, const PakKeyCandidate& candidate)
{
    if (candidate.seasonNine)
    {
        return false;
    }
    const std::string_view key = candidate.key;
    for (const std::string_view loose : LooseBesidePak)
    {
        if (loose.back() == '/' ? key.starts_with(loose) : key == loose)
        {
            return true;
        }
    }
    // A theme folder the release does not have is the player's own (docs/rmlui-ui-system/theming-and-modding.md).
    if (key.starts_with(ThemesKey))
    {
        const std::size_t end = key.find('/', ThemesKey.size());
        return end != std::string_view::npos && !pak.DirectoryExists(std::string(key.substr(0, end)), false);
    }
    return false;
}

bool IsRegularFile(const std::filesystem::path& path)
{
    std::error_code ec;
    return std::filesystem::is_regular_file(path, ec) && !ec;
}

bool HasAnyPakArtifact(const std::filesystem::path& dataDir)
{
    const auto isPresent = [&dataDir](std::string_view name)
    {
        std::error_code ec;
        const auto type = std::filesystem::symlink_status(dataDir / name, ec).type();
        return !ec && type != std::filesystem::file_type::not_found;
    };
    return std::any_of(HnmoPak::PackNames.begin(), HnmoPak::PackNames.end(), isPresent) ||
           isPresent(HnmoPak::ManifestName) || isPresent(HnmoPak::SignatureName);
}

// True when the folder below the client root holds a pack file (not a folder of that name).
bool HasPackFile(const std::filesystem::path& dataDir)
{
    const auto isFile = [&dataDir](std::string_view name) { return IsRegularFile(dataDir / name); };
    return std::any_of(HnmoPak::PackNames.begin(), HnmoPak::PackNames.end(), isFile);
}

bool HasLooseDevAssets(const std::filesystem::path& clientRoot)
{
    std::error_code ec;
    const std::filesystem::path dataDir = clientRoot / DataFolder;
    return (std::filesystem::is_directory(dataDir / L"Local", ec) && !ec) ||
           (std::filesystem::is_directory(dataDir / L"Interface", ec) && !ec);
}

std::filesystem::path NormalizeDirPath(const std::filesystem::path& baseDir)
{
    if (baseDir.empty())
    {
        return baseDir;
    }
    std::filesystem::path dir = baseDir.lexically_normal();
    while (!dir.has_filename() && dir.has_parent_path() && dir != dir.parent_path())
    {
        dir = dir.parent_path();
    }
    return dir;
}

std::shared_ptr<const SeasonRoot> CurrentRoot()
{
    std::lock_guard<std::mutex> lock(s_rootMutex);
    if (!s_root)
    {
        s_root = std::make_shared<SeasonRoot>(std::filesystem::path(SeasonNineFolder), std::wstring(SeasonNineFolder));
    }
    return s_root;
}
} // namespace

bool IsSeasonFolder(std::wstring_view folder)
{
    if (StartsWithIgnoreCase(folder, L"World"))
    {
        return IsDigits(folder.substr(5));
    }
    if (StartsWithIgnoreCase(folder, L"Object"))
    {
        return IsDigits(folder.substr(6));
    }
    return EqualsIgnoreCase(folder, L"Monster") || EqualsIgnoreCase(folder, L"NPC") || IsSharedFolder(folder);
}

bool IsSharedFolder(std::wstring_view folder)
{
    return EqualsIgnoreCase(folder, L"Item") || EqualsIgnoreCase(folder, L"Player") ||
           EqualsIgnoreCase(folder, L"Skill") || EqualsIgnoreCase(folder, L"Effect") ||
           EqualsIgnoreCase(folder, L"Sound") || EqualsIgnoreCase(folder, L"Music");
}

bool IsSharedPath(std::wstring_view dataPath)
{
    for (const std::wstring_view root : {DataFolder, SeasonNineFolder})
    {
        if (const std::optional<std::wstring_view> below = Below(dataPath, root))
        {
            std::wstring_view rest = *below;
            return IsSharedFolder(TakeComponent(rest)) && !rest.empty();
        }
    }
    return false;
}

SeasonRoot::SeasonRoot(std::filesystem::path folder, std::wstring prefix)
    : m_folder(std::move(folder)), m_prefix(std::move(prefix))
{
}

void SeasonRoot::List() const
{
    std::error_code error;
    const auto options = std::filesystem::directory_options::skip_permission_denied;
    for (std::filesystem::directory_iterator top(m_folder, options, error), end; !error && top != end;
         top.increment(error))
    {
        std::error_code typeError;
        if (!top->is_directory(typeError) || !IsSeasonFolder(top->path().filename().wstring()))
        {
            continue;
        }
        std::error_code walkError;
        for (std::filesystem::recursive_directory_iterator it(top->path(), options, walkError), last;
             !walkError && it != last; it.increment(walkError))
        {
            std::error_code fileError;
            if (!it->is_regular_file(fileError))
            {
                continue;
            }
            const std::wstring relative = it->path().lexically_relative(m_folder).generic_wstring();
            m_files.emplace(MakeKey(relative), WithBackslashes(relative));
        }
    }
}

std::optional<std::wstring> SeasonRoot::Find(std::wstring_view dataPath) const
{
    const std::optional<std::wstring_view> inData = Below(dataPath, DataFolder);
    if (!inData)
    {
        return std::nullopt;
    }
    std::wstring_view rest = *inData;
    if (!IsSeasonFolder(TakeComponent(rest)) || rest.empty())
    {
        return std::nullopt;
    }

    if (const auto pak = CurrentPak())
    {
        const std::string key = "data/" + HnmoPak::NormalizeKey(WideToUtf8(*inData));
        if (pak->HasLayer1(key))
        {
            return m_prefix + L'\\' + WithBackslashes(std::wstring(*inData));
        }
        return std::nullopt;
    }

    std::call_once(m_listed, [this] { List(); });
    const auto found = m_files.find(MakeKey(*inData));
    if (found == m_files.end())
    {
        return std::nullopt;
    }
    return m_prefix + L'\\' + found->second;
}

std::size_t SeasonRoot::Count() const
{
    if (const auto pak = CurrentPak())
    {
        return pak->EntryCount();
    }
    std::call_once(m_listed, [this] { List(); });
    return m_files.size();
}

void SetActiveSeason(Season season)
{
    s_activeSeason.store(season);
}

Season ActiveSeason()
{
    return s_activeSeason.load();
}

std::wstring Resolve(std::wstring_view dataPath)
{
    if (ActiveSeason() != Season::SeasonNine)
    {
        return std::wstring(dataPath);
    }
    std::optional<std::wstring> found = CurrentRoot()->Find(dataPath);
    return found ? std::move(*found) : std::wstring(dataPath);
}

std::wstring ResolveNamed(std::wstring_view name, std::wstring_view file)
{
    if (ActiveSeason() != Season::SeasonNine)
    {
        return std::wstring(name);
    }
    const std::optional<std::wstring_view> nameInData = Below(name, DataFolder);
    if (!nameInData || !CurrentRoot()->Find(file))
    {
        return std::wstring(name);
    }
    return std::wstring(SeasonNineFolder) + L'\\' + std::wstring(*nameInData);
}

bool HasSeasonCopy(std::wstring_view dataPath)
{
    return CurrentRoot()->Find(dataPath).has_value();
}

std::wstring ToDataPath(std::wstring_view path)
{
    if (const std::optional<std::wstring_view> below = Below(path, SeasonNineFolder))
    {
        return std::wstring(DataFolder) + L'\\' + std::wstring(*below);
    }
    return std::wstring(path);
}

bool IsSeasonPath(std::wstring_view path)
{
    return Below(path, SeasonNineFolder).has_value();
}

void SetSeasonRootFolder(const std::filesystem::path& folder)
{
    std::lock_guard<std::mutex> lock(s_rootMutex);
    s_root = std::make_shared<SeasonRoot>(folder, std::wstring(SeasonNineFolder));
}

std::size_t SeasonRootFileCount()
{
    return CurrentRoot()->Count();
}

bool InitializePak(
    std::string& errorOut,
    const std::filesystem::path& dataDir,
    bool requirePak,
    std::string_view publicKeyPem)
{
    {
        // Nothing stays active from an earlier call unless this one succeeds.
        std::lock_guard<std::mutex> lock(s_pakMutex);
        s_pak.reset();
        s_pakRoots.clear();
    }

    if (!HasAnyPakArtifact(dataDir))
    {
        if (requirePak)
        {
            errorOut = "Data files missing (the data packs in Data are required). Please run Repair files in HNMO Launcher.";
            return false;
        }
        return true;
    }

    auto opened = HnmoPak::Open(dataDir, publicKeyPem, errorOut);
    if (!opened)
    {
        return false;
    }

    std::error_code absEc;
    const auto lexAbsData = std::filesystem::absolute(dataDir, absEc);
    const auto lexRoot = !absEc && NormalizeDirPath(lexAbsData).has_parent_path()
        ? NormalizeDirPath(lexAbsData).parent_path()
        : (NormalizeDirPath(dataDir).has_parent_path() ? NormalizeDirPath(dataDir).parent_path()
                                                       : std::filesystem::current_path());

    std::error_code parentEc;
    const auto absData = std::filesystem::weakly_canonical(dataDir, parentEc);
    const auto rootDir = !parentEc && absData.has_parent_path() ? absData.parent_path() : lexRoot;

    // Every pack is hashed once as a whole: with all other files of the installation when its signed list is there
    // (always in a release), else against the manifest of the packs.
    std::error_code ec;
    if (std::filesystem::exists(dataDir / L"hnmo.client.integrity.json", ec) ||
        std::filesystem::exists(dataDir / L"hnmo.client.integrity.json.sig", ec))
    {
        if (!VerifyClientIntegrity(errorOut, rootDir, publicKeyPem, &*opened))
        {
            return false;
        }
    }
    else
    {
        std::vector<std::filesystem::path> paths;
        for (const PackFile& file : opened->Packs())
        {
            paths.push_back(dataDir / file.name);
        }
        const std::vector<std::string> hashes = HnmoPak::ComputeFileSha256Hex(paths);
        for (std::size_t i = 0; i < paths.size(); ++i)
        {
            if (hashes[i] != opened->Packs()[i].sha256)
            {
                errorOut = "Data files failed verification (" + opened->Packs()[i].name +
                           ": content changed). Please run Repair files in HNMO Launcher.";
                return false;
            }
        }
    }

    std::vector<std::string> pakRoots;
    if (std::string canonicalPrefix = NormalizeRootPrefix(rootDir); !canonicalPrefix.empty())
    {
        pakRoots.push_back(std::move(canonicalPrefix));
    }
    if (std::string lexPrefix = NormalizeRootPrefix(lexRoot);
        !lexPrefix.empty() && std::find(pakRoots.begin(), pakRoots.end(), lexPrefix) == pakRoots.end())
    {
        pakRoots.push_back(std::move(lexPrefix));
    }

    std::lock_guard<std::mutex> lock(s_pakMutex);
    s_pak = std::make_shared<HnmoPak>(std::move(*opened));
    s_pakRoots = std::move(pakRoots);
    return true;
}

void SetPakForTests(HnmoPak pak)
{
    std::lock_guard<std::mutex> lock(s_pakMutex);
    s_pak = std::make_shared<HnmoPak>(std::move(pak));
    s_pakRoots.clear();
}

void SetPakRootForTests(const std::filesystem::path& clientRoot)
{
    std::lock_guard<std::mutex> lock(s_pakMutex);
    s_pakRoots.clear();
    if (std::string prefix = NormalizeRootPrefix(clientRoot); !prefix.empty())
    {
        s_pakRoots.push_back(std::move(prefix));
    }
}

void ResetPakForTests()
{
    std::lock_guard<std::mutex> lock(s_pakMutex);
    s_pak.reset();
    s_pakRoots.clear();
}

bool IsPakActive()
{
    return CurrentPak() != nullptr;
}

bool PakContains(std::wstring_view path)
{
    const auto snapshot = CurrentPakSnapshot();
    if (!snapshot.pak)
    {
        return false;
    }
    bool seasonNine = false;
    std::string key;
    return TryFindMatchingPakKey(
        path,
        snapshot.roots,
        [&](bool s9, std::string_view candidateKey) { return snapshot.pak->Contains(s9, candidateKey); },
        seasonNine,
        key);
}

bool PakDirectoryExists(const std::filesystem::path& directory)
{
    const auto snapshot = CurrentPakSnapshot();
    if (!snapshot.pak)
    {
        return false;
    }
    bool seasonNine = false;
    std::string prefix;
    return TryFindMatchingPakKey(
        directory.wstring(),
        snapshot.roots,
        [&](bool s9, std::string_view candidateKey) { return snapshot.pak->DirectoryExists(candidateKey, s9); },
        seasonNine,
        prefix);
}

std::vector<std::string> ListPakFiles(const std::filesystem::path& directory, std::string_view extension)
{
    const auto snapshot = CurrentPakSnapshot();
    if (!snapshot.pak)
    {
        return {};
    }
    bool seasonNine = false;
    std::string prefix;
    if (!TryFindMatchingPakKey(
            directory.wstring(),
            snapshot.roots,
            [&](bool s9, std::string_view candidateKey) { return snapshot.pak->DirectoryExists(candidateKey, s9); },
            seasonNine,
            prefix))
    {
        return {};
    }
    return snapshot.pak->ListFilesInDirectory(prefix, extension, seasonNine);
}

std::vector<std::string> ListPakSubdirectories(const std::filesystem::path& directory)
{
    const auto snapshot = CurrentPakSnapshot();
    if (!snapshot.pak)
    {
        return {};
    }
    bool seasonNine = false;
    std::string prefix;
    if (!TryFindMatchingPakKey(
            directory.wstring(),
            snapshot.roots,
            [&](bool s9, std::string_view candidateKey) { return snapshot.pak->DirectoryExists(candidateKey, s9); },
            seasonNine,
            prefix))
    {
        return {};
    }
    return snapshot.pak->ListSubdirectories(prefix, seasonNine);
}

bool IsHiddenByPak(std::wstring_view path)
{
    const auto snapshot = CurrentPakSnapshot();
    // Without a known client folder (tests that only set a pak) nothing tells an installed file from another one.
    if (!snapshot.pak || snapshot.roots.empty() || PakContains(path))
    {
        return false;
    }
    // "Data\\Item\\..\\x" names a file below Data as well.
    std::wstring slashes(path);
    std::replace(slashes.begin(), slashes.end(), L'\\', L'/');
    const std::vector<PakKeyCandidate> candidates =
        ExtractPakKeyCandidates(std::filesystem::path(slashes).lexically_normal().wstring(), snapshot.roots);
    return !candidates.empty() &&
           std::none_of(candidates.begin(), candidates.end(), [&snapshot](const PakKeyCandidate& candidate)
                        { return StaysLooseBesidePak(*snapshot.pak, candidate); });
}

bool ReadPakOrDiskBytes(
    std::wstring_view path,
    std::vector<uint8_t>& outBytes,
    std::string* errorOut)
{
    if (const auto snapshot = CurrentPakSnapshot(); snapshot.pak)
    {
        bool seasonNine = false;
        std::string key;
        if (TryFindMatchingPakKey(
                path,
                snapshot.roots,
                [&](bool s9, std::string_view candidateKey) { return snapshot.pak->Contains(s9, candidateKey); },
                seasonNine,
                key))
        {
            std::string err;
            const bool ok = snapshot.pak->ReadEntry(seasonNine, key, outBytes, err);
            if (!ok && errorOut)
            {
                *errorOut = std::move(err);
            }
            return ok;
        }
        if (IsHiddenByPak(path))
        {
            if (errorOut)
            {
                *errorOut = "File not found.";
            }
            return false;
        }
    }

#ifdef _WIN32
    std::ifstream file(std::filesystem::path(path), std::ios::binary | std::ios::ate);
#else
    std::ifstream file(std::filesystem::path(MuResolvePath(WideToUtf8(path).c_str())), std::ios::binary | std::ios::ate);
#endif
    if (!file.is_open())
    {
        if (errorOut)
        {
            *errorOut = "File not found.";
        }
        return false;
    }
    const auto size = file.tellg();
    if (size < 0)
    {
        if (errorOut)
        {
            *errorOut = "Failed to determine file size.";
        }
        return false;
    }
    outBytes.resize(static_cast<std::size_t>(size));
    file.seekg(0, std::ios::beg);
    if (size > 0 && !file.read(reinterpret_cast<char*>(outBytes.data()), size))
    {
        outBytes.clear();
        if (errorOut)
        {
            *errorOut = "Failed to read file.";
        }
        return false;
    }
    return true;
}

FILE* OpenReadPakOrDisk(const wchar_t* path)
{
    if (!path || !*path)
    {
        return nullptr;
    }
    if (const auto snapshot = CurrentPakSnapshot(); snapshot.pak)
    {
        bool seasonNine = false;
        std::string key;
        if (TryFindMatchingPakKey(
                path,
                snapshot.roots,
                [&](bool s9, std::string_view candidateKey) { return snapshot.pak->Contains(s9, candidateKey); },
                seasonNine,
                key))
        {
            std::vector<uint8_t> bytes;
            std::string err;
            if (!snapshot.pak->ReadEntry(seasonNine, key, bytes, err))
            {
                return nullptr;
            }
#ifdef _WIN32
            wchar_t tempDir[MAX_PATH]{};
            wchar_t tempFile[MAX_PATH]{};
            const DWORD dirLen = GetTempPathW(MAX_PATH, tempDir);
            if (dirLen == 0 || dirLen >= MAX_PATH || GetTempFileNameW(tempDir, L"hnm", 0, tempFile) == 0)
            {
                return nullptr;
            }
            HANDLE handle = CreateFileW(
                tempFile,
                GENERIC_READ | GENERIC_WRITE,
                0,
                nullptr,
                CREATE_ALWAYS,
                FILE_ATTRIBUTE_TEMPORARY | FILE_FLAG_DELETE_ON_CLOSE,
                nullptr);
            if (handle == INVALID_HANDLE_VALUE)
            {
                DeleteFileW(tempFile);
                return nullptr;
            }
            std::size_t offset = 0;
            while (offset < bytes.size())
            {
                const DWORD chunk = static_cast<DWORD>(std::min<std::size_t>(bytes.size() - offset, 1u << 20));
                DWORD written = 0;
                if (!WriteFile(handle, bytes.data() + offset, chunk, &written, nullptr) || written == 0)
                {
                    CloseHandle(handle);
                    return nullptr;
                }
                offset += written;
            }
            if (SetFilePointer(handle, 0, nullptr, FILE_BEGIN) == INVALID_SET_FILE_POINTER)
            {
                CloseHandle(handle);
                return nullptr;
            }
            const int fd = _open_osfhandle(reinterpret_cast<intptr_t>(handle), _O_RDONLY | _O_BINARY);
            if (fd == -1)
            {
                CloseHandle(handle);
                return nullptr;
            }
            FILE* fp = _fdopen(fd, "rb");
            if (!fp)
            {
                _close(fd);
                return nullptr;
            }
            return fp;
#else
            FILE* fp = std::tmpfile();
            if (!fp)
            {
                return nullptr;
            }
            if (!bytes.empty() && std::fwrite(bytes.data(), 1, bytes.size(), fp) != bytes.size())
            {
                std::fclose(fp);
                return nullptr;
            }
            std::rewind(fp);
            return fp;
#endif
        }
        if (IsHiddenByPak(path))
        {
            return nullptr;
        }
    }
#ifdef _WIN32
    return _wfopen(path, L"rb");
#else
    return std::fopen(MuResolvePath(WideToUtf8(path).c_str()).c_str(), "rb");
#endif
}

std::filesystem::path ResolveWorkingDirectory(const std::filesystem::path& baseDir)
{
    const std::filesystem::path dir = NormalizeDirPath(baseDir);
    if (dir.empty())
    {
        return dir;
    }

    const auto hasPakAt = [](const std::filesystem::path& candidate) -> bool {
        return !candidate.empty() && HasPackFile(candidate / DataFolder);
    };

    if (hasPakAt(dir))
    {
        return dir;
    }

    if (EqualsIgnoreCase(dir.filename().wstring(), L"game") && dir.has_parent_path())
    {
        const std::filesystem::path parentDir = dir.parent_path();
        if (parentDir != dir)
        {
            if (!HasLooseDevAssets(dir))
            {
                const std::filesystem::path parentData = parentDir / DataFolder;
                if (HasAnyPakArtifact(parentData) || IsRegularFile(parentDir / L"HNMO.exe"))
                {
                    return parentDir;
                }
            }
        }
    }

    const std::wstring dirName = dir.filename().wstring();
    if ((EqualsIgnoreCase(dirName, L"macos") || EqualsIgnoreCase(dirName, L"resources")) && dir.has_parent_path())
    {
        const std::filesystem::path contentsDir = dir.parent_path();
        if (EqualsIgnoreCase(contentsDir.filename().wstring(), L"contents"))
        {
            if (EqualsIgnoreCase(dirName, L"macos"))
            {
                const std::filesystem::path resourcesDir = contentsDir / L"Resources";
                if (hasPakAt(resourcesDir))
                {
                    return resourcesDir;
                }
            }

            if (contentsDir.has_parent_path())
            {
                const std::filesystem::path bundleDir = contentsDir.parent_path();
                if (bundleDir.has_parent_path())
                {
                    const std::filesystem::path enclosingDir = bundleDir.parent_path();
                    if (enclosingDir != bundleDir && hasPakAt(enclosingDir))
                    {
                        return enclosingDir;
                    }
                }
            }
        }
    }

    return dir;
}

std::string_view DefaultPublicKeyPem()
{
    return DefaultPakPublicKeyPem;
}

bool VerifyClientIntegrity(
    std::string& errorOut,
    const std::filesystem::path& rootDir,
    std::string_view publicKeyPem,
    const HnmoPak* pak)
{
    std::error_code ec;
    const auto effectiveRoot = rootDir.empty() ? std::filesystem::current_path(ec) : rootDir;
    const auto dataDir = effectiveRoot / DataFolder;
    const auto manifestPath = dataDir / L"hnmo.client.integrity.json";
    const auto sigPath = dataDir / L"hnmo.client.integrity.json.sig";

    auto readFileBytes = [](const std::filesystem::path& p, std::vector<uint8_t>& out) -> bool
    {
        std::ifstream in(p, std::ios::binary | std::ios::ate);
        if (!in)
        {
            return false;
        }
        const auto sz = in.tellg();
        if (sz < 0)
        {
            return false;
        }
        out.resize(static_cast<std::size_t>(sz));
        in.seekg(0, std::ios::beg);
        return sz == 0 || static_cast<bool>(in.read(reinterpret_cast<char*>(out.data()), sz));
    };

    std::vector<uint8_t> manifestBytes;
    if (!readFileBytes(manifestPath, manifestBytes) || manifestBytes.empty())
    {
        errorOut = "Client integrity check failed (missing Data/hnmo.client.integrity.json). Please run Repair files in HNMO Launcher.";
        return false;
    }

    std::vector<uint8_t> sigBytes;
    if (!readFileBytes(sigPath, sigBytes) || sigBytes.empty())
    {
        errorOut = "Client integrity check failed (missing Data/hnmo.client.integrity.json.sig). Please run Repair files in HNMO Launcher.";
        return false;
    }

    constexpr std::string_view ClientIntegrityDomain = "HNMO-CLIENT-INTEGRITY-V1\n";
    if (!HnmoPak::VerifySignedManifest(ClientIntegrityDomain, manifestBytes, sigBytes, publicKeyPem, errorOut, "Client integrity"))
    {
        return false;
    }

    nlohmann::json doc;
    try
    {
        doc = nlohmann::json::parse(manifestBytes.begin(), manifestBytes.end());
        if (!doc.is_object()
            || doc.value("schemaVersion", 0) != 1
            || doc.value("artifactType", std::string{}) != "hnmo-desktop-client-integrity"
            || !doc.contains("files")
            || !doc["files"].is_array()
            || doc["files"].empty())
        {
            errorOut = "Client integrity manifest format is invalid. Please run Repair files in HNMO Launcher.";
            return false;
        }
    }
    catch (...)
    {
        errorOut = "Client integrity manifest JSON could not be parsed. Please run Repair files in HNMO Launcher.";
        return false;
    }

    auto isSafeRel = [](const std::string& rel) -> bool
    {
        if (rel.empty() || rel.front() == '/' || rel.find('\\') != std::string::npos || rel.find(':') != std::string::npos)
        {
            return false;
        }
        std::size_t pos = 0;
        while (pos <= rel.size())
        {
            auto next = rel.find('/', pos);
            auto seg = (next == std::string::npos) ? rel.substr(pos) : rel.substr(pos, next - pos);
            if (seg.empty() || seg == "." || seg == "..")
            {
                return false;
            }
            if (next == std::string::npos)
            {
                break;
            }
            pos = next + 1;
        }
        return true;
    };

    auto toLower = [](std::string s)
    {
        for (char& c : s)
        {
            c = static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
        }
        return s;
    };

    struct ListedFile
    {
        std::string rel;
        std::string sha256;
    };
    std::vector<ListedFile> listed;
    std::vector<std::filesystem::path> listedPaths;
    std::map<std::string, std::string> shaByLowerPath;
    for (const auto& entry : doc["files"])
    {
        if (!entry.is_object() || !entry.contains("path") || !entry.contains("sha256")
            || !entry["path"].is_string() || !entry["sha256"].is_string())
        {
            errorOut = "Malformed entry in client integrity manifest.";
            return false;
        }

        const std::string rel = entry["path"].get<std::string>();
        const std::string expectedSha = toLower(entry["sha256"].get<std::string>());
        if (!isSafeRel(rel) || expectedSha.size() != 64)
        {
            errorOut = "Invalid path or hash in client integrity manifest.";
            return false;
        }

        if (!shaByLowerPath.emplace(toLower(rel), expectedSha).second)
        {
            errorOut = "Duplicate path in client integrity manifest.";
            return false;
        }

        std::filesystem::path relFs;
        std::size_t pos = 0;
        while (pos < rel.size())
        {
            auto next = rel.find('/', pos);
            auto seg = (next == std::string::npos) ? rel.substr(pos) : rel.substr(pos, next - pos);
            relFs /= seg;
            if (next == std::string::npos)
            {
                break;
            }
            pos = next + 1;
        }

        listed.push_back({rel, expectedSha});
        listedPaths.push_back(effectiveRoot / relFs);
    }

    // The files each platform's package must list. On macOS the root is HNMO.app/Contents/Resources: the game is a bundle
    // inside it, and the launcher (HNMO.app/Contents/MacOS/HNMO) lies outside the root. Same lists as CLIENT_LAYOUTS in
    // client/web/tools/package-signing.py.
#ifdef __APPLE__
    std::vector<std::string> required = {"hnmo-game.app/contents/macos/main"};
#else
    std::vector<std::string> required = {"hnmo.exe", "game/hnmo-game.exe"};
#endif
    for (const std::string_view name : HnmoPak::PackNames)
    {
        required.push_back("data/" + std::string(name));
    }
    required.push_back("data/" + std::string(HnmoPak::ManifestName));
    required.push_back("data/" + std::string(HnmoPak::SignatureName));
    for (const std::string& req : required)
    {
        if (shaByLowerPath.count(req) == 0)
        {
            errorOut = "Client integrity manifest missing required entry: " + req +
                       ". Please run Repair files in HNMO Launcher.";
            return false;
        }
    }
    if (pak)
    {
        for (const PackFile& file : pak->Packs())
        {
            if (shaByLowerPath["data/" + file.name] != file.sha256)
            {
                errorOut = "Data files failed verification (" + file.name +
                           ": pack of another release). Please run Repair files in HNMO Launcher.";
                return false;
            }
        }
    }

    const std::vector<std::string> actual = HnmoPak::ComputeFileSha256Hex(listedPaths);
    for (std::size_t i = 0; i < listed.size(); ++i)
    {
        if (actual[i] != listed[i].sha256)
        {
            errorOut = "Client file failed integrity verification (" + listed[i].rel +
                       "). Please run Repair files in HNMO Launcher.";
            return false;
        }
    }

    return true;
}

bool VerifyPreConnectCreditState(
    std::string& errorOut,
    const std::filesystem::path& rootDir,
    std::string_view publicKeyPem)
{
    std::error_code ec;
    const auto effectiveRoot = rootDir.empty() ? std::filesystem::current_path(ec) : rootDir;
    const auto dataDir = effectiveRoot / DataFolder;
    const bool hasDetached = std::filesystem::exists(dataDir / L"hnmo.client.integrity.json", ec)
        || std::filesystem::exists(dataDir / L"hnmo.client.integrity.json.sig", ec)
        || std::filesystem::exists(dataDir / L"hnmo.pak.manifest.json.sig", ec);

    const auto pak = CurrentPak();
    if (!pak && !hasDetached)
    {
        return true;
    }

    if (!VerifyClientIntegrity(errorOut, effectiveRoot, publicKeyPem, pak.get()))
    {
        return false;
    }

    if (pak)
    {
        static constexpr std::pair<std::string_view, std::string_view> RequiredPakEntries[] = {
            {"data/interface/rmlui/login.rml", "developer_credit"},
            {"data/interface/rmlui/server_select.rml", "developer_credit"},
            {"data/interface/rmlui/credit_win.rml", ""},
            {"data/interface/rmlui/themes/modern/credit_win.rcss", ""},
            {"data/interface/rmlui/themes/legacy/credit_win.rcss", ""},
            {"data/interface/rmlui/themes/classic/login.rml", "developer_credit"},
            {"data/interface/rmlui/themes/classic/server_select.rcss", "#developer_credit"},
            {"data/interface/rmlui/themes/s9/theme.ini", ""},
            {"data/interface/rmlui/themes/s9/tokens.ini", ""},
        };
        std::vector<uint8_t> entryBytes;
        for (const auto& [entryPath, requiredToken] : RequiredPakEntries)
        {
            if (!pak->Contains(false, entryPath) || !pak->ReadEntry(false, entryPath, entryBytes, errorOut) || entryBytes.empty())
            {
                errorOut = "Required client credit/theme resource missing or tampered (" + std::string(entryPath) + "). Please run Repair files in HNMO Launcher.";
                return false;
            }
            if (!requiredToken.empty())
            {
                const std::string_view text(reinterpret_cast<const char*>(entryBytes.data()), entryBytes.size());
                if (text.find(requiredToken) == std::string_view::npos)
                {
                    errorOut = "Required developer credit marker missing in " + std::string(entryPath) + ". Please run Repair files in HNMO Launcher.";
                    return false;
                }
            }
        }
    }

    return true;
}

bool HasShippedVersionMarker(const std::filesystem::path& clientRoot)
{
    return IsRegularFile(clientRoot / L"client-version.txt") ||
           IsRegularFile(clientRoot / L"release-version.txt");
}

bool DetectPackagedClientLayout(const std::filesystem::path& baseDir)
{
    const std::filesystem::path normalizedBase = NormalizeDirPath(baseDir);
    if (normalizedBase.empty())
    {
        return false;
    }
    const std::filesystem::path resolved = ResolveWorkingDirectory(normalizedBase);
    if (HasAnyPakArtifact(resolved / DataFolder))
    {
        return true;
    }
    if (IsRegularFile(resolved / L"HNMO.exe") || HasShippedVersionMarker(resolved))
    {
        return true;
    }
    if (EqualsIgnoreCase(normalizedBase.filename().wstring(), L"game"))
    {
        if (!HasLooseDevAssets(normalizedBase) && !HasLooseDevAssets(resolved))
        {
            return true;
        }
        if (normalizedBase.has_parent_path() && HasShippedVersionMarker(normalizedBase.parent_path()))
        {
            return true;
        }
    }
    return false;
}
} // namespace Data::SeasonData
