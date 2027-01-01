// <copyright file="CustomVisualsClient.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include <array>
#include <atomic>
#include <cstdint>
#include <functional>
#include <memory>
#include <optional>
#include <string>
#include <string_view>
#include <vector>

namespace Render::Look
{
inline constexpr std::size_t kMaxClientCustomSliceBytes = 5120; // 5 KB hard cap per client slice
inline constexpr std::size_t kMaxCombinedCustomVisualsBytes = 20480; // 20 KB hard cap for combined /portal/custom-visuals response
inline constexpr std::size_t kMaxTintPresets = 32;
inline constexpr std::size_t kMaxWeatherEntries = 64;
inline constexpr std::size_t kMaxOverheadTitleCodepoints = 24;
inline constexpr std::size_t kMaxPvMRankTiers = 12;

inline constexpr float kMaxTintEmissiveStrength = 1.5f;
inline constexpr float kMinWeatherIntensity = 0.1f;
inline constexpr float kMaxWeatherIntensity = 1.0f;

enum class CustomWeatherMode : std::uint8_t
{
    None,
    Snow,
    Rain,
    Sunset,
    Night,
    FestivalLanterns,
};

struct CustomTintPreset
{
    int itemGroup = 0;
    int itemNumber = 0;
    int minUpgradeLevel = 0;
    std::array<float, 3> baseTintRgb{1.0f, 1.0f, 1.0f};
    std::array<float, 3> emissiveRgb{0.0f, 0.0f, 0.0f};
    float emissiveStrength = 0.0f;
    std::string labelEn;
    std::string labelVi;
    bool disableInPvpZones = false;
    bool preservesRealStats = true;
    bool mutatesItemSerialization = false;
};

struct ResolvedItemTint
{
    bool active = false;
    std::array<float, 3> baseTintRgb{1.0f, 1.0f, 1.0f};
    std::array<float, 3> emissiveRgb{0.0f, 0.0f, 0.0f};
    float emissiveStrength = 0.0f;
    bool preservesRealStats = true;
    bool mutatesItemSerialization = false;
};

struct CustomWeatherEntry
{
    int mapId = -1;
    CustomWeatherMode mode = CustomWeatherMode::None;
    float intensity = 0.5f;
    std::optional<std::array<float, 3>> tintRgb;
    std::int64_t startUnixSeconds = 0;
    std::int64_t endUnixSeconds = 0;
};

struct ResolvedWeatherState
{
    bool active = false;
    CustomWeatherMode mode = CustomWeatherMode::None;
    float intensity = 0.0f;
    float particleScale = 1.0f;
    std::optional<std::array<float, 3>> tintRgb;
};

struct CustomOverheadTitleEntry
{
    std::string titleId;
    std::string textEn;
    std::string textVi;
};

struct GuildCrestGlowConfig
{
    bool enabled = false;
    std::array<float, 3> colorRgb{1.0f, 1.0f, 1.0f};
    float intensity = 0.0f;
    bool zeroGameplayStatChange = true;
};

struct ResolvedTitleAndCrest
{
    bool hasTitle = false;
    std::string sanitizedTitleText;
    bool crestGlowActive = false;
    std::array<float, 3> crestGlowRgb{0.0f, 0.0f, 0.0f};
    float crestGlowIntensity = 0.0f;
    bool zeroGameplayStatChange = true;
};

struct PvMRankTier
{
    std::string rankId;
    std::string labelEn;
    std::string labelVi;
    int pvmDamageBonusPercent = 0;
    int pvmDefenseBonusPercent = 0;
    int pvmExpBonusPercent = 0;
    bool pvpBonusDisabled = true;
};

struct FunTransformRingConfig
{
    std::string ringId;
    int transformMonsterId = 0;
    std::string labelEn;
    std::string labelVi;
    bool safezoneOnly = true;
    bool zeroPvpAdvantage = true;
};

struct ResolvedRankAndRing
{
    bool hasRank = false;
    std::string badgeLabel;
    int effectivePvmDamageBonusPercent = 0;
    int effectivePvmDefenseBonusPercent = 0;
    int effectivePvmExpBonusPercent = 0;
    bool transformActive = false;
    int transformMonsterId = -1;
    bool hitboxUnchanged = true;
    bool zeroPvpAdvantage = true;
};

struct CustomSliceLoadResult
{
    bool accepted = false;
    bool revertedToDefaults = false;
    std::string errorCode;
};

/**
 * Lightweight, editor-free desktop client consumer for verified < 5 KB custom visual module slices:
 * shader-tint item/wing reskins, map weather & festival mode, overhead titles & crest glow,
 * and PvM military rank badges & fun transform rings.
 */
class CustomVisualsClient
{
public:
    CustomSliceLoadResult LoadTintsJson(
        std::string_view jsonText,
        std::string_view seasonCode,
        std::string_view expectedSha256 = "");

    CustomSliceLoadResult LoadWeatherJson(
        std::string_view jsonText,
        std::string_view seasonCode,
        std::string_view expectedSha256 = "");

    CustomSliceLoadResult LoadTitlesJson(
        std::string_view jsonText,
        std::string_view expectedSha256 = "");

