#include <doctest/doctest.h>

#include "Core/Utilities/PackAssetPreflightValidator.h"

#include <array>
#include <filesystem>
#include <fstream>
#include <string_view>

using Core::Utilities::DefaultRequiredPackFiles;
using Core::Utilities::ValidateDefaultPackAssets;
using Core::Utilities::ValidatePackAssets;

TEST_CASE("PackAssetPreflightValidator passes when all required fonts, RML/RCSS, I18N, and licenses exist")
{
    const std::filesystem::path root = std::filesystem::temp_directory_path() / "hnmo_cl137c_pack_ok";
    std::error_code ec;
    std::filesystem::remove_all(root, ec);

    for (const std::string_view rel : DefaultRequiredPackFiles())
    {
        const std::filesystem::path target = root / std::filesystem::path(rel);
        std::filesystem::create_directories(target.parent_path(), ec);
        std::ofstream out(target, std::ios::binary);
        out << "ok";
    }

    const auto report = ValidateDefaultPackAssets(root, false);
    CHECK(report.ok);
    CHECK(report.missingFiles.empty());
    CHECK(report.emptyFiles.empty());
    CHECK(report.recoveryHint.empty());

    std::filesystem::remove_all(root, ec);
}

TEST_CASE("PackAssetPreflightValidator reports missing and 0-byte files with EN and VI recovery hints")
{
    const std::filesystem::path root = std::filesystem::temp_directory_path() / "hnmo_cl137c_pack_bad";
    std::error_code ec;
    std::filesystem::remove_all(root, ec);
    std::filesystem::create_directories(root / "fonts", ec);

    // 0-byte font file
    {
        std::ofstream emptyFont(root / "fonts" / "DejaVuSans.ttf", std::ios::binary);
    }

    const std::array<std::string_view, 2> required{"fonts/DejaVuSans.ttf", "THIRD-PARTY-LICENSES.txt"};

    const auto enReport = ValidatePackAssets(root, required, false);
    CHECK_FALSE(enReport.ok);
    REQUIRE(enReport.emptyFiles.size() == 1);
    CHECK(enReport.emptyFiles[0] == "fonts/DejaVuSans.ttf");
    REQUIRE(enReport.missingFiles.size() == 1);
    CHECK(enReport.missingFiles[0] == "THIRD-PARTY-LICENSES.txt");
    CHECK(enReport.recoveryHint.find("Please re-extract the client pack") != std::string::npos);

    const auto viReport = ValidatePackAssets(root, required, true);
    CHECK_FALSE(viReport.ok);
    CHECK(viReport.recoveryHint.find("Vui lòng giải nén lại gói game") != std::string::npos);

    std::filesystem::remove_all(root, ec);
}
