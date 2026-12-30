#include "doctest.h"

#include "Render/Effects/ClassicPlus15Effect.h"

namespace
{
using namespace Render::Effects;
} // namespace

TEST_CASE("CUX-08 Classic 0.97d +15 transparent/chrome-alpha toggle default OFF, bounds, and GPU fallback [render][plus15]")
{
    // Canonical default MUST be OFF (enabled == false) and zeroGameplayStatChange == true.
    ClassicPlus15TransparentEffectConfig cfg;
    CHECK_FALSE(cfg.enabled);
    CHECK(cfg.classicOnlyDefaultScope);
    CHECK(cfg.minUpgradeLevel == 15);
    CHECK(cfg.zeroGameplayStatChange);
    CHECK(cfg.pureVisualOnly);
    CHECK(cfg.visibilitySafety.keepGroundShadowVisible);
    CHECK(cfg.visibilitySafety.keepSelectionOutlineVisible);
    CHECK(cfg.visibilitySafety.keepNameplateVisible);
    CHECK(cfg.visibilitySafety.keepTargetHighlightVisible);
    CHECK(cfg.visibilitySafety.twoPassDepthPrepassEnabled);
    CHECK(ValidateClassicPlus15Config(cfg).valid);

    // EN/VI labels are non-empty and clean.
    CHECK_FALSE(GetClassicPlus15ToggleLabelEn().empty());
    CHECK_FALSE(GetClassicPlus15ToggleLabelVi().empty());
    CHECK(GetClassicPlus15ToggleLabelEn().find("github") == std::string_view::npos);

    // When disabled by default, +15 remains Inactive.
    CHECK(EvaluateClassicPlus15Pass(cfg, ClassicPlus15SlotCategory::Armor, 15, true, false).mode ==
          Plus15RenderMode::Inactive);

    // Opt-in ON activates two-pass depth-safe chrome-alpha on +15 Classic items ONLY.
    cfg.enabled = true;
    CHECK(EvaluateClassicPlus15Pass(cfg, ClassicPlus15SlotCategory::Armor, 14, true, false).mode ==
          Plus15RenderMode::Inactive);
    CHECK(EvaluateClassicPlus15Pass(cfg, ClassicPlus15SlotCategory::Wings, 15, true, false).mode ==
          Plus15RenderMode::Inactive); // applyToWings defaults false

    const auto activeArmor = EvaluateClassicPlus15Pass(cfg, ClassicPlus15SlotCategory::Armor, 15, true, false);
    CHECK(activeArmor.mode == Plus15RenderMode::ChromeAlphaTwoPass);
    CHECK(activeArmor.executeDepthOnlyPrepass);
    CHECK(activeArmor.executeChromeAlphaPass);
    CHECK(activeArmor.backfaceCullingRequired);
    CHECK(activeArmor.keepGroundShadowVisible);
    CHECK(activeArmor.keepSelectionOutlineVisible);
    CHECK(activeArmor.keepNameplateVisible);
    CHECK(activeArmor.keepTargetHighlightVisible);
    CHECK(activeArmor.zeroGameplayStatChange);

    // Weak GPU fallback cleanly reverts to single-pass OpaquePlus15Fallback + EN/VI notice.
    const auto gpuFallback = EvaluateClassicPlus15Pass(cfg, ClassicPlus15SlotCategory::Weapon, 15, true, true);
    CHECK(gpuFallback.mode == Plus15RenderMode::OpaquePlus15Fallback);
    CHECK_FALSE(gpuFallback.executeChromeAlphaPass);
    CHECK(gpuFallback.fallbackNoticeTriggered);
    CHECK_FALSE(gpuFallback.noticeEn.empty());
    CHECK_FALSE(gpuFallback.noticeVi.empty());
    CHECK(gpuFallback.keepGroundShadowVisible);
    CHECK(gpuFallback.keepTargetHighlightVisible);

    // Fresnel alpha parity math stays strictly within [0.25, 0.85].
    const auto faceOn = ComputeClassicPlus15ChromeAlpha(1.0f, cfg);
    const auto grazing = ComputeClassicPlus15ChromeAlpha(0.0f, cfg);
    CHECK(faceOn.alpha == doctest::Approx(cfg.alphaRange.min));
    CHECK(grazing.alpha == doctest::Approx(cfg.alphaRange.max));
    CHECK(faceOn.alpha >= 0.25f);
    CHECK(grazing.alpha <= 0.85f);

    // Alpha < 0.25 or > 0.85 or disabling visibility safety fails validation.
    auto badAlpha = cfg;
    badAlpha.alphaRange.min = 0.10f;
    CHECK(ValidateClassicPlus15Config(badAlpha).reasonCode == "alpha_range_out_of_bounds");
    badAlpha.alphaRange.min = 0.38f;
    badAlpha.alphaRange.max = 0.95f;
    CHECK(ValidateClassicPlus15Config(badAlpha).reasonCode == "alpha_range_out_of_bounds");

    auto badSafety = cfg;
    badSafety.visibilitySafety.keepTargetHighlightVisible = false;
    CHECK(ValidateClassicPlus15Config(badSafety).reasonCode == "visibility_safety_violated");

    auto badStatFlag = cfg;
    badStatFlag.zeroGameplayStatChange = false;
    CHECK(ValidateClassicPlus15Config(badStatFlag).reasonCode == "stat_invariant_violated");
}
