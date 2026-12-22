#include "GameShop/HostWebsite.h"

#include <algorithm>
#include <cstddef>

namespace
{
constexpr std::size_t kMaxPathLength = 512; // The server's limit for the banner's link.

// What the server's normalised links consist of. A browser reads a backslash as a slash and drops line breaks, so
// neither may reach it.
bool IsPlainUrlCharacter(char character)
{
    return character > ' ' && character < '\x7F' && character != '\\' && character != '"' && character != '<' &&
           character != '>';
}
} // namespace

bool GameShop::HostWebsite::IsOwnPath(std::string_view path)
{
    if (path.size() > kMaxPathLength || !path.starts_with('/') || path.starts_with("//"))
        return false;
    return std::all_of(path.begin(), path.end(), IsPlainUrlCharacter);
}

std::string GameShop::HostWebsite::PageUrl(std::string_view baseUrl, std::string_view path, std::string_view season)
{
    if (baseUrl.empty() || !IsOwnPath(path))
        return {};

    const std::string_view page = path.substr(0, path.find('#'));
    const std::string_view fragment = path.substr(page.size());
    std::string url(baseUrl);
    url += page;
    if (!season.empty())
    {
        url += page.find('?') == std::string_view::npos ? "?season=" : "&season=";
        url += season;
    }
    url += fragment;
    return url;
}
