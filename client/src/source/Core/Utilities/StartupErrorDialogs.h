#pragma once

#include <string>
#include <vector>

namespace hnmo::core::utilities
{

enum class StartupDialogKind
{
    None = 0,
    SameFolderServerConflict = 1,
    OfficeGpuFallback = 2,
};

struct StartupErrorDialog
{
    StartupDialogKind kind = StartupDialogKind::None;
    std::string title;
    std::string message;
    std::string recoveryHint;
};

bool HasCoLocatedServerArtifacts(const std::vector<std::string>& presentEntries);

StartupErrorDialog BuildSameFolderIntegrityDialog(bool useVietnamese = false);

StartupErrorDialog BuildOfficeGpuFallbackDialog(
    const std::string& glErrorDetail,
    bool useVietnamese = false);

} // namespace hnmo::core::utilities
