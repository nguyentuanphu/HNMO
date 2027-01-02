// <copyright file="CustomRanksState.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "Render/Look/CustomRanksState.h"

#include "Render/Look/CustomVisualsClient.h"
#include "json.hpp"

#include <cctype>
#include <string>

namespace Render::Look
{
namespace
{
using nlohmann::json;

constexpr CustomRankColorRgb kDefaultBadgeColor{255, 209, 102}; // #ffd166

std::string ToLowerAscii(std::string_view s)
{
    std::string out(s);
    for (char& ch : out)
    {
        ch = static_cast<char>(std::tolower(static_cast<unsigned char>(ch)));
    }
    return out;
}

std::string TrimAscii(std::string_view s)
{
    std::size_t begin = 0;
    while (begin < s.size() && std::isspace(static_cast<unsigned char>(s[begin])))
    {
        ++begin;
    }
    std::size_t end = s.size();
    while (end > begin && std::isspace(static_cast<unsigned char>(s[end - 1])))
    {
        --end;
    }
    return std::string(s.substr(begin, end - begin));
}

std::string PickLocalized(std::string_view locale, std::string_view en, std::string_view vi)
{
    if (ToLowerAscii(locale) == "vi" && !vi.empty())
    {
        return std::string(vi);
    }
    return en.empty() ? std::string(vi) : std::string(en);
}

int HexDigitValue(char ch) noexcept
{
    if (ch >= '0' && ch <= '9')
        return ch - '0';
    if (ch >= 'a' && ch <= 'f')
        return 10 + (ch - 'a');
    if (ch >= 'A' && ch <= 'F')
        return 10 + (ch - 'A');
    return -1;
}

std::string ReadStringField(const json& obj, const char* key)
{
    if (obj.contains(key) && obj[key].is_string())
    {
        return obj[key].get<std::string>();
    }
    return {};
}

bool ReadBoolField(const json& obj, const char* key, bool fallback = false)
{
    if (obj.contains(key) && obj[key].is_boolean())
    {
        return obj[key].get<bool>();
    }
    return fallback;
}
} // namespace

bool CustomRanksState::HandlePacket(const std::uint8_t* data, std::size_t size)
{
    if (data == nullptr || size < 5)
    {
        return false;
    }
    if (data[0] != 0xC2 || data[3] != 0xF5 || data[4] != 0x49)
    {
        return false;
    }

    const std::size_t packetLen =
        (static_cast<std::size_t>(data[1]) << 8) | static_cast<std::size_t>(data[2]);
    if (packetLen < 5 || packetLen > size)
    {
        return false;
    }

    std::size_t payloadLen = packetLen - 5;
    const char* payloadStart = reinterpret_cast<const char*>(data + 5);
    while (payloadLen > 0 && payloadStart[payloadLen - 1] == '\0')
    {
        --payloadLen;
    }
    if (payloadLen == 0)
    {
        return false;
    }

    return ApplyJson(std::string_view(payloadStart, payloadLen));
}

bool CustomRanksState::ApplyJson(std::string_view jsonText)
{
    if (jsonText.empty())
    {
        return false;
    }

    const json parsed = json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
    if (parsed.is_discarded() || !parsed.is_object())
    {
        return false;
    }

    const bool nextEnabled = ReadBoolField(parsed, "enabled", false);
    const bool nextShowByNameplate = ReadBoolField(parsed, "showByNameplate", false);
    const bool nextShowInChat = ReadBoolField(parsed, "showInChat", false);

    bool nextHasMe = false;
    CustomRankPlayerBadge nextMe{};
    if (parsed.contains("me") && parsed["me"].is_object())
    {
        const json& meObj = parsed["me"];
        nextMe.name = ReadStringField(meObj, "character");
        nextMe.rankId = ReadStringField(meObj, "resolvedRankId");
        nextMe.titleId = ReadStringField(meObj, "activeTitleId");
        nextMe.badgeId = ReadStringField(meObj, "activeBadgeId");
        nextMe.titleEn = ReadStringField(meObj, "titleEn");
        nextMe.titleVi = ReadStringField(meObj, "titleVi");
        nextMe.colorHex = ReadStringField(meObj, "colorHex");
        if (!nextMe.name.empty())
        {
            nextHasMe = true;
        }
    }

    std::unordered_map<std::string, CustomRankPlayerBadge> nextByName;
    if (parsed.contains("players") && parsed["players"].is_array())
    {
        for (const json& entry : parsed["players"])
        {
            if (!entry.is_object())
            {
                continue;
            }
            CustomRankPlayerBadge badge;
            badge.name = ReadStringField(entry, "name");
            if (badge.name.empty())
            {
                continue;
            }
            badge.rankId = ReadStringField(entry, "rankId");
            badge.titleId = ReadStringField(entry, "titleId");
            badge.badgeId = ReadStringField(entry, "badgeId");
            badge.titleEn = ReadStringField(entry, "titleEn");
            badge.titleVi = ReadStringField(entry, "titleVi");
            badge.colorHex = ReadStringField(entry, "colorHex");
            nextByName.insert_or_assign(ToLowerAscii(badge.name), std::move(badge));
        }
    }

    m_enabled = nextEnabled;
    m_showByNameplate = nextShowByNameplate;
    m_showInChat = nextShowInChat;
    m_hasMe = nextHasMe;
    m_me = std::move(nextMe);
    m_byName = std::move(nextByName);
    return true;
}

void CustomRanksState::Clear()
{
    m_enabled = false;
    m_showByNameplate = false;
    m_showInChat = false;
    m_hasMe = false;
    m_me = {};
    m_byName.clear();
}

CustomRankColorRgb CustomRanksState::ParseColorHex(std::string_view hex)
{
    if (!hex.empty() && hex.front() == '#')
    {
        hex.remove_prefix(1);
    }
    if (hex.size() != 6)
    {
        return kDefaultBadgeColor;
    }

    int digits[6]{};
    for (std::size_t i = 0; i < 6; ++i)
    {
        digits[i] = HexDigitValue(hex[i]);
        if (digits[i] < 0)
        {
            return kDefaultBadgeColor;
        }
    }

    return {
        static_cast<std::uint8_t>((digits[0] << 4) | digits[1]),
        static_cast<std::uint8_t>((digits[2] << 4) | digits[3]),
        static_cast<std::uint8_t>((digits[4] << 4) | digits[5]),
    };
}

ResolvedOverheadBadge CustomRanksState::ResolvePlayerBadge(
    std::string_view playerName,
    std::string_view locale,
    const CustomVisualsClient& visuals,
    bool guildCrestGlowEligible,
    bool isPvpOrCompetitiveZone,
    bool inSafezone,
    bool officePcCompatMode,
    bool lowPower15Fps) const
{
    ResolvedOverheadBadge out;
    if (!m_enabled || !m_showByNameplate || playerName.empty())
    {
        return out;
    }

    const std::string key = ToLowerAscii(playerName);
    const CustomRankPlayerBadge* badge = nullptr;
    if (const auto it = m_byName.find(key); it != m_byName.end())
    {
        badge = &it->second;
    }
    else if (m_hasMe && ToLowerAscii(m_me.name) == key)
    {
        badge = &m_me;
    }

    if (badge == nullptr)
    {
        return out;
    }

    out.color = ParseColorHex(badge->colorHex);

    const std::string packetText = TrimAscii(PickLocalized(locale, badge->titleEn, badge->titleVi));

    if (!badge->titleId.empty())
    {
        const ResolvedTitleAndCrest resolvedTitle = visuals.ResolveOverheadTitle(
            badge->titleId,
            locale,
            guildCrestGlowEligible,
            officePcCompatMode,
            lowPower15Fps);
        out.crestGlowActive = resolvedTitle.crestGlowActive;
        if (packetText.empty() && resolvedTitle.hasTitle)
        {
            out.titleText = resolvedTitle.sanitizedTitleText;
        }
    }

    if (!packetText.empty())
    {
        out.badgeText = packetText;
    }
    else if (!badge->rankId.empty())
    {
        const ResolvedRankAndRing resolvedRank = visuals.ResolveRankAndRingVisual(
            badge->rankId,
            "",
            locale,
            isPvpOrCompetitiveZone,
            inSafezone);
        if (resolvedRank.hasRank)
        {
            out.badgeText = resolvedRank.badgeLabel;
        }
    }

    out.visible = !out.titleText.empty() || !out.badgeText.empty();
    return out;
}

std::string CustomRanksState::ResolveChatPrefix(
    std::string_view playerName,
    std::string_view locale) const
{
    if (!m_enabled || !m_showInChat || playerName.empty())
    {
        return {};
    }

    const std::string key = ToLowerAscii(playerName);
    const CustomRankPlayerBadge* badge = nullptr;
    if (const auto it = m_byName.find(key); it != m_byName.end())
    {
        badge = &it->second;
    }
    else if (m_hasMe && ToLowerAscii(m_me.name) == key)
    {
        badge = &m_me;
    }

    if (badge == nullptr)
    {
        return {};
    }

    return TrimAscii(PickLocalized(locale, badge->titleEn, badge->titleVi));
}

CustomRanksState& GlobalCustomRanksState()
{
    static CustomRanksState s_instance;
    return s_instance;
}
} // namespace Render::Look
