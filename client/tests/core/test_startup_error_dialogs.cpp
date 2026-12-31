#include <doctest.h>

#include "Core/Utilities/StartupErrorDialogs.h"

using hnmo::core::utilities::BuildOfficeGpuFallbackDialog;
using hnmo::core::utilities::BuildSameFolderIntegrityDialog;
using hnmo::core::utilities::HasCoLocatedServerArtifacts;
using hnmo::core::utilities::StartupDialogKind;

TEST_CASE("HasCoLocatedServerArtifacts detects server binaries unpacked into client folder")
{
    CHECK_FALSE(HasCoLocatedServerArtifacts({"MuClient.exe", "Data", "THIRD-PARTY-LICENSES.txt"}));
    CHECK(HasCoLocatedServerArtifacts({"MuClient.exe", "HNMO.Server.dll", "Data"}));
    CHECK(HasCoLocatedServerArtifacts({"MuClient.exe", "HNMO.Host.exe"}));
    CHECK(HasCoLocatedServerArtifacts({"MuClient.exe", "appsettings.json"}));
}

TEST_CASE("Startup error dialogs provide clear EN and VI guidance for same-folder and office GPU failures")
{
    const auto sameEn = BuildSameFolderIntegrityDialog(false);
    CHECK(sameEn.kind == StartupDialogKind::SameFolderServerConflict);
    CHECK(sameEn.message.find("Client integrity verification failed") != std::string::npos);
    CHECK(sameEn.message.find("Server") == std::string::npos);
    CHECK(sameEn.recoveryHint.find("separate clean folder") != std::string::npos);
    CHECK(sameEn.recoveryHint.find("Server") == std::string::npos);

    const auto sameVi = BuildSameFolderIntegrityDialog(true);
    CHECK(sameVi.kind == StartupDialogKind::SameFolderServerConflict);
    CHECK(sameVi.message.find("Client integrity verification failed") != std::string::npos);
    CHECK(sameVi.message.find("Server") == std::string::npos);
    CHECK(sameVi.recoveryHint.find("thư mục riêng") != std::string::npos);
    CHECK(sameVi.recoveryHint.find("Server") == std::string::npos);

    const auto gpuEn = BuildOfficeGpuFallbackDialog("WGL 3.3 missing", false);
    CHECK(gpuEn.kind == StartupDialogKind::OfficeGpuFallback);
    CHECK(gpuEn.message.find("WGL 3.3 missing") != std::string::npos);
    CHECK(gpuEn.recoveryHint.find("Office Compat Mode") != std::string::npos);
    CHECK(gpuEn.recoveryHint.find("Web Client") != std::string::npos);

    const auto gpuVi = BuildOfficeGpuFallbackDialog("WGL 3.3 missing", true);
    CHECK(gpuVi.kind == StartupDialogKind::OfficeGpuFallback);
    CHECK(gpuVi.recoveryHint.find("Office Compat Mode") != std::string::npos);
    CHECK(gpuVi.recoveryHint.find("Web Client") != std::string::npos);
}
