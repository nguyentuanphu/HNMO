#include "Core/Utilities/PackAssetPreflightValidator.h"

#include <array>
#include <sstream>

namespace Core::Utilities
{
namespace
{
constexpr std::array<std::string_view, 8> kDefaultRequiredFiles = {
    "fonts/DejaVuSans.ttf",
    "fonts/LiberationSans-Regular.ttf",
    "Data/Interface/RmlUi/base.rcss",
    "Data/Interface/RmlUi/themes/legacy/hnmo_window.rcss",
    "Data/Interface/RmlUi/option_window.rml",
    "Data/Interface/RmlUi/character_info.rml",
    "Data/Local/Eng/Text_eng.bmd",
    "THIRD-PARTY-LICENSES.txt",
};

[[nodiscard]] std::string BuildRecoveryHint(bool vietnamese, std::size_t missingCount, std::size_t emptyCount)
{
    std::ostringstream oss;
    if (vietnamese)
    {
        oss << "Thiếu hoặc hỏng " << (missingCount + emptyCount)
            << " tệp tài nguyên. Vui lòng giải nén lại gói game.";
    }
    else
    {
        oss << "Missing or empty client assets (" << (missingCount + emptyCount)
            << "). Please re-extract the client pack.";
    }
    return oss.str();
}
} // namespace

std::span<const std::string_view> DefaultRequiredPackFiles() noexcept
{
    return kDefaultRequiredFiles;
}

PackPreflightReport ValidatePackAssets(const std::filesystem::path& clientRoot,
                                       std::span<const std::string_view> requiredFiles, bool vietnamese)
{
    PackPreflightReport report;
    if (clientRoot.empty())
    {
        for (const std::string_view rel : requiredFiles)
        {
            report.missingFiles.emplace_back(rel);
        }
        report.recoveryHint = BuildRecoveryHint(vietnamese, report.missingFiles.size(), 0);
        return report;
    }

    std::error_code ec;
    for (const std::string_view rel : requiredFiles)
    {
        const std::filesystem::path full = clientRoot / std::filesystem::path(rel);
        if (!std::filesystem::is_regular_file(full, ec) || ec)
        {
            report.missingFiles.emplace_back(rel);
            continue;
        }
        const auto sz = std::filesystem::file_size(full, ec);
        if (ec || sz == 0)
        {
            report.emptyFiles.emplace_back(rel);
        }
    }

    report.ok = report.missingFiles.empty() && report.emptyFiles.empty();
    if (!report.ok)
    {
        report.recoveryHint = BuildRecoveryHint(vietnamese, report.missingFiles.size(), report.emptyFiles.size());
    }
    return report;
}

PackPreflightReport ValidateDefaultPackAssets(const std::filesystem::path& clientRoot, bool vietnamese)
{
    return ValidatePackAssets(clientRoot, DefaultRequiredPackFiles(), vietnamese);
}
} // namespace Core::Utilities
