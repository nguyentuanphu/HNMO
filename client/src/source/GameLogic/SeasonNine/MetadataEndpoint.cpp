#include "stdafx.h"
#include "GameLogic/SeasonNine/MetadataEndpoint.h"

#include "Core/Utilities/StringUtils.h"
#include "Data/GameConfig/GameConfig.h"

#include <algorithm>
#include <cctype>
#include <filesystem>
#include <system_error>

namespace GameLogic::SeasonNine
{
namespace
{
std::string_view Trim(std::string_view text)
{
    while (!text.empty() && std::isspace(static_cast<unsigned char>(text.front())) != 0)
    {
        text.remove_prefix(1);
    }
    while (!text.empty() && std::isspace(static_cast<unsigned char>(text.back())) != 0)
    {
        text.remove_suffix(1);
    }
    return text;
}

bool EqualsIgnoreCase(std::string_view a, std::string_view b)
{
    return a.size() == b.size()
           && std::equal(a.begin(), a.end(), b.begin(), [](char x, char y) {
                  return std::tolower(static_cast<unsigned char>(x)) == std::tolower(static_cast<unsigned char>(y));
              });
}

bool IsDigit(char c)
{
    return c >= '0' && c <= '9';
}

bool IsHexDigit(char c)
{
    return IsDigit(c) || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
}

bool IsLdh(char c)
{
    return IsDigit(c) || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '-';
}

/// Parses a dotted quad: four decimal parts 0..255, no leading zeros (an octal reading would be another address).
bool ParseIpv4(std::string_view text, uint8_t (&out)[4])
{
    size_t part = 0;
    size_t pos = 0;
    while (part < 4)
    {
        const size_t start = pos;
        int value = 0;
        while (pos < text.size() && IsDigit(text[pos]))
        {
            value = value * 10 + (text[pos] - '0');
            if (value > 255 || pos - start >= 3)
            {
                return false;
            }
            ++pos;
        }
        const size_t length = pos - start;
        if (length == 0 || (length > 1 && text[start] == '0'))
        {
            return false;
        }
        out[part++] = static_cast<uint8_t>(value);
        if (part < 4)
        {
            if (pos >= text.size() || text[pos] != '.')
            {
                return false;
            }
            ++pos;
        }
    }
    return pos == text.size();
}

/// Parses an IPv6 address (RFC 4291 text forms, with an optional trailing dotted quad), no zone index.
bool ParseIpv6(std::string_view text, uint16_t (&out)[8])
{
    if (text.empty() || text.size() > 45)
    {
        return false;
    }
    uint16_t head[8] = {};
    uint16_t tail[8] = {};
    size_t headCount = 0;
    size_t tailCount = 0;
    bool seenGap = false;
    size_t pos = 0;

    if (text.substr(0, 2) == "::")
    {
        seenGap = true;
        pos = 2;
        if (pos == text.size())
        {
            std::fill(std::begin(out), std::end(out), uint16_t{0});
            return true;
        }
    }
    else if (text.front() == ':')
    {
        return false;
    }

    while (pos < text.size())
    {
        // A trailing dotted quad fills the last two groups.
        const size_t nextColon = text.find(':', pos);
        const std::string_view group = text.substr(pos, nextColon == std::string_view::npos ? std::string_view::npos
                                                                                           : nextColon - pos);
        if (group.find('.') != std::string_view::npos)
        {
            if (nextColon != std::string_view::npos)
            {
                return false;
            }
            uint8_t v4[4] = {};
            if (!ParseIpv4(group, v4))
            {
                return false;
            }
            const size_t count = headCount + tailCount;
            if (count + 2 > 8)
            {
                return false;
            }
            uint16_t* target = seenGap ? tail : head;
            size_t& n = seenGap ? tailCount : headCount;
            target[n++] = static_cast<uint16_t>((v4[0] << 8) | v4[1]);
            target[n++] = static_cast<uint16_t>((v4[2] << 8) | v4[3]);
            pos = text.size();
            break;
        }
        if (group.empty() || group.size() > 4 || !std::all_of(group.begin(), group.end(), IsHexDigit))
        {
            return false;
        }
        uint16_t value = 0;
        for (const char c : group)
        {
            value = static_cast<uint16_t>(value * 16
                                          + (IsDigit(c) ? c - '0' : (std::tolower(static_cast<unsigned char>(c)) - 'a' + 10)));
        }
        if (headCount + tailCount >= 8)
        {
            return false;
        }
        if (seenGap)
        {
            tail[tailCount++] = value;
        }
        else
        {
            head[headCount++] = value;
        }
        pos += group.size();
        if (pos == text.size())
        {
            break;
        }
        // pos is at a ':'.
        if (pos + 1 < text.size() && text[pos + 1] == ':')
        {
            if (seenGap)
            {
                return false;
            }
            seenGap = true;
            pos += 2;
            if (pos == text.size())
            {
                break;
            }
        }
        else
        {
            ++pos;
            if (pos == text.size())
            {
                return false; // a trailing single ':'
            }
        }
    }

    const size_t total = headCount + tailCount;
    if (seenGap ? total > 7 : total != 8)
    {
        return false;
    }
    std::fill(std::begin(out), std::end(out), uint16_t{0});
    std::copy(head, head + headCount, out);
    std::copy(tail, tail + tailCount, out + (8 - tailCount));
    return true;
}

bool IsValidDnsName(std::string_view host)
{
    if (host.empty() || host.size() > 253)
    {
        return false;
    }
    size_t start = 0;
    std::string_view lastLabel;
    while (start <= host.size())
    {
        const size_t dot = host.find('.', start);
        const std::string_view label =
            host.substr(start, dot == std::string_view::npos ? std::string_view::npos : dot - start);
        if (label.empty() || label.size() > 63 || label.front() == '-' || label.back() == '-'
            || !std::all_of(label.begin(), label.end(), IsLdh))
        {
            return false;
        }
        lastLabel = label;
        if (dot == std::string_view::npos)
        {
            break;
        }
        start = dot + 1;
    }
    // "1.2.3" or "4294967295" would be read as an IPv4 address by the resolver: not a name.
    return !std::all_of(lastLabel.begin(), lastLabel.end(), IsDigit);
}

std::string_view StripBrackets(std::string_view host, bool& bracketed)
{
    bracketed = host.size() >= 2 && host.front() == '[' && host.back() == ']';
    return bracketed ? host.substr(1, host.size() - 2) : host;
}

bool RealFileExists(const std::string& path)
{
    std::error_code ec;
    const std::filesystem::path p(std::u8string(path.begin(), path.end()));
    return std::filesystem::is_regular_file(p, ec) && !ec;
}
} // namespace

std::string MetadataEndpoint::BaseUrl() const
{
    if (!ok)
    {
        return {};
    }
    return std::string(scheme == WebScheme::Https ? "https://" : "http://") + urlHost + ":" + std::to_string(port);
}

bool ParseWebScheme(std::string_view text, WebScheme& out)
{
    const std::string_view value = Trim(text);
    if (value.empty() || EqualsIgnoreCase(value, "https"))
    {
        out = WebScheme::Https;
        return true;
    }
    if (EqualsIgnoreCase(value, "http"))
    {
        out = WebScheme::Http;
        return true;
    }
    return false;
}

bool IsValidMetadataHost(std::string_view host)
{
    bool bracketed = false;
    const std::string_view inner = StripBrackets(host, bracketed);
    if (bracketed || inner.find(':') != std::string_view::npos)
    {
        uint16_t v6[8] = {};
        return ParseIpv6(inner, v6);
    }
    if (!inner.empty() && std::all_of(inner.begin(), inner.end(), [](char c) { return IsDigit(c) || c == '.'; }))
    {
        uint8_t v4[4] = {};
        return ParseIpv4(inner, v4);
    }
    return IsValidDnsName(inner);
}

bool IsLoopbackHost(std::string_view host)
{
    if (!IsValidMetadataHost(host))
    {
        return false;
    }
    if (EqualsIgnoreCase(host, "localhost"))
    {
        return true;
    }
    bool bracketed = false;
    const std::string_view inner = StripBrackets(host, bracketed);
    uint8_t v4[4] = {};
    if (!bracketed && ParseIpv4(inner, v4))
    {
        return v4[0] == 127;
    }
    uint16_t v6[8] = {};
    if (ParseIpv6(inner, v6))
    {
        for (int i = 0; i < 7; ++i)
        {
            if (v6[i] != 0)
            {
                return false;
            }
        }
        return v6[7] == 1;
    }
    return false;
}

bool IsPrivateHomeHost(std::string_view host)
{
    if (!IsValidMetadataHost(host))
    {
        return false;
    }
    bool bracketed = false;
    const std::string_view inner = StripBrackets(host, bracketed);
    uint8_t v4[4] = {};
    if (!bracketed && ParseIpv4(inner, v4))
    {
        if (v4[0] == 10)
        {
            return true; // 10.0.0.0/8 (RFC 1918)
        }
        if (v4[0] == 172 && v4[1] >= 16 && v4[1] <= 31)
        {
            return true; // 172.16.0.0/12 (RFC 1918)
        }
        if (v4[0] == 192 && v4[1] == 168)
        {
            return true; // 192.168.0.0/16 (RFC 1918)
        }
        if (v4[0] == 169 && v4[1] == 254)
        {
            return true; // 169.254.0.0/16 (link-local)
        }
        if (v4[0] == 100 && v4[1] >= 64 && v4[1] <= 127)
        {
            return true; // 100.64.0.0/10 (CGNAT / Tailscale)
        }
        return false;
    }
    uint16_t v6[8] = {};
    if (ParseIpv6(inner, v6))
    {
        // ULA fc00::/7 or link-local fe80::/10
        return (v6[0] & 0xFE00) == 0xFC00 || (v6[0] & 0xFFC0) == 0xFE80;
    }
    return false;
}

MetadataEndpoint ResolveMetadataEndpoint(const MetadataEndpointSettings& settings,
                                         bool (*fileExists)(const std::string& path))
{
    MetadataEndpoint endpoint;
    auto fail = [&](MetadataEndpointError error) {
        MetadataEndpoint refused;
        refused.error = error;
        return refused;
    };

    WebScheme scheme = WebScheme::Https;
    if (!ParseWebScheme(settings.scheme, scheme))
    {
        return fail(MetadataEndpointError::BadScheme);
    }

    const std::string_view explicitWebHost = Trim(settings.webHost);
    const std::string_view host = explicitWebHost.empty() ? Trim(settings.host) : explicitWebHost;
    if (host.empty() || !IsValidMetadataHost(host))
    {
        return fail(MetadataEndpointError::BadHost);
    }
    if (Trim(settings.scheme).empty() && settings.localWebHttp && IsLoopbackHost(host))
    {
        scheme = WebScheme::Http;
    }

    if (settings.port < 0 || settings.port > 65535)
    {
        return fail(MetadataEndpointError::BadPort);
    }
    const uint16_t port = settings.port == 0
                              ? (scheme == WebScheme::Https ? kDefaultHttpsMetadataPort : kDefaultHttpMetadataPort)
                              : static_cast<uint16_t>(settings.port);

    if (scheme == WebScheme::Http && !IsLoopbackHost(host) && !IsPrivateHomeHost(host))
    {
        return fail(MetadataEndpointError::HttpNotLoopback);
    }

    const std::string_view caFile = Trim(settings.caFile);
    if (scheme == WebScheme::Https && !caFile.empty())
    {
        const auto exists = fileExists != nullptr ? fileExists : &RealFileExists;
        if (!exists(std::string(caFile)))
        {
            return fail(MetadataEndpointError::CaFileMissing);
        }
        endpoint.caFile = std::string(caFile);
    }

    bool bracketed = false;
    const std::string_view inner = StripBrackets(host, bracketed);
    const bool isIpv6 = inner.find(':') != std::string_view::npos;
    endpoint.urlHost = isIpv6 ? "[" + std::string(inner) + "]" : std::string(inner);
    endpoint.scheme = scheme;
    endpoint.port = port;
    endpoint.ok = true;
    return endpoint;
}

MetadataTransportPolicy BuildMetadataTransportPolicy(const MetadataEndpoint& endpoint, long timeoutMs)
{
    MetadataTransportPolicy policy;
    // A refused endpoint gets the strictest policy; it is never requested anyway.
    policy.allowedProtocol = (endpoint.ok && endpoint.scheme == WebScheme::Http) ? "http" : "https";
    policy.verifyPeer = true;
    policy.verifyHost = 2;
    policy.followRedirects = false;
    policy.maxRedirects = 0;
    policy.minTlsVersion = 12;
    const long clamped = std::clamp(timeoutMs, kMinMetadataTimeoutMs, kMaxMetadataTimeoutMs);
    policy.connectTimeoutMs = clamped;
    policy.totalTimeoutMs = clamped;
    policy.maxBodyBytes = kMaxMetadataBodyBytes;
    policy.caFile = endpoint.ok ? endpoint.caFile : std::string();
    policy.revocationBestEffort = !policy.caFile.empty();
    return policy;
}

std::string DescribeMetadataEndpointError(MetadataEndpointError error)
{
    switch (error)
    {
    case MetadataEndpointError::BadScheme:
        return "client.ini WebScheme must be https or http. / WebScheme trong client.ini phải là https hoặc http.";
    case MetadataEndpointError::BadPort:
        return "client.ini WebPort must be 1-65535 (or left out). / WebPort trong client.ini phải từ 1 đến 65535 "
               "(hoặc bỏ trống).";
    case MetadataEndpointError::BadHost:
        return "The server address is not a valid host name or IP address. / Địa chỉ máy chủ không phải tên máy hay "
               "địa chỉ IP hợp lệ.";
    case MetadataEndpointError::HttpNotLoopback:
        return "WebScheme=http is allowed only for a server on this computer; use https. / WebScheme=http chỉ dùng "
               "được cho máy chủ trên chính máy này; hãy dùng https.";
    case MetadataEndpointError::CaFileMissing:
        return "client.ini WebCaFile names no file. / Không tìm thấy tệp WebCaFile trong client.ini.";
    case MetadataEndpointError::None:
    default:
        return {};
    }
}

MetadataEndpointSettings BuildMetadataEndpointSettings(std::wstring_view serverHost, const GameConfig& config)
{
    MetadataEndpointSettings settings;
    settings.host = StringUtils::WideToNarrow(std::wstring(serverHost).c_str());
    settings.webHost = config.GetEffectiveWebHostUtf8();
    settings.scheme = config.GetEffectiveWebSchemeUtf8();
    settings.localWebHttp = config.GetLocalWebHttp();
    settings.port = config.GetEffectiveWebPort();
    settings.caFile = StringUtils::WideToNarrow(config.GetWebCaFile().c_str());
    return settings;
}

} // namespace GameLogic::SeasonNine
