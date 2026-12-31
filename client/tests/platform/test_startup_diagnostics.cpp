#include "doctest.h"

#include "App/StartupDiagnostics.h"
#include "App/StartupErrorText.h"

#include <chrono>
#include <filesystem>
#include <fstream>
#include <string>

namespace
{
struct TempDirGuard
{
    std::filesystem::path dir;
    explicit TempDirGuard(std::string_view prefix)
    {
        const auto stamp = std::chrono::steady_clock::now().time_since_epoch().count();
        dir = std::filesystem::temp_directory_path() / (std::string(prefix) + "_" + std::to_string(stamp));
        std::filesystem::create_directories(dir);
    }
    ~TempDirGuard()
    {
        std::error_code ec;
        std::filesystem::remove_all(dir, ec);
    }
};
} // namespace

TEST_CASE("W4-01 Same-folder Server collision guard detects HNMO.Startup.dll / appsettings.json in EN & VI [platform][startup]")
{
    // Clean marker flags pass without error.
    const auto clean = App::DetectSameFolderCollisionFromMarkers("en", false, false);
    CHECK_FALSE(clean.detected);
    CHECK(clean.message.empty());

    // Detecting HNMO.Startup.dll alone or appsettings.json alone surfaces clear separate-folder EN/VI guidance.
    const auto dllOnlyEn = App::DetectSameFolderCollisionFromMarkers("en", true, false);
    CHECK(dllOnlyEn.detected);
    CHECK(dllOnlyEn.hasStartupDll);
    CHECK_FALSE(dllOnlyEn.hasAppSettingsJson);
    CHECK(dllOnlyEn.message.find("HNMO.Startup.dll") != std::string::npos);
    CHECK(dllOnlyEn.message.find("HNMO-Client") != std::string::npos);
    CHECK(dllOnlyEn.message.find("separate folder") != std::string::npos);
    CHECK(dllOnlyEn.message.find("Server") == std::string::npos);

    const auto cfgOnlyVi = App::DetectSameFolderCollisionFromMarkers("vi", false, true);
    CHECK(cfgOnlyVi.detected);
    CHECK_FALSE(cfgOnlyVi.hasStartupDll);
    CHECK(cfgOnlyVi.hasAppSettingsJson);
    CHECK(cfgOnlyVi.message.find("appsettings.json") != std::string::npos);
    CHECK(cfgOnlyVi.message.find("HNMO-Client") != std::string::npos);
    CHECK(cfgOnlyVi.message.find("thư mục riêng") != std::string::npos);
    CHECK(cfgOnlyVi.message.find("Server") == std::string::npos);

    // Friendly player-facing EN/VI messages omit internal detail blobs while pointing to HNMO-error.log.
    const std::string dataEn = App::DataCheckFailedText("en", "raw 0x80070002 internal path");
    CHECK(dataEn.find("0x80070002") == std::string::npos);
    CHECK(dataEn.find("Repair files") != std::string::npos);
    const std::string dataVi = App::DataCheckFailedText("vi", "raw 0x80070002 internal path");
    CHECK(dataVi.find("0x80070002") == std::string::npos);
    CHECK(dataVi.find("Sửa lỗi tệp game") != std::string::npos);
    const std::string folderEn = App::ClientFolderFailedText("en", "raw errno detail");
    CHECK(folderEn.find("raw errno detail") == std::string::npos);
    CHECK(folderEn.find("HNMO-error.log") != std::string::npos);

    // Real temporary directory probe on disk verifies empty folder vs server-colliding folder cleanly.
    TempDirGuard sandbox("hnmo_startup_diag_test");
    CHECK_FALSE(App::DetectSameFolderCollision("en", sandbox.dir).detected);

    {
        std::ofstream marker(sandbox.dir / "HNMO.Startup.dll");
        marker << "marker";
    }
    const auto diskHit = App::DetectSameFolderCollision("vi", sandbox.dir);
    CHECK(diskHit.detected);
    CHECK(diskHit.hasStartupDll);
    CHECK_FALSE(diskHit.hasAppSettingsJson);
    CHECK(diskHit.message.find("HNMO.Startup.dll") != std::string::npos);

    {
        std::ofstream cfgMarker(sandbox.dir / "appsettings.json");
        cfgMarker << "{}";
    }
    const auto bothHit = App::DetectSameFolderCollision("en", sandbox.dir);
    CHECK(bothHit.detected);
    CHECK(bothHit.hasStartupDll);
    CHECK(bothHit.hasAppSettingsJson);
    CHECK(bothHit.message.find("HNMO.Startup.dll, appsettings.json") != std::string::npos);
}

TEST_CASE("W4-02 Office PC / Integrated GPU startup fallback suggests Office Compat Mode & Web Client in EN/VI [platform][startup]")
{
    const auto glEn = App::EvaluateGpuStartupFallback("en", "opengl", "No available OpenGL GPU device", "Intel(R) UHD Graphics");
    CHECK(glEn.shouldSuggestCompatOrWeb);
    CHECK(glEn.message.find("Office Compat Mode") != std::string::npos);
    CHECK(glEn.message.find("Web Client") != std::string::npos);
    CHECK(glEn.message.find("opengl") != std::string::npos);
    CHECK(glEn.logSummary.find("suggest_compat_or_web=true") != std::string::npos);

    const auto sdlVi = App::EvaluateGpuStartupFallback("vi", "vulkan", "SDL_CreateGPUDevice failed", "Intel HD 4000");
    CHECK(sdlVi.shouldSuggestCompatOrWeb);
    CHECK(sdlVi.message.find("Office Compat Mode") != std::string::npos);
    CHECK(sdlVi.message.find("Web Client") != std::string::npos);
    CHECK(sdlVi.message.find("máy văn phòng") != std::string::npos);

    // Null/empty error strings still produce safe diagnostic text without throwing or crashing.
    const std::string emptyFallback = App::GpuStartupFallbackText("en", "", "");
    CHECK_FALSE(emptyFallback.empty());
    CHECK(emptyFallback.find("Office Compat Mode") != std::string::npos);
    CHECK(emptyFallback.find("Web Client") != std::string::npos);
}
