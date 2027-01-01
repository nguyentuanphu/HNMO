// <copyright file="HdVisualsProfile.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include "Data/GameConfig/GameConfigValidation.h"

#include <array>
#include <cstdint>
#include <optional>
#include <string>
#include <string_view>
#include <vector>

namespace Render::Look
{
/// Canonical visual profile tiers shared identically across Web (AM), Desktop (AB), and Hub Catalog (AF).
enum class VisualProfileId : std::uint8_t
{
    Classic,
    Enhanced,
    HD,
};

enum class TextureQualityTier : std::uint8_t
{
    Low,
    Medium,
    High,
    Ultra,
};

enum class DynamicLightsMode : std::uint8_t
{
    Off,
    Legacy32,
    Grid128,
};

enum class ConsumerSurfaceId : std::uint8_t
{
    WebAm,
    DesktopAb,
    HubCatalogAf,
};

struct GameplayParityGuard
{
    bool purePresentationOnly = true;
    bool statDeltaAllowed = false;
    bool classicAutoPlayLockedOff = true;
    bool classicEndgameLockedOff = true;
    bool hitboxesUnchanged = true;
    bool dropRatesUnchanged = true;

    [[nodiscard]] bool IsStrictValid() const
    {
        return purePresentationOnly && !statDeltaAllowed && classicAutoPlayLockedOff &&
               classicEndgameLockedOff && hitboxesUnchanged && dropRatesUnchanged;
    }
};

struct UpgradeGlowTier
{
    int level = 7;
    float emissiveIntensityMin = 0.25f;
    float emissiveIntensityMax = 0.55f;
    float pulseSpeedHz = 0.45f;
    float rimStrength = 0.25f;
    float sheenStrength = 0.20f;
    float sheenSweepSpeed = 0.35f;
    int particleCountCap = 4;
    std::array<float, 3> tintRgb{0.92f, 0.72f, 0.36f};
    int statBonus = 0; // Pure visual invariant: must remain 0.
};

struct ItemUpgradeGlowConfig
{
    bool enabled = true;
    float globalIntensityScale = 1.0f;
    bool pureVisualOnly = true;
    std::array<UpgradeGlowTier, 9> tiers{}; // Levels +7 .. +15.
};

struct WingsAndAuraConfig
{
    float wingsGlowScale = 0.6f;
    int auraParticleBudget = 32;
    bool wingShadowEnabled = false;
    bool classicWingPurityGuard = true;
};

struct SpecularAndShadingConfig
{
    float specularStrength = 0.0f;
    bool normalMapEnabled = false;
    bool ormMapEnabled = false;
    DynamicLightsMode dynamicLightsMode = DynamicLightsMode::Off;
    bool lightGridEnabled = false;
    bool reflectionProbeEnabled = false;
    bool ssaoEnabled = false;
    bool bloomEnabled = false;
    bool weatherSurfaceWetnessEnabled = false;
    bool selectionOutlineEnabled = false;
};

struct HdVisualPackManifestRef
{
    std::string manifestSchemaRef = "https://hnmo.au/schemas/hub-brain-v2-signed-manifest.v1.json";
    std::string domainSeparator = "HNMO-BRAIN-MANIFEST-V2\n";
    std::string manifestKind = "hd-visual-pack";
    std::string manifestId = "hd-pack-builtin";
    int revision = 1;
    std::string keyId = "0000000000000000";
    std::string contentSha256 = "0000000000000000000000000000000000000000000000000000000000000000";
    bool optionalWhenClassic = true;
};

struct AutoFallbackConfig
{
    bool enabled = true;
    double gpuP90BudgetMs = 6.5;
    double wallP90BudgetMs = 12.5;
    double warmupDiscardMs = 600.0;
    double hitchSpikeDiscardMs = 250.0;
    int minVramMb = 512;
    int consecutiveSlowFrames = 120;
    std::array<VisualProfileId, 3> fallbackChain{
        VisualProfileId::HD,
        VisualProfileId::Enhanced,
        VisualProfileId::Classic,
    };
    bool respectUserLock = false;
    bool disableHalfTextureRegression = true;
    int cooldownSeconds = 60;
};

struct HdVisualsProfile
{
    int schemaVersion = 1;
    VisualProfileId profileId = VisualProfileId::Classic;
    ConsumerSurfaceId consumerSurface = ConsumerSurfaceId::DesktopAb;
    int revision = 1;
    std::string updatedAtUtc = "2026-12-30T00:00:00Z";
    GameplayParityGuard gameplayParity{};
    ItemUpgradeGlowConfig itemUpgradeGlow{};
    WingsAndAuraConfig wingsAndAura{};
    SpecularAndShadingConfig specularAndShading{};
    int anisotropyLevel = 4;
    float renderScale = 1.0f;
    float uiNativeScaleLocked = 1.0f;
    TextureQualityTier textureQuality = TextureQualityTier::Medium;
    HdVisualPackManifestRef packAssetManifestRef{};
    AutoFallbackConfig autoFallback{};
    bool officePcCompatMode = false;
};

struct VisualProfileValidationResult
{
    bool ok = false;
    std::string errorCode;
};

struct ComputedUpgradeGlowVisual
{
    bool active = false;
    int level = 0;
    float emissiveIntensity = 0.0f;
    float rimStrength = 0.0f;
    float sheenStrength = 0.0f;
    float sheenSweepSpeed = 0.0f;
    int particleCountCap = 0;
    std::array<float, 3> tintRgb{0.0f, 0.0f, 0.0f};
    int statBonus = 0; // Guaranteed 0.
};

struct VisualTexts
{
    std::string labelEn;
    std::string labelVi;
};

inline constexpr std::string_view kBrainManifestSchemaUrl =
    "https://hnmo.au/schemas/hub-brain-v2-signed-manifest.v1.json";
inline constexpr std::string_view kBrainManifestDomainSeparator = "HNMO-BRAIN-MANIFEST-V2\n";
inline constexpr std::string_view kHdVisualPackKind = "hd-visual-pack";
inline constexpr float kUiNativeScaleLocked = 1.0f;
inline constexpr float kRenderScaleMin = 0.50f;
inline constexpr float kRenderScaleMax = 1.00f;
inline constexpr float kEnhancedRenderScaleMin = 0.67f;

/// Parses strictly canonical case-sensitive visual profile IDs: "Classic", "Enhanced", "HD".
[[nodiscard]] std::optional<VisualProfileId> ParseVisualProfileId(std::string_view text);
[[nodiscard]] std::string_view FormatVisualProfileId(VisualProfileId profile);
[[nodiscard]] LookPreset ToLookPreset(VisualProfileId profile);

/// Clamps requested anisotropy taps to [1, min(16, gpuMaxAnisotropy)] as a valid power of two.
[[nodiscard]] int ClampAnisotropyForProfile(VisualProfileId profile, int requested, int gpuMaxAnisotropy = 16);

/// Clamps 3D world render scale while keeping UI scale locked strictly at 1.0x.
[[nodiscard]] float ClampRenderScaleForProfile(VisualProfileId profile, float requestedScale);

/// Builds the canonical default HNMO Desktop (AB) profile with own-spec +7..+15 glow curve.
[[nodiscard]] HdVisualsProfile DefaultHdVisualsProfile(VisualProfileId profile = VisualProfileId::Classic,
                                                         ConsumerSurfaceId surface = ConsumerSurfaceId::DesktopAb);

/// Validates profile invariants, Classic purity, HD grid rules, glow +7..+15 table, and pack metadata.
[[nodiscard]] VisualProfileValidationResult ValidateVisualProfile(const HdVisualsProfile& profile,
                                                                  bool classicSeason = false);

/// Parses and validates a JSON visual profile payload; fails closed on schema or invariant mismatch.
[[nodiscard]] std::optional<HdVisualsProfile> ParseVisualProfileJson(std::string_view jsonText,
                                                                     bool classicSeason = false,
                                                                     std::string* errorOut = nullptr);

/// Enforces Classic 0.97d purity guardrails onto a profile when classicSeason is active.
[[nodiscard]] HdVisualsProfile EnforceClassicPurity(const HdVisualsProfile& profile);

/// Computes visual-only +7..+15 glow shader inputs (statBonus always remains 0).
[[nodiscard]] ComputedUpgradeGlowVisual ComputeItemUpgradeGlowVisual(const HdVisualsProfile& profile,
                                                                       int itemLevel,
                                                                       float elapsedSeconds,
                                                                       float crowdDensityScale = 1.0f);

/// Verifies signed hd-visual-pack metadata fail-closed; on failure falls back cleanly to Classic.
[[nodiscard]] bool VerifyHdPackBinding(const HdVisualPackManifestRef& ref,
                                       bool signatureAndTtlVerified,
                                       bool hasPathTraversal,
                                       std::string* errorOut = nullptr);

/// Validates 3-surface parity across Web (AM), Desktop (AB), and Hub Catalog (AF).
[[nodiscard]] bool CheckSurfaceParityTriplet(const HdVisualsProfile& webAm,
                                             const HdVisualsProfile& desktopAb,
                                             const HdVisualsProfile& hubCatalogAf,
                                             std::string* errorOut = nullptr);

/// Returns the canonical profile matching the active desktop settings, or nullopt if customized.
[[nodiscard]] std::optional<VisualProfileId> DetectVisualProfile(bool isEnhancedLook,
                                                                 int anisotropyLevel,
                                                                 int antialiasingSamples,
                                                                 bool wingShadowEnabled,
                                                                 bool enhancedLighting,
                                                                 bool dynamicLights,
                                                                 bool postProcessing);

/// Returns localized EN/VI labels/notices matching CLIENT-HD-VISUALS-AND-GLOW.md (0 GitHub links).
[[nodiscard]] VisualTexts GetVisualProfileLabel(VisualProfileId profile);
[[nodiscard]] VisualTexts GetFallbackStepDownNotice();
[[nodiscard]] VisualTexts GetFallbackLockedHint();
[[nodiscard]] VisualTexts GetPackVerifyFailedNotice();

/// Office PC / Integrated GPU Compatibility preset (AN-110-W3-OFFICE-PC-COMPAT-PROFILE).
[[nodiscard]] HdVisualsProfile OfficePcCompatibilityProfile(ConsumerSurfaceId surface = ConsumerSurfaceId::DesktopAb);
[[nodiscard]] HdVisualsProfile ApplyOfficePcCompatibilityPreset(const HdVisualsProfile& base);
[[nodiscard]] bool IsHeavyPostFxDisabledForOfficePc(const HdVisualsProfile& profile);
[[nodiscard]] bool DetectIntegratedOrOfficeGpu(std::string_view rendererOrAdapterName, int reportedVramMb);
[[nodiscard]] VisualTexts GetOfficePcCompatLabel();
[[nodiscard]] VisualTexts GetOfficePcCompatDescription();

/// Weak-GPU auto-fallback state machine aligned to C1-C5 6.5 ms GPU / 12.5 ms wall budgets.
class VisualAutoFallbackStateMachine
{
public:
    explicit VisualAutoFallbackStateMachine(VisualProfileId requestedProfile,
                                            int reportedVramMb,
                                            bool classicSeason = false,
                                            AutoFallbackConfig config = {});

