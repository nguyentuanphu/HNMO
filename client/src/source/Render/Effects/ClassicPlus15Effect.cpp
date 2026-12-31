// <copyright file="ClassicPlus15Effect.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "Render/Effects/ClassicPlus15Effect.h"

#include <algorithm>
#include <cmath>

namespace Render::Effects
{
namespace
{
bool IsValidHexColor(std::string_view hex)
{
    if (hex.size() != 7 || hex[0] != '#')
        return false;
    return std::all_of(hex.begin() + 1, hex.end(), [](unsigned char ch) {
        return (ch >= '0' && ch <= '9') || (ch >= 'A' && ch <= 'F') || (ch >= 'a' && ch <= 'f');
    });
}

Plus15EffectValidationResult FailP15(std::string_view code, std::string_view en, std::string_view vi)
{
    return {false, std::string(code), std::string(en), std::string(vi)};
}
} // namespace

std::string_view GetClassicPlus15ToggleLabelEn()
{
    return "Classic 0.97d +15 Transparent Effect (Visual Only)";
}

std::string_view GetClassicPlus15ToggleLabelVi()
{
    return "Hiệu ứng trong suốt +15 Cổ điển 0.97d (Chỉ hiển thị)";
}

std::string_view GetClassicPlus15FallbackNoticeEn()
{
    return "Transparent +15 effect paused to keep frame timing smooth.";
}

std::string_view GetClassicPlus15FallbackNoticeVi()
{
    return "Đã tạm tắt hiệu ứng trong suốt +15 để giữ khung hình mượt mà.";
}

Plus15EffectValidationResult ValidateClassicPlus15Config(const ClassicPlus15TransparentEffectConfig& cfg)
{
    if (!cfg.pureVisualOnly || !cfg.zeroGameplayStatChange)
        return FailP15("stat_invariant_violated",
                       "Classic +15 transparent effect must keep pureVisualOnly and zeroGameplayStatChange true.",
                       "Hiệu ứng +15 trong suốt bắt buộc không thay đổi chỉ số trò chơi.");

    if (cfg.minUpgradeLevel != kPlus15RequiredUpgradeLevel)
        return FailP15("invalid_min_upgrade_level", "minUpgradeLevel must equal 15.",
                       "Cấp cường hóa tối thiểu bắt buộc phải bằng +15.");

    if (!cfg.webClientSupport || !cfg.desktopClientSupport)
        return FailP15("client_parity_required", "Both Desktop and Web parity flags must remain enabled.",
                       "Cả máy khách Desktop và Web đều phải được hỗ trợ đồng bộ.");

    const auto& ar = cfg.alphaRange;
    if (!std::isfinite(ar.min) || !std::isfinite(ar.max) || !std::isfinite(ar.defaultAlpha) ||
        ar.min < kClassicPlus15MinAlphaFloor || ar.min > kClassicPlus15MaxAlphaCeiling ||
        ar.max < kClassicPlus15MinAlphaFloor || ar.max > kClassicPlus15MaxAlphaCeiling ||
        ar.defaultAlpha < kClassicPlus15MinAlphaFloor || ar.defaultAlpha > kClassicPlus15MaxAlphaCeiling ||
        ar.min > ar.max || ar.defaultAlpha < ar.min || ar.defaultAlpha > ar.max)
    {
        return FailP15("alpha_range_out_of_bounds",
                       "Alpha range must stay within [0.25, 0.85] with min <= defaultAlpha <= max.",
                       "Độ trong suốt bắt buộc nằm trong [0.25, 0.85].");
    }

    if (!std::isfinite(cfg.chromeFresnelIntensity) || cfg.chromeFresnelIntensity < 0.0f ||
        cfg.chromeFresnelIntensity > 2.0f)
    {
        return FailP15("fresnel_intensity_out_of_bounds", "chromeFresnelIntensity must be in [0.0, 2.0].",
                       "Cường độ phản chiếu viền chrome phải nằm trong [0.0, 2.0].");
    }

    if (!IsValidHexColor(cfg.rimGlowColorHex))
        return FailP15("invalid_rim_color_hex", "rimGlowColorHex must be a #RRGGBB hex string.",
                       "Mã màu viền sáng phải theo định dạng #RRGGBB.");

    const auto& vs = cfg.visibilitySafety;
    if (!vs.keepGroundShadowVisible || !vs.keepSelectionOutlineVisible || !vs.keepNameplateVisible ||
        !vs.keepTargetHighlightVisible || !vs.twoPassDepthPrepassEnabled)
    {
        return FailP15("visibility_safety_violated",
                       "Ground shadow, selection outline, nameplate, target highlight, and depth prepass must remain enabled.",
                       "Bóng đất, viền chọn, bảng tên và độ sâu hai lượt bắt buộc luôn bật.");
    }

    return {true, "ok", "Classic +15 chrome-alpha config valid.", "Cấu hình hiệu ứng trong suốt +15 hợp lệ."};
}

ChromeAlphaShaderEval ComputeClassicPlus15ChromeAlpha(float ndotv, const ClassicPlus15TransparentEffectConfig& cfg)
{
    const float clampedNdotV = std::clamp(ndotv, 0.0f, 1.0f);
    const float oneMinus = 1.0f - clampedNdotV;
    const float fresnel = oneMinus * oneMinus * oneMinus;
    const float chromeFactor = fresnel * std::clamp(cfg.chromeFresnelIntensity, 0.0f, 2.0f);
    const float tintBlend = std::clamp(chromeFactor * 0.65f, 0.0f, 1.0f);

    const float lo = std::clamp(cfg.alphaRange.min, kClassicPlus15MinAlphaFloor, kClassicPlus15MaxAlphaCeiling);
    const float hi = std::clamp(cfg.alphaRange.max, lo, kClassicPlus15MaxAlphaCeiling);
    const float alpha = std::clamp(lo + (hi - lo) * fresnel, kClassicPlus15MinAlphaFloor, kClassicPlus15MaxAlphaCeiling);

    return {fresnel, chromeFactor, tintBlend, alpha};
}

ClassicPlus15PassEvaluation EvaluateClassicPlus15Pass(const ClassicPlus15TransparentEffectConfig& cfg,
                                                      ClassicPlus15SlotCategory slotCategory,
                                                      int itemUpgradeLevel,
                                                      bool isClassicRealm,
                                                      bool weakGpuFallbackActive)
{
    ClassicPlus15PassEvaluation out;
    out.zeroGameplayStatChange = true;
    out.keepGroundShadowVisible = cfg.visibilitySafety.keepGroundShadowVisible;
    out.keepSelectionOutlineVisible = cfg.visibilitySafety.keepSelectionOutlineVisible;
    out.keepNameplateVisible = cfg.visibilitySafety.keepNameplateVisible;
    out.keepTargetHighlightVisible = cfg.visibilitySafety.keepTargetHighlightVisible;

    const auto validation = ValidateClassicPlus15Config(cfg);
    if (!validation.valid)
    {
        out.mode = Plus15RenderMode::Inactive;
        out.reasonCode = validation.reasonCode;
        return out;
    }

    if (!cfg.enabled)
    {
        out.mode = Plus15RenderMode::Inactive;
        out.reasonCode = "disabled_by_default_or_user";
        return out;
    }

    if (cfg.classicOnlyDefaultScope && !isClassicRealm)
    {
        out.mode = Plus15RenderMode::Inactive;
        out.reasonCode = "realm_scope_classic_only";
        return out;
    }

    if (itemUpgradeLevel < cfg.minUpgradeLevel)
    {
        out.mode = Plus15RenderMode::Inactive;
        out.reasonCode = "upgrade_level_below_15";
        return out;
    }

    bool slotAllowed = false;
    switch (slotCategory)
    {
    case ClassicPlus15SlotCategory::Armor:
        slotAllowed = cfg.applyToArmor;
        break;
    case ClassicPlus15SlotCategory::Weapon:
        slotAllowed = cfg.applyToWeapons;
        break;
    case ClassicPlus15SlotCategory::Wings:
        slotAllowed = cfg.applyToWings;
        break;
    case ClassicPlus15SlotCategory::Other:
        slotAllowed = false;
        break;
    }

    if (!slotAllowed)
    {
        out.mode = Plus15RenderMode::Inactive;
        out.reasonCode = "slot_excluded";
        return out;
    }

    if (weakGpuFallbackActive && cfg.disableOnWeakGpuFallback)
    {
        out.mode = Plus15RenderMode::OpaquePlus15Fallback;
        out.executeDepthOnlyPrepass = false;
        out.executeChromeAlphaPass = false;
        out.fallbackNoticeTriggered = true;
        out.reasonCode = "weak_gpu_fallback_to_opaque_glow";
        out.noticeEn = std::string(GetClassicPlus15FallbackNoticeEn());
        out.noticeVi = std::string(GetClassicPlus15FallbackNoticeVi());
        return out;
    }

    out.mode = Plus15RenderMode::ChromeAlphaTwoPass;
    out.executeDepthOnlyPrepass = cfg.visibilitySafety.twoPassDepthPrepassEnabled;
    out.executeChromeAlphaPass = true;
    out.backfaceCullingRequired = true;
    out.reasonCode = "active_two_pass_chrome_alpha";
    return out;
}
} // namespace Render::Effects
