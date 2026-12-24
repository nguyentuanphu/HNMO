#include "GameShop/HostBanner.h"

#include "GameShop/HostWebsite.h"

#include <cstddef>
#include <optional>
#include <utility>

#include "json.hpp"

namespace
{
constexpr std::size_t kMaxImageBytes = 64 * 1024;
constexpr int kImageWidth = 152;
constexpr int kImageHeight = 62;
constexpr std::size_t kMaxVersionLength = 64;
constexpr long kInfoTimeoutMs = 1500;
constexpr long kImageTimeoutMs = 2500;
constexpr std::string_view kInfoPath = "/api/website/cash-shop-banner";
constexpr std::string_view kImagePath = "/api/website/cash-shop-banner/image?v=";

unsigned int Byte(std::string_view bytes, std::size_t index)
{
    return static_cast<unsigned char>(bytes[index]);
}

unsigned int BigEndian16(std::string_view bytes, std::size_t index)
{
    return Byte(bytes, index) << 8 | Byte(bytes, index + 1);
}

// Baseline, extended and progressive frames: what the loader decodes.
bool IsFrameHeader(unsigned int marker)
{
    return marker >= 0xC0 && marker <= 0xC2;
}

bool IsVersion(std::string_view version)
{
    if (version.empty() || version.size() > kMaxVersionLength)
        return false;
    // It goes into an address as it is.
    return version.find_first_not_of("0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ-_.") ==
           std::string_view::npos;
}

std::string TextField(const nlohmann::json& object, const char* name)
{
    const auto field = object.find(name);
    return field != object.end() && field->is_string() ? field->get<std::string>() : std::string{};
}

// `hasCustomBanner`, or nothing when the answer isn't the one expected.
std::optional<bool> HasCustomBanner(const nlohmann::json& info)
{
    if (!info.is_object())
        return std::nullopt;
    const auto field = info.find("hasCustomBanner");
    if (field == info.end() || !field->is_boolean())
        return std::nullopt;
    return field->get<bool>();
}
} // namespace

bool GameShop::IsHostBannerJpeg(std::string_view bytes)
{
    if (bytes.size() >= kMaxImageBytes || !bytes.starts_with("\xFF\xD8\xFF"))
        return false;

    // Segments up to the frame header: FF, marker, 16-bit length; the frame's is followed by precision, height, width.
    for (std::size_t segment = 2; segment + 9 <= bytes.size() && Byte(bytes, segment) == 0xFF;
         segment += 2 + BigEndian16(bytes, segment + 2))
    {
        if (IsFrameHeader(Byte(bytes, segment + 1)))
            return BigEndian16(bytes, segment + 5) == kImageHeight && BigEndian16(bytes, segment + 7) == kImageWidth;
    }
    return false;
}

GameShop::HostBannerAnswer GameShop::FetchHostBanner(const std::string& server, const std::string& heldVersion,
                                                     const GameLogic::SeasonNine::HttpGetFn& fetch)
{
    HostBannerAnswer answer;
    answer.server = server;

    const auto info = fetch(server + std::string(kInfoPath), kInfoTimeoutMs);
    if (!info.ok)
        return answer;
    const auto parsed = nlohmann::json::parse(info.body, nullptr, false);
    const std::optional<bool> hasBanner = HasCustomBanner(parsed);
    if (!hasBanner)
        return answer;
    if (!*hasBanner)
    {
        answer.kind = HostBannerAnswer::Kind::NoBanner;
        return answer;
    }

    answer.version = TextField(parsed, "version");
    if (!IsVersion(answer.version))
        return answer;
    answer.link = TextField(parsed, "linkPath");
    if (!HostWebsite::IsOwnPath(answer.link))
        answer.link.clear();
    if (answer.version == heldVersion)
    {
        answer.kind = HostBannerAnswer::Kind::Unchanged;
        return answer;
    }

    auto image = fetch(server + std::string(kImagePath) + answer.version, kImageTimeoutMs);
    if (!image.ok || !IsHostBannerJpeg(image.body))
        return answer;
    answer.jpeg = std::move(image.body);
    answer.kind = HostBannerAnswer::Kind::NewImage;
    return answer;
}

bool GameShop::HostBanner::SetServer(const std::string& server)
{
    if (server == m_banner.server)
        return false;
    const bool dropped = Drop();
    m_banner.server = server;
    return dropped;
}

bool GameShop::HostBanner::Apply(HostBannerAnswer answer)
{
    if (answer.server != m_banner.server)
        return false;

    switch (answer.kind)
    {
    case HostBannerAnswer::Kind::NoBanner:
        return Drop();
    case HostBannerAnswer::Kind::Unchanged:
        if (answer.version == m_banner.version)
            m_banner.link = std::move(answer.link);
        return false;
    case HostBannerAnswer::Kind::NewImage:
        m_banner = std::move(answer);
        return true;
    case HostBannerAnswer::Kind::Failed:
        break;
    }
    return false;
}

bool GameShop::HostBanner::Drop()
{
    const bool held = !m_banner.jpeg.empty();
    std::string server = std::move(m_banner.server);
    m_banner = {};
    m_banner.server = std::move(server);
    return held;
}
