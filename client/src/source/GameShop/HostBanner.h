#pragma once

#include "GameLogic/SeasonNine/RealmDiscovery.h"

#include <string>
#include <string_view>

namespace GameShop
{
// What a host's website said about its cash shop banner.
struct HostBannerAnswer
{
    enum class Kind
    {
        Failed,    // No usable answer.
        NoBanner,  // The host shows none of its own.
        Unchanged, // The image asked with `heldVersion` is still the current one; only the link may differ.
        NewImage,
    };

    Kind kind = Kind::Failed;
    std::string server;
    std::string version;
    std::string link; // A path of the host's website, or empty.
    std::string jpeg;
};

// Whether `bytes` are a JPEG as the server makes them: 152 x 62 and below 64 KB.
[[nodiscard]] bool IsHostBannerJpeg(std::string_view bytes);

// Asks `server` (MetadataEndpoint::BaseUrl()) for its banner, and for the image unless it is `heldVersion`. Blocks for
// the requests: HostBannerRequest runs it on its own thread.
[[nodiscard]] HostBannerAnswer FetchHostBanner(const std::string& server, const std::string& heldVersion,
                                               const GameLogic::SeasonNine::HttpGetFn& fetch);

// The host's banner the client holds. It belongs to one server: another server's is never shown.
class HostBanner
{
public:
    // The server the player is on. True when that dropped another server's banner.
    bool SetServer(const std::string& server);
    // True when the image changed: another one, or none any more.
    bool Apply(HostBannerAnswer answer);

    [[nodiscard]] const std::string& Version() const { return m_banner.version; }
    [[nodiscard]] const std::string& Link() const { return m_banner.link; }
    [[nodiscard]] const std::string& Jpeg() const { return m_banner.jpeg; }

private:
    bool Drop();

    HostBannerAnswer m_banner;
};
} // namespace GameShop
