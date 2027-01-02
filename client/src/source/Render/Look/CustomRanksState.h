// <copyright file="CustomRanksState.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include <cstddef>
#include <cstdint>
#include <string>
#include <string_view>
#include <unordered_map>

namespace Render::Look
{
class CustomVisualsClient;

struct CustomRankColorRgb
{
    std::uint8_t r = 255;
    std::uint8_t g = 209;
    std::uint8_t b = 102;
};

struct CustomRankPlayerBadge
{
    std::string name;
    std::string rankId;
    std::string titleId;
    std::string badgeId;
    std::string titleEn;
    std::string titleVi;
    std::string colorHex;
};

struct ResolvedOverheadBadge
{
    bool visible = false;
    std::string titleText;
    std::string badgeText;
    CustomRankColorRgb color{};
    bool crestGlowActive = false;
};

/**
 * Tracks player custom ranks, overhead titles, and badges delivered by
 * HnmoCustomRanksState (C2 F5 49), mirroring web client/web/src/game/customRanks.ts.
 */
class CustomRanksState
{
public:
    /// Parses an incoming C2 <lenHi> <lenLo> F5 49 <utf8 json> packet safely.
    /// Tolerates trailing null bytes. Returns true if the packet matched and applied valid JSON.
    bool HandlePacket(const std::uint8_t* data, std::size_t size);

    /// Applies a serialized CustomRanksStatePayload JSON snapshot.
    bool ApplyJson(std::string_view jsonText);

    /// Clears all tracked state (safe for realm switch / disconnect).
    void Clear();

    [[nodiscard]] bool IsEnabled() const noexcept { return m_enabled; }
    [[nodiscard]] bool ShowByNameplate() const noexcept { return m_showByNameplate; }
    [[nodiscard]] bool ShowInChat() const noexcept { return m_showInChat; }

    /// Parses #RRGGBB or RRGGBB; defaults to #ffd166 ({255, 209, 102}) on invalid input.
    [[nodiscard]] static CustomRankColorRgb ParseColorHex(std::string_view hex);

    /// Resolves overhead title/rank display for a player, preferring the packet's
    /// localized titleVi/titleEn (matching web customRanks.ts) and falling back to
    /// CustomVisualsClient when the packet text is empty. Still queries
    /// ResolveOverheadTitle when titleId is non-empty for crest glow metadata.
    [[nodiscard]] ResolvedOverheadBadge ResolvePlayerBadge(
        std::string_view playerName,
        std::string_view locale,
        const CustomVisualsClient& visuals,
        bool guildCrestGlowEligible = false,
        bool isPvpOrCompetitiveZone = false,
        bool inSafezone = false,
        bool officePcCompatMode = false,
        bool lowPower15Fps = false) const;

    /// Returns the trimmed localized packet titleVi/titleEn when enabled and
    /// showInChat are both true, or empty otherwise (matching web chatPrefix).
    [[nodiscard]] std::string ResolveChatPrefix(
        std::string_view playerName,
        std::string_view locale) const;

private:
    bool m_enabled = false;
    bool m_showByNameplate = false;
    bool m_showInChat = false;
    bool m_hasMe = false;
    CustomRankPlayerBadge m_me{};
    std::unordered_map<std::string, CustomRankPlayerBadge> m_byName;
};

[[nodiscard]] CustomRanksState& GlobalCustomRanksState();
} // namespace Render::Look
