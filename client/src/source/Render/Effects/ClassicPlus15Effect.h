// <copyright file="ClassicPlus15Effect.h" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma once

#include <cstdint>
#include <string>
#include <string_view>

namespace Render::Effects
{
inline constexpr float kClassicPlus15MinAlphaFloor = 0.25f;
inline constexpr float kClassicPlus15MaxAlphaCeiling = 0.85f;
inline constexpr float kPlus15BloomClampMax = 12.0f;
inline constexpr int kPlus15RequiredUpgradeLevel = 15;

enum class ClassicPlus15SlotCategory : std::uint8_t
{
    Armor,  // helm, armor, pants, gloves, boots
    Weapon, // weaponMain, weaponOff
    Wings,  // wings
    Other,
};

enum class Plus15RenderMode : std::uint8_t
{
    Inactive,
    ChromeAlphaTwoPass,
    OpaquePlus15Fallback,
};

struct AlphaRangeConfig
{
    float min = 0.38f;
    float max = 0.78f;
    float defaultAlpha = 0.55f;
};

struct VisibilitySafetyConfig
{
    bool keepGroundShadowVisible = true;
    bool keepSelectionOutlineVisible = true;
    bool keepNameplateVisible = true;
    bool keepTargetHighlightVisible = true;
    bool twoPassDepthPrepassEnabled = true;
};

struct ClassicPlus15TransparentEffectConfig
{
    bool enabled = false; // MUST default to false (strictly opt-in)
    bool classicOnlyDefaultScope = true;
    int minUpgradeLevel = kPlus15RequiredUpgradeLevel;
    AlphaRangeConfig alphaRange;
    float chromeFresnelIntensity = 1.15f; // [0.0, 2.0]
    std::string rimGlowColorHex = "#9EE8FF";
    bool applyToArmor = true;
    bool applyToWeapons = true;
    bool applyToWings = false;
    bool webClientSupport = true;
    bool desktopClientSupport = true;
    bool disableOnWeakGpuFallback = true;
    VisibilitySafetyConfig visibilitySafety;
    bool pureVisualOnly = true;
    bool zeroGameplayStatChange = true;
};

struct ClassicPlus15PassEvaluation
{
    Plus15RenderMode mode = Plus15RenderMode::Inactive;
    bool executeDepthOnlyPrepass = false;
    bool executeChromeAlphaPass = false;
    bool backfaceCullingRequired = true;
    bool keepGroundShadowVisible = true;
    bool keepSelectionOutlineVisible = true;
    bool keepNameplateVisible = true;
    bool keepTargetHighlightVisible = true;
    bool fallbackNoticeTriggered = false;
    std::string reasonCode;
    std::string noticeEn;
    std::string noticeVi;
    bool zeroGameplayStatChange = true;
};

struct ChromeAlphaShaderEval
{
    float fresnel = 0.0f;
    float chromeFactor = 0.0f;
    float tintBlend = 0.0f;
    float alpha = 0.55f;
};

struct Plus15EffectValidationResult
{
    bool valid = false;
    std::string reasonCode;
    std::string errorEn;
    std::string errorVi;
};

[[nodiscard]] std::string_view GetClassicPlus15ToggleLabelEn();
[[nodiscard]] std::string_view GetClassicPlus15ToggleLabelVi();
[[nodiscard]] std::string_view GetClassicPlus15FallbackNoticeEn();
[[nodiscard]] std::string_view GetClassicPlus15FallbackNoticeVi();

/// Validates alpha bounds [0.25, 0.85], visibilitySafety locks, and zeroGameplayStatChange.
[[nodiscard]] Plus15EffectValidationResult ValidateClassicPlus15Config(const ClassicPlus15TransparentEffectConfig& cfg);

/// Exact Desktop SDL_GPU HLSL <-> Web WebGL2 GLSL ES 3.00 Fresnel-chrome alpha calculation.
[[nodiscard]] ChromeAlphaShaderEval ComputeClassicPlus15ChromeAlpha(float ndotv,
                                                                    const ClassicPlus15TransparentEffectConfig& cfg);

/// Evaluates whether two-pass chrome-alpha, opaque +15 fallback, or inactive rendering applies.
[[nodiscard]] ClassicPlus15PassEvaluation EvaluateClassicPlus15Pass(const ClassicPlus15TransparentEffectConfig& cfg,
                                                                    ClassicPlus15SlotCategory slotCategory,
                                                                    int itemUpgradeLevel,
                                                                    bool isClassicRealm,
                                                                    bool weakGpuFallbackActive);
} // namespace Render::Effects
