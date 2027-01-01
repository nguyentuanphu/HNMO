// <copyright file="HdVisualsProfile.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "Render/Look/HdVisualsProfile.h"

#include "json.hpp"

#include <algorithm>
#include <cctype>
#include <cmath>

namespace Render::Look
{
namespace
{
using nlohmann::json;

constexpr float kTwoPi = 6.28318530717958647692f;
constexpr float kMaxShaderEmissive = 12.0f;
constexpr int kHealthyFramesRequired = 3;

constexpr std::array<UpgradeGlowTier, 9> kOwnSpecGlowTiers{{
    {7, 0.25f, 0.55f, 0.45f, 0.25f, 0.20f, 0.35f, 4, {0.92f, 0.72f, 0.36f}, 0},
    {8, 0.40f, 0.80f, 0.60f, 0.35f, 0.32f, 0.50f, 6, {0.96f, 0.76f, 0.32f}, 0},
    {9, 0.55f, 1.10f, 0.75f, 0.48f, 0.45f, 0.65f, 8, {1.00f, 0.80f, 0.28f}, 0},
    {10, 0.80f, 1.60f, 0.95f, 0.62f, 0.62f, 0.85f, 12, {1.00f, 0.68f, 0.26f}, 0},
    {11, 1.10f, 2.15f, 1.15f, 0.78f, 0.80f, 1.05f, 16, {1.00f, 0.78f, 0.42f}, 0},
    {12, 1.45f, 2.80f, 1.35f, 0.95f, 0.98f, 1.30f, 22, {0.66f, 0.84f, 1.00f}, 0},
    {13, 1.85f, 3.60f, 1.60f, 1.15f, 1.18f, 1.60f, 28, {0.58f, 0.92f, 1.00f}, 0},
    {14, 2.35f, 4.60f, 1.90f, 1.38f, 1.40f, 1.95f, 38, {1.00f, 0.56f, 0.48f}, 0},
    {15, 3.00f, 5.80f, 2.20f, 1.60f, 1.65f, 2.35f, 48, {1.00f, 0.88f, 0.62f}, 0},
}};

bool IsLowerHex(std::string_view value, std::size_t expectedLen)
{
    if (value.size() != expectedLen)
        return false;
    return std::all_of(value.begin(), value.end(),
                       [](unsigned char ch) { return (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f'); });
}

bool IsValidManifestId(std::string_view id)
{
    if (id.size() < 4 || id.size() > 64)
        return false;
    const auto first = static_cast<unsigned char>(id.front());
    if (!((first >= '0' && first <= '9') || (first >= 'a' && first <= 'z')))
        return false;
    return std::all_of(id.begin(), id.end(), [](unsigned char ch) {
        return (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'z') || ch == '_' || ch == '-';
    });
}

bool IsValidUtcTimestamp(std::string_view ts)
{
    if (ts.size() < 20 || ts.size() > 24 || ts.back() != 'Z')
        return false;
    if (ts[4] != '-' || ts[7] != '-' || ts[10] != 'T' || ts[13] != ':' || ts[16] != ':')
        return false;
    auto isDigit = [](char ch) { return ch >= '0' && ch <= '9'; };
    for (std::size_t idx : {0u, 1u, 2u, 3u, 5u, 6u, 8u, 9u, 11u, 12u, 14u, 15u, 17u, 18u})
    {
        if (!isDigit(ts[idx]))
            return false;
    }
    if (ts.size() > 20)
    {
        if (ts[19] != '.')
            return false;
        for (std::size_t i = 20; i < ts.size() - 1; ++i)
        {
            if (!isDigit(ts[i]))
                return false;
        }
    }
    return true;
}

bool IsPowerOfTwoTap(int tap)
{
    return tap == 1 || tap == 2 || tap == 4 || tap == 8 || tap == 16;
}

int MinVramForProfile(VisualProfileId profile)
{
    switch (profile)
    {
    case VisualProfileId::HD:
        return 3072;
    case VisualProfileId::Enhanced:
        return 1536;
    case VisualProfileId::Classic:
        return 512;
    }
    return 512;
}

std::optional<ConsumerSurfaceId> ParseSurfaceId(std::string_view text)
{
    if (text == "web-am")
        return ConsumerSurfaceId::WebAm;
    if (text == "desktop-ab")
        return ConsumerSurfaceId::DesktopAb;
    if (text == "hub-catalog-af")
        return ConsumerSurfaceId::HubCatalogAf;
    return std::nullopt;
}

std::optional<TextureQualityTier> ParseTextureQuality(std::string_view text)
{
    if (text == "low")
        return TextureQualityTier::Low;
    if (text == "medium")
        return TextureQualityTier::Medium;
    if (text == "high")
        return TextureQualityTier::High;
    if (text == "ultra")
        return TextureQualityTier::Ultra;
    return std::nullopt;
}

std::optional<DynamicLightsMode> ParseDynamicLightsMode(std::string_view text)
{
    if (text == "off")
        return DynamicLightsMode::Off;
    if (text == "legacy-32")
        return DynamicLightsMode::Legacy32;
    if (text == "grid-128")
        return DynamicLightsMode::Grid128;
    return std::nullopt;
}
} // namespace

std::optional<VisualProfileId> ParseVisualProfileId(std::string_view text)
{
    if (text == "Classic")
        return VisualProfileId::Classic;
    if (text == "Enhanced")
        return VisualProfileId::Enhanced;
    if (text == "HD")
        return VisualProfileId::HD;
    return std::nullopt;
}

std::string_view FormatVisualProfileId(VisualProfileId profile)
{
    switch (profile)
    {
    case VisualProfileId::Classic:
        return "Classic";
    case VisualProfileId::Enhanced:
        return "Enhanced";
    case VisualProfileId::HD:
        return "HD";
    }
    return "Classic";
}

LookPreset ToLookPreset(VisualProfileId profile)
{
    return profile == VisualProfileId::Classic ? LookPreset::Classic : LookPreset::Enhanced;
}

std::optional<VisualProfileId> DetectVisualProfile(bool isEnhancedLook,
                                                   int anisotropyLevel,
                                                   int antialiasingSamples,
                                                   bool wingShadowEnabled,
                                                   bool enhancedLighting,
                                                   bool dynamicLights,
                                                   bool postProcessing)
{
    if (!isEnhancedLook && anisotropyLevel == 4 && antialiasingSamples == 0 && !wingShadowEnabled &&
        !enhancedLighting && !dynamicLights && !postProcessing)
    {
        return VisualProfileId::Classic;
    }

    if (isEnhancedLook && anisotropyLevel == 8 && antialiasingSamples == 2 && wingShadowEnabled &&
        enhancedLighting && dynamicLights && postProcessing)
    {
        return VisualProfileId::Enhanced;
    }

    if (isEnhancedLook && anisotropyLevel >= 16 && antialiasingSamples == 4 && wingShadowEnabled &&
        enhancedLighting && dynamicLights && postProcessing)
    {
        return VisualProfileId::HD;
    }

    return std::nullopt;
}

int ClampAnisotropyForProfile(VisualProfileId profile, int requested, int gpuMaxAnisotropy)
{
    const int gpuCap = std::clamp(gpuMaxAnisotropy, 1, 16);
    int minTap = 1;
    int maxTap = 4;
    if (profile == VisualProfileId::Enhanced)
    {
        minTap = 2;
        maxTap = 8;
    }
    else if (profile == VisualProfileId::HD)
    {
        minTap = 4;
        maxTap = 16;
    }

    const int capped = std::min(std::clamp(requested, minTap, maxTap), gpuCap);
    for (int tap : {16, 8, 4, 2, 1})
    {
        if (tap <= capped)
            return tap;
    }
    return 1;
}

float ClampRenderScaleForProfile(VisualProfileId profile, float requestedScale)
{
    if (!std::isfinite(requestedScale))
        return 1.0f;
    const float minScale = profile == VisualProfileId::Classic ? kRenderScaleMin : kEnhancedRenderScaleMin;
    return std::clamp(requestedScale, minScale, kRenderScaleMax);
}

HdVisualsProfile DefaultHdVisualsProfile(VisualProfileId profile, ConsumerSurfaceId surface)
{
    HdVisualsProfile out;
    out.schemaVersion = 1;
    out.profileId = profile;
    out.consumerSurface = surface;
    out.revision = 1;
    out.updatedAtUtc = "2026-12-30T00:00:00Z";
    out.gameplayParity = GameplayParityGuard{};
    out.itemUpgradeGlow.enabled = true;
    out.itemUpgradeGlow.globalIntensityScale = 1.0f;
    out.itemUpgradeGlow.pureVisualOnly = true;
    out.itemUpgradeGlow.tiers = kOwnSpecGlowTiers;
    out.uiNativeScaleLocked = kUiNativeScaleLocked;

    switch (profile)
    {
    case VisualProfileId::Classic:
        out.wingsAndAura = {0.6f, 32, false, true};
        out.specularAndShading = {0.0f, false, false, DynamicLightsMode::Legacy32, false, false, false, false, false,
                                  false};
        out.anisotropyLevel = 4;
        out.renderScale = 1.0f;
        out.textureQuality = TextureQualityTier::Medium;
        out.packAssetManifestRef.manifestId = "hd-pack-classic";
        out.packAssetManifestRef.optionalWhenClassic = true;
        out.autoFallback.minVramMb = 512;
        break;

    case VisualProfileId::Enhanced:
        out.wingsAndAura = {1.0f, 96, true, true};
        out.specularAndShading = {0.75f, true, true, DynamicLightsMode::Grid128, true, false, false, true, false, true};
        out.anisotropyLevel = 8;
        out.renderScale = 0.85f;
        out.textureQuality = TextureQualityTier::High;
        out.packAssetManifestRef.manifestId = "hd-pack-enhanced";
        out.packAssetManifestRef.optionalWhenClassic = false;
        out.autoFallback.minVramMb = 1536;
        break;

    case VisualProfileId::HD:
        out.wingsAndAura = {1.35f, 192, true, true};
        out.specularAndShading = {1.0f, true, true, DynamicLightsMode::Grid128, true, true, true, true, true, true};
        out.anisotropyLevel = 16;
        out.renderScale = 1.0f;
        out.textureQuality = TextureQualityTier::Ultra;
        out.packAssetManifestRef.manifestId = "hd-pack-ultra";
        out.packAssetManifestRef.optionalWhenClassic = false;
        out.autoFallback.minVramMb = 3072;
        break;
    }

    return out;
}

VisualProfileValidationResult ValidateVisualProfile(const HdVisualsProfile& profile, bool classicSeason)
{
    if (profile.schemaVersion != 1)
        return {false, "invalid_schema_version"};
    if (profile.revision < 1)
        return {false, "invalid_revision"};
    if (!IsValidUtcTimestamp(profile.updatedAtUtc))
        return {false, "invalid_updated_at_utc"};
    if (!profile.gameplayParity.IsStrictValid())
        return {false, "gameplay_parity_violated"};
    if (std::fabs(profile.uiNativeScaleLocked - kUiNativeScaleLocked) > 1e-4f)
        return {false, "ui_scale_must_stay_native_1x"};
    if (!std::isfinite(profile.renderScale) || profile.renderScale < kRenderScaleMin ||
        profile.renderScale > kRenderScaleMax)
        return {false, "invalid_render_scale"};
    if (!IsPowerOfTwoTap(profile.anisotropyLevel))
        return {false, "invalid_anisotropy_tap"};
    if (!profile.itemUpgradeGlow.pureVisualOnly)
        return {false, "item_glow_must_be_pure_visual"};
    if (!std::isfinite(profile.itemUpgradeGlow.globalIntensityScale) ||
        profile.itemUpgradeGlow.globalIntensityScale < 0.0f || profile.itemUpgradeGlow.globalIntensityScale > 2.0f)
        return {false, "invalid_glow_intensity_scale"};

    for (std::size_t idx = 0; idx < profile.itemUpgradeGlow.tiers.size(); ++idx)
    {
        const UpgradeGlowTier& tier = profile.itemUpgradeGlow.tiers[idx];
        const int expectedLevel = 7 + static_cast<int>(idx);
        if (tier.level != expectedLevel)
            return {false, "glow_tier_level_mismatch"};
        if (tier.statBonus != 0)
            return {false, "glow_stat_bonus_forbidden"};
        if (!std::isfinite(tier.emissiveIntensityMin) || !std::isfinite(tier.emissiveIntensityMax) ||
            tier.emissiveIntensityMin < 0.0f || tier.emissiveIntensityMin > 8.0f ||
            tier.emissiveIntensityMax < 0.0f || tier.emissiveIntensityMax > 12.0f ||
            tier.emissiveIntensityMin > tier.emissiveIntensityMax)
            return {false, "invalid_glow_emissive_range"};
        if (!std::isfinite(tier.pulseSpeedHz) || tier.pulseSpeedHz < 0.0f || tier.pulseSpeedHz > 6.0f ||
            !std::isfinite(tier.rimStrength) || tier.rimStrength < 0.0f || tier.rimStrength > 2.0f ||
            !std::isfinite(tier.sheenStrength) || tier.sheenStrength < 0.0f || tier.sheenStrength > 2.0f ||
            !std::isfinite(tier.sheenSweepSpeed) || tier.sheenSweepSpeed < 0.0f || tier.sheenSweepSpeed > 4.0f ||
            tier.particleCountCap < 0 || tier.particleCountCap > 64)
            return {false, "invalid_glow_tier_parameters"};
        for (float c : tier.tintRgb)
        {
            if (!std::isfinite(c) || c < 0.0f || c > 1.0f)
                return {false, "invalid_glow_tint_rgb"};
        }
    }

    if (!std::isfinite(profile.wingsAndAura.wingsGlowScale) || profile.wingsAndAura.wingsGlowScale < 0.0f ||
        profile.wingsAndAura.wingsGlowScale > 2.0f || profile.wingsAndAura.auraParticleBudget < 0 ||
        profile.wingsAndAura.auraParticleBudget > 256)
        return {false, "invalid_wings_and_aura_bounds"};

    if ((profile.profileId == VisualProfileId::Classic || classicSeason) && !profile.wingsAndAura.classicWingPurityGuard)
        return {false, "classic_wing_purity_guard_required"};

    if (profile.profileId == VisualProfileId::Classic)
    {
        if (profile.anisotropyLevel > 4)
            return {false, "classic_anisotropy_exceeds_limit"};
        if (profile.textureQuality != TextureQualityTier::Low &&
            profile.textureQuality != TextureQualityTier::Medium)
            return {false, "classic_texture_quality_exceeds_limit"};
        if (profile.specularAndShading.normalMapEnabled || profile.specularAndShading.ormMapEnabled ||
            profile.specularAndShading.reflectionProbeEnabled || profile.specularAndShading.ssaoEnabled)
            return {false, "classic_pbr_shading_forbidden"};
    }
    else if (profile.profileId == VisualProfileId::Enhanced)
    {
        if (profile.anisotropyLevel < 2 || profile.anisotropyLevel > 8)
            return {false, "enhanced_anisotropy_out_of_range"};
        if (profile.renderScale < kEnhancedRenderScaleMin)
            return {false, "enhanced_render_scale_below_min"};
        if (profile.textureQuality != TextureQualityTier::Medium &&
            profile.textureQuality != TextureQualityTier::High)
            return {false, "enhanced_texture_quality_out_of_range"};
    }
    else if (profile.profileId == VisualProfileId::HD)
    {
        if (profile.anisotropyLevel < 4)
            return {false, "hd_anisotropy_below_min"};
        if (profile.renderScale < kEnhancedRenderScaleMin)
            return {false, "hd_render_scale_below_min"};
        if (profile.textureQuality != TextureQualityTier::High &&
            profile.textureQuality != TextureQualityTier::Ultra)
            return {false, "hd_texture_quality_out_of_range"};
        if (!profile.specularAndShading.lightGridEnabled ||
            profile.specularAndShading.dynamicLightsMode != DynamicLightsMode::Grid128)
            return {false, "hd_requires_grid128_lighting"};
    }

    if (profile.packAssetManifestRef.manifestSchemaRef != kBrainManifestSchemaUrl ||
        profile.packAssetManifestRef.domainSeparator != kBrainManifestDomainSeparator ||
        profile.packAssetManifestRef.manifestKind != kHdVisualPackKind ||
        !IsValidManifestId(profile.packAssetManifestRef.manifestId) || profile.packAssetManifestRef.revision < 1 ||
        !IsLowerHex(profile.packAssetManifestRef.keyId, 16) ||
        !IsLowerHex(profile.packAssetManifestRef.contentSha256, 64))
        return {false, "invalid_pack_manifest_ref"};

    if (profile.autoFallback.gpuP90BudgetMs < 2.0 || profile.autoFallback.gpuP90BudgetMs > 33.3 ||
        profile.autoFallback.wallP90BudgetMs < 4.0 || profile.autoFallback.wallP90BudgetMs > 50.0 ||
        profile.autoFallback.warmupDiscardMs < 0.0 || profile.autoFallback.warmupDiscardMs > 5000.0 ||
        profile.autoFallback.hitchSpikeDiscardMs < 50.0 || profile.autoFallback.hitchSpikeDiscardMs > 1000.0 ||
        profile.autoFallback.minVramMb < 256 || profile.autoFallback.minVramMb > 32768 ||
        profile.autoFallback.consecutiveSlowFrames < 3 || profile.autoFallback.consecutiveSlowFrames > 600 ||
        profile.autoFallback.cooldownSeconds < 10 || profile.autoFallback.cooldownSeconds > 600)
        return {false, "invalid_auto_fallback_config"};

    if (profile.autoFallback.fallbackChain[0] != VisualProfileId::HD ||
        profile.autoFallback.fallbackChain[1] != VisualProfileId::Enhanced ||
        profile.autoFallback.fallbackChain[2] != VisualProfileId::Classic)
        return {false, "invalid_fallback_chain_order"};

    return {true, {}};
}

std::optional<HdVisualsProfile> ParseVisualProfileJson(std::string_view jsonText,
                                                       bool classicSeason,
                                                       std::string* errorOut)
{
    json parsed = json::parse(jsonText.begin(), jsonText.end(), nullptr, false);
    if (parsed.is_discarded() || !parsed.is_object())
    {
        if (errorOut)
            *errorOut = "invalid_json";
        return std::nullopt;
    }

    auto requireStr = [&parsed](const char* key) -> std::optional<std::string> {
        const auto it = parsed.find(key);
        if (it == parsed.end() || !it->is_string())
            return std::nullopt;
        return it->get<std::string>();
    };

    const auto profileStr = requireStr("profileId");
    const auto surfaceStr = requireStr("consumerSurface");
    const auto updatedAt = requireStr("updatedAtUtc");
    const auto texStr = requireStr("textureQuality");
    if (!profileStr || !surfaceStr || !updatedAt || !texStr)
    {
        if (errorOut)
            *errorOut = "missing_required_fields";
        return std::nullopt;
    }

    const auto profileId = ParseVisualProfileId(*profileStr);
    const auto surfaceId = ParseSurfaceId(*surfaceStr);
    const auto texTier = ParseTextureQuality(*texStr);
    if (!profileId || !surfaceId || !texTier)
    {
        if (errorOut)
            *errorOut = "invalid_enum_value";
        return std::nullopt;
    }

    HdVisualsProfile profile = DefaultHdVisualsProfile(*profileId, *surfaceId);
    if (parsed.contains("schemaVersion") && parsed["schemaVersion"].is_number_integer())
        profile.schemaVersion = parsed["schemaVersion"].get<int>();
    else
        profile.schemaVersion = 0;

    if (parsed.contains("revision") && parsed["revision"].is_number_integer())
        profile.revision = parsed["revision"].get<int>();
    profile.updatedAtUtc = *updatedAt;
    profile.textureQuality = *texTier;

    if (parsed.contains("anisotropyLevel") && parsed["anisotropyLevel"].is_number_integer())
        profile.anisotropyLevel = parsed["anisotropyLevel"].get<int>();
    if (parsed.contains("renderScale") && parsed["renderScale"].is_number())
        profile.renderScale = parsed["renderScale"].get<float>();
    if (parsed.contains("uiNativeScaleLocked") && parsed["uiNativeScaleLocked"].is_number())
        profile.uiNativeScaleLocked = parsed["uiNativeScaleLocked"].get<float>();
    else
        profile.uiNativeScaleLocked = 0.0f;

    if (const auto gpIt = parsed.find("gameplayParity"); gpIt != parsed.end() && gpIt->is_object())
    {
        const json& gp = *gpIt;
        profile.gameplayParity.purePresentationOnly = gp.value("purePresentationOnly", false);
        profile.gameplayParity.statDeltaAllowed = gp.value("statDeltaAllowed", true);
        profile.gameplayParity.classicAutoPlayLockedOff = gp.value("classicAutoPlayLockedOff", false);
        profile.gameplayParity.classicEndgameLockedOff = gp.value("classicEndgameLockedOff", false);
        profile.gameplayParity.hitboxesUnchanged = gp.value("hitboxesUnchanged", false);
        profile.gameplayParity.dropRatesUnchanged = gp.value("dropRatesUnchanged", false);
    }

    if (const auto wIt = parsed.find("wingsAndAura"); wIt != parsed.end() && wIt->is_object())
    {
        const json& wa = *wIt;
        profile.wingsAndAura.wingsGlowScale = wa.value("wingsGlowScale", profile.wingsAndAura.wingsGlowScale);
        profile.wingsAndAura.auraParticleBudget =
            wa.value("auraParticleBudget", profile.wingsAndAura.auraParticleBudget);
        profile.wingsAndAura.wingShadowEnabled = wa.value("wingShadowEnabled", profile.wingsAndAura.wingShadowEnabled);
        profile.wingsAndAura.classicWingPurityGuard = wa.value("classicWingPurityGuard", false);
    }

    if (const auto sIt = parsed.find("specularAndShading"); sIt != parsed.end() && sIt->is_object())
    {
        const json& ss = *sIt;
        profile.specularAndShading.specularStrength =
            ss.value("specularStrength", profile.specularAndShading.specularStrength);
        profile.specularAndShading.normalMapEnabled =
            ss.value("normalMapEnabled", profile.specularAndShading.normalMapEnabled);
        profile.specularAndShading.ormMapEnabled = ss.value("ormMapEnabled", profile.specularAndShading.ormMapEnabled);
        profile.specularAndShading.lightGridEnabled =
            ss.value("lightGridEnabled", profile.specularAndShading.lightGridEnabled);
        profile.specularAndShading.reflectionProbeEnabled =
            ss.value("reflectionProbeEnabled", profile.specularAndShading.reflectionProbeEnabled);
        profile.specularAndShading.ssaoEnabled = ss.value("ssaoEnabled", profile.specularAndShading.ssaoEnabled);
        profile.specularAndShading.bloomEnabled = ss.value("bloomEnabled", profile.specularAndShading.bloomEnabled);
        profile.specularAndShading.weatherSurfaceWetnessEnabled =
            ss.value("weatherSurfaceWetnessEnabled", profile.specularAndShading.weatherSurfaceWetnessEnabled);
        profile.specularAndShading.selectionOutlineEnabled =
            ss.value("selectionOutlineEnabled", profile.specularAndShading.selectionOutlineEnabled);
        if (ss.contains("dynamicLightsMode") && ss["dynamicLightsMode"].is_string())
        {
            const auto mode = ParseDynamicLightsMode(ss["dynamicLightsMode"].get<std::string>());
            if (!mode)
            {
                if (errorOut)
                    *errorOut = "invalid_dynamic_lights_mode";
                return std::nullopt;
            }
            profile.specularAndShading.dynamicLightsMode = *mode;
        }
    }

    if (const auto glowIt = parsed.find("itemUpgradeGlow"); glowIt != parsed.end() && glowIt->is_object())
    {
        const json& glow = *glowIt;
        profile.itemUpgradeGlow.enabled = glow.value("enabled", true);
        profile.itemUpgradeGlow.globalIntensityScale = glow.value("globalIntensityScale", 1.0f);
        profile.itemUpgradeGlow.pureVisualOnly = glow.value("pureVisualOnly", false);
        if (const auto lvIt = glow.find("levels"); lvIt != glow.end() && lvIt->is_object())
        {
            static constexpr std::array<const char*, 9> kKeys{
                "+7", "+8", "+9", "+10", "+11", "+12", "+13", "+14", "+15",
            };
            for (std::size_t i = 0; i < kKeys.size(); ++i)
            {
                const auto entryIt = lvIt->find(kKeys[i]);
                if (entryIt == lvIt->end() || !entryIt->is_object())
                {
                    if (errorOut)
                        *errorOut = "missing_glow_level";
                    return std::nullopt;
                }
                const json& item = *entryIt;
                UpgradeGlowTier& tier = profile.itemUpgradeGlow.tiers[i];
                tier.level = item.value("level", 0);
                tier.emissiveIntensityMin = item.value("emissiveIntensityMin", -1.0f);
                tier.emissiveIntensityMax = item.value("emissiveIntensityMax", -1.0f);
                tier.pulseSpeedHz = item.value("pulseSpeedHz", tier.pulseSpeedHz);
                tier.rimStrength = item.value("rimStrength", tier.rimStrength);
                tier.sheenStrength = item.value("sheenStrength", tier.sheenStrength);
                tier.sheenSweepSpeed = item.value("sheenSweepSpeed", tier.sheenSweepSpeed);
                tier.particleCountCap = item.value("particleCountCap", tier.particleCountCap);
                tier.statBonus = item.value("statBonus", 1);
                if (item.contains("tintRgb") && item["tintRgb"].is_array() && item["tintRgb"].size() == 3)
                {
                    for (std::size_t c = 0; c < 3; ++c)
                        tier.tintRgb[c] = item["tintRgb"][c].is_number() ? item["tintRgb"][c].get<float>() : -1.0f;
                }
            }
        }
    }

    if (const auto packIt = parsed.find("packAssetManifestRef"); packIt != parsed.end() && packIt->is_object())
    {
        const json& pack = *packIt;
        profile.packAssetManifestRef.manifestSchemaRef = pack.value("manifestSchemaRef", std::string());
        profile.packAssetManifestRef.domainSeparator = pack.value("domainSeparator", std::string());
        profile.packAssetManifestRef.manifestKind = pack.value("manifestKind", std::string());
        profile.packAssetManifestRef.manifestId = pack.value("manifestId", std::string());
        profile.packAssetManifestRef.revision = pack.value("revision", 0);
        profile.packAssetManifestRef.keyId = pack.value("keyId", std::string());
        profile.packAssetManifestRef.contentSha256 = pack.value("contentSha256", std::string());
        profile.packAssetManifestRef.optionalWhenClassic = pack.value("optionalWhenClassic", false);
    }

    if (const auto fbIt = parsed.find("autoFallback"); fbIt != parsed.end() && fbIt->is_object())
    {
        const json& fb = *fbIt;
        profile.autoFallback.enabled = fb.value("enabled", true);
        profile.autoFallback.gpuP90BudgetMs = fb.value("gpuP90BudgetMs", 6.5);
        profile.autoFallback.wallP90BudgetMs = fb.value("wallP90BudgetMs", 12.5);
        profile.autoFallback.warmupDiscardMs = fb.value("warmupDiscardMs", 600.0);
        profile.autoFallback.hitchSpikeDiscardMs = fb.value("hitchSpikeDiscardMs", 250.0);
        profile.autoFallback.minVramMb = fb.value("minVramMb", 512);
        profile.autoFallback.consecutiveSlowFrames = fb.value("consecutiveSlowFrames", 120);
        profile.autoFallback.respectUserLock = fb.value("respectUserLock", false);
        profile.autoFallback.disableHalfTextureRegression = fb.value("disableHalfTextureRegression", true);
        profile.autoFallback.cooldownSeconds = fb.value("cooldownSeconds", 60);
    }

    const VisualProfileValidationResult validation = ValidateVisualProfile(profile, classicSeason);
    if (!validation.ok)
    {
        if (errorOut)
            *errorOut = validation.errorCode;
        return std::nullopt;
    }

    return profile;
}

HdVisualsProfile EnforceClassicPurity(const HdVisualsProfile& profile)
{
    HdVisualsProfile guarded = profile;
    guarded.gameplayParity.purePresentationOnly = true;
    guarded.gameplayParity.statDeltaAllowed = false;
    guarded.gameplayParity.classicAutoPlayLockedOff = true;
    guarded.gameplayParity.classicEndgameLockedOff = true;
    guarded.gameplayParity.hitboxesUnchanged = true;
    guarded.gameplayParity.dropRatesUnchanged = true;
    guarded.wingsAndAura.classicWingPurityGuard = true;
    guarded.uiNativeScaleLocked = kUiNativeScaleLocked;

    if (guarded.profileId == VisualProfileId::Classic)
    {
        guarded.wingsAndAura.wingsGlowScale = std::min(guarded.wingsAndAura.wingsGlowScale, 0.6f);
        guarded.wingsAndAura.auraParticleBudget = std::min(guarded.wingsAndAura.auraParticleBudget, 32);
        guarded.wingsAndAura.wingShadowEnabled = false;
        guarded.specularAndShading.normalMapEnabled = false;
        guarded.specularAndShading.ormMapEnabled = false;
        guarded.specularAndShading.reflectionProbeEnabled = false;
        guarded.specularAndShading.ssaoEnabled = false;
        guarded.anisotropyLevel = ClampAnisotropyForProfile(VisualProfileId::Classic, guarded.anisotropyLevel);
        if (guarded.textureQuality != TextureQualityTier::Low &&
            guarded.textureQuality != TextureQualityTier::Medium)
            guarded.textureQuality = TextureQualityTier::Medium;
    }

    for (UpgradeGlowTier& tier : guarded.itemUpgradeGlow.tiers)
        tier.statBonus = 0;

    return guarded;
}

ComputedUpgradeGlowVisual ComputeItemUpgradeGlowVisual(const HdVisualsProfile& profile,
                                                       int itemLevel,
                                                       float elapsedSeconds,
                                                       float crowdDensityScale)
{
    ComputedUpgradeGlowVisual out;
    out.level = itemLevel;
    out.statBonus = 0;

    if (!profile.itemUpgradeGlow.enabled || itemLevel < 7 || itemLevel > 15)
        return out;

    const UpgradeGlowTier& tier = profile.itemUpgradeGlow.tiers[static_cast<std::size_t>(itemLevel - 7)];
    const float phase = 0.5f + 0.5f * std::sin(kTwoPi * tier.pulseSpeedHz * elapsedSeconds);
    const float rawEmissive = tier.emissiveIntensityMin + (tier.emissiveIntensityMax - tier.emissiveIntensityMin) * phase;
    const float intensityScale = std::clamp(profile.itemUpgradeGlow.globalIntensityScale, 0.0f, 2.0f);
    const float crowdClamp = std::clamp(crowdDensityScale, 0.0f, 1.0f);

    out.active = true;
    out.emissiveIntensity = std::clamp(rawEmissive * intensityScale, 0.0f, kMaxShaderEmissive);
    out.rimStrength = tier.rimStrength;
    out.sheenStrength = tier.sheenStrength;
    out.sheenSweepSpeed = tier.sheenSweepSpeed;
    out.particleCountCap = static_cast<int>(std::lround(tier.particleCountCap * crowdClamp));
    out.tintRgb = tier.tintRgb;
    out.statBonus = 0;
    return out;
}

bool VerifyHdPackBinding(const HdVisualPackManifestRef& ref,
                         bool signatureAndTtlVerified,
                         bool hasPathTraversal,
                         std::string* errorOut)
{
    if (!signatureAndTtlVerified)
    {
        if (errorOut)
            *errorOut = "pack_signature_or_ttl_invalid";
        return false;
    }
    if (hasPathTraversal)
    {
        if (errorOut)
            *errorOut = "pack_path_traversal_rejected";
        return false;
    }
    if (ref.manifestSchemaRef != kBrainManifestSchemaUrl || ref.domainSeparator != kBrainManifestDomainSeparator ||
        ref.manifestKind != kHdVisualPackKind || !IsValidManifestId(ref.manifestId) || ref.revision < 1 ||
        !IsLowerHex(ref.keyId, 16) || !IsLowerHex(ref.contentSha256, 64))
    {
        if (errorOut)
            *errorOut = "pack_manifest_binding_invalid";
        return false;
    }
    return true;
}

bool CheckSurfaceParityTriplet(const HdVisualsProfile& webAm,
                               const HdVisualsProfile& desktopAb,
                               const HdVisualsProfile& hubCatalogAf,
                               std::string* errorOut)
{
    if (webAm.consumerSurface != ConsumerSurfaceId::WebAm ||
        desktopAb.consumerSurface != ConsumerSurfaceId::DesktopAb ||
        hubCatalogAf.consumerSurface != ConsumerSurfaceId::HubCatalogAf)
    {
        if (errorOut)
            *errorOut = "surface_id_mismatch";
        return false;
    }
    if (webAm.profileId != desktopAb.profileId || desktopAb.profileId != hubCatalogAf.profileId)
    {
        if (errorOut)
            *errorOut = "profile_enum_mismatch";
        return false;
    }
    if (webAm.revision != desktopAb.revision || desktopAb.revision != hubCatalogAf.revision)
    {
        if (errorOut)
            *errorOut = "revision_mismatch";
        return false;
    }
    for (const HdVisualsProfile* p : {&webAm, &desktopAb, &hubCatalogAf})
    {
        const VisualProfileValidationResult v = ValidateVisualProfile(*p);
        if (!v.ok)
        {
            if (errorOut)
                *errorOut = v.errorCode;
            return false;
        }
    }
    return true;
}

VisualTexts GetVisualProfileLabel(VisualProfileId profile)
{
    switch (profile)
    {
    case VisualProfileId::Classic:
        return {"Classic", "Cổ điển"};
    case VisualProfileId::Enhanced:
        return {"Enhanced", "Nâng cao"};
    case VisualProfileId::HD:
        return {"HD", "HD"};
    }
    return {"Classic", "Cổ điển"};
}

VisualTexts GetFallbackStepDownNotice()
{
    return {"Graphics stepped down to keep frame timing smooth.",
            "Đã giảm mức đồ họa để giữ khung hình mượt mà."};
}

VisualTexts GetFallbackLockedHint()
{
    return {"Frame time is above target. Consider switching to a lighter visual profile.",
            "Thời gian khung hình vượt mức mục tiêu. Nên chọn mức đồ họa nhẹ hơn."};
}

VisualTexts GetPackVerifyFailedNotice()
{
    return {"Visual pack signature check failed. Using Classic built-in assets.",
            "Kiểm tra chữ ký gói đồ họa thất bại. Đang dùng tài nguyên Cổ điển có sẵn."};
}

VisualTexts GetOfficePcCompatLabel()
{
    return {"Office PC / Integrated GPU Compatibility",
            "Chế độ Máy Văn Phòng / Card Tích Hợp"};
}

VisualTexts GetOfficePcCompatDescription()
{
    return {"Disables heavy bloom, anisotropy, dynamic lights, and post-FX for smooth play on older onboard GPUs.",
            "Tắt hiệu ứng sáng nặng, lọc bất đẳng hướng và hậu kỳ để chạy mượt trên máy văn phòng hoặc GPU tích hợp cũ."};
}

HdVisualsProfile ApplyOfficePcCompatibilityPreset(const HdVisualsProfile& base)
{
    HdVisualsProfile compat = DefaultHdVisualsProfile(VisualProfileId::Classic, base.consumerSurface);
    compat.revision = std::max(1, base.revision);
    compat.updatedAtUtc = base.updatedAtUtc.empty() ? "2026-12-30T00:00:00Z" : base.updatedAtUtc;
    compat.packAssetManifestRef = base.packAssetManifestRef;
    compat.officePcCompatMode = true;

    compat.anisotropyLevel = 1;
    compat.renderScale = 0.75f;
    compat.uiNativeScaleLocked = kUiNativeScaleLocked;
    compat.textureQuality = TextureQualityTier::Low;

    compat.specularAndShading.specularStrength = 0.0f;
    compat.specularAndShading.normalMapEnabled = false;
    compat.specularAndShading.ormMapEnabled = false;
    compat.specularAndShading.dynamicLightsMode = DynamicLightsMode::Off;
    compat.specularAndShading.lightGridEnabled = false;
    compat.specularAndShading.reflectionProbeEnabled = false;
    compat.specularAndShading.ssaoEnabled = false;
    compat.specularAndShading.bloomEnabled = false;
    compat.specularAndShading.weatherSurfaceWetnessEnabled = false;
    compat.specularAndShading.selectionOutlineEnabled = false;

    compat.wingsAndAura.wingsGlowScale = 0.35f;
    compat.wingsAndAura.auraParticleBudget = 0;
    compat.wingsAndAura.wingShadowEnabled = false;
    compat.wingsAndAura.classicWingPurityGuard = true;

    compat.itemUpgradeGlow.globalIntensityScale = 0.65f;
    compat.itemUpgradeGlow.pureVisualOnly = true;
    for (UpgradeGlowTier& tier : compat.itemUpgradeGlow.tiers)
    {
        tier.particleCountCap = 0;
        tier.statBonus = 0;
    }

    compat.autoFallback.enabled = true;
    compat.autoFallback.disableHalfTextureRegression = true;
    return compat;
}

HdVisualsProfile OfficePcCompatibilityProfile(ConsumerSurfaceId surface)
{
    HdVisualsProfile base = DefaultHdVisualsProfile(VisualProfileId::Classic, surface);
    return ApplyOfficePcCompatibilityPreset(base);
}

bool IsHeavyPostFxDisabledForOfficePc(const HdVisualsProfile& profile)
{
    const auto& s = profile.specularAndShading;
    return profile.anisotropyLevel <= 1 && !s.bloomEnabled && !s.ssaoEnabled && !s.normalMapEnabled &&
           !s.ormMapEnabled && !s.reflectionProbeEnabled && !s.lightGridEnabled &&
           !s.weatherSurfaceWetnessEnabled && s.dynamicLightsMode == DynamicLightsMode::Off &&
           s.specularStrength == 0.0f && profile.wingsAndAura.auraParticleBudget == 0;
}

bool DetectIntegratedOrOfficeGpu(std::string_view rendererOrAdapterName, int reportedVramMb)
{
    if (reportedVramMb > 0 && reportedVramMb <= 1024)
        return true;

    std::string lower(rendererOrAdapterName);
    for (char& ch : lower)
        ch = static_cast<char>(std::tolower(static_cast<unsigned char>(ch)));

    static constexpr std::string_view kOfficeTokens[] = {
        "intel(r) hd graphics",
        "intel(r) uhd graphics",
        "intel hd graphics",
        "intel uhd graphics",
        "intel(r) iris",
        "microsoft basic render",
        "warp",
        "swiftshader",
        "llvmpipe",
        "gdi generic",
        "radeon(tm) graphics",
        "vega 3",
        "vega 6",
        "vega 8",
    };
    for (std::string_view token : kOfficeTokens)
    {
        if (lower.find(token) != std::string::npos)
            return true;
    }
    return false;
}

VisualAutoFallbackStateMachine::VisualAutoFallbackStateMachine(VisualProfileId requestedProfile,
                                                               int reportedVramMb,
                                                               bool classicSeason,
                                                               AutoFallbackConfig config)
    : m_config(config)
    , m_classicSeason(classicSeason)
{
    if (m_classicSeason || requestedProfile == VisualProfileId::Classic || reportedVramMb < 1536)
    {
        m_activeProfile = VisualProfileId::Classic;
    }
    else if (requestedProfile == VisualProfileId::HD && reportedVramMb >= MinVramForProfile(VisualProfileId::HD))
    {
        m_activeProfile = VisualProfileId::HD;
    }
    else
    {
        m_activeProfile = VisualProfileId::Enhanced;
    }
}

void VisualAutoFallbackStateMachine::MarkCrashRecoverySentinel(bool halfTextureFallback)
{
    m_halfTexturesFallback = halfTextureFallback;
    m_healthyFrameStreak = 0;
}

VisualAutoFallbackStateMachine::StepOutcome VisualAutoFallbackStateMachine::RecordFrame(double nowMs,
                                                                                        double gpuMs,
                                                                                        double wallMs)
{
    StepOutcome out;
    out.activeProfile = m_activeProfile;
    out.halfTexturesFallback = m_halfTexturesFallback;

    if (!m_firstFrameMs.has_value())
        m_firstFrameMs = nowMs;

    // Discard warmup window (first warmupDiscardMs) and one-shot asset-load hitch spikes.
    if ((nowMs - *m_firstFrameMs) < m_config.warmupDiscardMs || wallMs >= m_config.hitchSpikeDiscardMs)
    {
        return out;
    }

    const bool frameOverBudget = (gpuMs > m_config.gpuP90BudgetMs) || (wallMs > m_config.wallP90BudgetMs);
    if (!frameOverBudget)
    {
        m_slowFrameStreak = 0;
        ++m_healthyFrameStreak;
        if (m_config.disableHalfTextureRegression && m_halfTexturesFallback &&
            m_healthyFrameStreak >= kHealthyFramesRequired)
        {
            m_halfTexturesFallback = false;
            out.halfTexturesFallback = false;
        }
        return out;
    }

    m_healthyFrameStreak = 0;
    ++m_slowFrameStreak;

    if (!m_config.enabled || m_activeProfile == VisualProfileId::Classic)
        return out;

    if (m_slowFrameStreak < m_config.consecutiveSlowFrames)
        return out;

    const double cooldownMs = static_cast<double>(m_config.cooldownSeconds) * 1000.0;
    if ((nowMs - m_lastDowngradeMs) < cooldownMs)
        return out;

    if (m_config.respectUserLock)
    {
        if (!m_hintShownForTier)
        {
            m_hintShownForTier = true;
            const VisualTexts hint = GetFallbackLockedHint();
            out.hintEmitted = true;
            out.noticeEn = hint.labelEn;
            out.noticeVi = hint.labelVi;
        }
        return out;
    }

    // Step down along fallbackChain: HD -> Enhanced -> Classic.
    if (m_activeProfile == VisualProfileId::HD)
        m_activeProfile = VisualProfileId::Enhanced;
    else
        m_activeProfile = VisualProfileId::Classic;

    m_lastDowngradeMs = nowMs;
    m_slowFrameStreak = 0;
    m_hintShownForTier = false;

    const VisualTexts notice = GetFallbackStepDownNotice();
    out.activeProfile = m_activeProfile;
    out.downgraded = true;
    out.noticeEn = notice.labelEn;
    out.noticeVi = notice.labelVi;
    return out;
}
} // namespace Render::Look
