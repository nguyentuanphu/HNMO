#include "doctest.h"

#include "Render/Look/HdVisualsProfile.h"

#include <string>

namespace
{
std::string MakeProfileJson(std::string_view profileId,
                            std::string_view surface,
                            int anisotropy,
                            double renderScale,
                            std::string_view textureQuality,
                            bool normalMap = false,
                            bool ormMap = false,
                            bool lightGrid = false,
                            std::string_view lightsMode = "legacy-32",
                            int statBonus7 = 0,
                            bool classicWingPurity = true)
{
    std::string out = "{";
    out += "\"schemaVersion\":1,";
    out += "\"profileId\":\"" + std::string(profileId) + "\",";
    out += "\"consumerSurface\":\"" + std::string(surface) + "\",";
    out += "\"revision\":1,";
    out += "\"updatedAtUtc\":\"2026-12-30T00:00:00Z\",";
    out += "\"gameplayParity\":{\"purePresentationOnly\":true,\"statDeltaAllowed\":false,"
           "\"classicAutoPlayLockedOff\":true,\"classicEndgameLockedOff\":true,"
           "\"hitboxesUnchanged\":true,\"dropRatesUnchanged\":true},";
    out += "\"itemUpgradeGlow\":{\"enabled\":true,\"globalIntensityScale\":1.0,\"pureVisualOnly\":true,\"levels\":{";
    for (int lvl = 7; lvl <= 15; ++lvl)
    {
        if (lvl > 7)
            out += ",";
        const int sb = (lvl == 7) ? statBonus7 : 0;
        out += "\"+" + std::to_string(lvl) + "\":{\"level\":" + std::to_string(lvl) +
               ",\"emissiveIntensityMin\":0.5,\"emissiveIntensityMax\":1.5,\"pulseSpeedHz\":0.8,"
               "\"rimStrength\":0.5,\"sheenStrength\":0.5,\"sheenSweepSpeed\":0.8,\"particleCountCap\":10,"
               "\"tintRgb\":[1.0,0.8,0.4],\"statBonus\":" + std::to_string(sb) + "}";
    }
    out += "}},";
    out += "\"wingsAndAura\":{\"wingsGlowScale\":0.6,\"auraParticleBudget\":32,\"wingShadowEnabled\":false,"
           "\"classicWingPurityGuard\":" + std::string(classicWingPurity ? "true" : "false") + "},";
    out += "\"specularAndShading\":{\"specularStrength\":0.5,\"normalMapEnabled\":" +
           std::string(normalMap ? "true" : "false") + ",\"ormMapEnabled\":" +
           std::string(ormMap ? "true" : "false") + ",\"dynamicLightsMode\":\"" + std::string(lightsMode) +
           "\",\"lightGridEnabled\":" + std::string(lightGrid ? "true" : "false") +
           ",\"reflectionProbeEnabled\":false,\"ssaoEnabled\":false,\"bloomEnabled\":false,"
           "\"weatherSurfaceWetnessEnabled\":false,\"selectionOutlineEnabled\":false},";
    out += "\"anisotropyLevel\":" + std::to_string(anisotropy) + ",";
    out += "\"renderScale\":" + std::to_string(renderScale) + ",";
    out += "\"uiNativeScaleLocked\":1.0,";
    out += "\"textureQuality\":\"" + std::string(textureQuality) + "\",";
    out += "\"packAssetManifestRef\":{\"manifestSchemaRef\":\"https://hnmo.au/schemas/hub-brain-v2-signed-manifest.v1.json\","
           "\"domainSeparator\":\"HNMO-BRAIN-MANIFEST-V2\\n\",\"manifestKind\":\"hd-visual-pack\","
           "\"manifestId\":\"hd-pack-main\",\"revision\":1,\"keyId\":\"0123456789abcdef\","
           "\"contentSha256\":\"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef\","
           "\"optionalWhenClassic\":true},";
    out += "\"autoFallback\":{\"enabled\":true,\"gpuP90BudgetMs\":6.5,\"wallP90BudgetMs\":12.5,"
           "\"warmupDiscardMs\":600.0,\"hitchSpikeDiscardMs\":250.0,\"minVramMb\":512,"
           "\"consecutiveSlowFrames\":5,\"fallbackChain\":[\"HD\",\"Enhanced\",\"Classic\"],"
           "\"respectUserLock\":false,\"disableHalfTextureRegression\":true,\"cooldownSeconds\":60}";
    out += "}";
    return out;
}
} // namespace

