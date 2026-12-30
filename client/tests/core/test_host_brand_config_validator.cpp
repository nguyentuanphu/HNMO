#include <doctest/doctest.h>

#include "Core/Utilities/HostBrandConfigValidator.h"

#include <array>
#include <filesystem>
#include <fstream>
#include <string>

using Core::Utilities::HasValidIconMagic;
using Core::Utilities::IsAllowedIconExtension;
using Core::Utilities::IsSafeContainedIconPath;
using Core::Utilities::SanitizeHostWindowTitle;
using Core::Utilities::ValidateHostBrandConfig;

TEST_CASE("HostBrandConfigValidator sanitizes UTF-8 Vietnamese titles and falls back on empty")
{
    CHECK(SanitizeHostWindowTitle("   ") == "HenryN Mu Online");
    CHECK(SanitizeHostWindowTitle("\x01\x07MU Hà Nội\r\n") == "MU Hà Nội");

    // "Chiến" = 7 bytes; maxBytes=5 must truncate at UTF-8 codepoint boundary ("Chi").
    CHECK(SanitizeHostWindowTitle("Chiến", "HenryN Mu Online", 5) == "Chi");
}

TEST_CASE("HostBrandConfigValidator rejects path traversal, UNC, absolute paths, and non-icon extensions")
{
    const std::filesystem::path root = std::filesystem::temp_directory_path() / "hnmo_brand_test_root";
    std::filesystem::path resolved;

    CHECK_FALSE(IsSafeContainedIconPath(root, "../evil.png", resolved));
    CHECK_FALSE(IsSafeContainedIconPath(root, "\\\\server\\share\\icon.ico", resolved));
    CHECK_FALSE(IsSafeContainedIconPath(root, std::string("C:") + "\\Windows\\icon.ico", resolved));
    CHECK_FALSE(IsSafeContainedIconPath(root, "/etc/passwd.png", resolved));
    CHECK_FALSE(IsSafeContainedIconPath(root, "logo.exe", resolved));

    CHECK(IsAllowedIconExtension("brand.ico"));
    CHECK(IsAllowedIconExtension("BRAND.PNG"));
    CHECK_FALSE(IsAllowedIconExtension("brand.svg"));
}

TEST_CASE("HostBrandConfigValidator validates magic bytes, file size, and falls back on corrupt/missing files")
{
    const std::filesystem::path root = std::filesystem::temp_directory_path() / "hnmo_cl135c_brand_fixture";
    std::error_code ec;
    std::filesystem::remove_all(root, ec);
    std::filesystem::create_directories(root, ec);

    // Valid PNG
    {
        std::ofstream out(root / "brand.png", std::ios::binary);
        const std::array<std::uint8_t, 8> pngMagic{0x89u, 'P', 'N', 'G', 0x0Du, 0x0Au, 0x1Au, 0x0Au};
        out.write(reinterpret_cast<const char*>(pngMagic.data()), static_cast<std::streamsize>(pngMagic.size()));
    }
    const auto okPng = ValidateHostBrandConfig(root, "MU Việt", "brand.png", 1024);
    CHECK(okPng.windowTitle == "MU Việt");
    CHECK(okPng.useCustomIcon);

    // Corrupt PNG (bad magic) -> safe fallback
    {
        std::ofstream out(root / "bad.png", std::ios::binary);
        out << "NOTAPNG!";
    }
    const auto badPng = ValidateHostBrandConfig(root, "MU Việt", "bad.png", 1024);
    CHECK_FALSE(badPng.useCustomIcon);

    // Oversized ICO -> safe fallback
    {
        std::ofstream out(root / "big.ico", std::ios::binary);
        const std::array<std::uint8_t, 6> icoMagic{0x00u, 0x00u, 0x01u, 0x00u, 0x01u, 0x00u};
        out.write(reinterpret_cast<const char*>(icoMagic.data()), static_cast<std::streamsize>(icoMagic.size()));
        out << std::string(2048, '\0');
    }
    const auto bigIco = ValidateHostBrandConfig(root, "", "big.ico", 1024);
    CHECK(bigIco.windowTitle == "HenryN Mu Online");
    CHECK_FALSE(bigIco.useCustomIcon);

    // Missing icon -> safe fallback
    const auto missing = ValidateHostBrandConfig(root, "Custom", "missing.ico", 1024);
    CHECK_FALSE(missing.useCustomIcon);

    std::filesystem::remove_all(root, ec);
}
