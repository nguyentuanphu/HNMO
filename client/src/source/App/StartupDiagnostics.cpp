// <copyright file="StartupDiagnostics.cpp" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#include "App/StartupDiagnostics.h"

#include <algorithm>
#include <cctype>
#include <system_error>

namespace App
{
namespace
{
std::string ToLowerAscii(std::string_view s)
{
    std::string out(s);
    for (char& ch : out)
        ch = static_cast<char>(std::tolower(static_cast<unsigned char>(ch)));
    return out;
}

std::string DescribeMarkers(bool hasStartupDll, bool hasAppSettingsJson)
{
    if (hasStartupDll && hasAppSettingsJson)
        return "HNMO.Startup.dll, appsettings.json";
    if (hasStartupDll)
        return "HNMO.Startup.dll";
    if (hasAppSettingsJson)
        return "appsettings.json";
    return {};
}
} // namespace

std::string SameFolderCollisionText(std::string_view locale, const SameFolderCollisionResult& collision)
{
    if (!collision.detected)
        return {};

    const std::string markers = DescribeMarkers(collision.hasStartupDll, collision.hasAppSettingsJson);
    if (locale == "vi")
    {
        return "Không thể khởi động game vì thư mục cài đặt đang trộn lẫn tệp hệ thống (phát hiện: " + markers +
               ").\n\nVui lòng giải nén trò chơi sang một thư mục riêng biệt (ví dụ: HNMO-Client) rồi mở lại.";
    }

    return "Cannot start the game inside the host package folder (detected: " + markers +
           ").\n\nPlease unpack HNMO Client into a separate folder (for example, HNMO-Client) and try again.";
}

SameFolderCollisionResult DetectSameFolderCollisionFromMarkers(std::string_view locale,
                                                               bool hasStartupDll,
                                                               bool hasAppSettingsJson)
{
    SameFolderCollisionResult res;
    res.hasStartupDll = hasStartupDll;
    res.hasAppSettingsJson = hasAppSettingsJson;
    res.detected = hasStartupDll || hasAppSettingsJson;
    res.message = SameFolderCollisionText(locale, res);
    return res;
}

SameFolderCollisionResult DetectSameFolderCollision(std::string_view locale, const std::filesystem::path& appDir)
{
    if (appDir.empty())
        return {};

    std::error_code ec1;
    const bool hasStartupDll = std::filesystem::exists(appDir / kServerStartupDllMarker, ec1) && !ec1;
    std::error_code ec2;
    const bool hasAppSettingsJson = std::filesystem::exists(appDir / kServerAppSettingsMarker, ec2) && !ec2;
    return DetectSameFolderCollisionFromMarkers(locale, hasStartupDll, hasAppSettingsJson);
}

bool ShouldSuggestOfficeCompatOrWebOnGpuFailure(std::string_view renderBackend,
                                              std::string_view sdlError,
                                              std::string_view adapterHint)
{
    const std::string backendLower = ToLowerAscii(renderBackend);
    const std::string errLower = ToLowerAscii(sdlError);
    const std::string adapterLower = ToLowerAscii(adapterHint);

    // On integrated GPUs, office machines without a dedicated GPU, or unavailable GL/Vulkan/D3D12 backends,
    // suggest Office Compat Mode and Web Client instead of failing with a cryptic technical dialog.
    if (backendLower.find("opengl") != std::string::npos || backendLower.find("vulkan") != std::string::npos ||
        backendLower.find("direct3d") != std::string::npos || backendLower.find("d3d12") != std::string::npos ||
        backendLower.find("default") != std::string::npos || backendLower.empty())
    {
        return true;
    }

    static constexpr std::string_view kOfficeIndicators[] = {
        "no available",
        "no gpu",
        "unsupported",
        "failed to create",
        "intel",
        "uhd",
        "hd graphics",
        "basic render",
        "warp",
        "swiftshader",
        "llvmpipe",
        "opengl",
        "vulkan",
        "d3d12",
    };
    for (std::string_view token : kOfficeIndicators)
    {
        if (errLower.find(token) != std::string::npos || adapterLower.find(token) != std::string::npos)
            return true;
    }

    return true;
}

GpuStartupFallbackResult EvaluateGpuStartupFallback(std::string_view locale,
                                                    std::string_view renderBackend,
                                                    std::string_view sdlError,
                                                    std::string_view adapterHint)
{
    GpuStartupFallbackResult out;
    out.shouldSuggestCompatOrWeb = ShouldSuggestOfficeCompatOrWebOnGpuFailure(renderBackend, sdlError, adapterHint);

    const std::string cleanBackend = renderBackend.empty() ? "default" : std::string(renderBackend);
    const std::string cleanDetail = sdlError.empty() ? "No compatible GPU graphics device found." : std::string(sdlError);

    out.logSummary = "gpu_init_failed backend=" + cleanBackend + " suggest_compat_or_web=true detail=" + cleanDetail;

    if (locale == "vi")
    {
        out.message =
            "Không thể khởi tạo đồ họa 3D trên máy này (thường gặp trên máy văn phòng hoặc GPU tích hợp cũ).\n\n"
            "Gợi ý:\n"
            "- Bật Chế độ Tương thích Máy Văn Phòng (Office Compat Mode) trong Cài đặt / Launcher, hoặc\n"
            "- Chơi ngay trên HNMO Web Client qua trình duyệt.\n\n"
            "Chi tiết (" +
            cleanBackend + "): " + cleanDetail;
    }
    else
    {
        out.message =
            "Could not initialize 3D graphics on this PC (common on office PCs or older integrated GPUs without a dedicated graphics card).\n\n"
            "Try one of these options:\n"
            "- Switch to Office Compat Mode in settings / Launcher, or\n"
            "- Play directly in the HNMO Web Client in your browser.\n\n"
            "Details (" +
            cleanBackend + "): " + cleanDetail;
    }
    return out;
}

std::string GpuStartupFallbackText(std::string_view locale,
                                   std::string_view renderBackend,
                                   std::string_view sdlError,
                                   std::string_view adapterHint)
{
    return EvaluateGpuStartupFallback(locale, renderBackend, sdlError, adapterHint).message;
}
} // namespace App