TEST_CASE("HDV-01 Desktop visual profile enum & 3-surface parity [render][hd-visuals]")
{
    CHECK(Render::Look::ParseVisualProfileId("Classic") == Render::Look::VisualProfileId::Classic);
    CHECK(Render::Look::ParseVisualProfileId("Enhanced") == Render::Look::VisualProfileId::Enhanced);
    CHECK(Render::Look::ParseVisualProfileId("HD") == Render::Look::VisualProfileId::HD);
    CHECK_FALSE(Render::Look::ParseVisualProfileId("classic").has_value());
    CHECK_FALSE(Render::Look::ParseVisualProfileId("Ultra").has_value());

    const auto web = Render::Look::DefaultHdVisualsProfile(Render::Look::VisualProfileId::HD,
                                                           Render::Look::ConsumerSurfaceId::WebAm);
    const auto desktop = Render::Look::DefaultHdVisualsProfile(Render::Look::VisualProfileId::HD,
                                                               Render::Look::ConsumerSurfaceId::DesktopAb);
    const auto hub = Render::Look::DefaultHdVisualsProfile(Render::Look::VisualProfileId::HD,
                                                           Render::Look::ConsumerSurfaceId::HubCatalogAf);
    std::string err;
    CHECK(Render::Look::CheckSurfaceParityTriplet(web, desktop, hub, &err));
    CHECK(Render::Look::ToLookPreset(Render::Look::VisualProfileId::Classic) == LookPreset::Classic);
    CHECK(Render::Look::ToLookPreset(Render::Look::VisualProfileId::HD) == LookPreset::Enhanced);

    auto mismatchedHub = Render::Look::DefaultHdVisualsProfile(Render::Look::VisualProfileId::Enhanced,
                                                               Render::Look::ConsumerSurfaceId::HubCatalogAf);
    CHECK_FALSE(Render::Look::CheckSurfaceParityTriplet(web, desktop, mismatchedHub, &err));
    CHECK(err == "profile_enum_mismatch");
}

TEST_CASE("HDV-02 Item upgrade glow +7..+15 is pure visual (statBonus == 0) & UI stays 1.0x [render][hd-visuals]")
{
    const auto hd = Render::Look::DefaultHdVisualsProfile(Render::Look::VisualProfileId::HD);
    CHECK(hd.uiNativeScaleLocked == doctest::Approx(1.0f));
    CHECK(Render::Look::ValidateVisualProfile(hd).ok);

    const auto noGlow = Render::Look::ComputeItemUpgradeGlowVisual(hd, 6, 0.5f);
    CHECK_FALSE(noGlow.active);
    CHECK(noGlow.statBonus == 0);

    float prevMax = 0.0f;
    for (int lvl = 7; lvl <= 15; ++lvl)
    {
        const auto glow = Render::Look::ComputeItemUpgradeGlowVisual(hd, lvl, 0.25f);
        CHECK(glow.active);
        CHECK(glow.statBonus == 0);
        CHECK(hd.itemUpgradeGlow.tiers[static_cast<std::size_t>(lvl - 7)].emissiveIntensityMax > prevMax);
        prevMax = hd.itemUpgradeGlow.tiers[static_cast<std::size_t>(lvl - 7)].emissiveIntensityMax;
    }

    std::string err;
    const std::string badStatJson = MakeProfileJson("HD", "desktop-ab", 16, 1.0, "ultra", true, true, true, "grid-128", 5);
    CHECK_FALSE(Render::Look::ParseVisualProfileJson(badStatJson, false, &err).has_value());
    CHECK(err == "glow_stat_bonus_forbidden");

    CHECK(Render::Look::ClampAnisotropyForProfile(Render::Look::VisualProfileId::HD, 16, 8) == 8);
    CHECK(Render::Look::ClampAnisotropyForProfile(Render::Look::VisualProfileId::Classic, 16, 16) == 4);
    CHECK(Render::Look::ClampRenderScaleForProfile(Render::Look::VisualProfileId::Classic, 0.20f) == doctest::Approx(0.50f));
    CHECK(Render::Look::ClampRenderScaleForProfile(Render::Look::VisualProfileId::HD, 0.50f) == doctest::Approx(0.67f));
}