    struct StepOutcome
    {
        VisualProfileId activeProfile = VisualProfileId::Classic;
        bool downgraded = false;
        bool hintEmitted = false;
        bool halfTexturesFallback = false;
        std::string noticeEn;
        std::string noticeVi;
    };

    /// Evaluates one frame's GPU and wall timings at steady clock `nowMs`.
    StepOutcome RecordFrame(double nowMs, double gpuMs, double wallMs);

    /// Marks transient crash-recovery sentinel (disables/recovers halfTexturesFallback after 3 healthy frames).
    void MarkCrashRecoverySentinel(bool halfTextureFallback);

    [[nodiscard]] VisualProfileId ActiveProfile() const { return m_activeProfile; }
    [[nodiscard]] bool HalfTexturesFallback() const { return m_halfTexturesFallback; }
    [[nodiscard]] int SlowFrameStreak() const { return m_slowFrameStreak; }
    [[nodiscard]] int HealthyFrameStreak() const { return m_healthyFrameStreak; }

private:
    AutoFallbackConfig m_config;
    VisualProfileId m_activeProfile = VisualProfileId::Classic;
    bool m_classicSeason = false;
    bool m_halfTexturesFallback = false;
    std::optional<double> m_firstFrameMs;
    double m_lastDowngradeMs = -1e12;
    int m_slowFrameStreak = 0;
    int m_healthyFrameStreak = 0;
    bool m_hintShownForTier = false;
};
} // namespace Render::Look
