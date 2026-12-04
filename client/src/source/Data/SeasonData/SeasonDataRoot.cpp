#include "Data/SeasonData/SeasonDataRoot.h"

#include <algorithm>
#include <atomic>
#include <system_error>
#include <utility>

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
} // namespace Data::SeasonData
