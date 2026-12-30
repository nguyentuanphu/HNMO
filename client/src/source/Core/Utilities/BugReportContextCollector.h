#pragma once

#include <cstddef>
#include <span>
#include <string>
#include <string_view>

namespace Core::Utilities
{
struct BugReportContextInput
{
    std::string_view buildVersion = "unknown";
    int windowWidth = 0;
    int windowHeight = 0;
    int fpsCap = 0;
    std::string_view language = "en";
    std::span<const std::string_view> recentErrorCodes{};
};

[[nodiscard]] std::string RedactSensitiveDiagnostics(std::string_view input);

[[nodiscard]] std::string CollectRedactedBugReportContext(const BugReportContextInput& input,
                                                          std::size_t maxBytes = 1024);
} // namespace Core::Utilities
