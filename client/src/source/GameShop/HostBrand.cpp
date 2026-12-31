#include "GameShop/HostBrand.h"

#include <cstddef>
#include <utility>

#include "json.hpp"

namespace
{
constexpr std::size_t kMaxBrandImageBytes = 2U * 1024U * 1024U;
constexpr std::size_t kMaxServerNameBytes = 40;
constexpr long kInfoTimeoutMs = 1500;
constexpr long kImageTimeoutMs = 2500;
constexpr std::string_view kBrandPackPath = "/api/website/brand-pack";
constexpr std::string_view kBrandCdnPrefix = "https://download.hnmo.au/brand/";

bool StartsWithCaseInsensitive(std::string_view value, std::string_view prefix)
{
    if (value.size() < prefix.size())
        return false;
    for (std::size_t i = 0; i < prefix.size(); ++i)
    {
        const unsigned char a = static_cast<unsigned char>(value[i]);
        const unsigned char b = static_cast<unsigned char>(prefix[i]);
        const char la = (a >= 'A' && a <= 'Z') ? static_cast<char>(a + ('a' - 'A')) : static_cast<char>(a);
        const char lb = (b >= 'A' && b <= 'Z') ? static_cast<char>(b + ('a' - 'A')) : static_cast<char>(b);
        if (la != lb)
            return false;
    }
    return true;
}

bool EndsWithCaseInsensitive(std::string_view value, std::string_view suffix)
{
    if (value.size() < suffix.size())
        return false;
    return StartsWithCaseInsensitive(value.substr(value.size() - suffix.size()), suffix);
}

std::string ExtensionForBrandUrl(std::string_view url)
{
    if (EndsWithCaseInsensitive(url, ".png"))
        return "png";
    if (EndsWithCaseInsensitive(url, ".webp"))
        return "webp";
    if (EndsWithCaseInsensitive(url, ".ico"))
        return "ico";
    return {};
}

bool IsSafeBrandText(std::string_view text)
{
    return text.find('<') == std::string_view::npos && text.find('>') == std::string_view::npos;
}

std::string TextField(const nlohmann::json& object, const char* name)
{
    const auto it = object.find(name);
    return it != object.end() && it->is_string() ? it->get<std::string>() : std::string{};
}
} // namespace

bool GameShop::IsAllowedBrandAssetUrl(std::string_view url)
{
    if (!StartsWithCaseInsensitive(url, kBrandCdnPrefix) || !IsSafeBrandText(url))
        return false;
    return !ExtensionForBrandUrl(url).empty();
}

bool GameShop::IsBrandImageBytes(std::string_view bytes, std::string_view ext)
{
    if (bytes.empty() || bytes.size() > kMaxBrandImageBytes)
        return false;

    if (ext == "png")
        return bytes.size() >= 8 && bytes.starts_with("\x89PNG\r\n\x1A\n");
    if (ext == "webp")
        return bytes.size() >= 12 && bytes.starts_with("RIFF") && bytes.substr(8, 4) == "WEBP";
    if (ext == "ico")
        return bytes.size() >= 4 && bytes[0] == '\x00' && bytes[1] == '\x00' && bytes[2] == '\x01' && bytes[3] == '\x00';
    return false;
}

GameShop::HostBrandAnswer GameShop::FetchHostBrand(const std::string& server, const std::string& heldLogoUrl,
                                                     const GameLogic::SeasonNine::HttpGetFn& fetch)
{
    HostBrandAnswer answer;
    answer.server = server;

    const auto info = fetch(server + std::string(kBrandPackPath), kInfoTimeoutMs);
    if (!info.ok)
        return answer;

    const auto parsed = nlohmann::json::parse(info.body, nullptr, false);
    if (!parsed.is_object())
        return answer;

    const auto enabledIt = parsed.find("enabled");
    if (enabledIt == parsed.end() || !enabledIt->is_boolean())
        return answer;

    if (!enabledIt->get<bool>())
    {
        answer.kind = HostBrandAnswer::Kind::Disabled;
        return answer;
    }

    answer.serverName = TextField(parsed, "serverName");
    if (answer.serverName.empty() || answer.serverName.size() > kMaxServerNameBytes || !IsSafeBrandText(answer.serverName))
    {
        answer.kind = HostBrandAnswer::Kind::Disabled;
        answer.serverName.clear();
        return answer;
    }

    const auto taglineIt = parsed.find("tagline");
    if (taglineIt != parsed.end() && taglineIt->is_object())
    {
        answer.taglineEn = TextField(*taglineIt, "en");
        answer.taglineVi = TextField(*taglineIt, "vi");
        if (!IsSafeBrandText(answer.taglineEn) || !IsSafeBrandText(answer.taglineVi))
        {
            answer.taglineEn.clear();
            answer.taglineVi.clear();
        }
    }

    const auto assetsIt = parsed.find("assets");
    if (assetsIt != parsed.end() && assetsIt->is_array())
    {
        for (const auto& item : *assetsIt)
        {
            if (!item.is_object())
                continue;
            if (TextField(item, "slot") == "logo")
            {
                const std::string url = TextField(item, "url");
                if (IsAllowedBrandAssetUrl(url))
                {
                    answer.logoUrl = url;
                    answer.logoExt = ExtensionForBrandUrl(url);
                }
                break;
            }
        }
    }

    if (!answer.logoUrl.empty() && answer.logoUrl == heldLogoUrl)
    {
        answer.kind = HostBrandAnswer::Kind::Unchanged;
        return answer;
    }

    if (!answer.logoUrl.empty())
    {
        auto img = fetch(answer.logoUrl, kImageTimeoutMs);
        if (!img.ok || !IsBrandImageBytes(img.body, answer.logoExt))
        {
            answer.logoUrl.clear();
            answer.logoExt.clear();
        }
        else
        {
            answer.logoBytes = std::move(img.body);
        }
    }

    answer.kind = HostBrandAnswer::Kind::NewBrand;
    return answer;
}

bool GameShop::HostBrand::SetServer(const std::string& server)
{
    if (server == m_brand.server)
        return false;
    const bool dropped = Drop();
    m_brand.server = server;
    return dropped;
}

bool GameShop::HostBrand::Apply(HostBrandAnswer answer)
{
    if (answer.server != m_brand.server)
        return false;

    switch (answer.kind)
    {
    case HostBrandAnswer::Kind::Disabled:
        return Drop();
    case HostBrandAnswer::Kind::Unchanged:
        m_brand.serverName = std::move(answer.serverName);
        m_brand.taglineEn = std::move(answer.taglineEn);
        m_brand.taglineVi = std::move(answer.taglineVi);
        return true;
    case HostBrandAnswer::Kind::NewBrand:
        m_brand = std::move(answer);
        return true;
    case HostBrandAnswer::Kind::Failed:
        break;
    }
    return false;
}

bool GameShop::HostBrand::Drop()
{
    const bool held = !m_brand.serverName.empty() || !m_brand.logoBytes.empty();
    std::string server = std::move(m_brand.server);
    m_brand = {};
    m_brand.server = std::move(server);
    return held;
}
