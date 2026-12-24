#pragma once

#include <string>
#include <string_view>

namespace GameShop::HostWebsite
{
// Whether `path` is a page of the host's own website: "/page", never an address of another one.
[[nodiscard]] bool IsOwnPath(std::string_view path);

// The address of a page of the host's website, for the realm the player is in; empty when `path` isn't one of its own.
// `baseUrl` is MetadataEndpoint::BaseUrl(), `season` SeasonKeyForRealm().
[[nodiscard]] std::string PageUrl(std::string_view baseUrl, std::string_view path, std::string_view season);

// Where the coins button leads, as in the web client.
inline constexpr std::string_view kTopUpPath = "/topup.html";
} // namespace GameShop::HostWebsite
