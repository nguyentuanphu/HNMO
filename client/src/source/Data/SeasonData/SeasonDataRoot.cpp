#include "Data/SeasonData/SeasonDataRoot.h"
#include "Data/SeasonData/HnmoPak.h"

#include <algorithm>
#include <atomic>
#include <cstring>
#include <fstream>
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

constexpr std::string_view DefaultPakPublicKeyPem =
    "-----BEGIN PUBLIC KEY-----\n"
    "MCowBQYDK2VwAyEAu7y+sRIV51zCl+kWL0ffJhnJA+f6ixPmHUHQlFOvKCw=\n"
    "-----END PUBLIC KEY-----\n";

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

bool TryExtractPakKey(std::wstring_view path, bool& seasonNine, std::string& pakKey)
{
    std::string norm = HnmoPak::NormalizeKey(WideToUtf8(path));
    auto stripLeadingSlash = [](std::string_view sv) {
        while (!sv.empty() && sv.front() == '/')
        {
            sv.remove_prefix(1);
        }
        return sv;
    };

    std::string_view sv = stripLeadingSlash(norm);
    if (sv.rfind("data_s9/", 0) == 0)
    {
        seasonNine = true;
        pakKey = std::string("data/") + std::string(sv.substr(8));
        return true;
    }
    if (sv.rfind("data/", 0) == 0)
    {
        seasonNine = false;
        pakKey = std::string(sv);
        return true;
    }
    if (sv.rfind("shaders/", 0) == 0)
    {
        seasonNine = false;
        pakKey = std::string(sv);
        return true;
    }

    if (const auto pos = sv.rfind("/data_s9/"); pos != std::string_view::npos)
    {
        seasonNine = true;
        pakKey = std::string("data/") + std::string(sv.substr(pos + 9));
        return true;
    }
    if (const auto pos = sv.rfind("/data/"); pos != std::string_view::npos)
    {
        seasonNine = false;
        pakKey = std::string(sv.substr(pos + 1));
        return true;
    }
    if (const auto pos = sv.rfind("/shaders/"); pos != std::string_view::npos)
    {
        seasonNine = false;
        pakKey = std::string(sv.substr(pos + 1));
        return true;
    }

    return false;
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

bool InitializePak(std::string& errorOut, const std::filesystem::path& dataDir)
{
    const auto pakPath = dataDir / L"hnmo.pak";
    const auto manifestPath = dataDir / L"hnmo.pak.manifest.json";
    const auto sigPath = dataDir / L"hnmo.pak.manifest.json.sig";

    std::error_code ec;
    const bool hasPak = std::filesystem::exists(pakPath, ec);
    const bool hasManifest = std::filesystem::exists(manifestPath, ec);
    const bool hasSig = std::filesystem::exists(sigPath, ec);
    if (!hasPak && !hasManifest && !hasSig)
    {
        std::lock_guard<std::mutex> lock(s_pakMutex);
        s_pak.reset();
        return true;
    }

    auto opened = HnmoPak::Open(pakPath, manifestPath, sigPath, DefaultPakPublicKeyPem, errorOut);
    if (!opened)
    {
        std::lock_guard<std::mutex> lock(s_pakMutex);
        s_pak.reset();
        return false;
    }

    std::lock_guard<std::mutex> lock(s_pakMutex);
    s_pak = std::make_shared<HnmoPak>(std::move(*opened));
    return true;
}

void SetPakForTests(HnmoPak pak)
{
    std::lock_guard<std::mutex> lock(s_pakMutex);
    s_pak = std::make_shared<HnmoPak>(std::move(pak));
}

void ResetPakForTests()
{
    std::lock_guard<std::mutex> lock(s_pakMutex);
    s_pak.reset();
}

bool IsPakActive()
{
    return CurrentPak() != nullptr;
}

bool PakContains(std::wstring_view path)
{
    const auto pak = CurrentPak();
    if (!pak)
    {
        return false;
    }
    bool seasonNine = false;
    std::string key;
    if (!TryExtractPakKey(path, seasonNine, key))
    {
        return false;
    }
    return pak->Contains(seasonNine, key);
}

bool PakDirectoryExists(const std::filesystem::path& directory)
{
    const auto pak = CurrentPak();
    if (!pak)
    {
        return false;
    }
    bool seasonNine = false;
    std::string prefix;
    if (!TryExtractPakKey(directory.wstring(), seasonNine, prefix) || seasonNine)
    {
        return false;
    }
    return pak->DirectoryExists(prefix);
}

std::vector<std::string> ListPakFiles(const std::filesystem::path& directory, std::string_view extension)
{
    const auto pak = CurrentPak();
    if (!pak)
    {
        return {};
    }
    bool seasonNine = false;
    std::string prefix;
    if (!TryExtractPakKey(directory.wstring(), seasonNine, prefix) || seasonNine)
    {
        return {};
    }
    return pak->ListFilesInDirectory(prefix, extension);
}

std::vector<std::string> ListPakSubdirectories(const std::filesystem::path& directory)
{
    const auto pak = CurrentPak();
    if (!pak)
    {
        return {};
    }
    bool seasonNine = false;
    std::string prefix;
    if (!TryExtractPakKey(directory.wstring(), seasonNine, prefix) || seasonNine)
    {
        return {};
    }
    return pak->ListSubdirectories(prefix);
}

bool ReadPakOrDiskBytes(
    std::wstring_view path,
    std::vector<uint8_t>& outBytes,
    std::string* errorOut)
{
    if (const auto pak = CurrentPak())
    {
        bool seasonNine = false;
        std::string key;
        if (TryExtractPakKey(path, seasonNine, key) && pak->Contains(seasonNine, key))
        {
            std::string err;
            const bool ok = pak->ReadEntry(seasonNine, key, outBytes, err);
            if (!ok && errorOut)
            {
                *errorOut = std::move(err);
            }
            return ok;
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
    if (const auto pak = CurrentPak())
    {
        bool seasonNine = false;
        std::string key;
        if (TryExtractPakKey(path, seasonNine, key) && pak->Contains(seasonNine, key))
        {
            std::vector<uint8_t> bytes;
            std::string err;
            if (!pak->ReadEntry(seasonNine, key, bytes, err))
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
    }
#ifdef _WIN32
    return _wfopen(path, L"rb");
#else
    return std::fopen(MuResolvePath(WideToUtf8(path).c_str()).c_str(), "rb");
#endif
}

std::filesystem::path ResolveWorkingDirectory(const std::filesystem::path& baseDir)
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

    const auto hasPakAt = [](const std::filesystem::path& candidate) -> bool {
        if (candidate.empty())
        {
            return false;
        }
        std::error_code ec;
        const bool exists = std::filesystem::exists(candidate / DataFolder / L"hnmo.pak", ec);
        return !ec && exists;
    };

    if (hasPakAt(dir))
    {
        return dir;
    }

    if (EqualsIgnoreCase(dir.filename().wstring(), L"game") && dir.has_parent_path())
    {
        const std::filesystem::path parentDir = dir.parent_path();
        if (parentDir != dir && hasPakAt(parentDir))
        {
            return parentDir;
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
} // namespace Data::SeasonData
