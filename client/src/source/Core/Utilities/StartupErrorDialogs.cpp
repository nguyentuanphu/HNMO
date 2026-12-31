#include "StartupErrorDialogs.h"

#include <algorithm>
#include <cctype>

namespace hnmo::core::utilities
{
namespace
{

std::string ToLowerAscii(std::string value)
{
    std::transform(value.begin(), value.end(), value.begin(), [](unsigned char ch) {
        return static_cast<char>(std::tolower(ch));
    });
    return value;
}

} // namespace

bool HasCoLocatedServerArtifacts(const std::vector<std::string>& presentEntries)
{
    for (const std::string& entry : presentEntries)
    {
        const std::string lower = ToLowerAscii(entry);
        if (lower == "hnmo.server.dll" || lower == "hnmo.server.exe"
            || lower == "hnmo.host.exe" || lower == "hnmo.host.dll"
            || lower == "hnmo.adminpanel.dll" || lower == "appsettings.json")
        {
            return true;
        }
    }
    return false;
}

StartupErrorDialog BuildSameFolderIntegrityDialog(bool useVietnamese)
{
    StartupErrorDialog dialog;
    dialog.kind = StartupDialogKind::SameFolderServerConflict;
    if (useVietnamese)
    {
        dialog.title = "Lỗi xác minh toàn vẹn trò chơi";
        dialog.message =
            "Client integrity verification failed: Phát hiện tệp hệ thống và trò chơi đang giải nén chung một thư mục.";
        dialog.recoveryHint =
            "Vui lòng giải nén gói trò chơi vào một thư mục riêng sạch sẽ.";
    }
    else
    {
        dialog.title = "Game Integrity Verification Failed";
        dialog.message =
            "Client integrity verification failed: Conflicting system and game files were unpacked into the same folder.";
        dialog.recoveryHint =
            "Please extract the game client into its own separate clean folder.";
    }
    return dialog;
}

StartupErrorDialog BuildOfficeGpuFallbackDialog(
    const std::string& glErrorDetail,
    bool useVietnamese)
{
    StartupErrorDialog dialog;
    dialog.kind = StartupDialogKind::OfficeGpuFallback;
    const std::string detail = glErrorDetail.empty() ? "OpenGL context unavailable" : glErrorDetail;
    if (useVietnamese)
    {
        dialog.title = "Không đủ hỗ trợ đồ họa OpenGL";
        dialog.message =
            "Không thể khởi tạo bộ dựng hình OpenGL trên máy tính không có card đồ họa rời (" + detail + ").";
        dialog.recoveryHint =
            "Hãy bật Chế độ tương thích máy văn phòng (Office Compat Mode) trong Cài đặt hoặc chơi trực tiếp bằng Web Client trên trình duyệt.";
    }
    else
    {
        dialog.title = "OpenGL Graphics Not Supported";
        dialog.message =
            "Unable to initialize OpenGL rendering on this PC without a dedicated graphics card (" + detail + ").";
        dialog.recoveryHint =
            "Enable Office Compat Mode in Options or launch the browser-based Web Client instead.";
    }
    return dialog;
}

} // namespace hnmo::core::utilities
