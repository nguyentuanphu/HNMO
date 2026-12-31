#pragma once

#include "GameLogic/SeasonNine/RealmDiscovery.h"

#include <string>
#include <string_view>

namespace GameShop
{
// What a host's website said about its Hub-signed brand pack (/api/website/brand-pack).
struct HostBrandAnswer
{
    enum class Kind
    {
        Failed,    // No usable answer.
        Disabled,  // Feature is OFF or no verified pack is active.
        Unchanged, // The logo URL asked with `heldLogoUrl` is still current.
        NewBrand,  // Updated serverName, tagline, and/or logo image bytes.
    };

    Kind kind = Kind::Failed;
    std::string server;
    std::string serverName;
    std::string taglineEn;
    std::string taglineVi;
    std::string logoUrl;
    std::string logoSha256;
    std::string logoBytes;
    std::string logoExt; // "png", "webp", or "ico"
};

// Whether `url` is an allowed Hub Brand Studio CDN asset URL (.png, .webp, or .ico under https://download.hnmo.au/brand/).
[[nodiscard]] bool IsAllowedBrandAssetUrl(std::string_view url);

// Whether `bytes` start with a valid PNG, WebP, or ICO header and stay within the 2 MB limit.
[[nodiscard]] bool IsBrandImageBytes(std::string_view bytes, std::string_view ext);

// Fetches `<server>/api/website/brand-pack` and downloads the logo asset unless `heldLogoUrl` and `heldLogoSha256` match.
[[nodiscard]] HostBrandAnswer FetchHostBrand(const std::string& server, const std::string& heldLogoUrl,
                                             const std::string& heldLogoSha256,
                                             const GameLogic::SeasonNine::HttpGetFn& fetch);

// Holds the active host brand for one server; switching servers drops any prior brand.
class HostBrand
{
public:
    bool SetServer(const std::string& server);
    bool Apply(HostBrandAnswer answer);

    [[nodiscard]] const std::string& ServerName() const { return m_brand.serverName; }
    [[nodiscard]] const std::string& TaglineEn() const { return m_brand.taglineEn; }
    [[nodiscard]] const std::string& TaglineVi() const { return m_brand.taglineVi; }
    [[nodiscard]] const std::string& PickTagline(bool isVietnamese) const;
    [[nodiscard]] const std::string& LogoUrl() const { return m_brand.logoUrl; }
    [[nodiscard]] const std::string& LogoSha256() const { return m_brand.logoSha256; }
    [[nodiscard]] const std::string& LogoBytes() const { return m_brand.logoBytes; }
    [[nodiscard]] const std::string& LogoExt() const { return m_brand.logoExt; }

private:
    bool Drop();

    HostBrandAnswer m_brand;
};
} // namespace GameShop
