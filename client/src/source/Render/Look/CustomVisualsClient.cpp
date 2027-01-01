// <copyright file="CustomVisualsClient.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "Render/Look/CustomVisualsClient.h"

#include "GameLogic/Items/GearComparisonAndTransmog.h"
#include "World/MapInfra/MapOverrideClient.h"
#include "json.hpp"

#include <algorithm>
#include <array>
#include <cctype>
#include <chrono>
#include <cmath>
#include <mutex>
#include <thread>

namespace Render::Look
{
namespace
{
using nlohmann::json;

std::string ToLowerAscii(std::string_view s)
{
    std::string out(s);
    for (char& ch : out)
    {
        ch = static_cast<char>(std::tolower(static_cast<unsigned char>(ch)));
    }
    return out;
}

bool ValidateSliceCommon(
    std::string_view jsonText,
    std::string_view expectedSha256,
    json& outParsed,
    std::string& outError)
{
    if (jsonText.empty() || jsonText.size() > kMaxClientCustomSliceBytes)
    {
        outError = "slice_size_exceeded";
        return false;
    }

    if (!expectedSha256.empty())
    {
        const std::string actualSha = World::MapInfra::ComputeLowerHexSha256(jsonText);
        if (actualSha != ToLowerAscii(expectedSha256))
        {
            outError = "slice_sha256_mismatch";
            return false;
        }
    }

    outParsed = json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
    if (outParsed.is_discarded() || !outParsed.is_object())
    {
        outError = "invalid_json";
        return false;
    }
    return true;
}

bool IsForbiddenWordPresent(std::string_view utf8)
{
    const std::string lower = ToLowerAscii(utf8);
    static constexpr std::array<std::string_view, 6> kBlockedWords{
        "fuck", "shit", "bitch", "asshole", "ditme", "lonma",
    };
    for (std::string_view word : kBlockedWords)
    {
        if (lower.find(word) != std::string::npos)
        {
            return true;
        }
    }
    return false;
}

bool IsClassicDisallowedItem(int itemGroup, int itemNumber) noexcept
{
    // Classic 0.97d purity guard: rejects 3rd+ wings and Socket/Seed tiers.
    if (itemGroup == 12 && itemNumber >= 36)
    {
        return true;
    }
    if (itemGroup < 0 || itemGroup >= 16 || itemNumber < 0 || itemNumber >= 512)
    {
        return true;
    }
    return false;
}

std::string PickLocalized(std::string_view locale, std::string_view en, std::string_view vi)
{
    if (ToLowerAscii(locale) == "vi" && !vi.empty())
    {
        return std::string(vi);
    }
    return std::string(en);
}
} // namespace

std::optional<std::size_t> CustomVisualsClient::CountUtf8CodepointsValidated(std::string_view utf8)
{
    std::size_t codepoints = 0;
    std::size_t i = 0;
    while (i < utf8.size())
    {
        const unsigned char b0 = static_cast<unsigned char>(utf8[i]);
        std::uint32_t cp = 0;
        std::size_t seqLen = 0;

        if (b0 < 0x80)
        {
            cp = b0;
            seqLen = 1;
        }
        else if ((b0 & 0xE0) == 0xC0)
        {
            seqLen = 2;
            cp = b0 & 0x1F;
        }
        else if ((b0 & 0xF0) == 0xE0)
        {
            seqLen = 3;
            cp = b0 & 0x0F;
        }
        else if ((b0 & 0xF8) == 0xF0)
        {
            seqLen = 4;
            cp = b0 & 0x07;
        }
        else
        {
            return std::nullopt;
        }

        if (i + seqLen > utf8.size())
        {
            return std::nullopt;
        }

        for (std::size_t k = 1; k < seqLen; ++k)
        {
            const unsigned char bk = static_cast<unsigned char>(utf8[i + k]);
            if ((bk & 0xC0) != 0x80)
            {
                return std::nullopt;
            }
            cp = (cp << 6) | (bk & 0x3F);
        }

        if ((seqLen == 2 && cp < 0x80) || (seqLen == 3 && cp < 0x800) ||
            (seqLen == 4 && cp < 0x10000) || cp > 0x10FFFF || (cp >= 0xD800 && cp <= 0xDFFF))
        {
            return std::nullopt;
        }

        // Reject ASCII controls, DEL, unmatched angle brackets, zero-width chars, and BiDi overrides.
        if (cp <= 0x001F || cp == 0x007F || cp == '<' || cp == '>' ||
            (cp >= 0x200B && cp <= 0x200F) ||
            (cp >= 0x202A && cp <= 0x202E) ||
            (cp >= 0x2066 && cp <= 0x2069))
        {
            return std::nullopt;
        }

        ++codepoints;
        i += seqLen;
    }

    return codepoints;
}

std::optional<std::string> CustomVisualsClient::SanitizeOverheadTitleText(std::string_view utf8)
{
    while (!utf8.empty() && (utf8.front() == ' ' || utf8.front() == '\t'))
    {
        utf8.remove_prefix(1);
    }
    while (!utf8.empty() && (utf8.back() == ' ' || utf8.back() == '\t'))
    {
        utf8.remove_suffix(1);
    }

    const auto count = CountUtf8CodepointsValidated(utf8);
    if (!count.has_value() || *count == 0 || *count > kMaxOverheadTitleCodepoints)
    {
        return std::nullopt;
    }
    if (!GameLogic::Items::IsSafeNoGitHubText(utf8) || IsForbiddenWordPresent(utf8))
    {
        return std::nullopt;
    }
    return std::string(utf8);
}

std::optional<CustomWeatherMode> CustomVisualsClient::ParseWeatherMode(std::string_view modeText)
{
    if (modeText == "none")
        return CustomWeatherMode::None;
    if (modeText == "snow")
        return CustomWeatherMode::Snow;
    if (modeText == "rain")
        return CustomWeatherMode::Rain;
    if (modeText == "sunset")
        return CustomWeatherMode::Sunset;
    if (modeText == "night")
        return CustomWeatherMode::Night;
    if (modeText == "festival_lanterns")
        return CustomWeatherMode::FestivalLanterns;
    return std::nullopt;
}

CustomSliceLoadResult CustomVisualsClient::LoadTintsJson(
    std::string_view jsonText,
    std::string_view seasonCode,
    std::string_view expectedSha256)
{
    const bool hadActive = m_tintsEnabled;
    json parsed;
    std::string error;
    if (!ValidateSliceCommon(jsonText, expectedSha256, parsed, error))
    {
        m_tintsEnabled = false;
        m_tintPresets.clear();
        return {false, hadActive, error};
    }

    if (parsed.contains("enabled") && parsed["enabled"].is_boolean() && !parsed["enabled"].get<bool>())
    {
        m_tintsEnabled = false;
        m_tintPresets.clear();
        return {true, hadActive, "disabled_reverted_to_defaults"};
    }

    if (!parsed.contains("presets") || !parsed["presets"].is_array() || parsed["presets"].size() > kMaxTintPresets)
    {
        m_tintsEnabled = false;
        m_tintPresets.clear();
        return {false, hadActive, "invalid_tint_presets"};
    }

    const bool isClassic = World::MapInfra::IsClassicSeasonCode(seasonCode);
    std::vector<CustomTintPreset> nextPresets;

    for (const auto& entry : parsed["presets"])
    {
        if (!entry.is_object() ||
            !entry.contains("itemGroup") || !entry["itemGroup"].is_number_integer() ||
            !entry.contains("itemNumber") || !entry["itemNumber"].is_number_integer() ||
            !entry.contains("baseTintRgb") || !entry["baseTintRgb"].is_string())
        {
            m_tintsEnabled = false;
            m_tintPresets.clear();
            return {false, hadActive, "tint_preset_malformed"};
        }

        CustomTintPreset preset;
        preset.itemGroup = entry["itemGroup"].get<int>();
        preset.itemNumber = entry["itemNumber"].get<int>();
        if (preset.itemGroup < 0 || preset.itemGroup >= 16 || preset.itemNumber < 0 || preset.itemNumber >= 512)
        {
            m_tintsEnabled = false;
            m_tintPresets.clear();
            return {false, hadActive, "tint_item_out_of_bounds"};
        }
        if (isClassic && IsClassicDisallowedItem(preset.itemGroup, preset.itemNumber))
        {
            m_tintsEnabled = false;
            m_tintPresets.clear();
            return {false, hadActive, "classic_item_bounds_exceeded"};
        }

        if (entry.contains("minUpgradeLevel"))
        {
            if (!entry["minUpgradeLevel"].is_number_integer())
            {
                m_tintsEnabled = false;
                m_tintPresets.clear();
                return {false, hadActive, "invalid_min_upgrade"};
            }
            preset.minUpgradeLevel = entry["minUpgradeLevel"].get<int>();
            if (preset.minUpgradeLevel < 0 || preset.minUpgradeLevel > 15)
            {
                m_tintsEnabled = false;
                m_tintPresets.clear();
                return {false, hadActive, "upgrade_level_out_of_bounds"};
            }
        }

        const auto baseRgb = World::MapInfra::ParseStrictHexColorRgb(entry["baseTintRgb"].get<std::string>());
        if (!baseRgb.has_value())
        {
            m_tintsEnabled = false;
            m_tintPresets.clear();
            return {false, hadActive, "invalid_base_tint_hex"};
        }
        preset.baseTintRgb = *baseRgb;

        if (entry.contains("emissiveRgb") && !entry["emissiveRgb"].is_null())
        {
            if (!entry["emissiveRgb"].is_string())
            {
                m_tintsEnabled = false;
                m_tintPresets.clear();
                return {false, hadActive, "invalid_emissive_type"};
            }
            const auto emissiveRgb = World::MapInfra::ParseStrictHexColorRgb(entry["emissiveRgb"].get<std::string>());
            if (!emissiveRgb.has_value())
            {
                m_tintsEnabled = false;
                m_tintPresets.clear();
                return {false, hadActive, "invalid_emissive_hex"};
            }
            preset.emissiveRgb = *emissiveRgb;
        }

        if (entry.contains("emissiveStrength"))
        {
            if (!entry["emissiveStrength"].is_number())
            {
                m_tintsEnabled = false;
                m_tintPresets.clear();
                return {false, hadActive, "invalid_emissive_strength"};
            }
            preset.emissiveStrength = entry["emissiveStrength"].get<float>();
            if (!std::isfinite(preset.emissiveStrength) || preset.emissiveStrength < 0.0f ||
                preset.emissiveStrength > kMaxTintEmissiveStrength)
            {
                m_tintsEnabled = false;
                m_tintPresets.clear();
                return {false, hadActive, "emissive_strength_out_of_bounds"};
            }
        }

        if (entry.contains("disableInPvpZones") && entry["disableInPvpZones"].is_boolean())
        {
            preset.disableInPvpZones = entry["disableInPvpZones"].get<bool>();
        }

        if (entry.contains("mutatesItemSerialization") && entry["mutatesItemSerialization"].is_boolean() &&
            entry["mutatesItemSerialization"].get<bool>())
        {
            m_tintsEnabled = false;
            m_tintPresets.clear();
            return {false, hadActive, "mutation_forbidden"};
        }
        if (entry.contains("preservesRealStats") && entry["preservesRealStats"].is_boolean() &&
            !entry["preservesRealStats"].get<bool>())
        {
            m_tintsEnabled = false;
            m_tintPresets.clear();
            return {false, hadActive, "stat_mutation_forbidden"};
        }

        if (entry.contains("label") && entry["label"].is_object())
        {
            const auto& lbl = entry["label"];
            if (lbl.contains("en") && lbl["en"].is_string())
            {
                if (!GameLogic::Items::IsSafeNoGitHubText(lbl["en"].get<std::string>()))
                {
                    m_tintsEnabled = false;
                    m_tintPresets.clear();
                    return {false, hadActive, "unsafe_label_en"};
                }
                preset.labelEn = lbl["en"].get<std::string>();
            }
            if (lbl.contains("vi") && lbl["vi"].is_string())
            {
                if (!GameLogic::Items::IsSafeNoGitHubText(lbl["vi"].get<std::string>()))
                {
                    m_tintsEnabled = false;
                    m_tintPresets.clear();
                    return {false, hadActive, "unsafe_label_vi"};
                }
                preset.labelVi = lbl["vi"].get<std::string>();
            }
        }

        nextPresets.push_back(std::move(preset));
    }

    m_tintsEnabled = true;
    m_tintPresets = std::move(nextPresets);
    return {true, false, ""};
}

CustomSliceLoadResult CustomVisualsClient::LoadWeatherJson(
    std::string_view jsonText,
    std::string_view seasonCode,
    std::string_view expectedSha256)
{
    const bool hadActive = m_weatherEnabled;
    json parsed;
    std::string error;
    if (!ValidateSliceCommon(jsonText, expectedSha256, parsed, error))
    {
        m_weatherEnabled = false;
        m_weatherEntries.clear();
        return {false, hadActive, error};
    }

    if (parsed.contains("enabled") && parsed["enabled"].is_boolean() && !parsed["enabled"].get<bool>())
    {
        m_weatherEnabled = false;
        m_weatherEntries.clear();
        return {true, hadActive, "disabled_reverted_to_defaults"};
    }

    if (!parsed.contains("entries") || !parsed["entries"].is_array() || parsed["entries"].size() > kMaxWeatherEntries)
    {
        m_weatherEnabled = false;
        m_weatherEntries.clear();
        return {false, hadActive, "invalid_weather_entries"};
    }

    const bool isClassic = World::MapInfra::IsClassicSeasonCode(seasonCode);
    std::vector<CustomWeatherEntry> nextEntries;

    for (const auto& item : parsed["entries"])
    {
        if (!item.is_object() ||
            !item.contains("mapId") || !item["mapId"].is_number_integer() ||
            !item.contains("weatherMode") || !item["weatherMode"].is_string() ||
            !item.contains("intensity") || !item["intensity"].is_number())
        {
            m_weatherEnabled = false;
            m_weatherEntries.clear();
            return {false, hadActive, "weather_entry_malformed"};
        }

        CustomWeatherEntry entry;
        entry.mapId = item["mapId"].get<int>();
        if (entry.mapId < 0 || entry.mapId > 255 || (isClassic && entry.mapId > World::MapInfra::kMaxClassicMapId))
        {
            m_weatherEnabled = false;
            m_weatherEntries.clear();
            return {false, hadActive, "weather_map_out_of_bounds"};
        }

        const auto mode = ParseWeatherMode(item["weatherMode"].get<std::string>());
        if (!mode.has_value())
        {
            m_weatherEnabled = false;
            m_weatherEntries.clear();
            return {false, hadActive, "unknown_weather_mode"};
        }
        entry.mode = *mode;

        entry.intensity = item["intensity"].get<float>();
        if (!std::isfinite(entry.intensity) || entry.intensity < kMinWeatherIntensity ||
            entry.intensity > kMaxWeatherIntensity)
        {
            m_weatherEnabled = false;
            m_weatherEntries.clear();
            return {false, hadActive, "weather_intensity_out_of_bounds"};
        }

        if (item.contains("optionalTintRgb") && !item["optionalTintRgb"].is_null())
        {
            if (!item["optionalTintRgb"].is_string())
            {
                m_weatherEnabled = false;
                m_weatherEntries.clear();
                return {false, hadActive, "invalid_weather_tint"};
            }
            const auto tint = World::MapInfra::ParseStrictHexColorRgb(item["optionalTintRgb"].get<std::string>());
            if (!tint.has_value())
            {
                m_weatherEnabled = false;
                m_weatherEntries.clear();
                return {false, hadActive, "invalid_weather_tint_hex"};
            }
            entry.tintRgb = *tint;
        }

        if (item.contains("startUnixSeconds") && item["startUnixSeconds"].is_number_integer())
        {
            entry.startUnixSeconds = item["startUnixSeconds"].get<std::int64_t>();
        }
        if (item.contains("endUnixSeconds") && item["endUnixSeconds"].is_number_integer())
        {
            entry.endUnixSeconds = item["endUnixSeconds"].get<std::int64_t>();
        }
        if (entry.startUnixSeconds > 0 && entry.endUnixSeconds > 0 && entry.endUnixSeconds <= entry.startUnixSeconds)
        {
            m_weatherEnabled = false;
            m_weatherEntries.clear();
            return {false, hadActive, "invalid_weather_window"};
        }

        nextEntries.push_back(entry);
    }

    m_weatherEnabled = true;
    m_weatherEntries = std::move(nextEntries);
    return {true, false, ""};
}

CustomSliceLoadResult CustomVisualsClient::LoadTitlesJson(
    std::string_view jsonText,
    std::string_view expectedSha256)
{
    const bool hadActive = m_titlesEnabled;
    json parsed;
    std::string error;
    if (!ValidateSliceCommon(jsonText, expectedSha256, parsed, error))
    {
        m_titlesEnabled = false;
        m_titles.clear();
        m_crestGlow = {};
        return {false, hadActive, error};
    }

    if (parsed.contains("enabled") && parsed["enabled"].is_boolean() && !parsed["enabled"].get<bool>())
    {
        m_titlesEnabled = false;
        m_titles.clear();
        m_crestGlow = {};
        return {true, hadActive, "disabled_reverted_to_defaults"};
    }

    if (!parsed.contains("titles") || !parsed["titles"].is_array())
    {
        m_titlesEnabled = false;
        m_titles.clear();
        m_crestGlow = {};
        return {false, hadActive, "invalid_titles_array"};
    }

    std::vector<CustomOverheadTitleEntry> nextTitles;
    for (const auto& t : parsed["titles"])
    {
        if (!t.is_object() || !t.contains("titleId") || !t["titleId"].is_string() ||
            !t.contains("en") || !t["en"].is_string() ||
            !t.contains("vi") || !t["vi"].is_string())
        {
            m_titlesEnabled = false;
            m_titles.clear();
            m_crestGlow = {};
            return {false, hadActive, "title_entry_malformed"};
        }

        const auto safeEn = SanitizeOverheadTitleText(t["en"].get<std::string>());
        const auto safeVi = SanitizeOverheadTitleText(t["vi"].get<std::string>());
        if (!safeEn.has_value() || !safeVi.has_value())
        {
            m_titlesEnabled = false;
            m_titles.clear();
            m_crestGlow = {};
            return {false, hadActive, "unsafe_or_oversized_title"};
        }

        nextTitles.push_back({t["titleId"].get<std::string>(), *safeEn, *safeVi});
    }

    GuildCrestGlowConfig nextGlow;
    if (parsed.contains("guildCrestGlow") && parsed["guildCrestGlow"].is_object())
    {
        const auto& g = parsed["guildCrestGlow"];
        if (g.contains("enabled") && g["enabled"].is_boolean())
        {
            nextGlow.enabled = g["enabled"].get<bool>();
        }
        if (g.contains("colorHex") && g["colorHex"].is_string())
        {
            const auto rgb = World::MapInfra::ParseStrictHexColorRgb(g["colorHex"].get<std::string>());
            if (!rgb.has_value())
            {
                m_titlesEnabled = false;
                m_titles.clear();
                m_crestGlow = {};
                return {false, hadActive, "invalid_crest_glow_hex"};
            }
            nextGlow.colorRgb = *rgb;
        }
        if (g.contains("intensity") && g["intensity"].is_number())
        {
            nextGlow.intensity = g["intensity"].get<float>();
            if (!std::isfinite(nextGlow.intensity) || nextGlow.intensity < 0.0f || nextGlow.intensity > 1.0f)
            {
                m_titlesEnabled = false;
                m_titles.clear();
                m_crestGlow = {};
                return {false, hadActive, "invalid_crest_glow_intensity"};
            }
        }
        if (g.contains("zeroGameplayStatChange") && g["zeroGameplayStatChange"].is_boolean() &&
            !g["zeroGameplayStatChange"].get<bool>())
        {
            m_titlesEnabled = false;
            m_titles.clear();
            m_crestGlow = {};
            return {false, hadActive, "stat_change_forbidden"};
        }
    }

    m_titlesEnabled = true;
    m_titles = std::move(nextTitles);
    m_crestGlow = nextGlow;
    return {true, false, ""};
}

CustomSliceLoadResult CustomVisualsClient::LoadRanksAndRingsJson(
    std::string_view jsonText,
    std::string_view expectedSha256)
{
    const bool hadActive = m_ranksEnabled;
    json parsed;
    std::string error;
    if (!ValidateSliceCommon(jsonText, expectedSha256, parsed, error))
    {
        m_ranksEnabled = false;
        m_ranks.clear();
        m_rings.clear();
        return {false, hadActive, error};
    }

    if (parsed.contains("enabled") && parsed["enabled"].is_boolean() && !parsed["enabled"].get<bool>())
    {
        m_ranksEnabled = false;
        m_ranks.clear();
        m_rings.clear();
        return {true, hadActive, "disabled_reverted_to_defaults"};
    }

    std::vector<PvMRankTier> nextRanks;
    if (parsed.contains("ranks"))
    {
        if (!parsed["ranks"].is_array() || parsed["ranks"].size() > kMaxPvMRankTiers)
        {
            m_ranksEnabled = false;
            m_ranks.clear();
            m_rings.clear();
            return {false, hadActive, "invalid_ranks_array"};
        }
        for (const auto& r : parsed["ranks"])
        {
            if (!r.is_object() || !r.contains("rankId") || !r["rankId"].is_string() ||
                !r.contains("labelEn") || !r["labelEn"].is_string() ||
                !r.contains("labelVi") || !r["labelVi"].is_string())
            {
                m_ranksEnabled = false;
                m_ranks.clear();
                m_rings.clear();
                return {false, hadActive, "rank_entry_malformed"};
            }
            const auto safeEn = SanitizeOverheadTitleText(r["labelEn"].get<std::string>());
            const auto safeVi = SanitizeOverheadTitleText(r["labelVi"].get<std::string>());
            if (!safeEn.has_value() || !safeVi.has_value())
            {
                m_ranksEnabled = false;
                m_ranks.clear();
                m_rings.clear();
                return {false, hadActive, "unsafe_rank_label"};
            }

            PvMRankTier tier{r["rankId"].get<std::string>(), *safeEn, *safeVi};
            if (r.contains("pvmDamageBonusPercent") && r["pvmDamageBonusPercent"].is_number_integer())
                tier.pvmDamageBonusPercent = r["pvmDamageBonusPercent"].get<int>();
            if (r.contains("pvmDefenseBonusPercent") && r["pvmDefenseBonusPercent"].is_number_integer())
                tier.pvmDefenseBonusPercent = r["pvmDefenseBonusPercent"].get<int>();
            if (r.contains("pvmExpBonusPercent") && r["pvmExpBonusPercent"].is_number_integer())
                tier.pvmExpBonusPercent = r["pvmExpBonusPercent"].get<int>();
            if (tier.pvmDamageBonusPercent < 0 || tier.pvmDamageBonusPercent > 10 ||
                tier.pvmDefenseBonusPercent < 0 || tier.pvmDefenseBonusPercent > 10 ||
                tier.pvmExpBonusPercent < 0 || tier.pvmExpBonusPercent > 15)
            {
                m_ranksEnabled = false;
                m_ranks.clear();
                m_rings.clear();
                return {false, hadActive, "rank_bonus_out_of_bounds"};
            }
            if (r.contains("pvpBonusDisabled") && r["pvpBonusDisabled"].is_boolean() &&
                !r["pvpBonusDisabled"].get<bool>())
            {
                m_ranksEnabled = false;
                m_ranks.clear();
                m_rings.clear();
                return {false, hadActive, "pvp_bonus_must_be_disabled"};
            }
            nextRanks.push_back(std::move(tier));
        }
    }

    std::vector<FunTransformRingConfig> nextRings;
    if (parsed.contains("transformRings"))
    {
        if (!parsed["transformRings"].is_array())
        {
            m_ranksEnabled = false;
            m_ranks.clear();
            m_rings.clear();
            return {false, hadActive, "invalid_rings_array"};
        }
        for (const auto& ring : parsed["transformRings"])
        {
            if (!ring.is_object() || !ring.contains("ringId") || !ring["ringId"].is_string() ||
                !ring.contains("transformMonsterId") || !ring["transformMonsterId"].is_number_integer())
            {
                m_ranksEnabled = false;
                m_ranks.clear();
                m_rings.clear();
                return {false, hadActive, "ring_entry_malformed"};
            }

            FunTransformRingConfig cfg;
            cfg.ringId = ring["ringId"].get<std::string>();
            cfg.transformMonsterId = ring["transformMonsterId"].get<int>();
            if (cfg.transformMonsterId < 0)
            {
                m_ranksEnabled = false;
                m_ranks.clear();
                m_rings.clear();
                return {false, hadActive, "invalid_transform_monster_id"};
            }
            if (ring.contains("safezoneOnly") && ring["safezoneOnly"].is_boolean())
                cfg.safezoneOnly = ring["safezoneOnly"].get<bool>();
            if (ring.contains("zeroPvpAdvantage") && ring["zeroPvpAdvantage"].is_boolean() &&
                !ring["zeroPvpAdvantage"].get<bool>())
            {
                m_ranksEnabled = false;
                m_ranks.clear();
                m_rings.clear();
                return {false, hadActive, "ring_pvp_advantage_forbidden"};
            }
            if (ring.contains("labelEn") && ring["labelEn"].is_string())
                cfg.labelEn = ring["labelEn"].get<std::string>();
            if (ring.contains("labelVi") && ring["labelVi"].is_string())
                cfg.labelVi = ring["labelVi"].get<std::string>();
            nextRings.push_back(std::move(cfg));
        }
    }

    m_ranksEnabled = true;
    m_ranks = std::move(nextRanks);
    m_rings = std::move(nextRings);
    return {true, false, ""};
}

void CustomVisualsClient::RevertAllToDefaults()
{
    m_tintsEnabled = false;
    m_tintPresets.clear();
    m_weatherEnabled = false;
    m_weatherEntries.clear();
    m_titlesEnabled = false;
    m_titles.clear();
    m_crestGlow = {};
    m_ranksEnabled = false;
    m_ranks.clear();
    m_rings.clear();
}

ResolvedItemTint CustomVisualsClient::ResolveItemTint(
    int itemGroup,
    int itemNumber,
    int upgradeLevel,
    bool inPvpZone,
    bool officePcCompatMode,
    bool lowPower15Fps) const
{
    ResolvedItemTint out;
    if (!m_tintsEnabled)
    {
        return out;
    }

    for (const CustomTintPreset& preset : m_tintPresets)
    {
        if (preset.itemGroup == itemGroup && preset.itemNumber == itemNumber &&
            upgradeLevel >= preset.minUpgradeLevel)
        {
            if (preset.disableInPvpZones && inPvpZone)
            {
                return out;
            }
            out.active = true;
            out.baseTintRgb = preset.baseTintRgb;
            if (!officePcCompatMode && !lowPower15Fps)
            {
                out.emissiveRgb = preset.emissiveRgb;
                out.emissiveStrength = preset.emissiveStrength;
            }
            else
            {
                out.emissiveRgb = {0.0f, 0.0f, 0.0f};
                out.emissiveStrength = 0.0f;
            }
            out.preservesRealStats = true;
            out.mutatesItemSerialization = false;
            return out;
        }
    }
    return out;
}

ResolvedWeatherState CustomVisualsClient::ResolveWeatherForMap(
    int mapId,
    std::int64_t nowUnixSeconds,
    bool lowSpecOrMobile,
    bool officePcCompatMode,
    bool lowPower15Fps) const
{
    ResolvedWeatherState out;
    if (!m_weatherEnabled)
    {
        return out;
    }

    for (const CustomWeatherEntry& entry : m_weatherEntries)
    {
        if (entry.mapId != mapId)
        {
            continue;
        }
        if (entry.startUnixSeconds > 0 && nowUnixSeconds < entry.startUnixSeconds)
        {
            continue;
        }
        if (entry.endUnixSeconds > 0 && nowUnixSeconds >= entry.endUnixSeconds)
        {
            return out;
        }
        if (entry.mode == CustomWeatherMode::None)
        {
            return out;
        }

        if (officePcCompatMode || lowPower15Fps)
        {
            if (entry.mode == CustomWeatherMode::FestivalLanterns)
            {
                return out; // Skip festival lanterns and bloom in Office Compat / 15 fps mode.
            }
            out.active = true;
            out.mode = entry.mode;
            out.intensity = entry.intensity * 0.5f;
            out.particleScale = 0.25f;
            out.tintRgb = std::nullopt;
            return out;
        }

        out.active = true;
        out.mode = entry.mode;
        out.intensity = entry.intensity;
        out.particleScale = lowSpecOrMobile ? 0.5f : 1.0f;
        out.tintRgb = entry.tintRgb;
        return out;
    }

    return out;
}

ResolvedTitleAndCrest CustomVisualsClient::ResolveOverheadTitle(
    std::string_view titleId,
    std::string_view locale,
    bool guildCrestGlowEligible,
    bool officePcCompatMode,
    bool lowPower15Fps) const
{
    ResolvedTitleAndCrest out;
    if (!m_titlesEnabled)
    {
        return out;
    }

    for (const CustomOverheadTitleEntry& entry : m_titles)
    {
        if (entry.titleId == titleId)
        {
            out.hasTitle = true;
            out.sanitizedTitleText = PickLocalized(locale, entry.textEn, entry.textVi);
            break;
        }
    }

    if (guildCrestGlowEligible && m_crestGlow.enabled && !officePcCompatMode && !lowPower15Fps)
    {
        out.crestGlowActive = true;
        out.crestGlowRgb = m_crestGlow.colorRgb;
        out.crestGlowIntensity = m_crestGlow.intensity;
    }
    out.zeroGameplayStatChange = true;
    return out;
}

ResolvedRankAndRing CustomVisualsClient::ResolveRankAndRingVisual(
    std::string_view rankId,
    std::string_view ringId,
    std::string_view locale,
    bool isPvpOrCompetitiveZone,
    bool inSafezone) const
{
    ResolvedRankAndRing out;
    if (!m_ranksEnabled)
    {
        return out;
    }

    for (const PvMRankTier& tier : m_ranks)
    {
        if (tier.rankId == rankId)
        {
            out.hasRank = true;
            out.badgeLabel = PickLocalized(locale, tier.labelEn, tier.labelVi);
            if (!isPvpOrCompetitiveZone && tier.pvpBonusDisabled)
            {
                out.effectivePvmDamageBonusPercent = tier.pvmDamageBonusPercent;
                out.effectivePvmDefenseBonusPercent = tier.pvmDefenseBonusPercent;
                out.effectivePvmExpBonusPercent = tier.pvmExpBonusPercent;
            }
            break;
        }
    }

    for (const FunTransformRingConfig& ring : m_rings)
    {
        if (ring.ringId == ringId)
        {
            const bool allowTransform = !isPvpOrCompetitiveZone && (!ring.safezoneOnly || inSafezone);
            if (allowTransform)
            {
                out.transformActive = true;
                out.transformMonsterId = ring.transformMonsterId;
            }
            break;
        }
    }

    out.hitboxUnchanged = true;
    out.zeroPvpAdvantage = true;
    return out;
}

bool CustomVisualsClient::IsFetchBackedOff(std::int64_t nowMs) const noexcept
{
    return m_backoffUntilMs > 0 && nowMs < m_backoffUntilMs;
}

CustomSliceLoadResult CustomVisualsClient::LoadCombinedSliceJson(
    std::string_view jsonText,
    std::string_view seasonCode)
{
    if (jsonText.empty() || jsonText.size() > kMaxCombinedCustomVisualsBytes)
    {
        RevertAllToDefaults();
        return {false, true, "slice_size_exceeded"};
    }

    const json doc = json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
    if (doc.is_discarded() || !doc.is_object())
    {
        RevertAllToDefaults();
        return {false, true, "invalid_json"};
    }

    if (!doc.contains("enabled") || !doc["enabled"].is_boolean() || !doc["enabled"].get<bool>())
    {
        RevertAllToDefaults();
        return {false, true, "disabled"};
    }

    // Start from defaults so omitted sections never keep stale data from a previous revision.
    RevertAllToDefaults();

    if (doc.contains("tints") && doc["tints"].is_array())
    {
        json tintsSlice{{"enabled", true}, {"presets", json::array()}};
        for (const auto& t : doc["tints"])
        {
            if (!t.is_object())
                continue;
            json entry = t;
            entry["preservesRealStats"] = true;
            entry["mutatesItemSerialization"] = false;
            tintsSlice["presets"].push_back(std::move(entry));
        }
        const std::string dumped = tintsSlice.dump();
        if (dumped.size() <= kMaxClientCustomSliceBytes)
        {
            LoadTintsJson(dumped, seasonCode);
        }
    }

    if (doc.contains("weather") && doc["weather"].is_array())
    {
        json weatherSlice{{"enabled", true}, {"entries", json::array()}};
        for (const auto& w : doc["weather"])
        {
            if (!w.is_object())
                continue;
            if (w.contains("enabled") && w["enabled"].is_boolean() && !w["enabled"].get<bool>())
                continue;
            json entry;
            entry["mapId"] = w.contains("mapNumber") && w["mapNumber"].is_number_integer()
                ? w["mapNumber"].get<int>()
                : (w.contains("mapId") && w["mapId"].is_number_integer() ? w["mapId"].get<int>() : 0);
            if (w.contains("mode") && w["mode"].is_string())
            {
                std::string mode = w["mode"].get<std::string>();
                std::replace(mode.begin(), mode.end(), '-', '_');
                entry["weatherMode"] = mode;
            }
            else if (w.contains("weatherMode") && w["weatherMode"].is_string())
            {
                std::string mode = w["weatherMode"].get<std::string>();
                std::replace(mode.begin(), mode.end(), '-', '_');
                entry["weatherMode"] = mode;
            }
            if (w.contains("intensity") && w["intensity"].is_number())
                entry["intensity"] = w["intensity"].get<double>();
            weatherSlice["entries"].push_back(std::move(entry));
        }
        const std::string dumped = weatherSlice.dump();
        if (dumped.size() <= kMaxClientCustomSliceBytes)
        {
            LoadWeatherJson(dumped, seasonCode);
        }
    }

    if (doc.contains("titles") && doc["titles"].is_array())
    {
        json titlesSlice{{"enabled", true}, {"titles", json::array()}};
        for (const auto& t : doc["titles"])
        {
            if (!t.is_object())
                continue;
            json entry;
            if (t.contains("id") && t["id"].is_string())
                entry["titleId"] = t["id"].get<std::string>();
            else if (t.contains("titleId") && t["titleId"].is_string())
                entry["titleId"] = t["titleId"].get<std::string>();
            if (t.contains("titleEn") && t["titleEn"].is_string())
                entry["en"] = t["titleEn"].get<std::string>();
            else if (t.contains("en") && t["en"].is_string())
                entry["en"] = t["en"].get<std::string>();
            if (t.contains("titleVi") && t["titleVi"].is_string())
                entry["vi"] = t["titleVi"].get<std::string>();
            else if (t.contains("vi") && t["vi"].is_string())
                entry["vi"] = t["vi"].get<std::string>();
            titlesSlice["titles"].push_back(std::move(entry));
        }
        const std::string dumped = titlesSlice.dump();
        if (dumped.size() <= kMaxClientCustomSliceBytes)
        {
            LoadTitlesJson(dumped);
        }
    }

    if (doc.contains("rankBadges") && doc["rankBadges"].is_array())
    {
        json ranksSlice{{"enabled", true}, {"ranks", json::array()}, {"transformRings", json::array()}};
        for (const auto& r : doc["rankBadges"])
        {
            if (!r.is_object())
                continue;
            json entry;
            const int tierIdx = r.contains("tierIndex") && r["tierIndex"].is_number_integer()
                ? r["tierIndex"].get<int>()
                : 0;
            entry["rankId"] = "tier_" + std::to_string(tierIdx);
            entry["labelEn"] = "Tier " + std::to_string(tierIdx);
            entry["labelVi"] = "Bậc " + std::to_string(tierIdx);
            entry["pvmDamageBonusPercent"] = r.contains("pvmDamageBonusPercent") && r["pvmDamageBonusPercent"].is_number_integer()
                ? r["pvmDamageBonusPercent"].get<int>()
                : 0;
            entry["pvmDefenseBonusPercent"] = r.contains("pvmDefenseBonusPercent") && r["pvmDefenseBonusPercent"].is_number_integer()
                ? r["pvmDefenseBonusPercent"].get<int>()
                : 0;
            entry["pvmExpBonusPercent"] = r.contains("pvmExpBonusPercent") && r["pvmExpBonusPercent"].is_number_integer()
                ? r["pvmExpBonusPercent"].get<int>()
                : 0;
            entry["pvpBonusDisabled"] = true;
            ranksSlice["ranks"].push_back(std::move(entry));
        }
        const std::string dumped = ranksSlice.dump();
        if (dumped.size() <= kMaxClientCustomSliceBytes)
        {
            LoadRanksAndRingsJson(dumped);
        }
    }

    return {true, false, ""};
}

CustomSliceLoadResult CustomVisualsClient::FetchAndApplyForSeason(
    std::string_view seasonCode,
    std::string_view serverKey,
    std::int64_t nowMs)
{
    constexpr std::int64_t kFailureBackoffMs = 120000;
    const std::int64_t currentMs = nowMs >= 0
        ? nowMs
        : std::chrono::duration_cast<std::chrono::milliseconds>(
              std::chrono::steady_clock::now().time_since_epoch())
              .count();

    const std::string lowerSeason = ToLowerAscii(seasonCode);
    const std::string nextServer(serverKey);
    if ((!m_activeSeasonKey.empty() && m_activeSeasonKey != lowerSeason) ||
        (!m_activeServerKey.empty() && m_activeServerKey != nextServer))
    {
        RevertAllToDefaults();
        m_lastEtag.clear();
        m_backoffUntilMs = 0;
    }
    m_activeSeasonKey = lowerSeason;
    m_activeServerKey = nextServer;

    if (!m_fetcher)
    {
        RevertAllToDefaults();
        m_lastEtag.clear();
        return {false, true, "no_fetcher"};
    }
    if (IsFetchBackedOff(currentMs))
    {
        RevertAllToDefaults();
        return {false, true, "fetch_backoff"};
    }

    const CustomVisualsFetchResponse resp = m_fetcher(seasonCode, m_lastEtag);
    if (resp.httpStatus == 304)
    {
        // Keep active visuals and ETag intact when unchanged.
        m_backoffUntilMs = 0;
        return {true, false, "not_modified"};
    }
    if (resp.httpStatus != 200 || resp.body.empty())
    {
        m_backoffUntilMs = currentMs + kFailureBackoffMs;
        m_lastEtag.clear();
        RevertAllToDefaults();
        return {false, true, "fetch_empty"};
    }
    const auto result = LoadCombinedSliceJson(resp.body, seasonCode);
    if (result.accepted)
    {
        m_backoffUntilMs = 0;
        m_lastEtag = resp.etag;
    }
    else
    {
        m_lastEtag.clear();
    }
    return result;
}

struct CustomVisualsClient::PendingFetchSlot
{
    std::mutex mutex;
    bool hasResult = false;
    std::uint64_t generation = 0;
    std::string seasonCode;
    CustomVisualsFetchResponse response;
    std::int64_t completedMs = 0;
};

void CustomVisualsClient::RequestAsyncFetchForSeason(
    std::string_view seasonCode,
    std::string_view serverKey,
    std::int64_t nowMs)
{
    const std::int64_t currentMs = nowMs >= 0
        ? nowMs
        : std::chrono::duration_cast<std::chrono::milliseconds>(
              std::chrono::steady_clock::now().time_since_epoch())
              .count();

    const std::string lowerSeason = ToLowerAscii(seasonCode);
    const std::string nextServer(serverKey);
    if ((!m_activeSeasonKey.empty() && m_activeSeasonKey != lowerSeason) ||
        (!m_activeServerKey.empty() && m_activeServerKey != nextServer))
    {
        RevertAllToDefaults();
        m_lastEtag.clear();
        m_backoffUntilMs = 0;
    }
    m_activeSeasonKey = lowerSeason;
    m_activeServerKey = nextServer;

    if (!m_fetcher || IsFetchBackedOff(currentMs))
    {
        return;
    }

    if (!m_pendingSlot)
    {
        m_pendingSlot = std::make_shared<PendingFetchSlot>();
    }

    const std::uint64_t gen = ++m_fetchGeneration;
    CustomVisualsFetchFn fetcherCopy = m_fetcher;
    std::string seasonCopy(seasonCode);
    std::string etagCopy = m_lastEtag;
    std::shared_ptr<PendingFetchSlot> slot = m_pendingSlot;

    std::thread([fetcherCopy = std::move(fetcherCopy), seasonCopy = std::move(seasonCopy), etagCopy = std::move(etagCopy), gen, slot]() mutable {
        CustomVisualsFetchResponse resp;
        try
        {
            resp = fetcherCopy(seasonCopy, etagCopy);
        }
        catch (...)
        {
            resp = {};
        }
        const std::int64_t doneMs = std::chrono::duration_cast<std::chrono::milliseconds>(
                                        std::chrono::steady_clock::now().time_since_epoch())
                                        .count();
        std::lock_guard<std::mutex> lock(slot->mutex);
        if (!slot->hasResult || gen >= slot->generation)
        {
            slot->hasResult = true;
            slot->generation = gen;
            slot->seasonCode = std::move(seasonCopy);
            slot->response = std::move(resp);
            slot->completedMs = doneMs;
        }
    }).detach();
}

bool CustomVisualsClient::ApplyPendingFetchResult(std::int64_t nowMs)
{
    if (!m_pendingSlot)
    {
        return false;
    }

    std::uint64_t gen = 0;
    std::string seasonCode;
    CustomVisualsFetchResponse resp;
    std::int64_t doneMs = 0;
    {
        std::lock_guard<std::mutex> lock(m_pendingSlot->mutex);
        if (!m_pendingSlot->hasResult)
        {
            return false;
        }
        m_pendingSlot->hasResult = false;
        gen = m_pendingSlot->generation;
        seasonCode = std::move(m_pendingSlot->seasonCode);
        resp = std::move(m_pendingSlot->response);
        doneMs = m_pendingSlot->completedMs;
    }

    // Drop stale response if another map/season change started after this request.
    if (gen != m_fetchGeneration.load())
    {
        return false;
    }

    constexpr std::int64_t kFailureBackoffMs = 120000;
    const std::int64_t currentMs = nowMs >= 0 ? nowMs : doneMs;
    if (resp.httpStatus == 304)
    {
        m_backoffUntilMs = 0;
        return true;
    }
    if (resp.httpStatus != 200 || resp.body.empty())
    {
        m_backoffUntilMs = currentMs + kFailureBackoffMs;
        m_lastEtag.clear();
        RevertAllToDefaults();
        return true;
    }
    const auto result = LoadCombinedSliceJson(resp.body, seasonCode);
    if (result.accepted)
    {
        m_backoffUntilMs = 0;
        m_lastEtag = std::move(resp.etag);
    }
    else
    {
        m_lastEtag.clear();
    }
    return true;
}

CustomVisualsClient& GlobalCustomVisualsClient()
{
    static CustomVisualsClient instance;
    return instance;
}
} // namespace Render::Look