    CustomSliceLoadResult LoadRanksAndRingsJson(
        std::string_view jsonText,
        std::string_view expectedSha256 = "");

    /// Loads AD's combined GET /portal/custom-visuals?season=<season> JSON payload.
    /// Reverts all sections to defaults on enabled:false, invalid JSON, or > 20 KB.
    CustomSliceLoadResult LoadCombinedSliceJson(
        std::string_view jsonText,
        std::string_view seasonCode);

    struct CustomVisualsFetchResponse
    {
        int httpStatus = 0; // 200 OK, 304 Not Modified, 204 No Content, 0 transport error
        std::string body;
        std::string etag;
    };

    /// Injectable HTTP fetcher returning status, body, and ETag for GET /portal/custom-visuals.
    using CustomVisualsFetchFn = std::function<CustomVisualsFetchResponse(std::string_view seasonCode, std::string_view ifNoneMatchEtag)>;
    void SetSliceFetcher(CustomVisualsFetchFn fetcher) { m_fetcher = std::move(fetcher); }

    [[nodiscard]] const std::string& LastEtag() const noexcept { return m_lastEtag; }

    /// Fetches once per season/server/map-change with 2-minute failure backoff and clean realm resets.
    CustomSliceLoadResult FetchAndApplyForSeason(
        std::string_view seasonCode,
        std::string_view serverKey = {},
        std::int64_t nowMs = -1);

    /// Starts an asynchronous background fetch (non-blocking) with a generation counter.
    /// Any response from an older map/season change is discarded by ApplyPendingFetchResult().
    void RequestAsyncFetchForSeason(
        std::string_view seasonCode,
        std::string_view serverKey = {},
        std::int64_t nowMs = -1);

    /// Applies a completed background fetch on the main thread if its generation still matches.
    /// Returns true when a matching result was applied.
    bool ApplyPendingFetchResult(std::int64_t nowMs = -1);

    [[nodiscard]] bool IsFetchBackedOff(std::int64_t nowMs) const noexcept;
    [[nodiscard]] std::uint64_t FetchGeneration() const noexcept { return m_fetchGeneration.load(); }

    void RevertAllToDefaults();

    [[nodiscard]] bool HasActiveTints() const noexcept { return m_tintsEnabled && !m_tintPresets.empty(); }
    [[nodiscard]] bool HasActiveWeather() const noexcept { return m_weatherEnabled && !m_weatherEntries.empty(); }
    [[nodiscard]] bool HasActiveTitles() const noexcept { return m_titlesEnabled; }
    [[nodiscard]] bool HasActiveRanksOrRings() const noexcept { return m_ranksEnabled; }

    [[nodiscard]] ResolvedItemTint ResolveItemTint(
        int itemGroup,
        int itemNumber,
        int upgradeLevel,
        bool inPvpZone,
        bool officePcCompatMode,
        bool lowPower15Fps = false) const;

    [[nodiscard]] ResolvedWeatherState ResolveWeatherForMap(
        int mapId,
        std::int64_t nowUnixSeconds,
        bool lowSpecOrMobile,
        bool officePcCompatMode,
        bool lowPower15Fps = false) const;

    [[nodiscard]] ResolvedTitleAndCrest ResolveOverheadTitle(
        std::string_view titleId,
        std::string_view locale,
        bool guildCrestGlowEligible,
        bool officePcCompatMode,
        bool lowPower15Fps = false) const;

    [[nodiscard]] ResolvedRankAndRing ResolveRankAndRingVisual(
        std::string_view rankId,
        std::string_view ringId,
        std::string_view locale,
        bool isPvpOrCompetitiveZone,
        bool inSafezone) const;

    [[nodiscard]] static std::optional<std::string> SanitizeOverheadTitleText(std::string_view utf8);
    [[nodiscard]] static std::optional<CustomWeatherMode> ParseWeatherMode(std::string_view modeText);
    [[nodiscard]] static std::optional<std::size_t> CountUtf8CodepointsValidated(std::string_view utf8);

private:
    bool m_tintsEnabled = false;
    std::vector<CustomTintPreset> m_tintPresets;

    bool m_weatherEnabled = false;
    std::vector<CustomWeatherEntry> m_weatherEntries;

    bool m_titlesEnabled = false;
    std::vector<CustomOverheadTitleEntry> m_titles;
    GuildCrestGlowConfig m_crestGlow{};

    bool m_ranksEnabled = false;
    std::vector<PvMRankTier> m_ranks;
    std::vector<FunTransformRingConfig> m_rings;

    CustomVisualsFetchFn m_fetcher;
    std::string m_activeSeasonKey;
    std::string m_activeServerKey;
    std::string m_lastEtag;
    std::int64_t m_backoffUntilMs = 0;

    struct PendingFetchSlot;
    std::atomic<std::uint64_t> m_fetchGeneration{0};
    std::shared_ptr<PendingFetchSlot> m_pendingSlot;
};

[[nodiscard]] CustomVisualsClient& GlobalCustomVisualsClient();
} // namespace Render::Look