TEST_CASE("HDV-03 Classic 0.97d purity guard blocks PBR/unpure wings and enforces defaults [render][hd-visuals]")
{
    std::string err;
    const std::string badClassicPbr = MakeProfileJson("Classic", "desktop-ab", 4, 1.0, "medium", true, false, false, "legacy-32");
    CHECK_FALSE(Render::Look::ParseVisualProfileJson(badClassicPbr, false, &err).has_value());
    CHECK(err == "classic_pbr_shading_forbidden");

    const std::string badClassicWing = MakeProfileJson("Classic", "desktop-ab", 4, 1.0, "medium", false, false, false, "legacy-32", 0, false);
    CHECK_FALSE(Render::Look::ParseVisualProfileJson(badClassicWing, true, &err).has_value());
    CHECK(err == "classic_wing_purity_guard_required");

    auto dirty = Render::Look::DefaultHdVisualsProfile(Render::Look::VisualProfileId::Classic);
    dirty.specularAndShading.normalMapEnabled = true;
    dirty.wingsAndAura.classicWingPurityGuard = false;
    const auto cleaned = Render::Look::EnforceClassicPurity(dirty);
    CHECK(Render::Look::ValidateVisualProfile(cleaned, true).ok);
    CHECK_FALSE(cleaned.specularAndShading.normalMapEnabled);
    CHECK(cleaned.wingsAndAura.classicWingPurityGuard);
}

TEST_CASE("HDV-04/05/06 Weak-GPU auto-fallback (6.5/12.5 ms), respectUserLock, and halfTexture recovery [render][hd-visuals]")
{
    Render::Look::AutoFallbackConfig cfg;
    cfg.consecutiveSlowFrames = 3;
    cfg.cooldownSeconds = 60;
    cfg.respectUserLock = false;
    cfg.disableHalfTextureRegression = true;

    Render::Look::VisualAutoFallbackStateMachine tuner(Render::Look::VisualProfileId::HD, 4096, false, cfg);
    tuner.MarkCrashRecoverySentinel(true);

    // Warmup frames (< 600ms) and hitch spikes (>= 250ms) are discarded.
    CHECK_FALSE(tuner.RecordFrame(100.0, 15.0, 20.0).downgraded);
    CHECK_FALSE(tuner.RecordFrame(700.0, 15.0, 260.0).downgraded);
    CHECK(tuner.ActiveProfile() == Render::Look::VisualProfileId::HD);

    // Sustained overload triggers HD -> Enhanced after 3 slow frames.
    tuner.RecordFrame(800.0, 9.2, 10.0);
    tuner.RecordFrame(816.0, 9.2, 10.0);
    const auto step1 = tuner.RecordFrame(832.0, 9.2, 10.0);
    CHECK(step1.downgraded);
    CHECK(step1.activeProfile == Render::Look::VisualProfileId::Enhanced);
    CHECK_FALSE(step1.noticeEn.empty());
    CHECK_FALSE(step1.noticeVi.empty());
    CHECK(step1.noticeEn.find("github") == std::string::npos);

    // Cooldown (60s) prevents immediate second drop, then healthy play + 3 slow frames after cooldown steps down Enhanced -> Classic.
    tuner.RecordFrame(900.0, 9.2, 14.0);
    tuner.RecordFrame(916.0, 9.2, 14.0);
    CHECK_FALSE(tuner.RecordFrame(932.0, 9.2, 14.0).downgraded);
    CHECK_FALSE(tuner.RecordFrame(30000.0, 3.0, 5.0).downgraded);
    tuner.RecordFrame(62000.0, 9.2, 14.0);
    tuner.RecordFrame(62016.0, 9.2, 14.0);
    const auto step2 = tuner.RecordFrame(62032.0, 9.2, 14.0);
    CHECK(step2.downgraded);
    CHECK(step2.activeProfile == Render::Look::VisualProfileId::Classic);

    // Three healthy frames clear transient halfTexturesFallback without trapping capable GPU.
    tuner.RecordFrame(63000.0, 3.0, 5.0);
    tuner.RecordFrame(63016.0, 3.0, 5.0);
    const auto healed = tuner.RecordFrame(63032.0, 3.0, 5.0);
    CHECK_FALSE(healed.halfTexturesFallback);

    // respectUserLock emits EN/VI hint without downgrading after warmup + 3 slow frames.
    cfg.respectUserLock = true;
    Render::Look::VisualAutoFallbackStateMachine locked(Render::Look::VisualProfileId::HD, 4096, false, cfg);
    CHECK_FALSE(locked.RecordFrame(1000.0, 9.2, 14.0).hintEmitted); // warmup seed (< 600ms elapsed)
    locked.RecordFrame(2000.0, 9.2, 14.0);
    locked.RecordFrame(3000.0, 9.2, 14.0);
    const auto lockedStep = locked.RecordFrame(4000.0, 9.2, 14.0);
    CHECK_FALSE(lockedStep.downgraded);
    CHECK(lockedStep.hintEmitted);
    CHECK(lockedStep.activeProfile == Render::Look::VisualProfileId::HD);
    CHECK_FALSE(lockedStep.noticeEn.empty());
    CHECK_FALSE(lockedStep.noticeVi.empty());
}

