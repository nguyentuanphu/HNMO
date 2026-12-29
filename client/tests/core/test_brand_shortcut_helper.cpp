// Tests for CL-118c: C++ BrandIcon / Windows Desktop .lnk shortcut creator helper.

#include "doctest.h"

#include "Core/Platform/BrandShortcutHelper.h"

#include <array>
#include <cstdint>
#include <vector>

using namespace Core::Platform;

TEST_CASE("CL118c ValidateIcoHeader accepts valid BrandIconHelper .ico headers and rejects corrupt data")
{
    // Valid 1-image ICO header (6B ICONDIR + 16B ICONDIRENTRY = 22B)
    std::vector<std::uint8_t> validIco(22u, 0u);
    validIco[2] = 0x01u; // type = 1 (ICO)
    validIco[4] = 0x01u; // count = 1
    CHECK(ValidateIcoHeader(validIco));

    // Truncated directory
    std::vector<std::uint8_t> truncated(10u, 0u);
    truncated[2] = 0x01u;
    truncated[4] = 0x01u;
    CHECK_FALSE(ValidateIcoHeader(truncated));

    // Wrong type (CUR = 2)
    std::vector<std::uint8_t> wrongType = validIco;
    wrongType[2] = 0x02u;
    CHECK_FALSE(ValidateIcoHeader(wrongType));

    // Zero images
    std::vector<std::uint8_t> zeroImages = validIco;
    zeroImages[4] = 0x00u;
    CHECK_FALSE(ValidateIcoHeader(zeroImages));
}

TEST_CASE("CL118c SanitizeShortcutFileName strips illegal filename characters and appends .lnk")
{
    CHECK(SanitizeShortcutFileName("My:Server*Name?") == "MyServerName.lnk");
    CHECK(SanitizeShortcutFileName("  HNMO Play.lnk ") == "HNMO Play.lnk");
    CHECK(SanitizeShortcutFileName("///...") == "HNMO.lnk");
}

TEST_CASE("CL118c BuildBrandShortcutPlan uses BrandIcon .ico without modifying signed HNMO.exe")
{
    BrandShortcutSpec spec;
    spec.shortcutName = "Custom MU Online";
    spec.targetExePath = "C:\\Program Files\\HNMO\\HNMO.exe";
    spec.brandIcoPath = "C:\\Users\\henry\\AppData\\Local\\HNMO\\brand-icon.ico";
    spec.iconIndex = 0;
    spec.description = "Launch Custom MU Online";

    const auto plan = BuildBrandShortcutPlan(spec, "C:\\Users\\henry\\Desktop");
    REQUIRE(plan.has_value());
    CHECK(plan->lnkFilePath == "C:\\Users\\henry\\Desktop\\Custom MU Online.lnk");
    CHECK(plan->targetExePath == "C:\\Program Files\\HNMO\\HNMO.exe");
    CHECK(plan->workingDirectory == "C:\\Program Files\\HNMO");
    CHECK(plan->iconPath == "C:\\Users\\henry\\AppData\\Local\\HNMO\\brand-icon.ico");
    CHECK(plan->iconIndex == 0);
    CHECK_FALSE(plan->modifiesTargetExecutable);

    // Non-.ico brand icon falls back to signed targetExePath icon 0.
    BrandShortcutSpec fallbackSpec = spec;
    fallbackSpec.brandIcoPath = "C:\\temp\\not-an-icon.png";
    const auto fallbackPlan = BuildBrandShortcutPlan(fallbackSpec, "C:\\Users\\henry\\Desktop");
    REQUIRE(fallbackPlan.has_value());
    CHECK(fallbackPlan->iconPath == fallbackSpec.targetExePath);
    CHECK_FALSE(fallbackPlan->modifiesTargetExecutable);

    // Missing targetExePath or desktopDirectory returns nullopt.
    BrandShortcutSpec emptyTarget = spec;
    emptyTarget.targetExePath.clear();
    CHECK_FALSE(BuildBrandShortcutPlan(emptyTarget, "C:\\Users\\henry\\Desktop").has_value());
    CHECK_FALSE(BuildBrandShortcutPlan(spec, "").has_value());
}