TEST_CASE("HDV-07 Signed hd-visual-pack verification fails closed to Classic [render][hd-visuals]")
{
    const auto hd = Render::Look::DefaultHdVisualsProfile(Render::Look::VisualProfileId::HD);
    std::string err;
    CHECK(Render::Look::VerifyHdPackBinding(hd.packAssetManifestRef, true, false, &err));
    CHECK_FALSE(Render::Look::VerifyHdPackBinding(hd.packAssetManifestRef, false, false, &err));
    CHECK(err == "pack_signature_or_ttl_invalid");
    CHECK_FALSE(Render::Look::VerifyHdPackBinding(hd.packAssetManifestRef, true, true, &err));
    CHECK(err == "pack_path_traversal_rejected");

    const auto packNotice = Render::Look::GetPackVerifyFailedNotice();
    CHECK(packNotice.labelEn.find("Classic") != std::string::npos);
    CHECK(packNotice.labelVi.find("C\xE1\xBB\x95 \xC4\x91i\xE1\xBB\x83n") != std::string::npos);
}

TEST_CASE("HDV-08 Office PC / Integrated GPU Compatibility preset disables heavy FX with EN/VI copy [render][hd-visuals]")
{
    const auto office = Render::Look::OfficePcCompatibilityProfile();
    CHECK(office.officePcCompatMode);
    CHECK(office.profileId == Render::Look::VisualProfileId::Classic);
    CHECK(office.anisotropyLevel == 1);
    CHECK(office.renderScale == doctest::Approx(0.75f));
    CHECK(office.uiNativeScaleLocked == doctest::Approx(1.0f));
    CHECK(office.textureQuality == Render::Look::TextureQualityTier::Low);
    CHECK(Render::Look::IsHeavyPostFxDisabledForOfficePc(office));
    CHECK(Render::Look::ValidateVisualProfile(office, true).ok);
    CHECK(Render::Look::ValidateVisualProfile(office, false).ok);

    // Every item upgrade glow tier keeps particle cap at 0 and statBonus == 0.
    const auto glow15 = Render::Look::ComputeItemUpgradeGlowVisual(office, 15, 0.5f, 1.0f);
    CHECK(glow15.active);
    CHECK(glow15.particleCountCap == 0);
    CHECK(glow15.statBonus == 0);

    // EN/VI Office PC preset copy clean & non-empty.
    const auto lbl = Render::Look::GetOfficePcCompatLabel();
    const auto desc = Render::Look::GetOfficePcCompatDescription();
    CHECK(lbl.labelEn.find("Office PC") != std::string::npos);
    CHECK_FALSE(lbl.labelVi.empty());
    CHECK_FALSE(desc.labelEn.empty());
    CHECK_FALSE(desc.labelVi.empty());

    // GPU heuristic flags onboard Intel HD/UHD, software WARP/llvmpipe, or <=1GB VRAM; allows discrete GPU.
    CHECK(Render::Look::DetectIntegratedOrOfficeGpu("Intel(R) UHD Graphics 620", 128));
    CHECK(Render::Look::DetectIntegratedOrOfficeGpu("Microsoft Basic Render Driver", 2048));
    CHECK(Render::Look::DetectIntegratedOrOfficeGpu("Some Generic Adapter", 512));
    CHECK_FALSE(Render::Look::DetectIntegratedOrOfficeGpu("Discrete Shader Adapter 8GB", 8192));
}

TEST_CASE("HDV-09 DetectVisualProfile identifies Classic, Enhanced, HD, or Custom [render][hd-visuals]")
{
    CHECK(Render::Look::DetectVisualProfile(false, 4, 0, false, false, false, false) ==
          Render::Look::VisualProfileId::Classic);
    CHECK(Render::Look::DetectVisualProfile(true, 8, 2, true, true, true, true) ==
          Render::Look::VisualProfileId::Enhanced);
    CHECK(Render::Look::DetectVisualProfile(true, 16, 4, true, true, true, true) ==
          Render::Look::VisualProfileId::HD);

    // Mixed user tweaks must resolve to nullopt (Custom / Tu chinh).
    CHECK_FALSE(Render::Look::DetectVisualProfile(true, 8, 4, true, true, true, true).has_value());
    CHECK_FALSE(Render::Look::DetectVisualProfile(true, 16, 0, true, true, true, true).has_value());
    CHECK_FALSE(Render::Look::DetectVisualProfile(false, 8, 0, false, false, false, false).has_value());
    CHECK_FALSE(Render::Look::DetectVisualProfile(true, 16, 4, false, true, true, true).has_value());
}
